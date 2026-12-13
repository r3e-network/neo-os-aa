# SmartAccount 实现与协议对照

2026-12-13 · 工作树基线 `9291845`，含本地改动。结论仅适用于下面列明的实现和依赖。**公开 CI 的核心版本尚不能重建本轮通过验证的节点。**

## 验收范围

以[规范](../../protocol/NEO_SmartAccount_Protocol.md)、[参数表](../../protocol/profile.json)、[原生 ABI](../../protocol/smartaccount-native.abi.json) 和[八份草案](../../protocol/neps/README.md)为依据。分别记录可构建的源代码、原生行为、钱包互操作和上线前外部验收。需求编号出现次数只用于定位条款。

## 核心源码与构建

两条 CI 流程应使用同一份可取得的核心提交。应能从干净提交和本仓库重建，无需读取开发者工作树中的未提交内容。所有候选版本均在独立目录中构建，原始核心目录保持只读。保持网络配置、账户地址、存储格式与 SmartAccount v1 的 23 个方法、13 个事件不变。

核对交易入口时应区分候选高度、已提交父状态与缓存区块头。账本接收、导入和后续持久化必须使用对应高度的检查。保留既有区块头版本和共识消息限制。核对应用脚本长度时，分别覆盖 65,535 B 和 65,536 B，以及仅启用算法注册表、关闭账户服务和延迟启用服务的配置。

### 三种基线的结果

| Neo 核心来源 | 复核结果 | 影响 |
| --- | --- | --- |
| [CI](../../.github/workflows/ci.yml) 和 [native-profile](../../.github/workflows/native-profile.yml) 固定的 `jim8y/neo@d1c844fc6b8981a1970668a6f590943e3ed33aba` | 干净归档构建在 [Neo.csproj](../../contracts/native/Neo.csproj) 引入 `src/Neo/Targets/UovIsPkc.targets` 时报 MSB4019。该提交还缺少对应的 C# 绑定、费用接口和父状态接入 | 不能将本地测试结果用于声明公开构建已通过 |
| `cb8bcc39a60b1ab90b8a23434bb8b3a647777a21` 加旧验证用的两个计费文件 | 对照运行原 1,605 项通过。新增检查显示 CryptoLib 清单多声明了 `KeyRegistered`。账本在缓存头接收、免头验证导入、超前区块等待三种场景均与预期不符 | 仅靠合约测试无法证明节点使用了验证结果。清单多声明一项也不能推出实际重复发出事件 |
| 同一归档加下表五个实现文件和一个测试文件 | 账本与清单用例通过。按 MSBuild 的 Compile 清单逐一对照，同级工作树与隔离目录中参与编译的 232 份 Neo 核心源码及 268 份上游测试输入在规范化换行后一致 | 这是本次正式测量的集成副本。上游文件包含未提交变更，仍需可公开取得的配套提交 |

保留了两条 CI 现有引用。未把本机未发布的提交写入公开工作流，也未把另一套账本、同步代码或密码库复制到本仓库。后续应以维护方发布的匹配提交同时复测两条流程。下面的摘要按本地集成输入的实际文件字节计算。

| 相对 Neo 核心根目录的路径 | SHA-256 |
| --- | --- |
| `src/Neo/SmartContract/ApplicationEngine.cs` | `b297526bd56b87575c30bc73eb07118e8ee1ea6a76a046202576599dcdf045b1` |
| `src/Neo/SmartContract/Native/PolicyContract.cs` | `fb02928b5ec6d7b67e3036ac94e17008fdad7b4a01a825cb361932b1e9a8aa8d` |
| `src/Neo/SmartContract/Native/CryptoLib.cs` | `34b2913411cfbfe5449b3fb0f58deae2c3da6dfdfe82e80e97010e9e25cf2161` |
| `src/Neo/Ledger/Blockchain.cs` | `6beddab40a1c9d5ffdb07f5a198e76e51b5bdcc8825228e37d7075099ce4af70` |
| `src/Neo/SmartContract/Native/LedgerContract.cs` | `0421879a3070513d499423eccce2d40b74b623709e0b35ce6cf80b813f0f8a94` |
| `tests/Neo.UnitTests/Network/P2P/Payloads/UT_Transaction.cs` | `6ef294f261cfa99b20842acfd825a3d4ea1559b1b4b16cdac9aa113173c0e18e` |

