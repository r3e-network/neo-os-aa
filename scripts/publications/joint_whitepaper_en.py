"""English copy for the shared layout. Changed source strings must be reviewed again."""

EN_TITLE = "Neo N3 Accounts in the Post-Quantum Era"

CATALOG = {
    "PUSH2、PACK、PUSH5（ReadOnly）": "PUSH2, PACK, PUSH5 (ReadOnly)",
    "schemeId、publicKey、rawSig": "schemeId, publicKey, rawSig",
    "sessionKeyHash32、rawSig": "sessionKeyHash32, rawSig",
    "04、04、01": "04, 04, 01",
    "04、01、02": "04, 01, 02",
    "04、04、04": "04, 04, 04",

    # Cover
    "Neo N3 技术白皮书 · 从首次迁入到失钥恢复":
        "A Neo N3 technical white paper on switching signature schemes and recovering access",
    "技术白皮书": "Technical white paper",
    "协议草案与本地验证    /    中文版": "Protocol drafts and local tests    /    English",
    "资产迁入新地址后，将来换签名算法还要再搬一次吗？": "Will I have to move my funds again when I change signature schemes?",

    # Contents
    "阅读指南": "Reader’s guide",
    "不用再搬。换钥后，收款地址不变": "No. The new address stays the same",
    "小林想把传统地址里的 1 GAS 迁到支持后量子签名的新地址。第一次需要转账。此后在这个账户内换钥、改用多人签名或恢复权限，都保留原来的 60 字节验证脚本。":
        "Lin transfers 1 GAS from her traditional address to a post-quantum account. Rotation, shared control and recovery all keep the same 60-byte verification script.",
    "示例来源    tests/fixtures/sa-registered-key.json    /    非主网交易记录":
        "Interoperability fixtures    /    tests/fixtures/sa-registered-key.json    /    No MainNet transactions",
    "新收款地址示例": "The new receiving address in the examples",
    "四笔互操作样本共用此地址。换钥后，付款人仍可以使用原来的收款码。":
        "All four transactions use this address. Senders can keep using the same QR code after a key change.",
    "地址相同不保证授权强度相同。样本从 ML-DSA-65 换到经典 ECDSA，主授权便失去了抗量子属性。判断账户的保护范围，要逐项检查当前权限。":
        "Keeping an address says little about who can spend its funds. The example switches from ML-DSA-65 to classical ECDSA. That change removes the post-quantum requirement for payments.",
    "从迁入到恢复    /    点击跳转": "From the first transfer to recovery    /    Select a row",
    "选定地址": "Choosing an address",
    "旧地址转出，新地址如何确认收款和付款权限": "Who authorizes the transfer and controls the new account?",
    "准备开户": "Before opening",
    "在哪个区块可以使用 ML-DSA-65": "When can the network verify ML-DSA-65 signatures?",
    "分清代付方式": "Fee sponsorship",
    "逐笔签名与应用代付如何区分，谁能用几次": "Compare per-transaction fees and application plans.",
    "核对迁入结果": "Checking the result",
    "四个本地验证节点如何处理余额不足和竞争": "See how four local nodes handle a shortfall and competing transfers.",
    "日常支付": "Everyday payments",
    "公钥留在链上，签名器每次确认哪些字段": "What does Lin sign when the network already has her public key?",
    "更换算法": "Switching schemes",
    "从四笔互操作样本核对地址与控制权": "Check the address and keys in four interoperability fixtures.",
    "共同管理": "Shared control",
    "怎样选择门限，怎样估算见证和存储成本": "Choose a threshold and estimate witness size and storage costs.",
    "授权订阅": "A subscription",
    "怎样分开限制手续费与代币支出": "Set separate limits on transaction fees and token spending.",
    "遗失设备": "A lost device",
    "确认谁能恢复，如何在新设备上核验权限": "Recover access and verify the account on another device.",
    "规范与证据": "Specifications",
    "查找提案、样本与可复算数据": "Find the proposals, test data and reference values.",
    "如何阅读证据": "How to read the evidence",
    "小林是讲解用的持有人。第 7 页是 v1 内存账本，第 9、10 页是 Iara 之前不同的四节点测试链。第 13 页用互操作样本核对字节。后续门限、委托和恢复属于规则推演。":
        "Lin illustrates decisions a holder makes. Page 7 uses a v1 memory ledger. Pages 9 and 10 use separate pre-Iara four-node trials. Page 13 uses independent fixtures. Later examples illustrate the rules.",

    # Authority
    "01    /    选定地址": "01    /    Choosing an address",
    "从旧地址迁入，谁来授权？": "Who approves the first transfer?",
    "小林用传统私钥授权旧地址转出，用后量子私钥证明能控制新地址。两份授权可放在一笔交易里。下图沿着新地址的见证，追踪节点如何核实签名。":
        "Lin’s old key releases the funds. Her post-quantum key proves control of the new address. One transaction can carry both approvals. Here is how a node checks the new witness.",
    "协议 §3、§4.1、§4.6    /    草案 PR #251、#252、#259": "Protocol §§3, 4.1, 4.6    /    Draft PRs #251, #252, #259",
    "钱包": "Wallet",
    "组装交易与见证": "Builds the transaction",
    "执行代理脚本": "Runs the proxy script",
    "解析当前权限": "Checks authority",
    "按方案验签": "Verifies the signature",
    "交易签名者": "Transaction signer",
    "代理脚本的哈希值": "Proxy script hash",
    "账户控制记录": "Account control record",
    "当前模式、密钥、代际": "Mode, key and counters",
    "共享公钥表": "Shared key registry",
    "算法编号与公钥": "Scheme ID and public key",
    "一笔 Neo N3 交易里，节点怎样核对权限？": "How a node checks authority",
    "Verification  /  只读验证": "Verification  /  Read the current state",
    "引擎依次执行 InvocationScript 和 VerificationScript。节点读取账户权限并检查签名。首次开户时，从见证取得初始公钥材料，重算账户标识。此阶段不写入登记表。":
        "NeoVM runs InvocationScript and then VerificationScript. The node verifies current authority. At opening, it derives the account ID from the witness. The registry stays unchanged.",
    "Application  /  执行业务脚本": "Application  /  Open the account and transfer the funds",
    "入口先调用 bootstrapAccount，复验开户材料并写入状态。接着调用 NEP-17 的 transfer，来源为旧地址，目标为新地址。迁入完成后，日常转出直接使用新地址。":
        "The entry script calls bootstrapAccount to verify the opening again and write the records. NEP-17 transfer moves the funds to the new address. Lin pays directly from there afterward.",
    "日常支付时，资产合约检查当前授权": "The token contract checks authority on each payment",
    "Runtime.CheckWitness(proxy) 同时受交易作用域和当前快照约束。若执行中已完成换钥，先前通过的旧授权不能继续代替新权限。钱包最终还要核对执行结果。":
        "Runtime.CheckWitness(proxy) depends on the signer’s scope and the current snapshot. If a key changes during execution, the earlier check cannot authorize spending under the new key. The wallet checks the final result.",
    "迁入后只用一个新账户": "One account after the transfer",
    "SmartAccount 管理谁有权签名，CryptoLib 按指定算法验签。小林在同一账户页即可付款、换钥或设置恢复。传统单签与多签的规则不变，留在旧地址的资产仍归旧权限管理。":
        "SmartAccount decides who can sign. CryptoLib verifies the signature. Lin can pay, change keys and set up recovery in one account view. Existing single-signature and multisignature scripts still govern any funds left at her old address.",

    # Script layout
    "60 字节验证脚本，逐字节读": "The 60-byte verification script",
    "下图按线序列出示例账户的全部 VerificationScript。每格一个字节，偏移从 0 起算。青色为开户时确定的账户标识，蓝色为固定原生合约哈希。":
        "Each cell shows one byte of the sample VerificationScript in wire order. Offsets start at zero. Teal marks the account ID fixed at opening. Blue marks the native contract hash.",
    "协议 §1.2、§4.1    /    REQ-SA-SA-001、REQ-SA-SA-002    /    草案 PR #259":
        "Protocol §§1.2, 4.1    /    REQ-SA-SA-001, REQ-SA-SA-002    /    Draft PR #259",
    "十进制偏移": "Offset",
    "长度": "Size",
    "字节或字段": "Bytes or field",
    "执行语义": "What the VM does",
    "声明压入 20 字节": "Pushes the next 20 bytes",
    "开户后固定的账户标识": "Identifies the account for its lifetime",
    "声明压入 6 字节": "Pushes the next 6 bytes",
    "方法名 verify 的 UTF-8 编码": "Encodes the method name verify in UTF-8",
    "SmartAccount 原生合约哈希": "Identifies the native SmartAccount contract",
    "上方连续十六进制每行 30 B。先把 proofBlob 压栈，再由脚本压入 accountId。PACK 产生 [accountId, proofBlob]，调用 SmartAccount.verify 后仅接受布尔真值。":
        "Each hex line holds 30 bytes. The invocation pushes proofBlob first. The script pushes accountId and PACK builds [accountId, proofBlob]. SmartAccount.verify must return Boolean true.",
    "哪一段会随换钥改变？": "Which bytes change when Lin replaces her key?",
    "这 60 个字节全部保持原值。算法编号、公钥和当前名单保存在链上状态中。每次签名生成的证明由 InvocationScript 携带。":
        "All 60 bytes stay the same. The chain stores the scheme, public key and current roster. Each transaction carries its own proof in InvocationScript.",

    # Identity
    "从公钥算出收款地址": "From public key to receiving address",
    "小林用 ML-DSA-65 开户。钱包用初始公钥及其算法推导 accountId，随后都用这个标识重建代理脚本。以下字节取自第 13 页的互操作样本。":
        "Lin opens her account with ML-DSA-65. Her wallet derives accountId from the first key and its scheme, then uses that ID to rebuild the proxy script. The values come from the fixtures on page 13.",
    "协议 §1.1、§1.2    /    REQ-SA-IDENT-001 至 004    /    公钥方案 04":
        "Protocol §§1.1, 1.2    /    REQ-SA-IDENT-001 through 004    /    Scheme 04",
    "公钥承诺": "Key commitment",
    "账户标识": "Account ID",
    "验证脚本": "Verification script",
    "收款地址": "Receiving address",
    "第一步    给初始公钥加上算法编号": "1    Prefix the opening key with its scheme ID",
    "取上述哈希的前 20 字节作为单钥账户标识，禁止全零。直接门限开户改用按成员承诺排序的名单推导标识，详见第 15 页。登记密钥本身不会取得控制权。":
        "For a single key, take the first 20 bytes of the hash. Reject an all-zero ID. A threshold opening uses sorted key commitments instead (page 15). Registration alone grants no authority.",
    "第二步    把标识写入第 4 页的固定模板": "2    Insert the account ID into the template on page 4",
    "scriptHash 为 RIPEMD160(SHA256(proxyScript))。Neo N3 地址将版本字节 0x35 与线序哈希拼接，再做 Base58Check。只有展示为 0x 开头的合约哈希时才反序。":
        "Compute RIPEMD160(SHA256(proxyScript)). Prefix the wire-order result with 0x35 and encode it with Base58Check. Reverse the hash only for its 0x-prefixed display form.",
    "第三步    将控制权和地址分别保存": "3    Store the account identity separately from its signing key",
    "账户记录指向完整的 32 字节 keyHash。新钥登记后，原有地址不会自动切换控制权。换钥交易成功执行时才更新指针。仅持有新公钥，无法反推出原 accountId。":
        "The control record references the full 32-byte keyHash. Registering a replacement leaves the old key in control until rotation succeeds. The new public key alone cannot recover the original accountId.",
    "钱包自检": "A check for wallet developers",
    "core20 来自固定的 38 字节原生合约派生脚本。核对显示值与线序值时要注意顺序。导入已换钥账户时，用原标识重算地址，并实查当前授权。":
        "A fixed 38-byte script determines core20. Check its byte order. When importing a rotated account, rebuild the address from its original ID and query the current authority.",

    # Activation
    "什么时候可以发出第一笔交易？": "When can Lin send her first transaction?",
    "有了收款码，小林还要确认能否开户。钱包先核实目标网络是否部署账户服务，再按候选区块高度查询签名算法状态。仅凭本地算法列表无法判断。":
        "Lin has a QR code. Her wallet must check that the target network has deployed the account service and supports her scheme at the candidate height.",
    "协议 §2、§7    /    REQ-SA-SCHEME-002、005    /    REQ-SA-ACT-001":
        "Protocol §§2, 7    /    REQ-SA-SCHEME-002, 005    /    REQ-SA-ACT-001",
    "Iara 在高度 H 同时引入算法表、SmartAccount 和 Paymaster。验证还要检查父状态。若在 H 块首次部署，最早 H+1 开户或批准计划，H+2 使用已确认的计划。":
        "Iara activates the registry, SmartAccount and Paymaster together. Verification checks the parent state. If first deployed at H, accounts and plans can start at H+1. Plans can first pay at H+2.",
    "H 前": "Before H",
    "开户未启用": "Opening unavailable",
    "H 当块": "At H",
    "示例中首次部署": "First deployment in this example",
    "父状态已有服务": "Service present in parent state",
    "首发算法表    公钥与签名均以字节计": "Launch profile    /    Public key and signature sizes in bytes",
    "编号": "ID",
    "签名方案": "Scheme",
    "公钥": "Public key",
    "签名": "Signature",
    "首发状态": "At launch",
    "未分配": "Unassigned",
    "可用": "Active",
    "永久保留": "Permanently reserved",
    "保留": "Reserved",
    "引入前单查返回 Null，列表省略。引入后未启用为 0，可用为 1（Active）。过渡期为 2（Retiring），现有凭据仍可验签，须及时迁移，禁止新增使用。各阶段包含起始块。停用后回到 0，保留描述，历史回放按当时高度处理。":
        "Before introduction, lookup returns Null and lists omit the scheme. Status 0 means inactive, 1 Active and 2 Retiring. Existing keys may still verify during retirement, but new use stops. Each stage starts at its stated height. After retirement, the descriptor stays at 0. Replay uses historical heights.",
    "边界情况": "Check the parent before sending",
    "若从创世部署，核对首个交易块的父状态。未配置 HF_Iara 时不启用服务。新开户首选 09 Falcon-padded-1024，小林使用的 04 也可登记。":
        "For genesis deployment, check the first block’s parent. Without HF_Iara, the service stays off. Wallets prefer Falcon-padded-1024 (09). Lin can still use 04.",

    # Proofs
    "03    /    日常支付": "03    /    Everyday payments",
    "迁入完成，付款还要带上公钥吗？": "Does every payment carry the public key?",
    "小林直接从新地址支付，单钥证明只带标签和签名。节点从登记表读取算法与公钥。以 ML-DSA-65 为例，公钥占 1,952 字节，签名占 3,309 字节。":
        "Lin’s single-key proof carries a tag and a signature. Nodes read the scheme and key from the registry. ML-DSA-65 uses a 1,952-byte public key and a 3,309-byte signature.",
    "协议 §3、§4.2    /    REQ-SA-NATIVE-002、REQ-SA-SA-003    /    字节为十进制 B":
        "Protocol §§3, 4.2    /    REQ-SA-NATIVE-002, REQ-SA-SA-003    /    Sizes in bytes",
    "首次开户": "Opening",
    "已开户支付": "Payment",
    "证明 {proof} B    /    最小推入前缀 3 B    /    完整见证另加 64 B":
        "Proof {proof} B    /    Minimal push prefix 3 B    /    Witness framing and verification script 64 B",
    "两笔见证相差 1,953 B，正好是一个算法字节加一份公钥。完整见证还包括调用脚本长度 3 B、验证脚本长度 1 B 与脚本 60 B。估算网络费还要计入签名者、属性和业务脚本。":
        "The 1,953 B difference is the scheme byte and public key. Both witnesses include length fields of 3 B and 1 B and a 60 B script. Fees also depend on signers, attributes and the application script.",
    "五种账户证明共用同一入口，费用见证见第 9 页": "Five account proofs share one entry. See page 9 for the fee witness.",
    "标签": "Tag",
    "用途": "Purpose",
    "标签之后的字段（按顺序）": "Fields after the tag, in wire order",
    "单钥支付": "Pay with one key",
    "单钥开户": "Open with one key",
    "门限支付": "Pay by quorum",
    "LE16(signerMask)、按置位索引升序排列的 M 份签名": "LE16(signerMask), M signatures in ascending set-bit order",
    "会话支付": "Session payment",
    "门限开户": "Open by quorum",
    "M、N、全部 N 份带编号公钥、LE16 位图、M 份签名": "M, N, all N tagged public keys, LE16 bitmap, M signatures",
    "InvocationScript 恰好推入一次 proofBlob。证明最多 255 B 用 0C 和单字节长度，256 至 65,535 B 用 0D 和 LE16，更长用 0E 和 LE32。单钥两例分别为 5,266 B、3,313 B。":
        "InvocationScript pushes proofBlob once. Use 0C and one length byte up to 255 B, 0D and LE16 from 256 to 65,535 B, then 0E and LE32. Here the invocation scripts occupy 5,266 B and 3,313 B.",
    "看清两个编号": "The position of each byte matters",
    "最前面的 01 表示单钥开户，紧随的 04 才是 ML-DSA-65。若第一个字节就是 04，它表示直接门限开户。钱包需要按字段位置解释编号。":
        "A leading 01 means single-key opening. The next byte, 04, selects ML-DSA-65. In the first position, 04 instead selects a direct threshold opening.",

    # Domains
    "签名究竟承诺了哪些字节？": "What exactly does Lin sign?",
    "小林确认金额、收款人和两项费用，钱包把交易哈希写进 DsaTx。交易、管理、恢复和消息各有签名域。完整前像经一次 SHA-256 得到送入签名方案的 32 字节摘要。":
        "Lin confirms the recipient, amount and both fees. The wallet includes the transaction hash in DsaTx. Transactions, administration, recovery and messages have distinct domains. One SHA-256 pass over the full preimage yields a 32-byte signing digest.",
    "协议 §4.3    /    protocol/vectors.json · signingDomains.DsaTx    /    本页使用独立黄金向量":
        "Protocol §4.3    /    protocol/vectors.json · signingDomains.DsaTx    /    Independent test vector",
    "DsaTx 的 101 字节前像": "The 101-byte DsaTx preimage",
    "域标签": "Tag",
    "版本": "Version",
    "网络": "Network",
    "核心": "Core",
    "账户": "Account",
    "代际": "Epoch",
    "名单": "Roster",
    "交易哈希": "Transaction hash",
    "图中按字段分段。各域的标签后均有 61 B 公共字段，依次为版本 01、LE32 网络魔数、线序 core20、线序 accountId20、BE64(epoch) 和 BE64(第二计数器)。":
        "Each domain tag precedes 61 common bytes. These encode version 01, LE32 network magic, core20 and accountId20 in wire order, BE64(epoch) and the second counter in BE64.",
    "域与前像": "Domain and size",
    "UTF-8 标签": "UTF-8 tag",
    "第二计数器": "Second counter",
    "附加字段": "Additional fields",
    "线序交易哈希 32 B": "32 B transaction hash in wire order",
    "动作 1 B 与载荷哈希 32 B": "Action byte and 32 B payload hash",
    "动作 01 与恢复载荷哈希": "Action 01 and recovery payload hash",
    "应用域哈希与载荷哈希": "App domain hash and payload hash",
    "用公开向量复算交易摘要": "Reproduce the transaction digest",
    "最后一行是摘要。此处使用协议黄金向量，账户与第 4 页的交易样本不同。应用消息的 appDomain 为 1 至 256 字节，先哈希再拼接，payloadHash 固定为 32 字节。":
        "The last line is the digest. This reference vector uses a different account from page 4. For application messages, hash the 1–256 byte appDomain before concatenation. The payloadHash is always 32 bytes.",
    "签名器应当显示原始意图": "Show the signer what she is approving",
    "硬件钱包应从结构化字段重建摘要，展示网络、账户、操作和目标，再请用户确认。链下登录须绑定挑战并实时查询授权状态，不能长期沿用已缓存公钥。":
        "A hardware wallet should rebuild the digest from structured fields and show the network, account, action and target. An off-chain login must bind a challenge and check current authority each time. A cached public key can be stale.",

    # Rotation
    "04    /    更换算法": "04    /    Switching schemes",
    "四笔互操作样本，地址逐字节相同": "Four transactions, one receiving address",
    "小林换算法后还要通知付款人吗？用第 4 页的脚本核对四份完整交易。样本从 ML-DSA-65 转向 secp256r1，独立于第 10 页本地链。图中长度包含整笔交易。":
        "Does Lin need to notify senders? Four interoperability fixtures reuse the script on page 4. They are independent of the local chain on page 10. Sizes include the full transaction.",
    "交易样本    tests/fixtures/sa-registered-key.json    /    协议 §5.1 · rotateCustody":
        "Fixtures    /    tests/fixtures/sa-registered-key.json    /    Protocol §5.1 · rotateCustody",
    "开户": "Opening",
    "首次付款": "First payment",
    "换钥": "Key rotation",
    "换钥后付款": "Next payment",
    "图中 ID 指见证的算法编号。换钥由原权限批准，新钥另签接管摘要。最后一笔以较短的经典签名付款。地址未变，无须通知付款人。下一笔须按新的签名长度重新估费。":
        "ID identifies the witness scheme. Lin moves from ML-DSA-65 to secp256r1. Senders keep the address. The next payment has a shorter classical signature, so her wallet should recalculate the fee.",
    "换钥前后，钱包要核对三件事": "Three checks before the wallet switches keys",
    "先登记新公钥，核实算法仍为 Active": "Register the new key and check its scheme is Active",
    "registerKey 将编号与公钥写入登记表，返回新 keyHash。检查它与本机计算值一致。登记同一把钥不会自动改变账户权限。":
        "registerKey stores the scheme and key. Compare the returned keyHash with the local value. Registration alone leaves control unchanged.",
    "让原权限和新钥共同确认": "Obtain approval from both sides",
    "rotateCustody 绑定目标算法、新 keyHash 和到期高度。原权限可签 DsaAdmin，或在满足入口和作用域条件时使用本笔账户见证。新钥必须签署接受变更的 DsaAdmin。":
        "rotateCustody binds the target scheme, keyHash and expiry. The old authority uses DsaAdmin or an eligible account witness under entry and scope rules. The new key signs DsaAdmin to accept.",
    "等待成功执行，再更新钱包": "Wait for execution before updating the wallet",
    "核对 CustodyRotated、原地址和 getAccount 返回的新钥。此例 epoch 从 1 变成 2，rosterGen 仍为 0。旧会话失效，待处理门限和恢复请求一并取消。":
        "Check CustodyRotated, the address and the new key in getAccount. Here epoch rises from 1 to 2 and rosterGen stays at 0. Sessions lapse. Pending threshold and recovery requests are canceled.",
    "同地址不代表同等保护": "The protection level can change",
    "样本刻意展示由后量子方案切到经典方案，不能将最后一笔标为抗量子支付。反向迁移同样需要新钥登记与接受签名。门限模式下换钥只替换后备钥，主权限仍属于名单。":
        "The final payment needs only a classical signature. Switching back requires registration and acceptance again. In threshold mode, rotation replaces only the fallback key. The roster keeps spending authority.",

    # State
    "换钥后，节点如何找到新公钥？": "How does a node find the new key?",
    "小林用原收款地址定位账户标识。日常单签读取控制记录，再按完整密钥哈希取出算法与公钥。多人签名时，节点改从生效名单确定本笔参与者。":
        "Lin’s address identifies the account. A node follows its control record and full key hash to the signing scheme and key. For a threshold payment it reads the active roster.",
    "协议 §5.1、§5.2    /    REQ-SA-STORE-001 至 003    /    recordSchemaVersion = 1":
        "Protocol §§5.1, 5.2    /    REQ-SA-STORE-001 through 003    /    recordSchemaVersion = 1",
    "地址定位账户": "Find the account",
    "确定当前模式": "Read the mode",
    "单钥或 0x57": "Single key or 0x57",
    "取得 keyHash": "Read keyHash",
    "算法与公钥": "Get scheme and key",
    "八种账户记录，另有计划 0x5C 与使用记录 0x5D": "Eight account records. Plans use 0x5C and usage marks use 0x5D.",
    "前缀": "Prefix",
    "逻辑后缀": "Key suffix",
    "记录长度": "Value size",
    "收款地址的线序哈希": "Address hash in wire order",
    "反向定位 accountId": "Reverse lookup of accountId",
    "托管钥、模式与四个计数器": "Custody key, mode and four counters",
    "生效中的门限名单": "Active threshold roster",
    "待处理门限提案及窗口": "Pending proposal and its window",
    "accountId + 会话钥哈希": "accountId + session key hash",
    "58 B 或 25 B": "58 B or 25 B",
    "会话授权或同代际撤销标记": "Session grant or revocation marker",
    "恢复守护人名单": "Recovery guardian roster",
    "恢复目标、窗口与代际": "Recovery target, window and version",
    "1 + 公钥长度": "1 + key length",
    "全局共享的带编号公钥": "Shared public key with scheme ID",
    "控制记录如何装入 67 字节": "Inside the 67-byte control record",
    "偏移从 0 开始，四个计数器均为无符号大端 64 位整数。控制记录只持有托管钥承诺，公钥放在共享表中。数据库键另计 4 字节合约 ID、1 字节前缀和后缀。":
        "The four counters are unsigned 64-bit big-endian integers. The record stores a key commitment. The registry holds the key. Database keys add a 4-byte contract ID, one prefix byte and a suffix.",
    "钱包读取顺序": "Wallet lookup order",
    "已知 accountId 时直接读取 getAccount，再按需要查 getKey、getRecovery 和已知会话。仅有收款地址时先借助反向索引定位标识，随后重算地址并核验当前权限。":
        "With accountId, call getAccount and look up getKey, getRecovery and known sessions as needed. With only an address, first use the reverse index, then recompute the address and verify current authority.",

    # Threshold
    "05    /    共同管理": "05    /    Shared control",
    "三人管钱，至少两人同意才付款": "Two of three family members must sign",
    "规则推演从这里开始。小林希望和两位家人共同管理这个账户。先登记成员公钥，再由当前权限提出门限提案。到执行窗口内应用提案，地址继续沿用。":
        "Consider a possible next step. Lin and two relatives register their keys. The current authority proposes a threshold. Applying it within the window preserves the address.",
    "协议 §4.2、§4.5、§5.1    /    REQ-SA-ABI-006    /    1 ≤ M ≤ N ≤ 10":
        "Protocol §§4.2, 4.5, 5.1    /    REQ-SA-ABI-006    /    1 ≤ M ≤ N ≤ 10",
    "当前权限提出名单": "Propose the new roster",
    "等待区块窗口": "Wait for the window",
    "核对 rid 与目标": "Check request ID and target",
    "生效后按门限支付": "Require the new quorum",
    "示例    索引 0 与 2 的成员共同签名": "A payment signed by members 0 and 2",
    "索引 0   /   已签": "Index 0   /   Signed",
    "索引 1   /   未签": "Index 1   /   Did not sign",
    "索引 2   /   已签": "Index 2   /   Signed",
    "名单按 keyHash 严格升序，索引由排序决定。位图恰好置 M 位，签名按索引升序排列。两名签署者都使用 04，因此证明占 3 + 2 × 3,309 B，调用脚本占 6,624 B。":
        "Sort keyHash values in strictly ascending order. Set M bits and list signatures in index order. Both members use 04. The proof takes 3 + 2 × 3,309 B and the invocation script takes 6,624 B.",
    "直接门限开户走另一种证明": "A new account can start with a threshold",
    "若另开新户，首次见证含 N 把带编号公钥及 M 份签名。开户时 epoch 和 rosterGen 均为 1。首个成员的哈希占据后备槽位，后备钥本身不能绕过门限。":
        "The first witness carries N tagged public keys and M signatures. Both epoch and rosterGen start at 1. The first member’s key hash fills the fallback slot. It cannot override the threshold.",
    "从门限退回单钥": "Returning to one key",
    "提案必须写明 M=0、N=1、members=[custodyKeyHash]。提案和执行时均复核该钥是当前已登记后备钥，且仍为 Active 或 Retiring。若要选另一把钥，先完成换钥并重读代际。":
        "Specify M=0, N=1, members=[custodyKeyHash]. At proposal and execution, the target must be the current registered fallback key with an Active or Retiring scheme. To use another key, rotate it first and read the updated epoch.",

    # Fees
    "多人签名，怎样估算费用？": "What will shared control cost?",
    "小林沿用已有地址，需要估算密钥登记、提案和执行费用。若直接开一个多人账户，还要单算首次见证和登记。本页比较十人使用同一种算法的情形。":
        "Lin needs estimates for registration, proposal and execution. A new threshold account also needs an estimate for its first witness and initial storage. Here all ten members use the same scheme.",
    "协议 §6    /    草案 PR #252 · Payment and opening sizes    /    1 GAS = 100,000,000 datoshi":
        "Protocol §6    /    Draft PR #252 · Payment and opening sizes    /    1 GAS = 100,000,000 datoshi",
    "方案": "Scheme",
    "付款调用 / B": "Payment / B",
    "开户调用 / B": "Opening / B",
    "付款验证 / datoshi": "Payment check / datoshi",
    "ECDSA 01 或 02": "ECDSA 01 or 02",
    "UOV 03": "UOV 03",
    "SLH 07（保留）": "SLH 07 (reserved)",
    "示例采用 Huyao、F=300,000 和单个代理见证。付款与开户使用相同的 M/N。保留方案只作容量估算。表中 03 门限开户超过 67,072 B 调用上限和 102,400 B 整笔交易上限。":
        "These invocation sizes assume Huyao, F=300,000, one proxy witness and the same M/N for both uses. Reserved schemes illustrate capacity only. The 10-of-10 opening under 03 exceeds both limits, 67,072 B for the invocation and 102,400 B for the transaction.",
    "以十把全新 ML-DSA-65 公钥为例": "Ten new ML-DSA-65 public keys",
    "前两行是证明长度，各加 3 B 推入前缀，得到表内调用脚本长度。最后一行是新增存储，其中 165 B 包含反向索引、控制记录与名单固定部分。":
        "Add a 3 B push prefix to each proof above to get the invocation sizes in the table. The last line counts new storage. The fixed 165 B cover the reverse index, control record and roster overhead.",
    "若 StoragePrice 为 100,000 datoshi/B，仅存储就需 20.385 GAS。假设目标网络每块系统费上限为 20 GAS，这笔开户需要先分批登记部分公钥，再模拟开户执行。":
        "At a StoragePrice of 100,000 datoshi/B, storage alone costs 20.385 GAS. If the block system fee cap is 20 GAS, register some keys in earlier transactions, then simulate the opening again.",
    "网络费和系统费要分开估算": "Estimate network and system fees separately",
    "NetworkFee 扣除字节与属性费用后，各签名者共享至多 30 GAS 验证预算。SystemFee 还要覆盖开户复验、写入和后续调用。异构名单要分别检查尺寸最大与验签最贵的 M 人组合。":
        "After byte and attribute charges, all signers share a NetworkFee verification budget of at most 30 GAS. SystemFee covers the second opening check, writes and subsequent calls. For mixed rosters, test the largest and costliest M-member combinations separately.",
    "预登记改变的是当笔写入量": "What earlier registration saves",
    "已登记的密钥无需重复支付新增登记费。0x04 仍然携带全体公钥，不能靠预登记压缩首次见证。分批登记也有交易成本，应对全程重新估费。":
        "The opening avoids paying twice to register the same key. The 0x04 witness still carries every public key. Include all earlier transactions when comparing total costs.",

    # Sessions
    "06    /    委托付款": "06    /    Delegated payments",
    "订阅服务能从这个地址扣多少钱？": "How much may a subscription charge?",
    "小林希望每月从原地址付订阅费。两位成员按生效门限批准会话密钥。之后服务用会话钥签名，受目标合约、有效期和单笔费用约束。":
        "Lin wants monthly payments. Two members approve a session key. The service signs with that key under limits on the target contract, expiry and transaction fees.",
    "协议 §4.2、§5.1、§8    /    REQ-SA-SESSION-001    /    草案 PR #254":
        "Protocol §§4.2, 5.1, 8    /    REQ-SA-SESSION-001    /    Draft PR #254",
    "账户持有人": "Account holders",
    "受托服务": "Service",
    "0x03 会话见证": "0x03 session witness",
    "读取会话并核对配额": "Checks session quota",
    "资产合约": "Token contract",
    "图示为经过外部守卫的路径。PolicyGuard 可用只读 getTxSessionKey(accountId) 取得本笔经核验的会话哈希，检查订阅收款方与额度，再由守卫调用资产合约。":
        "An external PolicyGuard calls the read-only getTxSessionKey(accountId) to obtain this transaction’s verified session hash. It checks the recipient and allowance, then calls the token contract.",
    "三种作用域": "Three ways to restrict the scope",
    "指定合约的一次确定调用": "One exact call of the named contract",
    "脚本必须恰为该调用，压栈均为最短编码；约束随会话签名并存储在原生层":
        "Script is exactly that call, every push minimal",
    "模式": "Mode",
    "授权边界": "Boundary",
    "交易签名者的限制": "Restrictions on the transaction signer",
    "指定的目标合约": "Named target contract",
    "CustomContracts 仅含该目标，或每条允许规则均限定其脚本哈希":
        "CustomContracts lists only this target, or each allow rule requires its script hash.",
    "指定守卫的直接调用": "A direct call from the designated guard",
    "使用 WitnessRules，所有允许规则均须蕴含 CalledByContract(guard)":
        "Use WitnessRules. Every allow rule must imply CalledByContract(guard).",
    "单笔费用上限与业务金额分开管理": "A transaction fee cap and a spending limit do different jobs",
    "费用上限约束整笔交易。报价时须以完整网络费替代草稿值。若要限制订阅可支付的代币数额、收款方或频率，需要由业务合约或守卫另行检查。":
        "Apply the cap to the whole transaction. Quote the final network fee. The application or guard must enforce limits on token amounts, recipients and frequency separately.",
    "单个会话撤销后，同一代际保留撤销标记。批量撤销推进 sessionEpoch，无须遍历历史会话。会话证明不能代替账户主权限办理管理操作或调用 verifyMessage 完成认证。":
        "Revoking one key leaves a marker for its generation. Revoking all sessions advances sessionEpoch without scanning old grants. Session proofs cannot manage the account or authenticate via verifyMessage.",
    "钱包如何展示授权": "What the wallet should show",
    "显示谁能调用哪个合约、何时到期、单笔最高费用和会话钥所用算法。即使主授权要求后量子签名，现有委托的算法和权限也需要单独说明。":
        "Identify who can call each contract, the expiry height, maximum fee and session scheme. Even when the main authority requires a post-quantum signature, each delegation has its own key and scope.",

    # Sponsorship
    "02    /    首次迁入": "02    /    The first transfer",
    "把 1 GAS 全部迁入，谁付手续费？": "Who pays if Lin moves all her GAS?",
    "小林希望有人代付开户和迁入的费用。普通 v1 代付要求代付人逐笔签名，即使 Scope=None 也要提供有效见证。以下离线账本示例用同一付款人为两人分别代付。":
        "Lin wants to move her full 1 GAS balance. Ordinary v1 sponsors sign each transaction. Even Scope=None requires a valid witness. Here one payer covers two users separately.",
    "协议 §4.6 · REQ-SA-TX-002    /    docs/engineering/SPONSORED-PQ-OPENING.zh-CN.md":
        "Protocol §4.6 · REQ-SA-TX-002    /    docs/engineering/SPONSORED-PQ-OPENING.zh-CN.md",
    "签名位置": "Position",
    "角色与作用域": "Role and scope",
    "为这笔交易授权的内容": "What the signer approves",
    "第 0 位": "0",
    "代付人  /  None": "Payer  /  None",
    "承担 NetworkFee 与 SystemFee。": "Pays NetworkFee and SystemFee.",
    "第 1 位": "1",
    "新代理  /  CalledByEntry": "New proxy  /  CalledByEntry",
    "用 ML-DSA-65 签交易，提交 0x01 开户证明。": "Signs with ML-DSA-65 and submits proof 0x01.",
    "第 2 位": "2",
    "来源  /  CalledByEntry": "Source  /  CalledByEntry",
    "授权 NEP-17 合约从来源地址转出代币。": "Authorizes the NEP-17 token transfer from the source.",
    "一位用户一笔交易": "One transaction per user",
    "付款人先报价，固定两项费用、签名者顺序、脚本、Nonce 和有效高度。三方按各自规则签署同一 tx.Hash，用户的开户摘要使用 0/0。付款人签名留空时，测试中的三笔交易都在入块前被拒绝，余额未变。":
        "Fix fees, signer order, script, nonce and expiry. All parties sign the same tx.Hash. Opening uses 0/0. Without the payer’s signature all three attempts failed before inclusion. No balances changed.",
    "补齐签名后，谁的 GAS 余额发生了变化？": "How did the balances change after everyone signed?",
    "区块与操作": "Block and action",
    "结果": "Result",
    "代付人": "Payer",
    "来源": "Source",
    "用户 A": "User A",
    "用户 B": "User B",
    "第 1 块    准备资金": "1   /   Fund the accounts",
    "第 2 块    给 A 转入 1": "2   /   Send 1 to A",
    "第 3 块    给 B 转入 2": "3   /   Send 2 to B",
    "第 4 块    给 B 转入 1": "4   /   Send 1 to B",
    "单验证人内存链，单位为 GAS。系统费 5、网络费 1。轮到 B 时，来源和小林的旧地址一样只剩 1。第 3 块转出 2 失败，第 4 块改签 1 才完成开户。":
        "The single-validator test chain charged 5 GAS in system fees and 1 GAS in network fees. Like Lin, B had just 1 GAS at the source. Sending 2 failed. B signed for 1 and opened the account in block 4.",
    "入块和执行成功要分开看": "An included transaction can still fail",
    "第 3 块中 transfer 返回 false，ASSERT 触发 FAULT。开户与转账写入回滚，代付人仍支付 6 GAS。如果社区只愿为成功迁入付费，可按下一页的方式批准条件代付计划。":
        "In block 3, transfer returned false and ASSERT triggered FAULT. The account opening and transfer rolled back. The payer still spent 6 GAS. A community that wants to pay only for successful transfers can use the plan on the next page.",

    # Sponsorship terms, scripts and application trial
    "02    /    条件代付": "02    /    Fee sponsorship",
    "已有地址也能申请应用代付": "Sponsoring an application action",
    "小林用已有地址签名就能参加活动，无需持币或另行开户。赞助人用 SmartAccount 预先批准 Paymaster 计划。符合条件的操作成功入块后，费用从赞助人原地址扣除。":
        "Lin can sign with an existing address and no GAS. A sponsor approves a Paymaster plan once. Each successful action included in a block charges the sponsor’s existing SmartAccount.",
    "Iara 代付草案    /    protocol/neps/nep-smartaccount-paymaster.md    /    离线模型见 formal/research":
        "Local draft    /    protocol/neps/nep-smartaccount-paymaster.md    /    Model in formal/research",
    "赞助人": "Sponsor",
    "一次批准计划": "Approves the plan",
    "小林": "Lin",
    "核对计划并签名": "Reviews and signs",
    "节点": "Nodes",
    "按顺序试执行全块": "Run the block in order",
    "有效块提交": "Accepted block",
    "原地址扣费一次": "Charge the payer once",
    "一份计划选择一种操作": "One plan authorizes one type of action",
    "基础模式": "Base mode",
    "赞助范围": "Eligible action",
    "限制条件": "Restrictions",
    "模式 3": "Mode 3",
    "已有账户调用应用": "Application call",
    "按地址限次，1 ≤ perUser ≤ 计划总笔数": "Per signer, perUser ranges from 1 to the plan count.",
    "模式 0  /  29 B": "Mode 0  /  29 B",
    "仅限原子开户": "Atomic opening only",
    "Active 单钥 03、04、08、09，须符合费用上限": "Active key 03, 04, 08, 09 within fee limits.",
    "模式 1  /  113 B": "Mode 1  /  113 B",
    "开户，可选一次迁入": "Opening, optional transfer",
    "迁入资产和金额须符合计划，来源另签": "Check asset and amount. The source signs.",
    "模式 2  /  113 B": "Mode 2  /  113 B",
    "开户且必须迁入": "Opening, required transfer",
    "0x40 可指定来源，追加 20 B": "Flag 0x40 pins the source in 20 extra bytes.",
    "表中为基础长度。加 0x80 时，末尾附 1 至 64 个按线序升序排列的不同脚本哈希。应用核对签名地址，开户核对新代理地址。模式 0 至 2 每个账户标识限一次。":
        "Flag 0x80 adds 1 to 64 distinct script hashes in ascending wire order. Match the signer for actions and the new proxy for openings. Modes 0 to 2 allow one use per account ID.",
    "主钥或门限可撤换唯一计划。替换生成新 planId。epoch 或 rosterGen 改变使计划失效。hasUsedFeePlan 为真只表示用过，仍可能有余次。":
        "The owner or quorum controls one plan. Replacement changes planId. A new epoch or rosterGen ends it. A true hasUsedFeePlan means prior use. Further calls may still qualify.",
    "离线模型    /    有预算也可能没有名额": "Offline model    /    Slots can run out before the budget",
    "高度 1,000,001 至 1,100,000，含两端。交易须在计划截止前或当块到期。单笔上限 6 GAS，按每笔 4 GAS 推演 100 次开户。":
        "The plan covers blocks 1,000,001 to 1,100,000 inclusive. Transactions must expire by the last block. The cap is 6 GAS. Each of 100 openings costs 4 GAS here.",
    "计划进度": "Progress",
    "账户余额": "Balance",
    "剩余预算": "Budget left",
    "剩余名额": "Slots left",
    "批准计划后": "Plan approved",
    "首笔成功后": "First opening",
    "第 100 次成功，第 101 次被拒绝": "100 accepted, 101st rejected",
    "预算不锁定 GAS。同块累计地址次数、总笔数和费用。若剩 10 GAS，6 加 4 刚好，6 加 6 超支。另有普通交易付 3 GAS 时，父状态余额至少需 13 GAS。":
        "No funds are locked. Sum uses per signer, slots and fees across the block. A 10 GAS budget covers 6 plus 4 but excludes 6 plus 6. With 3 GAS in ordinary fees the parent balance must cover 13 GAS.",
    "用户无需垫付，赞助人须先批准计划": "The sponsor approves a plan before Lin signs",
    "这是独立 NEP 草案，无正式编号。若 H 块首次部署，最早 H+2 才能使用父状态中已批准的计划。更换计划、代付人或改成自付时，钱包要再次征得用户同意。":
        "The draft has no NEP number. If deployed at H, first use is H+2 with a confirmed plan in parent state. Ask again before switching plan or payer, including self-payment.",
    "小林签名时，怎样限定应用和操作？": "Which call does Lin approve?",
    "tx.Hash 不含见证。Paymaster 将赞助人列为首签名者，把 planId 写入脚本。小林用传统单签、多签或已登记的 SmartAccount 主权限签名，赞助人无需逐笔签名。":
        "tx.Hash excludes witnesses. Paymaster lists the sponsor first and puts planId in the script. Lin signs with an N3 key, multisig or SmartAccount owner authority. The sponsor can stay offline.",
    "应用实测    /    docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json":
        "Application trial    /    docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json",
    "模式 3    /    指定应用领取权益": "Mode 3    /    Claiming a campaign benefit",
    "本例脚本 99 B，调用 claim(actor, 07 01)。计划绑定目标合约、部署编号 1、更新计数 0、方法与固定参数。设立时、父状态及执行前均核验部署和 ABI。1B 压入调用标志 0x0B。":
        "This 99 B script calls claim(actor, 07 01). The plan fixes target, deployment ID 1, revision 0, method and data. Check deployment and ABI at installation, in the parent and before execution. Opcode 1B pushes flags 0x0B.",
    "从初始化到返回，应用与迁入合约均不得向外转调、执行 CALLT、加载动态脚本、回调或重入。应用需 HALT，返回布尔 true 并通过 ASSERT。":
        "From initialization, both action and transfer targets must avoid downstream calls, CALLT, dynamic scripts, callbacks and reentry. Actions must HALT, return Boolean true and pass ASSERT.",
    "四节点应用实测    /    每地址两次，合计三笔": "Four-node trial    /    Two uses per address, three in total",
    "名单计划 0x83": "Invited plan 0x83",
    "A / B 次数": "Uses A / B",
    "预算 / 笔数": "GAS / slots left",
    "A 首次": "A, first use",
    "A 再次": "A, second use",
    "A 第三次": "A, third request",
    "B 首次": "B, first use",
    "第 17 块成功": "Block 17, success",
    "第 18 块成功": "Block 18, success",
    "第 19 块成功": "Block 19, success",
    "超限，拒绝": "Rejected at limit",
    "第 15 块建立公开计划。合约写入后返回 false，试写丢弃。第 16 块改为名单 A、B，预算 18 GAS。C 未获邀，A 的参数 07 02 不符。四次拒绝均不扣费、不计次。每笔成功实扣 6 GAS。":
        "Under block 15’s public plan a false return discarded a write. Block 16 restricted 18 GAS to A and B. C was unlisted and A tried 07 02. Four rejections used no fee or slot. Each success cost 6 GAS.",
    "签名位置与候选代付见证    /    65 B": "Signer order and proposed 65 B fee witness",
    "位置 0 为赞助账户，None 作用域的 0x05 仅付费。位置 1 为应用用户或新代理（0x01 开户）。迁入时另加位置 2 的来源。各地址不同，用户与来源均用 CalledByEntry。":
        "Slot 0 pays only, with 0x05 and scope None. Slot 1 is the actor or new proxy (0x01 opening). Transfers add the source at slot 2. Addresses must differ. User and source use CalledByEntry.",
    "开户脚本的 35 B 计划承诺在偏移 70": "Opening script    /    35 B commitment at offset 70",
    "开户先执行 70 B 的 bootstrapAccount，再用 0C 20 压入 planId，45 丢弃它。仅开户共 105 B。迁入再追加 transfer(source, newProxy, amount, null) 和 ASSERT。":
        "After the 70 B bootstrapAccount prefix, 0C 20 pushes planId and 45 drops it. Opening alone uses 105 B. Migration appends transfer(source, newProxy, amount, null) and ASSERT.",

    # Receipts
    "余额只有 1 GAS，转出 2 GAS 会怎样？": "What if Lin tries to send 2 GAS with 1 GAS?",
    "在较早的 Neo Express 四节点本地链上，Paymaster 专用于开户迁入。第 8 块后，小林只有 1 GAS。四个节点均拒绝迁入 2 GAS。她重新签名，第 9 块成功迁入 1 GAS。":
        "In an earlier four-node Neo Express trial of Paymaster openings, Lin had 1 GAS after block 8. All nodes rejected her 2 GAS request. She signed again and moved 1 GAS in block 9.",
    "入块前后    /    余额与预算的单位为 GAS": "Before and after inclusion    /    Balances and budgets in GAS",
    "赞助方余额": "Sponsor balance",
    "预算 / 名额": "Budget / slots",
    "第 8 块    另一人开户": "Block 8   /   Another user",
    "成功": "Opened",
    "小林请求迁入 2": "Lin requests 2",
    "未入块": "Excluded",
    "第 9 块    小林改签 1": "Block 9   /   Lin signs for 1",
    "开户并到账": "Funds arrived",
    "第 18 块    两笔竞争": "Block 18   /   Two requests",
    "迁入 1": "Moved 1",
    "第 7 块的计划有 18 GAS 和 2 个名额。每笔系统费 5、网络费 1，管理费用另计。小林首次申请被拒后，余额、预算与名额均未变化。第 9 块只扣一次 6 GAS。":
        "The plan began at block 7 with 18 GAS and two slots. Fees were 5 GAS for execution and 1 for the network. Plan management cost extra. Lin’s failed attempt used no slot or budget. Block 9 charged 6 GAS once.",
    "这些区块由三名验证人联合签名。四个节点对区块和执行结果的观测一致。费用由本次试验指定，实际报价取决于交易和网络参数。":
        "Three validators signed each block. All four nodes agreed on the blocks and execution results. The test fixed the fees. Actual quotes depend on the transaction and network settings.",
    "为什么两笔都能进内存池，却只有一笔入块？": "Why did two requests enter the mempool but only one settle?",
    "第 16 块    新计划": "Block 16    New plan",
    "来源 2，预算 12，名额 2": "Source 2, budget 12, slots 2",
    "两笔竞争": "Competing requests",
    "分别请求迁入 1 和 2": "Transfers of 1 and 2",
    "第 18 块    重建": "Block 18    Rebuilt",
    "本轮迁入 1，来源剩 1": "Moved 1, leaving 1",
    "补款后，两笔请求单独看都付得起，但合计需要 3 GAS。本轮另一账户未开户，也未登记公钥。另一轮先收录了 2 GAS，协议不保证小额优先。":
        "After a top-up either request fit alone, but together they needed 3 GAS. The other account and key stayed unregistered. A separate run accepted 2 GAS first. Smaller transfers have no priority.",
    "入块条件    /    开户与迁入的执行结果": "Inclusion checks for openings and transfers",
    "提议人和每个验证人从父状态建立隔离快照，费用先行，按真实顺序试执行完整候选块。开户须 HALT，AccountCreated 中的账户和算法须匹配。若迁入，转账须返回布尔 true，ASSERT 通过，并由指定合约发出来源、目标与金额都匹配的 Transfer 事件。":
        "Each validator and the proposer run the ordered block on an isolated parent snapshot, fees first. Opening needs HALT and AccountCreated matching account and scheme. The token must return Boolean true, pass ASSERT and emit Transfer with matching source, destination and amount.",
    "代付交易出现 FAULT 或条件不符，候选块无效": "A sponsored FAULT or a failed check invalidates the candidate",
    "丢弃整份试算。提议人移除失败交易后，从父状态重建并重验全块。未入块的请求不扣费、不消耗预算、不占名额。四个节点在同一台机器上运行，本次实测不表示公共网络已启用。":
        "Discard the trial. The proposer must remove the failed request and recheck the rebuilt block from its parent. Excluded requests consume no fees, budget or slots. All four nodes ran on one machine. This trial predates Iara.",

    # Recovery
    "07    /    失钥恢复": "07    /    Recovering access",
    "凑不齐两份签名，怎样取回控制权？": "What if two signatures are out of reach?",
    "小林丢失设备，剩余成员也凑不齐门限。幸好此前已设置三位守护人。按三选二规则，他们可以提议恢复到已登记的 ML-DSA-65 新钥。提交交易仍需安排付款人。":
        "Lin lost her device. The family cannot reach its threshold. Two of three existing guardians can propose a registered ML-DSA-65 key. Each transaction still needs a payer.",
    "协议 §4.5、§5.1、§6    /    REQ-SA-REC-001、REQ-SA-THRESH-001":
        "Protocol §§4.5, 5.1, 6    /    REQ-SA-REC-001, REQ-SA-THRESH-001",
    "申请  /  initiateRecovery": "Request recovery  /  initiateRecovery",
    "守护人用 DsaGuardian 签署恢复目标、到期高度和当前代际。成功申请推进 guardianGen，并写入独立的请求编号与执行窗口，当前付款权限暂时保留。":
        "Guardians sign the target, expiry and counters with DsaGuardian. Success advances guardianGen and records a request ID and window. Spending authority stays in place.",
    "等待与否决  /  cancelRecovery": "Wait or veto  /  cancelRecovery",
    "钱包显示目标密钥和生效区间。原有账户权限可撤销匹配编号的申请。到达起始高度不会自动换钥，需要链上调用完成恢复。":
        "The wallet shows the key and eligible heights. The current authority can cancel the matching request by ID. Reaching the first eligible block does not rotate the key. Someone must submit the final call.",
    "执行  /  finalizeRecovery": "Complete recovery  /  finalizeRecovery",
    "任何人可在窗口内提交执行。节点根据当前请求重新核对代际、守护人及目标钥的 Active 状态。成功后回到单钥，保留地址和守护人，清除生效门限名单及挂起提案。":
        "Anyone can submit during the window. Nodes recheck the request, counters, guardians and Active target. Success restores single-key control, keeps the address and guardians, and clears the roster and pending proposals.",
    "按区块高度计算，两个端点均可执行": "Both endpoints of the execution window are valid",
    "申请块": "Request block",
    "等待 201,600 块": "Wait 201,600 blocks",
    "201,601 个有效高度": "201,601 eligible heights",
    "示例采用 3 秒区块间隔。等待和窗口分别按 max(基线块数, 向上取整(基线块数 × 15,000 / 间隔毫秒数)) 计算。基线在 15 秒时为 40,320 块，3 秒时为 201,600 块。":
        "For both delay and window, use max(baseline, ceil(baseline × 15,000 / interval in ms)). A baseline of 40,320 blocks at 15 seconds becomes 201,600 blocks at 3 seconds, as shown here.",
    "两次高度加法都必须落在 UInt32 内。间隔变化只影响新申请与预计时间。现有记录按写入时的高度执行。门限提案和恢复各有独立的等待参数和窗口参数。":
        "Both height sums must fit UInt32. Interval changes affect new requests and time estimates. Stored heights remain fixed. Threshold changes and recovery each have separate delay and window settings.",
    "下一块还能执行吗？": "Can Lin complete recovery in the next block?",
    "取同一快照已确认高度 h，检查 h < endHeight 且 h + 1 ≥ readyHeight，并复核请求版本。若已确认最后有效块，新交易便无法进入该窗口。到期不会自动删除请求。":
        "Read confirmed height h and the request version from one snapshot. Check h < endHeight and h + 1 ≥ readyHeight. Once the final eligible block is confirmed, the window has closed. Expiry does not delete the record.",

    # Counters
    "恢复期间，旧授权何时失效？": "When does the old authority expire?",
    "小林的恢复请求已经发出，订阅服务还能划款吗？在恢复完成前，申请本身不使会话失效。执行后，钱包核对四个计数器，判断哪些签名与请求仍然有效。":
        "Can the subscription service still collect while Lin waits? Filing a recovery request leaves existing sessions valid. After each action the wallet reads four counters to check which signatures and requests still apply.",
    "协议 §4.5、§5.1    /    对照 AccountControlRecord 与治理事件顺序":
        "Protocol §§4.5, 5.1    /    AccountControlRecord and governance event order",
    "成功的操作": "Successful action",
    "保持": "Same",
    "首次提出门限变更": "First threshold proposal",
    "替换或撤销门限提案": "Replace or cancel a proposal",
    "执行门限变更": "Apply threshold change",
    "撤销全部会话": "Revoke all sessions",
    "设置守护人、申请或取消恢复": "Set guardians, file or cancel recovery",
    "完成恢复": "Finalize recovery",
    "epoch、rosterGen 或 sessionEpoch 任一变化都会使旧会话失效。只修改守护人或发起恢复时，现有会话仍可使用。撤销守护人配置采用 M=0、空名单，与门限退出所需的唯一目标不同。":
        "A change to epoch, rosterGen or sessionEpoch invalidates old sessions. Changing guardians or filing for recovery leaves them intact. To clear guardians, use M=0 and an empty list. Leaving threshold mode requires a named target.",
    "门限提案和恢复请求同时存在时": "When a threshold proposal and recovery request coexist",
    "先成功的操作": "First success",
    "该调用内的事件顺序": "Event order within that call",
    "门限落地": "Apply threshold",
    "恢复完成": "Finish recovery",
    "以账本先成功执行的变更为准。三种情形都会清空两项待处理记录，连带取消不额外增加代际。若只是单独取消其中一项，另一项仍保留。":
        "The first successful change clears both pending records in all three cases. An incidental cancellation does not advance another counter. Canceling one request on its own leaves the other in place.",
    "签名前再次读取请求": "Read the requests again before signing",
    "applyThreshold 和 finalizeRecovery 只接收 accountId，根据执行时存在的请求操作。钱包应展示并复核两项请求的编号、目标、窗口及连带取消影响。":
        "applyThreshold and finalizeRecovery take only accountId and use the request present at execution. Show and recheck both IDs, targets, windows and the consequences of canceling the other request.",

    # Device and wallet
    "在新设备上确认，找回的是原账户": "Confirm the account on a new device",
    "小林确认恢复交易成功后，用备份里的原账户标识找回收款地址，再核对新钥。助记词可以重新派生密钥，但新公钥无法反推原账户标识。开户、换钥和恢复后都应更新备份。":
        "Lin checks the address and key using the account ID in her backup. A mnemonic can derive keys. A new key alone cannot recover the ID. Refresh backups after every change.",
    "协议 §7    /    草案 PR #261、#253、#260、#254、#255":
        "Protocol §7    /    Draft PRs #261, #253, #260, #254, #255",
    "取得身份": "Find identity",
    "原地址或 accountId": "Address or accountId",
    "重建脚本": "Rebuild script",
    "核对代理地址": "Verify proxy address",
    "读当前权限": "Read authority",
    "匹配设备": "Match device",
    "确认可用签名者": "Confirm usable keys",
    "要备份哪些材料？": "What belongs in the backup?",
    "材料": "Item",
    "作用": "Purpose",
    "恢复时的处理": "How to restore it",
    "账户身份记录": "Account identity",
    "网络、accountId、原收款地址": "Network, accountId and address",
    "重算脚本哈希，核对地址和网络": "Check hash, address and network.",
    "加密密钥或硬件引用": "Key file or device",
    "获得实际可用的签名能力": "Access to the signing key",
    "恢复当前钥或连接硬件设备": "Restore the key or link the device.",
    "派生路径与公钥标签": "Path and key tag",
    "确定算法、账户序号及索引": "Scheme, account and index",
    "按派生规范重算带编号公钥": "Derive the tagged public key again.",
    "可选的历史提示": "Optional history",
    "从事件或索引器发现候选账户": "Clues from events or indexers",
    "以当前链上授权核实，避免沿用旧钥": "Check authority before using an old key.",
    "密钥容器属于钱包": "The wallet protects private keys",
    "neo-pq-keystore 使用 Argon2id 从口令派生密钥，并以 AES-256-GCM 加密。钱包应按草案校验参数和认证标签。验签节点只需公钥。后量子种子不装入传统 NEP-2 载荷。":
        "neo-pq-keystore derives a key with Argon2id and encrypts with AES-256-GCM. Check the parameters and authentication tag. Nodes verify with public keys. Keep post-quantum seeds out of NEP-2 payloads.",
    "可选的独立开户凭据": "An optional key just for opening",
    "另选 neo-sa-origin/v1 时，从 (04, account, 0xffffffff) 派生 ML-DSA-65 开户钥，首笔切到日常钥。两者须 Active。第 9 页的固定代付模板不允许追加这些调用。":
        "Under neo-sa-origin/v1, derive the ML-DSA-65 opening key at (04, account, 0xffffffff) and rotate to the daily key in the first transaction. Both schemes must be Active. Page 9’s fixed template forbids these extra calls.",
    "开户见证使用 0/0，换钥摘要使用 1/0。确认执行成功、原地址、日常钥和 epoch=2 后再展示为已完成。开户钥没有永久后备控制权。":
        "Opening uses counters 0/0 and rotation uses 1/0. Confirm success, the original address, the daily key and epoch=2. The opening key retains no permanent fallback rights.",
    "重新绑定和守护人恢复的区别": "Reconnecting a device or recovering control?",
    "新设备能够签署当前权限时，只需重新绑定。若已经丢失所需密钥，应检查既有门限和守护人路径。知道地址、持有旧公钥或曾经完成开户都不能独立恢复控制权。":
        "Reconnect if the device can sign. Otherwise check the quorum or guardians. An address, an old key or a past opening alone cannot restore authority.",

    # Assurance
    "08    /    核对结果": "08    /    Checking the result",
    "现在付款，至少要几份后量子签名？": "How many post-quantum signatures?",
    "小林恢复为单钥模式，使用 Active 的 ML-DSA-65 密钥，付款需一份后量子签名。判断整体保护还要检查守护人，并另列会话和待处理变更。回看第 15 页的三人名单，结果又会不同。":
        "Lin now needs one Active ML-DSA-65 key to pay. Check her guardians too. List sessions and pending changes separately. Compare the family roster on page 15.",
    "协议 §2、§7、§9    /    REQ-SA-WALLET-004、REQ-SA-GATE-001":
        "Protocol §§2, 7, 9    /    REQ-SA-WALLET-004, REQ-SA-GATE-001",
    "同样是三选二，最少需要几份后量子签名？": "A two-of-three threshold can offer different guarantees",
    "三位成员的签名方案": "Schemes of the three members",
    "最少 PQ": "Min. PQ",
    "最少经典": "Min. classical",
    "可行的授权": "Possible approvals",
    "1 份": "1",
    "0 份": "0",
    "两份 04，或 04 与 01": "Two 04 keys, or 04 and 01",
    "两把经典钥即可满足门限": "Two classical keys suffice",
    "2 份": "2",
    "任两位，均使用 04": "Any pair, both using 04",
    "表中各方案均为 Active。设 V 为可验签成员集合，Q 为其中确认属于 Active PQ 的成员。若 |V| 小于 M，当前门限不可达。否则，任一可行组合中这类签名的最少数量为":
        "All schemes shown are Active. V is the set of eligible signers. Q is the Active PQ subset. If |V| < M, the quorum is unreachable. Otherwise the minimum Active PQ count is",
    "保留、过渡与未知方案不计入已确认的 Active PQ。保护标签还要求生效名单中其他成员总数小于 M，并对已配置的守护人做同样检查。单钥主授权必须是 Active PQ。":
        "Exclude reserved, retiring and unknown schemes. To claim protection, fewer than M members may fall outside Active PQ. Check guardians too. A single key must itself be Active PQ.",
    "发布前仍需哪些证据？": "Evidence to collect before deployment",
    "协议与实现逐项对照": "Compare the specification and the implementation",
    "核验跨语言向量、正式模型与实际执行路径。长度证明只区分前像宽度，不能单独证明整套原生实现或密码算法。":
        "Check cross-language vectors, models and actual execution. A proof of preimage lengths cannot establish correctness of the native code or cryptography.",
    "端到端演练": "Exercise the whole account lifecycle",
    "确认换钥后旧钥不能付款或登录，验证多节点回放、大型门限交易和备用设备恢复。":
        "Test old-key rejection, multi-node replay, large rosters and recovery without the original device.",
    "启用新算法前复核": "Review each new scheme before activation",
    "固定实现与构建产物，完成独立实现的已知答案测试、资源预算和外部审查，再通过协调升级启用。":
        "Pin the build, run known-answer tests with an independent implementation, measure costs and seek external review before coordinating activation.",
    "建议的账户状态展示": "A useful wallet summary",
    "“主授权至少需要一份 Active PQ 签名，守护人允许纯经典组合，委托清单未知。”这样用户可以直接看出剩余风险。不要把未知会话数量显示为零。":
        "“Payments require one Active PQ signature. Guardians can recover with classical keys alone. Session inventory unknown.” Showing an unknown count as zero would conceal a gap in the evidence.",

    # References
    "九份草案如何描述同一套账户系统": "Nine drafts describe one account system",
    "HF_Iara 同时引入签名注册表、SmartAccount 和 Paymaster。代付讨论 #262 对应 PR #263，尚无正式 NEP 编号。点击各行查看上游评审稿。当前参数以本地规范为准。":
        "HF_Iara activates all three services. Issue #262 and PR #263 have no NEP number yet. Links open upstream drafts. See the local profile for values.",
    "技术资料索引    /    protocol/neps/README.md    /    总讨论 #245":
        "Reference index    /    protocol/neps/README.md    /    Tracking issue #245",
    "算法表与验签": "Signature registry",
    "固定代理验证脚本": "Proxy verification script",
    "原生账户与治理": "Accounts and governance",
    "密钥派生": "Key derivation",
    "私钥加密容器": "Encrypted keystore",
    "NEP-6 钱包扩展": "NEP-6 wallet extension",
    "钱包运行时互操作": "Wallet interoperability",
    "硬件签名器传输": "Hardware signing",
    "Paymaster · Iara": "Paymaster · Iara",
    "复算与实现对照": "Check the data behind the examples",
    "仓库文件": "Repository file",
    "复核内容": "What to verify",
    "账户、签名域、治理与激活的规范性定义": "Identity, domains, governance and activation",
    "原生 ABI v1 的 {methods} 个方法和 {events} 个事件": "Native ABI v1 with {methods} methods and {events} events",
    "线序、脚本、签名域与门限开户黄金向量": "Wire formats, scripts, domains and threshold opening",
    "第 2、4、5 页与第 13 页的互操作样本": "Fixtures on pages 2, 4 and 5 and on page 13",
    "第 10 页的本地链回执及余额观测": "Local receipts and balances on page 10",
    "如何使用版本指纹": "Reading the profile digest",
    "指纹只承诺首发参数。按网络和高度查询 getProtocolInfo 与 getSchemeInfo。Paymaster 另有 14 条证明和 40 种变体检查，覆盖抽象结算规则，未证明原生实现等价。":
        "Check getProtocolInfo and getSchemeInfo for live status. Paymaster’s 14 proofs and 40 mutations cover abstract settlement. Implementation equivalence remains open.",
}
