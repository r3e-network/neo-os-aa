# 一个收款地址如何跨越多代签名算法

钱包接入说明 · 2026-12-12 · 适用于支持 SmartAccount 的 Neo N3 网络

本文供钱包与协议评审使用。现有规则以[主规范](../../protocol/NEO_SmartAccount_Protocol.md)为准。[用户流程图](../SA-WALLET-EXPERIENCE.zh-CN.md)展示钱包如何在同一账户下选择开户或日常签名。

## 默认流程：一把密钥完成首次登记

新建可换钥账户默认由 SmartAccount 管理和鉴权。首次交易的 `0x01` 见证携带算法号、公钥和签名，入口调用 `bootstrapAccount` 登记密钥。后续单签见证只推入 `0x00 ‖ rawSig`，节点从当前账户和合约密钥表读取算法及公钥。ML-DSA-65 的调用脚本由 5,266 B 降至 3,313 B。普通无状态账户仍使用独立的 39 B 验证脚本。

新建单钥 SmartAccount 默认使用首次交易登记。钱包从带标签的公钥读取算法，计算原始账户 ID 和代理地址。算法在创建地址时已确定，首次交易才向节点公开。钱包不要求用户手工记忆算法。首次使用时，入口脚本先执行 `bootstrapAccount`，随后可以继续执行用户选定的业务调用。钱包核对执行成功、代理地址、当前公钥承诺和实际代际后才报告可用。只有开户且未追加治理时，初始状态为 Mode 0、epoch 1、rosterGen 0。

| 调用 | 钱包输入 | 预期结果 |
|---|---|---|
| 首笔 | `prepareSingleKeyTransaction(chain, { initialPublicKey, script })` | 自描述公钥含方案号，计划给出原始 ID、代理地址、带开户前缀的交易脚本和方案号。已存在的账户不能再次开户。 |
| 后续 | `prepareSingleKeyTransaction(chain, { accountId, script })` | 使用原始 ID 与链上当前凭据。即使换过算法，也不从新公钥计算新 ID。没有账户或已进入门限模式时停止，不能自动转为开户。 |

两种输入互斥。首次可以只开户，后续必须提供业务脚本。钱包在每次签名前都显示 `schemeId`，按 `taggedPublicKey` 选择签名器。调用者用返回的脚本、代理签名者、作用域和费用组装最终 N3 交易，按链上字节序传入交易哈希。签名计划不会广播交易或代替节点验证整笔交易。

```js
const initialPublicKey = sdk.encodeTaggedPublicKey(schemeId, publicKey)
const opening = await sdk.prepareSingleKeyTransaction(chain, { initialPublicKey, script })
const digest = opening.signingDigest(rawTxHash)
const signature = await signer.sign(digest)
const invocation = opening.buildInvocation(rawTxHash, signature)
```

网络或代理地址不一致、状态不可读、已登记密钥与承诺不一致、签名验证失败时中止。开户只允许 Active 方案。更换签名密钥仍须走正式治理。用户若在开户前失去对初始密钥的信任，应停止使用该地址并核对状态。初始密钥如果仍为日常密钥，就拥有当前签名权。单次登记相比下列可选流程省去首次换钥、新钥签名和第二把公钥的登记成本。

默认开户且未追加权限变更时，交易入块后调用 `await chain.confirmSingleKeyOpening(rawOpeningHash, initialPublicKey)`。传入链上字节序的 32 字节交易哈希与原始带标签公钥。成功时返回 `accountId`、`receivingAddress`、`keyHash`、`schemeId`、`epoch: 1n`、`rosterGen: 0n`。请将网络、账户 ID 和收款地址一起备份。

