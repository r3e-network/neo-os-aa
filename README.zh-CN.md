# Neo N3 SmartAccount Witness-First

**[当前规范：SmartAccount Witness-First 协议规范](protocol/NEO_SmartAccount_Protocol.md)** · **[English](README.md)** · [协议参数](protocol/profile.json) · [原生 ABI（23 方法 / 13 事件）](protocol/smartaccount-native.abi.json) · [黄金向量](protocol/vectors.json) · [NEP 提案集](protocol/neps/README.md)

## 一个地址，贯穿开户、付款和换钥

在已启用 SmartAccount 和 ML-DSA-65 的网络上，新账户可以直接用后量子签名付款。钱包从首次显示收款码起就使用同一份 60 B 验证脚本。以后更换密钥或启用门限、会话与恢复功能，地址和收款码都保持不变。

首笔付款登记算法和公钥，后续单签证明只携带标签和签名。由 `Signers[0]` 支付 GAS。

### [v1 草案变更](docs/engineering/SA-PQ-V1-DECISIONS.zh-CN.md)

- 从门限退回单钥时，提案提交 `M=0, N=1, members=[custodyKeyHash]`。发起和执行时均核对唯一目标是否为当前后备钥且仍可用。生效后单钥账户没有门限名单。
- 按候选区块高度查询算法。未来编号在引入前不可见，完全停用后仍可查到，状态为 0。
- 首笔付款要求已提交的父快照中存在账户服务。若服务在 `H_SA` 当块的 `OnPersist` 首次部署，通常最早可在 `H_SA + 1` 付款。

## 识别已有地址

两类账户都能自行转账，代付可选。下表的长度指验证脚本。

| 账户 | 验证脚本 | 换钥后 |
|---|---|---|
| 传统账户（单签） | 40 B，内嵌 P-256 公钥 | 地址改变 |
| SmartAccount 智能账户 | 60 B，绑定账户标识，登记后从链上读取当前权限 | 地址不变 |

传统账户保留原有地址，迁入 SmartAccount 需要显式转账。已登记的账户换钥无需搬迁资产。

SmartAccount 是基于 **Neo N3 原生见证机制（Witness-First）** 的智能账户与后量子认证协议。节点通过 `TriggerType.Verification` 和 `Signers[].Scopes`（`WitnessScope`）核验权限。v1 由 `Signers[0]` 支付 GAS 并逐笔签名。防重放沿用 `Transaction.Nonce`、`ValidUntilBlock` 与 dBFT 终局性，无需另存账户计数器。

[Paymaster 草案](protocol/neps/nep-smartaccount-paymaster.md)需要通过 `HF_Paymaster` 单独激活。赞助人一次授权计划，已有账户用原地址签署符合条件的应用交易。开户和迁入可选用其他计划类型。操作成功并随区块获确认后，赞助人才承担手续费。

- **算法表与账户服务** `HF_PostQuantum` 启用算法表。`SmartAccountEnabled` 为真时，`H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`，显式高度不得早于分叉高度。关闭服务时省略账户激活高度。激活前沿用原交易规则，从 H_SA 起仅合格的 SmartAccount 交易可使用扩展调用脚本上限。交易池按下一块高度检查，重放按区块本身的高度检查。
  - **SmartAccount 原生单例：** 确定性 60 字节 `proxyScript(accountId)` 调用 `SmartAccount.verify(accountId, proof)`（受 `SmartAccountEnabled` / `SmartAccountActivationHeight >= HF_PostQuantum` 门控），按 `0x00`（单钥）/ `0x01`（单钥开户）/ `0x02`（紧凑位图 M-of-N 门限）/ `0x03`（双模式通用作用域委托 / `PolicyGuard`：`DirectContract`/`CalledByGuard` + 最大嵌套深度 `3` 内完备 Neo N3 布尔 `WitnessRules` 子作用域收窄 + `maxFeePerTx` + `getTxSessionKey` + `revokeAllSessions`）/ `0x04`（免延迟直接 M-of-N 门限创世）标签验签，支持 Witness-First `authProof == []` 入口帧直接自证以及全部 5 类标签（`0x00`–`0x04`）`Runtime.CheckWitness` 实时快照存活复核；配合原子多调用批处理（`batchContractCallsScript`）与原生 `Signers[0]` GAS 代付（`buildSponsoredSigners`），并提供原生无重入社交恢复（`setGuardians` / `initiateRecovery` / `cancelRecovery` / `finalizeRecovery` / `getRecovery`）、四参数分离时间锁（15 s 基线 `40,320` 块 / 3 s MainNet `201,600` 块）、`hybridCoAuth` 五级抗量子分级、16 项 Neo N3 生态互操作矩阵与只读通用消息验签 `verifyMessage`（`DsaMsg`）。经 `rotateCustody` 原址换钥、`grantSessionKey` 作用域委托、社交恢复与内置 M-of-N 门限升级（`proposeThreshold` / `applyThreshold` / `cancelThreshold`，统一 Mode 1 法定人数治理）均**不改变收款地址**。
