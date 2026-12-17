# Neo N3 SmartAccount Witness-First

**[当前规范：SmartAccount Witness-First 协议规范](protocol/NEO_SmartAccount_Protocol.md)** · **[English](README.md)** · [协议参数](protocol/profile.json) · [原生 ABI（27 方法 / 13 事件）](protocol/smartaccount-native.abi.json) · [黄金向量](protocol/vectors.json) · [NEP 提案集](protocol/neps/README.md)

## 一个地址，贯穿开户、付款和换钥

在启用 [Iara 规则](docs/engineering/IARA.md)的网络中，用户可以从第一笔付款开始使用后量子签名。钱包从首次显示收款码起就使用同一份 60 B 验证脚本。更换密钥、启用门限、授予会话或通过守护人恢复账户时，收款地址均保持不变。

首笔付款登记算法和公钥，后续单签证明只携带标签和签名。由 `Signers[0]` 支付 GAS。

### [v1 草案变更](docs/engineering/SA-PQ-V1-DECISIONS.zh-CN.md)

- 从门限退回单钥时，提案提交 `M=0, N=1, members=[custodyKeyHash]`。发起和执行时均核对唯一目标是否为当前后备钥且仍可用。生效后单钥账户没有门限名单。
- 按候选区块高度查询算法。未来编号在引入前不可见，完全停用后仍可查到，状态为 0。
- 设 `H` 为 `HF_Iara` 激活高度。若 `OnPersist` 在 H 首次部署服务，最早可在 H + 1 开户或设置代付计划。新计划最早在 H + 2 可用，因为验证需要已提交的父状态。

## 识别已有地址

两类账户都能自行转账，代付可选。下表的长度指验证脚本。

| 账户 | 验证脚本 | 换钥后 |
|---|---|---|
| 传统账户（单签） | 40 B，内嵌 P-256 公钥 | 地址改变 |
| SmartAccount 智能账户 | 60 B，绑定账户标识，登记后从链上读取当前权限 | 地址不变 |

传统账户保留原有地址，迁入 SmartAccount 需要显式转账。已登记的账户换钥无需搬迁资产。

## 谁来签名，谁来付费

用户通过 `SmartAccount.verify(accountId, proof)` 授权交易。节点在 `TriggerType.Verification` 验证见证，执行时按 `Signers[].Scopes` 限制授权范围。交易沿用 Neo N3 的 `Transaction.Nonce`、`ValidUntilBlock` 与 dBFT 终局性，无需逐账户维护顺序计数器。

普通付款由用户自己付费。独立付款人也可逐笔签名。[Paymaster](protocol/neps/nep-smartaccount-paymaster.md) 允许赞助人预先批准一项计划，后续由用户签名。节点按计划检查用户、调用目标、执行范围和费用。只有成功且被区块接纳的操作才消耗赞助余额和额度。代付专用证明（`05`）不能授权动用用户资金。

## Iara 激活与签名选择

算法注册表、SmartAccount 和 Paymaster 共用 `HF_Iara`。内存池按下一个区块高度验证，重放按区块自身高度验证。激活前沿用旧规则，激活后只有符合条件的 SmartAccount 见证可用扩大的调用脚本上限。

代理验证脚本只绑定账户标识。证明标签选择单钥 `00`、单钥开户 `01`、门限 `02`、受限会话 `03` 或门限开户 `04`。标签与算法编号属于两个不同的字段。钱包按链上的当前授权选择签名密钥。

新日常密钥优先推荐 **Falcon-padded-1024**（`09`）。这是一项钱包建议。已有 ML-DSA-65 账户可继续使用原密钥。换算法需要明确授权。签名设备缺少选定算法时应停止操作。

| 编号 | 算法方案 | 密码家族 | `pk` / `sig` (B) | 验证 CPU | 开户 Inv (B) | 最高门限容量 | 基线状态 (`HF_Iara`) |
| ---: | --- | --- | ---: | ---: | ---: | --- | --- |
| `01` | `secp256r1-SHA256-prehashed`（low-S） | ECDSA | `33 / 64` | `32,768` | `101` | `10-of-10`（`646 B`） | **Active** |
| `02` | `secp256k1-SHA256-prehashed`（low-S） | ECDSA | `33 / 64` | `32,768` | `101` | `10-of-10`（`646 B`） | **Active** |
| `03` | `UOV-Is-pkc-OV16-160-64` | 多变量 (MQ) | `66,576 / 96` | `32,768` | `66,679` | `10-of-10`（`966 B`） | **Active** |
| `04` | `ML-DSA-65-pure`（FIPS 204） | 格密码 (Lattice) | `1,952 / 3,309` | `1,048,576` | `5,266` | `10-of-10`（`33,096 B`） | **Active** |
| `05` | `FN-DSA-512-reserved` | 格密码 (Lattice) | — | — | — | — | Reserved |
| `06` | `Falcon-padded-512` | 格密码 (Lattice) | `897 / 666` | `524,288` | `1,568` | `10-of-10`（`6,666 B`） | Reserved |
| `07` | `SLH-DSA-SHA2-128s-pure`（FIPS 205） | 纯哈希 (Hash) | `32 / 7,856` | `524,288` | `7,893` | `8-of-10`（`62,854 B`） | Reserved |
| `08` | `SQIsign-I-p324-3` | 同源 (Isogeny) | `83 / 200` | `8,388,608` | `288` | `10-of-10`（`2,006 B`） | **Active** |
| `09` | `Falcon-padded-1024` | 格密码 (Lattice) | `1,793 / 1,280` | `262,144` | `3,078` | `10-of-10`（`12,806 B`） | **Active** |

