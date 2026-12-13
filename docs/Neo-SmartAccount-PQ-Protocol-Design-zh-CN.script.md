# Neo N3 智能账户与后量子签名

## 1　Neo N3 智能账户与后量子签名

跨算法保留同一个收款地址

从收款人最关心的问题开始。持有人更换了签名算法，付款人手中的原地址还能否使用？接下来用一份公开交易样本回答。

依据　protocol/NEO_SmartAccount_Protocol.md §1、§4，封面图取自 frontend/public/protocol-links.jpg。

## 2　四笔交易共用一个收款地址

公开互操作样本记录了一个账户从 ML-DSA-65 换到传统 ECDSA 的全过程

这里展示的是可复算的序列化样本，并非主网交易或迁移建议。四笔交易末尾带有完全相同的验证脚本。按地址版本 53 编码脚本哈希，可复算出页上的地址。换钥后，付款人仍向原地址转账，账户当前主授权不再具备后量子保护。

依据　tests/fixtures/sa-registered-key.json，protocol/NEO_SmartAccount_Protocol.md §1.1、§4.1。

## 3　开户标识固定，签名权可以更新

以单钥开户为例，初始公钥参与计算账户标识，后续换钥只更新链上授权记录

单钥路径先对一字节算法编号与公钥的拼接取 SHA-256，再取前 20 字节作为非零 accountId。对固定验证脚本做 Hash160 得到收款脚本哈希。门限直接开户使用有序名单承诺生成标识。传统 N3 单签和多签仍沿用原有脚本。

依据　protocol/NEO_SmartAccount_Protocol.md §1.1、§4.1、§4.2。

## 4　60 B 验证脚本中，只有账户标识因户而异

偏移从 0 开始。图中每段的宽度与字节数成正比，底部列出固定指令

验证脚本先压入账户标识，然后把它和调用脚本留下的证明打包为两个参数。PUSH5 选择只读调用。识别器要检查总长和所有固定字节。账户标识占偏移 2 至 21，原生服务哈希占偏移 35 至 54。

依据　protocol/neps/nep-smartaccount-verification-script.md，tests/fixtures/sa-registered-key.json。

## 5　三种授权方式共用一份算法注册表

节点从链上读取当前授权记录，按证明类型确定哪些密钥可以签这笔交易

箭头展示已开户账户的验证顺序。单钥使用当前托管密钥，门限按位图选中成员，会话先检查约束。三条路径都要核对登记公钥、签名长度和算法状态。首次开户尚无控制记录，使用开户证明。换钥和恢复在应用执行阶段更新记录。

依据　protocol/NEO_SmartAccount_Protocol.md §2、§4.1、§4.2、§5.2。

## 6　ML-DSA-65 公钥只在开户证明中提交一次

以同一密钥的单钥支付为例，后续证明比开户证明少 1,953 B

0x01 是单钥开户标签，紧随其后的 0x04 是 ML-DSA-65 的算法编号。后续 0x00 单钥支付只携带签名，节点依据账户记录找到登记行。此处字节数只衡量证明，不含推送头、验证脚本及交易其他字段。

依据　protocol/NEO_SmartAccount_Protocol.md §2、§4.2，protocol/neps/nep-smartaccount-verification-script.md。

## 7　同一份验证脚本，见证长度随算法变化

比较已开户后的单钥付款。两种算法都使用 60 B 验证脚本

ML-DSA-65 的 3,310 字节证明使用三字节推送头。序列化见证还包含调用脚本和验证脚本各自的长度前缀。ECDSA 的 65 字节证明用两字节推送头。整笔交易另含签名者、应用脚本等字段。

依据　protocol/neps/nep-smartaccount-verification-script.md 的见证示例，protocol/NEO_SmartAccount_Protocol.md §2、§6。

## 8　验证通过后，应用执行才会写入开户记录

一笔交易可以先开立后量子账户，再调用代币合约完成转账

Verification 只读核对候选高度、开户标识和签名。Application 执行 bootstrapAccount 后再执行后续调用。对返回布尔值的 NEP-17 转账使用 ASSERT，把 false 转成 FAULT。应用写入在失败时回滚，入块费用仍可能发生。

依据　protocol/NEO_SmartAccount_Protocol.md §4.2、§4.6，protocol/neps/nep-smartaccount.md。

## 9　用户可以零 GAS 开户，由同一赞助人逐笔付费

示例把费用、开户权限和代币来源分开。每个新账户各用一笔交易

三方在签名前固定交易脚本、两项费用和有效高度。第一个签名者使用 None，只承担费用，不能凭此授权转出 Token。新代理以 0x01 证明控制初始密钥，持币地址另行授权转账。赞助者、用户和出资方可以使用不同算法，但要确认同一交易哈希。

依据　protocol/NEO_SmartAccount_Protocol.md §4.6 REQ-SA-TX-002，protocol/neps/nep-smartaccount-client-interop.md §4.2。

## 10　换钥需要原授权同意，也需要新密钥接受

样本中，原账户用 ML-DSA-65 授权换钥，新密钥用 secp256r1 签署接受证明

当前授权可以通过直接见证或符合规范的管理证明给出。新密钥先登记，并对绑定目标算法、密钥哈希和有效高度的管理摘要签名。换钥在门限模式下只更新托管目标，不替换生效的门限名单。

依据　protocol/NEO_SmartAccount_Protocol.md §4.3、§4.5，tests/fixtures/sa-registered-key.json。

