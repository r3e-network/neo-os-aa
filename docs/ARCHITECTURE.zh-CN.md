# SmartAccount 架构

[English](ARCHITECTURE.md) · [索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

## 原生系统架构

### 一个账户，一份验证脚本

新账户从单钥 ML-DSA-65 付款到启用门限，全程走图中的 B。交易始终携带最初的 `proxyScript(accountId)`，只更新调用脚本中的证明和链上权限。A 仅适用于独立启用的免登记脚本。

### 不同签名者如何共同完成交易

传统账户的 40 B 单签脚本内嵌 P-256 公钥。原生后量子账户使用 39 B 通用脚本承诺算法和公钥。两者都能直接付款，换钥会改变地址。SmartAccount 的 60 B 代理脚本绑定账户标识，也可从开户就用 ML-DSA-65，换钥保留地址。三类账户均可作为 `Signers[0]` 自付 GAS。

节点按每个 `Signers[i]` 对应的见证识别验证脚本。下图展示三种常见脚本。A、B 都是原生路径，共用算法验签实现，但签名域与公钥来源不同。所有签名者验证通过后，节点执行同一份交易脚本。

```mermaid
flowchart TD
  Tx["Signers[i] · Witnesses[i]<br/>Verification"] --> Legacy["传统账户单签 · 40 B<br/>CheckSig"]
  Tx --> A["A · 通用脚本 · 39 B<br/>CheckSigGeneric<br/>Dnative"]
  Tx --> B["B · SmartAccount · 60 B<br/>SmartAccount.verify<br/>DsaTx<br/>0x01 · 0x04<br/>0x00 · 0x02 · 0x03"]
  A --> Shared["CryptoLib.VerifySchemeSignature"]
  B --> Shared
  Legacy --> Pass["全部签名者通过"]
  Shared --> Pass
  Pass --> App["Application · tx.Script"]
  App --> Open["bootstrapAccount<br/>登记后可继续付款"]
  App --> Call["转账或合约调用"]
  App --> Scoped["会话授权"]
  Scoped --> Direct["DirectContract"]
  Scoped --> Guard["CalledByGuard<br/>AgentPolicyGuard"]
  Direct --> Target["目标合约"]
  Guard --> Target
```

**如何读图**　上半部分对每位签名者分别验证。比如，代付者可以用轨道 A，转账者用 SmartAccount。下半部分列举交易脚本可以组合的操作。SmartAccount 证明中，`0x01` / `0x04` 对应单钥 / 门限开户，`0x00` / `0x02` 对应已登记单钥 / 门限，`0x03` 对应受限会话。开户调用会重新核验凭据再写入。合约执行仍受见证作用域约束，守卫可通过 `getTxSessionKey` 复核会话、配额与白名单。

### 协议参数

SmartAccount 是立足 Neo N3 原生模型设计的 **Witness-First** 共识升级（全部核心叠加层位于 `contracts/native/`）：协议/ABI 版本为 **1**（23 方法 / 13 事件）、记录 Schema 为 **1**、签名域共 **5** 个（`Dnative`、`DsaTx`、`DsaAdmin`、`DsaGuardian`、`DsaMsg`）、内置 M-of-N 钥匙门限（`40,320` 块 15 s 基线下限，主网 `3 s` 出块按 Policy 动态校准为 `201,600` 块）、双模式 AI-Agent Session Key（`0x59`/`0x03`，支持 `DirectContract` / `CalledByGuard`、`maxFeePerTx` 封顶、Layer-2 `getTxSessionKey` 与 `revokeAllSessions`）、原生无重入社交恢复（`0x5A`/`0x5B`，且已清空守护人的现存账户 `getRecovery` 仍返回 live `guardianGen`）、ERC-1271 `verifyMessage` 与确定性二进制存储布局，彻底移除 EVM 式 `UserOperation` 与模块/钩子槽位包袱。`SmartAccount` 原生单例（`0x398dc3f0227d7efac5533ed5ce9937390c158084`）是共享公钥表 `0x60` 与账户控制状态的唯一写入方；轨道 A（`System.Crypto.CheckSigGeneric`）完全无状态，绝不读取 `0x60`。

- **轨道 A（无状态原生抗量子见证）：** 固定 39 字节 `VerificationScript`（`0C 20 ‖ keyHash(schemeId, pk) ‖ 41 ‖ 2D 9C 41 32`）与三项式 `InvocationScript`（基于可扩展 `0x01..0xFF` / `1..255` O(1) 可插拔 `CryptoLib` 描述符表与声明式 `Retiring` 硬分叉生命周期，采用规范最小整数压栈 `PUSH1..16` / `PUSHINT8` / `PUSHINT16`，对应 Huyao 飞单位 `7,242` / `7,853` / `7,900`），签 37 字节 `Dnative`，由 `PostQuantumWitnessHeight >= HF_PostQuantum` 独立开关控制（无需绑定 `SmartAccountEnabled`）。
- **轨道 B（SmartAccount 原生单例）：** 单钥开户使用 `accountId = keyHash[0:20]`，直接门限创世（`0x04`）使用 `SHA256(0x02 || U8(M) || U8(N) || sortedKeyHashes)[0:20]`。该永久标识确定性映射 60 字节 `proxyScript`，调用 `SmartAccount.verify(accountId, proof)`（强制校验 `CallingScriptHash == EntryScriptHash == proxyAddress`）；支持 `0x00` 单钥、`0x01` 原子开户（校验 `ContractManagement` 地址未占用并在 `Application` 写库前独立重验）、`0x02` 紧凑位图 M-of-N 门限证明，以及 `0x03` 双模式 AI-Agent Session Key（锁定 `validUntilBlock`、`maxFeePerTx`、单合约 `CustomContracts` 或最大嵌套深度 `3` 内的完备 Neo N3 布尔 `WitnessRules` 子作用域收敛——覆盖 `Deny`/`And`/`Or`/`ScriptHash`/`CalledByContract`/`CalledByEntry`/`Group`，含 `CalledByGuard` `CalledByContract` 外部守卫且禁止指向 `core20` 与自身 `proxyAddress`，配合 25 B 吊销墓碑以及**全部 5 类见证标签（`0x00`–`0x04`）`Runtime.CheckWitness` O(1) 快照实时存活复核**，确保同笔交易或同块内换钥、门限落地或吊销后立即剥夺权限），并支持 Witness-First `authProof == []` 入口帧主密钥自证（拒绝 `0x03` 会话与 `OracleResponse` 交易）、原子多调用批处理（`batchContractCallsScript`）与原生 `Signers[0]` GAS 代付（`buildSponsoredSigners`）。
- **原生防重放、高度一致性、内存池隔离与就地覆写计费：** 直接复用 `Transaction.Nonce` + `ValidUntilBlock`，零链上 nonce 存储；内存池与 RPC 模拟（`PersistingBlock == null`）统一按 `NextBlockIndex` 判定 `HF_PostQuantum` 与激活高度；`Header` 与 `ExtensiblePayload` 保持 `1,024 B` 预分配见证上限，`Transaction` 执行 O(1) 轨道 A/B 结构与承诺预筛（不做 GAS 前置 PQC 验签），`MemoryPool` 对每个 PQ 签名账户强制限制最多 `16` 笔已验签入池交易；`Helper.cs` 在验签前按精确 Huyao 指令费（轨道 A `7,242` / 轨道 B `17,381` 飞单位）核验 `MaxVerificationGas`（`1.5 GAS`）预算；`0x58`/`0x5B` 待生效提案与恢复请求均采用就地覆写，仅按净扩容字节差计存储费。

### 五大签名域与四组 O(1) 单调失效计数器

| 签名域 | 前像长度 | 绑定上下文与计数器 | 用途 |
| --- | ---: | --- | --- |
| `Dnative` | `37 B` | `networkMagic`、`raw32(tx.Hash)`、`schemeId` | 轨道 A 无状态 `CheckSigGeneric` 交易见证 |
| `DsaTx` (`NeoSA/Tx`) | `101 B` | `networkMagic`、`core20`、`accountId`、`epoch`、`rosterGen`、`raw32(tx.Hash)` | 轨道 B `0x00` / `0x01` (`0,0`) / `0x02` / `0x03` / `0x04` (`0,0`) 交易见证 |
| `DsaAdmin` (`NeoSA/Admin`) | `105 B` | `epoch`、`rosterGen`、`actionTag` (`0x01..0x08`)、`payloadHash32` | 原址换钥、门限提案、会话授权 (`sessionEpoch`)、守护人配置 (`guardianGen`) 与紧急取消 |
| `DsaGuardian` (`NeoSA/Guardian`) | `108 B` | `epoch`、`guardianGen`、`actionTag = 0x01`、`payloadHash32` | 守护人法定人数发起延迟社交恢复 (`initiateRecovery`) |
| `DsaMsg` (`NeoSA/Msg`) | `134 B` | `epoch`、`rosterGen`、`SHA256(appDomain)`、`payloadHash32` | 只读 ERC-1271 `verifyMessage` 与链下 dApp 登录挑战 |

| `0x51`（`67 B`）中的 64 位计数器 | 触发递增操作 | O(1) 立即作废范围 |
| --- | --- | --- |
| `epoch` | `bootstrapAccount` (`-> 1`)、`rotateCustody`、`applyThreshold`、`finalizeRecovery` | 所有历史托管/门限签名（`DsaTx` / `DsaAdmin` / `DsaMsg`）、全部旧代际会话密钥与挂起提案/恢复 |
| `rosterGen` | 直接门限创世（初始为 1）、`proposeThreshold`（覆写已有 `0x58` 时）、`applyThreshold`、`cancelThreshold`、`finalizeRecovery` | 已取消或被覆写的门限提案、旧代交易、管理与消息签名及会话密钥 |
| `sessionEpoch` | `revokeAllSessions` | 账户下全部活跃 `0x59` AI-Agent 会话密钥及所有尚未上链的旧 `GrantSession` (`0x04`) 签名 |
| `guardianGen` | `setGuardians`、`initiateRecovery`、`cancelRecovery` | 旧 `setGuardians` (`0x06`) 签名与旧 `DsaGuardian` 守护人恢复签名（封堵取消或过期后的重放） |

## 账户身份与日常密钥

轨道 A 的 39 B 脚本承诺方案与公钥。更换其中任一项时，用户需要新的地址。SmartAccount 的 60 B 代理绑定原始账户 ID。更换托管密钥、调整门限或完成恢复后，收款地址保持不变。

新建可换钥账户默认由 SmartAccount 管理和鉴权。首次交易的 `0x01` 见证携带算法号、公钥和签名，入口调用 `bootstrapAccount` 登记密钥。后续单签见证只推入 `0x00 ‖ rawSig`，节点从当前账户和合约密钥表读取算法及公钥。ML-DSA-65 的调用脚本由 5,266 B 降至 3,313 B。轨道 A 的无状态账户仍使用独立的 39 B 验证脚本。

新单钥账户可选择 `neo-sa-origin/v1`。钱包用专用 ML-DSA-65 子密钥开户，在同一笔交易中换入独立的日常密钥。确认交易成功和当前权限后再收款。助记词与附加口令可用于定位账户，不能代替独立签名器。换到同算法的另一把密钥也不能消除该算法整体失效的影响。

### 地址、鉴权和钱包分工

| 层次 | 输入及处理 | 换钥后 |
|---|---|---|
| 身份 | 原始 `accountId` 决定 60 B 代理脚本，脚本哈希决定收款地址 | 账户标识、脚本及地址均不变 |
| 授权 | `0x51` 控制记录指定模式、当前权限及代际。单钥模式按密钥哈希查 `0x60` | 当前密钥引用和代际更新，历史登记不授予权限 |
| 钱包 | 根据网络和原始标识查询实时状态，再选择签名器 | 原账户继续显示，签名器需与实时权限匹配 |

[查看单钥鉴权架构图](SA-WALLET-EXPERIENCE.zh-CN.md#地址和鉴权如何分工)。

## 授权策略

可扩展 `0x01..0xFF`（`1..255`）敏捷空间下的签名算法选择（基线 profile 定义 `01`–`07`）、单钥/M-of-N 门限策略以及 `Signers[0]` GAS 付款人三者完全独立：
- **原址换钥（`rotateCustody`）：** 统一 Mode 0/Mode 1 授权权威（Mode 0 用旧托管单钥 `0x00`，Mode 1 统一要求现行 `0x02` M-of-N 法定人数）联合新公钥签署 `DsaAdmin(Rotate)`，`epoch += 1` 原子切换，零双活窗口且 O(1) 作废全部旧代际 Session Key，收款地址永久不变。
- **内置 M-of-N 门限（`proposeThreshold` / `applyThreshold` / `cancelThreshold`）：** 支持最多 10 名跨家族成员（ECDSA + PQ 混合）并强制校验最坏子法定人数可表达性；凭借紧凑位图 `0x02` 直接使用 N3 `67,072 B` 见证上限，原生支持 **10-of-10 ML-DSA-65**（`33,096 B`）。测试配置下 **8-of-10 SLH-DSA-SHA2-128s**（`62,854 B`）也符合长度上限，该算法首发保留，须单独激活。变更全部走活跃模式权威（自付场景推荐入口帧 `authProof = []` 默认路径）并经 Neo N3 Policy 块时间间隔校准的延迟窗口（`40,320` 块下限、`3 s` 主网为 `201,600` 块）后无许可落地。
- **钱包、互操作与硬件安全规范：** 见 [PQ Keystore 标准](../protocol/neps/nep-pq-keystore.md)（节点零 PQ 密钥存储、严禁将 PQ 种子放入 NEP-2）、[客户端与 dApp 互操作标准](../protocol/neps/nep-smartaccount-client-interop.md)（每次开户/换钥强制备份 `(accountId, receivingAddress)`、链下登录强制实时查 `getAccount`、`AgentPolicyGuard` 组合、以及托管与守护人同时满足 $N_{\text{classic}} < M$ 才可标为抗量子保护）与 [硬件签名器标准](../protocol/neps/nep-pq-hardware-signer.md)。

## 证据与启用

详见[验证与门槛](engineering/VERIFICATION-AND-GATES.md)与[开放边界台账](SA-NATIVE-OPEN-BOUNDARIES.json)，明确区分本仓库已通过的确定性测试与 Rocq 9.0.1 形式化证明，以及仍待外部决策的硬分叉、多验证人演练与硬件签名器门槛。
