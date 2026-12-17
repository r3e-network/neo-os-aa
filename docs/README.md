# Neo N3 的后量子时代账户系统

*Neo N3 Accounts in the Post-Quantum Era*

[完整中文目录](INDEX.zh-CN.md) · [Full English index](INDEX.md)

**技术动画**　[两把钥匙，一个地址 · 05:12](video/Neo-N3-Inside-zh-CN.mp4)　[11 章导览](video/README.md)　[中文字幕](video/Neo-N3-Inside-zh-CN.srt)　[制作工程](video/Neo-N3-Inside-zh-CN.sources.zip)

**剧情短版**　[两把钥匙，一个地址 · 02:00](video/Neo-N3-Story-zh-CN.mp4)　[字幕](video/Neo-N3-Story-zh-CN.srt)　[Blender 与制作工程](video/Neo-N3-Story-zh-CN.sources.zip)

**技术长版**　[一张收款码的十年 · 05:25](video/Neo-N3-Accounts-zh-CN.mp4)　[字幕](video/Neo-N3-Accounts-zh-CN.srt)　[章节、实测依据与制作文件](video/README.md)

**Watch in Mandarin**　[The technical film](video/Neo-N3-Inside-zh-CN.mp4) traces address construction, a signature check and block validation across 11 chapters. [Two keys, one address](video/Neo-N3-Story-zh-CN.mp4) takes you from a bookshop payment to a sponsored ticket claim in two minutes. [Ten years with a payment code](video/Neo-N3-Accounts-zh-CN.mp4) follows a bookshop through key rotation, post-quantum signatures and sponsored ticket claims.

**Paymaster 通用代付**　已有地址可直接参加代付活动。运营指南第 5 页讲解按地址限次，第 6 页另举开户与迁入的例子。联合技术白皮书第 8–10 页解释节点如何核对签名、执行结果和费用，演示第 8–12 页对照三次四节点试验。参阅[中文方案](engineering/SMARTACCOUNT-PAYMASTER-DESIGN.zh-CN.md)、[条件清单](engineering/PAYMASTER-CONDITIONS.zh-CN.md)和[四节点实测](engineering/PAYMASTER-VERIFICATION.zh-CN.md)。

**Paymaster** can sponsor an existing address. Page 5 of the operations guide explains the limit per address. Page 6 covers a separate opening and migration. Pages 8–10 of the joint whitepaper explain how validators check signatures, execution and fees. Slides 8–12 compare three four-validator trials. See the [draft](../protocol/neps/nep-smartaccount-paymaster.md), [sponsorship rules](engineering/PAYMASTER-SCOPES.md) and [four-validator tests](../tests/localchain/PAYMASTER.md).

## 联合资料 / Joint publications

运营和客服可从指南第 7 页的“没到账”开始排查。技术团队可从白皮书第 4 页的 60 字节验证脚本开始阅读。两种语言的页码一致。

For a missing transfer, start on page 7 of the operations guide. For the 60-byte verification script, see page 4 of the technical whitepaper. Page numbers match across languages.

| 读者 / Audience | PDF | PowerPoint | 逐页讲稿 / Speaker notes |
| --- | --- | --- | --- |
| 运营、客服与财务 | [运营指南](Neo-SmartAccount-PQ-Operations-zh-CN.pdf) | [培训演示](Neo-SmartAccount-PQ-Operations-zh-CN.pptx) | [中文讲稿](Neo-SmartAccount-PQ-Operations-zh-CN.script.md) |
| Operations, support and finance | [Operations guide](Neo-SmartAccount-PQ-Operations-en-US.pdf) | [Training slides](Neo-SmartAccount-PQ-Operations-en-US.pptx) | [English script](Neo-SmartAccount-PQ-Operations-en-US.script.md) |
| 钱包与协议开发 | [技术白皮书](Neo-SmartAccount-PQ-Whitepaper-zh-CN.pdf) | [协议演示](Neo-SmartAccount-PQ-Protocol-Design-zh-CN.pptx) | [中文讲稿](Neo-SmartAccount-PQ-Protocol-Design-zh-CN.script.md) |
| Wallet and protocol teams | [Technical whitepaper](Neo-SmartAccount-PQ-Whitepaper-en-US.pdf) | [Protocol slides](Neo-SmartAccount-PQ-Protocol-Design-en-US.pptx) | [English script](Neo-SmartAccount-PQ-Protocol-Design-en-US.script.md) |

