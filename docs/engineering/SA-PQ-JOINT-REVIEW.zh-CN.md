# Neo N3 SmartAccount 与后量子签名协议联合复核

2026-12-13 · 定稿前复核记录 · 基线 `9291845cf2339fd3fc9ac837c2243cc3b33584b0`，含开始时 169 个本地变动条目，不能仅凭提交号复现。下文记录当时的差异与候选方案，最终选择见[定稿决定](SA-PQ-V1-DECISIONS.zh-CN.md)。

## 复核范围与判断依据

本次复核关注规范与接口的一致性、算法演进、钱包互操作、见证预算和交易费用。以[主规范](../../protocol/NEO_SmartAccount_Protocol.md)、[静态参数](../../protocol/profile.json)、[ABI](../../protocol/smartaccount-native.abi.json)为基准，交叉检查原生覆盖层、SDK、八份 NEP 和本地验收清单。研究不改正式协议、地址、持久化记录、ABI、固件或发布状态。这里的结论限于设计、文档和测量，不能视作密码学认证或独立安全审计。

## 实验口径

既有公开测试向量应在原始 20 字节、显示序 UInt160 和 Base58Check 之间得到同一脚本哈希。用 SDK 实测备份接口接受的表示，核对协议发现、已开户和未开户快照字段。单独比较签名算法的尺寸、费用与硬件容量要求。只使用仓库的公开示例及测试夹具。

另测一个无需新增原生方法的方案。仅在用户本已明确计划**替换全部委托**时，对相同的已登记公钥、相同的原有完整会话，在独立快照分别计量两笔原生调用和一笔组合调用。以相同预算、作用域和目标合约重签，检查见证、执行消耗、状态与事件顺序，验证应用失败时丢弃整个子快照。比较相同功能的交易总费，单列网络费、应用费和字节数。紧急撤销、保留其他会话或只更新某一委托不适用。

测试在单机隔离的 NeoVM 快照运行。只比较现有原生方法和本地钱包报价，未实际出块，不推断公网激活或跨节点吞吐量。

## 结论与优先级

**保留统一入口，先统一钱包与节点理解的字段。** 新账户由 60 B 脚本派生地址，首笔登记，后续按链上登记验签。CryptoLib 负责算法，SmartAccount 负责账户权限。传统验证脚本保持独立。当前发现不要求第二种 PQ 地址、不要求新增交易类型，也不要求修改用户原地址。

下列优先级表示集成影响。第一组应在冻结 NEP 和发布验收脚本前统一，第二组影响客户端设计。文中的实验和建议均未修改正式接口。

## 一、冻结规范前需要消除的差异

### 1. 协议发现与账户快照的返回字段

旧验收说明混淆了两个返回数组的长度。以[主规范 §5.1](../../protocol/NEO_SmartAccount_Protocol.md)、[原生实现](../../contracts/native/SmartAccount/SmartAccount.cs)和[客户端解析器](../../shared/nativeDiscovery.mjs)为依据，[原生配置](../../contracts/native/profile.json)与[开放边界](../SA-NATIVE-OPEN-BOUNDARIES.json)须按以下顺序验收九项协议数据。首项为协议版本，v1 的值是 1。

```text
[1, networkMagic, genesisHash, core20, profileDigest, activationHeight, schemeStatuses, storagePrice, baseCpuUnits]
```

| 查询 | VM 实测 | 含义 |
| --- | ---: | --- |
| `getProtocolInfo()` | 9 项 | 索引 7 为 storagePrice，索引 8 为 baseCpuUnits。测试网络分别读得 100,000 和 32,768 |
| `getAccount(id)` 未开户 | 10 项 | 索引 0 为 false，结果仍有完整字段 |
| `getAccount(id)` 已开户 | 10 项 | 索引 9 是 sessionEpoch |

ABI 仅声明返回 Array。两份验收说明可能同时写错，因此[校验器](../../protocol/verify_protocol.py)须分别检查两份回读要求与 v1 的长度和字段顺序是否一致，并与主规范的返回数组对照。调换存储价格和基础 CPU 单位或重复同一验收项均应失败。该检查不改变调用结果、协议指纹或存储格式，也不能代替公共网络回读。

