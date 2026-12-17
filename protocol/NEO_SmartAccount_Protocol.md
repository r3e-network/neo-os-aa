# Neo N3 原生抗量子与 SmartAccount 协议（Witness-First 规范）

**状态：协议设计与验证规范（无已上线历史包袱，全新干净设计）** · 2026-12-11
**协议 / ABI** `1` · **记录 Schema** `1` · **新账户推荐** `Falcon-padded-1024 (0x09)` · **统一激活** `HF_Iara`

---

## 账户类型速查（非规范性说明）

传统 Neo N3 单签和多签继续使用原有脚本。新账户只使用 60 B SmartAccount 代理，初始密钥可选 ECDSA、UOV-Is-pkc、SQIsign-I、Falcon-padded-1024 或 ML-DSA-65。持有人可直接作为 Signers[0] 自付 GAS，无需切换地址。

后量子协议定义签名算法、编码和生命周期。SmartAccount 负责账户标识、交易鉴权和权限管理。同一笔交易可由传统账户和一个或多个代理账户共同签署。

### 一个账户，一份验证脚本

网络在 `HF_Iara` 同时激活算法表、SmartAccount 和 Paymaster。父状态尚无账户服务时，钱包必须提示用户等待部署确认。新账户没有免登记的旁路脚本。

1. 用初始带标签公钥派生单钥 `accountId`，固定 `VerificationScript = proxyScript(accountId)`。钱包保存原始标识和收款地址。
2. 首笔付款用 `0x01` 证明，调用 `bootstrapAccount` 后继续转账。后续单签用 `0x00` 证明。算法和公钥从链上读取。
3. 换钥或启用门限、会话时，继续使用原始标识和同一份脚本。授权证明放入 `InvocationScript`，不把新算法、新公钥或策略重新写进地址。

这是尚未上线的草案修订。测试网需同步更新节点、SDK、钱包、签名设备和发现接口，重新生成测试数据。传统账户、区块头和共识消息保持原规则。

## 0. 设计原则：扎根 Neo N3 原生模型

Neo N3 在创世即原生具备 EVM 所缺乏的四项核心原语：
1. **`Signers[0]`（`tx.Sender`）原生支付 GAS**。自付时由本人签名。代付时赞助方可以事先签署费用计划，交易携带限定用途的 `0x05` 证明。该证明不授予合约对赞助方资产的支配权。
2. **`Signers[i].Scopes`（`WitnessScope`）**：`None`、`CalledByEntry`、`CustomContracts`、`CustomGroups`、`WitnessRules` 在共识层精准限制代理权限。
3. **`TriggerType.Verification` + `Contract.verify()`**：任何地址本质上都是可编程验证脚本，账户抽象属于 `Verification` 阶段而非 `Application` 包装调用。
4. **`Transaction.Nonce` + `ValidUntilBlock` + dBFT 单块终局**：免除账户级顺序 nonce 依赖与链上过期清理，**免除链上 nonce 存储费用**。

据此，本规范彻底移除 ERC-4337 式外壳（不再有 `UserOperation` 13 字段封装、`executeUserOp`、`validateUserOp`、链上 `0x56` nonce 表、单目标调用限制、16 KiB 门限天花板、19 字段退化发布表或 9 个冗余签名域），将协议收敛为两层极简正交架构：

- **统一签名入口** 新账户的每位签名者都向固定代理提交一份证明，密钥类型由开户证明或链上记录给出。
- **SmartAccount 原生单例（地址不变、Witness-First）**：确定性 60 B 代理地址，既支持单钥 `0x01` 开户也支持企业/DAO **直接门限 `0x04` 创世开户**，日常任意 Neo N3 脚本（单转、批转、DeFi 组合调用、NEO 投票、领 GAS）以及通用作用域委托 Scoped Delegation（`0x03`，适配 AI Agent、自动化策略、游戏会话、企业操作员）与链上通用消息验签 `verifyMessage`（`DsaMsg`）全部直接归于 `SmartAccount` 原生协议；换钥（`rotateCustody`）与内置 M-of-N 门限（紧凑位图 `0x02` 最高 **10-of-10 ML-DSA-65** 仅 `33,096 B`）永不改变收款地址。

本文中的「**必须 / 不得**」（MUST / MUST NOT）为共识或强制互操作要求；「**应**」（SHOULD）为推荐实践。每个规范性条款均绑定唯一稳定编号 `REQ-SA-<DOMAIN>-<NNN>`，登记于 [`protocol/requirements.json`](requirements.json)。

---

## 1. 标识、编码与核心地址

### 1.1 四个核心标识（`REQ-SA-IDENT-001` .. `004`）

| 标识 | 长度与定义 | 唯一用途 |
|---|---|---|
| `keyHash` | **32 B** = `SHA256(U8(schemeId) ‖ publicKey)` | 唯一标识某个算法下的一把已登记公钥；登记本身不授予任何账户权限（`REQ-SA-IDENT-001`） |
| `accountId` | **20 B** = `keyHash[0:20]`（`0x01` 单钥开户）或 `SHA256(0x02 ‖ U8(M) ‖ U8(N) ‖ sortedMemberKeyHashes)[0:20]`（`0x04` 直接门限开户），禁止全零 | SmartAccount 永久主键，仅在 `bootstrapAccount` 时派生一次（`REQ-SA-IDENT-002`） |
| `address`（SmartAccount） | **20 B** = `ScriptHash(proxyScript(core20, accountId))` | 账户唯一收款、持币及 `tx.Signers[k].Account` 地址；换钥与门限变更永不变更（`REQ-SA-IDENT-003`） |
| `receivingAddress` | Base58Check(version ‖ ScriptHash(proxyScript)) | 原始标识始终不变。钱包不得用当前密钥重算已开户地址（`REQ-SA-IDENT-004`）。 |

### 1.2 字节编码与核心合约派生（`REQ-SA-ENC-001` .. `003`）

- 协议内部全部 `Hash160`（20 B）与 `UInt256`（32 B）均采用 Neo **线序**（wire-order），仅在 `0x…` 十六进制显示边界反序；Neo N3 地址编码为 `Base58Check(0x35 ‖ wire20)`（直接拼接线序 20 B，不反序）（`REQ-SA-ENC-001`）。
- PUSHDATA 采用最小规范编码：`len ≤ 255` 用 `0x0C ‖ U8(len)`；`256..65,535` 用 `0x0D ‖ LE16(len)`；`≥ 65,536` 用 `0x0E ‖ LE32(len)`（`REQ-SA-ENC-002`）。
- 固定原生合约地址 `core20` 离线派生自 **38 B** 脚本（`REQ-SA-ENC-003`）：
  ```
  coreScript = 38 ‖ 0C 14 ‖ 00*20 ‖ 10 ‖ 0C 0C ‖ UTF8("SmartAccount")   // 38 B
  core20     = RIPEMD160(SHA256(coreScript))
             = wire: 8480150c393799ced53e53c5fa7e7d22f0c38d39
             = display: 0x398dc3f0227d7efac5533ed5ce9937390c158084
  ```
  严禁使用 36 B 朴素拼接；节点与钱包启动时必须自检比对 `core20`。

### 1.3 参数表、指纹与三层参数演化规则（`REQ-SA-ENC-004` .. `005`）

机器可读参数表为 [`protocol/profile.json`](profile.json)（RFC 8785 规范 JSON 恰 **1,917 B**，`protocolVersion=1`、`abiVersion=1`、`recordSchemaVersion=1`），指纹计算为：
```
profileDigest = SHA256(UTF8("NeoSmartAccount/Profile") ‖ RFC8785(profile.json))
              = 7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e
```

**三层参数与四版本号演化矩阵（`REQ-SA-ENC-005`）**：

| 参数分层 | 涵盖内容 | 变更机制与版本号影响 |
|---|---|---|
| **Protocol Constants（协议常量）** | `core20`、`60 B` 脚本模板、`keyHash` 与 `0x02` 门限创世哈希、四大签名域前像、二进制存储记录布局 | 仅破坏性共识升级变更；同步递增 `protocolVersion` / `recordSchemaVersion`，重算 `profileDigest` |
| **Network Parameters（网络参数）** | `networkMagic`、`HF_Iara`、方案生命周期表、`40,320` 块基线时间锁 | 经由发布清单、`ProtocolSettings` 与 `getProtocolInfo()` 发现；仅修改基线常量或协调硬分叉方案表时更新 `profileDigest`，普通网络高度配置通过链上只读接口实时读取 |
| **Economic Parameters（经济参数）** | `StoragePrice`、`FeePerByte`、`ExecutionFeeFactor`、`MillisecondsPerBlock`（Ledger / Policy 治理策略值） | 由委员会链上动态治理；**永不触发** `protocolVersion` / `abiVersion` / `recordSchemaVersion` / `profileDigest` 升级，钱包必须按目标块高读取并按块校准（`getProtocolInfo()` 第 8 项（索引 7）`storagePrice` 与 `Policy` 接口不得缓存为常量） |

---

### v1 长期兼容边界

新实现必须保留已开户身份的原始 60 B 脚本、原生目标、`verify` 方法、参数顺序、只读调用和布尔结果。不得从新公钥重新派生已有身份。激活新签名算法、修改治理方法或迁移内部记录时继续接受原入口，并按相应历史高度解释旧证明。静态参数指纹只承诺参数 JSON，不表示所有协议文本、构建版本和网络状态相同。

## 2. 跨密码学家族算法表（`REQ-SA-SCHEME-001` .. `005`）

为消除「全部后量子方案押注在单一格密码家族」的集中风险，协议定义开放的无符号 1 字节算法标识空间（`schemeId ∈ 0x01..0xFF`，`0x00` 非法、`0x05` 永久保留；首发基线表包含 `01..09`），具有固定公钥和签名长度、可按现有证明独立验签且满足资源约束的新算法通过**单一描述符条目**及分阶段硬分叉接入 `CryptoLib` 注册表，**零修改** `SmartAccount` 状态布局、`60 B` 脚本、签名域或 Layer-2 策略守卫合约，并正式引入 **NIST FIPS 205 `SLH-DSA-SHA2-128s-pure`（`0x07`，仅依赖 SHA-256 假设）** 作为跨家族纯哈希候补（`REQ-SA-SCHEME-001`）：

| ID | 算法与模式 | 家族 | pk / sig (B) | Verify CPU | DB 行 / 费 (@100k) | SmartAccount 单签 Inv / 最高门限 | 基线状态 (`HF_Iara`) |
|---:|---|---|---:|---:|---:|---|---|
| `01` | `secp256r1-SHA256-prehashed`（严格规范 low-S：`1 ≤ s ≤ n/2`） | ECDSA | 33 / 64 | 32,768 | 71 B / 0.071 GAS | 67 B / **10-of-10** | **Active (1)** |
| `02` | `secp256k1-SHA256-prehashed`（严格规范 low-S：`1 ≤ s ≤ n/2`） | ECDSA | 33 / 64 | 32,768 | 71 B / 0.071 GAS | 67 B / **10-of-10** | **Active (1)** |
| `03` | `UOV-Is-pkc-OV16-160-64` | MQ | 66,576 / 96 | 32,768 | 66,614 B / 66.614 GAS | 99 B / **10-of-10** | **Active (1)** |
| `04` | `ML-DSA-65-pure`（FIPS 204，空 ctx） | Lattice | 1,952 / 3,309 | 1,048,576 | 1,990 B / 1.990 GAS | 3,313 B / **10-of-10** | **Active (1)** |
| `05` | `FN-DSA-512-reserved` | Lattice | — | — | — | — | **Reserved (0)**（永久保留） |
| `06` | `Falcon-padded-512` | Lattice | 897 / 666 | 524,288 | 935 B / 0.935 GAS | 670 B / **10-of-10** | **Reserved (0)** |
| `07` | `SLH-DSA-SHA2-128s-pure`（FIPS 205） | Hash | 32 / 7,856 | 524,288 | 70 B / 0.070 GAS | 7,860 B / **8-of-10** | **Reserved (0)**（跨家族对冲） |
| `08` | `SQIsign-I-p324-3` | Isogeny | 83 / 200 | 8,388,608 | 121 B / 0.121 GAS | 203 B / **10-of-10** | **Active (1)** |
| `09` | `Falcon-padded-1024` | Lattice | 1,793 / 1,280 | 262,144 | 1,831 B / 1.831 GAS | 1,284 B / **10-of-10** | **Active (1)**（推荐） |

