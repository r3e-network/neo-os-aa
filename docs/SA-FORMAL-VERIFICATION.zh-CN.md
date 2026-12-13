# Neo N3 SmartAccount 与后量子协议形式化验证

**协议模型通过 76 条证明，编译指令模型另通过 11 条证明。三个原生方法已与本次 Release DLL 对照。完整的 C# 与 NeoVM 精化门槛仍然开放。** 原始验证使用 Coq 8.18.0、OCaml 4.14.1 和 Node.js 24.15.0。本轮使用 Rocq 9.0.1 复核扩展后的协议模型和编译指令模型。新增的钱包派生实现由跨语言向量验证，不在这些证明的范围内。协议验证脚本同时核对了 23 个原生方法、13 个事件、55 条协议需求及 8 份 NEP。需求检查核对覆盖标记，不代表 55 条需求都已形式化。

| 检查 | 实测结果 |
| --- | --- |
| 主模型 | 47 条证明全部闭合 |
| 联合模型 | 16 条定理和 3 条引理，全部闭合。新增单签证明覆盖登记值与当前承诺、授权代际的匹配，无关密钥行不影响结果，以及轮换后旧代际失效。哈希、方案可用性和验签函数为抽象参数。|
| 会话记录模型 | 10 条证明全部闭合，覆盖大端字段、两种记录、代际判断与批量撤销上界 |
| 编译指令 | 11 条定理和引理闭合，另有 3 条具体方法的指令对照等式 |
| 独立复核 | 模型与编译指令两次检查各复核 4 个模块，共用主模型和联合模型。逐条 `Print Assumptions` 均为 `Closed under the global context` |
| 原模型变异检查 | 52 个变体的定义均可通过类型检查，52 个变体的证明均被拒绝。该统计只覆盖主模型 |
| 具体编码对照 | 119 个 SDK 长度等式和 6 个会话编解码样例通过编译与内核复核，单列于通用证明之外 |
| 原生测试 | 1,576 项 Release 测试通过。会话向量测试核对两种记录的实际字节，执行 2,694 次代际比较 |
| 运行器回归 | 14 项协议模型测试和 3 项编译指令测试全部通过，无跳过。默认实现门槛返回退出码 1，符合当前未完成精化的状态 |

## 对编译后原生方法的检查

[CIL 模型](../formal/coq/SmartAccountCil.v) 解释三个方法用到的指令，按字节偏移执行短跳转。输入为本次本地 Release 构建的 `Neo.dll`，SHA-256 为 `e6d51d5c2ea7ddf9287d66683d76fae58165146dea6dcc4b3a7d8a9f14fde207`。原生测试目录的副本具有相同摘要。其他构建需要单独验证。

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

验证对象为 [协议正文](../protocol/NEO_SmartAccount_Protocol.md) 和 [参数表](../protocol/profile.json) 对应的 Coq 模型。使用仓库当前指纹 `66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6`。早期的 `fa952e80…` 版本不在本次结论内。

主模型 [SmartAccountWitnessFirst.v](../formal/coq/SmartAccountWitnessFirst.v) 定义状态、操作和授权谓词。[联合证明](../formal/coq/SmartAccountPostQuantum.v) 直接导入这些定义。每条证明均须以 `Qed` 结束，通过 `Print Assumptions` 和独立内核检查。签名校验结果、可信的算法分类、已经解析的掩码和网络参数是模型输入。

| 性质 | 量化范围与边界 |
| --- | --- |
| 账户状态迁移 | 针对同一已建立账户，归纳证明任意有限次成功操作后四个计数器不回退。计数器用自然数表示，不覆盖机器整数溢出。 |
| 会话失效 | 一次全部撤销前属于当前代的旧授权，经过后续任意上述迁移仍不能通过会话授权和实时检查。重新授权形成新的记录。 |
| 后量子门限 | 用每个位置一个布尔位的选择列表表示已经解码的位图。证明非 PQ 位置少于 M 与每个恰选 M 个位置的组合都含 PQ 成员等价。成员和守护人都适用。 |
| 算法状态 | 有效 PQ 分类只计 Active 的 PQ 成员。统计包含尚不能签名的位置，结论针对组合结构，不承诺可用性。 |
| 高度与数据长度 | 时间锁按给定出块间隔计算的标称时长、五个签名域前像的长度区分、ML-DSA-65 见证字节预算。实际出块速度、哈希安全性、整笔交易及 GAS 上限另行判断。 |

## 复现与解释

### 关键证明的含义

