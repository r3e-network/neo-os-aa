# 后量子验签与公钥登记表 NEP · 中文阅读版

本文是 [nep-cryptolib-post-quantum.mediawiki](nep-cryptolib-post-quantum.mediawiki) 的中文阅读版，章节与英文草案一一对应。英文草案面向 Neo 流程，是规范文本；两者冲突时以英文为准。账户层如何使用这两项改动（验证器模块、PQ 签名脚本、迁移）见 [SMARTACCOUNT-POST-QUANTUM.zh-CN.md](SMARTACCOUNT-POST-QUANTUM.zh-CN.md)。

状态：未编号草案；没有任何构建包含这五个方法、硬分叉标志、公钥登记表，或使用它们的脚本与合约。

## 摘要

本提案在同一个硬分叉标志下做两项改动。第一，在原生 `CryptoLib` 合约中增加两个确定性验签方法：`uovIsPkcVerify`（UOV-Is-pkc，pqov 参数集）与 `mldsa65Verify`（FIPS 204，ML-DSA-65）。第二，在同一个合约里增加一个公钥登记表：一把后量子公钥登记一次、存在链上，另一个方法按 32 字节的公钥哈希取钥验签。提案同时固定一个验证脚本模板，把一个已登记的公钥哈希变成账户地址。UOV-Is-pkc 的公钥有 66,576 字节，装不进脚本，所以见证只带 96 字节的签名；没有任何上限改动。其他原生合约、上限与互操作服务都不改；价格留到实现时确定。

## 动机

Neo N3 今天验证的每一个签名都依赖离散对数假设：账户见证（`Crypto.CheckSig`）、SmartAccount 内建路由和 dBFT 验证人多签。Shor 算法可以在密码学相关量子计算机上伪造全部这些签名，而且已经在确认交易里出现过的公钥，在那个日期之后仍然可被攻击。

合约层验签不是出路。在当前核心上，一次对 32 字节输入的 `CryptoLib.sha256` 调用，工作量约等于两次 `CheckSig`（实测）；所以最短可行的哈希签名一次验签要 500 次以上的哈希调用，相当于约一千次 P-256 验签，纯 NeoVM 的格密码验签每次 Keccak 置换要成千上万次哈希调用。原生原语是唯一能让合约或见证以一次调用验证后量子签名的路径。它放在 `CryptoLib` 里，因为那本来就是密码学的原生 syscall 面，不需要新的互操作。

只有原语，见证还不够用。账户与共识选的算法是 UOV-Is-pkc：签名 96 字节，但公钥 66,576 字节，而见证脚本上限 1024 字节。账户地址是验证脚本的哈希，所以公钥不能随见证传输，地址也编码不了它。因此把公钥和地址分开：公钥登记一次、由原生合约保存，验证脚本只带公钥的哈希。见证里就是一个 96 字节的签名加一段 108 字节的脚本，见证上限原样不动。同理，合约也不能替见证保存公钥：合约存储单值上限 65,535 字节。

**账户与共识是同一个账户系统，不是两套设计。** 本提案的登记表与原语同时服务两个入口：账户侧的验证器模块与 PQ 签名脚本按 `keyHash` 查表验签；共识侧的委员会缓存存 32 字节的 `keyHash`，区块头校验按哈希从同一张表取验证人公钥、按同一个 `schemeId` 分派到同一批原语。一把密钥登记一次即可跨入口使用：验证人的共识密钥同时可以作某个账户的托管密钥或守护人密钥。登记表因此进入共识判定路径，所以它必须只增不删；权威只来自委员会缓存与 `NextConsensus`，登记本身不授予任何权限。

## 规范

### 算法标识

算法标识是一个字节。登记表是封闭的；一个标识绝不重用于另一种算法。

| `schemeId` | 算法 | 公钥 | 签名 | NIST 安全类别 |
| --- | --- | --- | --- | --- |
| `0x01` | UOV-Is-pkc，pqov 参数集（NIST 附加签名第三轮） | 严格 66,576 字节 | 严格 96 字节 | 1 |
| `0x02` | ML-DSA-65（FIPS 204） | 严格 1952 字节 | 严格 3309 字节 | 3 |

`0x00` 与 `0x03`–`0xFF` 无效。公钥与签名的字节编码：UOV-Is-pkc 用 pqov 参考实现的编码，ML-DSA-65 用 FIPS 204 的编码。

算法标识与 `NamedCurveHash`、以及钱包密钥格式里的曲线标识是**两个独立的命名空间**。这里的 `0x01` 与 `0x02` 选后量子算法；那里的 22 与 23 选 ECDSA 曲线。实现**不得**把 `schemeId` 传给期望 `NamedCurveHash` 的地方，也不得反向传递。

