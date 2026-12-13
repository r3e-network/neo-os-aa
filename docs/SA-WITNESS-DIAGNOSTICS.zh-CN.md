# 智能账户见证诊断话术（Witness-First，非共识）

[English](SA-WITNESS-DIAGNOSTICS.md) · [索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

本文件收录钱包预检与 Witness 诊断提示原则，不属于共识规则，也不新增共识错误码。

## Witness 诊断话术

仅当原始 `Transaction` 完整、目标高度已知，且客户端已通过 `getProtocolInfo()`（10 元组，含 `pqWitnessHeight`、`schemeStatuses` 与实时 `storagePrice`）与 `getSchemeInfo(schemeId)` 核对网络状态后，钱包才可给出结构化超限或资格诊断：
- **轨道 A（39 B 原生统一模板）：** 核对 `height >= pqWitnessHeight`、三项式 `InvocationScript` 精确长度（`01/02`: 102 B、`04`: 5,268 B、`07`: 7,894 B，总上限 `67,072 B`）、目标高度上该方案是否为 `Active` 或 `Retiring`，以及费用预算是否覆盖 `verificationCpuUnits` 加 `7,242` Huyao 飞指令费。
- **轨道 B（60 B SmartAccount 代理）：** 核对单推 `proofBlob`（`0x00` 单钥、`0x01` 开户、`0x02` 位图门限、`0x03` 作用域会话密钥）与剩余费用预算 `NetworkFee - byte/attr` 是否覆盖真实 `estimateProxyWitnessFee`（`System.Contract.Call` + `BaseCpuUnits` + `verificationCpuUnits` + `17,381` Huyao 飞指令费，受 `MaxVerificationGas = 1.5 GAS` 约束）。

当节点拒绝交易而本地缺乏同高度 `getProtocolInfo()` / `getSchemeInfo(schemeId)` 佐证时，保留原始拒绝原因并提示“节点拒绝，具体原因未核实”，严禁擅自降级算法或重签其他方案。
