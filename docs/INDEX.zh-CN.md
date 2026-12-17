# SmartAccount Witness-First 文档索引

[English](INDEX.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md) · [参数表](../protocol/profile.json) · [原生 ABI](../protocol/smartaccount-native.abi.json)

[Iara 激活与部署](engineering/IARA.md) · [Falcon-padded-1024（新日常密钥首选）](engineering/FALCON1024.md) · [SQIsign 公钥验证与备份](engineering/SQISIGN.md)

协议/ABI **1** · 记录 Schema **1** · 签名域 **4**（`DsaTx`、`DsaAdmin`、`DsaGuardian`、`DsaMsg`）· 内置 M-of-N 门限变更（延迟与窗口分别按 Policy 校准，15 秒时各 `40,320` 块，3 秒时各 `201,600` 块）。`protocol/NEO_SmartAccount_Protocol.md` 是唯一规范正文。

## 按角色阅读

| 读者 | 中文 | English |
| --- | --- | --- |
| 用户、演示者或钱包操作者 | [使用指南](GUIDE.zh-CN.md) · [同址换钥时序图](SA-WALLET-EXPERIENCE.zh-CN.md) | [Guide](GUIDE.md) · [One address across key changes](SA-WALLET-EXPERIENCE.md) |
| SDK 与应用开发者 | [SDK](SDK.zh-CN.md) | [SDK](SDK.md) |
| 架构师 / Layer-2 扩展边界评审 | [架构](ARCHITECTURE.zh-CN.md) · [扩展策略边界](SA-MODULE-PROTOCOL.zh-CN.md) · [安全](SECURITY.zh-CN.md) | [Architecture](ARCHITECTURE.md) · [Policy extension boundary](SA-MODULE-PROTOCOL.md) · [Security](SECURITY.md) |
| 节点或本地验证操作者 | [运行与验证](OPERATIONS.zh-CN.md) | [Operations](OPERATIONS.md) |
| 密码学与费用评审 | [抗量子设计](SA-POST-QUANTUM.zh-CN.md) | [Post-quantum design](SA-POST-QUANTUM.md) |
| 上线路线规划者或未决事项评审 | [抗量子路线图](SA-PQ-ROADMAP.zh-CN.md) | [Post-quantum roadmap](SA-PQ-ROADMAP.md) |

## Neo N3 的后量子时代账户系统

[技术动画《两把钥匙，一个地址》 · 05:12](video/Neo-N3-Inside-zh-CN.mp4) · [11 章导览](video/README.md) · [制作工程](video/Neo-N3-Inside-zh-CN.sources.zip)

[剧情短版《两把钥匙，一个地址》 · 02:00](video/Neo-N3-Story-zh-CN.mp4) · [Blender 场景和制作工程](video/Neo-N3-Story-zh-CN.sources.zip)

[技术长版《一张收款码的十年》 · 05:25](video/Neo-N3-Accounts-zh-CN.mp4) · [字幕、分章与参考资料](video/README.md)

[双语资料目录](README.md)提供 24 份白皮书、演示、指南与讲稿的下载链接。[联合资料源文件包](Neo-SmartAccount-PQ-Sources.zip)仅用于恢复本节的 12 份资料，附有代付规则、各次四节点试验的独立回执和候选区块验证资料。

### 运营、客服与财务

运营指南第 5 页讲解已有地址怎样参加活动，第 6 页说明开户与迁入。培训演示第 8 页解释为什么 A 达到上限后，B 仍可申请代付。客服和财务还可按问题查阅到账查询、费用核对和上线前的宣传审核。

| 语言 | 运营指南 | 培训演示 | 逐页讲稿 |
| --- | --- | --- | --- |
| 简体中文 | [PDF · 9 页](Neo-SmartAccount-PQ-Operations-zh-CN.pdf) | [PPTX · 11 页](Neo-SmartAccount-PQ-Operations-zh-CN.pptx) | [讲稿](Neo-SmartAccount-PQ-Operations-zh-CN.script.md) |
| English | [PDF · 9 pages](Neo-SmartAccount-PQ-Operations-en-US.pdf) | [PPTX · 11 slides](Neo-SmartAccount-PQ-Operations-en-US.pptx) | [Script](Neo-SmartAccount-PQ-Operations-en-US.script.md) |

### 钱包与协议开发团队

| 语言 | 技术白皮书 | 可编辑演示 | 逐页讲稿 |
| --- | --- | --- | --- |
| 简体中文 | [PDF · 22 页](Neo-SmartAccount-PQ-Whitepaper-zh-CN.pdf) | [PPTX · 22 页](Neo-SmartAccount-PQ-Protocol-Design-zh-CN.pptx) | [讲稿](Neo-SmartAccount-PQ-Protocol-Design-zh-CN.script.md) |
| English | [PDF · 22 pages](Neo-SmartAccount-PQ-Whitepaper-en-US.pdf) | [PPTX · 22 slides](Neo-SmartAccount-PQ-Protocol-Design-en-US.pptx) | [Script](Neo-SmartAccount-PQ-Protocol-Design-en-US.script.md) |

从小林把仅有的 1 GAS 迁入新账户开始，跟随她付款、换钥、设置共同审批和找回账户。白皮书第 8–10 页和演示第 8–12 页结合不同私链的四节点回执，对照应用代付、开户与迁入的扣费条件。独立交易样本解释了跨算法换钥时为何能沿用同一份 60 B 验证脚本。

## 两套独立协议的白皮书与演示

