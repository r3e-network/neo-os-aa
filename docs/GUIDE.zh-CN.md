# SmartAccount 使用指南

[English](GUIDE.md) · [文档索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

## 工作原理与使用指南

### 一个地址，贯穿开户、付款和换钥

在已启用 SmartAccount 和 ML-DSA-65 的网络上，新账户可以直接用后量子签名付款。钱包从首次显示收款码起就使用同一份 60 B 验证脚本。以后更换密钥或启用门限、会话与恢复功能，地址和收款码都保持不变。

| 操作 | 钱包显示 | 后台处理 |
|---|---|---|
| 首次付款 | 收款人、金额、一次性登记成本和总费用 | 以初始带标签公钥开户，可在同一笔交易付款 |
| 用户批准换钥 | 原地址、新算法、保护等级和生效结果 | 核对新旧授权和链上代际，保留原收款码 |
| 再次付款 | 仍从同一账户付款 | 由原账户标识查询当前密钥，用新密钥签名 |

钱包根据已保存的身份和可信链上状态选择步骤。用户无需手动选择开户参数。若状态未知、交易仍待确认或签名器不匹配，先核实状态，避免重复开户或付款。

[查看付款与换钥的时序图](SA-WALLET-EXPERIENCE.zh-CN.md#同一地址的三笔交易)

### 识别已有地址

两类账户都能自行转账，代付可选。下表的长度指验证脚本。

| 账户 | 验证脚本 | 换钥后 |
|---|---|---|
| 传统账户（单签） | 40 B，内嵌 P-256 公钥 | 地址改变 |
| SmartAccount 智能账户 | 60 B，绑定账户标识，登记后从链上读取当前权限 | 地址不变 |

传统账户保留原有地址，迁入 SmartAccount 需要显式转账。已登记的账户换钥无需搬迁资产。

### 地址为什么能保持不变

Neo N3 SmartAccount 采用**以见证为核心**（Witness-First）的原生架构。账户将永久收款地址（`proxyAddress(accountId) = ScriptHash(proxyScript(accountId))`）与当前托管密钥（`keyHash = SHA256(U8(schemeId) ‖ publicKey)`）解耦：用户可通过 `rotateCustody` 原址换钥，或经 `proposeThreshold` / `applyThreshold` 升级为内置 M-of-N 钥匙门限，全程无需更改收款地址或迁移资产。

默认的单钥账户首次交易由 `bootstrapAccount` 登记算法和公钥。后续支付只推入 `0x00 ‖ rawSig`。SmartAccount 根据当前账户授权从 `0x60` 读取密钥。

### 算法选择与费用代付

`HF_Iara` 启用 `01`、`02`（ECDSA）、`03`（UOV-Is-pkc）、`04`（ML-DSA-65）、`08`（SQIsign-I p324_3）和 `09`（Falcon-padded-1024）。`05`、`06`、`07` 保留。 新建账户优先推荐 Falcon-padded-1024。先核对网络状态、签名器和备份能力。保留 ML-DSA-65 选项，禁止静默切换算法。[Iara 指南](engineering/IARA.md)比较了 UOV 登记成本和 SQIsign 验签时间。 费用由 Signers[0] 支付。赞助方不能因此支配用户资产。

**转账失败时谁付费？** v1 的第一签名人必须有足够的 GAS 支付系统费和网络费。有人代付时，新地址可以零 GAS 开户。代付人需要逐笔签名，已入块的交易即使执行失败也要付费。重试前先检查交易回执和开户状态。

**已有地址能直接参加代付活动吗？** 可以。在单独启用 [Paymaster 草案](engineering/SMARTACCOUNT-PAYMASTER-DESIGN.zh-CN.md)的网络上，赞助人一次批准指定合约版本、方法和参数。活动可以公开，也可以只邀请指定地址。用户用原地址签署自己的操作，无需另行开户或先垫付 GAS。成功次数按签名地址计算。

应用必须返回布尔值 `true`，不得转调其他合约或加载脚本。开户和迁入另有计划。操作失败或约定的转账失败，交易不能按该计划入块，赞助人不付费，预算和次数均不变。钱包改为自付前必须征得用户同意。v1 未启用此扩展。

## Smart Account 工作流生命周期

个人使用时，选定签名算法并备份原始账户标识与收款地址。先给地址准备足够的 GAS，或选择有余额的代付人。首笔付款可以同时登记公钥。等确认成功后再发下一笔。以后增加多人审批，原收款码仍可继续使用。

1. 独立核验网络身份、manifest（`abiVersion = 1`、`profileParameterDigest = 7c9cab47...`）、`getProtocolInfo()` 与目标高度算法状态；任何一项不符即停止签名。
2. **新建 SmartAccount**：单钥派生 `accountId = keyHash[0:20]`（`0x01`）或使用 `thresholdGenesisAccountId(M, sortedMembers)`（`0x04` 直接门限创世，企业/DAO 金库免延迟开户），构造 70 字节 `bootstrapPrefixScript(accountId)`（后可跟任意 Neo N3 合约调用），并用 `0x01` 或 `0x04` 标签 `proofBlob` 签署 `DsaTx(0, 0, tx.Hash)`。节点先在 `TriggerType.Verification` 执行 `SmartAccount.verify`，随后 `bootstrapAccount` 在 `Application` 写库前独立重验同一份开户见证。
3. **已有账户支出**：单次调用 `getAccount(accountId)` 读取完整 10 元组状态（托管算法、钥匙哈希、模式 `0` 单钥/`1` 门限、`epoch`、`rosterGen`、成员名单、待生效门限提案与 `sessionEpoch`；并可调 `getRecovery(accountId)` 查守护人与待生效恢复请求）。见证用 `0x00`（单钥）、`0x02`（紧凑位图 M-of-N 门限）或 `0x03`（三模式作用域委托，含 `DirectContract`/`CalledByGuard`/`BoundCall` 与 `maxFeePerTx` 上限）签 `DsaTx`；重放保护由 Neo N3 原生 `Transaction.Nonce` + `ValidUntilBlock` + dBFT 终局承担，**零链上 nonce 存储**。
4. **管理与社交恢复（`rotateCustody` / `proposeThreshold` / `cancelThreshold` / `grantSessionKey` / `revokeSessionKey` / `revokeAllSessions` / `setGuardians` / `cancelRecovery`）**：自付入口调用推荐使用 Witness-First 默认 `authProof = []` 路径，或统一使用当前模式权威（Mode 0 单钥 `0x00`，Mode 1 激活 `0x02` 法定人数）签署 `DsaAdmin`；内置门限升级与守护人恢复发起（`initiateRecovery` 签 `DsaGuardian`）均强制执行四参数分离、按 Neo N3 Policy 块时间间隔校准的延迟窗口（`40,320` 块 15 s 基线下限 → `3 s` 主网 `201,600` 块，`applyThreshold` 与 `finalizeRecovery` 在 `[readyHeight, endHeight]` 内无许可触发）。

### 开户与签名

新账户使用 60 B `proxyScript(accountId)`。首次 `0x01` 见证带算法号、公钥和签名。验证阶段只读，Application 阶段由 `bootstrapAccount` 前缀登记账户和密钥。确认执行结果与付款记录后，后续单签只推送 `0x00 || rawSig`。节点从当前链上状态读取算法和公钥。ML-DSA-65 调用脚本由 5,266 B 降至 3,313 B。
- **SmartAccount 原生代理（`SmartAccount.verify`）：** 适用于需要原址换钥（`rotateCustody`）、`0x04` 直接门限创世与内置 M-of-N 门限（最高支持 **10-of-10 ML-DSA-65** 仅 `33,096 B` / `0.806 GAS`，以及 **8-of-10 SLH-DSA-SHA2-128s** `62,854 B` / `1.278 GAS`）、通用作用域委托（`0x59`/`0x03` / `PolicyGuard`）、通用消息只读验签 `verifyMessage`（`DsaMsg`）及完整 Neo N3 `WitnessScope` 授权的账户。

### 何时可以收款

选择 `neo-sa-origin/v1` 时，先核对两把密钥的开户费用。等待交易确认，核对地址、当前签名密钥和初始换钥后的 `epoch = 2`，再分享收款码。执行失败或状态不明时暂停收款并刷新链上数据。恢复旧账户时按最新代际验证权限，不能要求它仍为 2。

## 原生账户工作台

双语只读工作台（`/native`）支持部署 CSP 允许的可信 HTTPS RPC。本地回环环境可连接 loopback HTTP/HTTPS。粘贴备份中的原始 SmartAccount 账户 ID，可在本地核对收款地址和 60 B 验证脚本。请用显示顺序的 ID，避免误填脚本哈希或公钥哈希。本地预览无法证明账户已登记或由你控制。若要直接查询 N3 地址，或核实当前权限与余额，请先核验节点再查询。

- **收款地址与余额。** 核对 `getProtocolInfo()` 后，工作台在本地派生 60 字节 `proxyScript(accountId)` 并校验 `getAccountAddress(accountId)`。技术详情保留带 `0x` 前缀的代理脚本哈希与 `sessionEpoch`。请勿仅凭查询结果向未开户的代理地址转账。
- **签名规则。** 工作台通过 `getKey` 解析托管密钥、签名成员和守护人的算法。后量子保护标识同时考虑当前签名规则与已配置的恢复门限。门限满足 `N_classic < M` 时，每次达到门限都需要后量子签名。后备密钥没有额外票数。
- **待生效变更。** 工作台在同一次调用中读取 `getAccount(accountId)`、`getRecovery(accountId)`、NEO/GAS 余额和 `LedgerContract.currentIndex()`。若执行窗口为第 100 至 120 块，已确认到第 99 块时，下一块进入窗口。已确认到第 120 块时，新交易已赶不上。版本失效的申请优先标明已失效。操作前请重新查询，时间条件满足不代表交易一定能执行。

## 钱包密钥的备份与恢复

根据 [PQ Keystore 标准](../protocol/neps/nep-pq-keystore.md) 与 [客户端互操作标准](../protocol/neps/nep-smartaccount-client-interop.md)，种子备份保护私钥材料，换钥/门限策略保护账户控制权——两者正交，互不替代。

### SmartAccount 路：原地换钥、内置门限与延后恢复

在 `rotateCustody` 与门限升级期间保持 `receivingAddress` 不变。因链上 `0x60` 键值表不按公钥反查 `accountId`，钱包每次完成 `bootstrapAccount` / `rotateCustody` 后必须提示备份 `(accountId, receivingAddress)`，支持已知地址手动重绑并经 `getAccount` 核验；链下登录必须实时查 `getAccount` 且挑战绑定 `(networkMagic, accountId, epoch, rosterGen)`；仅当 Mode 0 `custody` 为 Active PQ，或 Mode 1 满足 `N_classic < M`（且配置守护人时同样满足 `N_classic,guardian < M_guardian`）时才可展示「已受抗量子保护」。对无独立恢复账户，客户端必须获取与备份和费用分开的明确主动确认。