首次单钥开户的 InvocationScript 按 `03 / 04 / 08 / 09` 分别为 66,679 / 5,266 / 288 / 3,078 B。日常单签只携带标记与签名。推荐值只用于钱包新建账户时的选择，不能改变既有账户、静默回退或代替签名器能力检查。SQIsign-I 的单签也要由每个验证人执行。UOV 登记一把新公钥在上表费率下就需要 66.614 GAS，若单块系统费上限为 20 GAS，预登记和代付都不能绕过这一上限。钱包应预估完整交易成本并提示用户重新选择。见 [Iara 部署与参数](../docs/engineering/IARA.md)。

- **验签分工** SmartAccount 从当前权限和证明解析签名者，CryptoLib 根据登记方案验签。传统 CheckMultisig 保持原规则。
- **状态编码（`REQ-SA-SCHEME-002`）**：`0 = Reserved/Inactive`、`1 = Active`、`2 = Retiring`。`Active` 可新登记、开户、换入、加入门限并验签；`Retiring` 可继续已登记凭据/已有门限成员验签，但不可用于新登记、开户、换入或新增门限成员；`Reserved/Inactive` 一律拒绝新授权与验签（`05` 永久保留不可激活）。
- **激活门、静态指纹与动态演化（`REQ-SA-SCHEME-003`）**：`06`、`07` 从 `Reserved (0)` 升级为 `Active (1)` 必须经新的协调硬分叉，并在发布前补齐四项审查材料：① 源码/构建产物哈希固定钉（provider revision pin + 二进制产物 SHA-256 校验）；② 跨至少两套独立实现的 KAT 与畸形公钥/签名拒绝向量；③ 最坏耗时与共享见证预算实测；④ 独立密码学、共识与安全审查。保留编号永不烧号或重分配。**版本演化与 fail-closed 发现**：`profileDigest` 固定承诺首发基线参数及 `01..09` 静态基线；若后续协调硬分叉新增 `schemeId > 9`，客户端/SDK 须同步读取 `getProtocolInfo().schemeStatuses` 与 `getSchemeInfo(schemeId)`，但对未知 `id > 9` 在缺少已验签本地/链上描述符（明确声明 `family` 与 `isPostQuantum`）前一律按 `Unknown / isPostQuantum = false` 处理（**fail-closed**），严禁仅凭 `schemeId > 9` 自动赋予抗量子信任标记。
- **缺库强制安全停机（`REQ-SA-SCHEME-004`）**：节点启动自检必须调用每个 `Active` / `Retiring` 方案的原生库尺寸校验接口（`WireSizes` / `SigningSizes`）；若库缺失、产物哈希不符或自检失败，节点必须**立即停止参与共识与验签**，严禁逐笔抛出异常或返回「签名无效」。
- **算法生命周期与独立的抗量子属性（`REQ-SA-SCHEME-005`）**：
  - **四阶段生命周期**：① **`Reserved (0)`**：仅占位编码，禁止登记、开户、换入与验签；② **`Active (1)`**：允许新登记、`bootstrapAccount`、`rotateCustody`、加入 `0x57` 门限/`0x5A` 守护人/`0x59` 委托及日常验签；③ **`Retiring (2)`**：禁止新登记、新开户、换入、新加入门限/守护人或签发新委托，但继续允许 已登记凭据作为现有 `custody`/门限/守护人完成迁移或降门限校验，硬件与钱包须引导用户尽快轮换并阻止新增使用；④ **`Post-Retirement`（完全退役，后续硬分叉治理决定）**：仅保留历史区块回放/审计边界定义，若需停止消费必须在协调硬分叉前给出充足迁移窗口，禁止静默无预警失效。
  - **历史可见性**。按网络配置将描述符的 `introduced`、`activation`、`retiring`、`retired` 映射为高度，每阶段包含起始块。引入不得晚于启用，过渡必须晚于启用，完全停用必须晚于过渡。可省略尚未计划的后续阶段，不得跳过前序阶段。01 至 09 默认从 HF_Iara 可见。未来编号默认随启用出现，需要提前公布的编号必须给出引入分叉。引入前单查返回 Null，列表省略。引入后按阶段返回 0、1、2、0。停用后保留编号和描述，历史查询使用相应历史高度。以上发现语义以账户服务可调用为前提。网络不得发布顺序无效的计划。
  - **独立属性**。分别说明网络是否支持 PQ、当前主授权和守护人是否各自必须使用 Active PQ、委托使用什么算法、待处理事项将改变什么。所有凭据使用 PQ 与强制多种算法联合签名是两种目标。不得按单一等级推断另一项，也不由账户签名推断 dBFT 验证人已升级。不可取得完整状态时必须披露未知范围。客户端可保留既有摘要标签，须按 §7 另查授权范围。

---

## 3. 后量子签名与账户服务

1. 所有新账户使用 §4.1 的同一份 60 B 代理脚本（`REQ-SA-NATIVE-001`）。收款地址只由原始账户标识与固定代理代码决定。
2. 调用脚本仅压入一次 proofBlob。以 ML-DSA-65 为例，开户调用脚本占 5,266 B，后续单签占 3,313 B，完整见证分别为 5,330 和 3,377 B（`REQ-SA-NATIVE-002`）。
3. 账户交易共用 DsaTx。硬件签名器必须核对当前网络、合约、账户、代际、名单版本和交易哈希，按 §4.3 组装前像（`REQ-SA-NATIVE-003`）。
4. 节点只在应用阶段完成登记。验签时读取公共密钥表和当前权限，密钥登记本身不授予支付权。没有控制记录时只接受相应的开户流程（`REQ-SA-NATIVE-004`）。

## 4. SmartAccount（Witness-First 原生单例）

SmartAccount 对采用代理地址的签名者统一执行交易鉴权与账户管理。Verification 只读验签，首次建户由 Application 中的 `bootstrapAccount` 复验后写入密钥表 `0x60 ‖ keyHash32 → U8(schemeId) ‖ publicKey` 并建立账户控制记录 `0x51`。密钥登记本身不授予账户权限。后续 `0x00` 按当前保管密钥、`0x02` 按已提交名单与位图、`0x03` 按会话授权定位密钥，均不得重复携带算法号或公钥。节点从登记记录解析算法与公钥，核对当前授权和算法状态。换钥仅改变现行权限，保留原 ID 和代理地址。其他签名者各自独立验签。

### 4.1 固定 60 B 代理脚本与 NeoVM 栈约定（`REQ-SA-SA-001`）

每个 `accountId` 对应唯一确定的 **60 B** `VerificationScript`（`proxyScript`）：
```
0C 14 ‖ accountId(20 B) ‖ 12 C0 15 ‖ 0C 06 ‖ UTF8("verify") ‖ 0C 14 ‖ core20(20 B) ‖ 41 62 7D 5B 52
```
执行顺序（NeoVM 标准 `Helper.VerifyWitness`）：
1. 引擎先执行 `InvocationScript`（必须恰好为单个最小规范推入 `P(proofBlob)`，`REQ-SA-SA-002`），将 `proofBlob` 压入操作栈：`[proofBlob]`；
2. 再执行 `proxyScript`：压入 `accountId`（`[proofBlob, accountId]`），执行 `PUSH2(0x12) PACK(0xC0)` 弹出栈顶两项打包为参数数组 `[accountId, proofBlob]`，以 `CallFlags.ReadOnly(0x15)` 调用 `SmartAccount.verify(accountId, proofBlob)`；
3. `verify` 返回精确 `Boolean true` 方可通过见证验证。

### 4.2 精简二进制 `proofBlob` 格式（`REQ-SA-SA-003`、`REQ-SA-SESSION-001`）

`proofBlob` 首字节为模式标签 `tag`，解码器必须消费至缓冲末尾且不允许任何尾部字节：
- **`tag = 0x00`（单钥支付授权）**：`0x00 ‖ rawSig`
  - 仅在账户 `mode == 0`（单钥模式）时合法；`rawSig` 长度必须精确等于当前 `custodySchemeId` 的签名长度；按 `DsaTx(epoch, rosterGen)` 验签。ML-DSA-65 单签仅 **3,310 B**（`InvocationScript` **3,313 B**）。
- **`tag = 0x01`（首笔无前置单钥开户授权）**：`0x01 ‖ U8(schemeId) ‖ pk ‖ rawSig`
  - 仅用于尚未建户且 `tx.Script` 以 `P(accountId) ‖ PUSH1(0x11) ‖ PACK(0xC0) ‖ PUSH15(0x1F) ‖ P("bootstrapAccount") ‖ P(core20) ‖ SYSCALL(627d5b52)` 开头的建户交易（其后可紧跟任意其他业务脚本调用）；
  - 要求 `schemeId` 为 `Active`、`pk`/`rawSig` 长度精确匹配、`SHA256(U8(schemeId) ‖ pk)[0:20] == accountId`（且非零）、`0x51 ‖ accountId` 与 `0x11 ‖ proxyAddress` 均不存在、且按 `DsaTx(epoch=0, rosterGen=0)` 验签通过。
- **`tag = 0x02`（紧凑位图 M-of-N 钥匙门限授权）**：`0x02 ‖ LE16(signerMask) ‖ rawSig_0 ‖ … ‖ rawSig_{M-1}`
  - 仅在账户 `mode == 1`（门限模式）时合法；`signerMask` 非零且不得设置超出 `N-1` 的高位，`PopCount(signerMask)` 必须精确等于当前已提交门限人数 `M`；各 `rawSig` 必须**严格按 `0x57 ‖ accountId` 名单中对应置位比特的升序索引**顺序排列，每名被选成员须在 `0x60` 处于 `Active` 或 `Retiring`；逐项验 `DsaTx(epoch, rosterGen)`，任一失败立即返回 `false`（不退费，不尝试第 `M+1` 位）。相比每成员随包重复附带 32 B `keyHash`，`10-of-10` 下每笔节省 **319 B**（ML-DSA-65 仅 **33,096 B** `InvocationScript`）。
