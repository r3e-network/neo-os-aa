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

保持 `protocol/NEO_SmartAccount_Protocol.md`、`protocol/profile.json`、`protocol/smartaccount-native.abi.json` 与 `tests/fixtures/native-smartaccount.manifest.json` 严格同步；修改文档后运行 `node scripts/sync-frontend-docs.mjs` 并以 `--check` 校验零漂移。

## 算法迁移

`Retiring` 允许已有签名按协议验证。发生算法信任事件时，先区分历史开户凭据与仍具授权的凭据。记录网络、块高、方案状态与受影响角色，暂停使用不可信方案的新开户和授权。详见[开户与算法边界](SECURITY.zh-CN.md)。

## 证据边界

`HF_PostQuantum` 启用共享算法表。轨道 A 要求 `PostQuantumWitnessHeight >= HF_PostQuantum`。轨道 B 默认开启，有效高度为 `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`。显式指定的高度不得早于该硬分叉。关闭 `SmartAccountEnabled` 时须省略高度。两轨可以按任意顺序或在同一高度启用。启用前可能无法调用 `getProtocolInfo()`。若读取失败或网关返回 `activationHeight = -1`，暂停 SmartAccount 操作，独立核对轨道 A。v1 返回值固定为 10 项，其中 `schemeStatuses` 可包含 7 到 255 条记录。每次报价重新获取 `storagePrice`。当前验证覆盖与仍开放的上线门槛见[验证与门槛](engineering/VERIFICATION-AND-GATES.md)。
