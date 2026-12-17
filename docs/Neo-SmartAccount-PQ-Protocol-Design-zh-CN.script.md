# Neo N3 的后量子时代账户系统　逐页讲稿

按演示顺序列出讲述要点和核对资料。小林是示例持有人。第 8 页的定向迁入、第 9 至 10 页的应用代付、第 11 至 12 页的首次迁入来自三条独立的四节点私链。跨算法换钥另用互操作样本。

## 1　Neo N3 的后量子时代账户系统

Notes

请想象换一部手机时，还得通知所有人换收款地址。我们从一次本地链上的迁入实验出发，看看哪些信息应该跟着密钥变化，哪些应该一直保留。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §1、§4。封面为账户标识和签名授权的概念插图。

## 2　小林有 1 GAS，想把它全部转入新账户

Notes

小林是贯穿全篇的示例持有人。她要把旧账户里仅有的 1 GAS 全部迁出，因此需要另一方承担交易费。

先区分两种变化。传统单签的公钥写在脚本里。新账户把签名权放进链上记录，之后才有可能原址换钥。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §1.1、§4.1、§4.6。

依据　docs/engineering/NEO-EXPRESS-PAYMASTER.json，来源账户的初始余额。

## 3　一个地址如何支持不同的签名方式

Notes

先沿上方读到链上记录。未开户时，节点用开户证明核对初始公钥承诺。开户后，节点按当前主授权或会话规则选择签名人。

后量子签名和门限描述不同属性。门限决定需要谁同意，每一名签名人用自己的算法签署。恢复更新主授权，不构成第四种日常支付路径。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §2、§4.1 至 §4.5。

依据　protocol/neps/nep-pq-native-witness.md，算法注册表。

## 4　开户时，钱包先算出收款地址

Notes

公钥本身不能说明采用了哪种算法。钱包把一个字节的算法编号放在公钥前面求哈希。用户只需保存完整身份资料，无须背下编号。

此处使用独立互操作样本。开户标识与收款脚本哈希都是 20 字节，却承担不同职责。直接以门限开户时，账户标识改由初始门限及有序成员名单确定。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §1.1、§4.2。

依据　tests/fixtures/sa-registered-key.json，accountId 和 receivingAddress。

## 5　60 B 验证脚本里，只有账户标识因户而异

Notes

从左向右按字节读图，偏移从 0 开始。两个 0C 14 分别表示压入后续 20 字节。中段的 PUSH2 和 PACK 把调用脚本留下的证明与账户标识组成参数数组。

15 是 PUSH5，对应只读调用标志。0C 06 后面是六个 ASCII 字节。结尾的 41 是 SYSCALL，其余四字节选择 System.Contract.Call。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §4.1。

依据　protocol/neps/nep-smartaccount-verification-script.md，脚本模板。

## 6　第一次签名前，钱包需要确认什么？

Notes

先确认目标网络、创世块和受信任的合约清单。HF_Iara 在高度 H 同时启用签名注册表、SmartAccount 和 Paymaster。若当块首次部署，最早 H+1 可开户或批准计划，H+2 可用已确认的计划。

候选高度必须达到启用高度，且父状态中的服务版本和接口必须匹配。若激活块才安装服务，通常从下一块起可开户。签名前保存初始身份和加密密钥，换钥后保留原 accountId。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §7。

依据　protocol/neps/nep-smartaccount-client-interop.md，协议发现与身份备份。

## 7　公钥只在开户时提交一次

Notes

这里只比较同一把密钥的单钥证明。换钥或新增成员时，仍需登记相应的新公钥。

开户证明有两个单字节字段，分别是证明标签 01 和算法编号 04。日常证明保留一个模式标签 00。最小推入还各需 3 B，调用脚本分别为 5,266 B 和 3,313 B。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §2、§4.2。

依据　protocol/neps/nep-pq-native-witness.md，ML-DSA-65 编码。

## 8　迁入 1 GAS，三方分别同意什么？

Notes

小林用旧账户授权转出资产，再用新账户的后量子密钥证明开户身份。两份签名绑定同一笔交易。交易版本为 0，没有额外属性，三个位置的签名者各不相同。

开户支持可用的 03、04、08、09 单钥，还须通过大小和费用检查。计划可只支持开户，也可允许或要求同时迁入。0x01 允许省略转账。0xC2 则必须从指定来源向名单内的新代理转账。名单按代理脚本哈希判断，成功开户按账户标识记一次。