### 账本验收用例

在内存存储的单验证人节点上，设置注册表在高度 1 启用，账户服务在高度 2 部署。用创世共识账户给新代理转入 GAS。高度 2 的候选即使已有缓存头，或由跳过头部验证的导入器提交，也不应提前开户。拒绝后逐项核对账本高度、区块哈希和公钥登记。高度 3 可以开户。若先收到高度 3 的块，应等高度 2 落盘后重审。后续交易使用同一地址及已登记公钥，检查 HALT 和 FAULT 的账本记录。合约清单中仅 SmartAccount 声明 `KeyRegistered`。

### 事件与授权语义

`CryptoLib.verifyByKeyHash` 随算法注册表启用。`registerKey`、`getKey` 与 `KeyRegistered` 只归账户服务。按原生实现核对 `0x04` 开户回执时，预期新登记的成员按名单顺序发出 `KeyRegistered`，之后是 `AccountCreated` 和 `ThresholdApplied`。后者携带 32 字节创世摘要，不能当成先前存在提案的证据。以规范第 5 节的 `cancelRecovery` 为准，取消须匹配当前请求编号，并遵守当前单钥或门限模式。

## 费用与钱包

对没有签名位图的门限交易，估算应基于当前仍可使用的成员。缺少实际法定人数时不能给出可支付的报价。实际见证按指定的成员计价。硬件消息预览需要按 UTF-8 字节数衡量有效 Unicode 文本。以上两项均不改变签名域或链上证明。

### 八份草案的实现边界

| 草案 | 本轮核对 | 未覆盖范围 |
| --- | --- | --- |
| [签名注册表](../../protocol/neps/nep-pq-native-witness.md) | 01、02、04 启用基线及预留编号，算法状态、非账户服务的只读验证接口 | 预留方案的生产激活和后续独立实现 |
| [统一验证脚本](../../protocol/neps/nep-smartaccount-verification-script.md) | C# 导出与 JS 复算 320 组地址及脚本，60 B 代理与传统脚本并行验证 | 独立节点历史链重放 |
| [原生账户服务](../../protocol/neps/nep-smartaccount.md) | ABI、开户、换钥、门限、会话、恢复、计费、存储与区块接入 | 完整执行语义等价证明 |
| [密钥派生](../../protocol/neps/nep-pq-key-derivation.md) | 派生与原始账户标识向量，同址换钥后的身份定位 | 第三方钱包恢复演练 |
| [加密容器](../../protocol/neps/nep-pq-keystore.md) | SDK 已知答案、容器格式和地址绑定，原生 NEP-2 限制 | 各供应商密钥保管设施 |
| [NEP-6 扩展](../../protocol/neps/nep-pq-wallet.md) | 单条账户校验及其地址绑定 | 参考库未提供第三方整钱包无损往返保证 |
| [客户端互操作](../../protocol/neps/nep-smartaccount-client-interop.md) | 注册结果、查询、见证组装、原址操作和浏览器恢复流程 | 公网链上实测 |
| [硬件签名](../../protocol/neps/nep-pq-hardware-signer.md) | 软件实现的帧、设备能力与明文预览，补充非基本多文种平面字符、孤立代理码元及 UTF-8 边界 | 真实硬件和固件 |

修正前，2/3 门限中有一名 ML-DSA-65 成员不可用时，两名 ECDSA 成员的已签交易可通过，空模板却无法报价。修正后，空模板和该可用组合的报价相同。缺登记、格式错误、可用成员不足仍失败。退役状态由测试注入。门限与恢复的四个时钟按[各自持久化的窗口](INDEPENDENT-GOVERNANCE-CLOCKS.zh-CN.md)断言。

