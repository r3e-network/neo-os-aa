# Neo N3 SmartAccount 与后量子协议（Witness-First）

[English](README.md) · [规范草案](NEO_SmartAccount_Protocol.md) · [参数表](profile.json) · [原生 ABI](smartaccount-native.abi.json) · [NEP 提交件](neps/README.md)

**协议与 ABI `1` · 记录格式 `1` · 激活分叉 `HF_Iara` · 新日常密钥首选 `Falcon-padded-1024 (0x09)`**

## 账户身份与日常密钥

传统账户的 40 B 单签脚本内嵌 P-256 公钥。后量子账户从首次付款起就使用 60 B SmartAccount 脚本。更换密钥或算法时，原账户标识和收款地址保持不变。

新单钥账户可选择 `neo-sa-origin/v1`。钱包用专用 ML-DSA-65 子密钥开户，在同一笔交易中换入独立的日常密钥。确认交易成功和当前权限后再收款。助记词与附加口令可用于定位账户，不能代替独立签名器。换到同算法的另一把密钥也不能消除该算法整体失效的影响。

[钱包与恢复](../docs/SA-WALLET-EXPERIENCE.zh-CN.md) · [九份 NEP 评审索引](https://github.com/neo-project/proposals/issues/245)

## 开户后见证如何变小

开户时，`01` 证明提交算法号、公钥和签名。交易执行时由 `bootstrapAccount` 登记算法号和公钥。后续单签证明只需 `00 || signature`，节点从链上授权记录读取密钥。下表包含调用脚本、60 B 验证脚本和两个长度前缀。存储与执行另行计费。

| Iara 启用的后量子签名 | 开户见证 | 后续付款见证 | 选择时需要考虑 |
|---|---:|---:|---|
| `09` Falcon-padded-1024 | 3,142 B | 1,348 B | 新日常密钥首选。签名设备须支持这个变体。 |
| `04` ML-DSA-65 | 5,330 B | 3,377 B | 原密钥可继续使用。每笔少传 1,953 B。 |
| `03` UOV-Is-pkc | 66,745 B | 161 B | 按 100,000 datoshi/B 计算，66,614 B 的公钥记录需 66.614 GAS。若单块系统费上限为 20 GAS，首次登记无法入块。 |
| `08` SQIsign-I-p324-3 | 352 B | 265 B | 验证成本较高。需备份 270 B 私钥或受保护的引用。 |

算法号与证明标签各自编码。`01` 和 `02` 两个 ECDSA 算法也在 Iara 启用，`05`、`06`、`07` 仍为预留。设备缺少所选算法时，钱包应停止操作并提示用户，禁止自动替换算法。

## Neo N3 中的验证与付费

1. 钱包构造原生 `Transaction v0`。`Transaction.Nonce`、`ValidUntilBlock` 与 dBFT 终局性提供交易级防重放。四个签名域分别是 `DsaTx`、`DsaAdmin`、`DsaGuardian` 和 `DsaMsg`。
2. 代理脚本在 `TriggerType.Verification` 调用 `SmartAccount.verify(accountId, proof)`。账户可用单钥、门限或受限会话授权。合约执行期间，`Signers[i].Scopes` 继续限制见证可用范围。
3. `Signers[0]` 支付 GAS。普通用户可自行付费，独立付款人也可逐笔签名。[Paymaster](neps/nep-smartaccount-paymaster.md) 允许赞助人预授权计划。用户仍须签名，代付只覆盖满足条件、执行成功且被区块接纳的操作。

[部署说明](../docs/engineering/IARA.md)列出激活边界。算法注册表、SmartAccount 和 Paymaster 共用高度 H。若服务在 H 首次部署，最早可在 H + 1 开户或安装计划。新计划最早可在 H + 2 代付。验证阶段依赖已提交的父状态。

## 目录清单

- [`NEO_SmartAccount_Protocol.md`](NEO_SmartAccount_Protocol.md) — 完整规范正文（含全部 `REQ-SA-*` 编号）。
- [`profile.json`](profile.json) — 机器可读参数表（`JCS = 1,917 B`，`profileDigest = 7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e`）。
- [`smartaccount-native.abi.json`](smartaccount-native.abi.json) — 封闭的 27 方法 / 13 事件原生 ABI。
- [`requirements.json`](requirements.json) — 稳定需求注册表（`16` 个域共 `55` 条需求）。
- [`gen_vectors.py`](gen_vectors.py) 与 [`vectors.json`](vectors.json) 覆盖代理脚本、四个签名域、证明大小与钱包样例。
- [`verify_protocol.py`](verify_protocol.py) — 独立离线校验套件（RFC 8785 指纹、NeoVM 字节码、向量复算、ABI 一致性、需求锚点与 NEP-1 合规检查）。
- [九份 NEP 草案](neps/README.md)已分别提交独立讨论与草案 PR，见[上游评审索引 #245](https://github.com/neo-project/proposals/issues/245)。运行 `python -X utf8 -B -m unittest protocol.test_nep_publication` 核对本地提案。
