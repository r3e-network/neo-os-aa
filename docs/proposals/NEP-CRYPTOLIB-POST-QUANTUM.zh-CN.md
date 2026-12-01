# 后量子验签与见证容量 NEP · 中文阅读版

本文是 [nep-cryptolib-post-quantum.mediawiki](nep-cryptolib-post-quantum.mediawiki) 的中文阅读版，章节与英文草案一一对应。英文草案面向 Neo 流程，是规范文本；两者冲突时以英文为准。账户层如何使用这两项改动（验证器模块、PQ 签名脚本、迁移）见 [SMARTACCOUNT-POST-QUANTUM.zh-CN.md](SMARTACCOUNT-POST-QUANTUM.zh-CN.md)。

状态：未编号草案；没有任何构建包含这两个方法、硬分叉标志、更大的见证上限，或使用它们的脚本与合约。

## 摘要

本提案在同一个硬分叉标志下做两项改动。第一，在原生 `CryptoLib` 合约中增加两个确定性验签方法：`mldsa65Verify`（FIPS 204，ML-DSA-65）与 `slhDsaSha2_128sVerify`（FIPS 205，SLHDSA-SHA2-128s），都声明 `CpuFee = 1 << 17`。第二，把交易见证脚本的长度上限提到 8192 字节（调用脚本）与 4096 字节（验证脚本），使见证装得下这样的签名。提案同时固定一个验证脚本模板，把一把后量子公钥变成账户地址。其他原生合约、价格、上限与互操作服务都不改。

## 动机

Neo N3 今天验证的每一个签名都依赖离散对数假设：账户见证（`Crypto.CheckSig`）、SmartAccount 内建路由和 dBFT 验证人多签。Shor 算法可以在密码学相关量子计算机上伪造全部这些签名，而且已经在确认交易里出现过的公钥，在那个日期之后仍然可被攻击。

合约层验签不是出路。在当前核心上，一次对 32 字节输入的 `CryptoLib.sha256` 调用收费 0.0202839 GAS，约等于两次 `CheckSig`，所以最短可行的哈希签名约 10 GAS，接近一笔交易 1.5 GAS 验证上限的七倍；纯 NeoVM 的 ML-DSA 验签每次 Keccak 置换要上千次计费哈希。原生原语是唯一能让合约或见证在现有上限之内验证后量子签名的路径。它放在 `CryptoLib` 里，因为那本来就是密码学的原生 syscall 面，不需要新的互操作。

只有原语还不够。见证脚本的上限是 1024 字节，而这里最小的签名是 3309 字节，所以没有任何账户、托管、守护人或交易发送方能用后量子密钥认证：只有把签名当作合约参数接收的代码才用得上原语。因此见证上限在同一次硬分叉里一起改。

## 规范

### 方法

`CryptoLib` 新增两个 `[ContractMethod]`，参数顺序沿用现有的 `verifyWithEd25519`：

```
mldsa65Verify(message: ByteString, publicKey: ByteString, signature: ByteString) -> Boolean
slhDsaSha2_128sVerify(message: ByteString, publicKey: ByteString, signature: ByteString) -> Boolean
```

| 方法 | 标准 | 公钥 | 签名 | 模式 |
| --- | --- | --- | --- | --- |
| `mldsa65Verify` | FIPS 204，ML-DSA-65（NIST 安全类别 3） | 严格 1952 字节 | 严格 3309 字节 | 纯模式 |
| `slhDsaSha2_128sVerify` | FIPS 205，SLHDSA-SHA2-128s（NIST 安全类别 1） | 严格 32 字节 | 严格 7856 字节 | 纯模式 |

一致性实现必须遵守的规则：

* 对 `message` 纯模式验签：方法内部按标准对 `message` 做哈希。没有预哈希变体，也没有上下文串参数。
* 严格长度：公钥或签名长度不符时方法必须返回 `false`，不得因输入形状 fault。`message` 可以为空，只受引擎条目大小上限约束。
* 验签是确定性的，与重算签名的比较是常量时间的，方法不写状态。
* 任何合约、任何验证脚本都可以调用这两个方法（`System.Contract.Call`，`CallFlags.None`）。不新增 `ApplicationEngine` 互操作服务或 syscall 编号。

### 激活

两个方法与下面的见证容量由一个新的硬分叉标志门控（本文称 `HF_PQ1`；最终名称随核心发布确定），沿用 `verifyWithEd25519` / `HF_Echidna` 的模式。标志之前两个方法都必须 fault。`CryptoLib` 其余部分不变。

### 定价

两个方法都声明 `CpuFee = 1 << 17`，是 `CheckSig`（`1 << 15`）的四倍。与所有原生方法一样，一次调用收取 `CpuFee` 乘以执行费系数：默认系数 30 时为 3,932,160 datoshi，即 0.0393216 GAS。这个价格是现在定下的上限，原语实现后实测校准：实测 CPU 耗时相对 ECDSA 验签的倍数，向上取整到二的幂，且不低于四个单位，这样更快的实现不会把原语变成 gas 预言机。哈希价格、`CheckSig`、一笔交易 1.5 GAS 的验证上限（`Helper.MaxVerificationGas`，全部见证共用）与地址推导都不改。不引入任何按调用或总量的 gas 估算。

### 见证容量

| 上限 | 今天 | 标志之后，交易见证 |
| --- | --- | --- |
| `Witness.MaxInvocationScript` | 1024 字节 | 8192 字节 |
| `Witness.MaxVerificationScript` | 1024 字节 | 4096 字节 |