## 精简约束

最低费用预检应只有一个成功信号。只有返回成功才可以使用总额，失败时输出为零。有效但费用不足仍应返回 `InsufficientFunds`，无效模板应返回 `Invalid`。对同一见证，在单次 `VerifyWitness` 内只需识别一次代理、读取一次部署状态、解析一次最小推送。费用预检与 NeoVM 实际执行仍各自校验。已有父高度时以带溢出检查的加一计算候选高度，交易有效期与费率仍以父高度为基准。

门限提案和执行必须各自用当时的状态校验目标。两次共用同一段规则，不缓存授权结果。只复用写入或删除名单的动作。退回单钥和清空守护人的输入格式仍各自校验，计费与通知顺序保持不变。

### 第一轮改动与测量

以本轮功能修正完成后、精简开始前的工作树为对照。按 `scripts/native_source_budget.py` 的口径，SmartAccount 专属目录由 3,505 行减至 3,492 行。其中合约入口、见证、治理三文件由 1,698 行减至 1,683 行。另有运行时辅助代码净减 37 行，两部分合计减少 50 行生产代码。行数不含测试和文档。

| 位置 | 精简 | 保持的行为 |
| --- | --- | --- |
| [Helper](../../contracts/native/Runtime/Helper.cs) | 合并预检的两个失败信号，移除单一调用方的转发函数，长代理在一次单见证验证中只读取一次部署记录和证明 | 传统签名、多签、代理分别定价，通用脚本仍执行 NeoVM。任一模板失败都不能返回前面见证的小计 |
| [交易](../../contracts/native/Runtime/Transaction.cs)、[区块](../../contracts/native/Runtime/Block.cs)、[钱包](../../contracts/native/Runtime/Wallets.Helper.cs) | 共享原有应用脚本上限，已有父高度时复用该值推导下一高度 | 反序列化、无状态限制、带状态准入和父区块检查都有独立调用者。区块头和其他非交易容器仍保留 1,024 B 上限 |
| [治理](../../contracts/native/SmartAccount/SmartAccount.Governance.cs) | 提案与执行共用目标验证函数，逐个成员使用本次操作已确定的高度。共用名单持久化函数 | 重新校验当前权威、退役资格、人数和费用可表达性。守护人清空仍用空名单，退回单钥仍需明确的在册目标 |

同机 Windows、.NET SDK 10.0.116、Release、相同集成核心与相同 [WitnessPerformanceSignedBatch](../../tests/SmartAccount.Native.Tests/UT_WitnessPerformance.cs)。关闭覆盖率采集。每次先预热，再测 9 批，每批 8 笔。先连续测试各版三次，观察到明显时间漂移，随后按旧、新、新、旧的顺序重复三轮。表内为交替测试中各版本六次运行中位数的中位数。

| 签名人数 | 交易字节 | 网络费（datoshi） | 分配 B/笔，旧 → 新 | 时间 μs/笔，旧 → 新 |
| --- | ---: | ---: | ---: | ---: |
| 1 | 3,428 | 13,258,922 | 443,792 → 443,640 | 732.2 → 707.4 |
| 2 | 3,494 | 14,307,962 | 4,978,656 → 4,978,504 | 4,682.7 → 4,807.3 |
| 10 | 33,211 | 113,820,802 | 2,200,612 → 2,200,460 | 5,330.5 → 4,914.1 |

三组分配中位数均减少 152 B，绝对收益很小。交易尺寸与费用相同。双签的耗时中位数上升，其他两组下降，样本范围重叠，无法认定吞吐量有稳定变化。保留两套费用上界计算时的独立排序，以免改变原名单顺序或把签名尺寸最大的成员误当作验签成本最高的成员。

### 第二轮改动与测量

