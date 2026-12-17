# SmartAccount 与后量子协议一致性复核

2026-12-14 · 协议 v1 · 原生 ABI v1 · 记录 Schema 1

本次以工作区的[主规范](../protocol/NEO_SmartAccount_Protocol.md)、[参数表](../protocol/profile.json)和[原生 ABI](../protocol/smartaccount-native.abi.json)为依据，核对九份 NEP、原生覆盖层、SDK、客户端说明、前端帮助及双语出版物。参数指纹为 `7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e`。规范正文的文件 SHA-256 为 `ed420d1c86d00fe32b84546d726ef149708e0eab5d3f05661b86cc5bf624ae44`。参数指纹不覆盖正文编辑。

## Iara 验证范围

[统一激活与算法选择](engineering/IARA.md)对应 27 个方法、13 个事件与九份 NEP。推荐签名方案只影响新账户选择。ML-DSA-65 仍可使用，已登记账户继续读取原方案。[验证记录](engineering/VERIFICATION-AND-GATES.md)列出两个构建的覆盖范围。[公开核心复核](engineering/IARA-EXPRESS-PUBLIC.zh-CN.md)记录了四节点执行结果和钱包补测。下列带日期的历史结果保留用于对照，不能充当本次发布凭据。

## 2026-12-13 定稿复核

[方案比较与定稿](engineering/SA-PQ-V1-DECISIONS.zh-CN.md)使用唯一 60 B 验证脚本。开户选签名算法，日常交易复用登记公钥。变更管理方式无需更换收款地址。后量子签名与账户管理仍各自维护规范和出版物。

| 复核点 | 结果与证据 |
| --- | --- |
| 退回单钥 | `M=0, N=1, members=[custodyKeyHash]`。两种授权入口承诺同一个目标，记录为 93 B。旧空目标提案和取消授权须重建。[实验数据](engineering/EXPLICIT-CUSTODY-EXPERIMENT.zh-CN.md) |
| 算法阶段 | 检查引入、激活、过渡、完全停用及历史回读。保持已有角色和新增角色的资格区别。[高度对照](engineering/ALGORITHM-LIFECYCLE.zh-CN.md) |
| 实际交易 | [同机四个验证节点](engineering/NEO-EXPRESS-CUSTODY-TARGET.zh-CN.md)核对开户与待定提案。实际切换及执行窗口两端由原生快照覆盖。 |
| 计量与证明 | [原生覆盖层](engineering/VERIFICATION-AND-GATES.md)命中 4,050/4,486 行（90.28%），其中 SmartAccount 目录 1,942/2,089 行（92.96%）。包含上游代码和生成源码的整个程序集行覆盖率为 88.67%。[编译后指令](engineering/SA-PQ-V1-CIL.json)复核限定于三个方法。 |

## 2026-12-13 两种后量子付款路径与治理状态

| 核对项 | 结论 | 复验入口 |
| --- | --- | --- |
| 同一 ML-DSA-65 账户 | 首笔登记算法与公钥，后续从链上读取。开户、付款与换钥使用同一 60 B 脚本和交易域 DsaTx。 | [脚本规范](../protocol/neps/nep-smartaccount-verification-script.md) |
| 见证计量 | 开户 5,330 B，日常单签 3,377 B，差额 1,953 B。 | [钱包示例](SA-WALLET-EXPERIENCE.zh-CN.md) |
| 门限与恢复 | 两项各有自己的执行区间。单独取消保留另一项，换钥清除两项。执行门限或完成恢复会清掉另一项，连带清理不额外增加计数器。 | [账户 NEP](../protocol/neps/nep-smartaccount.md)、[客户端 NEP](../protocol/neps/nep-smartaccount-client-interop.md) |
| 四节点复验 | 本地独立场景在高度 4 开户、5 设置守护人、6 提案、7 发起恢复、8 换钥。各节点核对交易、两条取消事件的编号及换钥后的地址和权限。 | [集成用例](../tests/localchain/neo-express-governance.integration.cjs)、[验证台账](engineering/VERIFICATION-AND-GATES.md) |

此前治理版本的原生测试通过 1,599 项。按覆盖报告中的文件与行号去重，原生覆盖层手写源码覆盖 4,021/4,467 行（90.02%），其中 SmartAccount 为 1,914/2,071 行（92.42%），本次改动的 44 行可执行生产代码均有覆盖。计入自动生成的正则代码后为 4,169/4,679 行（89.10%）。编译后算术对照覆盖三个方法。四个验证节点运行在同一台机器，不能据此推断公网激活、跨实现一致性或完整实现已经形式化证明。各次记录的测试数按对应版本分别列出。

## 2026-12-13 会话规则复核

