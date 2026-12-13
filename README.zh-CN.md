# Neo N3 SmartAccount Witness-First

**[当前规范：SmartAccount Witness-First 协议规范](protocol/NEO_SmartAccount_Protocol.md)** · **[English](README.md)** · [协议参数](protocol/profile.json) · [原生 ABI（23 方法 / 13 事件）](protocol/smartaccount-native.abi.json) · [黄金向量](protocol/vectors.json) · [NEP 提案集](protocol/neps/README.md)

## 一个地址，贯穿开户、付款和换钥

在已启用 SmartAccount 和 ML-DSA-65 的网络上，新账户可以直接用后量子签名付款。钱包从首次显示收款码起就使用同一份 60 B 验证脚本。以后更换密钥或启用门限、会话与恢复功能，地址和收款码都保持不变。

首笔付款登记算法和公钥，后续单签证明只携带标签和签名。由 `Signers[0]` 支付 GAS。

## 识别已有地址

三种地址都能自行转账，代付可选。下表的长度指验证脚本。

| 账户 | 验证脚本 | 换钥后 |
|---|---|---|
| 传统账户（单签） | 40 B，内嵌 P-256 公钥 | 地址改变 |
| 原生后量子账户（轨道 A） | 39 B，承诺算法和公钥，每笔随见证提供两者和签名 | 地址改变 |
| SmartAccount 智能账户（轨道 B） | 60 B，绑定账户标识，登记后从链上读取当前权限 | 地址不变 |

39 B 免登记路径须由网络单独启用，也可以使用 ECDSA。仅凭长度无法判断签名算法。传统多签另有脚本格式。已有固定密钥地址的余额需要通过转账迁入 SmartAccount，钱包不能直接改写地址。

SmartAccount 是**完全扎根 Neo N3 原生模型**的 Witness-First 智能账户与后量子协议：认证留在原生的 `TriggerType.Verification` + `Signers[].Scopes`（`WitnessScope`），由原生 `Signers[0]` 支付 GAS 而无需链上 `EntryPoint` / `Paymaster`，并直接复用 `Transaction.Nonce` + `ValidUntilBlock` + dBFT 终局实现零存储防重放。

- **三层解耦架构（`HF_PostQuantum` / `Track A` / `Track B`）：**
  - **Layer 0 与轨道 A（无状态原生抗量子见证）：** 39 字节统一 `VerificationScript`，以统一公钥承诺 `C = keyHash = SHA256(U8(schemeId) ‖ pk)` 调用 `System.Crypto.CheckSigGeneric`（`0x2d9c4132`）核验 `Dnative`（37 B）和最小整数压栈三项式 `InvocationScript`（面向 `0x01..0xFF` / `1..255` 算法空间的规范 `PUSH1..16` / `PUSHINT8` / `PUSHINT16` `schemeId` + `P(pk)` + `P(sig)`）。完全无状态，不读公钥登记表（由 `PostQuantumWitnessHeight >= HF_PostQuantum` 独立启用，不依赖 `SmartAccountEnabled`）。
  - **轨道 B（SmartAccount 原生单例）：** 确定性 60 字节 `proxyScript(accountId)` 调用 `SmartAccount.verify(accountId, proof)`（受 `SmartAccountEnabled` / `SmartAccountActivationHeight >= HF_PostQuantum` 门控），按 `0x00`（单钥）/ `0x01`（单钥开户）/ `0x02`（紧凑位图 M-of-N 门限）/ `0x03`（双模式通用作用域委托 / `PolicyGuard`：`DirectContract`/`CalledByGuard` + 最大嵌套深度 `3` 内完备 Neo N3 布尔 `WitnessRules` 子作用域收窄 + `maxFeePerTx` + `getTxSessionKey` + `revokeAllSessions`）/ `0x04`（免延迟直接 M-of-N 门限创世）标签验签，支持 Witness-First `authProof == []` 入口帧直接自证以及全部 5 类标签（`0x00`–`0x04`）`Runtime.CheckWitness` 实时快照存活复核；配合原子多调用批处理（`batchContractCallsScript`）与原生 `Signers[0]` GAS 代付（`buildSponsoredSigners`），并提供原生无重入社交恢复（`setGuardians` / `initiateRecovery` / `cancelRecovery` / `finalizeRecovery` / `getRecovery`）、四参数分离时间锁（15 s 基线 `40,320` 块 / 3 s MainNet `201,600` 块）、`hybridCoAuth` 五级抗量子分级、16 项 Neo N3 生态互操作矩阵与只读通用消息验签 `verifyMessage`（`DsaMsg`）。经 `rotateCustody` 原址换钥、`grantSessionKey` 作用域委托、社交恢复与内置 M-of-N 门限升级（`proposeThreshold` / `applyThreshold` / `cancelThreshold`，统一 Mode 1 法定人数治理）均**不改变收款地址**。