另一条四节点链在第 9 块安装 0xC2 计划。173 B 条款包含 113 B 的代币与金额范围等字段、20 B 来源及两个 20 B 新代理地址。GAS 金额范围为 1 至 2，含端点。名单外地址、其他来源和只开户的申请均被拒绝。第 10、11 块两位用户各迁入 1 GAS，赞助人共付 12 GAS。

Sources

依据　protocol/neps/nep-smartaccount-paymaster.md，Opening and migration 与 Transaction and witness。

依据　docs/engineering/NEO-EXPRESS-PAYMASTER-TARGETED.json，targeted.terms 和五次申请。

依据　protocol/NEO_SmartAccount_Protocol.md §4.6。

## 9　已有账户如何申请 Paymaster 代付？

Notes

参与者直接用已有账户签署领取交易，无须先开户、搬入资产或持有 GAS。位置 0 仍是赞助人的费用见证，位置 1 由用户以 CalledByEntry 签名。传统单签、多签和已登记的 SmartAccount 主钥或门限均可使用。会话密钥不适用。

每位赞助人同时至多有一份计划。节点须在父块状态中确认服务已部署、计划已生效。签署 setFeePlan 时不锁定 GAS。应用计划在 29 B 公共头后绑定目标脚本哈希、部署编号 deploymentId、更新计数 updateCounter、每地址上限 perUser、方法和固定参数。创建计划、读取父块和实际执行前均核验版本与接口。合约升级须重签计划。

本例的 claim(Hash160, ByteArray) 取用户脚本哈希和活动参数。公开计划指定 07 00，条款共 68 B。名单计划改用 07 01，追加两个地址后为 108 B。名单容纳 1 至 64 个脚本哈希，按线序字节严格递增。用户签署的脚本包含计划标识。更换计划或改为自付须重新征得同意。

费用见证的调用脚本为 0C 01 05，连同两处长度和 60 B 代理脚本共 65 B。只开户时，70 B 开户前缀加 35 B 计划承诺构成 105 B 脚本。应用脚本直接从计划承诺开始，没有开户前缀。

Sources

依据　protocol/neps/nep-smartaccount-paymaster.md，Application action、Application script 和 Fee plans。

依据　docs/engineering/PAYMASTER-SCOPES.md，Encoding and integration。

依据　docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json，application.plans。

## 10　A 达到上限，B 还能用最后一个名额吗？

Notes

这条独立的 Neo Express 私链使用已有的传统单签地址。第 15 块安装公开计划，合约在试执行中写入后返回 false，试写丢弃。第 16 块换成名单计划，C 不在名单内，A 的一次申请使用了其他活动的参数，两笔都被拒绝。表格从此后的四次申请开始。

A 在第 17、18 块各成功一次，第三次超限。B 在第 19 块成功。赞助人余额从 52.57859234 降至 34.57859234 GAS，三笔费用合计 18 GAS，建计划的费用另计。hasUsedFeePlan 在首次成功后就返回真。地址次数不代表自然人人数。

应用以 0x0B 调用，必须返回布尔真并通过 ASSERT。整数 1 不合格。执行期间禁止跨合约调用、CALLT、Runtime.LoadScript、回调和重入。合约内部函数仍可使用。原生 VM 测试另行核对这些执行限制。

提议人和验证人在父状态的隔离快照中按原顺序试执行完整候选块。每笔代付都必须 HALT。开户还要匹配 AccountCreated，迁入还要验证转账返回布尔真、ASSERT 和匹配的 Transfer。任何一笔代付失败都使整个提案无效。提议人从父状态重建并重验，确认后仅结算一次。普通 v1 交易若以 FAULT 入块仍扣费。

Sources

依据　docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json，observations 与第 15 至 19 块。

依据　tests/localchain/PaymasterClaimProbe.cs，Claim。

依据　protocol/neps/nep-smartaccount-paymaster.md，Admission and settlement。

依据　docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md，应用代付与定向迁入。

## 11　小林改签 1 GAS 后，赞助方才付费

Notes

现在回到小林的例子。这条私链与上一页的应用测试分开运行。第 7 块建立允许自选迁入的 0x01 计划，预算 18 GAS，最多两笔。第一行是另一位用户开户后的起点，仍有 12 GAS 预算和一个名额。小林在第二行申请转入 2 GAS，四个节点均拒绝，查不到新账户、公钥或应用日志。

第 9 块，用户重签 1 GAS 的迁入交易并成功开户。赞助方余额下降 6 GAS。计划仍剩 6 GAS，名额已用完。

Sources