## 11　同一密钥签署不同操作时，摘要包含哪些字段？

四个签名域共用 61 B 上下文。标签、代次和末尾负载使每个签名都有明确用途

域标签之后依次写入版本 1 B、网络号 4 B、原生合约哈希 20 B、账户标识 20 B 和两个 8 B 计数器。网络号采用小端，计数器采用大端。表中的长度指 SHA-256 计算前的输入长度。

依据　protocol/NEO_SmartAccount_Protocol.md §4.3，protocol/vectors.json 的 signingDomains。

## 12　算法进入退役期后，已有账户怎样迁移？

算法注册表依据候选高度判定可用性。钱包应在旧密钥仍可用时完成迁移

协议把已引入、已激活、退役中和已退役区分开。默认启用 01、02 和 04，其他编号保留。不能只依据编号判断当前网络是否接受一种算法。换钥要求新密钥使用 Active 算法。

依据　protocol/NEO_SmartAccount_Protocol.md §2，protocol/neps/nep-pq-native-witness.md。

## 13　同一地址可以改为多人共同控制

规则推演。单钥账户改为三人中任意两人签名，原收款地址不变

门限支付的 0x02 后接两字节小端位图，再按名单索引升序拼接恰好 M 个签名。若从创建时就要求门限，可用 0x04 直接开户并提交全部成员的算法编号与公钥。回到单钥时的目标必须是当前托管哈希，不能使用空名单。

依据　protocol/NEO_SmartAccount_Protocol.md §4.2、§4.5、§6，protocol/neps/nep-smartaccount.md。

## 14　怎样判断一组门限密钥是否提供后量子保护？

两组账户都要求三人中有两人签名。决定性条件是传统密钥能否独立达到门限

把传统密钥和退役中密钥都计入非 Active 后量子成员。可用名单确定后，非 Active 后量子成员数必须小于门限 M，才能保证每个达标组合至少包含一把 Active 后量子密钥。守护人名单也须单独符合该条件。

依据　protocol/neps/nep-smartaccount-client-interop.md 的 PQ quorum 和 Session scope 条款。

## 15　会话可以委托操作，但仍需独立签名

规则推演。持有人保留后量子主密钥，为应用登记一把限时、限费的会话密钥

调用证明以 0x03 开头，包含会话密钥哈希和签名。节点还需核对 epoch、rosterGen 和 sessionEpoch。会话使用的算法可与主密钥不同。传统会话不能获得“所有密钥均为后量子”的结论。

依据　protocol/NEO_SmartAccount_Protocol.md §4.2、§4.5、§8，protocol/neps/nep-smartaccount-client-interop.md。

## 16　守护人恢复也必须保留后量子授权要求

规则推演。若传统守护人单独就能完成恢复，主密钥使用 ML-DSA-65 仍不足以证明整体保护

守护人按 DsaGuardian 发起请求，绑定已登记的新密钥。等待期间可按协议取消。到达执行窗口后，任何人均可提交完成请求，但节点会复核请求代次、目标密钥及算法状态。执行后回到单钥并使旧会话失效。

依据　protocol/NEO_SmartAccount_Protocol.md §4.3、§4.5、§6，protocol/neps/nep-smartaccount-client-interop.md。

## 17　钱包恢复要同时找回身份和当前权限

保存原账户标识与地址。换设备后先查链上记录，再决定哪些操作可以签名

原始公钥或种子只能帮助重建起点。用 neo-sa-origin/v1 分离开户标识和日常密钥时，尤其需要确认当前权限。钱包文件携带可恢复的公开身份信息，私密材料保留在对应密钥库或设备中。

依据　protocol/neps/nep-pq-key-derivation.md、nep-pq-keystore.md、nep-pq-wallet.md、nep-pq-hardware-signer.md 和 nep-smartaccount-client-interop.md。

## 18　网络启用算法后，还要确认账户服务已经部署

以下示例假设网络已启用 SmartAccount，且服务在激活高度 H 首次部署

算法注册表从 HF_PostQuantum 可用。账户服务的启用高度不能早于注册表。验证既看候选高度，也查已提交父状态。若服务已经在创世块部署，应当按第一个交易块的父状态判断。

依据　protocol/NEO_SmartAccount_Protocol.md §3、§7，contracts/native/Runtime/ProtocolSettings.cs 和 contracts/native/Runtime/Helper.cs。

## 19　上线前还需要哪些证据？

草案已完成本地集成与模型核对，公开核心的原生构建仍待复现

原生集成副本使用尚未完全发布的配套核心输入。公开 CI 固定版本目前缺少 UOV 构建目标和部分接口。Coq 结果是模型层结论，CIL 只对照三个算术方法，不能据此声称全部原生实现通过形式化验证。

依据　docs/engineering/IMPLEMENTATION-CONFORMANCE.zh-CN.md、docs/SA-NATIVE-OPEN-BOUNDARIES.json、docs/SA-FORMAL-VERIFICATION.zh-CN.md。

## 20　回到最初的收款地址

换钥前后的四笔交易，验证脚本和收款地址完全一致

最后回到第 2 页。付款人继续使用原来的收款地址。账户持有人需要关注现在哪些密钥能付款、哪些人能恢复，以及哪些应用仍获委托。样本从后量子单钥切换至传统单钥，清楚显示地址延续与签名保护是两个不同的判断。

依据　tests/fixtures/sa-registered-key.json，protocol/NEO_SmartAccount_Protocol.md §1、§4、§7。
