# SmartAccount 后量子方案

> **状态（2026-11-30）：设计稿，尚未实现任何部分。** 此处提到的模块、脚本模板与核心改动在本仓库中都还不存在。
> 「复杂度事实」一节的比例数字来自本地探针（工作区根目录下的 `.work/pq-gas-probe`，不在本仓库内），
> 运行在本分支所固定的核心构建上。本设计已在 2026-11-30 对照核心与模块的现行源码审计过；
> 下文引用的每一个上限与模块行为都读自这些代码。
> 2026-12-04 再补充：协议设计阶段不放价格。已删去全部 GAS 金额与定价规则，相关结论改写为复杂度论证；
> 「gas 估算」一节改为「复杂度」。
> 2026-12-04 再补充：主算法改为 UOV-Is-pkc（与共识同一算法），ML-DSA-65 为备用族，两个原语同批进入核心；
> 新增核心公钥登记表（公钥存链上，地址只引用公钥哈希），见证容量不再改动，SLH-DSA 不再登记。
> 2026-12-04 补充：新增「评估」一节（在 SA 里登记抗量子密钥并由 SA 验证，是否可行、要不要改 `CheckWitness`、
> 谁能保留地址、给用户选什么算法），「与比特币、以太坊的对比」改写为按当日资料的跨链对比，工作清单增加 13–15 项。
> 2026-12-04 拍板（四项）：登记表就放在 `CryptoLib`，不另设原生合约；硬分叉定名 `HF_PostQuantum`，可选启用，
> 与共识路线图第 3 阶段共用同一次分叉；UOV-Is-pkc 尚未标准化的退出路径见「风险与退出路径」一节；
> 换钥登记表与托管地址的治理边界定稿（工作清单第 16 项，规范见换钥登记表规范 3.8 节）。
> 2026-12-04 晚再次对照核心源码审计，更正了本注记及由它生成的全部产物：`MaxStorageValueSize` 与 UOV-Is-pkc 公钥之差是
> 1,041 字节（「41」是漏写了「1,0」）；模块槽位存的是 32 字节公钥哈希，33 字节的是槽位记录；「评估」一节有两句仍把
> `schemeId` 放在 blob 里；混合策略只点明了两个可作门限成员的 P-256 模块之一；共识地址的换钥边界靠作用范围划定，
> 不是登记时的一条规则（换钥规范与参考实现都没有这条规则）；`registerPqKey` 要声明其事件所需的调用标志。

## 术语

读这份设计前需要分清的几个词，其余术语沿用 SA-SPEC 与 SA-MODULE-PROTOCOL。

| 术语 | 含义 |
|---|---|
| `schemeId` | 算法编号，1 字节。`0x01` = UOV-Is-pkc，`0x02` = ML-DSA-65；`0x00` 与 `0x03`–`0xFF` 无效。它是**密钥的属性**，不是入口的属性：同一把密钥用在共识、托管、守护人还是验证器槽位，编号都一样。它与 `NamedCurveHash`（以及钱包密钥格式里的 `curveId`）是**两个独立的命名空间，不得互换**：这里的 `0x01`/`0x02` 选后量子算法，那里的 22/23 选 ECDSA 曲线 |
| `keyHash` | `SHA-256(U8(schemeId) ‖ publicKey)`，32 字节。脚本与槽位只带它，不带公钥 |
| 公钥登记表 | `CryptoLib` 存储区里按 `keyHash` 存公钥的那张表，键 `0x01 ‖ keyHash`，值 `U8(schemeId) ‖ publicKey`。只增不删、任何人可登记 |
| blob v1 | 操作签名字段（操作第 11 字段）的模块自定义编码：`keyIndex(1) ‖ signature(n)`。核心把它当不透明字节。算法不在 blob 里：模块按 `keyIndex` 查槽位记录得到 `schemeId` |
| `keyIndex` | 密钥在验证器实例里的槽位，0–15 |
| PQ 签名脚本 | 每把密钥一段的**验证脚本**（不是已部署合约）。内嵌 `keyHash`，自己拼被签消息并调 `pqVerifyByKeyHash`；地址就是这段脚本的哈希 |
| 仅验证器账户 | 托管是 PQ 签名脚本的账户。`IsSignatureContract` 为假，内建路由（验证器 0）拒绝它，所有操作走验证器路由 |
| 强制验证器 | 动作 7 `[7, validatorId, true]` 把某个验证器实例设为账户的唯一路由。设了它，内建路由与其它独立路由都不再生效 |
| 混合策略 | 花名册 `[MultiSigValidator(P-256), PQValidator]` 的门限策略（`P256Validator` 实例同样可以坐 P-256 这一席，两个模块都是门限成员候选）。法定人数 2 = AND（两个签名都要），1 = OR（任一） |
| 换钥登记表 | `ContractManagement` 里「该地址的见证改由目标判定」的登记。**与公钥登记表是两回事**：它改判定主体，不作用于共识地址；公钥登记表只提供公钥字节 |

## 目标与威胁模型

Shor 算法会攻破所有依赖椭圆曲线或有限域离散对数的签名：P-256 托管签名、Neo 的 `CheckSig`、
dBFT 验证人多签。哈希类对象不会被攻破，只会被 Grover 算法削弱（256 位哈希保留 128 位原像抗性；
160 位地址保留 80 位）。

本方案保护 SA 认证主体的四个位置：

| 主体 | 今天 | 认证路径 | 本方案之后 |
|---|---|---|---|
| 用户操作 | P-256 签名，内建路由（验证器 0） | `Helper.IsSignatureContract` | PQ 验证器模块（与算法无关的路由） |
| 托管见证 | P-256 密钥 | 对任意脚本哈希的 `CheckWitness` | PQ 签名脚本 |
| 治理提案人 | 托管 | 对托管的 `CheckWitness` | PQ 签名脚本 |
| 恢复守护人 | P-256 密钥 | `CheckWitness` 法定人数 | 每位守护人一个 PQ 签名脚本 |

本方案里每一个后量子签名签的都是一个 SHA-256 摘要（操作摘要、成员摘要或交易哈希），所以不论用哪个
算法族，靠碰撞伪造的难度都以 SHA-256 的抗碰撞性为上限（NIST 第 2 类）。

**共识与账户是同一个账户系统，不是两套设计。** 链上只有一个地址体系、一张公钥登记表、一套 `schemeId`、
一批验签原语：验证人是这个系统里的一类账户，共识签名是它的一种用法，用户交易签名是另一种用法。
本文写账户侧的模块、脚本与迁移；协议与核心部分（委员会缓存、候选人登记、区块头校验按 `keyHash` 查表）
见共识路线图 11.1 节。一把密钥登记一次即可跨入口使用。

范围之外：状态与交易哈希（已是哈希类）、BLS12-381 原生合约（不抗量子，SA 未使用）。

