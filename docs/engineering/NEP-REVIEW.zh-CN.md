# 八份 NEP 的提案范围与评审记录

2026-12-12 · Draft · 以 [协议正文](../../protocol/NEO_SmartAccount_Protocol.md)、[参数](../../protocol/profile.json)、[ABI](../../protocol/smartaccount-native.abi.json) 和 [向量](../../protocol/vectors.json) 为校对依据。各提案独立评审、分别编号。轨道 A 见证与账户代理可按不同高度启用。此次编辑不引入新共识入口，不改变地址、存储或费用。

## 验签复用与兼容边界

轨道 A 见证和 SmartAccount 都由 [CryptoLib](../../contracts/native/SmartAccount/CryptoLib.PostQuantum.cs) 的方案描述符选择验签器。前者验证 `Dnative`，无需读取账户状态。后者按操作构造摘要，读取当前权限，按位图取出恰好 M 位成员，逐个调用同一验签器。已登记的所有者和守护人名单还共用 [VerifyThresholdRoster](../../contracts/native/SmartAccount/SmartAccount.Witness.cs)。传统 [CheckMultisig](../../contracts/native/Runtime/ApplicationEngine.Crypto.cs) 使用 P-256 和顺序匹配，保留原有消息及计费规则。增加方案应检查描述符、可用状态、费用与向量，无需增加账户入口。

例如，轨道 A 账户从 P-256 迁往 ML-DSA-65 会改变脚本哈希。单钥 SmartAccount 用 `rotateCustody` 保留收款地址，门限账户替换成员需提案并在生效窗口执行。两个 P-256 成员和一个 ML-DSA-65 成员组成的 2/3 名单允许两个传统签名通过。客户端只有在每个可用法定人数都需要 PQ 成员时，才能据此认定该名单强制使用 PQ。

在仓库根目录运行 `python -X utf8 -B -m unittest protocol.test_nep_publication`。检查覆盖八个管理动作的字段顺序、启用高度、基线方案状态、发现接口和 SDK 备份示例。失败时按报告的字段核对协议、原生实现及对应草案，再更新索引摘要。检查只读取本地数据，无需部署节点或接入钱包。

## 开户与换钥的信任边界

在评审中分开三件事。账户 ID 用于定位，开户见证证明首次登记权，当前授权记录决定谁能签名。对 `neo-sa-origin/v1`，收款码应在确认原子交易成功、地址与预期一致、日常密钥正确且代际为 2 后启用。已有身份按当前状态恢复，不能重复开户。只要开户密钥不再担任任何授权角色，单独泄露该子密钥不会恢复旧权限。根种子泄露应单独处理。