- **`tag = 0x03`（三模式作用域委托 Session Key 签名，`REQ-SA-SESSION-001` .. `003`）**：`0x03 ‖ sessionKeyHash32 ‖ rawSig`
  - 钱包估算网络费时，用完整见证计算出的最终网络费加上系统费，与所有会话签名者的最低单笔上限比较，等于上限时允许。交易验证仍检查交易中声明的两项费用。Oracle 回调按原交易的费用和作用域复核，按回调高度检查会话截止，不重新提交原请求。
  - 用于经 `grantSessionKey` 显式授权的临时委托密钥（**Scoped Delegation**，统一覆盖 AI Agent、DeFi 自动化机器人、订阅授权、游戏会话及企业限权操作员）；要求 `0x59 ‖ accountId ‖ sessionKeyHash32` 存在、成员在 `0x60` 处于 `Active` 或 `Retiring`、三重代际严格匹配 `(session.Epoch, session.RosterGen, session.SessionEpoch) == (control.Epoch, control.RosterGen, control.SessionEpoch)`（换钥、`applyThreshold` 均令 `Epoch` 递增、`revokeAllSessions` 令 `SessionEpoch` 递增，任一动作皆可 O(1) 自动吊销全量旧委托）、在交易级 `verify` 下强制 `verifyHeight ≤ session.ValidUntilBlock && tx.ValidUntilBlock ≤ session.ValidUntilBlock`、且单笔总手续费严格封顶 `tx.NetworkFee + tx.SystemFee ≤ session.MaxFeePerTx`（防 GAS 抽干）。
  - 双模式原生作用域隔离与递归 `WitnessRules` 边界约束（`allowedContract != 0 && allowedContract != core20 && allowedContract != proxyAddress`，布尔条件 AST 递归深度严格 `< WitnessCondition.MaxNestingDepth` 且不得超过节点评估预算）：
    - **`scopeMode = 1`（`DirectContract`，单目标合约）**：接受 `Scopes == WitnessScope.CustomContracts` 且 `AllowedContracts == [session.AllowedContract]`，**或** `Scopes == WitnessScope.WitnessRules` 且规则组满足归纳式边界 soundness（至少一条 `Allow`，所有 `Allow` 规则的顶层及嵌套条件树必须蕴涵 `ScriptHash == session.AllowedContract`：`And(l, r)` 至少一侧蕴涵该边界、`Or(l, r)` **两侧都必须**蕴涵该边界、`Not`/`Group`/`CalledByGroup`/`CalledByEntry` 永不独自满足合约边界）；
    - **`scopeMode = 2`（`CalledByGuard`，外部无重入 `PolicyGuard` 策略守卫）**：要求 `Scopes == WitnessScope.WitnessRules` 且每条 `Allow` 规则的归纳条件 AST 必须蕴涵 `CalledByContract == session.AllowedContract`（同样遵循 `And` 任一侧、`Or` 双侧皆须蕴涵边界，`Group`/`CalledByGroup` 不可绕过边界，支持叠加 `Deny` 与 `And(CalledByContract(guard), ScriptHash(GAS))` 收窄）；NeoVM 在调用 `allowedContract`（Layer-2 **`PolicyGuard`**，如日限额/白名单/收款人/滑点/AI 风险策略守卫）后，只有从 `allowedContract` 发起且通过 `WitnessRules` 校验的一跳业务调用（`CallingScriptHash == allowedContract`）才能通过 `Runtime.CheckWitness(proxy)`；`PolicyGuard` 通过 `getTxSessionKey(accountId)` 零信任读取当笔已验签的 `sessionKeyHash32`（涵盖直接交易与 `OracleResponse` 回调经 `OriginalTxid` 绑定，且禁止在异步 Oracle 请求与回调间假定会话不变性——若回调高度已过会话的 `validUntilBlock` 或原委托已被 `revoke`/`rotate`/`applyThreshold` 吊销，回调帧 `Runtime.CheckWitness(proxy)` 与 `getTxSessionKey` 均即时失败）实现多委托分级配额与审计归因。此外，`Runtime.CheckWitness(proxy)` 在 Application 执行期间对**全部五类代理见证标签**（`0x00`/`0x01`/`0x02`/`0x03`/`0x04`）及同名 `OracleResponse` 回调施加**实时快照存活复核**。验签使用 `DsaTx(epoch, rosterGen)`。
    - **`scopeMode = 3`（`BoundCall`，方法与参数约束，`REQ-SA-SESSION-003`）**：沿用模式 1 的合约边界，并在 `0x59` 记录的 58 B 之后追加调用约束，把会话收窄为一次确定的调用。约束编码为 `U8(kind) ‖ U8(methodLength) ‖ method ‖ terms`，其中 `method` 为 1 至 32 字节 ASCII 且匹配 `[A-Za-z][A-Za-z0-9_]*`，`terms` 为下列三者之一：类别 `0x01`（`FixedData`）`U8(dataLength) ‖ data`，`0 ≤ dataLength ≤ 64`；类别 `0x02`（`AmountCap`）`BE64(maxAmount)`，`maxAmount ≥ 1`；类别 `0x03`（`TransferCap`）`BE64(maxAmount) ‖ recipient20`，`maxAmount ≥ 1`、`recipient ≠ 00*20` 且 `method == "transfer"`。整个约束不超过 99 B。授权时与每次使用时都要求已部署的 `allowedContract` 清单提供 ABI 匹配的方法：类别 `0x01` 返回 `Boolean`，`dataLength == 0` 时参数为 `(Hash160)`，否则为 `(Hash160, ByteArray)`；类别 `0x02` 参数为 `(Hash160, Integer)` 且返回 `Boolean`；类别 `0x03` 为 `transfer(Hash160, Hash160, Integer)` 且返回 `Boolean`，或原生 GAS/NEO 代币声明的带末位 `Any` 参数形式 `transfer(Hash160, Hash160, Integer, Any)`。交易脚本必须恰为下面模板中的一次调用，所有压栈均为最短编码，否则见证被拒绝：

      ```
      类别 0x01，dataLength = 0:  P(proxyAddress)                                    PUSH1  PACK PUSH15 P(method) P(allowedContract) SYSCALL System.Contract.Call ASSERT
      类别 0x01，dataLength > 0:  P(data) P(proxyAddress)                           PUSH2  PACK PUSH15 P(method) P(allowedContract) SYSCALL System.Contract.Call ASSERT
      类别 0x02:                  PUSH(amount) P(proxyAddress)                      PUSH2  PACK PUSH15 P(method) P(allowedContract) SYSCALL System.Contract.Call ASSERT
      类别 0x03（三参数）:         PUSH(amount) P(recipient) P(proxyAddress)         PUSH3  PACK PUSH15 P("transfer") P(allowedContract) SYSCALL System.Contract.Call ASSERT
      类别 0x03（四参数）:         PUSH0 PUSH(amount) P(recipient) P(proxyAddress)   PUSH4  PACK PUSH15 P("transfer") P(allowedContract) SYSCALL System.Contract.Call ASSERT
      ```

      `P(x)` 为 ByteArray 的最短 `PUSHDATA`，`PUSH(amount)` 为 `0 < amount ≤ maxAmount` 的最短整数编码。`PACK` 以栈顶为第一个参数，因此参数按调用顺序的逆序压栈；四参数的 `transfer` 由 `PUSH0` 传入 `null` 作为 `data`，代币不会触发 `onNEP17Payment` 回调；`PUSH15` 即 `CallFlags.All`，原生代币的 `transfer` 要求该标志。多一次调用、换方法或目标合约、缺少或多余的 `null`、金额编码非最短或标志位不同，见证均失败。`OracleResponse` 回调执行的是 Oracle 脚本，因此永不匹配。签名者作用域、两个截止高度与 `tx.NetworkFee + tx.SystemFee ≤ session.MaxFeePerTx` 继续生效。约束绑定的是合约哈希而非部署版本，合约升级不会使会话失效，因此钱包应为约束会话设置较短的 `validUntilBlock`，并在签名前向用户展示方法与约束内容。

      资料性证据（不改变上述规范）：原生随机测试、283 例差分语料与研究模型均表明同一调用只有一种被接受的编码。其中研究模型有 42 条闭合证明与 12 个被拒绝的变异。这些检查不构成 C#/NeoVM 精化证明，详见 `docs/SA-FORMAL-VERIFICATION.zh-CN.md`。
- **`tag = 0x04`（直接门限创世开户授权，企业/DAO 金库免延迟创世）**：`0x04 ‖ U8(M) ‖ U8(N) ‖ [U8(schemeId_0) ‖ pk_0] … [U8(schemeId_{N-1}) ‖ pk_{N-1}] ‖ LE16(signerMask) ‖ rawSig_0 ‖ … ‖ rawSig_{M-1}`
  - 仅用于尚未建户且 `tx.Script` 以 `bootstrapAccount(accountId)` 入口调用开头的创世交易（允许后续串联业务调用或以 Witness-First 空证明追加 `setGuardians([])`/`grantSessionKey([])`）；
  - 要求 `1 ≤ M ≤ N ≤ 10`、全部 `N` 枚公钥严格按 `keyHash_i = SHA256(U8(schemeId_i) ‖ pk_i)` 字节升序排列且互异、`schemeId_i` 均处于 `Active`（尚未注册时允许就地自包含提交并自动登记入 `0x60` 且按 `activeSize` 计费）、`SHA256(0x02 ‖ U8(M) ‖ U8(N) ‖ keyHash_0 ‖ … ‖ keyHash_{N-1})[0:20] == accountId`（禁止全零）、全组成员通过最坏 M-of-N 可表达性检查、`PopCount(signerMask) == M` 且高位为零、并由选中的 `M` 名成员完成对 `DsaTx(epoch=0, rosterGen=0)` 的联合验签；
  - 执行 `bootstrapAccount` 时直接写入 `Mode = 1 (ModeThreshold)`、`Epoch = 1`、`RosterGen = 1`、`CustodyKeyHash = memberKeyHashes[0]`（仅作结构化后备槽位，Mode 1 下不具有单钥消费权限）、写入 `0x57` 生效门限名单，**免除 40,320 / 201,600 块治理等待期**。黄金示例 `thresholdGenesis2of3`：`accountId = 9f53a3e38146f6bef5d88df3041a671f6d2d5d19`，地址 **`NijjXpJUZJbW46WncrivPzsgBnZrounRR3`**。
- **`tag = 0x05`（仅限费用）**。首位赞助人使用现有 60 B 代理，调用脚本必须逐字节等于 `0C 01 05`，作用域为 `None`。计划标识绑定在交易脚本中。该证明不能用于转账授权、会话、治理或消息验签。开户计划只接受当前激活的后量子单钥开户。应用计划另按目标版本、方法、参数、用户、费用与调用限制核验。见 [Paymaster NEP](neps/nep-smartaccount-paymaster.md)。

### 4.3 四大签名域（全协议唯一签名摘要集，`REQ-SA-DOMAIN-001` .. `004`）

所有账户操作共用以下四个签名域。

1. **`DsaTx`（101 B 前像，日常交易与开户见证，`REQ-SA-DOMAIN-002`）**：
   ```
   DsaTx = SHA256(
     UTF8("NeoSA/Tx")[8 B] ‖ 0x01[1 B] ‖ LE32(networkMagic)[4 B]
     ‖ core20[20 B] ‖ accountId20[20 B] ‖ BE64(epoch)[8 B] ‖ BE64(rosterGen)[8 B]
     ‖ raw32(tx.Hash)[32 B]
   )
   ```
   `epoch` 与 `rosterGen` 直接进摘要：一旦发生换钥（`epoch += 1`）、门限落地（`rosterGen += 1, epoch += 1`）、门限提案撤回或覆写（`rosterGen += 1`）或社交恢复落地，所有旧签名在途交易及所有旧代际 Session Key 立即自动作废。