依据　docs/engineering/NEO-EXPRESS-PAYMASTER.json，observations 中的 opening、insufficient-source 和 retry。

依据　docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md，历史四节点实测。

## 12　两笔迁入都能单独成功，能一起入块吗？

Notes

这是同一测试链稍后的新计划，与小林的开户分开。两笔申请同时进入同一个内存池，单笔模拟无法发现来源余额会在同块内耗尽。

第 18 块的提议节点从父状态重新构建区块。入块顺序没有保证，另一轮测试先收录 2 GAS，也只扣了一次费用。

Sources

依据　docs/engineering/NEO-EXPRESS-PAYMASTER.json，rebuild 和第 18 块共识回执。

依据　protocol/neps/nep-smartaccount-paymaster.md，Admission and settlement。

## 13　迁入后，小林直接用新账户付款

Notes

小林无须在后量子账户和智能账户之间切换。她要支付的仍是一笔普通交易。此处以本人付费、单钥授权的 NEP-17 转账为例。

代理地址是签名人，也是 transfer 的转出方。验证阶段先核验交易见证。应用执行时，代币合约通过 CheckWitness 检查调用是否在作用域内。

若余额不足以同时支付 GAS 转账金额和两项费用，钱包应明确显示缺口。开户计划不会自动为下一笔付款买单。已有账户可以另行签署符合应用计划的调用，钱包不能未经同意改成用户自付。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §4.2、§4.6。

依据　protocol/neps/nep-smartaccount-client-interop.md，交易准备与费用展示。

依据　protocol/neps/nep-smartaccount-paymaster.md，Admission and settlement。

## 14　登录时签的消息，能用来转账吗？

Notes

四类数据使用独立的域标签。交易和登录都绑定 epoch 和 rosterGen，发起恢复则改用 epoch 和 guardianGen。前像是送入哈希函数的完整字节串。

应用登录时应给出一次性挑战并限制有效期。verifyMessage 只认当前单钥或门限权限，不接受会话证明。应用验证登录消息的签名，不能拿该签名去授权转账。

管理操作既可使用独立的 DsaAdmin 授权，也可在协议允许时用满足条件的交易见证。新钥的接管承诺有独立要求。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §4.3、§5.1。

依据　protocol/neps/nep-smartaccount-client-interop.md，消息签名和登录验证。

## 15　小林换了签名设备，付款人还用原地址

Notes

用一条独立的 Neo Express 测试链观察小林换钥时会发生什么。这次钱包已有足够 GAS。第 19 块完成开户和付款，第 20 块更新授权，第 21 块换用新钥付款。

rotateCustody 需要当前权限同意，也需要已登记且状态为 Active 的目标密钥签署接管承诺。成功时 epoch 从 1 升至 2，原会话失效，待处理的门限提案和恢复请求同时清除。

三笔交易都执行成功。此处只演示同一算法内更换密钥。下一页用另一组编码样本说明换算法。

Sources

依据　docs/engineering/NEO-EXPRESS-PQ-ROTATION.json，results 中的 height、epoch 和 custodyKeyHash。

依据　protocol/NEO_SmartAccount_Protocol.md §4.5、§5.1。

## 16　连签名算法一起换，地址还会相同吗？

Notes

把四份样本解码后，各自取出最后 60 B 的验证脚本。字节完全相同，重新计算得到第 4 页所示的 NXqu 开头的地址。这里没有引用前一页四节点的区块高度。

换钥交易由旧的 ML-DSA-65 权限批准，目标 secp256r1 密钥另签接受证明。最后一笔采用经典算法。此例用于互操作验证，不代表推荐降低保护等级。

Sources

依据　tests/fixtures/sa-registered-key.json，opening、payment、rotation、rotatedPayment。

依据　protocol/NEO_SmartAccount_Protocol.md §1、§4.2、§5.1。

## 17　如果签名算法也要退役，何时换钥？

Notes

Iara 启用 01 和 02 两种 ECDSA 曲线、03 UOV-Is-pkc、04 ML-DSA-65、08 SQIsign-I-p324-3 与 09 Falcon-padded-1024。新开户首选 09，小林的实例使用 04。05、06、07 保留。

退役过渡期允许既有主密钥继续使用。它给持有人迁移时间，不具备紧急冻结的效果。彻底停止支持需要后续协调升级。

注册表状态码与算法编号是两个独立字段。只要某种算法本身失去可信性，就要分别检查主密钥、门限、守护人和会话。仅重新生成相同算法的一把密钥无法消除这种依赖。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §2、§7。

依据　protocol/neps/nep-pq-native-witness.md，算法状态。

