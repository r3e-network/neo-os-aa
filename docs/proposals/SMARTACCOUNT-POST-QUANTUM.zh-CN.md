# SmartAccount 后量子方案

> **状态（2026-11-30）：设计稿，尚未实现任何部分。** 此处提到的模块、脚本模板与核心改动在本仓库中都还不存在。
> “当前核心实测”一节的数字来自本地 gas 探针（工作区根目录下的 `.work/pq-gas-probe`，不在本仓库内），
> 运行在本分支所固定的核心构建上。本设计已在 2026-11-30 对照核心与模块的现行源码审计过；
> 下文引用的每一个上限、价格与模块行为都读自这些代码。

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

范围之外：区块头与 dBFT 共识（Neo 平台层决策，与 Ethereum 的 leanXMSS 同类）、状态与交易哈希
（已是哈希类）、BLS12-381 原生合约（不抗量子，SA 未使用）。

## 当前核心实测

每个 syscall 与原生方法的价格都要乘以执行费系数（默认 30）；下表是交易实际被收取的数字。

| 项目 | 数值 | 结论 |
|---|---|---|
| `System.Crypto.CheckSig`（P-256） | 0.0098304 GAS（`CheckSigPrice` 32768 × 30） | 今天的基准 |
| `CryptoLib.sha256`，32 字节输入，从 NeoVM 调用 | 0.0202839 GAS | 一次哈希调用约等于两次 P-256 验签 |
| 同一脚本内 600 次这样的调用 | 12.17 GAS | 成本是线性的 |
| `Helper.MaxVerificationGas` | 1.5 GAS，一笔交易的全部见证共用这一份上限 | 每个见证脚本只能用其他见证剩下的部分 |
| `Witness.MaxInvocationScript`、`Witness.MaxVerificationScript` | 各 1024 字节 | 任何见证都装不下 3309 字节的签名 |
| 每字节网络费 | 1000 datoshi（0.00001 GAS） | 一个 3.3 KB 的签名光字节费就是 0.033 GAS |
| 存储价格 | 每字节 100000 datoshi（0.001 GAS） | 存一把 1952 字节的公钥约 2 GAS |

哈希签名即使采用最短可行的 Winternitz 参数（67 条链、每链 16 步，再加 Merkle 路径）也至少需要
500 次哈希调用：约 10 GAS，接近验证上限的七倍。纯 NeoVM 实现 ML-DSA 同样不可行（每一次
Keccak 置换都要付出成千上万次哈希价格的系统调用）。由此得到两个结论。第一，后量子验签必须是原生原语。
第二，只有原语只能保护验证器路由：SA 里对托管、守护人与授权方的每一次检查都是 `CheckWitness`，
而这个核心上的见证装不下后量子签名，所以见证容量必须在同一次硬分叉里一起改。哈希签名模块今天在技术上
仍可通过验证器路由安装（那里没有验证上限），每次操作约 10 到 14 GAS，这只适合作为临时应急桥接，
不能作为设计本身。

## 第 0 层 - 平台改动（核心，硬分叉门控）

核心可以改。两项改动在同一个硬分叉标志下发布（下文称 `HF_PQ1`；最终名称随核心发布确定），
两项都写进 NEP 草案：[nep-cryptolib-post-quantum.mediawiki](nep-cryptolib-post-quantum.mediawiki)
（[中文阅读版](NEP-CRYPTOLIB-POST-QUANTUM.zh-CN.md)）。

**原生原语。** 在 Neo N3 里，密码学的原生 syscall 面就是 `CryptoLib` 原生合约：它上面的
`[ContractMethod]` 可以被任何合约、任何验证脚本调用，这正是模块与见证需要的。不额外增加
`ApplicationEngine` 互操作。

* `mldsa65Verify(byte[] message, byte[] publicKey, byte[] signature) -> bool`，
  FIPS 204 ML-DSA-65（NIST 第 3 级；公钥 1952 字节，签名 3309 字节），对 `message` 纯模式验签。
  C# 实现，确定性验签，常量时间比较。参数顺序沿用现有的 `verifyWithEd25519`。