- **可扩展跨密码学家族编号空间（`0x01..0xFF` / `1..255`）：** 采用 O(1) 256 槽位可插拔 `CryptoLib` 描述符注册表与声明式 `Retiring` 硬分叉生命周期（基线 profile 定义 `01`–`07`）。`HF_PostQuantum` 首发 Active 为 `01`（secp256r1）、`02`（secp256k1）、`04`（ML-DSA-65 FIPS 204）；Reserved 为 `03`（UOV-Is-pkc）、`05`（FN-DSA-512）、`06`（Falcon-padded-512）、`07`（SLH-DSA-SHA2-128s FIPS 205 纯哈希候补）。独立代付方不能授权花费账户资金。

| 编号 | 算法方案 | 密码家族 | `pk` / `sig` (B) | 验证 CPU | 轨道 A Inv (B) | 轨道 B 最高门限容量 | 基线状态 (`HF_PostQuantum`) |
| ---: | --- | --- | ---: | ---: | ---: | --- | --- |
| `01` | `secp256r1-SHA256-prehashed`（low-S） | ECDSA | `33 / 64` | `32,768` | `102` | `10-of-10`（`646 B`） | **Active** |
| `02` | `secp256k1-SHA256-prehashed`（low-S） | ECDSA | `33 / 64` | `32,768` | `102` | `10-of-10`（`646 B`） | **Active** |
| `03` | `UOV-Is-pkc-OV16-160-64` | 多变量 (MQ) | `66,576 / 96` | `524,288` | `66,680` | `9-of-10`（`870 B`） | Reserved |
| `04` | `ML-DSA-65-pure`（FIPS 204） | 格密码 (Lattice) | `1,952 / 3,309` | `262,144` | `5,268` | `10-of-10`（`33,096 B`） | **Active** |
| `05` | `FN-DSA-512-reserved` | 格密码 (Lattice) | — | — | — | — | Reserved |
| `06` | `Falcon-padded-512` | 格密码 (Lattice) | `897 / 666` | `524,288` | `1,570` | `9-of-10`（`6,000 B`） | Reserved |
| `07` | `SLH-DSA-SHA2-128s-pure`（FIPS 205） | 纯哈希 (Hash) | `32 / 7,856` | `524,288` | `7,894` | `8-of-10`（`62,854 B`） | Reserved |

## 换钥要换账户吗？

**已经使用 SmartAccount，就继续使用原账户和收款码。** 首次付款可同时开户。此后钱包用原账户标识查询当前权限，换钥时由用户确认新的签名方式。启用门限、守护人恢复或受限会话都沿用同一收款地址。轨道 A 的 39 B 验证脚本另有独立的密钥承诺，迁入 SmartAccount 需要新地址和显式转移资产。