* 线格式在任何高度都接受更大的长度。有效性规则在交易验证里执行：标志之前，调用脚本或验证脚本超过 1024 字节的交易必须被拒绝；标志之后，超过 8192 或 4096 字节的必须被拒绝。
* 区块头见证与可扩展载荷见证在任何高度都保持 1024 字节上限；它们的验证必须拒绝更长的脚本。
* `Transaction.MaxTransactionSize`（102400 字节）、16 个签名者的上限与每字节网络费都不改。节点转发或存储的最大交易与今天相同，多出的每一个见证字节都按现有费率付费。

### 后量子签名脚本

签名合约的后量子对应物是一个内嵌一把公钥的验证脚本。与所有见证一样，账户地址就是脚本哈希；不部署任何东西。

```
invocation    PUSHDATA2 <signature>
verification  PUSHDATA <publicKey>                         ; PUSHDATA2 (1952 bytes) or PUSHDATA1 (32 bytes)
              SYSCALL System.Runtime.GetNetwork
              PUSHINT64 0x100000000  ADD  PUSH4  LEFT      ; U32LE(network)
              SYSCALL System.Runtime.GetScriptContainer
              PUSH0  PICKITEM                              ; transaction hash
              CAT                                          ; 36-byte sign data
              PUSH3  PACK                                  ; [message, publicKey, signature]
              PUSH0                                        ; CallFlags.None
              PUSHDATA1 "mldsa65Verify" | "slhDsaSha2_128sVerify"
              PUSHDATA1 <CryptoLib hash>
              SYSCALL System.Contract.Call
```

被签的消息是 `U32LE(network) ‖ transactionHash`，也就是 `CheckSig` 见证签的那 36 字节。验证脚本为 2025 字节（ML-DSA-65）或 112 字节（SLHDSA-SHA2-128s）；调用脚本为 3312 或 7859 字节。钱包与工具必须逐字节按上面的模板构造脚本，这样一把公钥只对应一个地址。核心不需要认识这个模板：它与任何非标准验证脚本一样，在状态相关验证里、在共用的 1.5 GAS 上限下运行，约 0.05 GAS。

## 理由

* 做成原生而不是预编译或合约：Neo N3 本来就通过原生合约提供密码学方法，合约与验证脚本都可以直接调用；实测哈希成本排除了所有合约层方案。
* 两个算法族同一硬分叉：ML-DSA-65 是格上的主族；SLHDSA-SHA2-128s 是哈希类备用族，安全假设不同，公钥只有 32 字节。两种签名都装得进 SmartAccount 的 8192 字节签名字段与新的调用脚本上限，钱包可以按密钥选族。
* 只做纯模式：调用方签的摘要已经自带域（SmartAccount 的操作摘要绑定验证器、代次、纪元与 nonce；见证签的是网络与交易哈希），预哈希或上下文 API 只会增加面，不增加绑定。以后如有调用方需要，可以另提提案加预哈希变体。
* 二的幂定价：避免原语成为 gas 预言机，并保持与 `CheckSig` 可比。
* 8192 与 4096 字节是装得下一个 SLHDSA-SHA2-128s 签名（调用脚本 7859 字节）与一个 ML-DSA-65 公钥脚本（2025 字节）的最小二的幂。真正约束节点负载的是交易大小上限，它不动。
* 区块头与可扩展载荷的见证不动，因为共识签名是另一项迁移，不在本提案之内。
* 用验证脚本而不是每把密钥部署一个 `verify` 合约：部署合约至少 10 GAS，存一把 ML-DSA-65 公钥再约 2 GAS，带有更新与销毁权限，地址无法离线推导，而且仍然需要更大的调用脚本来接收签名。由调用方传入被签消息的已部署合约可以被重放，因此被否决。
* 用见证而不是转调账户：通过已部署合约的 `CallingScriptHash` 认证可以绕开见证，但无法在一笔交易里表达多个主体（守护人法定人数，或恢复请求里的新旧托管）。先用一笔交易存下预批准，则每个管理动作都要翻倍。

## 向后兼容

本文是未发布草案。硬分叉标志之前两个方法都 fault，见证脚本超过 1024 字节的交易与今天一样无效；现有方法、价格与常量都不变，对已有合约与账户没有任何可观察的变化。标志之后，按写死的 1024 字节见证上限解析交易的软件必须更新。

## 测试用例

核心单元测试必须覆盖 ML-DSA-65 与 SLHDSA-SHA2-128s 纯模式的 NIST ACVP 向量，包括：有效签名返回 `true`；翻转签名一位返回 `false`；错误消息返回 `false`；公钥或签名长度不等于严格长度返回 `false`；硬分叉标志之前两个方法 fault、之后成功；两个方法都声明 `CpuFee = 1 << 17`，一次调用收取该值乘以执行费系数。

见证测试必须覆盖：调用脚本或验证脚本为 1025 字节的交易在标志之前无效、之后有效；8193 与 4097 字节在标志之后无效；区块头或可扩展载荷的见证超过 1024 字节在任何高度都无效；用每种后量子签名脚本见证的交易通过验证；同一签名放到哈希不同的交易上失败；同一交易换一个网络 magic 失败；一笔交易里十六个 ML-DSA-65 见证不超出 1.5 GAS 上限。

SmartAccount 层对这两项改动的使用及其验证器模块，在配套的[后量子设计说明](SMARTACCOUNT-POST-QUANTUM.zh-CN.md)里规定，测试用例也在那里。

## 实现

无。没有任何构建包含这两个方法、硬分叉标志、更大的见证上限，或使用它们的脚本与合约。