**登记表的状态膨胀边界。** 登记表只增不删且任何人都可以登记，所以它是一个开放的状态写入面：每一把
UOV-Is-pkc 公钥永久占用约 66 KB 状态。边界由三条既有规则给出，不需要新机制：单笔交易上限
`Transaction.MaxTransactionSize` = 102,400 字节，一把公钥 66,576 字节，所以一笔交易至多登记一把；
登记要付的存储价格按字节计（`engine.StoragePrice`，由核心在发布时与其它原生方法一起设定），所以膨胀
是付费的而不是免费的；条目不可删除只影响已经引用它的地址，攻击者写入的条目不会被任何账户引用，
因此不改变任何判定。实现侧应当按字节计存储价格，不要给 `registerPqKey` 定价为与公钥长度无关的常数，
否则这把登记就成了一条廉价的状态写入通道。

## 复杂度事实

**定价不在本设计范围。** 执行费系数、各原语价格、见证共用的验证上限（`Helper.MaxVerificationGas`）与存储价格
都是平台参数，可以随实现一起设定和调整。协议设计只约束每个操作的**复杂度**——验签次数、哈希调用次数、
传输与存储的字节数；下面只给这些，不给 GAS 数字。字节数上限（见证脚本、签名字段、交易大小）是共识规则，
不是价格。

| 项目 | 数值 | 结论 |
|---|---|---|
| `CryptoLib.sha256`（32 字节输入，从 NeoVM 调用）对比 `System.Crypto.CheckSig`（P-256） | 一次哈希调用约等于两次 P-256 验签（探针实测的相对值） | 在合约里做哈希，代价与验签同一量级 |
| `Helper.MaxVerificationGas` | 一笔交易的全部见证共用一份验证上限 | 平台参数；设计不依赖它的具体数值 |
| `Witness.MaxInvocationScript`、`Witness.MaxVerificationScript` | 各 1024 字节 | ML-DSA-65 的 3309 字节签名装不进调用脚本；UOV-Is-pkc 的 96 字节签名装得下，所以见证容量不需要改 |
| `ApplicationEngine.MaxStorageValueSize` | 65,535 字节 | 比 UOV-Is-pkc 的公钥少 1,041 字节：合约存不下整把公钥，所以公钥只能放在原生合约的存储区（公钥登记表） |
| `Transaction.MaxTransactionSize` | 102400 字节 | 节点要处理的最大交易不变 |
| 每字节网络费、存储价格 | 平台参数 | 不在设计范围；对应的字节数见「复杂度」一节 |

哈希签名即使采用最短可行的 Winternitz 参数（67 条链、每链 16 步，再加 Merkle 路径）也至少需要
500 次哈希调用。按上面的比例，一次验签相当于约一千次 P-256 验签，而且每一次都是跨合约边界的系统调用；
纯 NeoVM 实现 ML-DSA 同样不可行（每一次 Keccak 置换都要成千上万次哈希调用）。由此得到两个结论。第一，
后量子验签必须是原生原语：价格可以调，复杂度调不掉。第二，只有原语只能保护验证器路由：SA 里对托管、
守护人与授权方的每一次检查都是 `CheckWitness`，走的是见证脚本。本方案不扩见证容量，而是让见证只带签名：
公钥放进第 0 层的公钥登记表，验证脚本只引用公钥哈希（108 字节），调用脚本只带 96 字节的 UOV-Is-pkc 签名，
两者都远低于现行的 1024 字节上限。哈希签名模块今天在技术上仍可通过验证器路由安装（经验证器路由的签名在应用触发里
验证，不受见证脚本长度限制），但每次验签至少 500 次哈希调用，这只适合作为临时应急桥接，
不能作为设计本身。

## 第 0 层 - 平台改动（核心，硬分叉门控）

核心可以改。两项改动在同一个硬分叉标志 `HF_PostQuantum` 下发布，与共识路线图第 2、3 阶段是**同一次硬分叉、
同一个账户系统**：两边要的是同一批原语与同一张登记表，节点运营者不必为账户侧功能再升级一次。
它是**可选启用（opt-in）**的硬分叉，与
`HF_SmartAccountV1`、`HF_ImplicitBlockWitness` 一样：不写高度就不激活，可以夹在两个已配置的硬分叉之间；
后续若有强制分叉依赖它，则按既有规则不得跳过。两项都写进 NEP 草案：
[nep-cryptolib-post-quantum.mediawiki](nep-cryptolib-post-quantum.mediawiki)
（[中文阅读版](NEP-CRYPTOLIB-POST-QUANTUM.zh-CN.md)）。见证容量不改（理由见「复杂度事实」）。

**原生原语。** 在 Neo N3 里，密码学的原生 syscall 面就是 `CryptoLib` 原生合约：它上的
`[ContractMethod]` 可以被任何合约、任何验证脚本调用，这正是模块与见证需要的。不额外增加
`ApplicationEngine` 互操作。

* `uovIsPkcVerify(byte[] message, byte[] publicKey, byte[] signature) -> bool`，
  UOV-Is-pkc（pqov 参数集，NIST 附加签名第三轮；NIST 类别 1；公钥 66,576 字节，签名 96 字节），
  对 `message` 纯模式验签。**主族。**
* `mldsa65Verify(byte[] message, byte[] publicKey, byte[] signature) -> bool`，
  FIPS 204 ML-DSA-65（NIST 第 3 级；公钥 1952 字节，签名 3309 字节）。**备用族**：安全假设（格）与多变量不同，
  并且已经标准化。它与主族在同一次硬分叉里进入核心，所以以后从 UOV 换到 ML-DSA 不需要再分叉。
* 两个方法都是确定性验签、常量时间比较，参数顺序沿用现有的 `verifyWithEd25519`。激活沿用
  `verifyWithEd25519` / `HF_Echidna` 的模式：标志之前两个方法都 fault；`CryptoLib` 其余部分不变。
* 定价不在本设计范围。两个方法的价格（`CpuFee`）由核心在实现时与现有价格表一起设定，可随后续发布调整；
  协议只约束复杂度：一次调用完成一次验签，不读状态。

**公钥登记表。** UOV-Is-pkc 的公钥有 66 KB，放不进验证脚本（上限 1024 字节），而 NEO 的地址是验证脚本的哈希，
所以公钥和地址必须分开：公钥登记一次存在链上，脚本里只放它的哈希。登记表放在 `CryptoLib` 原生合约的存储区
（前缀 `0x01`）。**拍板：就放在 `CryptoLib`，不另设原生合约。** 三条理由：PQ 签名脚本只有一次
`System.Contract.Call`，登记表与验签原语同合约才能一次调用完成「查表 + 验签」，否则脚本要么多一次跨合约调用、
要么得为每把密钥部署一个包装合约，地址就不能由脚本模板离线推导；原生合约直接写自己的存储区，不受合约存储
单值 65,535 字节的限制；`pqVerifyByKeyHash` 因此不跨合约。