## 独立协议资料 / Publications by protocol

| 协议 / Protocol | PDF | PowerPoint | 逐页讲稿 / Speaker notes |
| --- | --- | --- | --- |
| SmartAccount 中文 | [白皮书](Neo-SmartAccount-Whitepaper-zh-CN.pdf) | [协议演示](Neo-SmartAccount-Protocol-Design-zh-CN.pptx) | [中文讲稿](Neo-SmartAccount-Protocol-Design-zh-CN.script.md) |
| SmartAccount English | [Whitepaper](Neo-SmartAccount-Whitepaper-en-US.pdf) | [Protocol slides](Neo-SmartAccount-Protocol-Design-en-US.pptx) | [English script](Neo-SmartAccount-Protocol-Design-en-US.script.md) |
| 后量子签名 | [白皮书](Neo-Post-Quantum-Whitepaper-zh-CN.pdf) | [协议演示](Neo-Post-Quantum-Protocol-Design-zh-CN.pptx) | [中文讲稿](Neo-Post-Quantum-Protocol-Design-zh-CN.script.md) |
| Post-quantum signatures | [Whitepaper](Neo-Post-Quantum-Whitepaper-en-US.pdf) | [Protocol slides](Neo-Post-Quantum-Protocol-Design-en-US.pptx) | [English script](Neo-Post-Quantum-Protocol-Design-en-US.script.md) |

## 联合资料源文件与恢复 / Rebuilding the joint publications

所有 PPTX 均可直接编辑。[联合资料源文件包](Neo-SmartAccount-PQ-Sources.zip)仅用于恢复第一张表中的 12 份资料。请解压到空目录，按包内 `README.md` 安装字体和运行环境，再生成文件。独立协议资料请按[中文目录中的构建说明](INDEX.zh-CN.md#两套独立协议的白皮书与演示)分别生成。

All presentations are editable. The [joint publication source archive](Neo-SmartAccount-PQ-Sources.zip) rebuilds only the 12 files in the first table. Extract it to an empty folder and follow its README to set up the fonts and runtime. For the separate protocol editions, see the [build instructions](INDEX.md#whitepapers-and-presentations-by-protocol).

源文件包保留排版脚本、封面原图、协议参数、示例数据与测试，并附有各次试验的独立回执和下列参考材料。重新发布时请同步更新源文件包。

The archive includes the build scripts, cover art, protocol parameters, example data, tests and separate receipts for each trial. Refresh the archive when publishing a new edition.

| 复核内容 / Review topic | 参考材料 / References |
| --- | --- |
| 应用代付 / Application calls | [适用范围 / Scope](engineering/PAYMASTER-SCOPES.md) · [按地址计次 / Per-address accounting](engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json) |
| 开户与迁入 / Opening and migration | [可选迁入 / Optional migration](engineering/NEO-EXPRESS-PAYMASTER.json) · [定向迁入 / Targeted migration](engineering/NEO-EXPRESS-PAYMASTER-TARGETED.json) |
| 代付规则 / Sponsorship rules | [逐笔签名的开户实例 / Per-transaction sponsorship](engineering/SPONSORED-PQ-OPENING.zh-CN.md) · [预授权代付模型 / Preauthorized sponsorship model](../formal/research/fee_sponsorship.md) |
| 四节点实测 / Four-node trial | [节点配置 / Node setup](engineering/PAYMASTER-NODE.md) · [测试脚本 / Test script](../tests/localchain/neo-express-paymaster.active.cjs) |
| 候选区块验证 / Candidate block validation | [验证逻辑 / Validation logic](../contracts/native/Runtime/PaymasterCandidate.cs) · [共识插件补丁 / Consensus plugin patch](../contracts/native/Runtime/DBFTPlugin.patch) |