* `slhDsaSha2_128sVerify(byte[] message, byte[] publicKey, byte[] signature) -> bool`，FIPS 205，
  作为安全假设不同的备用族（哈希类；公钥 32 字节，签名 7856 字节）。与主族在同一硬分叉中加入，钱包可以按密钥选择族。
* 激活沿用 `verifyWithEd25519` / `HF_Echidna` 的模式。标志之前两个方法都 fault；`CryptoLib` 其余部分不变。
* 定价由本设计固定，原语实现后实测校准：两个方法都声明 `CpuFee = 1 << 17`，是 `CheckSig`（`1 << 15`）的四倍。
  一次调用收取 `CpuFee` × 执行费系数：默认系数 30 时为 3,932,160 datoshi，即 0.0393216 GAS。
  实测规则：价格取实测 CPU 耗时相对 ECDSA 验签的倍数，向上取整到二的幂，且不低于四个单位，
  这样更快的实现不会把原语变成 gas 预言机。

**见证容量。** 对交易见证，`Witness.MaxInvocationScript` 从 1024 提到 8192 字节，
`Witness.MaxVerificationScript` 从 1024 提到 4096 字节。标志之前，见证脚本超长的交易与今天一样无效。
`Transaction.MaxTransactionSize`（102400 字节）与每字节费用都不改，所以节点要处理的最大交易不变，
多出的每一个字节都有人付费。

哈希价格、`CheckSig`、`Helper.MaxVerificationGas`（1.5 GAS）与地址推导 RIPEMD160(SHA256(script))
都不改。两种签名与两种公钥都在操作限额之内（签名字段 8192 字节，操作 16384 字节），
所以 SmartAccount 原生合约本身不改。

## 第 1 层 - 签名blob（操作签名字段的模块自定义编码）

核心把签名字段（操作第 11 字段）当作不透明数据。blob v1 是固定的字节布局，不是序列化数组，模块不付反序列化成本：

| 偏移 | 长度 | 字段 | 规则 |
|---|---|---|---|
| 0 | 1 | `schemeId` | 1 = ML-DSA-65，2 = SLH-DSA-SHA2-128s；其他值一律拒绝 |
| 1 | 4 | `keyIndex` | 大端，0–15：密钥在验证器实例里的槽位 |
| 5 | n | `signature` | 与算法严格等长：3309 或 7856 字节 |

因此一个 blob 是 3314 字节（ML-DSA-65）或 7861 字节（SLH-DSA）。公钥不随操作传输，按 `keyIndex` 每把密钥只存一次。

**签名对象。** 模块用本算法族的纯模式验签，不预哈希、不加上下文串，消息是 32 字节。在独立路由上
（`validatorId` 就是 PQValidator 实例），消息是核心传给 `validateUserOp` 的操作摘要 `D`。在策略之下，
消息是成员摘要 `D_i = SHA256(memberPreimage)`，其中 80 字节的 `memberPreimage` 为
`UTF8("NeoSmartAccount/ThresholdMember") ‖ U1(4) ‖ D ‖ U64BE(memberModuleId) ‖ U64BE(memberCredentialGeneration)`，
与已发布的叶子所用的字节相同（`contracts/plugins/validators/ValidatorPayload.cs`）：一个成员的批准不能
顶替持有同一把密钥的另一个成员，并且随该成员的凭证代次一起失效。`D` 已经绑定协议版本、网络、核心哈希、
accountId、`validatorId`、`credentialGeneration`、`authorityEpoch`、`configurationNonce` 与全部未签字段
（SA-MODULE-PROTOCOL §4.3），所以 blob 自己不再添加任何绑定。

**组合信封。** 在门限路由上，签名字段就是现有的成员列表 `[[memberModuleId, blob], ...]`
（成员 id 严格递增，1–10 条），用 NeoVM 二进制序列化器（`StdLib.serialize`）编码；每个叶子取自己的那一条。
序列化器每条只多几个字节，所以 P-256 + ML-DSA-65 的字段是 3396 字节，P-256 + SLH-DSA 是 7943 字节，
两者都装得进 8192 字节的上限。一次操作里同时带 ML-DSA-65 与 SLH-DSA（约 11.2 KB）装不进：策略可以同时
登记这两个成员，但一次操作只能在 P-256 签名旁边带其中一个。