* `registerPqKey(schemeId, publicKey) -> byte[32]`：`schemeId` 为 1 或 2，`publicKey` 与算法严格等长
  （66,576 或 1952 字节）。键是 `keyHash = SHA-256(U8(schemeId) ‖ publicKey)`，值是 `[schemeId, publicKey]`。
  任何人都可以登记；已存在则原样返回同一个 `keyHash`，不重复写。登记表只增不删：删掉一把公钥，会让所有
  引用它的地址永久失效。发事件 `PQKeyRegistered(schemeId, keyHash)`，事件里不含公钥字节。
* `pqVerifyByKeyHash(message, keyHash, signature) -> bool`：按 `keyHash` 取公钥，按 `schemeId` 分派到对应的
  原语；`keyHash` 不在登记表里、或签名与算法长度不符，返回 `false`。不写状态，可以在只读调用里使用。
* `getPqKey(keyHash) -> [schemeId, publicKey]`：`safe` 方法，供钱包与浏览器读取。
* 登记表同时服务共识：委员会缓存存 32 字节的 `keyHash`，区块头校验按哈希从这张表取验证人公钥。
  登记表因此进入共识判定路径，必须只增不删；权威只来自委员会缓存与 `NextConsensus`，登记本身不授予任何权限。
* `registerPqKey` 写状态，因此**不得**标为 `safe`：`safe` 方法的调用标志会被剥掉 `WriteStates`，登记会 fault。
  另外四个方法都是只读的。

原生合约直接写自己的存储区，不受合约存储单值 65,535 字节的限制，所以一把 66,576 字节的公钥是一个存储值。
每把登记的公钥永久占约 66 KB 状态（ML-DSA-65 是 1.9 KB），这是选 UOV-Is-pkc 的固定代价。

`CheckSig` 与现有哈希方法的行为、地址推导 RIPEMD160(SHA256(script)) 都不改；价格与验证上限如何随新原语
调整，不在本设计范围（见「复杂度事实」）。两种签名都在操作限额之内（签名字段 8192 字节，操作 16384 字节），
所以 SmartAccount 原生合约本身不改。

## 第 1 层 - 签名blob（操作签名字段的模块自定义编码）

核心把签名字段（操作第 11 字段）当作不透明数据。blob v1 是固定的字节布局，不是序列化数组，模块不需要反序列化：

| 偏移 | 长度 | 字段 | 规则 |
|---|---|---|---|
| 0 | 1 | `keyIndex` | 0–15：密钥在验证器实例里的槽位 |
| 1 | n | `signature` | 与该槽位登记的算法严格等长：96 或 3309 字节 |

因此一个 blob 是 97 字节（UOV-Is-pkc）或 3310 字节（ML-DSA-65）。公钥不随操作传输：每把密钥的公钥在公钥登记表里只存一次，模块按 `keyIndex` 记它的哈希。

**blob 不带 `schemeId`，算法只有一个来源。** 槽位记录里已经存着 `[schemeId, keyHash]`，
模块按 `keyIndex` 查槽位就得到算法，所以 blob 里再放一份 `schemeId` 是纯冗余：它会让同一个
字段有两个可被写成不同值的地方，而规范必须额外规定「两者不一致时以谁为准」。去掉它之后，
`schemeId` 在链上只有一个权威来源（槽位记录），签名长度必须与它一致，否则拒绝——长度校验
本身就排除了「用 A 算法的签名冒充 B 算法」，因为两个算法的签名长度不同（96 与 3309）。
这也让 blob 与 `P256Validator` 的叶子形状一致：那条叶子同样只带签名，不带算法编号。

**签名对象。** 模块用本算法族的纯模式验签，不预哈希、不加上下文串，消息是 32 字节。在独立路由上
（`validatorId` 就是 PQValidator 实例），消息是核心传给 `validateUserOp` 的操作摘要 `D`。在策略之下，
消息是成员摘要 `D_i = SHA256(memberPreimage)`，其中 80 字节的 `memberPreimage` 为
`UTF8("NeoSmartAccount/ThresholdMember") ‖ U1(4) ‖ D ‖ U64BE(memberModuleId) ‖ U64BE(memberCredentialGeneration)`，
与已发布的叶子所用的字节相同（`contracts/plugins/validators/ValidatorPayload.cs`）：一个成员的批准不能
顶替持有同一把密钥的另一个成员，并且随该成员的凭证代次一起失效。`D` 已经绑定协议版本、网络、核心哈希、
accountId、`validatorId`、`credentialGeneration`、`authorityEpoch`、`configurationNonce` 与全部未签字段
（SA-MODULE-PROTOCOL §4.3），所以 blob 自己不再添加任何绑定。

**与 P-256 叶子的不对称，实现时最容易错。** 两个叶子签的**不是同一串字节**，因为平台哈希行为不同：

| 叶子 | 传给验签原语的消息 | 平台是否再哈希 | 实际被签的字节 |
|---|---|---|---|
| P-256（`P256Validator`） | 32 字节摘要 `D`（独立路由）或 `D_i`（策略下）——`ValidatorPayload.SigningDigest` 两条路都返回摘要，独立路由直接返回 `operationDigest` | **是**：`verifyWithECDsa(..., secp256r1SHA256)` 对 `message` 做一次 SHA-256，且没有平台入口验证原始摘要 | `SHA256(D)` 或 `SHA256(D_i)` |
| 后量子（`PQValidator`） | 同一个 32 字节摘要 `D` 或 `D_i` | **否**：纯模式，消息原样进入算法 | `D` 或 `D_i` 本身 |

所以两个叶子**交给验签原语的是同一串 32 字节**，差别只在平台对 P-256 那一条再哈希一次：后量子签名者签的
32 字节，等于 P-256 签名者所签的 `SHA256(同一摘要)`——两者覆盖同一份语义内容，但**签名输入不同**。
`ValidatorPayload.cs` 的注释已经写明 P-256 侧「never pass a digest here」：把 32 字节摘要
交给 P-256 入口会被二次哈希、拒绝每一个真实签名（有负向向量锁定）。后量子侧反过来：不能把 preimage 交给
`pqVerifyByKeyHash`，因为纯模式不会再哈希，签名者签的是摘要。混合策略里同一个成员摘要会走出两条不同的
签名输入，钱包必须按叶子的 `schemeId` 分别构造，不能共用一段待签数据。

**组合信封。** 在门限路由上，签名字段就是现有的成员列表 `[[memberModuleId, blob], ...]`
（成员 id 严格递增，1–10 条，上限来自 `SmartAccountModuleProtocol.MaxCompositeMemberValidators`），
用 NeoVM 二进制序列化器（`StdLib.serialize`）编码；每个叶子取自己的那一条。
序列化器每条只多几个字节（成员 id 为小整数时 1 字节），所以两种成员的字段是：

| 成员组合 | 序列化字段（成员 id 为小整数） | 相对 8192 上限 |
|---|---|---|
| P-256 + UOV-Is-pkc | 177 字节 | 远低于 |
| P-256 + ML-DSA-65 | 3,392 字节 | 低于 |
| UOV-Is-pkc + ML-DSA-65 | 3,425 字节 | 低于 |

