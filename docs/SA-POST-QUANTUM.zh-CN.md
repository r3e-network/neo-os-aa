# SmartAccount 抗量子签名设计

[English](SA-POST-QUANTUM.md) · [索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

## 算法与用户选择

SmartAccount 在可扩展的 `0x01..0xFF`（`1..255`）O(1) `CryptoLib` 描述符注册表架构内优先分配 `01`–`07` 跨密码学家族编号空间，支持声明式 `Retiring` 硬分叉生命周期与`getProtocolInfo()` 中可扩展的 `schemeStatuses` 列表，使未来新抗量子算法无需重写协议即可接入：
- **`HF_PostQuantum`首发 Active：** `01`（`secp256r1`，ECDSA，33 B / 64 B / 32,768 CPU）、`02`（`secp256k1`，ECDSA，33 B / 64 B / 32,768 CPU）、`04`（`ML-DSA-65-pure` FIPS 204，格密码，1,952 B / 3,309 B / 262,144 CPU）。
- **首发 Reserved（状态 `0`）：** `03`（`UOV-Is-pkc`，多变量，66,576 B / 96 B / 524,288 CPU）、`05`（`FN-DSA-512-reserved`）、`06`（`Falcon-padded-512`，格密码，897 B / 666 B / 524,288 CPU）、`07`（`SLH-DSA-SHA2-128s-pure` FIPS 205，纯 SHA-256 哈希，32 B / 7,856 B / 524,288 CPU）。

编号 `05` 永久保留。`03`、`06` 和 `07` 首发不可登记或验签，须在完成[开放门槛台账](SA-NATIVE-OPEN-BOUNDARIES.json)四项审查后随硬分叉启用；当首选 PQ 方案不可用时严禁静默降级。

## Neo N3 双轨迁移架构

本升级只升级数字签名与交易授权，不加密交易载荷：
- **轨道 A（原生统一抗量子见证）：** 39 B 模板 `0C 20 ‖ keyHash(schemeId, pk) ‖ 41 ‖ 2D 9C 41 32`（`System.Crypto.CheckSigGeneric`）+ 三项式 `InvocationScript`，签 37 B `Dnative`，全无状态不读登记表（`01/02` 102 B、`04` 5,268 B、`07` 7,894 B）。
- **轨道 B（SmartAccount 原生代理）：** 60 B `proxyScript(accountId)` 调用 `SmartAccount.verify(accountId, proof)`，支持 `0x01` 单钥与 `0x04` 直接门限创世开户（零初始延迟）、原址 `rotateCustody`、异构 ECDSA+PQ 混合 M-of-N 门限（紧凑位图 `0x02` 原生支持 **10-of-10 ML-DSA-65** `33,096 B` / `0.806 GAS` 与 **8-of-10 SLH-DSA-SHA2-128s** `62,854 B` / `1.278 GAS`，支持 `hybridCoAuth` 5 级分类）、通用作用域委托 / `PolicyGuard`（`0x03`）与通用消息验签 `verifyMessage`（`DsaMsg`）。

## 激活高度与共识边界

三层解耦激活：Layer 0（`HF_PostQuantum`）初始化密码算法注册表，轨道 A（`PostQuantumWitnessHeight >= HF_PostQuantum`）独立开关无状态原生统一 PQ 见证而不依赖 `SmartAccountEnabled`，轨道 B（`SmartAccountEnabled` / `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`，且 `H_SA >= HF_PostQuantum`）独立启用 SmartAccount。整笔交易上限保持 `102,400 B`，见证 Invocation 上限 `67,072 B`，单交易验证费上限 `MaxVerificationGas = 1.5 GAS`。dBFT 验证人共识消息（`ExtensiblePayload` `1,024 B`）留在独立后续轨道。

## 费用与体积实测

使用 ML-DSA-65 时，原生后量子付款的完整见证为 5,311 B，代理单钥开户为 5,330 B，后续单签为 3,377 B。两种日常付款相差 1,934 B，已包含验证脚本和两个长度前缀。同一 SmartAccount 开户与日常单签相差 1,953 B，对应算法号和已登记公钥。参见[钱包对照表](SA-WALLET-EXPERIENCE.zh-CN.md)及换钥前的确认说明。下列预留算法的登记费仅为容量估算。

`registerKey` 按真实 37 B 数据库键计费 `(37 + 1 + len(pk)) * StoragePrice`（以 100,000 datoshi/B 计：`01/02` = **0.071 GAS**、`04` ML-DSA-65 = **1.990 GAS**、`07` SLH-DSA = **0.070 GAS**、`03` UOV = **66.614 GAS**、`06` Falcon = **0.935 GAS**）；彻底取消操作解码附加费。

## keystore 与助记词备份

依据 [PQ Keystore 标准](../protocol/neps/nep-pq-keystore.md)，钱包采用 BIP39 24 词助记词 + SHAKE256 平坦域分隔派生 `ξ(schemeId, account, index)` 并向可扩展 `1..255`（`0x01..0xFF`）未来 PQ 方案开放（`03/04/07` 及未来 PQ 方案存 32 B 种子，`06` 存完整展开私钥）；`neo-pq-keystore` 使用 Argon2id + AES-256-GCM，严禁进入 NEP-2。[硬件签名器标准](../protocol/neps/nep-pq-hardware-signer.md)同时支持多方案与混合 `coSignatures` 固件清单验签。

## 实际验证覆盖

`CryptoLib.PostQuantum.cs` 已接入 Bouncy Castle `MLDsaSigner`（FIPS 204）与 `SlhDsaSigner`（FIPS 205）（并保持轨道 A/B 一致的 `KeyValidator` 与单账户入池 `16` 笔 PQ 配额），在全量 NeoVM C# 测试（`1,576/1,576` 通过，含三层解耦激活、统一 `keyHash`、`0x04` 门限创世、`0x12`/`0x80` 未来 PQ 敏捷性与 `WitnessRules` 委托子作用域实测）与 Node.js（`@noble/post-quantum` 与 Node 24+ 内置 `node:crypto`，SDK `44/44` 通过，含动态未知 `> 7` 算法 fail-closed `Unknown` 与 `Retiring` 外发迁移前置校验）完成跨语言实测验签。
