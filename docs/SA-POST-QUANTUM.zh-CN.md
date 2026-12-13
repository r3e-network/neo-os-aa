# SmartAccount 抗量子签名设计

[English](SA-POST-QUANTUM.md) · [索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

## 算法与用户选择

SmartAccount 在可扩展的 `0x01..0xFF`（`1..255`）O(1) `CryptoLib` 描述符注册表架构内优先分配 `01`–`07` 跨密码学家族编号空间，支持声明式 `Retiring` 硬分叉生命周期与`getProtocolInfo()` 中可扩展的 `schemeStatuses` 列表，使未来新抗量子算法无需重写协议即可接入：
- **`HF_PostQuantum`首发 Active：** `01`（`secp256r1`，ECDSA，33 B / 64 B / 32,768 CPU）、`02`（`secp256k1`，ECDSA，33 B / 64 B / 32,768 CPU）、`04`（`ML-DSA-65-pure` FIPS 204，格密码，1,952 B / 3,309 B / 262,144 CPU）。
- **首发 Reserved（状态 `0`）：** `03`（`UOV-Is-pkc`，多变量，66,576 B / 96 B / 524,288 CPU）、`05`（`FN-DSA-512-reserved`）、`06`（`Falcon-padded-512`，格密码，897 B / 666 B / 524,288 CPU）、`07`（`SLH-DSA-SHA2-128s-pure` FIPS 205，纯 SHA-256 哈希，32 B / 7,856 B / 524,288 CPU）。

编号 `05` 永久保留。`03`、`06` 和 `07` 首发不可登记或验签，须在完成[开放门槛台账](SA-NATIVE-OPEN-BOUNDARIES.json)四项审查后随硬分叉启用；当首选 PQ 方案不可用时严禁静默降级。

## Neo N3 后量子签名与账户架构

本升级只升级数字签名与交易授权，不加密交易载荷：
- **SmartAccount 原生代理：** 60 B `proxyScript(accountId)` 调用 `SmartAccount.verify(accountId, proof)`，支持 `0x01` 单钥与 `0x04` 直接门限创世开户（零初始延迟）、原址 `rotateCustody`、异构 ECDSA+PQ 混合 M-of-N 门限（紧凑位图 `0x02` 原生支持 **10-of-10 ML-DSA-65** `33,096 B` / `0.806 GAS` 与预留算法容量估算 **8-of-10 SLH-DSA-SHA2-128s** `62,854 B` / `1.278 GAS`，支持 `hybridCoAuth` 5 级分类）、通用作用域委托 / `PolicyGuard`（`0x03`）与通用消息验签 `verifyMessage`（`DsaMsg`）。

## 激活高度与共识边界

按目标高度先判断算法是否已引入。引入前单查返回 Null，列表省略该编号。可见编号依次经历预留（0）、启用（1）、过渡（2）与完全停用（0）。过渡期可继续验证既有授权，已有成员可留任，已登记但未入选的钥匙不能补位。完全停用后保留编号供历史查询。主授权、恢复、委托、待生效变更和验证人签名须分别评估。

`HF_PostQuantum` 启用算法表。`SmartAccountEnabled` 为真时，`H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`，显式高度不得早于分叉高度。关闭服务时省略账户激活高度。激活前沿用原交易规则，从 H_SA 起仅合格的 SmartAccount 交易可使用扩展调用脚本上限。交易池按下一块高度检查，重放按区块本身的高度检查。

若在 H_SA 才首次部署，父状态尚无服务。当块合格见证已经可以使用扩展上限，首次开户通常要等到 H_SA + 1 才能通过验证。创世已部署时按实际父状态判断。

## 费用与体积实测

ML-DSA-65 单钥开户见证为 5,330 B，后续单签为 3,377 B。少传的 1,953 B 正好是一把公钥和一个算法号。两者都包含脚本长度前缀。存储、执行和交易字节费应分别估算。

`registerKey` 按真实 37 B 数据库键计费 `(37 + 1 + len(pk)) * StoragePrice`（以 100,000 datoshi/B 计：`01/02` = **0.071 GAS**、`04` ML-DSA-65 = **1.990 GAS**、`07` SLH-DSA = **0.070 GAS**、`03` UOV = **66.614 GAS**、`06` Falcon = **0.935 GAS**）；彻底取消操作解码附加费。

## keystore 与助记词备份

[密钥派生规范](../protocol/neps/nep-pq-key-derivation.md)定义如何从 BIP39 根种子、方案号、账户和密钥索引通过 SHAKE256 派生 32 B 种子。[加密容器规范](../protocol/neps/nep-pq-keystore.md)按具体算法规定备份材料。

| 算法 | 恢复所需材料 |
| --- | --- |
| `04` | ML-DSA-65 的 32 B 种子。 |
| `03` | 32 B 种子，或指向已缓存展开私钥的外部引用。 |
| `06` | 使用 `sk` 保存展开私钥，或使用 `ref` 引用该加密记录。仅有种子无法恢复。 |
| `07` | 32 B 种子，或使用 `sk` 保存 48 B 或 64 B 展开私钥。 |

上述四种方案只有 `04` 在首发配置启用。`05` 永久保留。未来算法须单独规定恢复格式。密钥容器使用 Argon2id 和 AES-256-GCM，后量子种子不得写入 NEP-2。设备能力和固件签名见[硬件签名器草案](../protocol/neps/nep-pq-hardware-signer.md)。

## 实际验证覆盖

实现使用 Bouncy Castle `MLDsaSigner` 和 `SlhDsaSigner`。首发启用 ML-DSA-65，SLH-DSA-SHA2-128s 仍为 Reserved。实现验证库不改变链上算法状态。