按[协议第 4.3 节](../../protocol/NEO_SmartAccount_Protocol.md)规定的顺序，四个域标签后都写入 61 字节。版本占 1 字节，网络号按小端写入 4 字节，原生合约与账户标识各写 20 字节，随后按大端写入两个 64 位计数器。守护人域的第二个计数器取 `guardianGen`，其余取 `rosterGen`。交易、管理、守护人和消息的前像总长依次为 101、105、108、134 字节。验收包括非对称高位计数器、32 字节负载的前后边界、消息应用域的 0、1、256、257 字节和现有跨语言向量。

同一次登记行读取可以复用算法描述，但有效期按本次候选高度判断。开户只接受 Active。已登记的密钥在 Active 或 Retiring 时仍可用于验签。协议发现仍区分尚未引入与预留。门限和会话证明无需为每次费用估算创建捕获高度的委托。保留原有摘要、签名长度、计费、失败结果及两次独立授权检查，不增加持久化状态或跨交易缓存。

[四个签名域](../../contracts/native/SmartAccount/SmartAccountProtocol.cs)共用字段写入函数，各自保留域标签、计数器选择、负载校验与尾部编码。[开户检查](../../contracts/native/SmartAccount/SmartAccount.Witness.cs)共用读取账户状态的步骤。命中缓存仍检查当前授权，Oracle 仍要求控制记录。无状态解析显式传入 `null`，候选高度 0 仍按真实高度检查。按密钥哈希直接验签时，登记行解析、状态检查、计费和验签复用同一份算法描述。门限和会话的中间结果仍只保存算法编号、公钥与签名视图和计费值，避免给每个签名槽复制完整的算法描述。

本轮以第一轮结束时的工作树为基线。合约三文件从 1,683 行减至 1,677 行，计入算法注册表和协议编码后，专属目录从 3,492 行减至 3,470 行。运行时另减 6 行，生产代码合计净减 28 行。门限证明报价每次分配从 1,560 B 降至 1,464 B，拒绝空证明从 32 B 降至 0 B。无签名门限估算维持 3,344 B。

沿用第一轮的同机交替测量方法，新旧版本各运行六次，结果仅在本轮内比较。

| 签名人数 | 交易字节 | 网络费（datoshi） | 分配 B/笔，旧 → 新 | 时间 μs/笔，旧 → 新 |
| --- | ---: | ---: | ---: | ---: |
| 1 | 3,428 | 13,258,922 | 443,640 → 443,576 | 1,033.4 → 1,043.6 |
| 2 | 3,494 | 14,307,962 | 4,978,504 → 4,978,224 | 6,574.8 → 6,336.3 |
| 10 | 33,211 | 113,820,802 | 2,200,460 → 2,200,180 | 6,459.4 → 6,279.0 |

交易尺寸与费用相同。单签分配中位数减少 64 B，两组门限各减少 280 B。单签耗时中位数略升，两组门限略降。各组新旧样本范围重叠，尚无稳定提速的证据。

## 最终验证记录

