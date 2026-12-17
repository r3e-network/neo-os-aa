# Neo N3 SmartAccount 与后量子协议形式化验证

**Coq 8.18.0 已复核 103 条协议模型证明，覆盖统一脚本、激活、算法时间表和门限治理。编译指令模型另有 11 条证明。** 完整的 C# 与 NeoVM 精化门槛仍然开放。钱包派生实现由跨语言向量验证，不在这些证明的范围内。独立的协议检查覆盖 27 个原生方法、13 个事件、56 条需求的引用标记及 9 份 NEP。引用齐全不能推出每项需求都已形式化。

[Paymaster 草案](engineering/PAYMASTER-VERIFICATION.zh-CN.md)单列 14 条 [Coq 证明](../formal/research/PaymasterAtomicity.v)和[离线结算用例](../formal/research/fee_sponsorship.md)。在单赞助人、单计划、给定父状态与回执事实的前提下，模型证明失败时整块无结果，成功时费用、预算、名额和受益人记录一致。其中 8 条覆盖开户与迁入，6 条覆盖已有用户的应用代付，包含按地址累计、多笔共用预算及失败回滚。另有[四节点实测](../tests/localchain/PAYMASTER.md)和[原生重放测试](../tests/SmartAccount.Native.Tests/UT_PaymasterCandidate.cs)。这些测试未证明 C# 实现与模型等价。该组证明不计入 v1。

