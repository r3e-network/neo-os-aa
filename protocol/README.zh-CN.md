# Neo N3 SmartAccount 与后量子协议（Witness-First）

[English](README.md) · [规范草案](NEO_SmartAccount_Protocol.md) · [参数表](profile.json) · [原生 ABI](smartaccount-native.abi.json) · [NEP 提交件](neps/README.md)

**协议 / ABI `1` · 记录 Schema `1` · 默认 PQC `ML-DSA-65 (0x04)` · 跨家族纯哈希候补 `SLH-DSA-SHA2-128s (0x07)`**

## 账户身份与日常密钥

传统账户的 40 B 单签脚本内嵌 P-256 公钥。原生后量子账户使用 39 B 通用脚本承诺算法和公钥。两者都能直接付款，换钥会改变地址。SmartAccount 的 60 B 代理脚本绑定账户标识，也可从开户就用 ML-DSA-65，换钥保留地址。三类账户均可作为 `Signers[0]` 自付 GAS。

新单钥账户可选择 `neo-sa-origin/v1`。钱包用专用 ML-DSA-65 子密钥开户，在同一笔交易中换入独立的日常密钥。确认交易成功和当前权限后再收款。助记词与附加口令可用于定位账户，不能代替独立签名器。换到同算法的另一把密钥也不能消除该算法整体失效的影响。

[钱包与恢复](../docs/SA-WALLET-EXPERIENCE.zh-CN.md) · [八份 NEP 评审索引](https://github.com/neo-project/proposals/issues/245)

### 换钥前的确认

以 ML-DSA-65 为例，原生付款的完整见证是 5,311 B，单钥 SmartAccount 开户为 5,330 B，日常付款为 3,377 B。换钥会取消待处理的门限提案和恢复请求。执行门限或完成恢复会取消另一项。详见[状态转换](NEO_SmartAccount_Protocol.md#45-规范性多维账户状态机与并发干扰矩阵req-sa-sa-004)和[钱包确认说明](../docs/SA-WALLET-EXPERIENCE.zh-CN.md)。

## 为什么 Witness-First 真正扎根于 Neo N3

早期的原型方案仍套着一层 ERC-4337 外壳（13 字段 `UserOperation`、`executeUserOp`、`validateUserOp`、链上 `0x56` nonce 表、单目标限制和 9 个签名域）。以太坊需要这层外壳是因为 EOA 验证阶段不能跑代码且没有原生手续费代付。

而 Neo N3 **在共识层原生具备**：
1. **`Signers[0]`（`tx.Sender`）原生支付 GAS** —— 天然赞助代付，无需 `EntryPoint`。
2. **`Signers[i].Scopes`（`WitnessScope`）** —— `None`、`CalledByEntry`、`CustomContracts`、`CustomGroups`、`WitnessRules` 原生隔离权限。
3. **`TriggerType.Verification` + `Contract.verify()`** —— 见证验证本就是一级可编程授权。
4. **`Transaction.Nonce` + `ValidUntilBlock` + dBFT 单块终局** —— 无账户级顺序 nonce 依赖防重放，免除链上 nonce 存储费用。

由于协议尚在设计与验证阶段、没有任何已上线包袱，SmartAccount 彻底移除 ERC-4337 外壳，收敛为极简、强大、直根于 Neo N3 本身的两层 **Witness-First** 架构：

| 维度 | 旧版包裹模型（ERC-4337 风格） | SmartAccount Witness-First（Neo N3 原生架构） |
|---|---|---|
| 交易模型 | 13 字段 `UserOperation` + `executeUserOp` | 原生 Neo N3 `Transaction v0` + `SmartAccount.verify(accountId, proof)` |
| 脚本能力 | 单目标单方法 | **任意 N3 脚本**（批转、DeFi 组合调用、NEO 投票、领 GAS） |
| 防重放 | 链上 `0x56 ‖ a20 ‖ ns32` 存储表（付 GAS） | 原生 `Transaction.Nonce` + `ValidUntilBlock`（**免除链上存储费、无账户级顺序 nonce 依赖**） |
| ML-DSA 门限上限 | **4-of-10**（被 16 KiB 序列化卡死） | **10-of-10**（33,096 B / 0.806 GAS < 1.5 GAS `MaxVerificationGas`） |
| SLH-DSA 门限上限 | 放不下 2-of-3 | **8-of-10**（62,854 B / 1.278 GAS < 67,072 B 见证上限） |
| 签名域 | 9 + 1（`Dnative5`） | **5 个**（`Dnative`、`DsaTx`、`DsaAdmin`、`DsaGuardian`、`DsaMsg`） |
| Native ABI | 19 方法 / 7 事件 / 19 字段发布表 | **23 方法 / 13 事件** / 双模式 AI 会话 + `getTxSessionKey` + `revokeAllSessions` + 社交恢复 + `verifyMessage` + `getAccount` / `getProtocolInfo` |
| 操作解码费 | 每次入口额外收 `4,096` CPU | **0** 额外解码费 |

## 目录清单

- [`NEO_SmartAccount_Protocol.md`](NEO_SmartAccount_Protocol.md) — 完整规范正文（含全部 `REQ-SA-*` 编号）。
- [`profile.json`](profile.json) — 机器可读参数表（`JCS = 1,627 B`，`profileDigest = 66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6`）。
- [`smartaccount-native.abi.json`](smartaccount-native.abi.json) — 封闭的 23 方法 / 13 事件原生 ABI。
- [`requirements.json`](requirements.json) — 稳定需求注册表（`16` 个域共 `55` 条需求）。
- [`gen_vectors.py`](gen_vectors.py) 与 [`vectors.json`](vectors.json) — 确定性黄金向量生成器与向量表。
- [`verify_protocol.py`](verify_protocol.py) — 独立离线校验套件（RFC 8785 指纹、NeoVM 字节码、向量复算、ABI 一致性、需求锚点与 NEP-1 合规检查）。
- [八份 NEP 草案](neps/README.md)已分别提交独立讨论与草案 PR，见[上游评审索引 #245](https://github.com/neo-project/proposals/issues/245)。运行 `python -X utf8 -B -m unittest protocol.test_nep_publication` 核对本地提案。
