# 在四个 Neo Express 验证节点核对单钥退回提案

## 验收条件

用三把新生成的 ML-DSA-65 密钥直接开立 2-of-3 门限账户。按 `keyHash` 升序排列后，只由第二、第三把密钥签署开户和后续提案。第一把密钥是后备托管密钥，本次不提供签名。

1. 四个节点都应确认同一笔 `0x04` 开户交易，账户处于门限模式，版本为 `epoch=1, rosterGen=1`。
2. 两名签署人用 `0x02` 交易见证直接调用 `proposeThreshold(accountId, expiry, 0, [custodyKeyHash], [])`。交易包含唯一后备密钥哈希。节点执行应为 `HALT`，发出 `ThresholdProposed`。
3. 比较四个节点的区块哈希、交易原始字节、执行回执和待定记录。事件编号与链下计算的 `DsaAdmin(ProposeThreshold)` 相等，待定记录包含相同编号、准确的窗口和唯一目标。账户地址、控制版本与已生效的 2-of-3 名单保持原样。

本用例只覆盖正式时锁到期前的提案。它不改变等待期，不推进到生效高度，不替代 `applyThreshold` 的原生边界测试。

## 2026-12-13 验证记录

环境为 .NET SDK 10.0.116、Neo Express 3.10.1、Node.js 24.15.0。使用隔离的内核源码副本和离线依赖，按锁文件构建 Release。原生覆盖层和测试工程均为零警告、零错误。四个本地验证节点分别核对区块与执行结果。每轮独立建链，区块间隔为 1 秒。

| 核对项 | 实测结果 |
| --- | --- |
| 既有治理回归 | 高度 4 开户，5 设置守护人，6 提交门限提案，7 发起恢复，8 换钥。四节点确认先取消门限、再取消恢复、最后换钥。 |
| 原退回规则对照 | 高度 4 直接开立 2-of-3 成功。指定唯一后备密钥的提案在应用执行阶段返回 `FAULT / SA_THRESHOLD_INVALID`。 |
| 当前退回规则 | 高度 4 直接开立 2-of-3 成功，高度 5 提交提案返回 `HALT`。四节点确认相同的待定目标，执行窗口为闭区间 `[604805, 1209605]`。 |

退回规则对照与当前构建使用同一份 `Transaction.cs` 和相同测试脚本。对照只将原生覆盖层中的 `SmartAccount.Governance.cs` 与 `SmartAccountRecords.cs` 还原为 `9291845cf2339fd3fc9ac837c2243cc3b33584b0` 的版本。既有治理回归先于传统交易错误码顺序调整执行，故单列该轮二进制。

| `Neo.dll` 所属构建 | SHA-256 |
| --- | --- |
| 既有治理回归 | `6a3630c8b580fed39715bd49071c5553179c5d8bf8822886846f0bcd67ad58f2` |
| 原退回规则对照 | `f9f3833ec109c72a4febfcacefa3f056da0d2c40211e688acbab6b1a54196842` |
| 当前退回规则 | `1b2835b686c6fb09473b169f4a9e88f75573b04c1135a4c526149a364b2f112f` |

当前构建的开户交易为 `0xc7068988e7e71cf267b4e13458ce6dbac7c188ed3e682a98f7cdcac0cd9b434b`，退回提案交易为 `0xf95c4da2e875100a1bbdf7341129535c7eb92ca57d3ecea8362a4ad42e2f688a`。这两个哈希用于标识此次临时链运行，公开网络无法查询。两笔交易均由第二、第三把密钥联签。第一把密钥没有参加签名，提案入链后仍只是后备密钥。

## 重跑

按 [Neo Express 本地测试说明](../../tests/localchain/README.md) 准备 Release 编译产物、SDK 依赖及本地源码。仅在一次性测试网络执行。

```powershell
node --test tests/localchain/neo-express-governance.integration.cjs
node --test tests/localchain/neo-express-custody-target.integration.cjs
```

第一个用例检查并行治理请求与换钥取消顺序。第二个用例独立建链，检查签名人明确指定的退回目标。每次运行使用新网络与新测试密钥，交易哈希随之变化。临时运行目录由测试宿主清理。