### 方法

`CryptoLib` 新增五个 `[ContractMethod]`，验签方法的参数顺序沿用现有的 `verifyWithEd25519`：

```
uovIsPkcVerify(message: ByteString, publicKey: ByteString, signature: ByteString) -> Boolean
mldsa65Verify(message: ByteString, publicKey: ByteString, signature: ByteString) -> Boolean
registerPqKey(schemeId: Integer, publicKey: ByteString) -> ByteString
pqVerifyByKeyHash(message: ByteString, keyHash: ByteString, signature: ByteString) -> Boolean
getPqKey(keyHash: ByteString) -> Array
```

两个验签方法的一致性规则：

* 对 `message` 纯模式验签：只做算法自身的内部哈希，**不得在验签前再对 `message` 哈希一次**。调用方传入的必须就是签名者所签的那串字节；后量子签名者签的是 32 字节摘要本身，再哈希一次会让每一个真实签名都被拒绝。没有预哈希变体，也没有上下文串参数。
* 严格长度：公钥或签名长度不符时方法必须返回 `false`，不得因输入形状 fault。`message` 可以为空，只受引擎条目大小上限约束。
* 验签是确定性的，与重算签名的比较是常量时间的，方法不写状态。
* 任何合约、任何验证脚本都可以调用这两个方法（`System.Contract.Call`）。不新增 `ApplicationEngine` 互操作服务或 syscall 编号。验证脚本的上下文是 `CallFlags.ReadOnly`，而 `CallContractInternal` 会把请求的 flags 与调用方上下文求交集，所以见证脚本模板请求 `CallFlags.ReadOnly`，绝不请求 `CallFlags.None`：走 `System.Storage.Get` 的登记表读取需要 `ReadStates`，在 `None` 下会 fault。实现不得依赖调用方传 `None`。

登记表的规则：

* `keyHash = SHA-256(U8(schemeId) ‖ publicKey)`，32 字节。把标识一起哈希，一把密钥就不会被当成另一个算法的密钥查到。
* `registerPqKey`：`schemeId` 必须是 `0x01` 或 `0x02`，`publicKey` 必须与算法严格等长，否则方法必须 fault。它把 `U8(schemeId) ‖ publicKey` 存到 `CryptoLib` 的存储键 `0x01 ‖ keyHash` 下，返回 `keyHash`。条目已存在时必须返回同一个 `keyHash`，不写任何东西。任何账户都可以登记。发事件 `PQKeyRegistered(schemeId, keyHash)`；事件里不得含公钥字节。该方法写状态，因此**不得**标为 `Safe`：`Safe` 方法的调用标志会被剥掉 `WriteStates`，登记会 fault。因为它要发事件，必须声明 `RequiredCallFlags = CallFlags.States | CallFlags.AllowNotify`——现有每个「写状态并发事件」的原生方法（`deploy`、`update`、`transfer`、`registerRekey`）都是这样声明的：调用上下文不允许通知时，事件会被拒绝。因此调用方必须同时请求这两个标志，实际就是 `CallFlags.All`；`PQValidator` 模块在 `addKey` 命令里以 `CallFlags.All` 调它。标志不足的调用在写入任何东西之前就 fault。
* 登记表只增不删。本提案没有任何方法删除或修改条目：一把公钥消失，所有由它的哈希推导出的地址都会失效。
* 一把密钥是一个存储值。原生合约直接写自己的存储区，不受合约存储单值 65,535 字节的限制；实现不得把密钥分片。
* `pqVerifyByKeyHash`：`keyHash` 不是 32 字节、没有对应条目、或 `signature` 与该条目算法的严格长度不符时，方法必须返回 `false`。否则必须返回该条目算法的验签方法对 `message` 的结果。它读状态、不写状态，任何合约与验证脚本都可以调用。实现**应当**把它标为 `Safe`，并**应当**直接从引擎快照读登记表而不是经 `System.Storage.Get`，这样它在 `CallFlags.ReadOnly` 之下以及只读调用里都可用。
* `getPqKey`：`Safe` 方法。对已登记的密钥返回 `[schemeId (Integer), publicKey (ByteString)]`，否则返回 `Null`。

### 激活

五个方法都由硬分叉标志 `HF_PostQuantum` 门控，沿用 `verifyWithEd25519` / `HF_Echidna` 的模式。标志之前五个方法都必须 fault，登记表没有任何条目。`CryptoLib` 其余部分不变。