2. **`DsaAdmin`（105 B 前像，换钥、门限、守护人与会话管理授权，`REQ-SA-DOMAIN-003`）**：
   ```
   DsaAdmin = SHA256(
     UTF8("NeoSA/Admin")[11 B] ‖ 0x01[1 B] ‖ LE32(networkMagic)[4 B]
     ‖ core20[20 B] ‖ accountId20[20 B] ‖ BE64(epoch)[8 B] ‖ BE64(rosterGen)[8 B]
     ‖ U8(actionTag)[1 B] ‖ payloadHash32[32 B]
   )
   ```
   - `actionTag = 0x01`（`Rotate`）：`payloadHash32 = SHA256(U8(newSchemeId) ‖ newKeyHash32 ‖ LE32(expiryBlock))`
   - `actionTag = 0x02`（`ProposeThreshold`）：`payloadHash32 = SHA256(LE32(expiryBlock) ‖ U8(M) ‖ U8(N) ‖ memberKeyHash_0 ‖ … ‖ memberKeyHash_{N-1})`（`rid32 = DsaAdmin`）
   - `actionTag = 0x03`（`CancelThreshold`）：`payloadHash32 = rid32`
   - `actionTag = 0x04`（`GrantSession`）：`payloadHash32 = SHA256(sessionKeyHash32 ‖ U8(scopeMode) ‖ allowedContract20 ‖ LE32(validUntilBlock) ‖ LE64(maxFeePerTx) ‖ LE32(expiryBlock) ‖ BE64(sessionEpoch))`；`scopeMode = 3` 时在 `BE64(sessionEpoch)` 之后追加调用约束字节（前像由 77 B 变为 `77 + 约束长度` B）
   - `actionTag = 0x05`（`RevokeSession`）：`payloadHash32 = SHA256(sessionKeyHash32 ‖ LE32(expiryBlock))`
   - `actionTag = 0x06`（`SetGuardians`）：`payloadHash32 = SHA256(LE32(expiryBlock) ‖ BE64(guardianGen) ‖ U8(guardianM) ‖ U8(guardianN) ‖ guardianKeyHash_0 ‖ … ‖ guardianKeyHash_{N-1})`
   - `actionTag = 0x07`（`CancelRecovery`）：`payloadHash32 = rid32`
   - `actionTag = 0x08`（`RevokeAllSessions`）：`payloadHash32 = SHA256(LE32(expiryBlock) ‖ BE64(sessionEpoch))`

3. **`DsaGuardian`（108 B 前像，守护人社交恢复发起域，`REQ-SA-REC-001`）**：
   ```
   DsaGuardian = SHA256(
     UTF8("NeoSA/Guardian")[14 B] ‖ 0x01[1 B] ‖ LE32(networkMagic)[4 B]
     ‖ core20[20 B] ‖ accountId20[20 B] ‖ BE64(epoch)[8 B] ‖ BE64(guardianGen)[8 B]
     ‖ U8(0x01)[1 B] ‖ payloadHash32[32 B]
   )
   ```
   其中 `payloadHash32 = SHA256(U8(newSchemeId) ‖ newKeyHash32 ‖ LE32(expiryBlock))`，`rid32 = DsaGuardian`；独立域标签与 `guardianGen` 彻底隔离守护人与账户日常权威并杜绝取消恢复后的签名重放。

4. **`DsaMsg`（134 B 前像，通用签名与只读 `verifyMessage`，`REQ-SA-DOMAIN-004`）**：
   ```
   DsaMsg = SHA256(
     UTF8("NeoSA/Msg")[9 B] ‖ 0x01[1 B] ‖ LE32(networkMagic)[4 B]
     ‖ core20[20 B] ‖ accountId20[20 B] ‖ BE64(epoch)[8 B] ‖ BE64(rosterGen)[8 B]
     ‖ SHA256(appDomain)[32 B] ‖ payloadHash32[32 B]
   )
   ```
   要求 `1 ≤ len(appDomain) ≤ 256`、`len(payloadHash32) == 32`；彻底避免 `DsaMsg` 与任何 `DsaTx`/`DsaAdmin` 发生跨域重放，支持 SIWE/OIDC/DAO 投票与任意合约 ERC-1271 只读验签。

### 4.5 规范性多维账户状态机与并发干扰矩阵（`REQ-SA-SA-004`）

SmartAccount 账户状态并非单一标量枚举，而是由 **主模式维度**（`Uninitialized` / `SingleKey (mode=0)` / `Threshold (mode=1)`）、**待定门限维度**（`0x58`: `None` / `PendingThreshold[readyHeight..endHeight]`）、**待定恢复维度**（`0x5B`: `None` / `PendingRecovery[readyHeight..endHeight]`）与 **委托集合维度**（`0x59` 绑定 `(epoch, rosterGen, sessionEpoch)`）正交组合而成。产品层语义区分：`Mode 1 (Threshold)` 下 `custodySchemeId`/`custodyKeyHash` 仅为历史后备或成员[0]只读展示锚点（`custody` 在 Mode 1 期间**严禁单独消费或治理**）；退回单钥必须由当前门限批准，显式指定后备钥。提案与执行都检查其登记及算法状态。

**退回单钥**。用 `M=0, N=1, members=[custodyKeyHash]` 明示唯一接管人。此处 N 是目标数组长度。申请和执行都要求当前处于门限模式，唯一目标等于现存后备钥的完整 32 B 哈希，且已登记为 Active 或 Retiring。申请不改变当前生效名单。独立授权的载荷为 `SHA256(LE32(expiryBlock) ‖ 00 ‖ 01 ‖ custodyKeyHash)`，动作仍为 02；本笔见证通过交易脚本承诺同一目标。测试向量 `DsaAdminReturnToSingle` 在 epoch=2、rosterGen=1、expiryBlock=1234567 时的请求编号为 `e8e843baa811cf2b5fef8cb844ce608619d11e6358355e2ccaa4cb21d45aa69a`。直接门限开户选取排序首项只初始化后备槽，不会赋予独立消费权。

更换接管人时须先由原法定人数和新钥完成 `rotateCustody`，再按新代际提案。换后备钥会立即取消待定事项并使旧会话失效，多人模式仍生效。取消随后提出的退回申请不会回滚此前成功的换钥。原后备钥未变时无需额外签名，用户仍应确认能使用该钥。守护人清空仍用 `M=0, guardians=[]`。正门限创世及单钥模式的空生效名单不变。

本次预发布修订不兼容旧草案的空目标提案。旧请求及相关取消操作必须重建并重新签名。不得将空目标解释为当前后备钥，旧测试网络需按[版本说明](../docs/engineering/SA-PQ-V1-DECISIONS.zh-CN.md)处理。

```mermaid
stateDiagram-v2
    [*] --> Uninitialized
    Uninitialized --> SingleKey : bootstrapAccount(0x01) [epoch=1, rosterGen=0]
    Uninitialized --> Threshold : bootstrapAccount(0x04) [epoch=1, rosterGen=1, zero delay]
    SingleKey --> SingleKey : rotateCustody [epoch+1, clears pending]
    Threshold --> Threshold : rotateCustody [epoch+1, resets fallback custody, clears pending]
    SingleKey --> Threshold : applyThreshold(M>=1) [epoch+1, rosterGen+1]
    Threshold --> SingleKey : applyThreshold(M=0) [epoch+1, rosterGen+1, fallback Active/Retiring]
    Threshold --> SingleKey : finalizeRecovery [epoch+1, rosterGen+1]
    SingleKey --> SingleKey : finalizeRecovery [epoch+1, rosterGen+1]
```

**跨维度操作交互矩阵（正交干扰规则）**：

| 执行操作 | 主模式 / Fallback Custody | 挂起 `0x58` 门限提案 | 挂起 `0x5B` 延迟恢复 | 活跃 `0x59` 委托会话 |
|---|---|---|---|---|
| `bootstrapAccount(0x01)` | 进入 `SingleKey` (`epoch=1, rosterGen=0`) | — | — | 可同笔 Witness-First 授予 |
| `bootstrapAccount(0x04)` | 进入 `Threshold` (`epoch=1, rosterGen=1`) | — | — | 可同笔 Witness-First 授予 |
| `rotateCustody` | 更新 `custody`，`epoch += 1` | **原子清除**并发 `ThresholdCancelled` | **原子清除**并发 `RecoveryCancelled` | `epoch` 升级 **O(1) 全量作废** |
| `proposeThreshold` | 不变 | 覆写旧 `0x58` 且 `rosterGen += 1` | 不受影响（独立倒计时） | 覆写旧提案时 `rosterGen` 升级作废 |
| `cancelThreshold` | 不变 | 原子删除且 `rosterGen += 1` | 不受影响 | `rosterGen` 升级 **O(1) 全量作废** |
| `applyThreshold` | 切换/更新 `Mode`、`rosterGen += 1, epoch += 1` | 原子删除（落地） | **原子清除**并发 `RecoveryCancelled` | `epoch/rosterGen` 双升级作废 |
| `grantSessionKey` / `revokeSessionKey` | 不变 | 不变 | 不变 | 按 `(epoch, rosterGen, sessionEpoch)` 精确管控 |
| `revokeAllSessions` | 不变 | 不变 | 不受影响 | `sessionEpoch += 1` **O(1) 熔断** |
| `setGuardians` | 不变（`guardianGen += 1`） | 不受影响 | **原子清除**挂起 `0x5B` | 不受影响 |
| `initiateRecovery` | 不变（`guardianGen += 1`） | 不受影响 | 写入/覆写过期 `0x5B` | 不受影响（直到 `finalizeRecovery`） |
| `cancelRecovery` | 主模式不变，`guardianGen += 1` | 不受影响 | 删除匹配的请求，发出 `RecoveryCancelled` | 不受影响 |
| `finalizeRecovery` | 采用恢复目标，回到单钥，移除生效门限名单，`epoch` 和 `rosterGen` 各加 1 | 若存在则取消并发出 `ThresholdCancelled` | 执行并移除请求，发出 `RecoveryFinalized` | 旧代际会话失效 |

#### 同一账户同时有门限提案和恢复请求

两个请求各有独立的 32 字节编号和执行区间。窗口到期不会自动删除记录。两项都可执行时，以账本执行顺序中先成功提交的状态变更为准。创建时间与钱包中的排列顺序均不赋予优先级。下表的事件顺序限定在一次成功调用内，假设调用开始时两项记录均存在。

| 成功调用 | 第一个事件 | 第二个事件 | 第三个事件 |
| --- | --- | --- | --- |
| `rotateCustody` | `ThresholdCancelled` | `RecoveryCancelled` | `CustodyRotated` |
| `applyThreshold` | `RecoveryCancelled` | `ThresholdApplied` | 无 |
| `finalizeRecovery` | `ThresholdCancelled` | `RecoveryFinalized` | 无 |

三种调用结束时，两条待处理记录均已清空。被连带取消的记录缺失时省略其取消事件。每个取消事件携带该账户和被移除记录的原始 `rid`。连带取消不额外增加计数器。三种操作均保留收款地址及守护人名单。门限模式下换钥只更新后备托管凭据，当前门限仍然生效。单独取消一项保留另一项。首次写入门限提案不改变 `rosterGen`，用不同提案替换已有提案时才递增该计数器并先发出旧提案的取消事件。

`applyThreshold(accountId)` 与 `finalizeRecovery(accountId)` 读取执行时的请求。钱包应在签名前复核两个编号、目标和各自窗口，显示本次操作会取消的请求。确认后按交易执行结果和新的链上状态更新界面。用户预览的编号不属于这两个执行方法的参数。

### 4.6 交易外壳、原生代付与 16 项 Neo N3 生态互操作矩阵（`REQ-SA-TX-001` .. `004`）