这三个数是用 `BinarySerializer.Serialize` 对 `[[memberModuleId, blob], ...]` 实测出来的，
不是算出来的；成员 id 变大时每条会多几个字节（id 到 2^32 时两成员约多 8 字节），
所以钱包与 SDK 要按序列化后的实际长度校验，不能用这张表当上限。
一次操作可以同时带两个后量子族的签名。**但成员数是硬约束：ML-DSA-65 的 blob 有 3,310 字节，
`SignatureBytesMax` 只有 8,192 字节，所以一个门限策略里最多只能有两名 ML-DSA-65 成员
（实测 6,640，仍在上限内；3 名实测 9,959，超限）。**
UOV-Is-pkc 的 blob 只有 97 字节，10 名成员全用 UOV 实测 1,042 字节，远在上限内，
所以成员数上限对主族不构成约束。钱包与 SDK 在构造门限策略时必须按成员的实际 `schemeId`
校验字段总长，不能只看成员数。文档上文「三种组合都远低于上限」只对两成员策略成立。

**算法登记表（封闭）。** `0x01` UOV-Is-pkc，`0x02` ML-DSA-65；`0x00` 与 `0x03`–`0xFF` 无效。
新增算法族 = 核心里有对应原语（没有就要一次硬分叉）+ 新登记行 + 新模块代码哈希，blob 布局不变；
已分配的 id 绝不重用于另一种算法。

## 第 2 层 - 模块与签名脚本

**PQValidator**（`moduleType: validator`，`thresholdMemberEligible: true`）。

配置档，即 `getModuleProfile` 返回的规范字节（除名字外与 `P256Validator` 完全相同；摘要在实现时钉住）：

```json
{"callbacks":["validateUserOp","onUserOpComplete"],"capabilities":{"compositeLayer":0,"instanceIsolation":false,"messageCapability":false,"thresholdMemberEligible":true},"contractName":"PQValidator","lifecycle":["onInstall","onUninstall","configure"],"moduleType":"validator","profileVersion":1}
```

`instanceIsolation: false` 表示每个账户一个实例；多把密钥放在它的十六个密钥槽位里。

| 方法 | 调用标志 | 行为 |
|---|---|---|
| `onInstall(accountId, moduleId, moduleType, initData)` | 可写 | `initData` 为 `[]` 或一条 `addKey` 命令；保存第一把密钥。没有有效密钥的实例不批准任何操作 |
| `configure(accountId, moduleId, moduleType, configData)` | 可写，仅核心配置帧 | 下面两条命令；这是唯一的密钥管理面，所以密钥变更与 `P256Validator` 的公钥一样走治理路径 |
| `validateUserOp(accountId, digest, operation)` | 只读（`CallFlags.ReadOnly`） | 认证核心调用方，并用 `getAuthorizedModuleId` 解析自己的实例（先成员阶段，再验证阶段），与每个已发布的验证器相同；断言 32 字节摘要；在策略之下取自己那一条；按 blob 的 `keyIndex` 查槽位得到 `[schemeId, keyHash]`（槽位为空即拒绝），断言签名长度与该 `schemeId` 严格等长，调用第 0 层的 `pqVerifyByKeyHash`，返回 `bool`；从不写状态 |
| `onUserOpComplete(accountId, operation, result)` | 可写 | 只认证核心调用方；两个算法族都可多次使用，没有东西要消费 |
| `getKey(accountId, moduleId, keyIndex)` | safe | `[schemeId, keyHash]`，槽位为空时返回空；公钥本身用 `getPqKey(keyHash)` 读 |
| `getKeyIndexes(accountId, moduleId)` | safe | 有效槽位，递增 |

配置命令（`configData` 为其中之一）：

* `["addKey", keyIndex, schemeId, publicKey]`：`keyIndex` 0–15，`schemeId` 1 或 2，`publicKey` 与算法严格等长
  （66,576 或 1952 字节）。模块调用 `registerPqKey` 把公钥登记进核心公钥登记表，槽位里保存 `[schemeId, keyHash]`
  （33 字节）；槽位已占用则拒绝（`SA_OPERATION_MALFORMED`）。
* `["revokeKey", keyIndex]`：清空槽位；最后一把有效密钥不能这样撤销（`SA_OPERATION_MALFORMED`）。
  要一次性杀死实例的全部密钥，仍然用核心的 `revokeModuleCredentials` 动作。
* `[]`：逐字节空操作，通用 configure 调用永不 fault。

**`addKey` 的 66,576 字节公钥走的是配置路径，不受操作上限约束。** `OperationEncodedSizeMax` = 16,384 字节
只约束 UserOp 的编码（args 4,096 + signature 8,192 + hookProofs 4,096），而 `addKey` 的 `configData` 经
`configureModule(accountId, moduleId, data)`、`applyConfigurationActions` 的动作 3 `[3, moduleId, data]`，
或 `createAccount` 初始组的安装动作 `[1, moduleType, moduleHash, profileDigest, initData]` 进入——这三条都是
原生合约的直接调用，参数是 VM 数组，不经过操作编码上限。它们唯一的字节约束是
`Transaction.MaxTransactionSize` = 102,400 字节，所以一把 66,576 字节的公钥装得下，而一笔交易仍然至多登记一把。
实现者不要把 `addKey` 塞进 UserOp 的签名字段：那里只有 8,192 字节，装不下任何后量子公钥。

存储：`0x01 ‖ accountId (20) ‖ moduleId (8，大端) ‖ keyIndex (1) → [schemeId, keyHash]`；实例的密钥槽位由
`onUninstall` 删除。公钥只存在公钥登记表里，不随模块卸载而删除：同一账户的托管地址和验证器密钥可以用同一把
公钥，全链只存一份。（把公钥直接存进模块存储的做法被否决：合约存储单值上限 65,535 字节，66,576 字节的公钥要
分片存取，而且每个模块实例各存一份。）事件（模块发出，只有元数据，从不含密钥字节）：`PQKeyAdded(accountId, moduleId, keyIndex, schemeId)` 与
`PQKeyRevoked(accountId, moduleId, keyIndex)`。`validateUserOp` 里的拒绝返回 `false`，核心报为
`SA_VALIDATION_REJECTED`；模块不定义自己的错误码。

**PQ 签名脚本**（每把密钥一个；它是验证脚本，不是已部署的合约，也不是模块）。它是 Neo 签名合约的后量子
对应物：账户地址就是脚本哈希，脚本随见证一起传输，不部署任何东西。脚本里不嵌公钥，只嵌公钥哈希；
构造平台的签名数据后调用第 0 层的 `pqVerifyByKeyHash`，由它取公钥、验签；调用脚本压入签名：

