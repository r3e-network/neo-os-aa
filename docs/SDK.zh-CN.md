# SmartAccount SDK

[English](SDK.md) · [索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

## SDK 使用

### 一个账户，一份验证脚本

注册表、SmartAccount 和 Paymaster 统一配置 `HF_Iara` 高度 H。省略时沿用历史规则，显式 0 表示创世部署。内存池按下一候选块高度准入，重放按原块高度判断。账户见证要求已提交的父状态包含服务。若在 H 首次部署，通常从 H + 1 才能开户。

1. 用初始带标签公钥派生单钥 `accountId`，固定 `VerificationScript = proxyScript(accountId)`。钱包保存原始标识和收款地址。
2. 首笔付款用 `0x01` 证明，调用 `bootstrapAccount` 后继续转账。后续单签用 `0x00` 证明。算法和公钥从链上读取。
3. 换钥或启用门限、会话时，继续使用原始标识和同一份脚本。授权证明放入 `InvocationScript`，不把新算法、新公钥或策略重新写进地址。

传统账户保留原有地址，迁入 SmartAccount 需要显式转账。已登记的账户换钥无需搬迁资产。

### 钱包怎样生成收款码

`resolveAccountIdentity` 在本地计算账户标识、收款脚本哈希和验证脚本。新建单钥账户时传初始带标签公钥。恢复账户时使用备份的原始标识。两者必须且只能提供一个。

```js
const first = sdk.resolveAccountIdentity({ initialPublicKey: taggedKey });
const saved = sdk.resolveAccountIdentity({ accountId: first.accountId });
const address = sdk.toNeoAddress(saved.receivingAddress);
```

两次返回的 `verificationScript` 逐字节相同，长度都是 60 B。`receivingAddress` 是 20 B 线序脚本哈希。请同时备份原始标识和收款地址，恢复时核对二者。不要根据轮换后的日常公钥重新生成账户标识。直接门限开户先用 `thresholdGenesisAccountId` 计算标识，再用相同入口恢复脚本。

离线计算不发起 RPC，也无法证明网络已激活、账户已登记或密钥仍有授权。签名前用 `prepareSingleKeyGasPayment` 读取可信网络状态。字段冲突、零标识、长度错误或未识别的密钥格式会报错，钱包不自动改用其他脚本。

### SDK 入口与校验

使用入口 `@r3e-network/neo-smart-account` 或 `@r3e-network/neo-smart-account/native`（同时支持 CommonJS、ESM 及 1:1 校验对齐的 TypeScript 类型声明）。线序哈希（`UInt160` / `UInt256`）一律为原始小端序 `Uint8Array`，仅在显示边界调用 `fromDisplayHash160` / `toDisplayHash160` 或 `toNeoAddress` / `fromNeoAddress`；计数器（`epoch`、`rosterGen`、`sessionEpoch`、`guardianGen`）用 `bigint`，UInt32 参数（`networkMagic`、`expiryBlock`、`validUntilBlock`）用 `number`。

从仓库根目录验证规范黄金向量、真实 FIPS 204 ML-DSA-65 / FIPS 205 SLH-DSA-SHA2-128s 签名、`nep-pq-keystore` v1 向量及 TypeScript 类型检查：

```sh
python protocol/verify_protocol.py
cd sdk/js && npm run build && npm test && npm run types:check && npm run test:package
```

`sdk/js` 导出核心能力：
- **算法表与计量** `createSchemeRegistry`、`keyHash`、`measureSingleKeyWitnesses`。
- **签名摘要、见证证明与 NeoVM 脚本构造器：** `accountIdFromKeyHash`、`thresholdGenesisHash`、`thresholdGenesisAccountId`、`proxyScript`、`proxyAddress`、`bootstrapPrefixScript`、`contractCallScript`、`batchContractCallsScript`、`registerKeyScript`、`rotateCustodyScript`、`proposeThresholdScript`、`applyThresholdScript`、`cancelThresholdScript`、`grantSessionKeyScript`、`revokeSessionKeyScript`、`revokeAllSessionsScript`、`setGuardiansScript`、`initiateRecoveryScript`、`cancelRecoveryScript`、`finalizeRecoveryScript`（8 个 `DsaAdmin` 构造器默认支持空 `authProof` / `oldAuth` 即 `Uint8Array(0)` 走 Witness-First 入口帧自证，并接受主签名标签 `0x00`/`0x02`/`0x04`）、`txDigest`、`messageDigest`、`rotateDigest`、`proposeThresholdDigest`、`cancelThresholdDigest`、`grantSessionDigest`、`revokeSessionDigest`、`revokeAllSessionsDigest`、`setGuardiansDigest`、`initiateRecoveryDigest`、`cancelRecoveryDigest`、`buildSessionSigner`、`validateSessionSignerScope`、`buildSponsoredSigners`、`buildSingleProof`、`buildBootstrapProof`、`buildThresholdProof`、`buildSessionProof`、`buildThresholdBootstrapProof`、`smartAccountInvocation`、`parseSmartAccountInvocation`、`normalizeLowSEcdsa`、`pushInt`、`estimateRegisterKeyFee`、`estimateProxyWitnessFee`、`estimateTimelockWindow`、`checkRosterExpressibility` 及含 `parseThresholdBootstrapProof` 的证明解析器。`verifySignature` 会探测 `node:crypto` 是否支持 ML-DSA-65 和 SLH-DSA-SHA2-128s。对于缺少内置支持的算法，调用方需提供验签适配器。
- **抗量子 Keystore、三项演练与硬件签名协议（`nep-pq-keystore` / `nep-smartaccount-client-interop` / `nep-pq-hardware-signer`）：** `mnemonicToRootSeed`（内置 2,048 词 BIP-39 词表与 SHA-256 校验和验证）、`entropyToMnemonic`、`assessMnemonicEntropy`、`derivePqSeedXi`、`expandSlhDsa128sSeed`、`encryptPqKeystore`、`decryptPqKeystore`、`createRefPqKeystore`、`createWatchOnlyPqKeystore`、`validateKeystoreHeader`、`verifyKeystoreAddressBinding`、`validateNep6PqAccountEntry`、`assertNotNep2ForPq`、`canonicalizeJcs`、`checkPqQuorumCompleteness`、`createPostRotationBackupRecord`、`verifySpareDeviceRebinding`（Drill 3 备用设备重绑）、`buildOffchainLoginChallenge`、`verifyOffchainLogin`（Drill 1 实时登录验签）、`validateHardwareSignerCapability`、`assertHardwareSigningPreflight`、`buildClearSigningPacket`、`encodeHardwareFrames`、`decodeHardwareFrames`、`createHardwareFrameReassembler` 与 `verifyHardwareFirmwareManifest`。

请注意：本地 SDK 测试与隔离 RPC 检验不代表公网硬分叉已激活。发布前务必核对费用模拟并查看[运维说明](OPERATIONS.zh-CN.md)与[开放边界台账](SA-NATIVE-OPEN-BOUNDARIES.json)。

### 显示消息签名的应用域

构造 `DsaMsg` 时，`buildClearSigningPacket` 的 `appDomain` 可传字符串或对应的 UTF-8 字节。长度按 UTF-8 编码计算，范围为 1 至 256 字节。例如 `neo.𠀀` 的末字为 U+20000，域名共占 8 字节。两种输入显示相同的文本，摘要均与 `messageDigest` 一致。构包时会拒绝未配对的 UTF-16 代理码元、无效的 UTF-8、控制字符和禁用的双向文本格式标记。

### 估算首次授权与撤销

选用已核验网络上的可用算法和当前存储单价 `storagePrice`，单位为 datoshi/字节。以下示例用测试单价计算同一账户的两把不同 ML-DSA-65 密钥。

```js
const { estimateSessionStorage } = require('@r3e-network/neo-smart-account');
const costs = estimateSessionStorage(4, 100000n, { count: 2 });
costs.grant.feeDatoshi       // 421000000n
costs.revokeEach.feeDatoshi  // 逐个撤销两把合计另付 1400000n
costs.revokeAll.feeDatoshi   // 一次全部撤销另付 1700000n
costs.revokeEach.retainedBytes // 4144n
costs.revokeAll.retainedBytes  // 4210n
```

默认计算一把未登记的公钥。若所有公钥均已全局登记，传入 `registered: true`。扩展算法表通过 `schemes` 传入。每把密钥在该账户的会话槽必须从未写过，查询会话返回空值无法证明这一点。两种撤销方式分别计算，全部撤销会影响账户下所有会话。字节数表示相对授权前新增的逻辑数据量，费用不含执行费和网络费。

### 估算跨代重新授权

公钥已登记且确认代际改变时，可用 `estimateSessionStorage(4, 100000n, { registered: true, priorSlot: 'staleRevocation' })` 模拟覆盖旧代撤销记录。授权写入费为 4000000n，净增 33 B。覆盖旧代完整会话记录时改用 `'staleSession'`，授权写入费为 1500000n，净增 0 B。再次逐个撤销后，后者的 `retainedBytes` 为 -33n，表示相对操作前净减少 33 B，无退款。

默认值 `'empty'` 适用于首次授权。旧槽与未登记公钥的组合、未知类型都会报错。同批密钥须有相同的初始状态。仅过期、逐个撤销或空查询结果都无法证明允许重授。

### 公钥登记费与开户费

通过 `chain.quoteRegisterKeyFee(4, publicKey)` 查询这把 ML-DSA-65 公钥的新增存储费。参数是原始公钥，不含算法前缀。启用 `batchSigningReads` 后，SDK 在同一份只读脚本中先取 `getProtocolInfo` 的存储单价和算法状态，再按公钥承诺查询 `getKey`。请求只发 32 B 承诺。算法描述符已知时只需一次 RPC。当前连接首次遇到未知的扩展算法时，还需额外调用一次 `getSchemeInfo`。每次报价都会重新读取算法状态和存储单价。未启用批量读取的网关仍分两次查询。批量执行失败或返回值不一致时停止报价，不自动重试另一条路径。

例如单价为每字节 100,000 datoshi 时，首次写入 1,990 B 的 `storageFeeDatoshi` 是 199,000,000。相同公钥已登记时，`alreadyRegistered` 为真，新增公钥行存储费为零。仅传算法编号时按新增行估算，不判断登记状态。开户控制记录、地址索引、执行费与网络费另计。总费用预估已包含的存储费不要重复相加。

### 一次查询取得签名前状态

支持 `invokescript` 的可信节点可启用 `batchSigningReads`。钱包连接时只需设置一次。开户、日常签名与换钥仍使用原账户。默认关闭，兼容只开放单项查询的网关。

```js
const chain = await sdk.discoverAccount(rpc, trust, { batchSigningReads: true })
const plan = await sdk.prepareSingleKeyGasPayment(chain, { accountId, recipient, amount })
```

两种查询方式均返回 `plan.height`，表示准备单钥交易时读取的账本高度。钱包可据此在网络允许的范围内设置 `ValidUntilBlock`。若签名前高度已过时，应重新准备交易。对已开户单钥，计划仍返回原收款地址、当前签名算法和待签脚本。一次只读执行依次获取 `Ledger.currentIndex`、`getProtocolInfo`、`getAccountAddress`、`getAccount`。仅当账户存在且为单钥模式时才从该账户记录取出当前公钥哈希，追加 `getKey`。见证格式和签名域保持不变。

首笔准备从 4 次 RPC 降到 1 次，后续单签从 5 次降到 1 次。含开户的回执确认仍需独立读取交易日志。以上按内置算法、已完成节点发现计算，不含报价、广播或额外算法描述符查询。读取出错立即停止，不混用其他快照。节点状态在签名后仍可能改变，每笔重新查询并核对执行结果。详见[复验方法](../tests/localchain/README.md)。

### 批量读取账户权限

网关支持 `invokescript` 时，可单独开启 `batchAccountReads`。默认关闭，与签名前读取选项独立。 使用下文导出的 `identityBackup` 和备用设备从密钥重新派生的原始公钥 `candidatePublicKey`。示例要求备份包含网络编号。

```js
const chain = await sdk.discoverAccount(rpc, trust, { batchAccountReads: true })
if (identityBackup.networkMagic !== chain.networkMagic) throw new Error('Network mismatch')
const accountId = sdk.fromDisplayHash160(identityBackup.accountId)
const { account, recovery, pqStatus } = await chain.getAccountWithPqStatus(accountId)
const binding = await sdk.verifySpareDeviceRebinding(chain, {
  accountId,
  expectedReceivingAddress: identityBackup.receivingAddress,
  candidatePublicKey,
})
```

每次操作重新读取账户、恢复配置和协议状态。重绑还会核对收款地址。使用内置算法且没有守护人的单钥账户，每次操作只需一次 RPC。门限成员或守护人公钥按承诺去重、分批读取并逐项核对。只有地址时，重绑另需一次反向索引查询。首次发现扩展算法可能增加查询。不同批次可能跨高度，失败时本次操作停止。

重绑成功时 `binding.bound === true`，`binding.accountId` 和 `binding.receivingAddress` 是 20 字节线序值，`binding.epoch` 和 `binding.rosterGen` 是 `bigint`。原始公钥必须唯一匹配当前权限中的一项。已带算法编号的公钥改用 `taggedPublicKey`，两种输入只传一种。匹配失败时函数抛错。检查 `binding.role` 区分单钥控制者 `single-custody` 与门限成员 `threshold-member`。匹配只确认当前成员身份，不能证明持有私钥或已满足门限。

### 单钥开户与后续支付

新账户使用 `proxyScript(accountId)`。首次 `0x01` 见证带算法号、公钥和签名。验证阶段只读，Application 阶段由 `bootstrapAccount` 前缀登记账户和密钥。确认执行结果与付款记录后，后续单签只推送 `0x00 || rawSig`。节点从当前链上状态读取算法和公钥。ML-DSA-65 调用脚本由 5,266 B 降至 3,313 B。

两次调用分别对应开户和确认后的支付。`initialPublicKey` 由 `encodeTaggedPublicKey` 生成。保存开户计划中的 `accountId` 与 `receivingAddress`。支付时按返回的 `schemeId` 和 `taggedPublicKey` 选择签名器。先按计划的 `script`、代理签名者、作用域及费用构造最终交易，再传入其原始 32 字节哈希。状态不一致、签名错误或处于门限模式时停止。此 API 不广播交易。

```js
const opening = await sdk.prepareSingleKeyTransaction(chain, { initialPublicKey })
const payment = await sdk.prepareSingleKeyTransaction(chain, { accountId, script })
const feeInvocation = payment.buildNetworkFeeInvocation()
const digest = payment.signingDigest(rawTxHash)
const invocation = payment.buildInvocation(rawTxHash, await signer.sign(digest))
```

开户时传入首笔支付的 `script`，即可合并开户和支付。GAS 转账应在调用后追加 `ASSERT`，要求转账成功。确认开户回执后，还须核对 GAS 的 `Transfer` 事件，再将支付标记为完成。单独开户时省略 `script`。合并开户已完成的支付切勿重发。

用 `plan.buildNetworkFeeInvocation()` 和 `plan.verificationScript` 构造仅供 `calculatenetworkfee` 询价的草稿。该方法每次返回新的调用脚本，签名区等长且全零，只有开户携带带标签的公钥。开户询价时 RPC 能看到公钥，请使用可信节点。切勿广播草稿。单独确定系统费，填入网络费报价，再签署最终交易并调用 `buildInvocation`。Neo Express 对照实验中的系统费估算只适用于该测试流程。

默认开户且未追加权限变更时，交易入块后调用 `await chain.confirmSingleKeyOpening(rawOpeningHash, initialPublicKey)`。传入链上字节序的 32 字节交易哈希与原始带标签公钥。成功时返回 `accountId`、`receivingAddress`、`keyHash`、`schemeId`、`epoch: 1n`、`rosterGen: 0n`。请将网络、账户 ID 和收款地址一起备份。

该只读确认需要支持 [getapplicationlog](https://docs.neo.org/docs/n3/reference/rpc/getapplicationlog.html) 的可信 RPC。先核对交易 ID、Application 的 HALT 状态以及原生合约为此账户发出的唯一 `AccountCreated` 事件，再核对当前代理地址、已登记密钥和权限。日志缺失、状态不一致或已换钥时停止确认，刷新状态后再判断，切勿重复开户。该结果只确认开户。追加的业务调用须另查执行结果。同笔换钥的可选方案按 epoch 2 单独检查。

### 比较单钥见证

签名前用 `measureSingleKeyWitnesses(schemeId, { schemes })` 在本地估算单个签名者的见证长度。可选的算法表提供公钥和签名长度。计算使用常量空间，无需密钥，也不发起 RPC 请求。

```js
const sizes = sdk.measureSingleKeyWitnesses(4)
sizes.opening      // { invocationBytes: 5266, verificationBytes: 60, witnessBytes: 5330 }
sizes.payment      // { invocationBytes: 3313, verificationBytes: 60, witnessBytes: 3377 }
sizes.registrationBytes // 1990
```

ML-DSA-65 单钥开户见证为 5,330 B，后续单签为 3,377 B。少传的 1,953 B 正好是一把公钥和一个算法号。两者都包含脚本长度前缀。存储、执行和交易字节费应分别估算。

未知算法或未定义长度时抛出异常。某条路径超出调用脚本上限时，仅该行返回 `null`。可计算大小不代表可用，仍要分别核对激活高度和实时算法状态。新增接口无需迁移状态或变更编码。

### 谁选择开户参数

用户始终选择原 SmartAccount。钱包保存网络、原始 `accountId` 和收款地址，先核对可信节点返回的地址和账户状态。只有已知是新建、确认尚未开户且没有待定开户交易时才传 `initialPublicKey`。已开户的单钥账户传原 `accountId`。这两个参数标记不同的交易阶段，钱包无需向用户提供切换账户的按钮。门限账户走门限流程。查询失败、身份不符或历史开户结果未知时暂停，不能推断账户不存在。

下列 SDK 接口负责构造计划和核对结果。钱包负责决定是否允许开户、展示费用、征得授权、签名和广播。

### 单钥账户支付 GAS

钱包可以始终传 `accountId`。对于本地新建、没有待定开户且允许首次支付时开户的账户，额外传 `openIfMissing`，值为原始带标签公钥。SDK 先核对该公钥派生的 ID，再用同一次签名状态读取选择路径。只有 `exists === false` 才准备合并开户。已开户只采用链上当前单钥，即使已经更换算法。门限账户、身份不匹配、状态不明或查询失败时停止。已知开户完成或结果待核对时不得允许再次开户。

原有两种显式输入继续有效。仅传 `accountId` 要求账户已开户。仅传 `initialPublicKey` 要求账户尚未开户，不可与另外两个字段混用。`recipient` 是链上字节序的非零 20 字节收款脚本哈希，`amount` 是正整数，使用 bigint，单位为 datoshi。SDK 从代理地址确定付款人，生成附带 `ASSERT` 的 GAS `transfer`，数据参数为 null。该接口拒绝给自己转账和附加自定义脚本。其他调用继续使用 `prepareSingleKeyTransaction`。

```js
const request = { accountId, recipient, amount: 100_000_000n }
if (mayOpenNewAccount) request.openIfMissing = initialPublicKey
const plan = await sdk.prepareSingleKeyGasPayment(chain, request)
const payment = plan.getPaymentIntent()
const budget = plan.checkBudget({ balance, systemFee, networkFee, maxFee })
```

计划中的 `opensAccount` 明确标识是否需要开户。签名前展示实际登记费与总费用，取得用户同意。用 `getPaymentIntent` 取得本次确定的支付参数副本，与签名后的交易哈希一起保存。首次合并支付的副本含 `initialPublicKey`，日常支付只含 `accountId` 和转账参数。回执只接受这两种已确定的输入，不能传入仍含 `openIfMissing` 的请求。此选项只影响 SDK 计划，不新增链上字段或 RPC，也无需迁移备份。

代理自行付费时，在取得网络费报价后、签名前调用 `checkBudget`。四个参数均为 bigint，单位为 datoshi。提供当前余额、正的系统费和网络费，以及明确的两费合计上限。检查费用的有符号 64 位范围。费用超限或余额不足会报错。例如余额 200,000,000、系统费 10,000,000、网络费 12,000,000、费用上限 25,000,000 时，上例返回 `{ totalFee: 22000000n, totalDebit: 122000000n, remaining: 78000000n }`。示例仅演示算术。请使用实时数据，并确保签署的交易与确认内容一致。此操作不会预留余额或广播。

入块后，调用可信 RPC 上的 `await chain.confirmGasPayment(rawTxHash, payment)`，一次读取应用日志，返回 `{ sender, recipient, amount, opening }`。要求执行结果为 HALT，且该代理只有一笔转出的原生 GAS，收款方和金额均须符合预期。开户即支付时，还按上节核对开户事件和当前开户权限。后续支付的 `opening` 为 null，只确认历史转账。缺失日志、事件不一致或开户后权限已变化时，应先核对链上结果，避免重复付款。此方法不判断最终性，也不统计其他余额变动。

### 在换钥或会话授权时直接使用登记结果

`keyFromRegistration(schemeId, publicKey, options?)` 生成一个仅用于组装脚本的参数，保存登记脚本快照。可传给 `rotateCustodyScript` 的第三个参数或 `grantSessionKeyScript` 的第二个参数。已有登记记录时直接传 32 B 哈希更短。新公钥的登记和使用需要在同一交易完成时，NeoVM 会把 `registerKey` 返回的哈希直接装进外层参数数组。与 `registerKey → DROP → 推入哈希` 相比，每次少 35 B。作用域、签名和链上存储均不变。

```js
const key = sdk.keyFromRegistration(4, publicKey)
const script = sdk.grantSessionKeyScript(accountId, key,
  sdk.SESSION_SCOPE_DIRECT_CONTRACT, target, validUntilBlock, maxFeePerTx, expiryBlock)
```

本地构造不会登记公钥。公钥长度或换入算法不匹配会抛出异常。钱包仍需核对目标、费用、期限和算法状态。签署轮换接受证明或独立管理证明时仍用 `sdk.keyHash(4, publicKey)`，交易签名必须覆盖最终脚本。多次授权合并时逐项展示，核对总预算。全部操作共同提交或回滚，失败交易仍有费用。现有字节数组参数与已签脚本不变，升级 SDK 即可，不需要节点迁移。签名设备不识别该组合时继续使用原编码并重新签名。

### 约束会话调用

`SESSION_SCOPE_BOUND_CALL`（`scopeMode = 3`）把会话收窄为对 `allowedContract` 的一次确定调用。在 `grantSessionKeyScript` 的最后一个参数传入 `{ callConstraint }`。约束随授权一并签名并随会话存储，会话不会在缺少约束时生效。

| 类别 | 约束写法 | 唯一被授权的调用 |
| --- | --- | --- |
| `CALL_KIND_FIXED_DATA`（1） | `{ kind: 1, method, data? }` | `method(proxyAddress)` 或 `method(proxyAddress, data)`，`data` 不超过 64 字节 |
| `CALL_KIND_AMOUNT_CAP`（2） | `{ kind: 2, method, maxAmount }` | `method(proxyAddress, amount)`，`0 < amount <= maxAmount` |
| `CALL_KIND_TRANSFER_CAP`（3） | `{ kind: 3, maxAmount, recipient }` | NEP-17 代币的 `transfer(proxyAddress, recipient, amount)`，或末位带 `null` data 参数的同一调用 |

```js
const constraint = { kind: sdk.CALL_KIND_AMOUNT_CAP, method: 'spend', maxAmount: 1_000_000_000n }
const grant = sdk.grantSessionKeyScript(accountId, key,
  sdk.SESSION_SCOPE_BOUND_CALL, target, validUntilBlock, maxFeePerTx, expiryBlock,
  new Uint8Array(), new Uint8Array(), { callConstraint: constraint })
const call = sdk.buildSessionCallScript(sdk.proxyAddress(accountId), target,
  sdk.encodeCallConstraint(constraint), { amount: 500_000_000n })
```

Agent 签名的交易脚本必须恰为上面的 `call`，会话签名者由 `buildSessionSigner(proxyAddress, 3, target)` 生成。`buildSessionCallScript` 按调用顺序的逆序压入参数，使用 `CallFlags.All`，类别 2 和 3 需传入 `{ amount }`。原生 GAS 与 NEO 代币的 `transfer` 声明为 `transfer(from, to, amount, data)`，对它们应传入 `{ amount, transferArguments: 4 }`，脚本会以 `null` 作为 `data`，代币不会触发 `onNEP17Payment` 回调。原生合约只接受这一种脚本，并在授权时与每次使用时对照已部署合约检查方法 ABI。签名者作用域、两个截止高度与 `maxFeePerTx` 继续生效。`getSessionKey` 的第八个字段返回该约束。约束绑定的是合约哈希而非部署版本，因此应设置较短的 `validUntilBlock`，并在签名前向所有者展示方法与约束内容。

原生随机测试、283 例差分语料与研究模型共同核对"同一调用只有一种被接受的编码"，见[形式化验证报告](SA-FORMAL-VERIFICATION.zh-CN.md#boundcall-调用脚本scopemode--3)。

### 门限提案和恢复请求的执行窗口

`timelockStatus(height, { readyHeight, endHeight, stale })` 接收已确认高度和链上记录中的两个含端点高度。不要按今天的出块速度重新推算旧提案的截止高度。调用方先校验代际，门限核对 `epoch` 和 `rosterGen`，恢复核对 `epoch`、`guardianGen` 和守护人配置。`stale` 是布尔值，默认 false。若尚未核对代际，只能用结果说明时间范围。

`ready` 与 `expired` 描述已确认高度，`nextBlockInWindow` 说明下一块是否还在时间范围内。窗口为 100 至 120 时，已确认第 99 块返回 `ready=false`、`nextBlockInWindow=true`，已确认第 120 块则相反。失效记录的三个标志都为 false。`blocksUntilReady` 和 `blocksRemaining` 是相对已确认高度的非负距离。输入高度必须是 UInt32，逆序窗口或非法参数会抛错。该函数本地计算，不查链、不判断完整执行条件，也不改变版本或部署要求。

`remainingWindowBlocks` 表示窗口内尚未确认的候选区块数。记录有效时取 `blocksRemaining` 和含端点宽度 `endHeight - readyHeight + 1` 中的较小值，代际失效时返回零。假设窗口为 [100, 120]，已确认高度为 98，距截止还有 22 块，其中只有 21 块在窗口内。到第 119 块只剩一次机会，第 120 块确认后归零。使用原始端点和同一快照中的高度。SDK 仅增加返回字段，共识和三个状态标志保持不变。比较完整对象的调用方需要同步更新预期结构。

## 从助记词定位账户

可选方案 `neo-sa-origin/v1` 使用专用开户密钥。传入本地同步 ML-DSA-65 公钥派生函数，日常密钥使用带方案编号的公钥。开户签名由独立签名器完成。查找到身份只允许展示账户，仍须确认当前权限。

```js
const identity = sdk.deriveAccountIdentity(rootSeed, publicKeyFromSeed, 0)
const dailyKey = sdk.encodeTaggedPublicKey(schemeId, dailyPublicKey)
const plan = await sdk.prepareIdentityActivation(chain, identity.taggedPublicKey, dailyKey, expiryBlock)
const script = plan.buildScript(await dailySigner.sign(plan.rotationDigest))
```

日常密钥先签换钥摘要。确定脚本、签名人和费用后，开户密钥再签最终交易。上链确认后，按派生账户编号选择查找结果。示例对应编号 0。若后来又轮换过密钥，传入当前设备实际恢复的带编号公钥。

```js
const accounts = await sdk.findAccountIdentities(chain, rootSeed, publicKeyFromSeed)
const selected = accounts.find(item => item.account === 0)
if (!selected) throw new Error('Origin account 0 was not found')
const binding = await sdk.verifySpareDeviceRebinding(chain, {
  accountId: selected.accountId,
  expectedReceivingAddress: selected.receivingAddress,
  taggedPublicKey: dailyKey,
})
```

## 换钥与发现流程

退回单钥时，从同一快照读取当前后备钥哈希和控制代际。构建提案摘要和交易脚本都要传入 `thresholdM=0` 与 `members=[custodyKeyHash]`。目标是完整的 32 B 哈希，不能用 20 B 账户标识代替。确认待定记录中的目标。若要更换后备钥，先完成换钥，再重新读取状态并收集签名。

集成前请先阅读[打包指南](../sdk/js/PACKAGING.md)。

- `discoverAccount` 核对 `getversion`、`getblockhash(0)` 与 `getcontractstate`，再读取 `getProtocolInfo()`。原生 v1 返回 9 项，索引 6 至 8 依次为算法状态、存储价格和基础 CPU 单位。SDK 返回具名对象，从 `await chain.getProtocolInfo()` 读取 `schemeStatuses`、`storagePrice` 和 `baseCpuUnits`。实时报价用 `chain.quoteRegisterKeyFee`。若网关返回 `activationHeight = -1`，SDK 将抛错。发现失败时客户端应停止账户操作。
- **账户查询**。用 `chain.resolveAccountIdFromReceivingAddress` 查询 `0x11` 反向索引。`chain.getAccount(accountId)` 将原生 10 元组转换为具名对象，包括 `exists`、`custodyKeyHash`、`mode`、`pendingChange` 和 `sessionEpoch` 等字段。`chain.getKey(keyHash)` 返回前会用 SHA-256 复核密钥承诺。会话与恢复读取分别使用 `getSessionKey`、`getTxSessionKey` 和 `getRecovery`。验签使用 `verifyMessage` 或 `verifyByKeyHash`。
- **算法与权限**。`chain.getSchemeInfo(schemeId)` 返回具名描述符，不可见时返回 `null`。对于大于 7 的新编号，未提供可信分类时，`chain.schemes()` 中的算法族默认为 `Unknown`，并设置 `isPostQuantum = false`。每次 `chain.getAccountWithPqStatus(accountId)` 都刷新协议状态，结果中的 `pqStatus` 包含 `hybridCoAuth` 和五档 `pqSecurityLevel`。
- **原址换钥（`rotateDigest` + `rotateCustodyScript`）：** 本地计算 32 字节 `rotateDigest(...)`（`DsaAdmin` tag `0x01`），可传空 `oldAuth`（`Uint8Array(0)`）走 Witness-First 入口帧实时自证（复核非 `OracleResponse` 的 `Transaction` 入口主签），也可由当前模式权威（Mode 0 单钥 `0x00` 或 Mode 1 `0x02` 法定人数，经典 ECDSA 签名可通过 `normalizeLowSEcdsa` 规范化）签名，并与已登记 `Active` 候任密钥签名共同通过 `rotateCustodyScript(...)` 构造交易脚本，收款地址（`proxyAddress`）永久不变。
- **链下登录防重放钉定（`verifyOffchainLogin`）：** 默认强制传入 `expectedEpoch` 与 `expectedRosterGen`（并支持 `expectedNetworkMagic` 校验），未显式传入 `allowUnpinnedAuthority: true` 时拒绝无约束放行。
- **内置 M-of-N 门限与多见证总费用预算（`proposeThresholdDigest` / `proposeThresholdScript` / `applyThresholdScript` / `effectiveTimelockBlocks` / `estimateTransactionVerificationFee`）：** `proposeThresholdScript` 与 `setGuardiansScript` 会自动将成员 `keyHash` 按线序严格升序排列；使用 `effectiveTimelockBlocks(THRESHOLD_DELAY_BLOCKS, msPerBlock)`（`40,320` 15 s 基线下限 → `3 s` 主网 `201,600` 块）与 `estimateTransactionVerificationFee(...)` 核对全交易共享 `3,000,000,000` datoshi（30 GAS）上限后，在 `[readyHeight, endHeight]` 内无许可触发 `applyThresholdScript(accountId)`。

### 新算法首次出现时查几次

同一个 `discoverAccount` 实例内，`discoverScheme`、`hydrateActiveSchemes` 和读取密钥时的自动发现共用正在进行的同编号描述符查询。例如 10 把尚未识别的同算法公钥仍各自核对 `getKey`，并发发现期间只需一次 `getSchemeInfo`。不同网络连接与算法编号互不共享。失败或空结果不会保留，后续可重新查询。显式 `getSchemeInfo` 和 `getProtocolInfo` 始终请求实时数据。描述符仅供解析，不能代替目标高度的算法状态或本地验签器。升级 SDK 无需改动节点或备份。

## 后量子密钥加密与换钥备份

[加密密钥](../protocol/neps/nep-pq-keystore.md)与[公开身份备份](../protocol/neps/nep-smartaccount-client-interop.md)分开保存。加密和备份格式转换在本地完成，重绑要从可信节点读取当前权限。

| 字段 | 输入格式 |
| --- | --- |
| Keystore 的 `addressHint` | 原代理账户的 N3 Base58Check 地址 |
| Keystore 的 `meta.accountId` | 原始账户 ID，使用 `0x` 开头的 40 位小写十六进制展示格式 |
| 备份的 `accountId` 和 `receivingAddress` | 均接受 20 字节线序 `Uint8Array` 或 `0x` 展示哈希。N3 地址先用 `fromNeoAddress` 转换。 |
| 重绑的 `expectedReceivingAddress` | 接受 N3 地址、线序字节或展示哈希。传入已保存的地址，与链上代理地址比对。 |

以单钥模式下的 ML-DSA-65 日常密钥为例。示例按账户 0、索引 0 派生，使用原始账户 ID 和收款地址。`derive` 是钱包提供的同步 ML-DSA-65 公钥派生函数，输入 32 字节种子，输出 1,952 字节原始公钥。种子不写入 NEP-2。

```js
import * as sdk from '@r3e-network/neo-smart-account'

const rootSeed = sdk.mnemonicToRootSeed(mnemonic24Words)
let xi04, record
try {
  xi04 = sdk.derivePqSeedXi(rootSeed, 4, 0, 0)
  const publicKey = derive(xi04)
  record = await sdk.encryptPqKeystore({
    schemeId: 4,
    mode: 'seed',
    secretBytes: xi04,
    password: userPassphrase,
    params: sdk.ARGON2ID_PROFILES.mobile,
    addressHint: receivingN3Address,
    meta: {
      publicKey: sdk.toHex(publicKey),
      keyHash: sdk.toHex(sdk.keyHash(4, publicKey)),
      accountId: accountIdDisplayHex,
    },
  })
} finally {
  xi04?.fill(0)
  rootSeed.fill(0)
}
```

解密结果包含 `mode`、`schemeId` 和 `secretBytes` 等字段。用解密后的种子重新派生公钥，再核对链上权限。下面的单钥备份使用节点当前返回的代际及密钥承诺。门限成员不能作为单钥控制者写入。

```js
const unlocked = await sdk.decryptPqKeystore(record, userPassphrase)
let candidatePublicKey
try {
  if (unlocked.mode !== 'seed' || unlocked.schemeId !== 4) throw new Error('Expected ML-DSA-65 seed')
  candidatePublicKey = derive(unlocked.secretBytes)
} finally {
  unlocked.secretBytes?.fill(0)
}

const current = await sdk.verifySpareDeviceRebinding(chain, {
  accountId: accountIdDisplayHex,
  expectedReceivingAddress: receivingN3Address,
  candidateSchemeId: 4,
  candidatePublicKey,
})
if (current.role !== 'single-custody') throw new Error('Expected single-key custody')
const identityBackup = sdk.createPostRotationBackupRecord({
  accountId: accountIdDisplayHex,
  receivingAddress: sdk.fromNeoAddress(receivingN3Address),
  schemeId: current.candidateSchemeId,
  keyHash: current.candidateKeyHash,
  networkMagic: chain.networkMagic,
  epoch: current.epoch,
})
```

保存加密后的 `record` 和公开的 `identityBackup`。后者的 `accountId` 与 `receivingAddress` 是 `0x` 展示哈希，`accountIdWireHex` 与 `custodyKeyHash` 是无前缀的线序十六进制文本，`epoch` 是十进制字符串。恢复时按上文的批量读取示例核对当前权限，不能把旧代际当作当前值。