SmartAccount 讨论账户身份、门限、会话和社会恢复。后量子签名协议讨论算法注册表、公钥登记和签名设备。两者与 Paymaster 共用 Iara 激活高度。

| 协议 | 中文 | English |
| --- | --- | --- |
| **SmartAccount** · 27 页演示 · 34 页白皮书 | [PDF](Neo-SmartAccount-Whitepaper-zh-CN.pdf) · [PPTX](Neo-SmartAccount-Protocol-Design-zh-CN.pptx) · [讲稿](Neo-SmartAccount-Protocol-Design-zh-CN.script.md) | [PDF](Neo-SmartAccount-Whitepaper-en-US.pdf) · [PPTX](Neo-SmartAccount-Protocol-Design-en-US.pptx) · [Script](Neo-SmartAccount-Protocol-Design-en-US.script.md) |
| **后量子签名** · 22 页演示 · 24 页白皮书 | [PDF](Neo-Post-Quantum-Whitepaper-zh-CN.pdf) · [PPTX](Neo-Post-Quantum-Protocol-Design-zh-CN.pptx) · [讲稿](Neo-Post-Quantum-Protocol-Design-zh-CN.script.md) | [PDF](Neo-Post-Quantum-Whitepaper-en-US.pdf) · [PPTX](Neo-Post-Quantum-Protocol-Design-en-US.pptx) · [Script](Neo-Post-Quantum-Protocol-Design-en-US.script.md) |

两套材料均在 **PPT 第 3 页**和 **PDF 第 4 页**展示账户授权总图。SmartAccount 白皮书第 13 章（第 27–28 页）和演示第 26–27 页介绍[本地 Paymaster 草案](../protocol/neps/nep-smartaccount-paymaster.md)。[上游提案](https://github.com/neo-project/proposals/pull/263)可能与本地修订不同。后量子白皮书第 9 页和演示第 8 页解释更换付款人或修改脚本里的计划编号为何需要重新签名。

使用 `python scripts/build_materials.py --protocol smartaccount` 或 `--protocol pq` 单独生成，使用 `python scripts/build_materials.py --check` 核对两套材料。

## 证据与独立标准

- [一致性复核报告](SA-CONSISTENCY-AUDIT.zh-CN.md)记录本次逐项核对结果和验收边界。
- [稳定账户身份](engineering/SMARTACCOUNT-STABLE-ADDRESS.zh-CN.md)说明开户、原址换钥与助记词查找。
- [验证与门槛](engineering/VERIFICATION-AND-GATES.md)记录出版基线中的 1,724 条 C# 测试、74 条 JS SDK 单元测试、345 条前端单元测试、回环 RPC 和 Playwright 浏览器测试。[形式化验证报告](SA-FORMAL-VERIFICATION.zh-CN.md)分别列出 103 条协议模型证明、11 条编译指令证明、65 项主模型变异检查、117 个 SDK 长度对照、2 个完整脚本对照和 6 个会话编解码样例。[上线台账](SA-NATIVE-OPEN-BOUNDARIES.json)列出仍未关闭的 8 项门槛。同一份报告另列 `scopeMode = 3`（`BoundCall`）研究模型的 42 条闭合证明与 12 个被拒绝的变异，以及配套的 5 条原生随机测试和 283 例差分语料。
- [实现一致性复核](engineering/IMPLEMENTATION-CONFORMANCE.zh-CN.md)记录后续 1,609 项集成测试、实际核心源码、精简对照和公开 CI 尚未解决的版本差异。
- [九份 NEP 草案](../protocol/neps/README.md) · [#245](https://github.com/neo-project/proposals/issues/245)

  [后量子签名算法表](../protocol/neps/nep-pq-native-witness.md) · [SmartAccount 验证脚本](../protocol/neps/nep-smartaccount-verification-script.md) · [原生账户服务](../protocol/neps/nep-smartaccount.md) · [密钥派生](../protocol/neps/nep-pq-key-derivation.md) · [私钥加密](../protocol/neps/nep-pq-keystore.md) · [NEP-6 钱包](../protocol/neps/nep-pq-wallet.md) · [客户端互操作](../protocol/neps/nep-smartaccount-client-interop.md) · [硬件签名器](../protocol/neps/nep-pq-hardware-signer.md)
- [Paymaster 原子代付扩展](../protocol/neps/nep-smartaccount-paymaster.md) · [应用调用、开户与迁入范围](engineering/PAYMASTER-SCOPES.md) · [协议设计](engineering/SMARTACCOUNT-PAYMASTER-DESIGN.zh-CN.md) · [条件清单](engineering/PAYMASTER-CONDITIONS.zh-CN.md) · [账本对照](engineering/SPONSORED-PQ-OPENING.zh-CN.md) · [验证报告](engineering/PAYMASTER-VERIFICATION.zh-CN.md)
- [协议入口](SA-SPEC.zh-CN.md) · [钱包体验](SA-WALLET-EXPERIENCE.zh-CN.md) · [见证诊断话术](SA-WITNESS-DIAGNOSTICS.zh-CN.md) · [索引器发现与记账](SA-INDEXER-DISCOVERY.zh-CN.md)。
- [Morpheus 外部服务](engineering/MORPHEUS-REGISTRY.md)为独立服务元数据，不是 SmartAccount 启用证据。

## 维护与复核

[变更记录](../CHANGELOG.md) · [当前设计取舍](SA-DESIGN-REVIEW.zh-CN.md) · [性能与存储实测](SA-ITERATION.zh-CN.md) · [Neo Express 交易复验](engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md) · [形式化复现](../formal/README.md)
