# SmartAccount 存储结构与 Layer-2 扩展边界

[English](SA-MODULE-PROTOCOL.md) · [索引](INDEX.zh-CN.md) · [协议规范 §5 与 §8](../protocol/NEO_SmartAccount_Protocol.md)

## 存储与数据流

SmartAccount Record Schema 1 在原生 `SmartAccount` 合约 ID（`core20 = 0x398dc3f0227d7efac5533ed5ce9937390c158084`）下采用**确定性二进制布局**（定长控制/会话/恢复记录 + 按人数线性变长的名册编码，彻底移除 `BinarySerializer` 反射包装），维护 **8 个逻辑存储前缀**（彻底移除 nonce 游标前缀与模块/钩子槽位前缀）：
- `0x11 ‖ proxyAddress20` → `accountId20`（永久地址反向索引）。
- `0x51 ‖ accountId20` → **67 B 定长** `AccountControlRecord`（`U8(1) ‖ U8(custodySchemeId) ‖ custodyKeyHash32 ‖ U8(mode) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ BE64(sessionEpoch) ‖ BE64(guardianGen)`）。
- `0x57 ‖ accountId20` → **`3 + 32*N` B** `ThresholdRosterRecord`（`U8(1) ‖ U8(thresholdM) ‖ U8(N) ‖ members[]`）。
- `0x58 ‖ accountId20` → **`61 + 32*N` B** `PendingThresholdRecord`（`U8(1) ‖ rid ‖ BE32(readyHeight) ‖ BE32(endHeight) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ thresholdM ‖ N ‖ U16(0) ‖ members[]`）。
- `0x59 ‖ accountId20 ‖ sessionKeyHash32` → 完整的 **58 B** `SessionKeyRecord`（`U8(1) ‖ U8(scopeMode) ‖ BE32(validUntilBlock) ‖ allowedContract20 ‖ BE64(maxFeePerTx) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ BE64(sessionEpoch)`；`scopeMode = 3` 时在其后追加至多 99 B 的调用约束），或 **25 B** 吊销墓碑（`U8(0) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ BE64(sessionEpoch)`）。
- `0x5A ‖ accountId20` → **`3 + 32*N` B** 守护人名单（复用 `ThresholdRosterRecord` 编码；支持 `1 <= M <= N <= 10`）。
- `0x5B ‖ accountId20` → **90 B 定长** `PendingRecoveryRecord`（`U8(1) ‖ rid ‖ U8(targetSchemeId) ‖ targetKeyHash32 ‖ BE32(readyHeight) ‖ BE32(endHeight) ‖ BE64(epoch) ‖ BE64(guardianGen)`）。
- `0x60 ‖ keyHash32` → `U8(schemeId) ‖ publicKey`（全局公钥登记表，按真实 37 B 数据库键计费 `(37 + 1 + len(pk)) * StoragePrice`）。

用 `getAccount` 获取当前权限和待处理门限提案。原生账户服务从 `0x60` 读取授权算法和公钥。

### 会话到期后还能查到吗？

可以。假设授权截止高度为 150，钱包应分别显示记录和可用期限。

| 链上状态 | `getSessionKey` | 原密钥能否重新授权 |
| --- | --- | --- |
| 第 150 块，未撤销 | 7 项参数 | 本代不可重授 |
| 第 151 块，已过期 | 仍返回 7 项参数 | 本代不可重授 |
| 单独撤销后 | `Null` | 本代不可重授 |
| 全部撤销后，尚未重新授权 | `Null` | 新代际可重新申请，须满足登记和算法条件 |

只替换一个委托时可使用另一把密钥。全部撤销会影响其他委托，收款地址保持不变。钱包还要核对目标合约、作用域、交易截止和整笔手续费。多个会话参与同一笔交易时，按其中最低的费用上限检查。

## 模块选型指南

