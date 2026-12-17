# SmartAccount 抗量子路线图

[English](SA-PQ-ROADMAP.md) · [索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

## 目标与范围

传统账户的 40 B 单签脚本内嵌 P-256 公钥。后量子账户从首次付款起就使用 60 B SmartAccount 脚本。更换密钥或算法时，原账户标识和收款地址保持不变。
1. **SmartAccount 原生单例**。注册表、SmartAccount 和 Paymaster 统一配置 `HF_Iara` 高度 H。省略时沿用历史规则，显式 0 表示创世部署。内存池按下一候选块高度准入，重放按原块高度判断。账户见证要求已提交的父状态包含服务。若在 H 首次部署，通常从 H + 1 才能开户。 启用 `bootstrapAccount`、原址换钥 `rotateCustody`、共享公钥表 `0x60` 以及内置 M-of-N 钥匙门限（`proposeThreshold` / `applyThreshold` / `cancelThreshold`，按 Policy 校准延迟，15 秒时 40,320 块，3 秒时 201,600 块）。

## 交易验签与支出检查

| 账户服务 | Verification 检查项 | Application 权限边界 |
|---|---|---|
| `SmartAccount.verify` | 强校验 `EntryScriptHash == proxyAddress`，解析 `0x00`/`0x01`/`0x02`/`0x03`/`0x04` `proofBlob`（含三模式 `DirectContract`/`CalledByGuard`/`BoundCall` 与 `maxFeePerTx` 封顶），先计费再验 `DsaTx`（101 B）；`getTxSessionKey` 向 Layer-2 守卫暴露会话身份；`verifyMessage` 验 `DsaMsg`（134 B） | `bootstrapAccount` 写前重验 `0x01` 或 `0x04`；管理方法（`rotateCustody`/`proposeThreshold`/`cancelThreshold`/`grantSessionKey`/`revokeSessionKey`/`revokeAllSessions`/`setGuardians`/`cancelRecovery`）统一按当前模式权威验 `DsaAdmin`（105 B）；`initiateRecovery` 验 `DsaGuardian`（108 B）；业务脚本按原生 N3 作用域执行 费用证明 `0x05` 只授权计划结算。 |

## 演进阶段与跨家族算法多样性

- `HF_Iara` 启用 `01`、`02`（ECDSA）、`03`（UOV-Is-pkc）、`04`（ML-DSA-65）、`08`（SQIsign-I p324_3）和 `09`（Falcon-padded-1024）。`05`、`06`、`07` 保留。
- **纯哈希跨家族储备（`07` SLH-DSA-SHA2-128s）：** NIST FIPS 205 无状态纯哈希签名（32 B 公钥 / 7,856 B 签名）已在 `CryptoLib.PostQuantum.cs` 集成并首发 Reserved，经硬分叉激活后可消除单一格密码假设风险，原生最高支持 8-of-10（`62,854 B` / `1.278 GAS`）。
- **SDK 与钱包安全契约：** 使用 `@r3e-network/neo-smart-account/native` 的 `discoverAccount`、`rotateDigest`、`proposeThresholdDigest`、`cancelThresholdDigest`、`grantSessionDigest`、`revokeSessionDigest`、`messageDigest`、`createPostRotationBackupRecord`、`buildOffchainLoginChallenge` 与 `checkPqQuorumCompleteness`。

## 未决事项与当前状态

[开放边界台账](SA-NATIVE-OPEN-BOUNDARIES.json)中的全部 8 项上线门槛（维护方接受、公网硬分叉、链上回读、C#/NeoVM 形式化精化、内存池最坏资源压测、三项多验证人实战演练、硬件钱包接入、Reserved 算法启用审查）均保持 OPEN，详见[验证与门槛](engineering/VERIFICATION-AND-GATES.md)。