```text
invocation    PUSHDATA1 <signature>                        ; 96 字节（UOV-Is-pkc）
verification  PUSHDATA <keyHash>                           ; 32 字节
              SYSCALL System.Runtime.GetNetwork
              PUSHINT64 0x100000000  ADD  PUSH4  LEFT      ; U32LE(network)
              SYSCALL System.Runtime.GetScriptContainer
              PUSH0  PICKITEM                              ; transaction hash
              CAT                                          ; 36-byte sign data
              PUSH3  PACK                                  ; [message, keyHash, signature]
              PUSH5                                        ; CallFlags.ReadOnly
              PUSHDATA1 "pqVerifyByKeyHash"
              PUSHDATA1 <CryptoLib hash>
              SYSCALL System.Contract.Call
```

被签的消息是 `U32LE(network) ‖ transactionHash`，与 P-256 见证签的 36 字节相同，所以一个签名只绑定
一条网络上的一笔交易，不能重放。消息从不来自见证。验证脚本 108 字节，调用脚本 98 字节，两段合计 206 字节（序列化后加两个 1 字节长度前缀是 208 字节），
都在现行的 1024 字节上限之内，所以不需要扩见证容量。公钥必须先经 `registerPqKey` 登记并在前一笔交易里确认：
见证在脚本执行之前验证，登记不能和第一笔使用它的交易放在同一笔里。
`CheckWitness` 对托管、守护人、模块管理员、恢复授权与交易发送方原样接受这个地址。
每个见证的验证是一次登记表查找、一次原生验签加一次 `System.Contract.Call`。

**为什么用 `CallFlags.ReadOnly` 而不是 `CallFlags.None`。** `Helper.VerifyWitness` 把非空验证脚本的顶层上下文
设为 `CallFlags.ReadOnly`（`Helper.cs` 的 `engine.LoadScript(verificationScript, … p.CallFlags = CallFlags.ReadOnly)`），
`CallContractInternal` 用 `flags & callingFlags` 求交集，所以子调用的 flags 不会超过 `ReadOnly`。
`pqVerifyByKeyHash` 要读登记表，它要么在原生实现里直接读 `engine.SnapshotCache`（不经过 syscall 的
`ValidateCallFlags`，`None` 也能过），要么走 `System.Storage.Get`（`RequiredCallFlags = ReadStates`，`None` 会
`fault`：「Cannot call this SYSCALL with the flag None」）。**协议不能规定实现走哪一条**，所以见证脚本必须
按最坏情况取 `CallFlags.ReadOnly`（`PUSH5`）。它与 `PUSH0` 同为 1 字节，字节数不变；而且 `ReadOnly` 与
`SmartAccount` 自己的代理脚本（`CreateCallTail(1, CallFlags.ReadOnly, "verify")`）一致。`safe` 标注不能替代它：
`CallContractInternal` 对 `safe` 方法只做 `flags &= ~(WriteStates | AllowNotify)`，不会补上 `ReadStates`。
实现侧应把 `pqVerifyByKeyHash` 标为 `safe` 并直接读 `SnapshotCache`，两处都成立时这条路径在只读调用里也可用。

这条脚本只支持 UOV-Is-pkc：ML-DSA-65 的签名 3309 字节超过调用脚本上限，备用族只走验证器路由。
两种被否决的做法：把公钥嵌进脚本（UOV-Is-pkc 放不下）；每把密钥部署一个 `verify` 合约（多一次部署，链上多一个
合约，地址不能由脚本模板直接推导）。

**混合策略** - 现有的 `ThresholdPolicyModule`，花名册为 `[MultiSigValidator 实例（P-256 密钥）, PQValidator 实例]`
（`P256Validator` 实例同样可以坐 P-256 这一席；两个模块都是门限成员候选，第 1 层的表写的是后者），
权重 1 与 1。法定人数 2 即为 AND（两个签名都要）；法定人数 1 即为 OR（任一密钥）。两个叶子都满足核心的
成员规则（validator 实例、`thresholdMemberEligible`、不是组合层），所以模块与核心都不改。只有当策略是
唯一路由时 AND 才成立：同一个受治理的批次把策略实例设为账户的强制验证器（动作 7，`[7, validatorId, true]`），
这样操作既走不了内建路由，也走不了独立的 PQValidator 路由。

**模块识别。** 配置档 schema 的 `capabilities` 对象是封闭的（四个布尔值），所以签名族不是配置档字段：
钱包通过模块的代码哈希识别签名器，与识别其他标准模块完全一样，SDK 把签名器和已知代码哈希放在一起。
改变编码的模块更新是一个新的代码哈希，绝不是就地修改。

## 第 3 层 - 内建路由

内建路由（验证器 0）按规范保持 P-256。后量子账户是仅验证器账户：它的托管是 PQ 签名脚本，因此
`IsSignatureContract` 为假，内建路由拒绝它；所有操作走验证器路由。管理调用（`createAccount`、冻结、
凭证撤销、治理提案、恢复请求）仍要求托管见证，PQ 签名脚本满足它。SmartAccount 原生合约不改。

新账户直接以这个形态创建，分两笔交易。**第一笔只登记托管公钥**：`registerPqKey(schemeId, custodyPublicKey)`，
约 66 KB，必须先确认，因为托管是 PQ 签名脚本，而见证在交易里的任何脚本运行之前验证。**第二笔是
`createAccount`**，带上 PQ 托管地址及其见证，安装动作里包含治理模块、恢复模块，以及以第一把验证器密钥为
`initData` 的 `PQValidator`——那条 `addKey` 在同一笔交易里登记验证器公钥，不需要再单独前置一笔。
托管与验证器用同一把公钥时（推荐，全链只存一份 66 KB），第二笔的 `addKey` 幂等返回同一个 `keyHash`，
不再写状态。内建授权开关初始为开，但对这种托管不起作用；之后用一个受治理的动作把它关掉。它不需要迁移。

## 迁移路径（地址不变）

核心只有一个改托管的入口：`resetAccount`，只能通过账户已安装的恢复模块、在其延迟（7 到 90 天）之后到达。
现行模块决定了重置做什么：它把账户组合里的每个合约以新的模块 id、空的安装数据重新装上，所以全部模块私有
状态（验证器密钥、策略花名册、恢复策略、钩子设置）都没了，内建授权重新打开，强制验证器被清空。
这个事实决定了顺序：

1. **开启混合**：装上带 PQ 密钥的 `PQValidator`，然后经治理路径把策略登记为 `[P-256 成员, PQ 成员]`、
   法定人数 2，并把它设为强制验证器。每次操作携带两个签名；账户地址与历史不变。这一步同时要确保已装一个
   配置好策略的恢复席位，第 2 步需要它。
2. **托管转为 PQ**：三笔交易。
   1. `beginRecovery(accountId, pqCustody)`，带两个见证：当前托管（或恢复授权，或守护人法定人数），以及
      PQ 签名脚本本身，它证明新密钥能签名。请求钉住权威纪元、配置 nonce 与恢复策略，所以在它执行之前
      配置不能变；这期间操作继续走混合策略。
   2. 延迟到期后任何人都可以调用 `executeRecovery(accountId)`。此时托管已是 PQ 地址，权威纪元推进，
      组合恢复了但没有配置。内建路由按规则打开，但它拒绝 PQ 托管，而且没有任何验证器持有密钥，
      所以账户不验证任何操作：它是关闭的，不是暴露的。
   3. PQ 托管提出一个治理批次：`PQValidator` 的 `addKey`、恢复策略（使用 PQ 守护人地址）、钩子设置，
      如果需要，再加策略花名册与强制验证器。治理成熟期（24 小时）过后它确认该批次。账户从那个区块起
      重新可用，只有 PQ，P-256 密钥不再是签名者。
