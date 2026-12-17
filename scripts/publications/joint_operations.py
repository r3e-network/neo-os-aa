"""Generate the standalone operations guide for either language, offline."""

import argparse
import os
from pathlib import Path

from reportlab.lib.utils import ImageReader

if __package__:
    from . import joint_whitepaper as paper
else:
    import joint_whitepaper as paper


X, R, D, H, W = paper.X, paper.R, paper.D, paper.H, paper.W
NAVY, DEEP, TEAL, AQUA = paper.NAVY, paper.DEEP, paper.TEAL, paper.AQUA
INK, GREY, RULE, WHITE, MINT = paper.INK, paper.GREY, paper.RULE, paper.WHITE, paper.MINT
REG, BOLD, LAT = paper.REG, paper.BOLD, paper.LAT
PAGE_COUNT = 9
LANGUAGES = ("zh-CN", "en-US")


def check_case(report):
    """Keep the training figures tied to the four-node run before typesetting."""
    rows = report["observations"][:4]
    values = [(row["stage"], row["outcome"], int(row["sourceGas"]),
               int(row["budget"]), row["count"]) for row in rows]
    if values != [
        ("opening", "HALT", 100_000_000, 1_200_000_000, 1),
        ("insufficient-source", "Invalid", 100_000_000, 1_200_000_000, 1),
        ("retry", "HALT", 0, 600_000_000, 0),
        ("no-slots", "Invalid", 0, 600_000_000, 0),
    ] or len({r["planId"] for r in rows}) != 1:
        raise ValueError("Reconcile the operations example with the updated plan history.")
    receipts = {r["txid"]: r for r in report["receipts"]}
    for row in rows:
        receipt = receipts.get(row["txid"])
        if row["outcome"] == "Invalid":
            if receipt is not None:
                raise ValueError("A rejected request appears in a block.")
        elif (not receipt or receipt["vmState"] != "HALT"
              or len({o["node"] for o in receipt["observers"]}) != 4
              or (int(receipt["systemFee"]), int(receipt["networkFee"])) != (500_000_000, 100_000_000)):
            raise ValueError("Check the four-node receipts and fee breakdown.")
    debits = [int(r["payerGas"]) - int(s["payerGas"]) for r, s in zip(rows, rows[1:])]
    if debits != [0, 600_000_000, 0]:
        raise ValueError("The sponsor debit no longer matches the training case.")


def check_application(report):
    """Compare the two campaign plans and the invitation sequence with the local receipts."""
    rows = report["observations"]
    campaign = report["application"]
    public, listed = campaign["plans"]
    if (report["consensusNodes"] != 4 or campaign["perUser"] != 2
            or public["id"] == listed["id"] or len(rows) != 7
            or [r["planId"] for r in rows] != [public["id"]] + [listed["id"]] * 6):
        raise ValueError("Check the public and invitation plans before publishing the guide.")
    terms = bytes.fromhex(listed["terms"])
    if (terms[0] != 0x83 or int.from_bytes(terms[9:17], "little") != 600_000_000
            or int.from_bytes(terms[17:25], "little") != 1_800_000_000
            or int.from_bytes(terms[25:29], "little") != 3 or int.from_bytes(terms[55:59], "little") != 2
            or terms[59:] != b"\x05claim\x02\x07\x01" + b"".join(sorted(
                bytes.fromhex(address[2:])[::-1] for address in campaign["users"][:2]))):
        raise ValueError("The published campaign limits or invited addresses have changed.")
    expected = [
        ("false-return", 0, "Invalid"), ("unlisted-signer", 2, "Invalid"),
        ("wrong-campaign", 0, "Invalid"), ("first-use", 0, "HALT"),
        ("second-use", 0, "HALT"), ("limit-reached", 0, "Invalid"), ("other-signer", 1, "HALT")]
    if [(r["stage"], r["signer"], r["outcome"]) for r in rows] != expected:
        raise ValueError("The campaign results no longer match the guide.")
    receipts = {r["txid"]: r for r in report["receipts"]}
    claims = [0, 0, 0]
    for i, row in enumerate(rows):
        fee = 0
        if row["outcome"] == "HALT":
            receipt = receipts[row["txid"]]
            fee = int(receipt["systemFee"]) + int(receipt["networkFee"])
            if (fee != 600_000_000 or receipt["vmState"] != "HALT"
                    or len({o["node"] for o in receipt["observers"]}) != 4):
                raise ValueError("Check the fee or validator receipt for the sponsored claim.")
            claims[row["signer"]] += 1
        elif row["txid"] in receipts:
            raise ValueError("A declined claim appeared in a block.")
        # The sponsor pays separately for replacement between the first two observations.
        left = 3 - sum(claims)
        if (row["claims"] != claims or row["count"] != left or int(row["budget"]) != left * 600_000_000
                or (i > 1 and int(rows[i - 1]["payerGas"]) - int(row["payerGas"]) != fee)):
            raise ValueError("Campaign fees, claim counts or remaining budget do not reconcile.")