- 集成副本以完整路径构建 `SmartAccount.sln`，0 警告、0 错误。使用固定源版本 `4fb64a2da0dcd76bb05012834080dffdc20beae5` 的本机预编译 UOV 库，未从头构建 Rust 依赖。使用短路径时外部测试的 EditorConfig 诊断曾升级为错误，最终构建没有降级任何分析器。
- [原生测试](../../tests/SmartAccount.Native.Tests) 1,609 通过，0 跳过。按 Cobertura 中源文件和行号去重，专属目录 1,917 / 2,047（93.65%），Runtime 2,100 / 2,371（88.57%），两者合计 4,017 / 4,418（90.92%）。包含核心依赖和生成代码的 Neo 程序集行覆盖率为 88.85%。[新账本测试](../../tests/SmartAccount.Native.Tests/UT_SmartAccount_Ledger.cs)还验证了同址转账成功后第二笔 FAULT 不重复入账。
- 单独应用[开户引用实验补丁](../../contracts/native/research/GenesisReferences/candidate.patch)后，实验和相关回归共 56 项通过。这些用例与原生套件有重叠，未计入 1,609 项。正式构建不含实验补丁。
- [协议验证](../../protocol/verify_protocol.py)核对 55 条需求、8 份 NEP 的索引和摘要、23 个方法、13 个事件。协议测试 25 项，脚本测试 Python 67 项、JavaScript 49 项。应用脚本边界覆盖 65,534、65,535、65,536 B 及关闭、延迟激活、激活点与激活后。
- SDK 加注册回执 73 项，四个共享模块行覆盖率 92.36%，SDK 类型检查及 5 项打包消费测试通过。前端 345 项单元测试、9 项原生工作区浏览器测试、1 项恢复与 1 项构建后冒烟测试通过。前端未配置单独的 `typecheck` 脚本。两份 SmartAccount 白皮书只在第 32 页改变提案摘要，四套材料检查均通过。
- Coq 模型核对 102 条定理，65 个变异均被拒绝。形式化工具测试 Python 22 项、JavaScript 40 项。用于原生覆盖率、320 组跨语言收款地址及脚本比较和 CIL 对照的 `Neo.dll` SHA-256 为 `46a63d3a934a44876da5ddb2f6fb0da2a032bd9e4f8a1ccdd902a3b3d879542e`。CIL 对照仅涉及内部函数，分别检查法定人数（MatchesQuorum）、数据推送长度（DataPushSize）和[有效时间锁区块数（ComputeEffectiveTimelockBlocks）](../../contracts/native/SmartAccount/SmartAccountProtocol.cs#L170)。

### 复核命令

准备上表记录的核心归档和文件，在隔离目录设置 `NEOOS_NATIVE_CORE_SOURCE`。使用已构建的本地绑定时，`UovIsPkcSourceDir` 指向对应的源码目录并设置 `UovIsPkcAutoBuild=false`。从仓库根目录运行以下命令，形式化工具需要 Coq 和 PowerShell。原生脚本未传 `--formal` 时会报告 `PARTIAL`，本次模型与 CIL 单独执行。

```bash
./scripts/verify_repo.sh --profile native --contracts-only
python3 -B -m unittest discover -s protocol -p 'test_*.py'
python3 -B scripts/build_materials.py --check
python3 -B formal/verify.py --model-only
python3 -B formal/check_cil.py "$SA_CIL_IMAGE"
```

`SA_CIL_IMAGE` 应指向本次实际受测的 Release 程序集。改变构建路径可能导致文件摘要变化，需重新核对，不能复用其他构建的结果。

## 公开公钥摘要的扫描复核

Gitleaks 8.30.1 在 `9291845..a3c3c8c` 中报告 14 处 `generic-api-key` 匹配。逐项核对后，五个不同值均为 `SHA256(schemeId || publicKey)` 产生的公开标识。

| 位置 | 处数 | 对照来源 |
| --- | ---: | --- |
| Neo Express 换钥记录 | 8 | [工作负载](../../tests/localchain/neo-express-workload.cjs)从公钥推导新旧标识，[验证人测试](../../tests/localchain/validator-agreement.test.cjs)核对三笔交易的签名与托管关系 |
| 联合复核用例与退回单钥向量 | 2 | [向量生成器](../../protocol/gen_vectors.py)中的 `sample_key_hash_04` |
| 密钥派生、密钥库和钱包草案 | 4 | [公开向量](../../protocol/vectors.json)中的 `mldsa65Xi04_0_0KeyHashHex` 和 `watchOnlyP256KeyHashHex` |

仅按这次提交、文件、规则和行号登记历史指纹。后续提交即使改动同一行，也必须重新扫描。复核时分别检查分支推送范围和从主分支起算的完整增量，使用 `--redact=100`，不在报告中保存原始匹配值。

## 结论边界

这些检查不能替代 [Coq 证明范围说明](../SA-FORMAL-VERIFICATION.zh-CN.md) 所列的完整实现精化、独立网络重放、硬件签名实测或[外部上线验收](../SA-NATIVE-OPEN-BOUNDARIES.json)。评估性能时需使用同一核心、编译选项和输入，避免用 GAS 或源码行数代替执行时间。