- **任意 N3 脚本（`REQ-SA-TX-001`）**：SmartAccount 交易就是标准 Neo N3 `Transaction (Version=0)`，`tx.Script` 支持任意多调用组合（批转、DeFi 交互、NEO 投票、领 GAS 等），通过 `tx.Signers[k].Scopes`（`CalledByEntry` / `CustomContracts` / `WitnessRules`）在原生层隔离权限。
- **原生赞助代付（`REQ-SA-TX-002`）**。自付时账户位于 `Signers[0]`。普通签名代付时，付款人位于首位并使用 `Scope=None`，用户位于下一位，两方对同一笔已固定费用、有效期和脚本的交易分别授权。计划代付时，赞助人只签设置计划的交易。后续交易用首位 `0x05` 证明核对计划，用户仍签署完整交易，迁移还须由资产来源签署。两种代付均不授予赞助人操作用户资金的权限。
- **免存储防重放（`REQ-SA-TX-003`）**：重放防护完全由 Neo N3 `Transaction.Nonce`（U32）+ `Transaction.ValidUntilBlock`（U32）+ dBFT 确定性区块终局承担；链上不再维护 nonce 游标存储，免除链上 nonce 存储费与账户级顺序 nonce 依赖（节点内存池对适用签署账户按每账户 16 笔并发配额等节点策略进行资源调度）。
- **16 项 Neo N3 原生生态互操作矩阵（`REQ-SA-TX-004`）**：

| 生态原语 / RPC / 标准 | 兼容与验收语义 |
|---|---|
| **NEP-17 同质化代币** | 通过 `proxyAddress` 直接持有/转账，`transfer` 内 `Runtime.CheckWitness(from)` 走标准 `60 B proxyScript` 验证，支持批转与赞助代付 |
| **NEP-11 NFT** | 原生持仓与市场托管调用零适配差异；`CalledByEntry` 与 `CustomContracts` 自动限制授权范围 |
| **NEO 持仓 & GAS 领取** | 代理账户持仓 `NEO` 自动逐块生息，常规转账或 `Ledger/NEO` 调用即可直接触发 `GAS` 分配 |
| **委员会治理投票 (`NEO.vote`)** | 作为普通 `Signers[i]` 即可调用 `NEO.vote(account, candidate)` 参与节点竞选投票，无代理白名单阻碍 |
| **Multi-Signer 多方交易** | 支持传统签名者与多个代理签名者共同授权，每位签名者使用自己的见证和作用域。 |
| **`WitnessScope`** | 完整保留 `None`、`CalledByEntry`、`CustomContracts`、`CustomGroups`、`WitnessRules` 五种原生作用域语义 |
| **`WitnessRules`** | 作为 `0x03 CalledByGuard` 的底层边界约束引擎，严格要求 `And/Or` 归纳蕴涵目标守卫合约且限制布尔嵌套深度 |
| **Transaction Attributes** | 兼容 `HighPriority`、`OracleResponse`、`Conflicts`、`NotValidBefore`（按 `Transaction.Size` 扣减网络费基数） |
| **Notary 助签合约** | 可配合 `Notary` 与 `Conflicts` 实现大额多方异步签名聚合与抗重放代付协调 |
| **Oracle 异步回调** | `OracleResponse` 执行时 `Runtime.CheckWitness` 通过 `OriginalTxid` 绑定原交易见证并执行**实时状态重检**，已撤销会话与已换代控制即时失效 |
| **CalculateNetworkFee** | 按实际证明长度、各签名者算法 CPU 和代理调用费用估算。 |
| **`invokescript`** | 钱包预演时对含临时空见证的 `SmartAccount` 交易返回准确消耗与事件预览，免于真实签名即可估 GAS |
| **Ledger / StateService** | `getAccount`/`getRecovery`/`getProtocolInfo` 遵循状态树快照语义，历史块高查询无破坏性 schema 偏离 |
| **Hardware Signer** | 覆盖清单 `schemes` / `maxWitnessBytes` 能力声明、`Dsa*` 清显签名与受限 RAM 分片流式传输，并需真机验收 |
| **NEP-6 钱包清单** | 在 `accounts[].extra` 标准化存储 `protocolVersion`、`accountId`、`receivingAddress`、`epoch` 与多算法凭据关联字段 |
| **存量经典 N3 账户迁移** | 经典单签/多签 N3 账户**不可**原址变更为 SmartAccount；通过单笔原子批量脚本（投票迁回 + `NEP-17`/`NEP-11` 清扫转账 + 收款地址转移）无损失迁移至新 `proxyAddress` |

---

## 5. Native ABI（27 方法 / 13 事件）与存储边界（10 前缀）

### 5.1 封闭 ABI 清单（[`smartaccount-native.abi.json`](smartaccount-native.abi.json)，`REQ-SA-ABI-001` .. `008`）

除 `CryptoLib.verifyByKeyHash` 外，以下 **27 个方法**（13 个事件：`KeyRegistered`、`AccountCreated`、`CustodyRotated`、`ThresholdProposed`、`ThresholdApplied`、`ThresholdCancelled`、`SessionKeyGranted`、`SessionKeyRevoked`、`AllSessionsRevoked`、`GuardiansUpdated`、`RecoveryInitiated`、`RecoveryFinalized`、`RecoveryCancelled`）均属于 `SmartAccount` 原生合约（所有写方法仅限 `TriggerType.Application`，且已按 `HF_Iara` 部署，费用计划还要求父状态可用，失败即整笔 `FAULT`）。账户治理遵循**统一模式授权原则**（`REQ-SA-ABI-005`/`006`）：`mode == 0` 接受 `0x00` 单钥证明，`mode == 1` 统一要求激活 `0x57` 名单的 `0x02` M-of-N 位图法定人数证明（消除单把旧 `custody` 钥匙对多签金库的单点劫持/永久锁定风险）；对于 **8 个 `DsaAdmin` 治理入口**（`rotateCustody` 的 `oldAuth`、`proposeThreshold`、`cancelThreshold`、`grantSessionKey`、`revokeSessionKey`、`revokeAllSessions`、`setGuardians`、`cancelRecovery`），**推荐默认路径为 Witness-First 入口直调空证明路径（`authProof = []`，`0 B` 额外负载）**——当且仅当调用方为交易入口帧直调（`CallingContext == EntryContext`）、非 `OracleResponse` 容器、当前账户在 `tx.Signers`/`Witnesses` 中携带匹配当前模式的主权威见证（Mode 0 = `0x00`/`0x01`，Mode 1 = `0x02`/`0x04`，其中 `0x01` 与 `0x04` 仅用于同笔开户后的入口帧自证，严禁 `0x03` 会话密钥）、且通过实时 `Runtime.CheckWitness(proxy)` 校验时生效，免去自付治理中的二次签名、使 `bootstrapAccount + setGuardians([]) + grantSessionKey([])` 可单签名原子完成、并使 `8-of-10 SLH-DSA` 自付治理留在 `102,400 B` 交易上限以内；非空显式离链 `authProof`（签在 105 B `DsaAdmin` 上）专用于第三方代付/元交易转发场景；`rotateCustody` 的 `newSig`（新钥对 `DsaAdmin(Rotate)` 签名）与 `verifyMessage` 仍严格要求非空显式证明。

#### 四个单调代际计数器失效矩阵

| 操作 | `epoch` | `rosterGen` | `sessionEpoch` | `guardianGen` | 立即作废范围 |
|---|---|---|---|---|---|
| `rotateCustody` | `+1` | 不变 | 不变 | 不变 | 旧 `DsaTx`、旧 `DsaAdmin`、旧 `DsaMsg`、全部活跃 `0x59` 会话、挂起 `0x58`/`0x5B` |
| `proposeThreshold`（覆写不同提案）/ `cancelThreshold` | 不变 | `+1` | 不变 | 不变 | 旧 `DsaTx`、旧 `DsaAdmin`、旧 `DsaMsg`、旧 `0x58` 提案、全部活跃 `0x59` 会话 |
| `applyThreshold` | `+1` | `+1` | 不变 | 不变 | 全部旧保管/旧门限签名、全部旧 `0x59` 会话、挂起 `0x5B`（同并清除） |
| `revokeAllSessions` | 不变 | 不变 | `+1` | 不变 | 全部活跃 `0x59` 会话与未提交的同代际 `GrantSession` 签名 |
| `setGuardians` / `initiateRecovery` / `cancelRecovery` | 不变 | 不变 | 不变 | `+1` | 前序 `SetGuardians(0x06)` 与 `InitiateRecovery`（`DsaGuardian`）签名 |
| `finalizeRecovery` | `+1` | `+1` | 不变 | 不变 | 旧托管/旧门限 `0x57`/挂起 `0x58`、全部旧 `0x59` 会话、当前 `0x5B`（需仍存在有效 `0x5A`） |