该只读确认需要支持 [getapplicationlog](https://docs.neo.org/docs/n3/reference/rpc/getapplicationlog.html) 的可信 RPC。先核对交易 ID、Application 的 HALT 状态以及原生合约为此账户发出的唯一 `AccountCreated` 事件，再核对当前代理地址、已登记密钥和权限。日志缺失、状态不一致或已换钥时停止确认，刷新状态后再判断，切勿重复开户。该结果只确认开户。追加的业务调用须另查执行结果。同笔换钥的可选方案按 epoch 2 单独检查。

### 可复现的跨实现验收

在仓库根目录运行 `node --test sdk/js/tests/registered-key.unit.test.js` 和 `dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release --filter FullyQualifiedName~RegisteredSingleKey`。四笔交易应在同一快照依次通过验证与执行，代理脚本和原账户 ID 始终相同。在本地快照中，第二、四笔分别向初始密钥对应的普通 Track A 地址支付 1 测试 GAS。两笔使用相同的业务脚本，断言 `GAS.transfer` 返回真并核对事件和双方余额。仅模拟应用执行，不包含区块层费用结算，不向任何网络广播。P-256 用于演示跨算法切换，不能提供后量子保护。

| 交易 | 完整交易 | InvocationScript | 执行后保管算法 | epoch | 付款方 / 收款方测试 GAS |
|---|---:|---:|---|---:|---:|
| 单钥开户 | 5,478 B | 5,266 B | ML-DSA-65 | 1 | 50 / 0 |
| 首次复用 | 3,518 B | 3,313 B | ML-DSA-65 | 1 | 49 / 1 |
| 登记并换钥 | 3,678 B | 3,313 B | P-256 | 2 | 49 / 1 |
| 换钥后复用 | 270 B | 67 B | P-256 | 2 | 48 / 2 |

四笔交易均使用同一份 60 B `VerificationScript`。第二、四笔的 `Transaction.Script` 完全相同，均为 91 B。第三笔仍由当前 ML-DSA-65 见证授权，新 P-256 公钥和接受换钥的签名位于业务脚本中。完整交易长度仅适用于[此组公开向量](../../tests/fixtures/sa-registered-key.json)。

SDK 回读原生事件和状态，确认开户时要求交易哈希和登记记录一致。轮换后回读同一历史事件不能确认旧钥仍在任。RPC 外层由测试适配器提供，未运行公共节点和日志插件。向量复现步骤见[验证说明](VERIFICATION-AND-GATES.md#opening-and-subsequent-payment)。

## 可选钱包方案 neo-sa-origin/v1

适用于新建单钥账户。该方案将开户凭据与日常签名分开，不引入独立于一切公钥的链上身份。若直接把助记词摘要当作账户 ID，现有开户验证器无法证明提交者拥有这个身份。这里保留原生开户证明，并固定可重算的开户凭据。初始算法由钱包版本决定，用户无需选择或记忆。已经开户的地址继续按原来的派生方式恢复。

| 用途 | 数据与约束 |
|---|---|
| 开户身份 | 在现有 `neo-pq-seed/v1` 派生中使用 `(04, account, 0xffffffff)`。该坐标仅在本钱包方案内专用于开户。用 ML-DSA-65 公钥按下文计算身份。助记词、BIP39 附加口令、账户序号和方案版本相同时，日常密钥的选择不会影响地址。 |
| 日常签名 | 使用另一把已启用的密钥。相同根下的 ML-DSA-65 日常密钥从索引 0 开始，禁止复用开户凭据。两把同根密钥共享根的保管风险。也可使用独立硬件签名器。 |
| 公钥导入 | `encodeTaggedPublicKey` 与 `decodeTaggedPublicKey` 使用 `U8(schemeId) || rawPublicKey`，复用原有承诺的输入。只校验标签与长度，不能凭长度猜算法，也不把公钥导入当成私钥持有证明。 |
| 开户交易 | 用 `prepareIdentityActivation` 检查网络、方案状态、账户不存在和到期高度。日常密钥先签 `DsaAdmin(Rotate, epoch=1, rosterGen=0)`，再用 `buildScript` 生成 `bootstrapAccount → registerKey → DROP → rotateCustody`。开户密钥最后签整笔交易的 `DsaTx(epoch=0, rosterGen=0)`，使用 `0x01` 见证。签名作用域须覆盖入口直调。确认 HALT 及当前密钥、地址、epoch=2 后才显示开户成功。该方案不延迟到首笔收款之后才开户。 |
| 成本 | 两把全新 ML-DSA-65 公钥在每字节 100,000 datoshi 时，仅公钥登记合计 3.980 GAS。另计账户状态、交易和执行费用。普通单钥开户继续可用。 |
| 恢复 | `findAccountIdentities` 默认扫描序号 0 至 3，每页最多 64 个。每个序号做一次本地公钥派生并查询账户，命中时核对代理地址。只有账户 ID 传给 RPC。查询失败中止，空结果只表示本页没有已开户身份。已知地址可直接通过 `0x11` 恢复。 |

下例使用 JS SDK 及钱包提供的同步 ML-DSA-65 公钥派生器。派生器仅接收临时 32 字节种子，需自行清理内部密钥材料。`chain` 是已校验网络与协议的发现客户端。调用方负责保管及清理根种子。

```js
const identity = sdk.deriveAccountIdentity(rootSeed, publicKeyFromSeed, 0)
const plan = await sdk.prepareIdentityActivation(chain, identity.taggedPublicKey, dailyTaggedKey, expiryBlock)
const script = plan.buildScript(await dailySigner.sign(plan.rotationDigest))
const accounts = await sdk.findAccountIdentities(chain, rootSeed, publicKeyFromSeed)
```

测试向量使用英文单词 zoo 重复 23 次并以 vote 结束，附加口令为空，账户 0。开户公钥承诺为 `6193e53011a1f0b911316ce808012fe29941de846c2bb7e8c4b5984d08a00b81`，代理脚本哈希的线序为 `76796aae2fa2987775ba13dec45c6bea838f605a`。

恢复出的账户先视作只读。按实时名单确认当前方案，再用 `verifySpareDeviceRebinding` 核对候选公钥与当前权限。门限成员匹配不代表达到门限。不能从原助记词恢复其他设备的独立私钥，也不能用开户凭据绕过轮换或恢复流程。开户方案退役时保留历史派生用于查找，停止用该版本开户，不自动换算法或重算既有账户。新版本须独立命名。钱包继续导出原有的非秘密账户备份及单独的密钥备份。备份中的日常密钥坐标区分经典 `BIP32/SLIP-10` 和后量子 `neo-pq-seed/v1`，经典密钥的完整路径仍由钱包保存。仅支持非确定性密钥备份的方案不能通过助记词扫描恢复。

校验命令为 `npm --prefix sdk/js test`。发布 SDK 时同时更新共享模块镜像、声明文件和钱包派生说明，无需更改节点配置或运行硬分叉。

## 基础单钥路径

从第一次显示收款码开始就使用 [60 字节代理脚本](../../protocol/neps/nep-smartaccount-verification-script.md)。钱包默认展示单钥账户，按需提供换钥、守护人、会话和门限设置。协议继续允许独立的 [39 字节通用验证脚本](../../protocol/neps/nep-pq-native-witness.md)。对需要长期固定地址的用户，钱包不应先创建轨道 A 地址再安排迁移。

单钥创建时只派生一次身份。以下切片使用原始字节序，末尾索引不包含在内。

```text
initialKeyHash = SHA256(U8(initialSchemeId) || initialPublicKey)
accountId      = initialKeyHash[0:20]
script         = proxyScript(core20, accountId)
receivingHash  = Hash160(script)
```

后续控制权由 `0x51` 的账户记录及相应名单决定。即使最初的公钥已不再使用，仍沿用原始 `accountId`。节点升级必须保留已有代理脚本的字节、原生服务身份和验证入口。钱包以目标网络和 `receivingHash` 标识账户，按网络地址版本编码显示。稳定范围是同一网络和兼容协议升级下的收款脚本哈希。

## 开户密钥的使用期限

若开户密钥在确认前失去可信性，暂停该身份的收款和开户。确认换钥后仅当前权限有效。泄露开户子密钥、泄露根种子和签名算法整体失去可信性需要分别处理。`Retiring` 仍允许部分已有签名，不能视作紧急冻结。详见[账户与算法边界](../SECURITY.zh-CN.md)。

## 用户生命周期

| 用户操作 | 钱包和节点的处理 | 对地址的影响 |
|---|---|---|
| 创建 | 在本地生成初始密钥，确认目标网络已启用账户服务、初始方案为 Active、地址可用，备份身份与密钥恢复材料 | 产生唯一对外收款码 |
| 收款前准备 | 推荐先完成开户，尤其适用于长期收款码。若延后开户，明确显示未激活、初次费用和初始算法的开户条件 | 不更换收款码 |
| 首次主动使用 | 对未开户单钥账户，用 `0x01` 见证，交易以 `bootstrapAccount(accountId)` 开始，可追加业务调用。钱包核对执行结果和链上记录后才显示已激活 | 写入控制记录、公钥登记与地址反向索引 |
| 日常使用 | 单钥采用 `0x00` 证明。守护人和会话分别按需配置，无需先启用门限 | 继续使用同一地址 |
| 单钥升级算法 | 先确认新方案 Active 并登记新公钥，按当前模式授权 `rotateCustody`，新钥签署换钥摘要。确认新状态并刷新备份 | 仅改变当前控制密钥及相关代际 |
| 升级为多人管理 | 提交 `proposeThreshold`，在可执行窗口内调用 `applyThreshold`。门限生效后，更换实际签名成员也走名单治理 | 保留地址及资产归属 |

开户前能计算出收款地址，不代表所有资产合约都接受该地址，也不代表该地址一定可以日后开户。初始方案转入 Retiring 后，现行协议不再允许用它新开户。钱包不应无限期推迟已有余额账户的开户。首次使用前应估算登记、账户存储、执行和网络费用，可由符合条件的赞助方支付。

## 换钥与恢复

以单钥 P-256 迁至 ML-DSA-65 为例。钱包从链上读取当前账户信息，准备并备份新钥。在用户确认新方案、费用及有效期后，使用当前授权和新钥证明完成轮换。符合入口直调条件时，旧钥可以复用交易见证，新钥仍签署 `DsaAdmin(Rotate)`。轮换生效后，旧授权和旧会话失效。需要使用新权限的业务调用放到后续交易。

确认交易执行成功后，重新读取 `getAccount(accountId)`，检查当前方案、公钥哈希、代际和原收款地址。若交易状态不明，先重新查询链上状态，再选择签名密钥。不得把查询失败当成未开户。用户在尚未配置恢复方式时失去唯一控制密钥，固定地址本身无法恢复控制权。

钱包分别保存密钥恢复材料与非秘密身份记录。后者至少关联目标网络、原始 `accountId` 和收款地址。新钥无法独立推导原身份。完成开户后，可由原地址经 `0x11` 反查并核对身份。详见[客户端互操作草案](../../protocol/neps/nep-smartaccount-client-interop.md)。

首次主动支出必须先完成开户，允许在同一笔交易内追加支付。`0x01` 见证要求开户前缀，不能用于反复免登记支出。见[同址支付实测](NEO-EXPRESS-VERIFICATION.zh-CN.md)。

## 可复核的边界

现有[开户测试](../../tests/SmartAccount.Native.Tests/UT_SmartAccount_BootstrapAndVerify.cs)覆盖开户后追加调用和作用域。[轮换测试](../../tests/SmartAccount.Native.Tests/UT_SmartAccount_RotationAndThreshold.cs)覆盖 P-256 换至 ML-DSA-65 后地址不变、会话失效以及同笔开户与换钥后的见证状态。这些测试不覆盖所有资产合约的收款行为或未来协议升级。
