# 智能账户见证诊断话术（Witness-First，非共识）

[English](SA-WITNESS-DIAGNOSTICS.md) · [索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

本文件收录钱包预检与 Witness 诊断提示原则，不属于共识规则，也不新增共识错误码。

## Witness 诊断话术

调用 `getProtocolInfo()` 前核对 `getversion`、`getblockhash(0)` 与 `getcontractstate`。v1 返回 9 项，索引 6 为 `schemeStatuses`（7 至 255 对），索引 7 为 `storagePrice`，索引 8 为 `baseCpuUnits`。每次报价重新读取价格。若发现失败或网关返回 `activationHeight = -1`，暂停账户操作。
- **60 B SmartAccount 代理：** 核对单推 `proofBlob`（`0x00` 单钥、`0x01` 开户、`0x02` 位图门限、`0x03` 作用域会话密钥）与剩余费用预算 `NetworkFee - byte/attr` 是否覆盖真实 `estimateProxyWitnessFee`（`System.Contract.Call` + `BaseCpuUnits` + `verificationCpuUnits` + `17,381` Huyao 飞指令费，受 `MaxVerificationGas = 30 GAS`（`3,000,000,000` datoshi）约束）。

当节点拒绝交易而本地缺乏同高度 `getProtocolInfo()` / `getSchemeInfo(schemeId)` 佐证时，保留原始拒绝原因并提示“节点拒绝，具体原因未核实”，严禁擅自降级算法或重签其他方案。