class Guide(paper.Paper):
    def __init__(self, font_dir, language):
        super().__init__(font_dir, language)
        self.output = paper.ROOT / f"docs/Neo-SmartAccount-PQ-Operations-{language}.pdf"
        self.subtitle = self.t("运营指南", "Operations Guide")
        self.c.setSubject(self.subtitle)

    def t(self, zh, en):
        return en if self.english else zh

    def start(self, section, title, intro):
        return self.begin(self.subtitle + "    /    " + section, title, intro, "")

    def steps(self, y, entries, gap=16):
        """Keep each question and its answer together along a continuous guide line."""
        size = self.t(12.0, 10.8 if self.page == 4 else 11.6)
        for i, (title, answer) in enumerate(entries, 1):
            self.dot(X + 11, y + 8, 10, TEAL)
            self.text(X + 11, y + 3, str(i), 9.6, WHITE, LAT, "center")
            self.text(X + 35, y, title, 12.5, NAVY, BOLD, limit=D - 35)
            edge = self.para(y + 24, answer, X + 35, D - 36, size, INK, size + 7.5)
            if i < len(entries):
                self.line(X + 11, y + 21, X + 11, edge + gap - 4, RULE, 1)
            y = edge + gap
        return y - gap

    def close(self, y, label, text):
        height = 48 + 18 * len(self.lines(text, D - 34, 11, REG))
        top = 764 - height
        if max(y, self.ink_bottom) > top - 7:
            raise ValueError(f"Page {self.page} content ends at {max(y, self.ink_bottom):.1f}, note at {top}.")
        self.rect(X, top, D, height, MINT, 5)
        self.text(X + 17, top + 13, label, 11.2, TEAL, BOLD, limit=D - 34)
        self.para(top + 35, text, X + 17, D - 34, 11, INK, 18)
        self.line(X, 784, R, 784)
        self.text(X, 796, self.t("提案与历史本地演练    /    公开网络须另行核验",
                                  "Proposal and local trial    /    Verify availability on the target network"),
                  9.1, GREY)
        self.text(R, 795, f"{self.page:02d}   /   {PAGE_COUNT:02d}", 10, TEAL, LAT, "right")
        self.c.showPage()

    def feature(self, y, label, statement):
        lines = self.lines(statement, D - 36, 12, REG)
        h = 48 + len(lines) * 19.5
        self.rect(X, y, D, h, DEEP, 5)
        self.text(X + 18, y + 14, label, 10.6, AQUA, BOLD, limit=D - 36)
        self.para(y + 35, statement, X + 18, D - 36, 12, WHITE, 19.5)
        return y + h

    def cover(self):
        self.page = 1
        self.c.bookmarkPage("p1")
        self.c.addOutlineEntry("01   " + self.subtitle, "p1")
        self.rect(-1, -1, W + 2, H + 2, "#021A29")
        self.c.drawImage(ImageReader(str(paper.ART)), 0, 0, W, W)
        self.rect(X, 47, 20, 3, AQUA)
        self.text(X + 31, 43, self.t("运营与客户支持", "Operations and customer support"), 10.2, WHITE, BOLD)
        self.text(R, 43, self.t("协议提案与历史本地演练    /    中文版", "Proposal and local trial    /    English"),
                  10.2, AQUA, BOLD, "right")
        self.text(W / 2, 103, self.book_title, 24.5 if self.english else 35.5, WHITE, BOLD, "center", D)
        self.text(W / 2, 169, self.subtitle, 22, AQUA, BOLD, "center", D)
        self.c.showPage()

    def questions(self):
        t = self.t
        y = self.start(t("咨询", "Enquiries"),
                       t("用户关心的三个问题", "Three questions users ask"),
                       t("先确认用户所在的网络和钱包支持哪些功能。本指南依据协议提案和本地四节点演练编写，不能据此承诺公开网络已经开放。",
                         "First check the user’s network and wallet. This guide covers proposals and a local four-node trial. Public network availability needs separate confirmation."))
        y = self.steps(y + 6, [
            (t("“后量子”对我有什么用？", "What does post-quantum mean for me?"),
             t("钱包用数字签名证明您同意了一笔操作。新账户可以使用 ML-DSA-65 这样的签名方式，设计目标是抵御量子计算攻击。您的资产仍在原来的网络上。",
               "Your wallet signs a transaction to show you approve it. A new account can use a signature method designed to resist quantum attacks, such as ML-DSA-65. Your assets stay on the same network.")),
            (t("我现在的地址会自动升级吗？", "Will my current address upgrade automatically?"),
             t("传统地址还能照常使用。如果您想把里面的资产交给新账户管理，要先开户，再从旧地址转账。转多少由您决定。",
               "Your traditional address keeps its current rules. To move funds under the new account’s control, open a new address and approve a transfer from the old one. You choose how much to move.")),
            (t("以后换钥，还要通知每个付款人吗？", "Will people need another address when I change keys?"),
             t("第一次转过去后，请把新收款地址告诉付款人。以后在这个智能账户（SmartAccount）里换密钥或签名算法，收款地址都不变，余额也还在。",
               "Give payers the new address after the move. Later changes to the signing key or algorithm within that SmartAccount keep the same receiving address and balance.")),
        ], gap=t(35, 29))
        y = self.title(y + 26, t("按用户的问题查找", "Find the right page"))
        topics = [
            t("首次迁入", "Moving funds"), t("费用由谁承担", "Who pays"),
            t("已有地址参加活动", "Sponsored claims"), t("余额不足后重试", "Retrying a transfer"),
            t("查询交易结果", "Checking a transaction"), t("遗失设备", "A lost device"),
            t("上线核验与资料", "Launch and sources"),
        ]
        for i, topic in enumerate(topics):
            col, row = i % 2, i // 2
            x, top = X + col * (D / 2 + 9), y + 33 * row
            self.line(x, top, x + D / 2 - 9, top)
            self.text(x + 2, top + 9, f"{i + 3:02d}", 11.3, TEAL, LAT)
            self.text(x + 36, top + 9, topic, 11.1, INK, BOLD, limit=D / 2 - 48)
            self.c.linkRect("", f"p{i + 3}", (x, H - top - 32, x + D / 2 - 9, H - top), thickness=0)
        self.close(y + 132, t("接听咨询时先问", "Start with one question"),
                   t("“您想用现在的地址参加活动、把资产转到新账户，还是给已有账户换钥？”",
                     "“Are you joining a campaign with your current address, moving funds or changing a key?”"))

    def move(self):
        t = self.t
        y = self.start(t("迁入", "Migration"), t("小林第一次迁入资产", "Lin moves funds for the first time"),
                       t("小林希望把传统地址中的 1 GAS 全部迁入新账户。客服先帮她分清两个地址，然后分别核对开户、转出和费用。",
                         "Lin wants to move the full 1 GAS in her traditional address. Help her distinguish the two addresses, then check the opening, transfer and fees separately."))
        y = self.flow(y, [
            (t("传统地址", "Old address"), t("授权转出", "Approves the transfer")),
            (t("迁入 1 GAS", "Move 1 GAS"), t("核对资产和金额", "Check asset and amount")),
            (t("新收款地址", "New address"), t("确认开户和到账", "Check opening and credit")),
        ])
        y = self.title(y + 28, t("请小林逐项确认", "Walk Lin through the move"))
        y = self.steps(y + 4, [
            (t("保存新账户的身份信息", "Save the new account details"),
             t("记录网络、账户标识和收款地址。按钱包指引，另行离线备份能用于签名的恢复材料。仅知道地址无法授权付款。",
               "Record the network, account ID and receiving address. Separately back up the signing keys or their recovery material offline, following wallet guidance. An address alone cannot approve a payment.")),
            (t("核对收款地址和开户权限", "Check the new address and its signer"),
             t("请她在自己的可信设备上核对完整地址，由新账户密钥授权开户。即使新地址已有余额，也要另外确认开户登记已经完成。",
               "Have Lin check the full address on her trusted device and approve opening with the new key. A balance at the address alone does not prove registration.")),
            (t("确认谁出钱、谁签名", "Identify the payer and the sender"),
             t("转出地址另行授权迁入。若要转走全部 1 GAS，先查清另一方是否承担费用。小林不能把同一份余额同时用于转账和付费。",
               "The old address must approve the transfer. To move all 1 GAS, Lin needs fees covered separately. She cannot use the same balance for both the transfer and the fees.")),
            (t("按链上结果更新收款资料", "Confirm before sharing the new address"),
             t("核对开户记录、转账记录和新地址余额。确认无误后，提醒常给她转账的人更新收款地址。以后转到旧地址的钱仍会留在那里。",
               "Check registration, the transfer record and the new balance. Then update saved payment details. Later payments sent to the old address stay there.")),
        ], gap=t(29, 25))
        self.close(y, t("以后只换钥时", "When Lin later changes keys"),
                   t("请她核对当前权限，完成换钥后再次确认新钥可用、收款地址与备份相符。无需再转一次资产。",
                     "Verify the current signing rights. After the change, check that the new key works and the receiving address matches the backup. No further transfer is needed."))

    def fees(self):
        t = self.t
        y = self.start(t("费用", "Fees"), t("这笔交易的费用由谁承担？", "Who pays for this transaction?"),
                       t("小林转出的 1 GAS 和交易费用分开计算。判断是否收费，先看谁付费，再查交易是否已记录在区块中（已入块）。执行失败时，记录会显示 FAULT。",
                         "The 1 GAS Lin moves is separate from the fees. Check who pays and whether a block includes the transaction. FAULT means execution failed."))
        y = self.table(y, [109, 193], [
            [t("付款方式", "Payment route"), t("谁来授权费用", "Who authorizes fees"), t("执行失败时", "If execution fails")],
            [t("自己支付", "Self-payment"),
             t("用户从有足额 GAS 的地址付费。", "The user pays from an address with enough GAS."),
             t("若交易入块后执行失败，费用仍由该地址承担。", "The payer still pays if the transaction enters a block and fails.")],
            [t("逐笔签名代付", "Sponsor signs per transaction"),
             t("普通 v1 代付中，代付方每笔都签名。付款权限可限于费用。", "An ordinary v1 sponsor signs each transaction. Its authority can be limited to fees."),
             t("若已入块并显示 FAULT，代付方仍承担费用。", "An included transaction marked FAULT still costs the sponsor the fees.")],
            [t("条件代付 Paymaster", "Conditional plan (Paymaster)"),
             t("Iara 启用后，赞助人可为指定应用、开户或迁入批准计划。", "With Iara, a plan can cover an app action, opening or migration."),
             t("任一约定操作失败，交易不入块，不扣费也不占次数。", "If a required action fails, the transaction stays out of the chain. No fee or slot is used.")],
        ], size=t(11.6, 10.9), pad=t(16, 12))
        y = self.title(y + 29, t("签名前要读给用户听的三项信息", "Read back three details before signing"))
        y = self.steps(y + 3, [
            (t("本次操作", "Requested action"),
             t("核对应用和活动编号。如有转账，核对资产、双方地址和数量。代付只承担手续费。",
               "Check the app and campaign ID. For transfers, confirm the asset, sender, recipient and amount. The plan covers fees only.")),
            (t("本次费用", "This transaction’s fees"),
             t("逐项确认系统费、网络费、二者合计和付款地址。报价不会预留名额或冻结资金。",
               "Read out the system fee, network fee, total and payer. A quote reserves neither a slot nor funds.")),
            (t("付款方式变化", "Any change of payer"),
             t("计划不可用时，先说明原因。改换付款方式前，重新报价并征得用户同意。",
               "If the plan is unavailable, pause. Quote again and get explicit consent before switching to self-payment or a per-transaction sponsor.")),
        ], gap=t(19, 12))
        self.close(y, t("客服答复示例", "Suggested wording"),
                   t("“我先帮您查一下。普通代付的交易一旦入块，即使转账失败，代付方也要付费。”",
                     "“Let me check which payment route you used. An ordinary sponsored transaction can still incur fees if it was included and then failed.”"))

    def plan(self):
        t = self.t
        y = self.start(t("活动代付", "Campaigns"),
                       t("用已有地址参加活动，谁能免付手续费？", "Who qualifies for a sponsored claim?"),
                       t("启用 Paymaster 后，每个赞助账户可批准一份有效计划，随时可申请替换或撤销。用户用已有地址签名，无需另开户或预存 GAS。",
                         "With Paymaster, each sponsoring SmartAccount can approve, replace or revoke one active plan. Users sign with an existing address. They need no new account or GAS deposit."))
        y = self.feature(y, t("四节点历史本地演练    /    名单计划", "Earlier four-node trial    /    Invitation list"),
                         t("只邀请 A 和 B。预算 18 GAS，单笔上限 6 GAS，共 3 笔。每个地址最多 2 次。赞助人无需逐笔签名。",
                           "A and B are invited. The sponsor signs once for three claims with an 18 GAS budget, a 6 GAS per-transaction cap and two uses per address."))
        y = self.title(y + 20, t("为什么 A 用不了最后一次，B 却可以？", "Why can B still claim after A is turned down?"))
        y = self.table(y, [125, 163, 98], [
            [t("申请顺序", "Request"), t("结果", "Outcome"), t("剩余预算", "Budget left"), t("剩余笔数", "Uses left")],
            [t("A 首次领取", "A’s first claim"), t("成功，扣 6 GAS", "Paid 6 GAS"), "12 GAS", "2"],
            [t("A 第二次领取", "A’s second claim"), t("成功，扣 6 GAS", "Paid 6 GAS"), "6 GAS", "1"],
            [t("A 第三次领取", "A’s third claim"), t("已达地址上限，不扣费", "Limit reached, no fee"), "6 GAS", "1"],
            [t("B 首次领取", "B’s first claim"), t("成功，扣 6 GAS", "Paid 6 GAS"), "0 GAS", "0"],
        ], size=11.1, pad=12)
        y = self.title(y + 19, t("活动上线前，和技术团队核对两件事", "Check the action and budget before launch"))
        y = self.steps(y, [
            (t("核准本次活动的操作", "Approve the exact action"),
             t("指定合约版本、领取操作和活动编号。合约升级后须重新批准。若执行时转调其他合约或加载脚本，计划拒付，费用和次数都不扣。",
               "Approve the contract version, action and campaign ID. Any upgrade needs approval. If the app tries to call another contract or load a script, the plan rejects the claim.")),
            (t("检查活动期限与赞助人余额", "Verify the list, dates and available funds"),
             t("计划确认后，从后续区块起按期限受理。预算不会冻结 GAS。名单外地址、活动编号不符或领取失败，均不扣费、不占次数。",
               "Check dates and funds after confirmation. The budget locks no GAS. Unlisted users, wrong campaign IDs and failed claims cost no fee or slot.")),
        ], gap=12)
        self.close(y, t("客服答复示例", "What to tell A"),
                   t("“您的地址已成功领取两次。剩下的一笔留给仍符合条件的地址。刚才这次申请没有扣费。”",
                     "“Your address has two successful claims. The remaining place is for an eligible address. There was no charge for your last attempt.”"))


    def retry(self):
        t = self.t
        y = self.start(t("案例", "Case study"), t("只有 1 GAS，却申请转出 2 GAS", "Lin has 1 GAS but asks to move 2 GAS"),
                       t("另一项四节点演练为 ML-DSA-65 单钥开户安排了 18 GAS 和 2 个开户名额，可选迁入 1 至 2 GAS（NEP-17 代币）。小林之前已有一人开户，用去 6 GAS。",
                         "A separate trial allowed two openings with one ML-DSA-65 key each and an optional NEP-17 transfer of 1 to 2 GAS. One opening used 6 GAS of the 18 GAS budget."))
        y = self.flow(y, [
            (t("申请转 2 GAS", "Request 2 GAS"), t("来源余额不足", "Insufficient funds")),
            (t("未入块", "Rejected"), t("不扣费，不开户", "No charge or opening")),
            (t("改签 1 GAS", "Sign again for 1 GAS"), t("开户和迁入均成功", "Opened and credited")),
        ])
        y = self.title(y + 27, t("核对三次读数", "Compare the three readings"))
        y = self.table(y, [181, 104, 108], [
            [t("核对项", "Record"), t("申请前", "Before"), t("拒绝后", "Rejected"), t("重签成功后", "After retry")],
            [t("转出地址余额", "Old address balance"), "1 GAS", "1 GAS", "0 GAS"],
            [t("新账户登记", "New registration"), t("未登记", "Absent"), t("未登记", "Absent"), t("已登记", "Confirmed")],
            [t("本次赞助累计费用", "Fees paid for Lin"), "0 GAS", "0 GAS", "6 GAS"],
            [t("剩余预算", "Budget left"), "12 GAS", "12 GAS", "6 GAS"],
            [t("剩余名额", "Slots left"), "1", "1", "0"],
        ], size=11.1, pad=t(14, 12))
        y = self.title(y + 27, t("如何重新授权", "How to sign again"))
        y = self.para(y, t("先确认原申请未入块。重新读取余额、名额和报价，把金额改为 1 GAS。由新账户和转出地址分别重新授权。赞助人沿用原计划，无需补签。",
                            "Check that the first request stayed out of the chain. Refresh the balance, slots and quote. Change the transfer to 1 GAS and obtain new approvals from both the new account and the old address. The sponsor’s existing plan still applies."),
                      size=11.4, leading=18.7)
        y = self.para(y + 12, t("成功后，新地址收到 1 GAS。赞助人支付 5 GAS 系统费和 1 GAS 网络费。这是本次演练的实际费用，其他交易需要重新报价。",
                                 "The new address receives 1 GAS. The sponsor pays a 5 GAS system fee and a 1 GAS network fee. These amounts apply to this trial only. Get a fresh quote for each request."),
                      size=11.4, leading=18.7)
        self.close(y, t("还有 6 GAS 预算，为什么下一笔被拒？", "Why was the next request refused with 6 GAS left?"),
                   t("两个开户名额都已用完。若活动要求必须转入资产，请选择强制迁入，并按需指定转出地址。",
                     "Both slots are gone. If the campaign requires a transfer, choose mandatory migration and specify a source address if needed."))

    def support(self):
        t = self.t
        y = self.start(t("客服", "Support"), t("用户说“没到账”，先查哪一步？", "When a transfer appears to be missing"),
                       t("“您用的是哪个网络？费用是谁付的？方便提供交易编号（哈希）吗？如果找不到编号，告诉我提交时间和当时的提示就好。请先去掉个人信息。”",
                         "“Which network did you use? Who paid the fee? Do you have a transaction hash or reference number? If not, when did you try and what message appeared? Please remove personal details.”"))
        y = self.table(y, [119, 169], [
            [t("用户看到的情况", "What the user sees"), t("客服先核对", "Check first"), t("下一步", "What to do next")],
            [t("暂时查不到交易", "No transaction found"),
             t("核对网络与哈希。区分尚未提交、等待确认和明确拒绝。",
               "Check the network and hash. Is it unsent, pending or rejected?"),
             t("状态未明时先别重复签名。对照链上记录和钱包提交结果。", "Wait for a clear outcome before signing again. Compare the wallet’s submission record with the chain.")],
            [t("条件代付不可用", "Plan unavailable"),
             t("核对网络、计划、期限、名单、地址次数及可用预算。",
               "Check the network, plan, dates, list, address limit and funds."),
             t("说明是哪一项条件未满足。若另换付款方式，重新报价并征得同意。",
               "Explain the unmet condition. Switching routes requires a fresh quote and consent.")],
            [t("余额不足，被拒绝", "Insufficient funds"),
             t("分开检查转出地址的资产和付款地址的 GAS。", "Check the sender’s asset balance separately from the payer’s GAS."),
             t("确认未入块后，按用户选择调整金额或补足余额。金额变化须重签。",
               "After confirming rejection, let the user choose a smaller transfer or add funds. A new amount needs new signatures.")],
            [t("已入块，显示 FAULT", "Included with FAULT"),
             t("核对付款人和执行记录。普通代付可能已经扣费。", "Check who paid and read the execution record. Ordinary sponsorship can incur fees."),
             t("核实开户和转账均未生效。若为条件代付，交技术团队复核。",
               "Check rollback of opening and transfer. If labelled as conditional, send the public records to engineering for review.")],
            [t("成功但余额不符", "Success, wrong balance"),
             t("核对是否只申请开户，再查资产合约、收款地址和金额。",
               "Was it opening only? Check the asset contract, receiving address and amount."),
             t("核对转账记录及最新余额。如与钱包显示不符，记录区块高度及钱包版本后升级处理。",
               "Compare the transfer record and current balance. Escalate discrepancies with the block height and wallet version.")],
        ], size=11.25, pad=t(18, 14))
        y = self.para(y + 23, t("例如，若用户说“代付失败却被扣费”，先核实该笔是否为普通逐笔代付，以及是否已经入块。确认付款人后，再说明扣费依据。",
                                 "If someone says sponsorship failed but a fee was charged, check for ordinary per-transaction sponsorship and block inclusion. Confirm who paid before explaining the charge."),
                      size=11.4, leading=19)
        self.close(y, t("工单只保留必要信息", "Keep support tickets minimal"),
                   t("记录问题和处理结果。不要索取助记词、私钥、密码、备份文件或远程控制权限。",
                     "Record the problem, verified outcome and next action. Never ask for a recovery phrase, private key, wallet password, backup file or remote access."))

    def recovery(self):
        t = self.t
        y = self.start(t("恢复", "Recovery"), t("小林遗失了常用设备", "Lin has lost her usual device"),
                       t("先帮助小林找出仍然有效的签名方式。知道账户标识可以帮助定位账户。能否恢复控制权，取决于当前权限和丢失前做过的准备。",
                         "Find out which signing methods Lin can still use. Her account ID helps locate the account. Recovery depends on current permissions and what she set up before the loss."))
        y = self.feature(y, t("先这样问", "Ask Lin first"),
                         t("“您还有能签名的设备或备份吗？付款要几个人同意？设置过守护人吗？”",
                           "“Do you have a backup device or a local backup that can still sign? Does this account require several approvals? Did you set up guardians?”"))
        y = self.title(y + 30, t("按现有权限选择路径", "Follow the available recovery path"))
        y = self.steps(y + 4, [
            (t("还保有有效的签名权限", "A valid signer is still available"),
             t("请她在可信设备上自行恢复并核对同一收款地址，查询当前授权。多人账户需要满足现行人数要求。若要更换密钥，还要由新钥确认接管。",
               "Restore locally on a trusted device and check the address and signing rights. Shared accounts still need enough approvals. A new key must accept control.")),
            (t("无法正常签名，但预先设置过守护人", "Signing access is lost but guardians were set up"),
             t("由足够数量的守护人批准恢复，核对接管目标。记录最早可执行和最后有效的区块高度。等待期结束后，在有效期内完成恢复，再查询接管结果。",
               "Collect the required guardian approvals and verify the intended new controller. Record the first and last eligible blocks. After the delay, complete recovery within that window and verify the result.")),
            (t("没有可用备份，权限不足，也没有可用的守护人路径", "Neither an authorized signer nor a guardian route is available"),
             t("协助查找原有备份和共同管理人的联系方式。客服无权补设守护人，也不能凭身份证明重置链上权限。记录未解决状态，避免承诺找回。",
               "Help Lin identify existing backups and co-signers. Support cannot appoint guardians or reset on-chain rights with identity documents. Record the unresolved case without promising access.")),
        ], gap=t(33, 21))
        y = self.para(y + 18, t("若发现陌生的恢复请求，立即联系仍有权限的管理人，核对是否需要在执行前取消请求。",
                                "For an unfamiliar recovery request, promptly contact the current controllers to review cancellation before it takes effect."),
                      size=11.4, leading=19)
        self.close(y, t("恢复后的核验", "After recovery"),
                   t("核对地址、签名权限和余额，更新备份。等待期按区块高度计算，日期仅供参考。",
                     "Check the receiving address, current signing rights and balance. Refresh the offline backup. Recovery windows use block heights, so calendar times are estimates."))

    def launch(self):
        t = self.t
        y = self.start(t("上线", "Launch"), t("开放前，逐项核验并留存结果", "Checks before opening access"),
                       t("以下清单用于团队交接。每个负责人记录所测网络、钱包版本、核对时间和证据。基础账户与条件代付分别确认是否可以开放。",
                         "Each owner should record the network, wallet version, review date and evidence. Decide separately whether to offer accounts and conditional sponsorship."))
        y = self.table(y, [108], [
            [t("负责人", "Owner"), t("应当交付的证据", "Evidence to collect")],
            [t("网络接入", "Network"),
             t("核对 Iara 激活高度及前一区块已部署的账户服务。使用 Paymaster 须另查已确认的代付计划。",
               "Check Iara activation and the service in the prior block. Paymaster also needs a confirmed plan.")],
            [t("钱包与产品", "Wallet team"),
             t("演示新旧地址核对、备份、费用分项和转出授权。代付不可用时，确认不会自动改为自付。",
               "Show the two addresses, backup process, fee breakdown and source approval. Confirm that loss of sponsorship never silently switches the user to self-payment.")],
            [t("联合验收", "Integration"),
             t("提交三项演练记录。换钥后，旧钥交易和登录均应被拒。完成 5 人中 4 人签名与 10 人全签的压力测试。在备用设备上恢复并付款。",
               "Document three drills. Reject old-key payments and logins after rotation. Test 4-of-5 and 10-of-10 signing under load. Restore on a spare device and make a payment.")],
            [t("活动运营", "Sponsor team"),
             t("核对名单、合约版本、操作、期限、余额、预算和次数上限。复演超限、拒付、重试和撤销。",
               "Verify users, contract version, action, dates, balance, budget and limits. Test excess claims, denial, retry and revocation.")],
            [t("客户支持", "Support"),
             t("用第 7 至 8 页演练未确认、普通代付执行失败、条件代付被拒和设备遗失。明确需要升级处理的联系人。",
               "Rehearse pending transfers, ordinary execution failures, rejected plan requests and lost devices on pages 7 and 8. Assign an escalation contact.")],
        ], size=11.1, pad=t(17, 13))
        y = self.title(y + 23, t("核对依据", "Sources for review"))
        links = [
            (251, t("签名算法", "Signature schemes")), (252, t("账户服务", "Account service")),
            (254, t("钱包互操作", "Wallets")), (263, t("条件代付", "Paymaster")),
        ]
        for i, (number, subject) in enumerate(links):
            x = X + D * i / 4
            self.text(x, y, subject, 10.3, NAVY, BOLD, limit=D / 4 - 5)
            self.text(x, y + 17, f"PR #{number}", 10.2, TEAL, LAT)
            self.line(x, y + 31, x + 42, y + 31, TEAL)
            self.c.linkURL(f"https://github.com/neo-project/proposals/pull/{number}",
                           (x, H - y - 33, x + D / 4 - 5, H - y + 2), thickness=0)
        y = self.para(y + 44, t("编号指提案评审。应用代付以本地修订为准。两次演练的回执见 docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md。",
                                 "PRs identify reviews. App sponsorship uses the local revision. Both trials are documented in docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md."),
                      size=9.6, leading=15, color=GREY)
        self.close(y, t("未核实的功能先暂停开放", "Hold any feature that lacks evidence"),
                   t("四节点演练只覆盖本地测试环境。对外说明可用范围时，请注明已核实的网络、钱包和付款方式。",
                     "The trials cover local networks only. Public guidance should name the verified network, wallet and payment routes."))

    def build(self):
        check_case(paper.read("docs/engineering/NEO-EXPRESS-PAYMASTER.json"))
        check_application(paper.read("docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json"))
        self.cover()
        self.questions()
        self.move()
        self.fees()
        self.plan()
        self.retry()
        self.support()
        self.recovery()
        self.launch()
        self.c.save()
        return self.buffer.getvalue()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--language", choices=LANGUAGES, required=True)
    parser.add_argument("--font-dir", type=Path, default=Path(os.getenv("WINDIR", "C:/Windows")) / "Fonts")
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    guide = Guide(args.font_dir, args.language)
    data = guide.build()
    if args.check:
        if guide.output.read_bytes() != data:
            raise SystemExit(f"Rebuild {guide.output.name} with --language {args.language}.")
    else:
        guide.output.write_bytes(data)
    print(f"{guide.output.name} | {guide.page} pages | {len(data)} bytes")


if __name__ == "__main__":
    main()
