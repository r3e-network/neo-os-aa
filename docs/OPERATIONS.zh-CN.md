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

注册表、SmartAccount 和 Paymaster 统一配置 `HF_Iara` 高度 H。省略时沿用历史规则，显式 0 表示创世部署。内存池按下一候选块高度准入，重放按原块高度判断。账户见证要求已提交的父状态包含服务。若在 H 首次部署，通常从 H + 1 才能开户。

若在 H + 1 确认计划，且条款允许，最早 H + 2 才能使用。调用 `getProtocolInfo()` 前核验 `getversion`、`getblockhash(0)` 与 `getcontractstate`。v1 返回 9 项，索引 6 至 8 依次为 `schemeStatuses`、`storagePrice` 和 `baseCpuUnits`。每次报价都要刷新价格。若发现过程失败或网关返回 `activationHeight = -1`，应停止账户操作。
