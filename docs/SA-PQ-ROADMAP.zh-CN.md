# SmartAccount 抗量子路线图

[English](SA-PQ-ROADMAP.md) · [索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

## 目标与范围

Neo N3 在 `HF_PostQuantum` 下并行推进两条互不冲突的升级轨道：
1. **轨道 B — SmartAccount 原生单例：** 要求开启 `SmartAccountEnabled` 且满足 `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`，且 `H_SA >= HF_PostQuantum`。启用 `bootstrapAccount`、原址换钥 `rotateCustody`、共享公钥表 `0x60` 以及内置 M-of-N 钥匙门限（`proposeThreshold` / `applyThreshold` / `cancelThreshold`，按 Policy 校准延迟，15 秒时 40,320 块，3 秒时 201,600 块）。
2. **轨道 A — 原生统一抗量子见证（`System.Crypto.CheckSigGeneric`）：** 由 `PostQuantumWitnessHeight >= HF_PostQuantum` 独立开启，原生后量子账户无需开通 SmartAccount 即可用 39 B 无状态模板支出。

## 两条路径的验签与支出检查

| 轨道 | Verification 检查项 | Application 权限边界 |
|---|---|---|
| 轨道 A（`CheckSigGeneric`） | 自三项式 `InvocationScript` 解析 `schemeId`、`pk`、`sig`，校验 `SHA256(U8(schemeId) ‖ pk) == commitment`，验签**前**先扣 `VerificationCpuUnits(id)`，再验 37 B `Dnative` | 完整原生 N3 `WitnessScope` |
| 轨道 B（`SmartAccount.verify`） | 强校验 `EntryScriptHash == proxyAddress`，解析 `0x00`/`0x01`/`0x02`/`0x03`/`0x04` `proofBlob`（含双模式 `DirectContract`/`CalledByGuard` 与 `maxFeePerTx` 封顶），先计费再验 `DsaTx`（101 B）；`getTxSessionKey` 向 Layer-2 守卫暴露会话身份；`verifyMessage` 验 `DsaMsg`（134 B） | `bootstrapAccount` 写前重验 `0x01` 或 `0x04`；管理方法（`rotateCustody`/`proposeThreshold`/`cancelThreshold`/`grantSessionKey`/`revokeSessionKey`/`revokeAllSessions`/`setGuardians`/`cancelRecovery`）统一按当前模式权威验 `DsaAdmin`（105 B）；`initiateRecovery` 验 `DsaGuardian`（108 B）；业务脚本按原生 N3 作用域执行 |

## 演进阶段与跨家族算法多样性

- **首发 Active（`01`、`02`、`04`）：** ECDSA + NIST FIPS 204 ML-DSA-65 在 `HF_PostQuantum` 基线启用，凭借紧凑位图 `0x02` 原生支持 10-of-10 ML-DSA-65（`33,096 B` / `0.806 GAS`）。
- **纯哈希跨家族储备（`07` SLH-DSA-SHA2-128s）：** NIST FIPS 205 无状态纯哈希签名（32 B 公钥 / 7,856 B 签名）已在 `CryptoLib.PostQuantum.cs` 集成并首发 Reserved，经硬分叉激活后可消除单一格密码假设风险，原生最高支持 8-of-10（`62,854 B` / `1.278 GAS`）。
- **SDK 与钱包安全契约：** 使用 `@r3e-network/neo-smart-account/native` 的 `discoverAccount`、`rotateDigest`、`proposeThresholdDigest`、`cancelThresholdDigest`、`grantSessionDigest`、`revokeSessionDigest`、`messageDigest`、`createPostRotationBackupRecord`、`buildOffchainLoginChallenge` 与 `checkPqQuorumCompleteness`。

## 未决事项与当前状态

[开放边界台账](SA-NATIVE-OPEN-BOUNDARIES.json)中的全部 8 项上线门槛（维护方接受、公网硬分叉、链上回读、C#/NeoVM 形式化精化、内存池最坏资源压测、三项多验证人实战演练、硬件钱包接入、Reserved 算法启用审查）均保持 OPEN，详见[验证与门槛](engineering/VERIFICATION-AND-GATES.md)。