| 方法 | 权限 / Safe | 返回类型 | 核心语义 |
|---|---|---|---|
| `registerKey(schemeId, publicKey)` | `States \| AllowNotify` / false | `ByteArray` | 仅在 `Active` 且不存在时按 `(37+1+len(pk))×StoragePrice` 计费写入 `0x60 ‖ keyHash32` 并发 `KeyRegistered`；相同已存在则幂等返回 `keyHash32`（零存储费）；损坏/冲突即 `FAULT`（`REQ-SA-ABI-002`） |
| `bootstrapAccount(accountId)` | `All` / false | `Void` | 仅限入口直接调用；要求 `proxyAddress(accountId)` 尚未被任何已部署用户合约占用（`ContractManagement.GetContract(proxyAddress) == null`）；**在任何写入前独立重验**交易中对应 `accountProxy` 槽位的 `0x01`（单钥）或 `0x04`（直接门限创世）开户见证与 `DsaTx(0,0,tx.Hash)`（防止只跑 Application 绕过 Verification）；`0x01` 写入 `0x60`、`0x51`（`mode=0, epoch=1, rosterGen=0`）、`0x11`；`0x04` 自动登记成员密钥至 `0x60`、写入 `0x57` 门限名单与 `0x51`（`mode=1, custody=members[0], epoch=1, rosterGen=1`）、`0x11`；并发 `AccountCreated`（`REQ-SA-ABI-003`） |
| `verify(accountId, proof)` | `ReadOnly` / true | `Boolean` | 仅限 `TriggerType.Verification`、容器为 `Transaction` 且直接调用者与入口脚本均等于 `proxyAddress(accountId)`（`CallingScriptHash == proxyAddress && EntryScriptHash == proxyAddress`，阻断嵌套合约转发调用）；解析 `0x00`/`0x01`/`0x02`/`0x03`/`0x04` 并按 §4.2 验签（`REQ-SA-ABI-004`） |
| `rotateCustody(accountId, newSchemeId, newKeyHash, expiryBlock, oldAuth, newSig)` | `All` / false | `Void` | 单笔原子换钥（零双活窗口）：要求 `h ≤ expiryBlock`、`newKeyHash != oldKeyHash`、新钥已登记且为 `Active`、`oldAuth = []` 时按本节入口规则复核当前模式的 `DsaTx` 见证，非空时按当前模式验证 `DsaAdmin(Rotate)`（Mode 0 = `0x00`，Mode 1 = `0x02`）。两条路径都必须以新钥验证 `newSig` 对 `DsaAdmin(Rotate)` 的签名；更新 `custody` 且 `epoch += 1`（自动作废全部旧代际 Session Key），若存在挂起 `0x58`/`0x5B` 提案或恢复请求则原子清除并发对应取消事件，再发 `CustodyRotated`（`REQ-SA-ABI-005`） |
| `proposeThreshold(accountId, expiryBlock, thresholdM, members, authProof)` | `All` / false | `ByteArray` | 由当前账户模式权威（Mode 0 = `0x00`，Mode 1 = `0x02` M-of-N）对 `DsaAdmin(ProposeThreshold)` 签名或入口帧 Witness-First 空 `authProof` 授权；校验 `1 ≤ M ≤ N ≤ 10`（关闭门限时传 `M=0, members=[custodyKeyHash]` 且必须满足现役保管密钥仍已登记并处于 `Active` 或 `Retiring`，防止降回不可消费态）、`members` 严格升序无重复且全员已登记 `Active`（或已有成员 `Retiring`）、且满足**最坏子法定人数可表达性检查**（按 `ComputeProxyWitnessFee` 计入 `System.Contract.Call` + `BaseCpuUnits` + Huyao 指令费 + 签名最大前 `M` 项与 CPU 最大前 `M` 项，确保异构混合阵容任意 M-of-N 组合不超 `67,072 B` 与 `MaxVerificationGas`）；拒绝相同 `rid` 重放；若此前已存在不同 `0x58` 则先递增 `control.RosterGen += 1` 并发旧 `ThresholdCancelled`（防止重放旧提案无限重置时间锁），再按 Neo N3 `CalculateChargableSize` 就地覆写 `0x58 ‖ accountId`（无新槽位 4 B 分配附加费，绑定递增后的新 `rosterGen`，延迟与窗口按 `ComputeEffectiveTimelockBlocks(40320, msPerBlock)` 动态校准为 `readyHeight = h + delay`, `endHeight = readyHeight + window`，15 s 块为 `40,320` 块、MainNet 3 s 块为 `201,600` 块，U32 溢出拒绝），发 `ThresholdProposed` 并返回 `rid32`（`REQ-SA-ABI-006`） |
| `applyThreshold(accountId)` | `All` / false | `Void` | **无许可落地**：校验 `0x58 ‖ accountId` 存在、`readyHeight ≤ h ≤ endHeight`、`epoch`/`rosterGen` 与当前控制行一致、成员仍可表达（且若 `M == 0`，当前模式仍为门限，唯一目标等于当前保管密钥且该密钥仍处于 `Active` 或 `Retiring`）；原子删 `0x58`（若存在挂起 `0x5B` 则一并删除并发 `RecoveryCancelled`）、写/删 `0x57`、更新 `mode`（`0` 或 `1`）、`rosterGen += 1`、`epoch += 1`（自动作废旧代际 Session Key），发 `ThresholdApplied`（`REQ-SA-ABI-006`） |
| `cancelThreshold(accountId, rid, authProof)` | `All` / false | `Void` | 校验 `0x58 ‖ accountId` 存在且 `rid` 匹配：按当前账户模式权威对 `DsaAdmin(CancelThreshold)` 签名或 Witness-First 空 `authProof` 撤回未决提案。原子删除 `0x58`、递增 `control.RosterGen += 1`（防止被撤回提案重放）并发 `ThresholdCancelled`（`REQ-SA-ABI-006`） |
| `grantSessionKey(accountId, sessionKeyHash, scopeMode, allowedContract, validUntilBlock, maxFeePerTx, callConstraint, expiryBlock, authProof)` | `All` / false | `Void` | 由当前模式权威对绑定 `sessionEpoch` 的 `DsaAdmin(GrantSession)` 签名或 Witness-First 空 `authProof` 授权；要求 `h ≤ expiryBlock`、`validUntilBlock > h`、`scopeMode ∈ {1, 2, 3}`、`0 < maxFeePerTx ≤ Int64.MaxValue`、会话密钥已登记 `Active`、在当前 `(Epoch, RosterGen, SessionEpoch)` 代际既无本代墓碑也**不存在本代完整会话记录（包括已过期记录）**（防止旧授权签名覆写回滚活跃会话参数；单独撤销后同代墓碑仍阻止原哈希重授。变更限额时可撤销旧委托并授权新密钥，原哈希仅在代际改变后才可重授）、`allowedContract != 0 && allowedContract != core20 && allowedContract != proxyAddress`；写 `0x59 ‖ accountId ‖ sessionKeyHash` 并绑定 `(Epoch, RosterGen, SessionEpoch)`，发 `SessionKeyGranted`（`REQ-SA-SESSION-001` .. `003`）。`callConstraint` 在 `scopeMode ∈ {1, 2}` 时必须为空；`scopeMode = 3` 时必须是编码合法、且方法与参数类型存在于已部署 `allowedContract` 清单的调用约束，否则以 `SA_SESSION_SCOPE_INVALID` 失败。约束与 `DsaAdmin(GrantSession)` 摘要一并签名并随会话存储，会话不会在缺少约束的状态下生效 |
| `revokeSessionKey(accountId, sessionKeyHash, expiryBlock, authProof)` | `All` / false | `Void` | 由当前模式权威对 `DsaAdmin(RevokeSession)` 签名或 Witness-First 空 `authProof` 授权；要求 `h ≤ expiryBlock` 且目标会话记录在当前 `(Epoch, RosterGen, SessionEpoch)` 代际仍为未单独撤销的完整记录（过期不释放槽位，拒绝为未授权或旧代际失效槽位预埋墓碑）；按 Neo N3 `CalculateChargableSize` 就地写回 25 B 本代际吊销墓碑 `U8(0) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ BE64(sessionEpoch)`（按 NeoVM 覆写规则重计值字节，封死本代际 `grantSessionKey` 重放）并发 `SessionKeyRevoked`（`REQ-SA-SESSION-001`） |
| `revokeAllSessions(accountId, expiryBlock, authProof)` | `All` / false | `Void` | **AI-Agent 紧急全量熔断**：由当前模式权威对 `DsaAdmin(RevokeAllSessions)` 签名或 Witness-First 空 `authProof` 授权；`control.SessionEpoch += 1` 并持久化 `0x51`，并发 `AllSessionsRevoked`，O(1) 立即作废全部活跃会话密钥及旧 `GrantSession` 签名（`REQ-SA-SESSION-002`） |
| `setGuardians(accountId, expiryBlock, thresholdM, guardians, authProof)` | `All` / false | `Void` | **原生无重入社交恢复守护人配置**：由当前模式权威对绑定 `guardianGen` 的 `DsaAdmin(SetGuardians)` 签名或 Witness-First 空 `authProof` 授权；`M=0, guardians=[]` 清除守护人，`1 ≤ M ≤ N ≤ 10` 需通过 `RequireRosterValidAndExpressible` 校验；若存在挂起 `0x5B` 则删除并发 `RecoveryCancelled`、无条件递增 `control.GuardianGen += 1` 持久化 `0x51`（防清空重设重放），写/删 `0x5A` 并发 `GuardiansUpdated`（`REQ-SA-REC-001`） |
| `initiateRecovery(accountId, newSchemeId, newKeyHash, expiryBlock, guardianProof)` | `All` / false | `ByteArray` | **守护人法定人数发起延迟恢复**：仅当当前无未过期/本代际活跃 `0x5B`（若前次 `0x5B` 已过 `endHeight` 或代际已旧则发 `RecoveryCancelled` 并按 `CalculateChargableSize` 就地覆写 90 B 记录，无新槽位 4 B 附加费）；新目标密钥须已登记 `Active` 且在 `mode == 0` 下禁止 `newKeyHash == custodyKeyHash`（防止无意义空恢复）；用 `0x5A` 守护人名单 `0x02` 位图证明验证 `DsaGuardian(epoch, guardianGen, InitiateRecovery)`，随即递增 `control.GuardianGen += 1` 并写入 `0x5B`（绑定新 `guardianGen` 与按 `Policy.GetMillisecondsPerBlock` 校准的 `readyHeight = h + delay`, `endHeight = readyHeight + window`，15 s 基线 40,320 块 / MainNet 3 s 为 201,600 块，防止窗口过期后旧 `guardianProof` 重放），发 `RecoveryInitiated` 并返回 `rid32`（`REQ-SA-REC-001`） |
| `cancelRecovery(accountId, rid, authProof)` | `All` / false | `Void` | **失窃/误发紧急否决**：由当前账户模式权威对 `DsaAdmin(CancelRecovery)` 签名或 Witness-First 空 `authProof` 授权；校验 `rid` 匹配，原子删除 `0x5B` 并递增 `control.GuardianGen += 1`（彻底作废旧守护人签名），发 `RecoveryCancelled`（`REQ-SA-REC-001`） |
| `finalizeRecovery(accountId)` | `All` / false | `Void` | **无许可窗口落地恢复**：校验 `0x5A` 守护人名单仍存在（`TryGuardians != null`）、`0x5B` 存在且 `readyHeight ≤ h ≤ endHeight`、`epoch`/`guardianGen` 匹配且目标密钥仍 `Active`；删除旧门限名单 `0x57` 与提案 `0x58`（若 `0x58` 存在则一并发 `ThresholdCancelled`）、将控制权重置为 `ModeSingleKey`（目标密钥）、`RosterGen += 1`、`Epoch += 1`（O(1) 作废旧托管与全部会话）、删除 `0x5B` 并发 `RecoveryFinalized`（`REQ-SA-REC-001`） |
| `getKey(keyHash)` | `ReadStates` / true | `Array` | 返回 `[schemeId, publicKey]` 或 `Null` |
| `getAccount(accountId)` | `ReadStates` / true | `Array` | 一次 RPC 返回完整状态 `[exists, custodySchemeId, custodyKeyHash, mode, epoch, rosterGen, thresholdM, members, pendingChange, sessionEpoch]`（`REQ-SA-ABI-007`） |
| `getAccountAddress(accountId)` | `ReadStates` / true | `Hash160` | 离线/只读返回确定性 `proxyAddress(accountId)` |
| `getProtocolInfo()` | `ReadStates` / true | `Array` | **统一链上发现接口**：返回 `[1, networkMagic, genesisHash, core20, profileDigest, activationHeight, schemeStatuses, storagePrice, baseCpuUnits]`，其中 `schemeStatuses` 动态枚举当前所有已注册方案 `[schemeId, status]`（按 `schemeId` 升序，含 `01..09` 及后续硬分叉新增方案），`storagePrice` 由 `Policy.GetStoragePrice` 按当前快照读取（钱包不可缓存为常量）（`REQ-SA-ABI-007`） |
| `getSchemeInfo(schemeId)` | `ReadStates` / true | `Array` | 返回 `[schemeId, name, keyBytes, signatureBytes, verifyCpuUnits, statusAtHeight]` 或 `Null` |
| `getSessionKey(accountId, sessionKeyHash)` | `ReadStates` / true | `Array` | 若为未单独撤销的完整记录且与账户当前 `(epoch, rosterGen, sessionEpoch)` 三重匹配则返回 `[validUntilBlock, allowedContract, epoch, rosterGen, scopeMode, maxFeePerTx, sessionEpoch, callConstraint]`（`scopeMode = 3` 以外 `callConstraint` 为空），否则返回 `Null`。查询不按高度过滤，过期记录仍可查；`Null` 也可能表示本代墓碑，不能据此判断可重授（`REQ-SA-SESSION-001` .. `003`） |
| `getTxSessionKey(accountId)` | `ReadStates` / true | `ByteArray` | **AI-Agent Layer-2 守卫自省原语**：在非会话交易或调用方不匹配未活跃会话时返回 `Null`；当当前交易对应 `proxy` 槽位携带 `0x03` 会话见证时，强制要求会话在当前快照仍活跃（若同笔或同块内已被吊销/失效则直接 `FAULT: SA_SESSION_NOT_FOUND`）且仅在 `CallingScriptHash == activeSession.AllowedContract` 时计入 `BaseCpuUnits + verificationCpuUnits` 至 `SystemFee` 并验证返回 `32 B sessionKeyHash`，其他调用方一律返回 `Null`（杜绝跨合约伪造读取，`REQ-SA-SESSION-002`） |
| `getRecovery(accountId)` | `ReadStates` / true | `Array` | 若账户不存在（`0x51`、`0x5A`、`0x5B` 均缺失）则返回 `Null`；对所有已建户账户即使未配置或已清空守护人仍返回 `[guardianThresholdM, guardianGen, guardians, pendingRecovery]`（已清空且无待定恢复时为 `[0, guardianGen, [], Null]`，保障客户端随时可读取最新 `guardianGen` 重新构造 `SetGuardians(0x06)` 签名）（`REQ-SA-REC-001`） |
| `verifyMessage(accountId, appDomain, payloadHash, proof)` | `ReadStates` / true | `Boolean` | **Neo N3 只读通用验签（ERC-1271 对等原语，`REQ-SA-ABI-008`）**：校验账户存在、`1 ≤ len(appDomain) ≤ 256`、`len(payloadHash) == 32`，对 `DsaMsg` 仅接受完整保管/法定人数权威：`mode == 0` 接受 `0x00`，`mode == 1` 接受 `0x02`，严格拒绝开户证明 `0x01`/`0x04`、会话证明 `0x03` 与任意越界证明 |
| `setFeePlan(sponsorId, expectedId, terms)` | `All` / false | `ByteArray` | 按当前赞助人授权与预期计划标识创建或替换计划，返回新标识 |
| `revokeFeePlan(sponsorId, expectedId)` | `All` / false | `Void` | 核对当前权限和标识后撤销计划 |
| `getFeePlan(sponsorId)` | `ReadStates` / true | `Array` | 读取条款、标识、绑定代际与剩余预算 |
| `hasUsedFeePlan(sponsorId, planId, accountId)` | `ReadStates` / true | `Boolean` | 检查该主体在当前指定计划中的使用记录 |