3. **守护人与恢复授权转为 PQ**：每个守护人地址与恢复授权，通过受治理的恢复配置换到各自的 PQ 签名脚本，
   可以放在第 2 步的批次里，也可以单独做；它们的时间锁不变。

第 2 步的代价是：恢复延迟期间配置冻结，之后至少 24 小时账户不能操作。顺序很重要：已在确认交易中暴露的
公钥，在密码学相关量子计算机出现之后仍然可被攻击，而一把 P-256 托管密钥就足以发起恢复，所以第 1、2 步
必须在该日期之前完成，而不是之后。本方案以以太坊基金会对该日期的估计（距 2026 年 8 到 12 年）作为规划期限。

## 设计依据与边界

本节回答实现者与审计者最常问的四个问题：为什么不用改 `CheckWitness`、为什么只登记密钥不够、
谁要搬地址、为什么 UOV-Is-pkc 未标准化仍可选它。**它是设计的依据，不是协议的一部分**；
规范文本是上面的第 0–3 层与「迁移路径」。

### 为什么不需要改 `CheckWitness`

`Helper.VerifyWitnesses`（`Helper.cs:335-362`）只有两条路：验证脚本非空时把它当作 VM 脚本执行，只要求
「脚本的哈希等于见证声明的哈希」且「不是原生合约」；验证脚本为空时调用已部署合约的 `verify`。两条路都是
「账户的验证逻辑由账户自己定义」，平台不关心里面是哪种签名。SA 账户的验证脚本是一段 60 字节的代理
（`SmartAccountProtocol.CreateVerificationScript`），账户地址就是它的哈希，所以 SA 账户的交易见证今天就已经
自动进入 SA 的 `verify`；`Runtime.CheckWitness` 同样落到 `verify`（`SmartAccount.Execution.cs` 的 Application
触发分支）。

真正缺的只有第 0 层的两项。`verify` 自己不验签：Verification 触发下它只做准入检查，真正的签名验证在
Application 触发的 `executeUserOp` → `validateUserOp`，那里不受见证共用的验证上限约束，
但仍然只能调用 `CryptoLib` 已有的方法。

### 只登记密钥不够：旧通道还在

内建路由（验证器 0）写死 P-256：`VerifyBuiltInOperationSignature` 要求托管地址是 P-256 签名合约地址。所以
登记一把 PQ 密钥之后，账户仍可能保留 P-256 通道——内建路由，以及能发起恢复的 P-256 托管。要真正取代
ECDSA，必须走完「迁移路径」的第 1、2 步：把带 PQ 成员的策略设为强制验证器，并把托管换成 PQ 签名脚本。
只登记密钥而不换托管，相当于加了一把新锁、旧锁还挂在门上；法定人数 2 的混合策略只是过渡。

### 谁能保留地址

| 账户类型 | 地址由什么决定 | 能否原地换算法 | 持有人要做什么 |
|---|---|---|---|
| SA 账户 | 创建时由「托管 + 盐」的哈希确定，与密钥算法无关 | 能 | 走「迁移路径」。地址、资产、历史都不变 |
| 标准账户（单签或多签） | 验证脚本里嵌着 P-256 公钥，地址是脚本的哈希 | 现行协议不能；换钥登记表生效后可以 | 现阶段把资产转一次到自己的 SA，或用第 2 层的 PQ 签名脚本新建账户；登记表上线后原地换钥 |
| 合约里写死的地址（锁仓受益人、域名持有者） | 不是持有人能转走的 | - | 需要各合约单独提供修改受益人的入口 |

标准账户的迁移必须在密码学相关量子计算机出现之前完成：届时一笔普通转账也要 P-256 签名。

**换钥登记表（普通账户保留地址升级）。** 规范是 `neo-native-core/docs/account-rekey-registry.zh-CN.md`，
核心仓库有 C# 参考实现与 19 个单元测试，全量 1800/1800 通过。门控必须有三处，少一处旧私钥就能回来：
通用见证校验 `Helper.VerifyWitness`、交易级快速路径 `Transaction.VerifyStateDependent`
（单签/多签见证不经过 `VerifyWitness`，**参考实现第一版就漏在这里，是测试抓出来的**）、
合约执行期 `Runtime.CheckWitness`。三条边界与本方案直接相关：

- **换钥登记表只作用于交易**：区块头校验不查它，所以换钥改不了共识地址的判定主体——换钥改的是「一个地址的见证由哪个主体判定」，
  而共识地址的判定主体必须始终是委员会。这条边界靠**作用范围**划定，不是登记时的一条规则：换钥规范里没有「拒绝共识地址」的条款，
  参考实现也没有这项检查，因为委员会每个纪元都会变，写记录的那一刻无法可靠判定。**后量子公钥登记表没有这个限制**，它只提供公钥字节。
- 合约里不经过 `CheckWitness`、直接拿写死的公钥调 `CheckSig` 的地方不受登记影响；验证人候选人按公钥
  登记，也不受影响。
- **别名不能付手续费**：准入不是签名，任何人都能构造合法准入，所以别名交易要由另一个地址代付。
- 换钥不改变智能账户自带的路由：账户创建时的托管地址如果就是被换钥的地址，旧私钥仍能通过账户的
  内置路径发起操作。要彻底作废旧钥，托管地址必须不是它。
- 它是主动迁移工具，不是被盗恢复工具：待生效期内旧私钥仍然有效，可以取消或覆盖登记。怀疑私钥已泄露时，
  正确做法是先把资产转到全新地址。

「变成智能账户」不需要改 SA 规范：登记表让该地址直接以**账户自己的代理脚本**运行，SA 的准入原样复用，
别名授权在 `CheckWitnessInternal` 里按代理地址的既有规则处理。这是节点改动，SA 合约和规范不动。
它是已采纳的方案，先例充分（BNB 第 2 阶段、Algorand rekey、以太坊 EIP-7702）。

### 算法选择与退出路径

**算法是账户自选的，平台不替用户定死。** 每把密钥带一个算法编号，同一个账户可以一把用 UOV-Is-pkc、
另一把用 ML-DSA-65，也可以用门限策略模块把两种签名做成「与」或「或」。边界在核心：新加一个算法族要
所有节点升级，也就是一次硬分叉；原语进了核心之后，换算法只是模块和钱包的事。