**算法登记表（封闭）。** `0x01` ML-DSA-65，`0x02` SLH-DSA-SHA2-128s；`0x00` 与 `0x03`–`0xFF` 无效。
新增算法族 = 新登记行 + 新模块代码哈希，blob 布局不变；已分配的 id 绝不重用于另一种算法。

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
| `validateUserOp(accountId, digest, operation)` | 只读（`CallFlags.ReadOnly`） | 认证核心调用方，并用 `getAuthorizedModuleId` 解析自己的实例（先成员阶段，再验证阶段），与每个已发布的验证器相同；断言 32 字节摘要；在策略之下取自己那一条；解析 blob，断言严格长度与密钥有效，调用第 0 层原语，返回 `bool`；从不写状态 |
| `onUserOpComplete(accountId, operation, result)` | 可写 | 只认证核心调用方；两个算法族都可多次使用，没有东西要消费 |
| `getKey(accountId, moduleId, keyIndex)` | safe | `[schemeId, publicKey]`，槽位为空时返回空 |
| `getKeyIndexes(accountId, moduleId)` | safe | 有效槽位，递增 |

配置命令（`configData` 为其中之一）：

* `["addKey", keyIndex, schemeId, publicKey]`：`keyIndex` 0–15，`schemeId` 1 或 2，`publicKey` 与算法严格等长
  （1952 或 32 字节）；槽位已占用则拒绝（`SA_OPERATION_MALFORMED`）。
* `["revokeKey", keyIndex]`：清空槽位；最后一把有效密钥不能这样撤销（`SA_OPERATION_MALFORMED`）。
  要一次性杀死实例的全部密钥，仍然用核心的 `revokeModuleCredentials` 动作。
* `[]`：逐字节空操作，通用 configure 调用永不 fault。

存储：`0x01 ‖ accountId (20) ‖ moduleId (8，大端) ‖ keyIndex (1) → [schemeId, publicKey]`；实例的密钥由
`onUninstall` 删除。事件（模块发出，只有元数据，从不含密钥字节）：`PQKeyAdded(accountId, moduleId, keyIndex, schemeId)` 与
`PQKeyRevoked(accountId, moduleId, keyIndex)`。`validateUserOp` 里的拒绝返回 `false`，核心报为
`SA_VALIDATION_REJECTED`；模块不定义自己的错误码。

**PQ 签名脚本**（每把密钥一个；它是验证脚本，不是已部署的合约，也不是模块）。它是 Neo 签名合约的后量子
对应物：账户地址就是脚本哈希，脚本随见证一起传输，不部署、不存储任何东西。验证脚本内嵌公钥，
构造平台的签名数据并调用第 0 层原语；调用脚本压入签名：