`scopeMode = 3`（`BoundCall`）另有一组研究模型证明，见本文末尾的[调用脚本一节](#boundcall-调用脚本scopemode--3)。该组同样不计入 v1。

| 检查 | 实测结果 |
| --- | --- |
| 主模型 | 54 条证明全部闭合，覆盖统一入口的激活边界、唯一后备钥目标、提案条件与执行结果 |
| 联合模型 | 35 条定理、3 条引理和 1 条推论全部闭合。已登记单签使用链上算法和公钥，完全停用后不能付款。承诺和验签函数为抽象参数。 |
| 会话记录模型 | 10 条证明全部闭合，覆盖大端字段、两种记录、代际判断与批量撤销上界 |
| 编译指令 | 11 条定理和引理闭合，另有 3 条具体方法的指令对照等式 |
| 独立复核 | 模型与编译指令两次检查各复核 4 个模块，共用主模型和联合模型。逐条 `Print Assumptions` 均为 `Closed under the global context` |
| 主模型变异检查 | 65 个变体的定义均通过类型检查，65 个变体的证明均被拒绝。此项只覆盖主模型 |
| 具体编码对照 | 117 个长度等式、2 组完整脚本编码与识别对照和 6 个会话编解码样例通过编译与内核复核，单列于通用证明之外 |
| 运行器回归 | 27 项检查通过 26 项：16 项协议模型测试、3 项编译指令测试和 8 项独立研究测试。编译指令覆盖层对照需要 Release 产物与 Windows shell，本轮跳过。研究测试不计入 103 条证明 |
| 原生测试 | [当前构建](engineering/VERIFICATION-AND-GATES.md)通过 1,724 项 Release 测试。会话向量测试核对两种记录的实际字节，执行 2,694 次代际比较。 |

## 统一验证脚本与激活条件

将 60 B 的 `VerificationScript` 作为字节序列验证。前 2 字节为 `0c 14`，之后是 20 字节非零账户标识，最后 38 字节固定为参数打包、只读调用标志、方法名、合约目标及系统调用。识别器必须对完整编码做等价检查。对每一步已建模的控制权变更，从上一步脚本识别标识后重建的脚本应始终相同。换钥后，旧授权代际不能再用于已登记的单签付款。
 `HF_Iara` 统一激活。即使高度符合，模型也要求已提交的父块高度不早于 H。开户或管理最早为 H+1，新计划最早 H+2 可用。
单钥和门限开户各用一组协议向量，将 SDK 生成的全部 60 字节与模型编码、识别结果逐字节比较。激活模型另行检查父状态高度、创世部署和共同激活点前后的可用性。它假设调用方给出了正确的部署状态，未证明 NeoVM 执行或账本持久化。

## 门限时间窗口

以提案登记时的出块间隔一次性换算等待期和执行期。两个端点均须适合 UInt32，执行包含首尾高度。3 秒和 15 秒间隔各阶段分别为 201,600 块和 40,320 块，最后可登记的高度分别为 4,294,564,095 和 4,294,886,655。间隔为 0 时使用 15 秒基准。执行退出门限提案时，仍需核对实时的代际、模式、目标与可用性。

## 算法时间表与已登记账户

按协议与原生规则，算法的引入、激活、过渡和完全停用是四个可选的高度。允许省略后缀。引入与激活可以同高，后续两次变化必须严格推迟。无效时间表、未引入和可见的状态 0 必须在模型中分开。编号 05 始终不可用。

验收按以下性质进行。对任意有序的四阶段时间表，在引入前查询不可见，引入后但激活前可见且不可用，激活至过渡前可新增，过渡至完全停用前仅保留既有授权，完全停用后持续不可验签。对省略完全停用高度的计划，过渡期可以延续。验证历史交易使用交易当时的高度。模型不判断网络应选择哪一个具体高度。

对已登记单钥，验证器从当前保管密钥对应的记录解析算法和公钥。原始标识、账户状态和密钥记录各自承担不同职责。这里的身份与算法检查仍把公钥承诺和密码验证视为抽象函数。

## 从门限退回单钥

依据[草案决定](engineering/SA-PQ-V1-DECISIONS.zh-CN.md)，`M=0, N=1, members=[custodyKeyHash]` 表示一个待生效的单钥目标。执行前仍由当前门限控制，执行成功后移除门限名单。关闭守护人的空名单规则独立于此。

| [主模型中的新增证明](../formal/coq/SmartAccountWitnessFirst.v#L652) | 抽象模型中证明的条件 |
| --- | --- |
| `explicit_custody_target_iff` | 当前处于门限模式，目标恰有一个，且等于控制记录中的后备钥标识。目标所携带的分类值不能选择其他钥匙。 |
| `propose_single_key_exit_iff` | 在上述条件及后备钥可用的前提下，提案保存目标、当前 epoch、rosterGen 和生效窗口。定理也证明生成该提案必然满足这些条件。 |
| `apply_single_key_exit_iff` | 执行高度在闭区间内，两项代际吻合，当前仍为门限模式，唯一目标和可用性再次满足要求。成功后保留当前后备钥及其 PQ 分类，移除门限名单，epoch 和 rosterGen 各加一，sessionEpoch 与 guardianGen 不变。 |

证明将密钥标识、分类和每次检查时的可用性作为输入。它们不证明持有人仍控制私钥，也没有把原生 32 字节哈希比较、管理签名校验或真实分叉时间表直接推导为模型等式。

## 对编译后原生方法的检查

[CIL 模型](../formal/coq/SmartAccountCil.v) 按字节偏移执行短跳转。2026-12-15 用本轮 Release 构建重新核对三个方法。[指令对照结果](engineering/iara/CIL.json)绑定 `Neo.dll` SHA-256 `fbacbb8ee2b8b6ea26562ecf450e214ee4759428b1b0ba83347150c9b4ebedf6`。[公开核心导出构建的指令结果](engineering/iara/CIL-PUBLIC-EXPORT.json)与[钱包修订后的结果](engineering/iara/CIL-PUBLIC-WALLET.json)分别核验了相同的三个方法。

| SmartAccountProtocol 内部方法（非 ABI 入口） | 已证明的性质 | 输入范围 |
| --- | --- | --- |
| [MatchesQuorum](../contracts/native/SmartAccount/SmartAccountProtocol.cs#L705) | 返回真当且仅当位图没有越界成员且恰好选择 M 人。反向编码证明每个位置选择列表都有一个对应位图。因此非 PQ 位置少于 M 等价于所有通过该检查的选择均包含 PQ 位置 | 每个 UInt16 位图，0 ≤ M ≤ N ≤ 10。业务名单另外要求 1 ≤ M。PQ 分类为输入 |
| [DataPushSize](../contracts/native/SmartAccount/SmartAccountProtocol.cs#L258) | 返回值等于后量子见证模型的 `pushed_bytes`，包括 255 和 65,535 两处宽度转换 | 0 至 67,072 字节，含两端 |
| [ComputeEffectiveTimelockBlocks](../contracts/native/SmartAccount/SmartAccountProtocol.cs#L170) | 证明 UInt64 中间值与自然数公式一致，参数为零时按 15,000 毫秒处理。结果在 UInt32 范围内则返回，超出则产生溢出结果 | 两个参数均遍历 UInt32 的数学定义域 |

[读取器](../formal/read_cil.ps1) 使用 PEReader 获取方法体、签名、局部变量和框架调用。[验证器](../formal/check_cil.py) 在验证类型和签名后，将两个方法引用令牌分别重定位到模型的 `Math.Max` 与 `BitOperations.PopCount`。Coq 逐字节核对其余指令，`coqchk` 独立复核。回归测试在临时副本中改变一个长度常量并要求证明失败。

在项目根目录执行以下命令。WSL 调用 Windows PowerShell 7 时先设置 `export PWSH=pwsh.exe`。构建产物缺失时，直接运行检查会失败。

```sh
python3 -B formal/check_cil.py contracts/native/bin/Release/net10.0/Neo.dll --output formal/.runs/cil
python3 -B -m unittest formal.test_cil
```

`formal/.runs/cil/cil-result.json` 分别记录 DLL 摘要、原始 IL、模型摘要和证明名称。`cilChecksPassed` 只表示上述三段指令检查成功。此处信任 PE 元数据读取、令牌解析、CLR 的类型约束、两个框架函数的数学语义以及本仓库对指令子集的解释。该解释器与完整 CLR 的对应关系尚未证明。检查没有覆盖方法调用方、实际签名运算、存储提交、异常传播、Runtime 调度和 NeoVM 执行，也无法单凭 DLL 摘要确认源码版本。

## 对象与判定标准

验证对象为 [协议正文](../protocol/NEO_SmartAccount_Protocol.md) 和 [参数表](../protocol/profile.json) 对应的 Coq 模型。使用仓库当前指纹 `7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e`。早期的 `fa952e80…` 版本不在本次结论内。

主模型 [SmartAccountWitnessFirst.v](../formal/coq/SmartAccountWitnessFirst.v) 定义状态、操作和授权谓词。[联合证明](../formal/coq/SmartAccountPostQuantum.v) 直接导入这些定义。每条证明均须以 `Qed` 结束，通过 `Print Assumptions` 和独立内核检查。签名校验结果、可信的算法分类、已经解析的掩码和网络参数是模型输入。

| 性质 | 量化范围与边界 |
| --- | --- |
| 账户状态迁移 | 针对同一已建立账户，归纳证明任意有限次成功操作后四个计数器不回退。计数器用自然数表示，不覆盖机器整数溢出。 |
| 会话失效 | 一次全部撤销前属于当前代的旧授权，经过后续任意上述迁移仍不能通过会话授权和实时检查。重新授权形成新的记录。 |
| 后量子门限 | 用每个位置一个布尔位的选择列表表示已经解码的位图。证明非 PQ 位置少于 M 与每个恰选 M 个位置的组合都含 PQ 成员等价。成员和守护人都适用。 |
| 算法状态 | 有效 PQ 分类只计 Active 的 PQ 成员。统计包含尚不能签名的位置，结论针对组合结构，不承诺可用性。 |
| 高度与数据长度 | 时间锁按给定出块间隔计算的标称时长、四个签名域前像的长度区分、四种后量子方案的单钥开户与付款长度、ML-DSA-65 门限见证字节预算。实际出块速度、哈希安全性、整笔交易及 GAS 上限另行判断。 |

## 复现与解释

### 关键证明的含义

1. `exact_mask_criterion` 证明两个方向。如果不足 M 个位置不符合 PQ 条件，则每组恰好 M 个位置都有一个符合条件的位置。反方向用 `first_mask_spec` 构造正好 M 个不符合条件的位置。普通名单、守护人名单与按状态分类的名单分别通过 `threshold_masks_iff`、`guardian_masks_iff`、`effective_masks_iff` 接入。该结论对合法的 M、N 才具有业务意义，不能用无合法组合时的空真来判定账户可用。
2. `control_step` 从原模型提取轮换、门限变更、全部撤销、守护人和恢复操作成功后的控制记录。为只讨论计数器，模型允许比真实交易链更多的迁移路径。`trace_counters_monotone` 对路径长度归纳。`revocation_survives_all_traces` 同时覆盖会话授权和实时见证。`finalized_recovery_invalidates_old_proposal_forever` 证明完成恢复后旧权限纪元的提案无法再生效。上述结论不依赖跑到某个固定步数。
3. `policy_timelock_minimum` 证明任意正毫秒间隔下的区块数和标称时长下界。`checked_threshold_window_iff` 检查两个端点能否表示，`timed_single_key_apply_iff` 证明执行窗口和实时条件。`complete_scheme_timeline` 覆盖[四阶段计划](engineering/ALGORITHM-LIFECYCLE.zh-CN.md)。仅在没有最终截止高度的情况下，`retiring_without_cutoff_remains_usable` 描述持续过渡。设置截止高度后，`retired_credential_cannot_pay` 证明从该高度起已登记的旧凭据也不能再付款。
4. `signing_lengths_separate_domains` 证明符合长度约束的四类前像在哈希之前不相同。按 DsaTx、DsaAdmin、DsaGuardian、DsaMsg 的顺序，长度分别为 101、105、108、134 字节。前像不同不等于摘要永不碰撞。
5. `ml_dsa_65_threshold_budget` 覆盖所有 `1 ≤ M ≤ N ≤ 10` 的纯 ML-DSA-65 门限见证。10/10 时普通见证为 33,096 B，创世见证为 52,628 B，两者都在 67,072 B 的单见证调用脚本上限内。模型未据此推导多见证总费用、完整交易可打包性或混合算法的上界。

### 具体编码对照

[样例生成器](../formal/wire_examples.mjs) 从 `protocol/vectors.json` 读取四类前像的长度，核对同域各向量的一致性。管理与守护人向量只提供部分字段，其摘要由协议验证脚本另行复算。另有 113 个等式使用共享 JS 序列化函数实际输出的字节数，其中 3 个为单钥付款、单钥开户和会话，110 个为全部 55 对 M/N 的普通与创世见证。每对选择前 M 位作为固定样例。另外两组完整脚本对照分别取单钥和门限开户标识，核对 60 字节内容及识别结果。这些测试不执行密码学验签。

### 执行方法

在仓库根目录使用 Python 3、Coq 8.18.0 和 Node.js 执行以下命令。WSL 使用 Windows 版 Node.js 和 PowerShell 7 时先执行 `export NODE=node.exe PWSH=pwsh.exe`。缺少 Node.js、PowerShell 或目标 Release DLL 时，部分测试会跳过，应单独核对其运行结果。

```sh
python3 -B -m unittest discover -s formal -p 'test_*.py'
python3 -B formal/verify.py --model-only --output formal/.runs/session
```

[本轮模型验证记录](engineering/iara/MODEL.json)绑定规范、参数、三个模型及会话向量的 SHA-256。回归测试核对两份存档中的输入摘要与证明清单。重新检出时，Git 将证明输入统一为 LF。脚本字节对照由单元测试另行执行。复现时检查 `formal/.runs/session/model-result.json` 中的输入摘要、证明名称、独立列出的 `sessionWireExamples` 和内核验证记录。模型通过时 `modelChecksPassed` 为真。未加 `--model-only` 的默认命令仍须拒绝发布，直到完成 C#、NeoVM 与模型的精化证明。验证工具离线运行，不修改链上状态。

## 会话记录的字节级精化

目标是将 [Schema 1 编解码器](../contracts/native/SmartAccount/SmartAccountRecords.cs) 的存储布局与主模型的 `session_slot` 相联系。新模块 [SmartAccountSessionWire.v](../formal/coq/SmartAccountSessionWire.v) 用大端无符号整数表示字段。合约地址对应原始 20 字节的无符号解释，不经过显示地址的字节反转。

| 记录 | 布局 | 三个计数器的起始偏移 |
| --- | --- | --- |
| 完整会话（58 B） | 版本 1、作用域 1 B、有效高度 4 B、合约 20 B、费用 8 B、三个各 8 B 的计数器 | 34、42、50 |
| 撤销记录（25 B） | 标记 0、三个各 8 B 的计数器 | 1、9、17 |

证明范围为可编码的规范记录。完整记录要求作用域为 1 或 2，合约、费用与权限纪元非零，每个数都在字段宽度内。空槽只表示存储中不存在记录。模型用 `None` 表示格式错误，C# 对错误格式抛出异常。仅对合法编码证明往返一致。重新授权只比较旧记录是否阻止授权，其他权限检查沿用原抽象模型。单独撤销要求现存完整记录且三个计数器都匹配。批量撤销在会话纪元达到 UInt64 上界时不产生下一状态。

[共享向量](../tests/fixtures/session-slot-refinement.json) 中同一行同时给出逻辑字段、完整编码和撤销编码。Coq 与原生单测各自核对这些独立期望值。[原生测试](../tests/SmartAccount.Native.Tests/UT_SmartAccount_VectorsAndAbi.cs) 对每行的两种记录先核对原值，再对三个计数器的 7 个非空子集分别翻转同一位，遍历全部 64 位，共 `3 × 2 × (1 + 7 × 64) = 2,694` 次比较。有限样例不构成任意 C# 程序、异常行为、IL 或 NeoVM 执行的等价证明。该验证不改变合约和 ABI，不需要部署或迁移。

## BoundCall 调用脚本（`scopeMode = 3`）

会话作用域模式 3 在 58 B 会话记录之后追加一条调用约束，并要求交易脚本恰为那一次调用。[模型](../formal/research/BoundCall.v)用 `list N` 表示字节（每个元素小于 256），证明匹配器对同一次调用只接受一种编码。该模型属于研究性质，不计入 v1 的证明数量。

| 证明 | 已证明的性质 |
| --- | --- |
| `read_int_encodes`、`push_int_decodes` | 被接受的整数压栈就是所读数值的最短编码；最短编码读回同一个数值 |
| `read_data_sound`、`read_data_push` | 被接受的数据压栈就是目标字节的最小 `PUSHDATA`，且不超过字段上限 |
| `parse_constraint_canonical` | 一条约束只有一种被接受的编码，因为 `terms` 恰好消耗整条记录 |
| `take_data_sound`、`take_amount_sound`、`take_count_sound`、`take_target_sound` | 匹配器读到的每个字段都是其编码值，金额落在上限内，目标之后的尾部字节固定 |
| `recognize_sound` | 被接受的脚本恰为所读调用的模板：第一个参数之前没有多余字节，字段之间没有空隙，没有填充，也没有其他操作码 |

2026-12-17 的 Coq 8.18.0 运行复核了上述 42 条定理与引理，逐条 `Print Assumptions` 均为 `Closed under the global context`，`coqchk` 独立复核后报告 `Axioms: <none>`。[测试脚本](../formal/test_bound_call_research.py)另外施加 12 个变异：每个变异去掉一条规范条件，变异后的模型在所有证明改为 `Admitted` 时仍须通过类型检查，而完整编译必须至少有一处证明失败。12 个变异全部被拒绝。

模型没有证明 C# 匹配器、NeoVM 指令集与已部署合约清单同模型一致，也没有把"目标不得为零地址"写成定理。[原生随机测试](../tests/SmartAccount.Native.Tests/UT_SmartAccount_BoundCallFuzz.cs)用独立的前向模型比对随机脚本与变异脚本，`SA_FUZZ_SEED` 与 `SA_FUZZ_ITERATIONS` 选择运行参数。[差分语料](../formal/bound-call-corpus.mjs)固定 283 个用例，要求共享 JavaScript 构建器、原生匹配器与独立识别器给出相同结论。

```sh
python3 -B -m unittest formal.test_bound_call_research
```