- **可扩展跨密码学家族编号空间（`0x01..0xFF` / `1..255`）：** 采用 O(1) 256 槽位可插拔 `CryptoLib` 描述符注册表与声明式 `Retiring` 硬分叉生命周期（基线 profile 定义 `01`–`07`）。`HF_PostQuantum` 首发 Active 为 `01`（secp256r1）、`02`（secp256k1）、`04`（ML-DSA-65 FIPS 204）；Reserved 为 `03`（UOV-Is-pkc）、`05`（FN-DSA-512）、`06`（Falcon-padded-512）、`07`（SLH-DSA-SHA2-128s FIPS 205 纯哈希候补）。独立代付方不能授权花费账户资金。

| 编号 | 算法方案 | 密码家族 | `pk` / `sig` (B) | 验证 CPU | 开户 Inv (B) | 最高门限容量 | 基线状态 (`HF_PostQuantum`) |
| ---: | --- | --- | ---: | ---: | ---: | --- | --- |
| `01` | `secp256r1-SHA256-prehashed`（low-S） | ECDSA | `33 / 64` | `32,768` | `101` | `10-of-10`（`646 B`） | **Active** |
| `02` | `secp256k1-SHA256-prehashed`（low-S） | ECDSA | `33 / 64` | `32,768` | `101` | `10-of-10`（`646 B`） | **Active** |
| `03` | `UOV-Is-pkc-OV16-160-64` | 多变量 (MQ) | `66,576 / 96` | `524,288` | `66,679` | `9-of-10`（`870 B`） | Reserved |
| `04` | `ML-DSA-65-pure`（FIPS 204） | 格密码 (Lattice) | `1,952 / 3,309` | `262,144` | `5,266` | `10-of-10`（`33,096 B`） | **Active** |
| `05` | `FN-DSA-512-reserved` | 格密码 (Lattice) | — | — | — | — | Reserved |
| `06` | `Falcon-padded-512` | 格密码 (Lattice) | `897 / 666` | `524,288` | `1,568` | `9-of-10`（`6,000 B`） | Reserved |
| `07` | `SLH-DSA-SHA2-128s-pure`（FIPS 205） | 纯哈希 (Hash) | `32 / 7,856` | `524,288` | `7,893` | `8-of-10`（`62,854 B`） | Reserved |

## 换钥要换账户吗？

**已经使用 SmartAccount，就继续使用原账户和收款码。** 首次付款可同时开户。此后钱包用原账户标识查询当前权限，换钥时由用户确认新的签名方式。启用门限、守护人恢复或受限会话都沿用同一收款地址。