| 场景 | 链上要存什么 | 每次要传什么 | 适合的算法 |
|---|---|---|---|
| 共识签名（验证人） | 委员会缓存存 32 字节 `keyHash`，公钥在同一张登记表 | 只有签名 | UOV-Is-pkc |
| 用户操作（验证器路由） | 公钥登记一次 | 签名（混合期再加一个 P-256 签名） | UOV-Is-pkc；备用 ML-DSA-65 |
| 见证脚本（托管、守护人、独立的 PQ 地址） | 同上 | 见证：签名加 108 字节的脚本 | 只有 UOV-Is-pkc（ML-DSA-65 的签名超过调用脚本上限） |

| 算法 | 安全级别 | 公钥 | 签名 | 判断 |
|---|---|---|---|---|
| UOV-Is-pkc（pqov 参数，NIST 附加签名第三轮） | NIST 类别 1 | 66,576 | 96 | **主族。** 签名最短；验签 282,842 周期（UOV 第二轮规格表 2，Skylake AVX2 中位值），与 ECDSA P-256 约 311,689 周期（SUPERCOP）基本持平，比 ML-DSA-44 的 72,633 周期慢 3.9 倍——`-pkc` 的验签内含公钥展开，`-classic` 变体只要 60,916 周期。公钥大，所以公钥存链上、地址只引用其哈希 |
| ML-DSA-65（FIPS 204） | 3 | 1,952 | 3,309 | **备用族。** 已标准化，安全假设是格，与多变量不同；只走验证器路由 |
| ML-DSA-44（FIPS 204） | 2 | 1,312 | 2,420 | BNB 的选择；不登记 |
| FN-DSA-512 / 1024（FIPS 206） | 1 / 5 | 897 / 1,793 | 666 / 1,280 | 体积最小；标准尚未定稿，签名实现最容易出错。作为下一行候选，待标准定稿后接入 |
| SLH-DSA-SHA2-128s（FIPS 205） | 1 | 32 | 7,856 | 不登记：备用族已有安全假设不同的 ML-DSA-65，而它的签名最长 |

**UOV-Is-pkc 尚未标准化的退出路径**（按「不需要账户迁移」设计）：

1. **备用族同批进核心。** ML-DSA-65（`0x02`）与主算法在同一次硬分叉里，任何账户随时可以登记一把
   ML-DSA-65 密钥，把托管、守护人或策略切过去：`addKey` 换一个 `schemeId` 即可，地址不变。
2. **若 UOV-Is-pkc 被淘汰或出现分析进展。** 登记表只增不删，已登记的密钥不会被强制失效，账本不产生分叉；
   钱包停止新登记 UOV-Is-pkc 密钥，账户用 `addKey` 换到 `0x02` 并撤销 UOV 槽位。唯一不可逆的是已登记公钥
   占用的状态（约 66 KB 一把），它不影响任何判定。
3. **若需要第三种算法**（FN-DSA 待 FIPS 206 定稿）：新增一行 `schemeId` 加一个核心原语，是一次硬分叉；
   blob 布局、模块接口与签名脚本模板都不变。

选型是同一个决策，不是两边各自决定：共识与账户用同一套 `schemeId` 与同一批原语，核心只需一次硬分叉，
换算法时两个入口走同一条退出路径。对外口径：社区稿件写「当前倾向 UOV-Is-pkc，最终选型以官方公告为准」。

### 钱包与生态需要跟上的地方

* 签名不再是 64 字节。自己读签名字段、或自己做验签的后端（登录、接口鉴权、归集）、多签服务，要改为支持
  blob v1，或者通过 `invokefunction` 调用模块的 `validateUserOp`。
* 消息签名（`SignerDomain` / `SigningModule`）需要 PQ 变体；现行只有 secp256k1、secp256r1、原生脚本与 DKIM。
* 交易所的充值地址不变。从 SA 账户发起的提现需要支持混合签名。
* 新建后量子地址前要先登记公钥（一笔交易，约 66 KB）；地址由「脚本模板 + 公钥哈希」离线推导。
* 混合期的「P-256 且 PQ」不提供抗量子安全性，只给用户和钱包留出适应时间。
* **后量子私钥没有标准存储格式。** NEP-2 的载荷恰好是 32 字节加密密钥材料，NEP-6 的 `key` 字段按 NEP-6 原文就是
  NEP-2 格式；两者都**没有为后量子密钥定义任何含义**——`addresshash` 盐对后量子地址没有规定，32 字节载荷也不是
  UOV-Is-pkc 或 ML-DSA-65 的私钥。即便某个算法可以用 32 字节种子重建私钥，NEP-2 也没有规定种子到密钥的推导，
  更没有规定算法标识该放在哪里。钱包密钥格式的曲线标识提案只覆盖 ECDSA 密钥，**不覆盖后量子密钥**。钱包需要
  自己的后量子私钥格式（含 `schemeId`），这是本提案未定义的一块，见工作清单第 17 项。

## 复杂度

设计只比较复杂度：每个操作多几次验签、多传多少字节、多存多少状态。价格由平台统一设定，不在本文范围。

| 路径 | 验签 | 字节 | 约束 |
|---|---|---|---|
| 独立 UOV-Is-pkc 操作 | 一次登记表查找 + 一次原生验签 | 字段 97 字节 | 签名字段 8192 字节，操作 16384 字节 |
| 独立 ML-DSA-65 操作（备用族） | 一次登记表查找 + 一次原生验签 | 字段 3,310 字节 | 同上 |
| 混合 P-256 + UOV-Is-pkc 操作 | 一次原生验签 + 一次 P-256 验签 | 字段 177 字节（实测） | 签名字段 8192 字节 |
| 混合 UOV-Is-pkc + ML-DSA-65 操作 | 两次原生验签 | 字段 3,425 字节（实测） | 两个后量子族可以同签一次操作；ML-DSA-65 成员最多两名（3 名即超 8192） |
| UOV-Is-pkc 见证（托管、守护人、授权方、发送方） | 一次登记表查找 + 一次原生验签 + 一次合约调用 | 两段脚本合计 206 字节（验证 108、调用 98；序列化后 208） | 低于现行 1024 字节上限，不扩容 |
| 公钥登记，每把密钥一次 | 一次 SHA-256 | 公钥 66,576 字节进登记表（ML-DSA-65 为 1952 字节） | 永久保存；模块槽位只存 33 字节记录（1 字节算法编号加 32 字节公钥哈希） |
| 哈希签名应急桥接 | 每次验签至少 500 次哈希调用 | - | 只走验证器路由 |

## 还缺什么（完整工作清单）

