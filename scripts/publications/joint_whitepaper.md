# 《Neo N3 的后量子时代账户系统》的构建与验收

本书面向钱包团队、节点实现者与账户持有人。小林想把传统地址中的 1 GAS 迁入新账户。开篇先回答“资产迁入新地址后，将来换签名算法还要再搬一次吗？”传统脚本需要先转账迁入。此后，只要在同一账户内更新授权并保留验证脚本，地址不变。正文依次解释如何算出这个地址、付开户费、日常支付、跨算法换钥、共同管理、授权订阅与失钥恢复。每一步说清哪些权限生效、谁签名、费用如何处理。小林是讲解用的持有人，各组证据来自不同账户，不能拼接为同一份交易历史。

## 来源与边界

- 规范以 `protocol/NEO_SmartAccount_Protocol.md` 及 `protocol/neps/` 为准。配置、ABI 和向量从 `protocol` 的 JSON 文件读取。
- 从 `tests/fixtures/sa-registered-key.json` 验算初始与轮换后公钥的承诺、四份真实序列化样本的签名者字段、固定的 60 字节脚本、收款地址与长度。绝不使用私钥、在线 RPC 或外部服务。样本不代表主网激活或已广播。
- 产物为 22 页 A4 中文 PDF。封面主标题、元数据标题均为“Neo N3 的后量子时代账户系统”，封面仅出现一次 Neo N3。完整方图 `scripts/templates/account-lattice.png` 位于单行书名下方，背景为 `#021A29`。正文使用可选择的文字、内嵌字体和矢量图。第 2 页的可点击目录和各页书签引导读者回到具体操作。第 4 页保留验证脚本字节图，第 12 页标明签名域来自独立向量，第 13 页列出四笔互操作样本，第 15 至 21 页区分规则推演与实际结果。
- 第 22 页保留八份 v1 草案及 [Paymaster PR #263](https://github.com/neo-project/proposals/pull/263) 的评审链接。[讨论 #262](https://github.com/neo-project/proposals/issues/262) 用于反馈。两者都不是正式 NEP 编号。回归检查核对九个链接的顺序和可点击区域内的文字。两种语言分别生成，仅替换所选语言的联合技术白皮书。

## 应用代付与首次迁入的费用证据

第 7 页用 [v1 离线账本记录](../../docs/engineering/SPONSORED-PQ-OPENING.zh-CN.md)说明逐笔签名。已入块的应用失败仍由逐笔签名的付款人承担费用。第 8 页按[本地代付草案](../../protocol/neps/nep-smartaccount-paymaster.md)和[适用范围](../../docs/engineering/PAYMASTER-SCOPES.md)区分应用操作、单独开户、可选迁入及必选迁入，以[离线模型](../../formal/research/fee_sponsorship.md)推演 100 次开户的预算。应用用户可使用已有地址。邀请名单按签名地址或新代理地址判断。应用按签名地址计次，开户每个账户标识一次。HF_Iara 同时引入算法表、SmartAccount 和 Paymaster，共 27 个方法、13 个事件。首次部署在 H 块时，最早 H+1 开户或批准计划，H+2 使用计划。可代付开户的单钥方案包括 Active 03、04、08、09，仍须符合费用和交易大小限制。新开户首选 09 Falcon-padded-1024。下列回执来自旧版私链演练，不代表 Iara 的端到端验收结果。

第 9 页逐段核对两种脚本中的计划绑定、候选见证与签名者顺序。以[独立应用回执](../../docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json)对照 `claim` 的目标、版本、固定活动参数、名单与地址次数。生成前核对第 15 和 16 块的两份计划、7 次申请结果、收录高度、四节点观测及实际费用。A 两笔成功后，第三笔拒绝，B 仍可使用余下的一个名额。公开计划的失败调用、名单外地址和参数不符也都没有入块。第 22 页单列 Paymaster 研究模型的 14 条证明与 40 个变体，既有上游链接仅指评审快照。证明和回执均不能代替实现等价性证明。

第 10 页取自[四节点本地链记录](../../docs/engineering/NEO-EXPRESS-PAYMASTER.json)和[验证报告](../../docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md)。核对第 8 块之后余额不足时迁入 2 GAS 被拒、第 9 块重新签署 1 GAS 成功以及第 18 块两笔竞争只收录一笔。交叉核对四个节点的观测、三名验证人的联合签名、费用和试算重建记录。入块时从赞助人原地址扣费。开户或迁入失败的候选块无效，必须从父状态重建重验。失败交易不入块，不扣费、不占名额、不消耗预算。不要把本地链的 6 GAS 或离线模型的 4 GAS 说成统一报价，也不能由实验推断公共网络已经启用。

第 10 页用“小林”指代回执中余额不足后重新签署的申请人，与演示第 11 页对应。第 18 块的竞争另属新计划。

## 本地生成与复核

### English edition

The 22-page English edition is titled *Neo N3 Accounts in the Post-Quantum Era*. Lin moves 1 GAS from a traditional address and later keeps the new address across changes of authority. Page 7 covers the v1 ledger, page 8 the four sponsorship modes and an offline budget model, page 9 the application trial, and page 10 a separate migration trial. Page 13 uses independent transaction fixtures. The local revision expands the scope of the upstream opening proposal. The 14 proofs and 40 mutations for sponsorship are separate from v1.

Run `python -B scripts/publications/joint_whitepaper.py --language en-US` to update only `docs/Neo-SmartAccount-PQ-Whitepaper-en-US.pdf`. The default command continues to update only the Chinese edition. English uses Segoe UI (`segoeui.ttf`, `segoeuib.ttf`) and Consolas. Both editions use the same cover artwork, drawing methods, data checks and page order. The English catalog in `joint_whitepaper_en.py` uses the corresponding source text as its key. A missing translation, an incompatible data change, a missing font or text that does not fit must stop the build before the destination is written. Building Chinese, English and Chinese again in the same Python process must yield the same files as separate runs. The two editions need distinct font names in the ReportLab registry.

Run `python -B -m unittest scripts.publications.test_joint_whitepaper scripts.publications.test_joint_whitepaper_en` and inspect all pages rendered with `pdftoppm -r 100 -png docs/Neo-SmartAccount-PQ-Whitepaper-en-US.pdf preview-en`. Check English line breaks, the address and byte diagrams, the activation and recovery boundaries, the receipt rows, all 22 bookmarks, the 10 contents links and the nine proposal URLs. The checks compare the English and Chinese artifacts without an RPC connection. No deployment or key material is needed.

### 中文版

在仓库根目录使用 Python 3.11 及以上版本。生成使用 ReportLab 4.4.9，本次产物回归使用 PyMuPDF 2.1。字体目录需包含微软雅黑、Consolas 和 Segoe UI 字体文件 `msyh.ttc`、`msyhbd.ttc`、`consola.ttf`、`segoeuib.ttf`，默认取 Windows Fonts。可用 `--font-dir` 指定包含相同字体的目录。字体仅随 PDF 子集嵌入，不在仓库另行分发。

```text
python -B scripts/publications/joint_whitepaper.py
python -B scripts/publications/test_joint_whitepaper.py
pdftoppm -r 100 -png docs/Neo-SmartAccount-PQ-Whitepaper-zh-CN.pdf preview
```

使用临时目录作为预览输出前缀的父目录。逐页检查脚本图、表头、数字与图例的对齐和换行，避免中文段落仅剩一个汉字和句号另起一行。测试核对页数、内嵌字形、导航、关键数字、链接和可读区域。数据不一致、缺少字体、文字超宽或越界均应中止生成，保留原 PDF。生成器在内存中组装单个文档，不渲染位图或执行链上操作。该项目是设计说明，技术验收不替代共识测试、形式化实现证明或密码算法审查。
