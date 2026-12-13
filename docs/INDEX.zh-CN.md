# SmartAccount Witness-First 文档索引

[English](INDEX.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md) · [参数表](../protocol/profile.json) · [原生 ABI](../protocol/smartaccount-native.abi.json)

协议/ABI **1** · 记录 Schema **1** · 签名域 **5**（`Dnative`、`DsaTx`、`DsaAdmin`、`DsaGuardian`、`DsaMsg`）· 内置 M-of-N 门限变更（延迟与窗口分别按 Policy 校准，15 秒时各 `40,320` 块，3 秒时各 `201,600` 块）。`protocol/NEO_SmartAccount_Protocol.md` 是唯一规范正文。

## 按角色阅读

| 读者 | 中文 | English |
| --- | --- | --- |
| 用户、演示者或钱包操作者 | [使用指南](GUIDE.zh-CN.md) · [同址换钥时序图](SA-WALLET-EXPERIENCE.zh-CN.md) | [Guide](GUIDE.md) · [One address across key changes](SA-WALLET-EXPERIENCE.md) |
| SDK 与应用开发者 | [SDK](SDK.zh-CN.md) | [SDK](SDK.md) |
| 架构师 / Layer-2 扩展边界评审 | [架构](ARCHITECTURE.zh-CN.md) · [扩展策略边界](SA-MODULE-PROTOCOL.zh-CN.md) · [安全](SECURITY.zh-CN.md) | [Architecture](ARCHITECTURE.md) · [Policy extension boundary](SA-MODULE-PROTOCOL.md) · [Security](SECURITY.md) |
| 节点或本地验证操作者 | [运行与验证](OPERATIONS.zh-CN.md) | [Operations](OPERATIONS.md) |
| 密码学与费用评审 | [抗量子设计](SA-POST-QUANTUM.zh-CN.md) | [Post-quantum design](SA-POST-QUANTUM.md) |
| 上线路线规划者或未决事项评审 | [抗量子路线图](SA-PQ-ROADMAP.zh-CN.md) | [Post-quantum roadmap](SA-PQ-ROADMAP.md) |

## 两套独立协议的白皮书与演示

SmartAccount 讨论账户身份、门限、会话和社会恢复。后量子签名协议讨论轨道 A 的算法注册表、原生见证和签名设备。两者分别启用。

| 协议 | 中文 | English |
| --- | --- | --- |
| **SmartAccount** · 24 页演示 | [PDF](Neo-SmartAccount-Whitepaper-zh-CN.pdf) · [PPTX](Neo-SmartAccount-Protocol-Design-zh-CN.pptx) · [讲稿](Neo-SmartAccount-Protocol-Design-zh-CN.script.md) | [PDF](Neo-SmartAccount-Whitepaper-en-US.pdf) · [PPTX](Neo-SmartAccount-Protocol-Design-en-US.pptx) · [Script](Neo-SmartAccount-Protocol-Design-en-US.script.md) |
| **后量子签名** · 21 页演示 | [PDF](Neo-Post-Quantum-Whitepaper-zh-CN.pdf) · [PPTX](Neo-Post-Quantum-Protocol-Design-zh-CN.pptx) · [讲稿](Neo-Post-Quantum-Protocol-Design-zh-CN.script.md) | [PDF](Neo-Post-Quantum-Whitepaper-en-US.pdf) · [PPTX](Neo-Post-Quantum-Protocol-Design-en-US.pptx) · [Script](Neo-Post-Quantum-Protocol-Design-en-US.script.md) |

使用 `python scripts/build_materials.py --protocol smartaccount` 或 `--protocol pq` 单独生成，使用 `python scripts/build_materials.py --check` 核对两套材料。

## 证据与独立标准

- [一致性复核报告](SA-CONSISTENCY-AUDIT.zh-CN.md)记录本次逐项核对结果和验收边界。
- [稳定账户身份](engineering/SMARTACCOUNT-STABLE-ADDRESS.zh-CN.md)说明开户、原址换钥与助记词查找。
- [验证与门槛](engineering/VERIFICATION-AND-GATES.md)汇总 SmartAccount Witness-First 全车道验证结果（1,576 条 C# 测试、44 条 JS SDK 单元测试、[Rocq 9.0.1 联合证明](SA-FORMAL-VERIFICATION.zh-CN.md) 76 条协议模型证明、11 条编译指令证明、52 项主模型变异拒绝、119 个 SDK 长度对照与 6 个会话编解码样例、回环 RPC 传输、Playwright 浏览器套件），并区分[开放门槛台账](SA-NATIVE-OPEN-BOUNDARIES.json)中仍保持 OPEN 的 8 项上线门槛。
- [八份 NEP 草案](../protocol/neps/README.md) · [#245](https://github.com/neo-project/proposals/issues/245)

  [原生通用验证脚本](../protocol/neps/nep-pq-native-witness.md) · [SmartAccount 验证脚本](../protocol/neps/nep-smartaccount-verification-script.md) · [原生账户服务](../protocol/neps/nep-smartaccount.md) · [密钥派生](../protocol/neps/nep-pq-key-derivation.md) · [私钥加密](../protocol/neps/nep-pq-keystore.md) · [NEP-6 钱包](../protocol/neps/nep-pq-wallet.md) · [客户端互操作](../protocol/neps/nep-smartaccount-client-interop.md) · [硬件签名器](../protocol/neps/nep-pq-hardware-signer.md)
- [协议入口](SA-SPEC.zh-CN.md) · [钱包体验](SA-WALLET-EXPERIENCE.zh-CN.md) · [见证诊断话术](SA-WITNESS-DIAGNOSTICS.zh-CN.md) · [索引器发现与记账](SA-INDEXER-DISCOVERY.zh-CN.md)。
- [Morpheus 外部服务](engineering/MORPHEUS-REGISTRY.md)为独立服务元数据，不是 SmartAccount 启用证据。

## 维护与复核

[变更记录](../CHANGELOG.md) · [当前设计取舍](SA-DESIGN-REVIEW.zh-CN.md) · [性能与存储实测](SA-ITERATION.zh-CN.md) · [Neo Express 交易复验](engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md) · [形式化复现](../formal/README.md)