该标志是**可选启用（opt-in）**的：不配置高度就不激活，可以夹在两个已配置的硬分叉之间；后续若有强制分叉依赖它，按既有规则不得跳过。它与共识路线图第 2、3 阶段是同一次硬分叉、同一个账户系统：两边需要的是同一批验签原语与同一张登记表，节点运营者不必为账户侧功能再升级一次。

### 定价

本草案不指定价格。原生方法的价格（`CpuFee`）是共识参数，各节点实现必须一致，所以它由核心在实现时统一设定，并随硬分叉一起发布；在此之前不给出数值，也不预设定价规则。`registerPqKey` 要付的存储价格、现有方法的价格、`Helper.MaxVerificationGas`（一笔交易的全部见证共用一份验证上限）要不要随新原语调整，同样留给那次发布确定。不引入任何按调用或总量的 gas 估算。

### 见证容量

不改。`Witness.MaxInvocationScript` 与 `Witness.MaxVerificationScript` 在任何高度都保持 1024 字节，交易、区块头与可扩展载荷一视同仁。下面的脚本模板产生的序列化见证是 208 字节。

### 后量子签名脚本

签名合约的后量子对应物是一个内嵌一个公钥哈希的验证脚本。与所有见证一样，账户地址就是脚本哈希；不部署任何东西。公钥本身在登记表里。

```
invocation    PUSHDATA1 <signature>                         ; 96 字节，UOV-Is-pkc
verification  PUSHDATA <keyHash>                            ; PUSHDATA1，32 字节
              SYSCALL System.Runtime.GetNetwork
              PUSHINT64 0x100000000  ADD  PUSH4  LEFT      ; U32LE(network)
              SYSCALL System.Runtime.GetScriptContainer
              PUSH0  PICKITEM                              ; 交易哈希
              CAT                                          ; 36 字节签名数据
              PUSH3  PACK                                  ; [message, keyHash, signature]
              PUSH5                                        ; CallFlags.ReadOnly
              PUSHDATA1 "pqVerifyByKeyHash"
              PUSHDATA1 <CryptoLib hash>
              SYSCALL System.Contract.Call
```

被签的消息是 `U32LE(network) ‖ transactionHash`，也就是 `CheckSig` 见证签的那 36 字节。验证脚本 108 字节，调用脚本 98 字节，序列化后的见证含两个 1 字节长度前缀共 208 字节。钱包与工具必须逐字节按上面的模板构造脚本，这样一个公钥哈希只对应一个地址。公钥必须先登记并得到确认，才能有第一笔从该地址花费的交易：见证在交易里的任何脚本运行之前验证，所以登记不能和第一次使用放在同一笔交易里。核心不需要认识这个模板：它与任何非标准验证脚本一样，在状态相关验证里运行，验证是一次登记表查找、一次原生验签加一次合约调用。这个模板只承载 UOV-Is-pkc；ML-DSA-65 的签名 3309 字节超过调用脚本上限，该算法通过合约参数使用（SmartAccount 的验证器路由）。

## 理由

* 做成原生而不是预编译或合约：Neo N3 本来就通过原生合约提供密码学方法，合约与验证脚本都可以直接调用；实测的哈希复杂度排除了所有合约层方案。
* UOV-Is-pkc 为主算法：候选里签名最短、验签快，这也是它成为共识签名候选的原因。它尚未完成标准化（在 NIST 附加签名第三轮）。所以 ML-DSA-65 与它在同一次硬分叉里进入核心，作为备用算法：已标准化、基于格、安全假设不同。两个原语都在，以后账户从一个换到另一个只是钱包和模块的事，不需要再硬分叉。
* 登记表放在 `CryptoLib` 而不是另一个原生合约：PQ 签名脚本只有一次 `System.Contract.Call`，登记表与验签原语同合约才能一次调用完成「查表 + 验签」；否则脚本要么多一次跨合约调用，要么得为每把密钥部署一个包装合约，地址就不能只由脚本模板推导。原生合约直接写自己的存储区，也不受 65,535 字节限制。
* 用登记表而不是把公钥放进脚本或合约：公钥 66,576 字节，而脚本上限 1024 字节、合约存储单值上限 65,535 字节。公钥在链上，见证保持在序列化 208 字节，见证上限不动。一把密钥全链只存一份，所有引用它的地方共用，所以账户的托管地址、验证器密钥与验证人的共识密钥可以用同一把公钥。
* 用验证脚本而不是每把密钥部署一个 `verify` 合约：多一次部署，每把密钥链上多一个合约，地址不能只由脚本模板推导。由调用方传入被签消息的已部署合约可以被重放，因此被否决。
* 登记表只增不删：地址是「引用公钥哈希的脚本」的哈希，删掉一把公钥会悄悄毁掉依赖它的地址。
* 把算法标识一起哈希，同样的字节就不会被当成另一个算法的密钥。
* 只做纯模式：调用方签的摘要已经自带域（SmartAccount 的操作摘要绑定验证器、代次、纪元与 nonce；见证签的是网络与交易哈希），预哈希或上下文 API 只会增加面，不增加绑定。以后如有调用方需要，可以另提提案加预哈希变体。
* 见证上限不动：模板远在现行 1024 字节上限之内，没有任何解析、转发规则或上限改动。账户见证与共识见证共用同一个 1024 字节上限，UOV-Is-pkc 的 96 字节签名在两边都放得下。
* 定价留到实现时确定：原生方法的价格是共识参数，设计阶段只约束复杂度（每个见证一次查找、一次验签）。
* 用见证而不是转调账户：通过已部署合约的 `CallingScriptHash` 认证可以绕开见证，但无法在一笔交易里表达多个主体（守护人法定人数，或恢复请求里的新旧托管）。先用一笔交易存下预批准，则每个管理动作都要翻倍。