[查看三笔交易的流程图](docs/SA-WALLET-EXPERIENCE.zh-CN.md#同一地址的三笔交易) · [查看鉴权架构](docs/ARCHITECTURE.zh-CN.md) · [钱包接入示例](docs/SDK.zh-CN.md#单钥账户支付-gas)

## 账户身份与日常密钥

轨道 A 的 39 B 脚本承诺方案与公钥。更换其中任一项时，用户需要新的地址。SmartAccount 的 60 B 代理绑定原始账户 ID。更换托管密钥、调整门限或完成恢复后，收款地址保持不变。

新建可换钥账户默认由 SmartAccount 管理和鉴权。首次交易的 `0x01` 见证携带算法号、公钥和签名，入口调用 `bootstrapAccount` 登记密钥。后续单签见证只推入 `0x00 ‖ rawSig`，节点从当前账户和合约密钥表读取算法及公钥。ML-DSA-65 的调用脚本由 5,266 B 降至 3,313 B。轨道 A 的无状态账户仍使用独立的 39 B 验证脚本。

新单钥账户可选择 `neo-sa-origin/v1`。钱包用专用 ML-DSA-65 子密钥开户，在同一笔交易中换入独立的日常密钥。确认交易成功和当前权限后再收款。助记词与附加口令可用于定位账户，不能代替独立签名器。换到同算法的另一把密钥也不能消除该算法整体失效的影响。

[钱包与恢复](docs/SA-WALLET-EXPERIENCE.zh-CN.md) · [八份 NEP 评审索引](https://github.com/neo-project/proposals/issues/245)

## 两套独立协议的白皮书与演示

SmartAccount 讨论账户身份、门限、会话和社会恢复。后量子签名协议讨论轨道 A 的算法注册表、原生见证和签名设备。两者分别启用。

| 协议 | 中文 | English |
| --- | --- | --- |
| **SmartAccount** · 24 页演示 | [PDF](docs/Neo-SmartAccount-Whitepaper-zh-CN.pdf) · [PPTX](docs/Neo-SmartAccount-Protocol-Design-zh-CN.pptx) · [讲稿](docs/Neo-SmartAccount-Protocol-Design-zh-CN.script.md) | [PDF](docs/Neo-SmartAccount-Whitepaper-en-US.pdf) · [PPTX](docs/Neo-SmartAccount-Protocol-Design-en-US.pptx) · [Script](docs/Neo-SmartAccount-Protocol-Design-en-US.script.md) |
| **后量子签名** · 21 页演示 | [PDF](docs/Neo-Post-Quantum-Whitepaper-zh-CN.pdf) · [PPTX](docs/Neo-Post-Quantum-Protocol-Design-zh-CN.pptx) · [讲稿](docs/Neo-Post-Quantum-Protocol-Design-zh-CN.script.md) | [PDF](docs/Neo-Post-Quantum-Whitepaper-en-US.pdf) · [PPTX](docs/Neo-Post-Quantum-Protocol-Design-en-US.pptx) · [Script](docs/Neo-Post-Quantum-Protocol-Design-en-US.script.md) |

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

其他验证车道：
- **JavaScript SDK（`sdk/js`，44 项单元 + 5 项打包测试）：** `npm run build && npm test && npm run types:check && npm run test:package`（含 Node 24+ 内置 `node:crypto` ML-DSA-65 / SLH-DSA-128s 原生验签降级通路）
- **前端与本地 RPC 传输测试（`frontend`，10 项 RPC + 335 项单元通过）：** `node scripts/sync-frontend-docs.mjs --check`、`node --test tests/localchain/native-rpc-transport.test.mjs`、`cd frontend && npm test && npm run build`（统一本地验证入口见 `scripts/verify_repo.sh`）
- **Rocq 9.0.1 抽象模型（`formal/`，76 条模型证明、11 条 CIL 证明、52 项主模型变异拒绝）：** `python -m unittest discover -s formal -p 'test_*.py'` 与 `python formal/verify.py --model-only`。另用 `python formal/check_cil.py contracts/native/bin/Release/net10.0/Neo.dll` 核对 Release 编译产物（未决边界见[开放门槛台账](docs/SA-NATIVE-OPEN-BOUNDARIES.json)）

本项目不宣称任何公网已激活。[原生源码与构建](contracts/native/README.md) · [运维](docs/OPERATIONS.zh-CN.md) · [开放验收门槛](docs/SA-NATIVE-OPEN-BOUNDARIES.json)。本地测试通过不代表公网硬分叉已启用、维护方已接受或硬件签名器已集成。