[查看三笔交易的流程图](docs/SA-WALLET-EXPERIENCE.zh-CN.md#同一地址的三笔交易) · [查看鉴权架构](docs/ARCHITECTURE.zh-CN.md) · [钱包接入示例](docs/SDK.zh-CN.md#单钥账户支付-gas)

## 账户身份与日常密钥

传统账户的 40 B 单签脚本内嵌 P-256 公钥。后量子账户从首次付款起就使用 60 B SmartAccount 脚本。更换密钥或算法时，原账户标识和收款地址保持不变。

新账户使用 `proxyScript(accountId)`。首次 `0x01` 见证带算法号、公钥和签名。验证阶段只读，Application 阶段由 `bootstrapAccount` 前缀登记账户和密钥。确认执行结果与付款记录后，后续单签只推送 `0x00 || rawSig`。节点从当前链上状态读取算法和公钥。ML-DSA-65 调用脚本由 5,266 B 降至 3,313 B。

新单钥账户可选择 `neo-sa-origin/v1`。钱包用专用 ML-DSA-65 子密钥开户，在同一笔交易中换入独立的日常密钥。确认交易成功和当前权限后再收款。助记词与附加口令可用于定位账户，不能代替独立签名器。换到同算法的另一把密钥也不能消除该算法整体失效的影响。

[钱包与恢复](docs/SA-WALLET-EXPERIENCE.zh-CN.md) · [九份 NEP 评审索引](https://github.com/neo-project/proposals/issues/245)

## 两套独立协议的白皮书与演示

SmartAccount 讨论账户身份、门限、会话和社会恢复。后量子签名协议讨论算法注册表、公钥登记和签名设备。两者分别启用。

| 协议 | 中文 | English |
| --- | --- | --- |
| **SmartAccount** · 27 页演示 · 34 页白皮书 | [PDF](docs/Neo-SmartAccount-Whitepaper-zh-CN.pdf) · [PPTX](docs/Neo-SmartAccount-Protocol-Design-zh-CN.pptx) · [讲稿](docs/Neo-SmartAccount-Protocol-Design-zh-CN.script.md) | [PDF](docs/Neo-SmartAccount-Whitepaper-en-US.pdf) · [PPTX](docs/Neo-SmartAccount-Protocol-Design-en-US.pptx) · [Script](docs/Neo-SmartAccount-Protocol-Design-en-US.script.md) |
| **后量子签名** · 22 页演示 · 24 页白皮书 | [PDF](docs/Neo-Post-Quantum-Whitepaper-zh-CN.pdf) · [PPTX](docs/Neo-Post-Quantum-Protocol-Design-zh-CN.pptx) · [讲稿](docs/Neo-Post-Quantum-Protocol-Design-zh-CN.script.md) | [PDF](docs/Neo-Post-Quantum-Whitepaper-en-US.pdf) · [PPTX](docs/Neo-Post-Quantum-Protocol-Design-en-US.pptx) · [Script](docs/Neo-Post-Quantum-Protocol-Design-en-US.script.md) |

两套材料均在 **PPT 第 3 页**和 **PDF 第 4 页**展示账户授权总图。SmartAccount 白皮书第 13 章（第 27–28 页）和演示第 26–27 页介绍[通用代付草案](protocol/neps/nep-smartaccount-paymaster.md)。已有账户可以申请应用代付，开户和迁入也可由计划支付。参阅[代付条件](docs/engineering/PAYMASTER-CONDITIONS.zh-CN.md)与[四节点实测](docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md)。[上游草稿](https://github.com/neo-project/proposals/pull/263)可能与本地修订不同。独立后量子白皮书保留 12 章。

使用 `python scripts/build_materials.py --protocol smartaccount` 或 `--protocol pq` 单独生成，使用 `python scripts/build_materials.py --check` 核对两套材料。

## 本地验证

从仓库根目录执行（Python 3.11+、.NET 10 SDK、Node.js 22.12+）：

```sh
python protocol/verify_protocol.py
python scripts/check_native_smartaccount_abi.py
python scripts/check_requirement_ids.py
python scripts/native_purity.py
python scripts/native_source_budget.py
dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release --nologo
```

[出版基线](docs/engineering/VERIFICATION-AND-GATES.md)涵盖 1,605 项原生测试。其余检查按下列命令分别执行。
- **JavaScript SDK（`sdk/js`，70 项单元 + 5 项打包测试）：** `npm run build && npm test && npm run types:check && npm run test:package`（含 Node 24+ 内置 `node:crypto` ML-DSA-65 / SLH-DSA-128s 原生验签降级通路）
- **前端与本地 RPC 传输测试（`frontend`，11 项 RPC + 345 项单元通过）：** `node scripts/sync-frontend-docs.mjs --check`、`node --test tests/localchain/native-rpc-transport.test.mjs`、`cd frontend && npm test && npm run build`（统一本地验证入口见 `scripts/verify_repo.sh`）
- **[形式化验证](docs/SA-FORMAL-VERIFICATION.zh-CN.md)** 覆盖 102 条协议模型证明、65 项主模型变异检查和另计的 11 条 CIL 证明。执行 `python -m unittest discover -s formal -p 'test_*.py'` 与 `python formal/verify.py --model-only`。另用 `python formal/check_cil.py contracts/native/bin/Release/net10.0/Neo.dll` 核对 Release 编译产物。完整实现精化仍是[开放门槛](docs/SA-NATIVE-OPEN-BOUNDARIES.json)。

本项目不宣称任何公网已激活。[原生源码与构建](contracts/native/README.md) · [运维](docs/OPERATIONS.zh-CN.md) · [开放验收门槛](docs/SA-NATIVE-OPEN-BOUNDARIES.json)。本地测试通过不代表公网硬分叉已启用、维护方已接受或硬件签名器已集成。