换到同一方案的另一把密钥不能消除算法整体失效的影响。若某方案失去可信性，客户端应暂停依赖该方案的新开户和新授权，核对当前托管、门限、恢复与会话的实际依赖。`Retiring` 仍允许部分已有凭据验签，不提供立即冻结或自动补救。停用、历史验证和资产处置需要独立协调。通用迁移原则见 [NIST CSWP 39 更新版](https://doi.org/10.6028/NIST.CSWP.39-upd1)，Neo 的具体行为以仓库规范和实现为准。

## 同步与复核

以每份草案的 `Discussions-To` 和本地索引的单文件 PR 映射为依据。双语索引应能到达全部八份草案。客户端和派生草案共用开户向量，钱包草案保留身份与当前签名器的区别。修改草案后重算目录、字节数和 SHA-256，再生成双语出版物。GitHub 的讨论正文与 PR 描述应说明适用范围、关联提案和复核依据。最后按 PR 最新提交核对文件，保留既有评审对话。归档的阶段性数据按当时版本解释。

## 上游意见与处置

| 讨论 | 评审关切 | 本轮处理 |
|---|---|---|
| [#243 地址](https://github.com/neo-project/proposals/pull/243#discussion_r4872389559) 和 [网络标识](https://github.com/neo-project/proposals/pull/243#discussion_r4872369211) | 地址需要遵循脚本哈希规则 | 收款与签名者使用代理脚本哈希。账户 ID 只定位记录。网络号进入签名域，原生合约哈希按规范推导。 |
| [#243 总评](https://github.com/neo-project/proposals/pull/243#pullrequestreview-6279876938) 与 [#221](https://github.com/neo-project/proposals/pull/221#discussion_r2962125896) | 账户授权与交易操作分开 | 沿用 Transaction v0、原生见证、作用域、费用和交易去重。多调用由交易脚本表达，开户保留规定前缀。 |
| [#243 容量](https://github.com/neo-project/proposals/pull/243#discussion_r4878336584) | 为大签名保留空间，允许实现有自身限制 | 区分网络共识上限、模板准入、钱包和设备能力。列出字节与费用两个约束。 |
| [#218](https://github.com/neo-project/proposals/pull/218#discussion_r2961309389) 与 [NEP-30](https://github.com/neo-project/proposals/blob/master/nep-30.mediawiki) | 通用脚本、合约本身作签名人和账户代理之间的界限 | 保留通用提案。说明固定代理是具体调用约定，合约自身地址、账户收款地址及普通密钥地址分别派生。 |
| [#219](https://github.com/neo-project/proposals/pull/219)、[#220](https://github.com/neo-project/proposals/pull/220)、[#242](https://github.com/neo-project/proposals/issues/242) | 原生服务的必要性、钱包恢复和独立元数据 | 对比部署式验证合约与共享原生服务。轮换只改变托管权，钱包保存恢复所需标识。旧的账户转让和元数据提案保持已关闭状态。 |

## 每项格式的独立规范

| 规范文件 | 负责内容 | 对照方式 |
|---|---|---|
| `nep-pq-native-witness.md` | 轨道 A 账户的 39 B VerificationScript、算法注册表与三项调用脚本 | 按公钥承诺和系统调用编号重建脚本 |
| `nep-smartaccount-verification-script.md` | 智能账户的 60 B VerificationScript、收款地址和单项调用脚本 | 用单钥与直接门限开户两组向量核对偏移、地址和字节序 |
| `nep-smartaccount.md` | 证明含义、原生 ABI、状态与生命周期 | 对照 23 个方法与 13 个事件 |
| `nep-pq-wallet.md` | NEP-6 钱包文件、钱包条目、观察账户与地址绑定 | 用 SDK 读取 JSON 示例并核对字段不一致时的拒绝行为 |
| `nep-pq-key-derivation.md` | 助记词、索引派生和可恢复性 | 检查派生向量和方案分类 |
| `nep-pq-keystore.md` | 私钥加密容器、外部引用及只读记录 | 比对容器和钱包内嵌记录，单独校验绑定地址 |
| `nep-smartaccount-client-interop.md` | 在线交互、恢复和授权状态 | 检查 SDK 保护等级与会话说明 |
| `nep-pq-hardware-signer.md` | 设备能力、展示和分帧 | 按四类传输容量复算帧数 |

文件格式沿用 NEP-6 的扩展字段。独立密钥容器可以暂时没有地址，嵌入钱包后必须关联有效收款地址。两类脚本的编码、网络费用和启用条件保持不变。迁移只更新文档引用，已有钱包无需改密或重建地址。

## 校对与交付

见[上游总索引 #245](https://github.com/neo-project/proposals/issues/245) 和[本地八项映射](../../protocol/neps/README.md)。替代关系已分别写入 [#242 结束说明](https://github.com/neo-project/proposals/issues/242#issuecomment-7648654675) 和 [#243 结束说明](https://github.com/neo-project/proposals/pull/243#issuecomment-7648651978)。#218 保留独立讨论。

按 [NEP-1](https://github.com/neo-project/proposals/blob/master/nep-1.mediawiki) 使用 Markdown、Standard 类型、实名作者和独立的讨论链接。编辑分配编号前使用提案文件名在正文记录尚未编号的依赖。Requires 头只列已有正式编号的依赖。每个草案从同一个上游基线单独提交，差异只包含对应文件。旧讨论在新提案可访问后再交叉引用并归档。

在仓库根目录运行以下只读检查。任一检查失败时暂停对应文件发布，校对来源后重算目录统计和材料指纹。校验直接读本地文件，无网络、密钥或链上写入。对文档和 ABI 按行扫描，费用示例以指定因子重算。既有测试覆盖原生代码与 ABI 的对应关系。文档检查只证明列明的字段与向量一致，不代表实现通过独立审计或网络已启用。

```sh
python -X utf8 -B -m unittest protocol.test_nep_publication
python -X utf8 -B protocol/verify_protocol.py
python -X utf8 -B scripts/check_requirement_ids.py
python -X utf8 -B scripts/check_native_smartaccount_abi.py
python -X utf8 -B scripts/build_materials.py --check
```

预期八份草案、55 项需求标识、23 个方法与 13 个事件均能追溯。每份提案按主题区分规范条款、示例、设备限制和激活条件。测试向量中的保留方案只演示编码。公开分支仅包含提案正文，参考实现的本地路径不代表已发布的代码版本。
