# SmartAccount 运行与验证

[English](OPERATIONS.md) · [索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

## 本地验证

从仓库根目录执行（需 Python 3.11+、.NET 10 SDK 与 Node.js 22.12+）：

```sh
python protocol/verify_protocol.py
python scripts/check_native_smartaccount_abi.py
python scripts/check_requirement_ids.py
python scripts/native_purity.py
python scripts/native_source_budget.py
dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release -p:WarningsNotAsErrors=NU1903 --nologo
node scripts/sync-frontend-docs.mjs --check
node --test tests/localchain/native-rpc-transport.test.mjs
```

另在 `sdk/js/` 下执行 `npm run build && npm test && npm run types:check && npm run test:package`，在 `frontend/` 下执行 `npm test && npm run build`，并执行 `python -m unittest discover -s formal -p 'test_*.py'`。安装 `coqc` 和 `coqchk` 后，运行 `python formal/verify.py --model-only`。编译指令对照另行执行，见[形式化复现](../formal/README.md)。

## 生成文件与固定版本

本次预发布修订要同时核对版本、`DsaAdminReturnToSingle` 向量和参数指纹。指纹仅覆盖参数。节点、钱包和签名端配套更新。预发布测试数据在新网络重建，弃用空目标提案、旧请求编号和相应取消签名。已有网络须单独制定激活与重放方案。

保持 `protocol/NEO_SmartAccount_Protocol.md`、`protocol/profile.json`、`protocol/smartaccount-native.abi.json` 与 `tests/fixtures/native-smartaccount.manifest.json` 严格同步；修改文档后运行 `node scripts/sync-frontend-docs.mjs` 并以 `--check` 校验零漂移。

## 算法迁移

`Retiring` 允许已有签名按协议验证。发生算法信任事件时，先区分历史开户凭据与仍具授权的凭据。记录网络、块高、方案状态与受影响角色，暂停使用不可信方案的新开户和授权。详见[开户与算法边界](SECURITY.zh-CN.md)。

## 证据边界

`HF_PostQuantum` 启用算法表。`SmartAccountEnabled` 为真时，`H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`，显式高度不得早于分叉高度。关闭服务时省略账户激活高度。激活前沿用原交易规则，从 H_SA 起仅合格的 SmartAccount 交易可使用扩展调用脚本上限。交易池按下一块高度检查，重放按区块本身的高度检查。 调用 `getProtocolInfo()` 前核对 `getversion`、`getblockhash(0)` 与 `getcontractstate`。v1 返回 9 项，索引 6 为 `schemeStatuses`（7 至 255 对），索引 7 为 `storagePrice`，索引 8 为 `baseCpuUnits`。每次报价重新读取价格。若发现失败或网关返回 `activationHeight = -1`，暂停账户操作。