**费用证明**。保留 `0x00..0x04` 的账户授权语义。`0x05` 仅用于费用赞助，不能通过应用层的 `CheckWitness` 获得赞助人授权。开户与迁移要求匹配创建事件中的实际方案与公钥。应用代付绑定收款合约、方法与参数规则，执行中检查后续调用。验证人按交易顺序在隔离父快照中试执行完整候选块，任一受赞助操作失败即拒绝候选块。仅落账时扣减额度与余额。字段布局、主体选择、调用限制与成功条件见 [Paymaster NEP](neps/nep-smartaccount-paymaster.md)。

配套 `CryptoLib.verifyByKeyHash(digest32, keyHash32, rawSig)`（`ReadOnly`）复用 `0x60 ‖ keyHash32` 解析器直接对 32 B 摘要验签，仅供应用合约按需调用，不读取账户控制状态。

### 5.2 存储键边界与确定性二进制布局（全 10 个逻辑前缀，`REQ-SA-STORE-001` .. `002`）

所有键均位于 `SmartAccount` 原生合约下（数据库键 = `4 B 合约 ID + 1 B 逻辑前缀 + 逻辑后缀`）；所有控制、守护人、恢复与会话记录全面使用**确定性二进制布局**（固定记录为定长编码，名单按成员数线性变长，仅编码输出字节数组，彻底摒弃 `BinarySerializer` 反射包装与重编码比对）：
- `0x11 ‖ address20` → `accountId20`（收款地址反向索引，永久不变）
- `0x51 ‖ accountId20` → **67 B 定长**：`U8(1) ‖ U8(custodySchemeId) ‖ custodyKeyHash32 ‖ U8(mode) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ BE64(sessionEpoch) ‖ BE64(guardianGen)`（控制记录 Schema 1）
- `0x57 ‖ accountId20` → **`3 + 32·N` B**：`U8(1) ‖ U8(M) ‖ U8(N) ‖ memberKeyHash_0 ‖ … ‖ memberKeyHash_{N-1}`（已生效门限名单）
- `0x58 ‖ accountId20` → **`61 + 32·N` B**：`U8(1) ‖ rid32 ‖ BE32(readyHeight) ‖ BE32(endHeight) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ U8(M) ‖ U8(N) ‖ U16(0)[2 B 保留零字节] ‖ memberKeyHash_0 ‖ … ‖ memberKeyHash_{N-1}`（唯一待落地门限提案，退回单钥时保存唯一目标，值长 93 B）
- `0x59 ‖ accountId20 ‖ sessionKeyHash32` → **58 B 定长**（模式 1、2 的完整记录，含过期未撤销；模式 3 在其后追加调用约束，至多 99 B）：`U8(1) ‖ U8(scopeMode) ‖ BE32(validUntilBlock) ‖ allowedContract20 ‖ BE64(maxFeePerTx) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ BE64(sessionEpoch)`；或 **25 B 吊销墓碑**：`U8(0) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ BE64(sessionEpoch)`（双模式 AI-Agent 会话授权；生命周期：`revokeSessionKey` 原位覆写 25 B 同代际墓碑并按 NeoVM 覆写规则重计字节差以封死同代际 `GrantSession` 重放，而 `revokeAllSessions`/`rotateCustody`/`applyThreshold`/`finalizeRecovery` 通过推进代际计数器以 O(1) 立即使其余历史 `0x59` 槽位失效而无需链上枚举清扫，同 keyHash 下新代际 `grantSessionKey` 可直接原位覆盖旧代际记录）
- `0x5A ‖ accountId20` → **`3 + 32·N` B**：`U8(1) ‖ U8(guardianM) ‖ U8(N) ‖ guardianKeyHash_0 ‖ … ‖ guardianKeyHash_{N-1}`（复用 `ThresholdRosterRecord` 编码；支持 `1 ≤ guardianM ≤ N ≤ 10`）
- `0x5B ‖ accountId20` → **90 B 定长**：`U8(1) ‖ rid32 ‖ U8(targetSchemeId) ‖ targetKeyHash32 ‖ BE32(readyHeight) ‖ BE32(endHeight) ‖ BE64(epoch) ‖ BE64(guardianGen)`（唯一延迟社交恢复请求，`recoveryMinDelayBlocks = recoveryWindowBlocks = 40,320` 块基线）
- `0x5C ‖ sponsorId20` → `planId32 ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ LE64(remainingFee) ‖ LE32(remainingCount) ‖ terms`
- `0x5D ‖ sponsorId20 ‖ subject20` → `planId32`，多次使用时追加 `LE32(uses)`。计划不同则原使用次数不计入新计划。上述两项由费用协议定义，另八项见 profile 的 prefix 表。
- `0x60 ‖ keyHash32` → `U8(schemeId) ‖ publicKey`（全局共享公钥表）

**存储计费与长期状态增长模型（`REQ-SA-STORE-002` .. `003`）**：新增登记行按真实数据库键尺寸计费 `(4 + 1 + 32 + 1 + len(pk)) × StoragePrice = (37 + 1 + len(pk)) × StoragePrice`；以 `100,000` datoshi/B 计：`01/02` = **7,100,000 datoshi**，`04` ML-DSA-65 = **1.990 GAS**，`07` SLH-DSA = **0.070 GAS**，`03` UOV = **66.614 GAS**，`06` Falcon = **0.935 GAS**（`REQ-SA-STORE-002`）。

**长期状态成本与物理槽位生命周期（`REQ-SA-STORE-003`）**：协议清晰区分「O(1) 逻辑立即失效」与「物理 RocksDB 键值占用」：
- 单把新 ML-DSA-65 委托（Scoped Delegation）会话密钥在 `0x60` 登记行（**1,990 B** = 37 B DB 键 + 1 B alg + 1,952 B pk）+ `0x59` 存储键（**57 B** = 4 B id + 1 B prefix + 20 B accountId + 32 B keyHash）+ 活跃值（**58 B**）合计约 **2,105 B** 原始状态足迹；若按日轮换 1 把会话密钥，单账户年增约 **750 KiB**（`365 × 2,105 = 768,325 B`），若 **10 万**活跃账户同步维持该频率则年度原始键值增长约 **76.8 GB/年**（不含 LSM-tree 写放大与索引）。
- 经济约束：新公钥按行长和当前 `StoragePrice` 计费（例如 ML-DSA-65 在每字节 100,000 datoshi 时为 `1.990 GAS`），天然抑制无成本高频键膨胀；已有登记不重复收取新公钥存储费。新代际覆写 `0x59` 时，重叠部分按字节数的四分之一向上取整计费，增长部分按全额计费。58 B 覆写 58 B 计 15 B，25 B 扩至 58 B 计 40 B。`revokeSessionKey` 将完整值压缩为 25 B 墓碑，不删除公钥登记。仅到期、换钥或 `revokeAllSessions` 不会物理删除旧槽位。

---

## 6. 费用边界、门限延迟与反 DoS 准入（`REQ-SA-FEE-001` .. `002`, `REQ-SA-THRESH-001` .. `002`）

- **零操作解码废费（`REQ-SA-FEE-001`）**：因彻底移除 13 字段 `UserOperation`，SmartAccount 日常交易不再收取额外的 `4,096` CPU 操作解码费。`SmartAccount.verify` 按每次实际成功/尝试验证计一次对应 `verificationCpuUnits`；公开 ABI 每次 Application 调用收基础 CPU `32,768` 单位。
- **交易准入（`REQ-SA-FEE-002`）** 仅已激活的代理允许 1,024 B 以上的单推送调用脚本，最大 67,072 B。交易总长最多 102,400 B。NetworkFee 扣除字节和属性费用后，全部签名者共享最多 3,000,000,000 datoshi（30 GAS）验证预算。代理调用增加 32,768 + 32,768 CPU 和 17,381 飞指令单位，F=300,000 时 ML-DSA-65 单签验证为 33,423,882 datoshi，SQIsign-I 为 253,624,842 datoshi。内存池每位代理签名者最多 16 笔已验证交易，替换时扣除被替换交易。
**门限开户的可执行性估算（说明性，不增加共识规则）**。区分 `0x02` 日常支付可表达性、`0x04` 首次见证及整笔交易的大小与验证费、Application 的系统费预算。设 `U` 为本次尚未登记的成员，`N` 为全部成员数。按第 5.2 节，直接门限开户新增存储字节为 `165 + 32 × N + Σ(i∈U)(38 + len(pk_i))`。其中固定部分含反向索引 45 B、控制记录 92 B 和名单固定部分 28 B。乘以实时 `StoragePrice` 得到存储费下界，还要加上执行和后续调用成本。与目标网络可接受的系统费比较时使用声明的 `SystemFee`，不要把 `MaxVerificationGas` 当作系统费上限。

例如十把全新 ML-DSA-65 公钥在 100,000 datoshi/B 下仅存储就需 20.385 GAS，与 `M` 无关。若目标网络每块系统费上限为 20 GAS，可先在独立交易中用 `registerKey` 登记部分成员，确认登记后重新估算开户。预登记不会建户或授予账户权限。`0x04` 仍携带全部 `N` 把公钥和 `M` 份签名，地址、门限和 `0x02` 日常付款格式保持不变。分批数取决于费用策略和执行余量。这里的 20 GAS 仅为示例。

- **四参数分离与 Policy 校准的区块数门限延迟（`REQ-SA-THRESH-001`）**：`profile.json`（及 `profileDigest`）显式分离四个独立时间锁参数，均保持 15 s 名义块时间基线（`builtinThresholdChangeDelayBlocks = builtinThresholdChangeWindowBlocks = recoveryMinDelayBlocks = recoveryWindowBlocks = 40,320` 块 ≥ 7 天 = `604,800 s`），运行时按 `Policy.GetMillisecondsPerBlock(snapshot)`（`HF_Echidna` 后；未启用回退 `ProtocolSettings.MillisecondsPerBlock`）动态校准 `effectiveBlocks = max(baseBlocks, ceil(baseBlocks × 15000 / msPerBlock))`：

