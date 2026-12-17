# Iara 公开源码构建与 Neo Express 复核

2026 年 12 月 14 日，本轮从 [jim8y/neo 的固定提交](https://github.com/jim8y/neo/tree/d1c844fc6b8981a1970668a6f590943e3ed33aba)单独导出构建输入，应用仓库内的[源码与测试补丁](../../contracts/native/core-compat/README.md)。该提交本身缺少 UOV 构建目标和所需的费用接口。导出过程只读取提交对象，避免把其他工作树中的未提交修改带入构建。

## 构建与验证范围

在 Windows x64 使用 .NET SDK 10.0.400 编译 Release 版本，构建无警告、无错误，1,692 项原生测试全部通过。导出测试在 Windows 和 Ubuntu 24.04（WSL）分别通过，逐个核对 Git 文件对象，差异仅涉及 11 个构建输入和 5 个测试文件。另一次新目录构建验证了 UOV 从本地 Git 镜像检出固定提交并执行 `cargo build --release --locked` 的流程。没有在远程 GitHub Actions 上重跑工作流。

使用 Node.js 24.15.0 和 Neo Express 3.10.1，7 个测试文件共 17 项通过，失败和跳过均为零。其中 11 项在四验证人网络运行，1 项在单节点运行，另有 5 项离线编码和签名检查。四个验证人位于同一台主机，各运行独立进程。各场景使用一次性私网，区块高度只在各自网络内可比。

| 本轮参与链上验证的构建 | SHA-256 |
|---|---|
| 生产版 Neo.dll | `ee9574ff018ca090a3fce3beb6ed02603b47df3a438baf88d2be71081d29ba85` |
| UOV 动态库 | `30f1aa7493db6d9f3183b01aee9bf4a964226b195d24efd8e18a33870e930ce9` |
| SQIsign 动态库 | `97842d638274480d8eeee208deb4f45c128b4bf4245fc3ae9c624f6b1a292bbc` |
| dBFT 源码补丁 | `9c2e566f987ade4e012bb21af4242fb71e203ce582aeb1a01baaffad7167ce51` |
| 16 个区块的历史验证所用 DBFTPlugin.dll | `16e490123d40e9cd0e7fafe3842f26a4c73c035f7fa56f5f5416c6e3ca6dc0a6` |

各网络的主机和插件单独编译。上表标识实际运行的节点，构建目录不同会产生不同的二进制哈希。[编译后算术检查](iara/CIL-PUBLIC-EXPORT.json)使用同一份生产版 Neo.dll，只覆盖其中三个方法。

**钱包签名接口补测。** 上述七份回执生成后，钱包对三处静态签名入口增加了 32 B 摘要检查。更新后的 Neo.dll 哈希为 `bc6e009db2f74ed456eeb355ed07cf9a4ae93f2605810cf837139ed034a4fbb7`。[编译后算术检查](iara/CIL-PUBLIC-WALLET.json)覆盖同一组方法。原生测试 1,696 项通过。加入 Falcon 与合约共同签名的费用测试后，[全套 1,697 项](VERIFICATION-AND-GATES.md)复查通过，生产版程序集哈希未变。另行复跑 8 项检查，包含 6 项四节点、1 项单节点和 1 项离线检查，全部通过。SQIsign-I 和 UOV 使用本地 .NET 签名进程，ML-DSA-65 和 Falcon 使用独立 JavaScript 签名器。高度 12 激活后，Falcon 代付开户在高度 15 落块，区块哈希为 `0x18f215d647c97b4d8dc0f4476e376a42328fa2205cdea80684a56b42b2fa26f6`。单节点费用对照与下文一致，四节点再次核对 16 个区块。补测沿用同一份 UOV 和 SQIsign 动态库。

## 开户、换钥和费用

高度 16 激活 Iara 的四节点网络在高度 14 和 15 均拒绝同一笔已签名开户请求，保留 10 GAS 预存余额。高度 16 的合约包含 27 个方法和 13 个事件。提交激活块后，该交易在高度 17 成功，账户余额为 4 GAS。三个相邻区块的版本均为 0，四个节点读到相同的父子哈希和执行结果。

| 场景 | 高度 | 区块哈希 |
|---|---:|---|
| 激活前一个区块 | 15 | `0xbc9971159c70172febf76799939c4d5219af5911d6d128a045bd5af9fb1a7677` |
| Iara 部署 | 16 | `0x6847a275f0d46eb103e5cc5d38fbf154d61c897bcd1370cfb89298add0fb76b2` |
| 首次 ML-DSA-65 开户 | 17 | `0x0cc9eb4477cdce85a861cf2efb52054cd5bbc04ce392ccced8294753e98be845` |
| SQIsign-I 开户 | 5 | `0xb1cbc7ccd2c754adfc966e94b61a33065987a13362815eda37babdd0e18fb65a` |
| SQIsign-I 转出 1 GAS | 6 | `0xacc1438a5d71638b209c73b359e3c19227b5c457f9a17ffc98f0732039c6c997` |
| UOV 低存储单价开户 | 5 | `0x37114cddff0421bffe2a13cc60a378801c00f2d3b6357016e197542888418eb5` |
| UOV 低存储单价转出 1 GAS | 6 | `0x37dc4e3d0dfb7a2a499097b12c198e553cbb3693f93814fab3c87bb35fa863e3` |
| 创世激活，Falcon 代付开户 | 6 | `0x87eb7df6cd10874beda49a82879d2bcb3c61ea7283b4b49d9a3892e048974efb` |
| 高度 12 激活，Falcon 代付开户 | 15 | `0xa1f65079927c31463c143d0da4ed1b51ffd49c58f1cdad6e9d8c1252b5c4722d` |

SQIsign-I 的开户和后续付款调用脚本分别为 288 B、203 B。UOV 的两笔脚本分别为 66,679 B、99 B。UOV 按默认存储单价仅登记公钥记录就需要 66.614 GAS，超过本地 dBFT 的 20 GAS 区块上限。四节点均拒绝了申请 70 GAS 系统费的开户请求，余额和登记记录不变。上表两笔成功交易使用独立测试网，每字节存储价格降至 10,000 datoshi。

[单节点记录](iara/public/NEO-EXPRESS-VERIFICATION.json)中，按实测值预留预算的分步开户、两次付款和一次换钥合计 12,917 B，支付 3.14242634 GAS。合并开户与首次付款后，三笔交易合计 9,490 B，支付 3.00984711 GAS。两组最后都向收款方转入 2 GAS。费用使用本次试验的网络参数和预算。

[四节点历史](iara/public/NEO-EXPRESS-VALIDATORS.json)含 13 个单交易区块，随后[同算法换钥](iara/public/NEO-EXPRESS-PQ-ROTATION.json)在高度 21 至 23 核对另外三个区块。支付地址和 60 B 代理脚本保持不变，授权纪元由 1 增至 2。回执的 `initialPublicDigest`、`rotatedPublicDigest`、`signingPublicDigest` 和 `custodyPublicDigest` 均为 `SHA256(U8(schemeId) || publicKey)`。前两项分别代表初始公钥与新公钥，后两项分别代表本笔签名公钥和执行后的授权公钥。换钥交易由旧公钥对应的私钥签名，下一笔付款由新私钥签名。

## 代付结算

高度 12 激活的私网上，赞助人在高度 13 用 ML-DSA-65 开户，高度 14 登记计划。高度 15，用户以 Falcon-padded-1024 签名完成零余额开户，赞助人扣除 6 GAS，计划余量和次数归零。

* [开户与迁移](iara/public/NEO-EXPRESS-PAYMASTER.json)中，余额不足的转出请求被拒绝，计划保留 12 GAS 和一次名额。修正后成功。两个竞争请求只结算了一笔。
* [指定收款人和来源](iara/public/NEO-EXPRESS-PAYMASTER-TARGETED.json)中，未授权收款人、错误转出人及遗漏必需转账均被拒绝。随后两次各转入 1 GAS。
* [指定应用](iara/public/NEO-EXPRESS-PAYMASTER-APPLICATION.json)中，应用返回失败、签名人不在名单内、活动编号不符或超过两次个人限额均不会消耗额度。两位用户共完成三次有效调用。
* [无计划对照](iara/public/NEO-EXPRESS-SPONSORSHIP.json)中，四个节点均拒绝无授权代付。对照组由付款人逐笔签名，普通交易在高度 9 执行失败后仍扣费，高度 10 修正金额后成功。

## 复核方法和边界

按[准备导出目录](../../contracts/native/core-compat/README.md)和[临时主机说明](../../tests/localchain/PAYMASTER.md)构建后，在仓库根目录运行下列命令。每次运行使用新的验证人和私有网络，交易和区块哈希将改变。

```powershell
node --test --test-concurrency=2 tests/localchain/neo-express-activation.integration.cjs tests/localchain/neo-express-signers.integration.cjs tests/localchain/neo-express-paymaster.active.cjs tests/localchain/neo-express-paymaster.fork.cjs tests/localchain/neo-express.integration.cjs tests/localchain/neo-express-validators.integration.cjs tests/localchain/neo-express-sponsorship.integration.cjs
```

四节点回执可离线检查区块头、单交易 Merkle 根和验证人签名。交易见证、账户及余额在运行期间由节点逐项核对。摘要本身无法还原完整交易或执行状态。本轮仅覆盖上列场景，[本地集成构建](IARA-EXPRESS.zh-CN.md)的其他实验单独保留。

运行 `node --test tests/localchain/paymaster-receipts.test.cjs tests/localchain/validator-agreement.test.cjs` 可复核两组归档。运行 `python -B -m unittest discover -s formal/research -p test_address_continuity.py` 可核对两份构建中的公钥摘要、账户地址和授权纪元。