1. `exact_mask_criterion` 证明两个方向。如果不足 M 个位置不符合 PQ 条件，则每组恰好 M 个位置都有一个符合条件的位置。反方向用 `first_mask_spec` 构造正好 M 个不符合条件的位置。普通名单、守护人名单与按状态分类的名单分别通过 `threshold_masks_iff`、`guardian_masks_iff`、`effective_masks_iff` 接入。该结论对合法的 M、N 才具有业务意义，不能用无合法组合时的空真来判定账户可用。
2. `control_step` 从原模型提取轮换、门限变更、全部撤销、守护人和恢复操作成功后的控制记录。为只讨论计数器，模型允许比真实交易链更多的迁移路径。`trace_counters_monotone` 对路径长度归纳。`revocation_survives_all_traces` 同时覆盖会话授权和实时见证。`finalized_recovery_invalidates_old_proposal_forever` 证明完成恢复后旧权限纪元的提案无法再生效。上述结论不依赖跑到某个固定步数。
3. `policy_timelock_minimum` 对任意正的毫秒间隔证明区块数不低于基线，且按该间隔计算的标称总时长不低于基线时长。`retirement_is_permanent_for_fixed_schedule` 以算法计划不变为前提，证明已进入 Retiring 的算法在之后仍可用于存量验证，不能新增采用。
4. `signing_lengths_separate_domains` 证明符合长度约束的五类前像在哈希之前不相同。按 Dnative、DsaTx、DsaAdmin、DsaGuardian、DsaMsg 的顺序，长度分别为 37、101、105、108、134 字节。前像不同不等于摘要永不碰撞。
5. `ml_dsa_65_threshold_budget` 覆盖所有 `1 ≤ M ≤ N ≤ 10` 的纯 ML-DSA-65 门限见证。10/10 时普通见证为 33,096 B，创世见证为 52,628 B，两者都在 67,072 B 的单见证调用脚本上限内。模型未据此推导多见证总费用、完整交易可打包性或混合算法的上界。

### 具体编码对照

[样例生成器](../formal/wire_examples.mjs) 从 `protocol/vectors.json` 读取五类前像的长度，核对同域各向量的一致性。管理与守护人向量只提供部分字段，其摘要由协议验证脚本另行复算。其余 114 个等式使用共享 JS 序列化函数实际输出的字节数，其中 4 个为原生统一见证、单钥、单钥开户和会话，110 个为全部 55 对 M/N 的普通与创世见证。每对选择前 M 位作为固定样例。长度测试不执行密码学验签。

### 执行方法

在仓库根目录使用 Python 3、Rocq 9.0.1 和 Node.js 执行以下命令。WSL 使用 Windows 版 Node.js 时先执行 `export NODE=node.exe`。缺少 Node.js 时编码对照测试会标为跳过，应单独核对其运行结果。

```sh
python3 -B -m unittest discover -s formal -p 'test_*.py'
python3 -B formal/verify.py --model-only --output formal/.runs/session
```

检查 `formal/.runs/session/model-result.json` 中的输入摘要、证明名称、独立列出的 `sessionWireExamples` 和内核验证记录。模型通过时 `modelChecksPassed` 为真。未加 `--model-only` 的默认命令仍须拒绝发布，直到完成 C#、NeoVM 与模型的精化证明。验证工具离线运行，不修改链上状态。

## 会话记录的字节级精化

目标是将 [Schema 1 编解码器](../contracts/native/SmartAccount/SmartAccountRecords.cs) 的存储布局与主模型的 `session_slot` 相联系。新模块 [SmartAccountSessionWire.v](../formal/coq/SmartAccountSessionWire.v) 用大端无符号整数表示字段。合约地址对应原始 20 字节的无符号解释，不经过显示地址的字节反转。

| 记录 | 布局 | 三个计数器的起始偏移 |
| --- | --- | --- |
| 完整会话（58 B） | 版本 1、作用域 1 B、有效高度 4 B、合约 20 B、费用 8 B、三个各 8 B 的计数器 | 34、42、50 |
| 撤销记录（25 B） | 标记 0、三个各 8 B 的计数器 | 1、9、17 |

证明范围为可编码的规范记录。完整记录要求作用域为 1 或 2，合约、费用与权限纪元非零，每个数都在字段宽度内。空槽只表示存储中不存在记录。模型用 `None` 表示格式错误，C# 对错误格式抛出异常。仅对合法编码证明往返一致。重新授权只比较旧记录是否阻止授权，其他权限检查沿用原抽象模型。单独撤销要求现存完整记录且三个计数器都匹配。批量撤销在会话纪元达到 UInt64 上界时不产生下一状态。

[共享向量](../tests/fixtures/session-slot-refinement.json) 中同一行同时给出逻辑字段、完整编码和撤销编码。Coq 与原生单测各自核对这些独立期望值。[原生测试](../tests/SmartAccount.Native.Tests/UT_SmartAccount_VectorsAndAbi.cs) 对每行的两种记录先核对原值，再对三个计数器的 7 个非空子集分别翻转同一位，遍历全部 64 位，共 `3 × 2 × (1 + 7 × 64) = 2,694` 次比较。有限样例不构成任意 C# 程序、异常行为、IL 或 NeoVM 执行的等价证明。该验证不改变合约和 ABI，不需要部署或迁移。