门限列按[黄金向量](protocol/vectors.json)中的同算法签名、67,072 B 调用上限和 30 GAS（`3,000,000,000` datoshi）验证预算计算。括号内为门限调用脚本长度。预留算法的数字仅用于容量估算。

**UOV 首次登记要先检查区块费用上限。** 按 100,000 datoshi/B 计算，66,614 B 的公钥记录本身就需 66.614 GAS。若单块系统费上限为 20 GAS，首次登记无法入块，改用代付也无济于事。签名前应先查询目标网络的存储价格、系统费上限和公钥登记状态。

## 换钥要换账户吗？

**已经使用 SmartAccount，就继续使用原账户和收款码。** 首次付款可同时开户。此后钱包用原账户标识查询当前权限，换钥时由用户确认新的签名方式。启用门限、守护人恢复或受限会话都沿用同一收款地址。

[查看三笔交易的流程图](docs/SA-WALLET-EXPERIENCE.zh-CN.md#同一地址的三笔交易) · [查看鉴权架构](docs/ARCHITECTURE.zh-CN.md) · [钱包接入示例](docs/SDK.zh-CN.md#单钥账户支付-gas)

## 账户身份与日常密钥

传统账户的 40 B 单签脚本内嵌 P-256 公钥。后量子账户从首次付款起就使用 60 B SmartAccount 脚本。更换密钥或算法时，原账户标识和收款地址保持不变。

新账户使用 `proxyScript(accountId)`。首次 `0x01` 见证带算法号、公钥和签名。验证阶段只读，Application 阶段由 `bootstrapAccount` 前缀登记账户和密钥。确认执行结果与付款记录后，后续单签只推送 `0x00 || rawSig`。节点从当前链上状态读取算法和公钥。Falcon-padded-1024 的调用脚本由 3,078 B 降至 1,284 B，ML-DSA-65 由 5,266 B 降至 3,313 B。

新单钥账户可选择 `neo-sa-origin/v1`。钱包用专用 ML-DSA-65 子密钥开户，在同一笔交易中换入独立的日常密钥。确认交易成功和当前权限后再收款。助记词与附加口令可用于定位账户，不能代替独立签名器。换到同算法的另一把密钥也不能消除该算法整体失效的影响。

[钱包与恢复](docs/SA-WALLET-EXPERIENCE.zh-CN.md) · [九份 NEP 评审索引](https://github.com/neo-project/proposals/issues/245)

## Neo N3 的后量子时代账户系统

[中英文资料目录](docs/INDEX.zh-CN.md#neo-n3-的后量子时代账户系统)收录运营指南和技术白皮书。两套资料都配有可编辑的演示文稿和逐页讲稿。

## 两套独立协议的白皮书与演示

SmartAccount 讨论账户身份、门限、会话和社会恢复。后量子签名协议讨论算法注册表、公钥登记和签名设备。两者与 Paymaster 共用 Iara 激活高度。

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

[出版基线](docs/engineering/VERIFICATION-AND-GATES.md)记录了当前的 1,724 项原生测试、74 项单元测试（SDK）和 345 项单元测试（前端）。当前 Iara 版本应重新执行以下检查。
- **JavaScript SDK（`sdk/js`，74 项单元 + 5 项打包测试）：** `npm run build && npm test && npm run types:check && npm run test:package`（含 Node 24+ 内置 `node:crypto` ML-DSA-65 / SLH-DSA-128s 原生验签降级通路）
- **前端与本地 RPC 传输测试（`frontend`，11 项 RPC + 345 项单元通过）：** `node scripts/sync-frontend-docs.mjs --check`、`node --test tests/localchain/native-rpc-transport.test.mjs`、`cd frontend && npm test && npm run build`（统一本地验证入口见 `scripts/verify_repo.sh`）
- **[形式化验证](docs/SA-FORMAL-VERIFICATION.zh-CN.md)** 覆盖 103 条协议模型证明、65 项主模型变异检查和另计的 11 条 CIL 证明。同一份报告另列 `scopeMode = 3`（`BoundCall`）会话模型的 42 条研究证明与 12 个被拒绝的变异。执行 `python -m unittest discover -s formal -p 'test_*.py'` 与 `python formal/verify.py --model-only`。另用 `python formal/check_cil.py contracts/native/bin/Release/net10.0/Neo.dll` 核对 Release 编译产物。完整实现精化仍是[开放门槛](docs/SA-NATIVE-OPEN-BOUNDARIES.json)。

本项目不宣称任何公网已激活。[原生源码与构建](contracts/native/README.md) · [运维](docs/OPERATIONS.zh-CN.md) · [开放验收门槛](docs/SA-NATIVE-OPEN-BOUNDARIES.json)。本地测试通过不代表公网硬分叉已启用、维护方已接受或硬件签名器已集成。