**建议**在规范目录增加一份只用于生成文档和测试的返回值字段表，明确顺序、类型、空值与条件。先覆盖协议、账户、恢复、会话、方案五种读取。用真实 VM 结果逐字段对照，检查两种账户状态及一个非默认存储价格。不要让两个手抄文本互相充当依据。保持 ABI 及现有数组不变。

### 2. 用户地址、脚本哈希和钱包备份混用

[主规范第 49 至 50 行](../../protocol/NEO_SmartAccount_Protocol.md#L49)将 `receivingAddress` 定义为 Base58Check。[客户端 NEP 第 58 行](../../protocol/neps/nep-smartaccount-client-interop.md#L58)在身份备份中把同名字段定义为显示序 UInt160。[中英文 SDK 示例](../SDK.zh-CN.md#L225)将同一变量用于这两个字段，[英文示例](../SDK.md#L225)也相同。

用[公开 TC-1](../../protocol/neps/nep-smartaccount-verification-script.md#L83)运行当前 SDK，可复现 `Hash160 display string requires 0x prefix`。以下三种表示指向同一收款脚本，均与 accountId 有别。

| 边界 | 表示 | 公开样例 |
| --- | --- | --- |
| 钱包展示、NEP-6 address、addressHint | Base58Check | `NcPhtxey1bKhrn31BFPXd8xnpFFQhuavov` |
| 交易与硬件内部 | 20 字节线序 | `b4c0e578b1799e583bc1e9c7a3f97aba131f99a6` |
| neo-sa-backup/v1 receivingAddress | 显示序 UInt160 | `0xa6991f13ba7af9a3c7e9c13b589e79b178e5c0b4` |

**建议**保留已有备份格式。示例给 `addressHint` 传 Base58，给 `createPostRotationBackupRecord` 传 `fromNeoAddress(receivingN3Address)`。SDK 类型用 `addressBase58`、`scriptHashWire` 和 `scriptHashDisplay` 区分边界。在持续集成中完整执行双语示例的公开身份部分。修正后应得到表中的显示序脚本哈希。

### 3. 钱包文件、恢复规则和算法备份有三个口径

- [主规范第 272 行](../../protocol/NEO_SmartAccount_Protocol.md#L272)称 NEP-6 的 `accounts[].extra` 标准化保存版本、账户 ID、收款地址和 epoch。[钱包 NEP 第 40 至 56 行](../../protocol/neps/nep-pq-wallet.md#L40)要求 `address`、`extra.scheme`、`extra.pqKeystore` 和内层 `meta.accountId`，没有同样的四个必填扩展字段。epoch 出现在独立的身份备份。建议钱包 NEP 唯一定义文件外层，主规范引用它，并说明备份属于历史记录。不要让钱包重复维护两套身份字段。
- [客户端 NEP 第 77 行](../../protocol/neps/nep-smartaccount-client-interop.md#L77)仅描述 Active PQ 的助记词定位范围。同文第 95 行与[SDK](../../shared/nativeDiscovery.mjs#L1045)则按当前权限确定算法。已运行[当前权限为 01 的恢复测试](../../sdk/js/tests/account-identity.unit.test.js#L371)，实际使用经典派生层。这会影响从 PQ 开户后换为经典日常凭据或采用混合门限的跨钱包互操作。建议将历史身份定位、当前权限识别、能否按给定方式恢复、能否新登记分开定义，无法恢复的外部设备应单独提示。
- [后量子概览第 30 行](../SA-POST-QUANTUM.md#L30)将 03、04、07 和未来 PQ 算法概括为仅支持 32 B 种子。[派生 NEP](../../protocol/neps/nep-pq-key-derivation.md#L31)和[加密记录 NEP](../../protocol/neps/nep-pq-keystore.md#L37)区分派生输入、展开记录和外部引用。不要把派生输入宽度当作所有算法的备份能力。让概览引用唯一的能力表，并为未知方案显示“尚未声明恢复方式”。

## 二、协议设计的改进空间

### 4. 明确基线指纹、ABI 与在线算法的版本关系

[主规范第 67 至 79 行](../../protocol/NEO_SmartAccount_Protocol.md#L67)将 ABI 版本和静态参数并列，且“协调硬分叉方案表”的措辞可能让实现者在扩展算法时重算指纹。同文第 99 行及[签名 NEP 第 160 行](../../protocol/neps/nep-pq-native-witness.md#L160)要求继续承诺首发基线。[SDK](../../shared/nativeDiscovery.mjs#L95)会核对既定指纹。这里应明确哪些内容允许改变。

按本轮参数复算 `protocol/profile.json` 规范序列化为 1,917 B，指纹为 `7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e`。它包含 protocolVersion 和 recordSchemaVersion，不含 abiVersion、完整方法表、脚本模板、每次网络激活高度或整个规范正文。[原生清单第 113 行](../../contracts/native/SmartAccount/SmartAccount.cs#L113)用 ProtocolVersion 填充 abiVersion。当前同为 1，今天返回值正确，独立升级语义未表达。

| 变更 | 建议保留的身份 | 需要独立审查或发布的内容 |
| --- | --- | --- |
| 调整实时存储价格和出块间隔 | 地址、协议版本、静态指纹 | 带快照高度的实时报价和预估 |
| 现有编号切换状态 | 不改首发表历史含义 | 网络、分叉高度和生效状态表 |
| 新增 08 以上方案且兼容原编码 | 继续使用首发 profileDigest | 扩展描述符、客户端能力、激活记录与互操作向量 |
| 返回结构不兼容 | 不能依靠旧 Array 签名表示兼容 | 独立 ABI 版本及返回值向量 |
| 破坏协议基线的更新 | 原地址兼容性单独评估 | 显式版本、迁移规则与独立回放测试 |

优先用版本化的发布清单表达变更。原生端单列 ABI 常量，与 ABI JSON 和 manifest 交叉核对。不需要在现有九项数组中再加入字段。[NEP 索引](../../protocol/neps/README.md#L33)中的旧称 PQ script 应统一为 PQ registry，避免再次暗示存在两个账户入口。

### 5. 不把算法能力、网络许可、设备能力和交易可行性合成一个选项

[NIST FIPS 204](https://csrc.nist.gov/pubs/fips/204/final)规定 ML-DSA 数字签名，[NIST FIPS 205](https://csrc.nist.gov/pubs/fips/205/final)规定 SLH-DSA 数字签名。它们与钱包文件的静态加密、节点激活和 dBFT 验证人签名是不同的事项。当前 Active 为 01、02、03、04、08、09；06、07 为 Reserved，05 永久保留。标准已发布或代码中有提供方不能替代网络激活。

**交易预算实例**。按[主规范第 344 至 346 行](../../protocol/NEO_SmartAccount_Protocol.md#L344)和[SDK 计价函数](../../shared/nativeSmartAccount.mjs#L1554)，假设仅有一个代理见证，采用对应的 Huyao 计价公式，10/10 ML-DSA-65 的日常 InvocationScript 恒为 33,096 B。不同 F 下得到以下结果。

| F | 验证费，datoshi | 是否在 3,000,000,000（30 GAS）预算内 |
| ---: | ---: | --- |
| 300,000 | 316,539,402 | 是 |
| 2,843,247 | 2,999,999,012 | 是 |
| 2,843,248 | 3,000,000,067 | 否 |
| 3,000,000 | 3,165,394,015 | 否 |

这是本地整数公式的边界测试，未声称公网使用这些价格或允许任意调节 F。其他签名者还会占用共享预算。9/10 在最后一项价格下为 2,850,821,215 datoshi，仅作容量对照。钱包不得自动降低用户选定的门限。建议把[主规范第 87 至 94 行](../../protocol/NEO_SmartAccount_Protocol.md#L87)的“最高门限”改为指定费率和单见证下的日常示例，并分开显示首次开户、日常交易、管理操作的预算。发布网络费率提案前，可用受支持的代表性交易重算预算变化。

**设备实例**。[硬件 NEP 第 54 行](../../protocol/neps/nep-pq-hardware-signer.md#L54)和[SDK 第 2164 至 2170 行](../../shared/nativeSmartAccount.mjs#L2164)要求声明算法的设备能容纳其单钥开户见证。两项容量都为 4,096 B 的设备，虽然能容纳 3,313 B 日常调用，仍会因开户需要 5,266 B 被拒绝。现行处理符合草稿。可在下一版设备协议区分只签成员、日常签名和支持开户的角色，独立申报单项传输与完整调用容量。旧设备继续按当前能力声明解释。没有实机结果前不放宽现行要求。

### 6. 钱包显示独立事实，减少一个等级代表所有能力的误解

[主规范第 103 行](../../protocol/NEO_SmartAccount_Protocol.md#L103)同时呈现网络支持、主权限、所有密钥、混合联签和验证人共识。[客户端 NEP 第 150 行](../../protocol/neps/nep-smartaccount-client-interop.md#L150)又区分会话清单。全 PQ 与强制混合联签不构成高低顺序。例如三把 PQ 的 2/3 和一把经典加一把 PQ 的 2/2，后一种强制混合，前一种全部为 PQ。

建议将现有聚合标签保留为兼容输出，界面分别显示“日常签署要求”“恢复要求”“委托覆盖情况”“网络激活状态”，会话未完整枚举时显示未知。账户签名信息不代替验证人共识说明。

[SDK 发现逻辑](../../shared/nativeDiscovery.mjs#L337)的 height、schemeStatuses、storagePrice 是首次连接时的快照。可将它们归入带高度的 initialInfo 并保留旧别名，操作前使用实时接口。另需区分[普通授权记录与当前交易查询](../../contracts/native/SmartAccount/SmartAccount.Witness.cs#L438)。getSessionKey 用于查询已知会话，getTxSessionKey 依赖正在执行的交易和合约上下文。单独的 RPC 示例不能承诺返回本次交易的会话标识。

## 三、无需协议升级即可实测的改进

### 7. 计划性全量更换委托时共用一笔交易

在已经登记 ML-DSA-65 会话公钥的快照中，执行相同的 `revokeAllSessions` 和 `grantSessionKey`。先后独立提交的两个脚本分别为 75 和 138 B，串联后为 213 B。控制账户分别用 P-256 和 ML-DSA-65。报价由本地钱包给出，按精确系统费重签，验证见证后在 VM 执行。详见[计量记录](SA-PQ-JOINT-REVIEW.json)和[原生实验](../../formal/research/GrantCost.cs)。

| 主账户 | 两笔交易总长 | 单笔总长 | 两笔总费 GAS | 单笔总费 GAS | 节省 GAS | 降幅 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| P-256 | 571 B | 392 B | 0.13604030 | 0.10475387 | 0.03128643 | 23.00% |
| ML-DSA-65 | 7,067 B | 3,640 B | 0.81048510 | 0.44197627 | 0.36850883 | 45.47% |

两组系统费都只减少 1 datoshi，主要差额是少一份交易与见证的网络费。两种成功路径均得到相同的七个会话字段、sessionEpoch 为 1，事件顺序为 AllSessionsRevoked、SessionKeyGranted。第二步因截止条件无法执行时，测试丢弃失败的子快照，原会话的截止高度仍为 140，sessionEpoch 仍为 0。此处未验证区块持久化时的失败费用。

**采用建议**。把“全量替换”做成显式的钱包操作，确认页逐项列出撤销范围、重新授权对象和合并失败的影响。只在用户已经决定撤销全部、且希望两步一起成功时提供。紧急撤销要能独立完成。单个委托到期不应触发全量撤销。现有[SDK 脚本接口](../../shared/nativeSmartAccount.mjs#L714)已能表达该组合。

### 8. 短期公钥仍保留为候选

[研究十二](SESSION-STORAGE-RESEARCH.zh-CN.md#研究十二把交易读取和清理放在同一组实验里)按七次授权量化了费用。[测量代码](../../tests/localchain/LeaseLayoutExperiment.cs#L26)实际上固定区块高度，只有临时方案的毫秒时钟在推进。v1 适合作同调用次数的基准。不要把这组结果解释成真实链上相同寿命的节省比例。

更有价值的额外指标是保留字节数乘以持续天数。若七次半天授权连续进行，确定最后一笔在 84 小时截止，且每次到期准时清理，按七天观察窗估算，ML-DSA-65 参数常驻方案的七天公钥保留为 2,191 × 7 = 15,337 B·日。将公钥期限与已知的最后一次授权截止对齐后为 2,191 × 3.5 + 100 × 3.5 = 8,018.5 B·日，下降约 47.7%。仍处同一最低收费档。若中间有间隔必须加回实际时长。这个模型不能推出磁盘或 GAS 节省，也不应自动缩短用户已经确认的使用时间。

## 四、证据、复现与限制

- `python -B protocol/verify_protocol.py` 通过，23 个方法、13 个事件、55 项需求、8 份 NEP。另运行 `python -B -m unittest protocol.test_single_entry protocol.test_nep_publication`，17 项通过。通过不等于发现了所有文字偏差。
- [复核用例](../../formal/research/joint-review.test.mjs)直接调用 SDK 并对照归档，覆盖身份格式、硬件容量、交易预算和已测费用。部分断言记录本次版本的实际行为，若将来决定接受更多输入表示，应随新契约更新。连同会话成本与 SDK 相关用例共 52 项通过。
- 已运行本地原生计量、单入口激活、分开部署、非零激活块持久化、激活前模拟、父块计价和守卫调用共 7 项。复核了激活前、激活点和激活后相关样本。未重放整条历史，未复核全部区块头、缓存和持久化组合。新增 C# 测量类行覆盖 89/89，分支 11/12，统计范围不含整个节点。
- 复用[研究十一的隔离构建输入](SESSION-STORAGE-RESEARCH.zh-CN.md#复现原生实验)，采用 .NET 10 Release，未写入旁边的核心仓库。以下命令假定已准备好独立核心副本、固定版本的 UOV 库以及 SDK 依赖。输出到临时目录，可与归档比较。

```powershell
if (-not $env:NEOOS_NATIVE_CORE_SOURCE) { throw '请先指定隔离的核心源码副本' }
$work = Join-Path $env:TEMP ('sa-review-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$env:SA_REVIEW_OUTPUT = Join-Path $work 'cost.json'
$project = 'tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj'
$addon = (Resolve-Path formal/research/GrantCost.targets).Path
dotnet restore $project --locked-mode --artifacts-path $work
if ($LASTEXITCODE) { throw '依赖恢复失败' }
dotnet test $project -c Release --artifacts-path $work --no-restore -p:UovIsPkcAutoBuild=false -p:UovIsPkcFetch=false "-p:CustomAfterMicrosoftCommonTargets=$addon" --filter FullyQualifiedName~GrantCost.ComparePlannedRenewal
if ($LASTEXITCODE) { throw '原生计量失败' }
Get-FileHash $env:SA_REVIEW_OUTPUT, docs/engineering/SA-PQ-JOINT-REVIEW.json
node --test formal/research/joint-review.test.mjs formal/session-layouts-native.test.mjs formal/session-regrants-native.test.mjs formal/session-regrants.test.mjs sdk/js/tests/account-identity.unit.test.js sdk/js/tests/native-smartaccount.unit.test.js
```

[八项开放门槛](../SA-NATIVE-OPEN-BOUNDARIES.json)保持原状。未重新逐页核对 PDF、PPT，未核查远程提案状态、硬件真机或公网节点，未做完整形式化精化或外部密码学审计。没有改动正式代码、现有规范、发布材料或节点配置。
