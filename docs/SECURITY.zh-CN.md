# SmartAccount 安全边界

[English](SECURITY.md) · [索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

## 授权与费用

签名前须通过 `getProtocolInfo()` 独立核验网络 magic、创世哈希、`profileDigest` 与生效高度。所有签名域均绑定 `networkMagic`；原生代付人（`Transaction.Signers[0]`）不能授权花费 `proxyAddress(accountId)` 资金。`SmartAccount.verify` 在调用高开销 FIPS 204 ML-DSA-65 或 FIPS 205 SLH-DSA-SHA2-128s 验签前，由 `Helper.cs` 先行校验见证尺寸（`<= 67,072 B`）与费用预算（扣除字节/属性费后覆盖 `ceil(cpu * execFactor / 10000)`，受限于 `30 GAS`（`3,000,000,000` datoshi）`MaxVerificationGas`），防止零费率 CPU DoS 攻击。`bootstrapAccount` 在写库前会在 `Application` 阶段独立重验 `0x01` 或 `0x04` 见证。拒绝、入块 `FAULT` 与应用返回布尔 `false` 为互异结果。

## 开户凭据与算法失效

`neo-sa-origin/v1` 必须区分身份定位、首次开户权和当前控制权。未经确认的地址不能当作已完成开户的账户使用。钱包应等待执行成功并核对地址、日常密钥和 `epoch = 2` 后再展示收款码。若开户凭据在确认前已不可信，暂停使用该身份，核对链上状态。对尚未使用的身份，改用可信的新凭据重新创建。

| 情况 | 影响与处理 |
|---|---|
| 换钥成功后仅开户子密钥泄露 | 不能对已经存在的账户再次开户。核对该密钥是否仍在托管、门限、守护人或有效会话中。若已完全退出，原身份的可推导性不授予签名权。 |
| 助记词或根种子泄露 | 同根派生的其他凭据也应纳入处置范围。迁移至独立的可信根或设备，核对所有角色与备份。 |
| ML-DSA-65 整体失去可信性 | 暂停依赖它的新开户和授权。清点账户当前托管、门限、守护人和会话。换成同算法的另一把密钥不能消除依赖。仅作为历史开户凭据使用，与仍可单独授权的风险不同。 |

`Retiring` 用于有序迁移，仍允许已有凭据在规定范围内验签。它不提供紧急冻结。若现有权限已无法可信地区分合法签名，不能保证事后换钥或社会恢复成功。彻底停用、历史验证及受影响账户的处置需要协调网络决策。方案 `05`、`06`、`07` 在基线中为保留状态。不能把它们当成已可用的后量子替代方案。

## 门限延迟与当前权限

SmartAccount 在 Layer 1 彻底清除模块回调攻击面。原址换钥（`rotateCustody`）原子递增 `epoch += 1`，零双活窗口。在 `TriggerType.Application` 执行期间，`Runtime.CheckWitness` 对 `0x03` 会话见证执行实时 O(1) 快照存活复核——若该会话在同笔交易前序步骤或同块前序交易中已被吊销或代际失效，后续一切 `CheckWitness` 立即返回 `false`。内置 M-of-N 门限变更（`proposeThreshold` → `applyThreshold`）与原生社交恢复（`initiateRecovery` → `finalizeRecovery`）均使用 `readyHeight = h + delay` 和 `endHeight = readyHeight + window`。四个参数各自按 Policy 校准，15 秒时下限为 40,320 块，3 秒时各为 201,600 块。直接门限创世（`0x04`）无需提案。取消门限变更（`cancelThreshold`）由当前模式权威（Mode 0 单钥 `0x00` 或 Mode 1 `0x02` 法定人数）签署并递增 `rosterGen += 1`，取消社交恢复（`cancelRecovery`）递增 `guardianGen += 1`。

## 约束调用会话（`scopeMode = 3`）

约束会话把授权收窄到一次确定的调用：固定参数、带金额上限的单个方法，或向固定收款人的定额转账。约束由账户所有者随会话一起签名并存储在原生层，执行时直接比对交易脚本，不依赖任何外部合约。约束绑定的是合约哈希而非部署版本，合约升级不会使会话失效，因此钱包应为约束会话设置较短的 `validUntilBlock`，并在签名前向用户展示方法与约束内容。

模板的唯一性有三条独立证据：原生随机测试与独立前向模型比对，283 例差分语料要求 JavaScript 构建器、原生匹配器与独立识别器结论一致，研究模型用 42 条闭合证明和 12 个被拒绝的变异说明同一调用只有一种被接受的编码。这些检查不构成 C#/NeoVM 精化证明，见[形式化验证报告](SA-FORMAL-VERIFICATION.zh-CN.md#boundcall-调用脚本scopemode--3)。

## 浏览器与 SDK 依赖

发布门槛要求 `frontend` 与 `sdk/js` 生产依赖保持 0 个 high/critical 漏洞。前端放行名单见[审核脚本](../scripts/check_frontend_audit_allowlist.mjs)（仅放行低危 `GHSA-848j-6mx2-7j84` 与 `GHSA-gcqx-w48m-w2h4`），`sdk/js` 单独执行 `npm run audit:prod`。

## 本地加密威胁面

遵循 [PQ Keystore 标准](../protocol/neps/nep-pq-keystore.md) 与 [客户端互操作标准](../protocol/neps/nep-smartaccount-client-interop.md)：
- **Keystore 与 KDF：** `neo-pq-keystore` 采用 Argon2id（桌面 `m=2 GiB,t=1,p=4`、移动 `m=64 MiB,t=3,p=4`、最低 `m=19 MiB,t=2,p=1`）配 AES-256-GCM；严禁将抗量子种子放入 NEP-2，也严禁由口令直接派生种子；节点侧不保留 PQ 密钥库。
- 钱包在每次 `bootstrapAccount` / `rotateCustody` 后必须提示备份 `(accountId, receivingAddress)`（以 `getAccount` 核验）；链下登录后端必须实时查 `getAccount` 并绑定 `(networkMagic, accountId, epoch, rosterGen)`；一旦存在经典成员或经典守护人凑够门限（$N_{\text{classic}} \ge M$、$N_{\text{classic,guardian}} \ge M_{\text{guardian}}$）或 `custody` 为经典密钥，客户端必须显式告警。会话交易通过 `session.MaxFeePerTx` 严格封顶单笔 `SystemFee + NetworkFee`。

## 验收边界

详见[开放边界台账](SA-NATIVE-OPEN-BOUNDARIES.json)与[验证与门槛](engineering/VERIFICATION-AND-GATES.md)。本地测试通过不代表公网硬分叉启用、维护方接受或硬件签名器已适配。