## 向后兼容

本文是未发布草案。硬分叉标志之前五个方法都 fault；现有方法、价格、上限与常量都不变，对已有合约与账户没有任何可观察的变化。标志之后没有任何上限改动，所以解析交易的软件不需要为本提案修改。

## 测试用例

PQValidator 叶子必须对着 P-256 叶子的签名输入做测试，因为两者不同：两个叶子交给验签原语的是同一个 32 字节摘要，但平台的 P-256 入口对 `message` 再做一次哈希，所以 P-256 签名者签的是 `SHA256(摘要)`；而这两个方法是纯模式，后量子签名者签的就是 32 字节摘要本身。因此必须有测试确认：把 32 字节摘要交给 P-256 入口会被拒绝（已发布的负向向量），把 preimage 交给 `pqVerifyByKeyHash` 也会被拒绝，这样两侧都不会被接到对方的输入上。

核心单元测试必须覆盖 UOV-Is-pkc 的 pqov 已知答案向量与 ML-DSA-65 的 NIST ACVP 向量（纯模式），包括：有效签名返回 `true`；翻转签名一位返回 `false`；错误消息返回 `false`；公钥或签名长度不等于严格长度返回 `false`；硬分叉标志之前两个方法 fault、之后成功；两个方法的价格与核心发布时确定的值一致。

登记表测试必须覆盖：`registerPqKey` 返回 `SHA-256(U8(schemeId) ‖ publicKey)`，存入的是 `U8(schemeId) ‖ publicKey` 的单个条目；同一把密钥再次登记返回同一个哈希，条目仍只有一个；算法标识不是 1 或 2 时 fault；密钥长度不符时 fault；`registerPqKey` 在只读调用里 fault（锁定它没有被标为 `Safe`）；`pqVerifyByKeyHash` 对已登记密钥的有效签名返回 `true`，对未登记的哈希、不是 32 字节的哈希、长度不符的签名、另一个算法的有效签名返回 `false`；`pqVerifyByKeyHash` 在只读调用里成功；`getPqKey` 对已登记密钥返回键值对，否则返回 `Null`；标志之前五个方法都 fault。

见证测试必须覆盖：用上面的脚本模板见证的交易通过验证；同一签名放到哈希不同的交易上失败；同一交易换一个网络 magic 失败；公钥哈希未登记时失败；同一笔交易里既登记公钥又从该地址花费时失败；先一笔交易登记公钥、后一笔从该地址花费时成功；序列化后的见证是 208 字节，在不改动的 1024 字节上限下被接受；一笔交易里十六个这样的见证，在核心发布时定下的价格与验证预算内通过验证；若该预算容纳不了十六个，测试就固定它实际容纳的数量，并在发布说明里写明（预算属于价格，「定价」一节未给数值，所以这一条记录的是结果，不是设定）。

SmartAccount 层对这两项改动的使用及其验证器模块，在配套的[后量子设计说明](SMARTACCOUNT-POST-QUANTUM.zh-CN.md)里规定，测试用例也在那里。

共识侧对同一张登记表的使用（委员会缓存存 `keyHash`、区块头校验按哈希取钥、登记先于当选、状态依赖沿用「尚不可判定」语义）在共识抗量子迁移路线图第 2、3 阶段与 11.1 节里规定。

## 实现

无。没有任何构建包含这五个方法、硬分叉标志、公钥登记表，或使用它们的脚本与合约。
