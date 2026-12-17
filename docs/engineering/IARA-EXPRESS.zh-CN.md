# Iara 账户系统的 Neo Express 验证

2026 年 12 月 14 日，15 个测试文件共 25 项通过，无失败或跳过。其中 17 项运行在四验证人网络，3 项在单节点上运行，另有 5 项离线检查交易编码和签名。独立执行的本地链辅助测试另有 40 项通过。

本组检查在私有网络上使用同一份生产节点程序集，按区块高度同时启用签名注册表、SmartAccount 和代付。四个验证人在高度 16 观察到完整的 27 个方法和 13 个事件。高度 15 的父状态仍没有该合约，开户见证无法通过。高度 16 提交后，同一笔预签名 ML-DSA-65 开户交易在高度 17 成功。

## 开户和支付

| 账户方案 | 实测结果 | 开户与下一笔支付的调用脚本长度 |
|---|---|---|
| SQIsign-I | 默认政策下开户，随后转出 1 GAS | 288 B 和 203 B |
| Falcon-padded-1024 | 赞助人预先登记计划，用户用独立的 JavaScript 签名器零 GAS 开户 | 本组只测代付开户 |
| UOV-Is-pkc | 默认政策拒绝 70 GAS 的开户预算。四个节点均返回 `-505`，账户、登记表和余额不变 | 66,679 B 的签名开户调用脚本已通过网络费报价 |
| UOV-Is-pkc | 在独立测试网将存储单价调至每字节 10,000 datoshi 后开户，随后转出 1 GAS | 66,679 B 和 99 B |

**UOV 的限制来自首次登记成本。** 默认单价为每字节 100,000 datoshi，仅登记 66,614 字节的记录就需要 66.614 GAS，超过测试网络 dBFT 的 20 GAS 区块系统费上限。降低单价影响整个网络，试验没有调整正式经济参数。两种算法都由[本地签名进程](../../tests/localchain/NativeSigner.cs)创建临时密钥并签名。节点从已登记的公钥验证后续支付。

下表列出各独立网络中四个节点一致返回的区块哈希。重新运行会产生新的创世块和交易。

| 场景 | 高度 | 区块哈希 |
|---|---:|---|
| Iara 部署 | 16 | `0x584e2556419a7f9a256acc5b4ca5f276ce46d00ebfa971bfae15d86a7c0cdba7` |
| ML-DSA-65 开户 | 17 | `0x44956dbe1d203cb0ac6a18df98ea9b1d247f1db01f88edab405d337efca76b03` |
| SQIsign-I 开户 | 7 | `0xf4ad29e38b92a8f200d801d26dc73ec9320ae85a913a28bfe5fac87a87f89555` |
| SQIsign-I 支付 | 8 | `0x3fe9b8fbbe65ebf87a48381cd9b7568e0e42aa3db198a21d00e86dcd29e16d4e` |
| UOV 低存储单价开户 | 5 | `0xe760d2befd35f4f7faa6a1e385f20499106a422161a780642adaa4cc3afd0621` |
| UOV 低存储单价支付 | 6 | `0x47613e2873dd842e0d69088de4835d7f0ecda8c953858824448f1f3d2d7312fb` |
| 创世激活，Falcon 代付开户 | 6 | `0x974e571bb95b2f14b8974d726710662aaf489dbfbd5878a6ac84ba3439387412` |
| 高度 12 激活，Falcon 代付开户 | 15 | `0x3cdef70bfbede43e486f8daf335e14c5558efcb1d8e7e8b4eb2dfbb5dbe57100` |

## 授权与结算

在高度 12 激活的网络上，赞助人在高度 13 用 ML-DSA-65 开户，在高度 14 登记代付计划。高度 15，用户使用 Falcon-padded-1024 签名开户。四个节点读到同一公钥，赞助人扣除 6 GAS，计划剩余额度和次数均为零，用户余额仍为零。

迁移资金不足时，代付请求在入块前被拒绝，计划次数和金额均保留。没有计划时，代付见证同样被拒绝。对照组单独由付款人签字，失败的普通交易入块并扣费。另行核对了指定转出人、收款地址、合约方法、每人次数、计划撤销、区块重建、原址换钥、门限和恢复状态。四节点历史测试逐块核对了 16 个区块。

## 构建身份

使用 Windows x64、.NET SDK 10.0.116、Node.js 24.15.0 和 Neo Express 3.10.1。核心依赖来自本地集成工作树，基线为 `cb8bcc39a60b1ab90b8a23434bb8b3a647777a21`，包含该提交之外的本地变更。每个测试网络从同一固定源码独立编译临时主机和 dBFT 插件，网络之间的插件二进制哈希可能不同。

| 对象 | SHA-256 |
|---|---|
| 生产 Neo.dll | `09650bd3bd00400e04865169f624ab4f03cc3a5e3be86fce915b70fddf8c8ec0` |
| UOV 动态库 | `2d210249e9f35d2b4abeb5fe73ad9fd293561d6c9c08434517b82ad7ecd14c75` |
| SQIsign 动态库 | `97842d638274480d8eeee208deb4f45c128b4bf4245fc3ae9c624f6b1a292bbc` |
| dBFT 补丁 | `9c2e566f987ade4e012bb21af4242fb71e203ce582aeb1a01baaffad7167ce51` |
| 16 块历史核对网络的 DBFTPlugin.dll | `557e19ba6527b139dab581df29177426ecb3ef9c760f7b9c9876e2b16cf86067` |

## 验证边界

四个验证人是同一台 Windows 主机上的独立进程。测试检查真实交易、签名、执行结果和账户状态，未模拟跨主机网络故障。所有试验密钥仅用于一次性网络，报告不保留密钥或节点配置。

单独执行的[原生时间线测试](../../formal/research/ActivationTimeline.cs)覆盖创世、高度 1、高度 3 和省略 Iara 四种配置，全部通过。[门限开户研究](../../contracts/native/research/GenesisReferences/GenesisReferences.cs)的四项临时构建测试也通过，两份结果 JSON 与归档逐字节相同。研究补丁仅用于实验，未装入上述节点。这两组 C# 测试均未计入 Neo Express 的通过数。

[运行方法](../../tests/localchain/PAYMASTER.md)使用独立的 Release 构建目录。复核时应同时检查参与节点的核心程序集、共识插件、UOV 与 SQIsign 库以及分叉配置。构建产物或政策不同的网络需要重新验证。

## 本轮回执

[单节点开户、付款与跨算法换钥](iara/NEO-EXPRESS-VERIFICATION.json)、[四节点后量子密钥轮换](iara/NEO-EXPRESS-PQ-ROTATION.json)及[验证人历史](iara/NEO-EXPRESS-VALIDATORS.json)均由同一构建产生。代付证据包括[开户迁移](iara/NEO-EXPRESS-PAYMASTER.json)、[地址限制](iara/NEO-EXPRESS-PAYMASTER-TARGETED.json)与[指定应用](iara/NEO-EXPRESS-PAYMASTER-APPLICATION.json)。上一级目录中的同名文件仅用于复现早期实验。