在 **SmartAccount Witness-First** 中，可重入的 EVM 风格模块/钩子槽位已被原生原语与 Layer-2 `WitnessRules` 组合模式替代：
- **单钥托管（`mode = 0`）：** 直接以 `0x00` proof 签署 `DsaTx` 支付，并通过 `rotateCustody` 原子换钥。
- **内置 M-of-N 钥匙门限（`mode = 1`）：** 直接门限创世（`0x04`）立即进入模式 1，后续名册变更才适用时间锁。原生共识层支持 `1 <= M <= N <= 10` 跨家族混合（ECDSA + PQ）门限与统一 Mode 1 法定人数治理，执行按 Neo N3 Policy 块时间间隔校准的延迟窗口（`40,320` 块 15 s 基线下限 → `3 s` 主网 `201,600` 块）；凭借紧凑位图 `0x02` 与摆脱 16 KiB `BinarySerializer` 限制，原生支持 **10-of-10 ML-DSA-65**（`33,096 B`）与 **8-of-10 SLH-DSA-SHA2-128s**（`62,854 B`）。
- **三模式 AI-Agent Session Key（`0x59` / `0x03`）：** 临时委托会话密钥锁定高度上限 `validUntilBlock`、单笔交易手续费上限 `maxFeePerTx`、三重代际 `(epoch, rosterGen, sessionEpoch)` 与一键熔断 `revokeAllSessions`，并提供两种原生作用域：
  - `scopeMode = 1`（`DirectContract`）：`WitnessScope.CustomContracts == [allowedContract]`（禁止指向 `core20` 与自身 `proxyAddress`）。
  - `scopeMode = 2`（`CalledByGuard`）：`WitnessScope.WitnessRules == [Allow(CalledByContract(guardHash))]`。外部 Layer-2 `AgentPolicyGuard` 在无任何 Layer-1 重入与回调钩子的前提下管理日限额、白名单与滑点策略，通过仅对 `CallingScriptHash == allowedContract` 开放的 `getTxSessionKey(accountId)` 取得当笔经原生核验的 `sessionKeyHash32` 并借助一跳 `CheckWitness(proxy)` 放行资金流。
  - `scopeMode = 3`（`BoundCall`）：沿用模式 1 的合约边界，并在 58 B 记录之后追加调用约束（`U8(kind) ‖ U8(methodLength) ‖ method ‖ terms`，至多 99 B）。类别 `0x01` 固定一个不超过 64 B 的参数，类别 `0x02` 为一个整数参数设置上限，类别 `0x03` 把 NEP-17 `transfer` 限定到固定收款人与金额上限。代币 ABI 声明末位 `data` 参数时以 `null` 传入。交易脚本必须恰为这一次调用（参数按调用顺序逆序压栈，再 `PACK PUSH15 PUSH method PUSH allowedContract SYSCALL Contract.Call ASSERT`，压栈为最短编码，`CallFlags.All`），方法 ABI 在授权时与每次使用时都对照已部署合约检查。约束由所有者随会话一并签名，约束会话不会在缺少约束时生效；签名者作用域、截止高度与 `maxFeePerTx` 继续生效。模板的唯一性由原生随机测试、283 例差分语料与 42 条研究模型证明核对，见[形式化验证报告](SA-FORMAL-VERIFICATION.zh-CN.md#boundcall-调用脚本scopemode--3)。
- **原生无重入社交恢复（`0x5A` / `0x5B`）：** 当前模式的授权方通过绑定 `guardianGen` 的 `setGuardians` 配置 `1 <= M <= N <= 10` 守护人；守护人法定人数在独立签名域 `NeoSA/Guardian` + `0x01` 下调用 `initiateRecovery` 递增 `guardianGen` 并发起 按 Policy 校准的延迟恢复（过期提案可由新签名覆盖防永久锁死且防旧证明重放）；托管权可通过 `cancelRecovery` 紧急否决并递增 `guardianGen`；延迟期满后任何人均可无许可调用 `finalizeRecovery` 将账户无重入地恢复到新单钥托管。

## 钱包与恢复边界分离

遵循 [PQ Keystore 标准](../protocol/neps/nep-pq-keystore.md) 与 [客户端互操作标准](../protocol/neps/nep-smartaccount-client-interop.md)，本地加密备份（`neo-pq-keystore`）与链上授权策略（单钥 / 内置 M-of-N / 守护人 / AI Session Key 与外部 `AgentPolicyGuard`）正交叠加、互不替代；已开户的门限变更与守护人恢复均执行各自的延迟和窗口，15 秒时各 40,320 块，3 秒时各 201,600 块。