| # | 事项 | 位置 | 层 |
|---|---|---|---|
| 1 | `CryptoLib` 中的 `uovIsPkcVerify` 与 `mldsa65Verify`、硬分叉标志 `HF_PostQuantum`（opt-in，与共识第 2、3 阶段同一次分叉） | 核心 | 0 |
| 2 | 公钥登记表：`registerPqKey`、`pqVerifyByKeyHash`、`getPqKey`，同一标志，放在 `CryptoLib`（已拍板，不另设原生合约）；账户与验证人共用，只增不删 | 核心 | 0 |
| 3 | 把 pqov 的 UOV-Is-pkc 已知答案测试与 NIST ACVP 的 ML-DSA-65 向量接入核心测试；登记表的哈希与分派测试 | 核心 | 0 |
| 4 | `PQValidator` 模块及单元、集成测试 | `contracts/plugins/validators` | 2 |
| 5 | PQ 签名脚本构造器（公钥哈希模板）与见证测试（跨交易、跨网络重放、未登记公钥） | `sdk`、核心测试 | 2 |
| 6 | 配置档与 ABI 登记（摘要来自编译后的清单；规范就是上面的第 2 层） | `docs/proposals/smartaccount-module-abis.md`、配置档 schema | 2 |
| 7 | blob v1 的 SDK 常量（规范文本是上面的第 1 层与 SA-MODULE-PROTOCOL §5） | `sdk` | 1 |
| 8 | SDK：UOV-Is-pkc 与 ML-DSA-65 签名器、blob 编码器、公钥登记与地址推导、混合策略构造器 | `sdk` | 4 |
| 9 | 钱包：混合签名交互（两次确认）、密钥导入 | `frontend` | 4 |
| 10 | 按迁移一节的操作手册，演练托管与守护人换钥 | docs | 4 |
| 11 | 类主网设置下 PQ 操作的性能基准回执（登记表查找、公钥展开、验签耗时与交易体积） | benchmark receipt | 4 |
| 12 | 共识签名换 UOV-Is-pkc：委员会缓存存 `keyHash`、区块头校验查同一张登记表、登记先于当选 | 核心；见共识路线图第 2、3 阶段 | 0 |
| 13 | 评估「受治理的换托管」动作（不经过 `resetAccount`），把迁移从「恢复延迟 + 24 小时不可操作」缩短为一个治理批次 | 核心 | 3 |
| 14 | 消息签名（`SigningModule`）的 PQ 变体 | 模块 | 2 |
| 15 | FN-DSA 登记行（待 FIPS 206 定稿）；ACVP 向量 | 核心、模块 | 0–2 |
| 16 | 托管地址与换钥登记表的关系（规范已定稿，**守卫未实现**）：`resetAccount`（以及第 13 项若采纳的受治理换托管）必须拒绝把托管指向 `getRekey` 返回 kind=1 的地址（待生效或已生效），避免账户失去唯一管理入口；钱包对「正在用作托管的地址」发起换钥必须提示；顺序是先换托管、再对旧托管地址换钥。规范见换钥登记表规范 3.8 节。当前 `SmartAccount.Modules.cs` 的 `ResetAccount` 只做 `RequireAuthorityAddress`，没有读 `getRekey`，落地时要补这个判定与测试 | 核心、docs | 3 |
| 17 | 后量子私钥的存储与备份格式：NEP-2 载荷恰为 32 字节、NEP-6 的 `key` 按原文即 NEP-2 格式，两者都未为后量子密钥定义含义；钱包密钥格式的曲线标识提案只覆盖 ECDSA 密钥。需要一份独立提案规定后量子私钥格式（含 `schemeId`、盐的来源、种子到密钥的推导） | 钱包 / 新 NEP | 4 |

## 与其他链的对比（2026-12-04 更新）

**抗量子是否意味着新的地址协议，取决于地址是否编码了密钥类型。** 比特币的地址是脚本模板，所以要新输出类型。
以太坊系的外部账户地址由公钥决定，所以换密钥就是换地址，只能靠「委托」或「协议登记」绕开。Algorand 的原生
抗量子账户用了新的地址格式，旧地址靠 rekey 保留。NEO 的地址是验证脚本的哈希，本来就不含密钥类型：
**不需要新的地址格式，不需要新的地址版本字节，交易所与浏览器不用改地址解析。** 变化的只有脚本的内容和见证的大小。

| 链 | 地址由什么决定 | 普通账户能否保留地址 | 做法 | 资产要不要搬 | 状态（截至 2026-12-04） |
|---|---|---|---|---|---|
| 比特币 | 脚本模板；常见地址是公钥或脚本的哈希 | 不能 | 新输出类型 BIP-360（P2MR，2026 年 2 月进入 BIPs 仓库）；签名候选 ML-DSA、SLH-DSA、FN-DSA、SHRINCS | 要搬。BIP-361 提议约 3 年后禁止向旧地址转账、约 5 年后停用旧签名 | 都是草案，主网没有任何激活 |
| 以太坊 | 外部账户地址 = 公钥的 Keccak 哈希 | 换密钥不能；经 EIP-7702 委托可以 | EIP-7702（2025 年 5 月上线）把外部账户委托给智能账户；ML-DSA 预编译 EIP-8051、Frame Transactions EIP-8141 均为草案；共识层计划换成哈希签名 leanSig | 不搬 | 主网交易仍只有 ECDSA；基金会目标 2029 年 |
| OP / Superchain | 同以太坊 | 同上 | 承诺 2036 年 1 月前弃用 ECDSA 外部账户，全部经 EIP-7702 迁到抗量子智能账户 | 不搬 | 路线图，需治理批准 |
| BNB Smart Chain | 同以太坊 | 第 2 阶段计划可以 | BEP-713 四阶段：内置验签预编译（BEP-736）配 ERC-4337 智能账户；网络通信（无需硬分叉）；可选登记抗量子密钥并保留地址（硬分叉）；共识投票聚合等（硬分叉）。算法 ML-DSA-44 | 不搬 | 测试网目标 2027 年 1 月前后，主网未定 |
| Algorand | 账户地址 = 公钥哈希 | 能（rekey） | Falcon-1024：2025 年 11 月主网账户授权；v5.0.0（2026 年 8 月）原生抗量子账户，新地址格式加盐；既有账户 rekey 到抗量子地址；手续费 3 倍 | 不搬 | **已上线** |
| Neo（本方案） | 地址 = 验证脚本的哈希，与算法无关 | SA 账户能；标准账户在换钥登记表（已采纳）生效后能 | 原生验签原语 + 公钥登记表 + 验证器模块；标准账户另有换钥登记表 | SA 账户不搬；标准账户现阶段搬一次 | 设计，未实现；换钥登记表已有 C# 参考实现 |

本方案是以太坊与 BNB 的架构：通过账户抽象按账户自愿启用，UOV-Is-pkc 为主族、ML-DSA-65 为备用族，已有 SA 账户不需要强制变更。
差异在于：结构上对 SA 有利，执行上对别人有利。SA 已经有不透明签名字段和组合策略，所以混合这一步不需要
新的合约标准；原语是原生合约方法而不是 EVM 预编译；地址格式不变。见证上限（脚本 1024 字节）是以太坊与 BNB 没有的约束：公钥登记表让它不用改。以太坊已有预编译草案与共识计划，BNB 已有
分阶段路线图与测试网时间，Algorand 已经上线；SA 有这份设计和迫使它成形的实测事实。比特币的方向（新输出类型 +
强制搬迁）不适合 Neo：它的地址本来就与算法无关，没有理由为抗量子引入新地址。
