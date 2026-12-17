# 《Neo N3 的后量子时代账户系统》演示文稿

中英文演示都按一位持有人的经历展开。小林用传统 N3 账户把资产迁入新地址，随后从同一个地址付款。密钥或签名算法更换后，付款人继续使用原收款地址。门限、会话、守护人恢复和钱包重建分别回答谁能用钱、能用到何时、失去设备后如何取回控制权。

[英文版](../../docs/Neo-SmartAccount-PQ-Protocol-Design-en-US.pptx)题为 *Neo N3 Accounts in the Post-Quantum Era*，小林的英文名为 Lin。两版均为 22 页，共用同一组地址、区块高度、费用、字节布局及图表顺序。英文标题、正文、图表、图像说明及[逐页讲稿](../../docs/Neo-SmartAccount-PQ-Protocol-Design-en-US.script.md)独立排版。每份讲稿与同语言的演示者备注逐页核对。两种语言的 PDF、PPTX 和讲稿均以 `docs/` 下的文件为准，使用 `en-US` 和 `zh-CN` 区分版本。

## 叙事和证据

- 第 1 至 5 页交代迁移前提、统一验证路径和 60 B 验证脚本。单钥开户由初始公钥承诺确定标识。每次支付都核验当前权限。
- 第 6 至 8 页说明网络检查、开户证明和三方签名分工。另用[定向迁入回执](../../docs/engineering/NEO-EXPRESS-PAYMASTER-TARGETED.json)说明指定来源和新代理名单。模式 `0xC2` 要求同时开户和转账，两位合格用户各迁入 1 GAS。
- 第 9 至 10 页介绍[代付范围](../../docs/engineering/PAYMASTER-SCOPES.md)。已有账户可以直接为应用操作签名，无须开户或迁入。计划限定目标合约及版本、方法和固定参数。应用不能转调其他合约或加载动态脚本。使用[应用代付回执](../../docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json)核对每个签名地址的次数和全计划余额。A 成功两次后，第三次申请被拒。B 仍能使用最后一个名额。失败不扣费、不记次。
- 第 11 至 12 页回到小林首次迁入的[四节点回执](../../docs/engineering/NEO-EXPRESS-PAYMASTER.json)。来源有 1 GAS 却申请转出 2 GAS，四节点拒绝后，小林重签 1 GAS。第 12 页是同一测试链第 18 块的两笔竞争。上述三组回执来自独立私链。每笔成功申请声明的 6 GAS 只适用于这些测试。
- 第 13 至 17 页从直接支付和签名域讲到原址换钥。第 15 页采用[同算法轮换链上记录](../../docs/engineering/NEO-EXPRESS-PQ-ROTATION.json)。第 16 页的[四笔公开编码](../../tests/fixtures/sa-registered-key.json)属于另一组独立样本，用于比较跨算法变更前后的完整交易长度。不得把几组记录表述成同一账户的连续链上历史。
- 第 18 至 22 页说明同一账户如何改变支付门限、委托特定操作、失钥恢复和重新登录。举例均标明条件。HF_Iara 在同一高度引入签名注册表、SmartAccount 和 Paymaster，共 27 个方法、13 个事件。四节点回执只证明历史试验的具体结果。新开户首选 09 Falcon-padded-1024，小林沿用 04 ML-DSA-65 互操作样本。

## 出版和验收

保留 [PowerPoint 源稿](../../docs/Neo-SmartAccount-PQ-Protocol-Design-zh-CN.pptx)中的可编辑文本、原生表格、连接线及讲者备注。讲稿使用同名 `.script.md`。封面与白皮书共用 [account-lattice.png](../templates/account-lattice.png)。封面外环代表长期地址，内侧的晶格代表可以变化的签名权限。

从仓库根目录运行 `python -B -m unittest scripts.publications.test_joint_deck`。按公开向量复算收款地址与交易长度，核对讲者备注和Iara 的父状态要求、四节点余额与名额。第 10 页表格须逐行匹配签名者的累计成功次数、计划余额和剩余笔数。第 8 至 10 页讲稿区分预先签署的计划、用户的逐笔签名与完整候选块试执行。发布前还需渲染逐页检查连接关系、图例、中文换行和字节偏移。

## 封面图来源

使用内置 ImageGen 文生图模式生成方形无字原图，保存于 `scripts/templates/account-lattice.png`。排版时独立放置中文标题。原始提示词如下。

```text
Create a square high-end editorial CGI photograph for the cover of a professional technical white paper about an account with an enduring address across generations of cryptographic signatures. Only the key art, absolutely no text. A single large upright annular sculpture, an unbroken precision milled pale titanium and transparent jade-glass outer hoop like an optical instrument, with inside its aperture a stunning extremely delicate architectural 3-D lattice of intersecting turquoise and translucent mint glass filaments that gradually change from strict cubical geometry to undulating spectral mesh, each filament catching light, and one very fine luminous gold thread threading the lattice. Visually the rigid outer ring and the changing intricate filigree inside are one integrated physical object. Strong elegant silhouette, slight three-quarter view, floating. A refined art-directed photographic still life against solid very dark midnight navy background #071c2b edge to edge. Center the sculpture, completely visible at 80 percent of canvas, generous even margin on all sides. Realistic refraction, glancing studio strip light from top left, deep soft shadows, polished dark teal and icy silver palette with light jade highlights. Sharp, calm, exceptionally detailed premium science monograph imagery. No lens flares, no cyberpunk surroundings, no extra decorative motifs, no unicode, no words, no letters, no coin, no logo, no key, no lock, no people.
```