| 参数名称 | 15 s 基线块数 | 3 s MainNet 目标块数 | 产品与安全语义 |
|---|---:|---:|---|
| `builtinThresholdChangeDelayBlocks` | `40,320` | `201,600` | 存量单钥或门限变更新提案生效前最小等待（约 7 天；而 `0x04` 直接门限创世无初始延迟） |
| `builtinThresholdChangeWindowBlocks` | `40,320` | `201,600` | `applyThreshold` 提案到点后的可落地窗口宽度（约 7 天） |
| `recoveryMinDelayBlocks` | `40,320` | `201,600` | 守护人发起延迟恢复至 `finalizeRecovery` 的冷静否决期（约 7 天） |
| `recoveryWindowBlocks` | `40,320` | `201,600` | 恢复请求到达 `readyHeight` 后的有效终结执行窗口（约 7 天） |

在提案或恢复申请写入区块 `p` 时，按该次执行读到的出块间隔分别换算等待期和窗口宽度，写入 `readyHeight = p + delay`、`endHeight = readyHeight + window`。两次加法均须在 UInt32 范围内。`HF_Echidna` 尚未启用或 Policy 尚未写入间隔时使用网络配置，所选间隔为零时回退到 15,000 ms。后续调整出块间隔仅影响新申请和剩余时间估算，不重算已存高度。窗口两端均有效，包含 `window + 1` 个候选高度。钱包如要显示下一块的时间条件，应从读取记录的同一快照取得账本高度 `h`，先确认相关版本仍匹配，再判断 `h < endHeight && h + 1 >= readyHeight`。最后有效区块确认后，新交易已无法进入该窗口。该提示不保证交易获准或被打包。

全程仅做确定性块高度比较（`readyHeight ≤ h ≤ endHeight`），绝不依赖可操纵时间戳；钱包界面**必须**同时向用户展示真实生效块高区间 `[readyHeight, endHeight]` 与按当前块时间估算的墙钟时间，若链上参数调整名义块时间须同步复核安全预算。
- **门限实际容量（`REQ-SA-THRESH-002`）**：凭借紧凑位图 `0x02` 与摆脱 16 KiB `BinarySerializer` 限制，SmartAccount 内置门限直接利用 N3 的 `67,072 B` 见证上限与 `30 GAS MaxVerificationGas`：在典型费率 `F=300,000`（计入 `System.Contract.Call = 32,768`、`BaseCpuUnits = 32,768` 与 Huyao `17,381` 飞指令费）下，**ML-DSA-65 原生支持 10-of-10**（`33,096 B` / `3.165 GAS` / `316,539,402` datoshi），**SQIsign-I 原生支持 10-of-10**（`2,006 B` / `25.185 GAS` / `2,518,549,002` datoshi），**SLH-DSA-SHA2-128s 原生支持 8-of-10**（`62,854 B` / `1.278 GAS` / `127,795,722` datoshi），**ECDSA 支持 10-of-10**（`646 B` / `0.118 GAS` / `11,797,002` datoshi）。

---

## 7. 激活、安全边界与钱包互操作规范（`REQ-SA-ACT-001` .. `002`, `REQ-SA-WALLET-001` .. `004`）

1. **单一激活高度与父状态（`REQ-SA-ACT-001`、`REQ-SA-ACT-002`）**
   - 网络只配置 `Hardforks.HF_Iara = H`。省略该项表示不激活，显式 0 表示创世部署。不得混用旧的账户开关、独立高度或分开编译的代付规则。旧实验网络需要重新建链，不能把新规则追溯应用到旧链。
   - H 之前沿用历史规则。H 起启用隐式区块见证规则、算法注册表及包含 27 个方法的完整原生服务。区块头版本不替代候选高度判断。首次部署发生在 H 的 `OnPersist`，缓存的头部或候选块内的新状态不构成父状态。
   - 常规开户或有权赞助方设置计划最早在 H+1。该计划最早在 H+2 使用，且必须满足余额、次数、费用、调用边界及整块试执行约束。创世部署后从首个交易块按同样的父状态规则判断。接口缺失或目标方案未激活时，钱包不得发起开户。
   - 本协议升级账户与交易签名，不改变 dBFT 验证人共识（`ExtensiblePayload` 1,024 B 上限属独立后续轨道）（`REQ-SA-ACT-002`）。
2. **节点零密钥存储与钱包标准（`REQ-SA-WALLET-001`）**：节点**严禁**内置 PQ 密钥存储（不将 PQ 种子放入 NEP-2 载荷）；密钥生成与加密持久化统一在钱包层采用 `neo-pq-keystore`（Argon2id + AES-256-GCM）与 BIP39 24 词平坦派生 `ξ(schemeId, account, index)`。
3. **换钥后跨设备恢复（`REQ-SA-WALLET-002`）**：因 `0x60 ‖ keyHash32` 不反查 `accountId`，钱包每次完成 `bootstrapAccount` 或 `rotateCustody` 后**必须**提示备份 `(accountId, receivingAddress)`，且恢复流程必须支持「助记词 + 已知收款地址/`accountId`」手动重绑并经只读 `getAccount` fail-closed 核验；索引器可利用 `AccountCreated`/`CustodyRotated`/`ThresholdApplied` 建立候选提示，但绝不单信事件。
4. **链下 dApp 登录防旧钥残留（`REQ-SA-WALLET-003`）**：后端认证 SmartAccount 收款地址的链下登录消息时，**严禁**静态缓存公钥；必须实时读取 `getAccount(accountId)`，验证当前 `custody` 或 `members`，并将挑战载荷绑定 `(networkMagic, accountId, epoch, rosterGen)`，确保换钥后旧密钥立即失效。
5. **抗量子完备性提示（`REQ-SA-WALLET-004`）**：仅当单钥模式下 `custody` 为 `Active` PQ 方案，或门限模式下已启用名单的非 `Active` PQ 成员（经典 `01`/`02` 及 `Retiring` 方案）数量满足 $N_{\text{classic}} < M$，**且**若配置了 `0x5A` 社交恢复守护人时同样满足 $N_{\text{classic,guardian}} < M_{\text{guardian}}$（避免经典守护人法定人数绕过 PQ 托管），钱包才可展示「已受抗量子保护」；否则必须显式警告存在经典降级面。

**授权范围披露**。对主授权和已配置的守护人分别报告可用性。若可验签成员 V 少于 M 人，应标明不可达。否则，任一法定人数中确认属于 Active PQ 的签名至少有 `max(0, M − (|V| − |Q|))` 份，Q 为 V 中确认为 Active PQ 的成员。以已确认的 Active 经典成员代入可得另一项下界。该统计不能放宽上面的保护标签条件。未知或过渡成员不计入任一已确认组。必须另列委托的作用域、截止时间、费用约束及算法，以及待定提案或恢复的目标和生效窗口。缺失的会话清单不得视作零委托。

**可选钱包身份派生（`neo-sa-origin/v1`，非共识）**。单钥新户可将开户凭据与日常签名分开。开户凭据取 `neo-pq-seed/v1` 的 `(04, account, 0xffffffff)`，按 ML-DSA-65 派生公钥。`taggedPublicKey = U8(schemeId) ‖ rawPublicKey`，`accountId = SHA256(taggedPublicKey)[0:20]`，收款仍使用原 60 B 代理。仅本方案专用上述坐标。地址独立于日常签名算法，仍由初始公钥承诺证明开户权。普通单钥及直接门限创世保持原样。

开户和日常方案均须为 Active。按 `epoch=1, rosterGen=0` 准备不同日常密钥的换钥签名，再由开户密钥以 `0x01` 见证签署完整交易（`DsaTx` 的两个计数为 0）。脚本从入口依次执行 `bootstrapAccount`、`registerKey`、`DROP`、`rotateCustody(oldAuth=[])`，遵循原有作用域要求。确认执行成功、原地址、当前密钥和 `epoch=2` 后才完成开户并展示收款地址。不得将开户凭据视作后备控制权。若确认前开户凭据已不可信，暂停使用该身份并核对链上状态。

恢复时按同一方案从助记词与附加口令按页重算身份，核对网络、代理地址和当前权限。只发现身份时显示只读账户。已退役方案可离线重算历史身份，不得用于新开户。裸公钥无明确方案时，仅在唯一匹配当前授权名单的公钥承诺时识别其方案，禁止仅按长度推断。不得自动替换旧账户、跳过身份备份或声称原助记词可恢复独立签名器。仅开户子密钥泄露与根种子泄露须分别处理。若 ML-DSA-65 整体失去可信性，钱包应暂停依赖它的新开户和新授权，分别核对当前托管、门限、恢复与会话权限。更换同算法的密钥不能消除此类依赖。`Retiring` 仍允许既有凭据按规则验签，不是紧急冻结。详见[钱包设计与向量](../docs/engineering/SMARTACCOUNT-STABLE-ADDRESS.zh-CN.md)。

---

## 8. Layer-2 无重入扩展模式（`WitnessRules` + 外部 `PolicyGuard`，零核心钩子）

需要将日限额、收款人白名单、DeFi 滑点上限、每日交易次数、企业审批流、AI Agent 风险评分或自动订阅扣费策略绑定到委托身份的账户，不向 `SmartAccount` 共识核心添加任何高风险回调钩子（`hook`）或外部状态读写：通过 `grantSessionKey` 下发通用作用域委托 `scopeMode = 2`（`CalledByGuard`，指向独立外部策略守卫合约 `PolicyGuard`，如 `AgentPolicyGuard` 示例实现）并限定单笔费用上限 `maxFeePerTx`，受托交易在 `tx.Signers` 附带以 `CalledByContract(guardHash)` 为边界约束的 `WitnessRules`（可附加 `Deny` 规则或 `And(CalledByContract(guardHash), ScriptHash(GAS))`、`Group(...)` 等最小权限布尔缩小）方可通过校验；`PolicyGuard` 在 Layer 2 调用只读 `getTxSessionKey(accountId)` 取得当笔经原生核验的 `sessionKeyHash32` 并扣减配额后，再一跳调用资产合约触发 `Runtime.CheckWitness(proxy)`。只需要把会话限定到一次确定的调用（固定参数、带金额上限的单个方法，或向固定收款人的定额转账）时，改用 `scopeMode = 3`（`BoundCall`）：约束由账户所有者随会话签名并存储在原生层，执行时直接比对交易脚本，不依赖任何外部合约。原生层内置的直接门限创世（`0x04`）、社交恢复（`0x5A` / `0x5B`）与三模式作用域委托已完整支撑 AI Agent、金库治理与自动化业务，同时严格保持 Layer 1 单例零重入。

---

## 9. 上线前强制验证清单（`REQ-SA-GATE-001`）

除跨语言编码、四大签名域（`DsaTx` / `DsaAdmin` / `DsaGuardian` / `DsaMsg`）黄金向量、多节点共识与 RocksDB 冷导入测试外，发布前必须区分**首发必过项（`01`/`02`/`03`/`04`/`08`/`09`）**与**保留方案预激活门控压测（`06`/`07`）**完成三项端到端实战演练：① `rotateCustody` 后**旧钥链上与链下登录双拒测**（验证零双活窗口与 `epoch` 失效）；② **高并发 / 大签名全链路压测**（首发必测 `4-of-5` 与 `10-of-10 ML-DSA-65` 从硬件/离线签名器 → RPC → mempool → 出块 → 索引器识别；保留方案 `07` `8-of-10 SLH-DSA-SHA2-128s` 等则作为启用该方案的协调硬分叉前置验收门控）；③ **脱离主设备的备用机恢复实测**（仅凭助记词备份 + 已知收款地址重绑（`0x11` 反查或 `meta.derivation` 有界派生扫描）并向白名单地址拨款）。