| 审计发现 | 已采取的改进 | 证据 |
| --- | --- | --- |
| “活跃”容易混淆占位、记录可见与可交易三个问题 | 明确完整记录过期后仍可查，单独撤销返回 Null，但两者都保留本代占位。分开解释原交易与回调的截止条件。 | [状态表和判断规则](SA-DESIGN-REVIEW.zh-CN.md#会话授权的三种判断) |
| 报价和执行分别维护期限、费用与作用域判断 | 复用同一组条件。区分预估、交易和 Oracle 回调。按最终总费用核对全部会话的最低限额。 | [原生边界测试](../tests/SmartAccount.Native.Tests/UT_SmartAccount_SessionPolicy.cs) |
| 会话读取额外构建控制对象并复制 32 B 主密钥哈希 | 沿用原有记录解析与三项代际比较。ML-DSA-65 见证报价的托管分配从 1,216 B 降至 1,096 B。 | [运行与计费对照](SA-DESIGN-REVIEW.zh-CN.md#会话授权的三种判断) |
| 单独看见证验证费不足以判断付款费用 | 补充单节点实测，三组独立付款均使用原 60 B 验证脚本，整笔费用等于测试上限，轮换后旧会话查询均为空。 | [单节点记录](engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md#会话付款与单笔费用上限) |

本次调整了原生覆盖层内部实现，保持原地址、链上记录、报价规则、硬分叉设置和 ABI。此前研究的短代际布局未接入现行读写路径。Release 全套 1,588 项通过。对本次涉及的五个原生源文件测得行覆盖 1,355/1,495（90.64%），分支覆盖 966/1,282（75.35%）。与编辑前的本地副本对比，30 条有行覆盖数据的新增或修改行均已执行。未测全仓覆盖率。其余复验包括 58 项 SDK、344 项前端、49 项离线模型与本地链检查，18 篇前端帮助与中英文源文件一致。记录中的 1,576 项原生测试等数字保留为出版基线。

## 已修正的差异

| 核对项 | 一致口径 | 校验依据 |
| --- | --- | --- |
| 激活关系 | HF_Iara 同时激活注册表、SmartAccount 和 Paymaster，使用时检查父状态。 | [网络设置](../contracts/native/Runtime/ProtocolSettings.cs) |
| 创世和治理 | 单钥与门限创世的身份派生不同。入口帧空证明可复用同笔开户见证。离线消息只接受当前模式的单钥或门限证明。 | [治理分支](../contracts/native/SmartAccount/SmartAccount.Governance.cs)与[账户 NEP](../protocol/neps/nep-smartaccount.md) |
| 高度窗口 | 提案和恢复各有独立的延迟和窗口。15 秒基线为 40,320 块，3 秒时各 201,600 块。直接门限创世无初始提案。 | [时间锁计算](../contracts/native/SmartAccount/SmartAccountProtocol.cs)与[编译指令证明](../formal/coq/SmartAccountCil.v) |
| 记录与恢复 | 门限提案头含两个保留零字节。活跃会话 58 B，吊销记录 25 B。已建户而守护人为空时仍保留代际。 | [记录编码器](../contracts/native/SmartAccount/SmartAccountRecords.cs)与[钱包说明](SA-WALLET-EXPERIENCE.zh-CN.md) |
| 计量与算法 | UOV 公钥 66,576 B，开户调用脚本 66,679 B。激活 01、02、03、04、08、09，推荐 09，05 至 07 保留。 | [参数和黄金向量](../protocol/vectors.json)与[算法说明](SA-POST-QUANTUM.zh-CN.md) |
| RPC | 基线算法表下按账户 ID 查询，先独立发现协议，再批量读取五项账户数据。两次请求分别与 neon-js 编码核对。回环 RPC 另测门限模式拒绝单签、恢复单钥后读取最新代际与公钥、登记密钥缺失时停止签名。 | [本地回环测试](../tests/localchain/native-rpc-transport.test.mjs) |
| 出版物 | SmartAccount 中英文版各有 32 页白皮书、25 页演示。后量子签名中英文版各有 24 页白皮书、22 页演示。两套材料均在 PPT 第 3 页和 PDF 第 4 页新增账户授权总图，后续图文顺延一页。每本白皮书保留 12 章，目录链接与书签对应各章首页。每份演示附独立讲稿，区分协议证明、CIL 证明、具体向量和运行测试。 | [生成器](../scripts/build_materials.py)、[回归检查](../scripts/test_materials.py)与[验证台账](engineering/VERIFICATION-AND-GATES.md) |

## 2026-12-13 客户端增量复核

[签名前读取对照](engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md#签名前读取对照)覆盖 ML-DSA-65 开户、复用、换入 P-256 和同址付款。新增四项独立的[编码回归测试](../scripts/witness_encoding.test.mjs)，确认开户与付款使用相同的 NeoVM 长度边界。共享 SDK 的覆盖率更新为本轮测量值。此前的原生测试总数与编译指令证据沿用原记录。该次读取对照未修改原生实现、ABI、协议指纹或 NEP。

## 旧版本本地复核记录（不代表 Iara 验证结果）

另在单验证人 [Neo Express 私链](engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md)通过真实 RPC 报价、广播并读取区块和日志。合约执行、代际、扣费与余额均有链上核对。[三组费用对照](engineering/NEO-EXPRESS-FEE-COMPARISON.json)覆盖单独开户和开户即支付，11 笔交易的签名前后报价均与区块网络费一致。[支付接口复验](engineering/NEO-EXPRESS-GAS-PAYMENT.json)还逐笔核对了六次支付的脚本、签名前预计余额与实际转账回执。该单节点网络使用独立编译的原生覆盖层和适配后的 Express 客户端。

[门限开户成本复核](SA-DESIGN-REVIEW.zh-CN.md#门限开户的成本边界)同步补充主规范第 6 节 与客户端互操作 NEP 的说明性估算。协议参数、ABI、记录布局和已激活证明格式均未修改。

另在同机四进程的 [Neo Express 四验证人网络](engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md)逐笔核对 13 个交易区块，52 份节点观测一致。区块见证满足 3/4 共识门限。账户测试覆盖原址换钥、ML-DSA-65 的全部五种 4/5 付款组合、分批登记公钥后 10/10 开户和全签付款。[归档](engineering/NEO-EXPRESS-VALIDATORS.json)可离线复核区块头和共识签名。独立测试网的完整操作演练仍列为开放项。

[四笔交易向量](../tests/fixtures/sa-registered-key.json)由 SDK 与 neon-js 生成，原生 NeoVM 独立反序列化并执行，核对只读验证、首次写入、单签复用、登记新钥并轮换以及原地址后续签名。轮换前后各执行一笔 1 GAS 的本地快照支付，核对转账事件和收付双方余额。[原生执行记录](../tests/fixtures/sa-registered-execution.json)向 SDK 提供事件、账户状态与登记记录，RPC 外层由测试适配器构造。回执确认还核对交易哈希、开户事件与实时权限。默认单钥流程覆盖首次登记、沿用当前公钥和切换算法后的交易。JS 测试用真实 ML-DSA-65 与 P-256 签名核对调用脚本。首次 ML-DSA-65 为 5,266 B，后续为 3,313 B，换入 P-256 后为 67 B。

可选的 [neo-sa-origin/v1](engineering/SMARTACCOUNT-STABLE-ADDRESS.zh-CN.md) 由 JS 与原生测试共同读取[公开测试向量](../tests/fixtures/sa-origin-v1.json)。JS 核对助记词派生、身份、脚本字节和日常公钥承诺。NeoVM 在同一笔交易执行开户、登记与轮换，核对原代理地址、日常 P-256 密钥和 epoch 2。SDK 单测和[登记组合测试](../tests/localchain/registration-result.test.cjs)对四个共享模块的行覆盖率为 92.22%，函数覆盖率 98.28%，分支覆盖率 77.05%。在仓库根目录执行 `node --experimental-test-coverage --test-coverage-include="**/shared/*.mjs" --test-coverage-lines=90 --test sdk/js/tests/*.unit.test.js tests/localchain/registration-result.test.cjs` 可复核。现有协议模型证明不覆盖新增钱包实现。该轮验证未在公共网络部署或发送交易。

| 范围 | 实测结果 |
| --- | --- |
| 规范、ABI 和需求索引 | 23 个方法、13 个事件、55 个需求编号、8 份 NEP 均通过检查 |
| 原生实现 | Release 1,605 项通过，覆盖 SDK 生成交易在原生 NeoVM 的执行、钱包签名、父区块快照及合并费用边界。 |
| SDK 和客户端 | SDK 70 项、安装包 5 项、前端 345 项、浏览器 9 项和本地 RPC 11 项通过。 |
| 文稿 | 8 份 NEP、4 本白皮书、4 份演示文稿及 4 份讲稿。两种语言的字节布局均从同一 60 B 脚本向量复算。 |
| 草案发布 | [上游总索引 #245](https://github.com/neo-project/proposals/issues/245)和 8 组议题、草稿 PR 已同步。本次更新 #251、#252、#254 及对应议题，补齐资源限制、门限开户对照和代付示例，修正存储价格字段序号。[逐项回读](engineering/NEP-REVIEW.zh-CN.md#上游同步快照)确认 8 个分支各仅变更一份草案，正文与本地文件逐字节一致。 |
| 形式化验证 | 102 条模型证明、11 条 CIL 证明、65 项主模型变异拒绝，117 项 SDK 长度等式和 2 项完整验证脚本对照。22 项验证器测试通过，三个方法与本地 Release DLL 的指令对照通过。 |

本轮已更新原生合约、状态验证顺序、钱包、签名端规则和退回单钥的提案内容。参数表、ABI 签名和日常付款证明保持不变。[性能记录](SA-ITERATION.zh-CN.md)中的对照数据仅适用于各自的测量场景。材料中的测试数量来自验证台账，重新生成文件不会自动执行各项测试。复核命令见[验证台账](engineering/VERIFICATION-AND-GATES.md)和[形式化验证报告](SA-FORMAL-VERIFICATION.zh-CN.md)。

## 结论边界

检查覆盖明确列出的数据、说明和测试路径。需求索引通过只说明引用匹配。三个方法的指令对照无法代表整个 C#、CLR 和 NeoVM 的执行等价性。本轮未执行公网回读、独立多验证者演练或硬件签名验收。[八项开放门槛](SA-NATIVE-OPEN-BOUNDARIES.json)仍全部开放。