## 18　三个人管钱，任意两人同意就能付款

Notes

这里回到小林的账户，按三选二规则比较两种名单。每行的三把密钥均可用。只要两把经典密钥就能凑齐门限，这笔付款便可以完全不依赖后量子签名。

现有账户先 proposeThreshold，等待后在执行窗口内 applyThreshold。生效前继续使用原权限。门限证明 0x02 用位图选择恰好两位成员，按名单索引递增排列签名。也可在开户时用 0x04 直接建立门限。

处于门限模式时，后备密钥不能独自付款。退回单钥要明确指定 M=0、N=1 和当前 custodyKeyHash。提案和应用时都要匹配已登记的 Active 或 Retiring 后备钥。更换目标须先完成原法定人数授权的换钥，再按新代际提案。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §4.2、§4.5、§6、§7。

依据　protocol/neps/nep-smartaccount-client-interop.md，后量子门限评估。

## 19　订阅服务每月能从账户扣多少钱？

Notes

会话密钥发起交易时提交 0x03 证明。节点检查签名、当前权限版本、有效高度、调用范围和费用。持有人可单独撤销，也可用 revokeAllSessions 一次撤销全部会话。

DirectContract 只对指定合约放行。若要按商户、周期和金额记账，可选 CalledByGuard 模式，让每条允许规则都限定由指定守卫直接调用。

这里假设订阅合约按月收费。PolicyGuard 读取 getTxSessionKey，按该会话确认收款人和本月剩余额度，再调用代币合约。周期和限额属于守卫的业务规则。这里的 0x03 是会话证明标签。Paymaster 的 0x03 是应用计划模式，不能拿会话证明去申请这种代付。守卫还要调用代币合约，超出单一应用调用的范围。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §4.2、§5.1、§8。

依据　protocol/neps/nep-smartaccount-client-interop.md，会话范围和外部策略。

依据　protocol/neps/nep-smartaccount-paymaster.md，Transaction and witness。

## 20　丢了设备，凑不齐两份签名怎么办？

Notes

例子采用 3 秒区块的参数。等待期和执行窗口是两个独立配置，均为 201,600 块，按高度计算。若采用 15 秒基准则各为 40,320 块。不要只按手机日历判断。

两名守护人用 DsaGuardian 绑定恢复目标。发起后原权限暂时保留，现有账户权限仍可否决。到达起始高度没有自动切换。

任何人可在包含两个端点的窗口内提交 finalizeRecovery。节点复核请求、授权版本、守护人以及目标密钥的 Active 状态。成功后恢复为单钥，清除原门限及其待定提案，旧会话失效，守护人仍在。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §4.5、§5.1、§6。

依据　protocol/profile.json，恢复延迟与执行窗口。

## 21　换到新手机，钱包怎样认出原来的账户？

Notes

地址的长期身份与签名设备可以分别备份。钱包保留原始 accountId、收款地址、网络及原生合约信息，不能只用换钥后的公钥生成另一个地址。

NEP-6 扩展用 extra.pqKeystore 存放加密密钥记录，账户 key 为 null。后量子种子不写入 NEP-2。钱包在本地解密或连接独立签名器，再匹配当前授权。

如果身份可恢复但签名器不可用，钱包必须保持只读。原助记词未必能恢复独立设备上的密钥。登录前按链上最新权限核验一次性挑战。

Sources

依据　protocol/neps/nep-smartaccount-client-interop.md，身份备份与在线登录。

依据　protocol/neps/nep-pq-wallet.md 及 protocol/neps/nep-pq-keystore.md。

## 22　以后再换签名算法，资产还要搬吗？

Notes

答案有一个前提。持有人把资产从传统账户迁入新账户之后，更新签名权就不用再次转移资产。账户地址能够延续，安全属性取决于实际生效的算法和权限。

四节点记录来自本机的 Neo Express 测试网络，设备更换和守护人恢复是规则示例。这些历史回执不代表 Iara 已在主网生效。白皮书末页列出八份基础草案和独立的代付草案，供工程评审。

Sources

依据　protocol/NEO_SmartAccount_Protocol.md §7、§9。

依据　docs/engineering/NEO-EXPRESS-PAYMASTER.json。

依据　docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json。

依据　docs/engineering/NEO-EXPRESS-PAYMASTER-TARGETED.json。

依据　docs/engineering/NEO-EXPRESS-PQ-ROTATION.json。

依据　tests/fixtures/sa-registered-key.json。

依据　protocol/neps/README.md，提案清单。
