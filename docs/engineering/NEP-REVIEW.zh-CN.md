# 九份 NEP 的提案范围与评审记录

2026-12-13 · Draft · 以 [协议正文](../../protocol/NEO_SmartAccount_Protocol.md)、[参数](../../protocol/profile.json)、[ABI](../../protocol/smartaccount-native.abi.json) 和 [向量](../../protocol/vectors.json) 为校对依据。各提案独立评审、分别编号。算法注册表与账户服务分层激活。

本轮[定稿](SA-PQ-V1-DECISIONS.zh-CN.md)按责任核对草案。签名 NEP 定义算法何时可见及可用，脚本 NEP 固定原生调用约定，账户 NEP 明确接管目标，客户端与硬件签名 NEP 对齐签署前的目标展示。退回单钥向量为 `DsaAdminReturnToSingle`。本地摘要见[提案索引](../../protocol/neps/README.md)，对应的上游提交见[同步快照](#上游同步快照)。

## 验签复用与兼容边界

后量子签名 NEP 规定算法表、编码、启用条件与计费参数。SmartAccount 验证脚本 NEP 规定唯一的 60 B 模板。账户 NEP 定义登记、授权与状态转换。

例如，单钥 SmartAccount 从 P-256 轮换到 ML-DSA-65 时，只更新链上权限，原始标识、验证脚本和收款码均保持不变。

在仓库根目录运行 `python -X utf8 -B -m unittest protocol.test_nep_publication`。检查覆盖八个管理动作的字段顺序、启用高度、基线方案状态、发现接口和 SDK 备份示例。失败时按报告的字段核对协议、原生实现及对应草案，再更新索引摘要。检查只读取本地数据，无需部署节点或接入钱包。

## 开户与换钥的信任边界

在评审中分开三件事。账户 ID 用于定位，开户见证证明首次登记权，当前授权记录决定谁能签名。对 `neo-sa-origin/v1`，收款码应在确认原子交易成功、地址与预期一致、日常密钥正确且代际为 2 后启用。已有身份按当前状态恢复，不能重复开户。只要开户密钥不再担任任何授权角色，单独泄露该子密钥不会恢复旧权限。根种子泄露应单独处理。

换到同一方案的另一把密钥不能消除算法整体失效的影响。若某方案失去可信性，客户端应暂停依赖该方案的新开户和新授权，核对当前托管、门限、恢复与会话的实际依赖。`Retiring` 仍允许部分已有凭据验签，不提供立即冻结或自动补救。停用、历史验证和资产处置需要独立协调。通用迁移原则见 [NIST CSWP 39 更新版](https://doi.org/10.6028/NIST.CSWP.39-upd1)，Neo 的具体行为以仓库规范和实现为准。

## 同步与复核

以每份草案的 `Discussions-To` 和本地索引的单文件 PR 映射为依据。双语索引应能到达全部九份草案。客户端和派生草案共用开户向量，钱包草案保留身份与当前签名器的区别。修改草案后重算目录、字节数和 SHA-256，再生成双语出版物。GitHub 的讨论正文与 PR 描述应说明适用范围、关联提案和复核依据。最后按 PR 最新提交核对文件，保留既有评审对话。索引测试同时核对九份草案合计的 UTF-8 字节数与 LF 行数。归档的阶段性数据按当时版本解释。

## 上游意见与处置

| 讨论 | 评审关切 | 本轮处理 |
|---|---|---|
| [#243 地址](https://github.com/neo-project/proposals/pull/243#discussion_r4872389559) 和 [网络标识](https://github.com/neo-project/proposals/pull/243#discussion_r4872369211) | 地址需要遵循脚本哈希规则 | 收款与签名者使用代理脚本哈希。账户 ID 只定位记录。网络号进入签名域，原生合约哈希按规范推导。 |
| [#243 总评](https://github.com/neo-project/proposals/pull/243#pullrequestreview-6279876938) 与 [#221](https://github.com/neo-project/proposals/pull/221#discussion_r2962125896) | 账户授权与交易操作分开 | 沿用 Transaction v0、原生见证、作用域、费用和交易去重。多调用由交易脚本表达，开户保留规定前缀。 |
| [#243 容量](https://github.com/neo-project/proposals/pull/243#discussion_r4878336584) | 为大签名保留空间，允许实现有自身限制 | 区分网络共识上限、模板准入、钱包和设备能力。列出字节与费用两个约束。 |
| [#218](https://github.com/neo-project/proposals/pull/218#discussion_r2961309389) 与 [NEP-30](https://github.com/neo-project/proposals/blob/master/nep-30.mediawiki) | 通用脚本、合约本身作签名人和账户代理之间的界限 | 保留通用提案。说明固定代理是具体调用约定，合约自身地址、账户收款地址及普通密钥地址分别派生。 |
| [#219](https://github.com/neo-project/proposals/pull/219)、[#220](https://github.com/neo-project/proposals/pull/220)、[#242](https://github.com/neo-project/proposals/issues/242) | 原生服务的必要性、钱包恢复和独立元数据 | 对比部署式验证合约与共享原生服务。轮换只改变托管权，钱包保存恢复所需标识。旧的账户转让和元数据提案保持已关闭状态。 |

## 从评审意见到可核对的例子

2026-12-13 复核时，索引、八个新议题和八个新 PR 未见公开评审意见。上表引用的是旧提案的讨论。下列修订来自对照现稿和实现的结果，不代表评审者已同意新版。

- **资源上限**。以 [#251 §4](../../protocol/neps/nep-pq-native-witness.md#4-resource-limits) 为准。普通调用脚本最多 1,024 B。只有满足激活、父状态和代理格式条件的交易见证才可用 67,072 B 上限。整笔交易最多 102,400 B，扣除字节和属性费用后，全部见证共享至多 3,000,000,000 datoshi（30 GAS）的验证预算。
- **门限开户**。[#252](../../protocol/neps/nep-smartaccount.md) 对同一组成员分别计量日常付款和直接开户。ML-DSA-65 的 10/10 调用脚本分别为 33,096 B 和 52,628 B。UOV 单签开户调用脚本为 66,679 B，10/10 门限开户为 666,740 B，超过 67,072 B 调用上限，不能据单签或门限付款判断可开户。各行仅为大小和验证费示例，开户执行和存储需另计。
- **钱包展示**。[#254](../../protocol/neps/nep-smartaccount-client-interop.md) 从发现结果的索引 7 读取存储价格，索引 8 读取基本 CPU 单位。对照代付转账和转发批量撤销会话，分别确认交易签名者、账户授权所在位置与执行事件。第三方付费本身不决定管理证明是否可为空。
- **原生服务的取舍**。通用合约已能服务多个账户。选用共享原生服务的理由应落在跨节点识别、统一计费和实时授权复核上，同时说明协调升级的成本。保留通用脚本提案的独立适用范围。

## 每项格式的独立规范

| 规范文件 | 负责内容 | 对照方式 |
|---|---|---|
| `nep-pq-native-witness.md` | 签名算法表、编码、状态和计费向量 | 用同一份 60 B 验证脚本核对开户与日常付款 |
| `nep-smartaccount-verification-script.md` | 智能账户的 60 B VerificationScript、收款地址和单项调用脚本 | 用单钥与直接门限开户两组向量核对偏移、地址和字节序 |
| `nep-smartaccount.md` | 证明含义、原生 ABI、状态与生命周期 | 对照 23 个方法与 13 个事件 |
| `nep-pq-wallet.md` | NEP-6 钱包文件、钱包条目、观察账户与地址绑定 | 用 SDK 读取 JSON 示例并核对字段不一致时的拒绝行为 |
| `nep-pq-key-derivation.md` | 助记词、索引派生和可恢复性 | 检查派生向量和方案分类 |
| `nep-pq-keystore.md` | 私钥加密容器、外部引用及只读记录 | 比对容器和钱包内嵌记录，单独校验绑定地址 |
| `nep-smartaccount-client-interop.md` | 在线交互、恢复和授权状态 | 检查 SDK 保护等级与会话说明 |
| `nep-pq-hardware-signer.md` | 设备能力、展示和分帧 | 按四类传输容量复算帧数 |
| `nep-smartaccount-paymaster.md` | 应用调用、开户与资产迁入的条件代付 | 核对 10 种合法模式字节、使用次数、目标版本和两种应用参数布局，复算计划及脚本向量 |

文件格式沿用 NEP-6 的扩展字段。独立密钥容器可以暂时没有地址，嵌入钱包后必须关联有效收款地址。新账户统一通过 60 B 代理脚本验证。签名算法由链上登记与生效权限确定。传统 Neo N3 地址保持原有规则。钱包需按容器的存储模式判断备份要求，不能从地址反推当前算法。

## 上游同步快照

下表记录同步时的版本。此后[本地实现核对](IMPLEMENTATION-CONFORMANCE.zh-CN.md)补充了 `nep-smartaccount.md` 的开户事件和取消恢复授权说明。该增量尚未同步至 #252，当前本地文件摘要见[草案清单](../../protocol/neps/README.md)。

2026-12-13 核对 [#245](https://github.com/neo-project/proposals/issues/245) 与八组讨论和草案。以下提交均基于 [上游 master 的同一版本](https://github.com/neo-project/proposals/tree/462436528f9fe71993a1ffd0fa7df76cdb7f9641) 发起，每个 PR 只改表内一个文件。按最新提交回读 Git blob，八份草案共 179,808 字节，全部匹配本地文本。议题均开放，PR 均为开放草稿。此次同步不表示已分配 NEP 编号、合并实现或批准网络激活。

| 讨论 | 草稿 PR | 逐字节核对的文件 | 同步提交 |
| --- | --- | --- | --- |
| [#246](https://github.com/neo-project/proposals/issues/246) | [#251](https://github.com/neo-project/proposals/pull/251) | [`nep-pq-native-witness.md`](https://github.com/Jim8y/proposals/blob/50f99d6d578f70a9558396d7a484284a6983bc0e/nep-pq-native-witness.md) | `50f99d6d578f` |
| [#256](https://github.com/neo-project/proposals/issues/256) | [#259](https://github.com/neo-project/proposals/pull/259) | [`nep-smartaccount-verification-script.md`](https://github.com/Jim8y/proposals/blob/230e41930c7c8017e3040af0e811340d87c114d5/nep-smartaccount-verification-script.md) | `230e41930c7c` |
| [#247](https://github.com/neo-project/proposals/issues/247) | [#252](https://github.com/neo-project/proposals/pull/252) | [`nep-smartaccount.md`](https://github.com/Jim8y/proposals/blob/a580b89725c66996e4922f14b7472574f7780836/nep-smartaccount.md) | `a580b89725c6` |
| [#258](https://github.com/neo-project/proposals/issues/258) | [#261](https://github.com/neo-project/proposals/pull/261) | [`nep-pq-key-derivation.md`](https://github.com/Jim8y/proposals/blob/6c5cff3a455e203237320ef8065f7223b3a79983/nep-pq-key-derivation.md) | `6c5cff3a455e` |
| [#248](https://github.com/neo-project/proposals/issues/248) | [#253](https://github.com/neo-project/proposals/pull/253) | [`nep-pq-keystore.md`](https://github.com/Jim8y/proposals/blob/1cd5bcea3fd0d395ddb1404807e4f29dc965a8ce/nep-pq-keystore.md) | `1cd5bcea3fd0` |
| [#257](https://github.com/neo-project/proposals/issues/257) | [#260](https://github.com/neo-project/proposals/pull/260) | [`nep-pq-wallet.md`](https://github.com/Jim8y/proposals/blob/a6df4b41ddb7f761d900efcb18c86a1ed6050da4/nep-pq-wallet.md) | `a6df4b41ddb7` |
| [#249](https://github.com/neo-project/proposals/issues/249) | [#254](https://github.com/neo-project/proposals/pull/254) | [`nep-smartaccount-client-interop.md`](https://github.com/Jim8y/proposals/blob/0476439a5b76e389b811c409da4e30c2f5f708a0/nep-smartaccount-client-interop.md) | `0476439a5b76` |
| [#250](https://github.com/neo-project/proposals/issues/250) | [#255](https://github.com/neo-project/proposals/pull/255) | [`nep-pq-hardware-signer.md`](https://github.com/Jim8y/proposals/blob/d0c9cede8577f1b00eb4edfb58fa8a04d371a22c/nep-pq-hardware-signer.md) | `d0c9cede8577` |

### 单独评审的 Paymaster 扩展

[讨论 #262](https://github.com/neo-project/proposals/issues/262) · [草稿 PR #263](https://github.com/neo-project/proposals/pull/263) · [开户与迁入版本快照](https://github.com/Jim8y/proposals/blob/5653a3a36774351cc00c8d3aa4a316037af7fc28/nep-smartaccount-paymaster.md) · [本地英文草案](../../protocol/neps/nep-smartaccount-paymaster.md)

第九份草案在上方八份快照之后单独提交。上游链接保留当时的开户与迁入版本。以下说明对应本地新增的[应用代付范围](PAYMASTER-SCOPES.md)。该扩展单独激活，新增 4 个计划方法与专用代付证明。基础 v1 仍为 23 个方法、13 个事件。

用户可用现有单签、多签或已登记的 SmartAccount 所有者权限，签署赞助人预先批准的应用操作，无需另行开户。例如，赞助人可以为领取指定活动权益支付手续费。计划绑定合约地址、部署编号、更新计数、方法和固定参数。应用必须返回布尔值 `true`，执行范围限于目标合约内部。

应用按签名地址累计成功次数，[hasUsedFeePlan](PAYMASTER-PLAN-API.md) 表示至少用过一次。即使查询为真，用户也可能还有剩余次数。开户则按新账户标识限用一次，邀请名单核对新代理地址。赞助人可以允许只开户、允许附带迁入，或要求迁入成功，还可以为必选迁入指定转出地址。

同一区块内的所有申请须合并核对个人次数、计划剩余笔数和总预算。应用调用、开户或约定迁入失败时，整个候选块无效，试算不产生费用或用量记录。重建后须从父状态重验。普通交易仍按原规则收费。发布测试可复算字节向量，已有四节点开户和迁入回执只覆盖当时的测试范围。

## 校对与交付

见[上游总索引 #245](https://github.com/neo-project/proposals/issues/245) 和[本地九项映射](../../protocol/neps/README.md)。替代关系已分别写入 [#242 结束说明](https://github.com/neo-project/proposals/issues/242#issuecomment-7648654675) 和 [#243 结束说明](https://github.com/neo-project/proposals/pull/243#issuecomment-7648651978)。#218 保留独立讨论。

按 [NEP-1](https://github.com/neo-project/proposals/blob/master/nep-1.mediawiki) 使用 Markdown、Standard 类型、实名作者和独立的讨论链接。编辑分配编号前使用提案文件名在正文记录尚未编号的依赖。Requires 头只列已有正式编号的依赖。每个草案从同一个上游基线单独提交，差异只包含对应文件。旧讨论在新提案可访问后再交叉引用并归档。

在仓库根目录运行以下只读检查。任一检查失败时暂停对应文件发布，校对来源后重算目录统计和材料指纹。校验直接读本地文件，无网络、密钥或链上写入。对文档和 ABI 按行扫描，费用示例以指定因子重算。既有测试覆盖原生代码与 ABI 的对应关系。文档检查只证明列明的字段与向量一致，不代表实现通过独立审计或网络已启用。

```sh
python -X utf8 -B -m unittest protocol.test_nep_publication
python -X utf8 -B protocol/verify_protocol.py
python -X utf8 -B scripts/check_requirement_ids.py
python -X utf8 -B scripts/check_native_smartaccount_abi.py
python -X utf8 -B scripts/build_materials.py --check
```

预期九份草案、55 项需求标识、23 个方法与 13 个事件均能追溯。每份提案按主题区分规范条款、示例、设备限制和激活条件。测试向量中的保留方案只演示编码。公开分支仅包含提案正文，参考实现的本地路径不代表已发布的代码版本。