```text
invocation    PUSHDATA2 <signature>
verification  PUSHDATA <publicKey>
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

被签的消息是 `U32LE(network) ‖ transactionHash`，与 P-256 见证签的 36 字节相同，所以一个签名只绑定
一条网络上的一笔交易，不能重放。消息从不来自见证。脚本长度为 2025 字节（ML-DSA-65）或 112 字节（SLH-DSA）；
完整见证为 5343 或 7975 字节。`CheckWitness` 对托管、守护人、模块管理员、恢复授权与交易发送方原样接受这个地址。
验签约 0.05 GAS（原语加一次 `System.Contract.Call`），所以一笔交易最多十六个签名者也装得进共用的 1.5 GAS 上限。
“每把密钥部署一个 `verify` 合约”的方案被否决：部署至少 10 GAS，存公钥再约 2 GAS，带有更新与销毁权限，
而且地址无法离线推导。

**混合策略** - 现有的 `ThresholdPolicyModule`，花名册为 `[MultiSigValidator 实例（P-256 密钥）, PQValidator 实例]`，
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

新账户直接以这个形态创建：一次 `createAccount` 调用，带上 PQ 托管地址及其见证，安装动作里包含治理模块、
恢复模块，以及以第一把密钥为 `initData` 的 `PQValidator`。内建授权开关初始为开，但对这种托管不起作用；
之后用一个受治理的动作把它关掉。它不需要迁移。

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

## gas 估算

以下是默认策略下的数字（执行费系数 30，每字节 1000 datoshi，每存储字节 100000 datoshi）。
每一项后量子成本里，字节费都是较大的那一半。

| 路径 | 验签 | 字节 | 约束 |
|---|---|---|---|
| 独立 ML-DSA-65 操作 | 一次原生验签，0.0393 GAS | 字段 3314 字节，0.033 GAS | 另加核心现有的每操作成本；回执在 M1 |
| 混合 P-256 + ML-DSA-65 操作 | 一次原生验签 + P-256 叶子（0.0098 GAS） | 字段 3396 字节，0.034 GAS | 签名字段 8192 字节 |
| 混合 P-256 + SLH-DSA 操作 | 一次原生验签 + P-256 叶子 | 字段 7943 字节，0.079 GAS | 离字段上限还有 249 字节 |
| ML-DSA-65 见证（托管、守护人、授权方、发送方） | 约 0.05 GAS | 5343 字节，0.053 GAS | 交易全部见证共用的 1.5 GAS |
| SLH-DSA 见证 | 约 0.05 GAS | 7975 字节，0.080 GAS | 同一上限；十二个这样的见证就填满 102400 字节的交易 |
| 密钥登记，每把 ML-DSA-65 密钥一次 | - | `PQValidator` 里约 2 GAS 存储，携带它的治理意图再约 2 GAS | 32 字节的 SLH-DSA 密钥不到 0.1 GAS |
| 哈希签名应急桥接 | 每次操作 10 到 14 GAS | - | 只走验证器路由，那里没有验证上限 |

## 还缺什么（完整工作清单）

| # | 事项 | 位置 | 层 |
|---|---|---|---|
| 1 | `CryptoLib` 中的 `mldsa65Verify` 与 `slhDsaSha2_128sVerify`、硬分叉标志、实测定价 | 核心（仅 SA 分支） | 0 |
| 2 | 同一标志下的见证容量（交易见证 8192 / 4096 字节） | 核心（仅 SA 分支） | 0 |
| 3 | 把 NIST ACVP 测试向量接入核心测试 | 核心 | 0 |
| 4 | `PQValidator` 模块及单元、集成测试 | `contracts/plugins/validators` | 2 |
| 5 | PQ 签名脚本构造器与见证测试（跨交易、跨网络重放） | `sdk`、核心测试 | 2 |
| 6 | 配置档与 ABI 登记（摘要来自编译后的清单；规范就是上面的第 2 层） | `docs/proposals/smartaccount-module-abis.md`、配置档 schema | 2 |
| 7 | blob v1 的 SDK 常量（规范文本是上面的第 1 层与 SA-MODULE-PROTOCOL §5） | `sdk` | 1 |
| 8 | SDK：ML-DSA 签名器、blob 编码器、混合策略构造器 | `sdk` | 4 |
| 9 | 钱包：混合签名交互（两次确认）、密钥导入 | `frontend` | 4 |
| 10 | 按迁移一节的操作手册，演练托管与守护人换钥 | docs | 4 |
| 11 | 类主网设置下 PQ 操作的 gas 估算基准回执 | benchmark receipt | 4 |
| 12 | dBFT 验证人签名 | Neo 平台，SA 之外 | - |

## 与比特币、以太坊的对比

比特币的 BIP-360（P2QRH）是一种新的输出类型，承诺 PQ 公钥的哈希；仍是草案，没有激活日期，而且每个
持有人都必须把币转到新地址。以太坊的路线图（到 2029 年的四次硬分叉）通过 EIP-7702 把 EOA 迁移到智能
账户，并增加 ML-DSA 预编译（EIP-8051）。本方案就是以太坊的架构：通过账户抽象按账户自愿启用，已有账户
不需要强制变更，以 ML-DSA-65 为主族。差异在于：SA 已经有不透明签名字段和组合策略，所以混合这一步不需要
新的合约标准；原语是原生合约方法而不是 EVM 预编译；地址永不改变；见证上限（脚本 1024 字节、
一份 1.5 GAS 的验证上限）是以太坊没有的约束，也是平台改动分成两部分、哈希签名桥接不作为主设计的原因。
