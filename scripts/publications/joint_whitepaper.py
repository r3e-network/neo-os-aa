"""Build one language edition of the account white paper with shared diagrams."""

import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import re
from decimal import Decimal

from reportlab.lib.colors import HexColor
from reportlab.lib.pagesizes import A4
from reportlab.lib.utils import ImageReader
from reportlab.pdfbase import pdfmetrics
from reportlab.pdfbase.ttfonts import TTFont
from reportlab.pdfgen.canvas import Canvas


ROOT = Path(__file__).resolve().parents[2]
OUTPUT = ROOT / "docs/Neo-SmartAccount-PQ-Whitepaper-zh-CN.pdf"
W, H = A4
X, R = 44, W - 44
D = R - X
NAVY, DEEP, BLUE = "#0A223B", "#102E4A", "#234968"
TEAL, AQUA, MINT = "#006D67", "#51E0C5", "#DEEFE9"
INK, GREY, RULE = "#18334A", "#445F71", "#C9D8D8"
WARM, PALE, WHITE, GOLD = "#FCFAF5", "#F0F3F0", "#FFFFFF", "#FFD491"
TITLE = "Neo N3 的后量子时代账户系统"
ART = ROOT / "scripts/templates/account-lattice.png"
REG, BOLD, MONO, LAT = "Chinese", "ChineseBold", "Fixed", "LatinBold"


def read(relative):
    return json.loads((ROOT / relative).read_text(encoding="utf8"))


def sha(b):
    return hashlib.sha256(b).digest()


def address(wire):
    body = b"\x35" + wire
    number = int.from_bytes(body + sha(sha(body))[:4], "big")
    encoded = ""
    while number:
        number, n = divmod(number, 58)
        encoded = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz"[n] + encoded
    return encoded


class Example:
    def __init__(self):
        self.f = read("tests/fixtures/sa-registered-key.json")
        self.v = read("protocol/vectors.json")
        self.profile = read("protocol/profile.json")
        self.abi = read("protocol/smartaccount-native.abi.json")
        self.account = self.f["accountId"]
        self.core = self.v["core"]["wireHex"]
        self.script = bytes.fromhex(
            "0c14" + self.account + "12c0150c067665726966790c14" + self.core + "41627d5b52"
        )
        self.wire = hashlib.new("ripemd160", sha(self.script)).digest()
        self.address = address(self.wire)
        self.sizes = []
        if (len(self.script) != self.v["fixtures"]["smartAccountProxyScriptBytes"]
                or self.wire.hex() != self.f["receivingAddress"]
                or self.account != self.f["keyHash"][:40]
                or sha(b"\x04" + bytes.fromhex(self.f["publicKey"])).hex() != self.f["keyHash"]
                or sha(b"\x01" + bytes.fromhex(self.f["newPublicKey"])).hex() != self.f["newKeyHash"]
                or self.v["profileDigest"] != self.abi["profileParameterDigest"]):
            raise ValueError("Account sample or profile digest does not match the protocol.")
        for name in ("opening", "payment", "rotation", "rotatedPayment"):
            raw = bytes.fromhex(self.f[name])
            if raw[26:46] != self.wire or raw[-61:] != b"\x3c" + self.script:
                raise ValueError(f"{name} does not use the shared account witness.")
            self.sizes.append(len(raw))
        if self.sizes != [5478, 3518, 3678, 270]:
            raise ValueError("Recheck the transaction-size analysis against the updated fixture.")


def measure(s, size, font):
    return pdfmetrics.stringWidth(s, font, size)


def wrap(text, width, size, font):
    """Wrap Chinese prose, retaining identifiers and trailing punctuation."""
    lines, current = [], ""
    for word in re.findall(r"[A-Za-z0-9_]+(?:[./-][A-Za-z0-9_]+)*|.", text):
        if measure(current + word, size, font) > width:
            if word in "，。；、！？）》】”":
                match = re.search(r"[A-Za-z0-9_]+$|.$", current)
                if match:
                    current, word = current[:match.start()], match[0] + word
            if current.endswith(("（", "“", "《")):
                current, word = current[:-1], current[-1] + word
            lines.append(current.rstrip())
            current = ""
        current = (current + word).lstrip()
    if current:
        lines.append(current.rstrip())
    return lines


def application_trial():
    """Reconcile plan bytes, actor counters, charges and rejection rows for page 9."""
    report = read("docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json")
    app = report["application"]
    public, invited = app["plans"]
    users = [bytes.fromhex(user[2:])[::-1] for user in app["users"]]
    public_terms, terms = (bytes.fromhex(p["terms"]) for p in (public, invited))
    if (report["consensusNodes"] != 4 or len(set(users)) != 3
            or (app["method"], app["id"], app["revision"], app["perUser"]) != ("claim", 1, 0, 2)
            or app["deployment"]["height"] != 11 or invited["id"] == public["id"]
            or terms[:1] != b"\x83" or terms[29:49] != bytes.fromhex(app["target"][2:])[::-1]
            or terms[49:68] != bytes.fromhex("01000000 0000 02000000 05 636c61696d 02 0701")
            or terms[68:] != b"".join(sorted(users[:2]))
            or public_terms != b"\x03" + terms[1:67] + b"\x00"
            or int.from_bytes(terms[9:17], "little") != 600_000_000
            or int.from_bytes(terms[17:25], "little") != 1_800_000_000
            or int.from_bytes(terms[25:29], "little") != 3):
        raise ValueError("Recheck the deployed method, fixed arguments and invitation list.")
    receipts = {r["txid"]: r for r in report["receipts"]}
    if sorted(r["height"] for r in receipts.values()) != [6, 15, 16, 17, 18, 19]:
        raise ValueError("Review the independent application run and management heights.")
    expected = [
        ("false-return", 0, "0700", None), ("unlisted-signer", 2, "0701", None),
        ("wrong-campaign", 0, "0702", None), ("first-use", 0, "0701", 17),
        ("second-use", 0, "0701", 18), ("limit-reached", 0, "0701", None),
        ("other-signer", 1, "0701", 19),
    ]
    counts = [0, 0, 0]
    rows = []
    for row, (stage, signer, data, height) in zip(report["observations"], expected, strict=True):
        plan = public if stage == "false-return" else invited
        receipt = receipts.get(row["txid"])
        if height:
            if (not receipt or receipt["height"] != height or receipt["vmState"] != "HALT"
                    or {o["node"] for o in receipt["observers"]} != {0, 1, 2, 3}
                    or any(len(set(o["signers"])) != 3 for o in receipt["observers"])
                    or int(receipt["systemFee"]) != 500_000_000 or int(receipt["networkFee"]) != 100_000_000):
                raise ValueError(f"Review the application receipt at height {height}.")
            counts[signer] += 1
        elif receipt:
            raise ValueError(f"Rejected action {stage} appears in a block.")
        left = 3 - sum(counts)
        if (row["stage"] != stage or row["signer"] != signer or row["data"] != data
                or row["outcome"] != ("HALT" if height else "Invalid")
                or row["planId"] != plan["id"] or row["claims"] != counts
                or row["count"] != left or int(row["budget"]) != left * 600_000_000):
            raise ValueError(f"Review the application quota at {stage}.")
        if plan is invited:
            base = int(report["observations"][1]["payerGas"])
            if base - int(row["payerGas"]) != sum(counts) * 600_000_000:
                raise ValueError(f"Review the sponsor's balance at {stage}.")
            if sum(counts):
                rows.append((f"{counts[0]} / {counts[1]}", f"{6 * left} GAS / {left}"))
    return rows


class Paper:
    def __init__(self, font_dir, language="zh-CN"):
        self.english = language == "en-US"
        self.output = OUTPUT
        self.book_title = TITLE
        self.catalog = {}
        # ReportLab shares one process-wide registry, including across consecutive editions.
        self.font_names = {}
        fonts = {MONO: "consola.ttf", LAT: "segoeuib.ttf"}
        if self.english:
            if __package__:
                from .joint_whitepaper_en import CATALOG, EN_TITLE
            else:
                from joint_whitepaper_en import CATALOG, EN_TITLE
            self.catalog = CATALOG
            self.output = OUTPUT.with_name("Neo-SmartAccount-PQ-Whitepaper-en-US.pdf")
            self.book_title = EN_TITLE
            self.font_names = {REG: "LatinRegular", BOLD: LAT}
            fonts["LatinRegular"] = "segoeui.ttf"
        else:
            fonts.update({REG: "msyh.ttc", BOLD: "msyhbd.ttc"})
        for name, file in fonts.items():
            pdfmetrics.registerFont(TTFont(name, str(font_dir / file)))
        self.data = Example()
        self.buffer = io.BytesIO()
        self.c = Canvas(self.buffer, pagesize=A4, pageCompression=1, invariant=1, lang=language)
        self.c.setTitle(self.book_title)
        self.c.setAuthor("Neo N3 SmartAccount")
        self.c.setSubject(self.localize("Neo N3 技术白皮书 · 从首次迁入到失钥恢复"))
        self.page = 0
        self.ink_bottom = 0

    def localize(self, source):
        if self.english and re.search(r"[\u3400-\u9fff、，。（）]", source):
            return self.catalog[source]
        return source

    def lines(self, source, width, size, font):
        if not self.english:
            return wrap(source, width, size, font)
        font = self.font_names.get(font, font)
        lines = []
        for word in self.localize(source).split():
            if lines and measure(lines[-1] + " " + word, size, font) <= width:
                lines[-1] += " " + word
            else:
                lines.append(word)
        return lines

    def text(self, x, y, s, size=10.8, color=INK, font=REG, align="left", limit=None):
        s = self.localize(s)
        font = self.font_names.get(font, font)
        width = measure(s, size, font)
        if align == "right":
            x -= width
        elif align == "center":
            x -= width / 2
        if x < 21 or x + width > W - 21 or (limit and width > limit + 0.1) or y + size > H - 18:
            raise ValueError(f"p{self.page} [{x:.1f},{y:.1f}] {width:.1f}/{limit} pt: {s}")
        missing = set(s) - {ch for ch in s if ord(ch) in pdfmetrics.getFont(font).face.charToGlyph}
        if missing:
            raise ValueError(f"Missing glyphs {missing!r} for {font}")
        self.c.setFillColor(HexColor(color))
        self.c.setFont(font, size)
        self.c.drawString(x, H - y - size * .83, s)
        self.ink_bottom = max(self.ink_bottom, y + size * 1.1)

    def rect(self, x, y, w, h, fill, r=0):
        self.c.setFillColor(HexColor(fill))
        self.c.roundRect(x, H - y - h, w, h, r, fill=1, stroke=0)

    def line(self, x, y, x2, y2, color=RULE, width=.65):
        self.c.setStrokeColor(HexColor(color))
        self.c.setLineWidth(width)
        self.c.line(x, H - y, x2, H - y2)

    def dot(self, x, y, r=3, fill=TEAL):
        self.c.setFillColor(HexColor(fill))
        self.c.circle(x, H - y, r, stroke=0, fill=1)

    def poly(self, points, color):
        path = self.c.beginPath()
        path.moveTo(points[0][0], H - points[0][1])
        for px, py in points[1:]:
            path.lineTo(px, H - py)
        path.close()
        self.c.setFillColor(HexColor(color))
        self.c.drawPath(path, fill=1, stroke=0)

    def para(self, y, text, x=X, width=D, size=11, color=INK, leading=19, font=REG):
        for row in self.lines(text, width, size, font):
            self.text(x, y, row, size, color, font, limit=width)
            y += leading
        return y

    def title(self, y, label):
        self.rect(X, y + 1, 3, 13, TEAL)
        self.text(X + 11, y, label, 13.8, NAVY, BOLD, limit=D - 11)
        return y + 26

    def code(self, y, lines, size=10.3):
        h = 20 + 18 * len(lines)
        self.rect(X, y, D, h, DEEP, 5)
        for i, s in enumerate(lines):
            self.text(X + 14, y + 13 + 18 * i, s, size, AQUA if i == 0 else WHITE, MONO, limit=D - 28)
        return y + h

    def table(self, y, columns, rows, size=10.2, pad=9, mono=()):
        """The last column occupies the remaining width. Rows grow to fit."""
        widths = [*columns, D - sum(columns)]
        for i, row in enumerate(rows):
            if len(row) != len(widths):
                raise ValueError(f"Wrong columns on page {self.page}: {row}")
            line_h = size + 5.5
            cells = []
            for j, value in enumerate(row):
                font = BOLD if not i else MONO if j in mono else BOLD if not j else REG
                fs = size - .45 if not i else size + .5 if font == MONO else size
                cells.append((font, fs, self.lines(value, widths[j] - 18, fs, font)))
            h = (max(len(c[2]) for c in cells) - 1) * line_h + size + 2 * pad
            self.rect(X, y, D, h, DEEP if not i else WHITE if i % 2 else PALE)
            x = X
            for j, (font, fs, lines) in enumerate(cells):
                off = (h - (len(lines) - 1) * line_h - fs) / 2
                for k, s in enumerate(lines):
                    self.text(x + 9, y + off + line_h * k, s, fs,
                              WHITE if not i else TEAL if not j else INK, font, limit=widths[j] - 18)
                x += widths[j]
            y += h
        self.line(X, y, R, y)
        return y

    def flow(self, y, labels):
        gap = 16
        w = (D - gap * (len(labels) - 1)) / len(labels)
        for i, (top, bottom) in enumerate(labels):
            x = X + i * (w + gap)
            last = i == len(labels) - 1
            if i:
                self.line(x - gap, y + 32, x - 3, y + 32, TEAL, 1)
                self.poly([(x - 7, y + 29), (x - 1, y + 32), (x - 7, y + 35)], TEAL)
            self.rect(x, y, w, 64, TEAL if last else DEEP, 5)
            self.text(x + w / 2, y + 13, top, 11, WHITE, BOLD, "center", w - 8)
            self.text(x + w / 2, y + 36, bottom, 9.1, WHITE if last else AQUA, REG, "center", w - 6)
        return y + 64

    def steps(self, y, entries, gap=13):
        for i, (title, text) in enumerate(entries):
            self.dot(X + 11, y + 8, 10, TEAL)
            self.text(X + 11, y + 3, str(i + 1), 9.6, WHITE, LAT, "center")
            self.text(X + 33, y + 1, title, 11.45, NAVY, BOLD, limit=D - 35)
            edge = self.para(y + 22, text, X + 33, D - 34, 10.5, INK, 17.8)
            if i + 1 < len(entries):
                self.line(X + 11, y + 21, X + 11, edge + gap - 4, RULE, 1)
            y = edge + gap
        return y - gap

    def begin(self, section, title, intro, ref):
        self.page += 1
        c = self.c
        c.bookmarkPage(f"p{self.page}")
        c.addOutlineEntry(f"{self.page:02d}   {self.localize(title)}", f"p{self.page}")
        self.rect(0, 0, W, H, WARM)
        self.ink_bottom = 0
        self.text(X, 31, self.book_title, 9, TEAL, BOLD)
        self.text(R, 31, section, 9, GREY, BOLD, "right")
        self.line(X, 52, R, 52)
        self.text(X, 74, title, 24, NAVY, BOLD, limit=D)
        self.ref = ref
        return self.para(115, intro, size=11.55, color=GREY, leading=20) + 17

    def finish(self, y, label, text):
        note = self.lines(text, D - 30, 10.4, REG)
        h = 47 + len(note) * 17
        top = 764 - h
        if y > top - 8 or self.ink_bottom > top - 7:
            raise ValueError(f"p{self.page} content to {max(y,self.ink_bottom):.1f}, note begins {top:.1f}")
        self.rect(X, top, D, h, MINT, 4)
        self.text(X + 15, top + 12, label, 10.8, TEAL, BOLD, limit=D - 30)
        self.para(top + 33, text, X + 15, D - 30, 10.4, INK, 17)
        self.line(X, 784, R, 784)
        self.text(X, 797, self.ref, 8.5, GREY, limit=D - 80)
        self.text(R, 796, f"{self.page:02d}   /   22", 9.5, TEAL, LAT, "right")
        self.c.showPage()

    def cover(self):
        self.page = 1
        self.c.bookmarkPage("p1")
        self.c.addOutlineEntry("01   " + self.book_title, "p1")
        self.rect(-1, -1, W + 2, H + 2, "#021A29")
        art = ImageReader(str(ART))
        width, height = art.getSize()
        if width != height:
            raise ValueError("The cover requires a square image.")
        self.c.drawImage(art, 0, 0, W, W)
        self.rect(X, 47, 20, 3, AQUA)
        self.text(X + 31, 43, "技术白皮书", 10.2, WHITE, BOLD)
        self.text(R, 43, "协议草案与本地验证    /    中文版", 10.2, AQUA, BOLD, "right")
        self.text(W / 2, 106, self.book_title, 24.5 if self.english else 35.5, WHITE, BOLD, "center", D)
        self.text(W / 2, 178, "资产迁入新地址后，将来换签名算法还要再搬一次吗？",
                  15.2, AQUA, REG, "center", D)
        self.c.showPage()

    def contents(self):
        y = self.begin("阅读指南", "不用再搬。换钥后，收款地址不变",
                       "小林想把传统地址里的 1 GAS 迁到支持后量子签名的新地址。第一次需要转账。此后在这个账户内换钥、改用多人签名或恢复权限，都保留原来的 60 字节验证脚本。",
                       "示例来源    tests/fixtures/sa-registered-key.json    /    非主网交易记录")
        self.rect(X, y, D, 100, DEEP, 6)
        self.text(X + 17, y + 15, "新收款地址示例", 10, AQUA, BOLD)
        self.text(X + 17, y + 37, self.data.address, 18.7, WHITE, MONO)
        self.text(X + 17, y + 73, "四笔互操作样本共用此地址。换钥后，付款人仍可以使用原来的收款码。", 10, WHITE)
        y = self.para(y + 117, "地址相同不保证授权强度相同。样本从 ML-DSA-65 换到经典 ECDSA，主授权便失去了抗量子属性。判断账户的保护范围，要逐项检查当前权限。")
        y = self.title(y + 14, "从迁入到恢复    /    点击跳转")
        rows = [(3, "选定地址", "旧地址转出，新地址如何确认收款和付款权限"),
                (6, "准备开户", "在哪个区块可以使用 ML-DSA-65"),
                (7, "分清代付方式", "逐笔签名与应用代付如何区分，谁能用几次"),
                (10, "核对迁入结果", "四个本地验证节点如何处理余额不足和竞争"),
                (11, "日常支付", "公钥留在链上，签名器每次确认哪些字段"),
                (13, "更换算法", "从四笔互操作样本核对地址与控制权"),
                (15, "共同管理", "怎样选择门限，怎样估算见证和存储成本"),
                (17, "授权订阅", "怎样分开限制手续费与代币支出"),
                (18, "遗失设备", "确认谁能恢复，如何在新设备上核验权限"),
                (22, "规范与证据", "查找提案、样本与可复算数据")]
        for n, topic, desc in rows:
            self.line(X, y, R, y)
            self.text(X + 2, y + 9, f"{n:02d}", 11.3, TEAL, LAT)
            self.text(X + 49, y + 9, topic, 10.8, NAVY, BOLD)
            self.text(X + 165, y + 9, desc, 10.45, INK)
            self.c.linkRect("", f"p{n}", (X, H-y-27, R, H-y), relative=0, thickness=0)
            y += 28
        self.finish(y, "如何阅读证据", "小林是讲解用的持有人。第 7 页是 v1 内存账本，第 9、10 页是 Iara 之前不同的四节点测试链。第 13 页用互操作样本核对字节。后续门限、委托和恢复属于规则推演。")

    def architecture(self):
        y = self.begin("01    /    选定地址", "从旧地址迁入，谁来授权？",
                       "小林用传统私钥授权旧地址转出，用后量子私钥证明能控制新地址。两份授权可放在一笔交易里。下图沿着新地址的见证，追踪节点如何核实签名。",
                       "协议 §3、§4.1、§4.6    /    草案 PR #251、#252、#259")
        y = self.flow(y, [("钱包", "组装交易与见证"), ("NeoVM", "执行代理脚本"),
                          ("SmartAccount", "解析当前权限"), ("CryptoLib", "按方案验签")])
        self.rect(X, y + 13, D, 100, PALE, 5)
        self.text(X + 15, y + 26, "交易签名者", 10, TEAL, BOLD)
        self.text(X + 15, y + 45, "Signers[k].Account", 10.2, NAVY, MONO)
        self.text(X + 15, y + 67, "代理脚本的哈希值", 10.2)
        self.line(X + 162, y + 29, X + 162, y + 94)
        self.text(X + 179, y + 26, "账户控制记录", 10, TEAL, BOLD)
        self.text(X + 179, y + 45, "0x51 + accountId", 10.2, NAVY, MONO)
        self.text(X + 179, y + 67, "当前模式、密钥、代际", 10.2)
        self.line(X + 334, y + 29, X + 334, y + 94)
        self.text(X + 350, y + 26, "共享公钥表", 10, TEAL, BOLD)
        self.text(X + 350, y + 45, "0x60 + keyHash", 10.2, NAVY, MONO)
        self.text(X + 350, y + 67, "算法编号与公钥", 10.2)
        y = self.title(y + 137, "一笔 Neo N3 交易里，节点怎样核对权限？")
        y = self.steps(y, [
            ("Verification  /  只读验证",
             "引擎依次执行 InvocationScript 和 VerificationScript。节点读取账户权限并检查签名。首次开户时，从见证取得初始公钥材料，重算账户标识。此阶段不写入登记表。"),
            ("Application  /  执行业务脚本",
             "入口先调用 bootstrapAccount，复验开户材料并写入状态。接着调用 NEP-17 的 transfer，来源为旧地址，目标为新地址。迁入完成后，日常转出直接使用新地址。"),
            ("日常支付时，资产合约检查当前授权",
             "Runtime.CheckWitness(proxy) 同时受交易作用域和当前快照约束。若执行中已完成换钥，先前通过的旧授权不能继续代替新权限。钱包最终还要核对执行结果。"),
        ])
        self.finish(y, "迁入后只用一个新账户", "SmartAccount 管理谁有权签名，CryptoLib 按指定算法验签。小林在同一账户页即可付款、换钥或设置恢复。传统单签与多签的规则不变，留在旧地址的资产仍归旧权限管理。")

    def script_layout(self):
        y = self.begin("01    /    选定地址", "60 字节验证脚本，逐字节读",
                       "下图按线序列出示例账户的全部 VerificationScript。每格一个字节，偏移从 0 起算。青色为开户时确定的账户标识，蓝色为固定原生合约哈希。",
                       "协议 §1.2、§4.1    /    REQ-SA-SA-001、REQ-SA-SA-002    /    草案 PR #259")
        self.rect(X, y, D, 133, DEEP, 5)
        cell = (D - 27) / 20
        for index, value in enumerate(self.data.script):
            row, col = divmod(index, 20)
            x, cy = X + 13 + col * cell, y + 12 + 38 * row
            fill = TEAL if 2 <= index <= 21 else "#2B638B" if 35 <= index <= 54 else "#223E56"
            self.text(x + cell / 2, cy, str(index).zfill(2), 7.8, "#C5DAE5", MONO, "center")
            self.rect(x + .6, cy + 11, cell - 1.2, 21, fill, 1.5)
            self.text(x + cell / 2, cy + 16, f"{value:02X}", 11, WHITE, MONO, "center")
        y = self.table(y + 148, [74, 55, 146], [
            ("十进制偏移", "长度", "字节或字段", "执行语义"),
            ("00 - 01", "2 B", "0C 14", "声明压入 20 字节"),
            ("02 - 21", "20 B", "accountId", "开户后固定的账户标识"),
            ("22 - 24", "3 B", "12 C0 15", "PUSH2、PACK、PUSH5（ReadOnly）"),
            ("25 - 26", "2 B", "0C 06", "声明压入 6 字节"),
            ("27 - 32", "6 B", "76 65 72 69 66 79", "方法名 verify 的 UTF-8 编码"),
            ("33 - 34", "2 B", "0C 14", "声明压入 20 字节"),
            ("35 - 54", "20 B", "core20", "SmartAccount 原生合约哈希"),
            ("55 - 59", "5 B", "41 62 7D 5B 52", "SYSCALL System.Contract.Call"),
        ], 9.45, 7.6, (2,))
        y = self.code(y + 16, [self.data.script[:30].hex(), self.data.script[30:].hex()], 10.55)
        y = self.para(y + 12, "上方连续十六进制每行 30 B。先把 proofBlob 压栈，再由脚本压入 accountId。PACK 产生 [accountId, proofBlob]，调用 SmartAccount.verify 后仅接受布尔真值。", size=10.2, leading=17)
        self.finish(y, "哪一段会随换钥改变？", "这 60 个字节全部保持原值。算法编号、公钥和当前名单保存在链上状态中。每次签名生成的证明由 InvocationScript 携带。")

    def identity(self):
        y = self.begin("01    /    选定地址", "从公钥算出收款地址",
                       "小林用 ML-DSA-65 开户。钱包用初始公钥及其算法推导 accountId，随后都用这个标识重建代理脚本。以下字节取自第 13 页的互操作样本。",
                       "协议 §1.1、§1.2    /    REQ-SA-IDENT-001 至 004    /    公钥方案 04")
        y = self.flow(y, [("公钥承诺", "keyHash · 32 B"), ("账户标识", "accountId · 20 B"),
                          ("验证脚本", "proxyScript · 60 B"), ("收款地址", "Base58Check")])
        y = self.title(y + 23, "第一步    给初始公钥加上算法编号")
        y = self.code(y, ["keyHash   = SHA256(04 || publicKey[1952])",
                          self.data.f["keyHash"], "accountId = " + self.data.account])
        y = self.para(y + 12, "取上述哈希的前 20 字节作为单钥账户标识，禁止全零。直接门限开户改用按成员承诺排序的名单推导标识，详见第 15 页。登记密钥本身不会取得控制权。", size=10.6)
        y = self.title(y + 16, "第二步    把标识写入第 4 页的固定模板")
        y = self.code(y, ["core20     = " + self.data.core,
                          "scriptHash = " + self.data.wire.hex(),
                          "address    = " + self.data.address])
        y = self.para(y + 12, "scriptHash 为 RIPEMD160(SHA256(proxyScript))。Neo N3 地址将版本字节 0x35 与线序哈希拼接，再做 Base58Check。只有展示为 0x 开头的合约哈希时才反序。", size=10.6)
        y = self.title(y + 16, "第三步    将控制权和地址分别保存")
        y = self.para(y, "账户记录指向完整的 32 字节 keyHash。新钥登记后，原有地址不会自动切换控制权。换钥交易成功执行时才更新指针。仅持有新公钥，无法反推出原 accountId。", size=10.6)
        self.finish(y, "钱包自检", "core20 来自固定的 38 字节原生合约派生脚本。核对显示值与线序值时要注意顺序。导入已换钥账户时，用原标识重算地址，并实查当前授权。")

    def activation(self):
        y = self.begin("01    /    选定地址", "什么时候可以发出第一笔交易？",
                       "有了收款码，小林还要确认能否开户。钱包先核实目标网络是否部署账户服务，再按候选区块高度查询签名算法状态。仅凭本地算法列表无法判断。",
                       "协议 §2、§7    /    REQ-SA-SCHEME-002、005    /    REQ-SA-ACT-001")
        y = self.code(y, ["H = HF_Iara",
                          "H + 1  open / setFeePlan       H + 2  use confirmed plan"])
        y = self.para(y + 12, "Iara 在高度 H 同时引入算法表、SmartAccount 和 Paymaster。验证还要检查父状态。若在 H 块首次部署，最早 H+1 开户或批准计划，H+2 使用已确认的计划。", size=10.6)
        y = self.flow(y + 11, [("H 前", "开户未启用"), ("H 当块", "示例中首次部署"),
                               ("H + 1", "父状态已有服务")])
        y = self.title(y + 20, "首发算法表    公钥与签名均以字节计")
        rows = [("编号", "签名方案", "公钥", "签名", "首发状态")]
        for item, name in zip(self.data.profile["scheme"], ("secp256r1", "secp256k1", "UOV-Is-pkc", "ML-DSA-65", "FN-DSA-512", "Falcon-padded-512", "SLH-DSA-SHA2-128s", "SQIsign-I-p324-3", "Falcon-padded-1024"), strict=True):
            lengths = [f"{item[k]:,}" if item[k] is not None else "未分配" for k in ("keyBytes", "signatureBytes")]
            status = "可用" if item["launchStatus"] == "Active" else "永久保留" if item["id"] == 5 else "保留"
            rows.append((f'{item["id"]:02d}', name, *lengths, status))
        y = self.table(y, [57, 165, 81, 82], rows, 9.7, 4.6)
        y = self.para(y + 13, "引入前单查返回 Null，列表省略。引入后未启用为 0，可用为 1（Active）。过渡期为 2（Retiring），现有凭据仍可验签，须及时迁移，禁止新增使用。各阶段包含起始块。停用后回到 0，保留描述，历史回放按当时高度处理。", size=10.35, leading=17)
        self.finish(y, "边界情况", "若从创世部署，核对首个交易块的父状态。未配置 HF_Iara 时不启用服务。新开户首选 09 Falcon-padded-1024，小林使用的 04 也可登记。")

    def proofs(self):
        y = self.begin("03    /    日常支付", "迁入完成，付款还要带上公钥吗？",
                       "小林直接从新地址支付，单钥证明只带标签和签名。节点从登记表读取算法与公钥。以 ML-DSA-65 为例，公钥占 1,952 字节，签名占 3,309 字节。",
                       "协议 §3、§4.2    /    REQ-SA-NATIVE-002、REQ-SA-SA-003    /    字节为十进制 B")
        for i, (name, prefix, proof, total) in enumerate([
                ("首次开户", "01  |  04  |  publicKey  |  rawSig", "5,263", "5,330 B"),
                ("已开户支付", "00  |  rawSig", "3,310", "3,377 B")]):
            self.text(X, y, name, 11.5, NAVY, BOLD)
            self.text(X + 93, y, prefix, 10.85, TEAL, MONO)
            width = 397 if not i else 397 * 3377 / 5330
            if not i:
                self.rect(X, y + 24, width * 1953 / 5330, 17, TEAL)
            common = 397 * 3377 / 5330
            self.rect(X + width - common, y + 24, common, 17, BLUE)
            self.text(R, y + 22, total, 13.2, NAVY, LAT, "right")
            detail = self.localize("证明 {proof} B    /    最小推入前缀 3 B    /    完整见证另加 64 B")
            self.text(X, y + 51, detail.format(proof=proof), 9.6, GREY)
            y += 77
        y = self.para(y, "两笔见证相差 1,953 B，正好是一个算法字节加一份公钥。完整见证还包括调用脚本长度 3 B、验证脚本长度 1 B 与脚本 60 B。估算网络费还要计入签名者、属性和业务脚本。", size=10.5, leading=18)
        y = self.title(y + 16, "五种账户证明共用同一入口，费用见证见第 9 页")
        y = self.table(y, [64, 102], [
            ("标签", "用途", "标签之后的字段（按顺序）"),
            ("0x00", "单钥支付", "rawSig"),
            ("0x01", "单钥开户", "schemeId、publicKey、rawSig"),
            ("0x02", "门限支付", "LE16(signerMask)、按置位索引升序排列的 M 份签名"),
            ("0x03", "会话支付", "sessionKeyHash32、rawSig"),
            ("0x04", "门限开户", "M、N、全部 N 份带编号公钥、LE16 位图、M 份签名"),
        ], 9.85, 8.3, (0,))
        y = self.para(y + 14, "InvocationScript 恰好推入一次 proofBlob。证明最多 255 B 用 0C 和单字节长度，256 至 65,535 B 用 0D 和 LE16，更长用 0E 和 LE32。单钥两例分别为 5,266 B、3,313 B。", size=10.4, leading=17)
        self.finish(y, "看清两个编号", "最前面的 01 表示单钥开户，紧随的 04 才是 ML-DSA-65。若第一个字节就是 04，它表示直接门限开户。钱包需要按字段位置解释编号。")

    def domains(self):
        y = self.begin("03    /    日常支付", "签名究竟承诺了哪些字节？",
                       "小林确认金额、收款人和两项费用，钱包把交易哈希写进 DsaTx。交易、管理、恢复和消息各有签名域。完整前像经一次 SHA-256 得到送入签名方案的 32 字节摘要。",
                       "协议 §4.3    /    protocol/vectors.json · signingDomains.DsaTx    /    本页使用独立黄金向量")
        y = self.title(y, "DsaTx 的 101 字节前像")
        cells = [("域标签", "8", 62), ("版本", "1", 43), ("网络", "4", 49), ("核心", "20", 68),
                 ("账户", "20", 67), ("代际", "8", 54), ("名单", "8", 54), ("交易哈希", "32", D - 397)]
        x = X
        for i, (name, width, span) in enumerate(cells):
            self.rect(x, y, span - 1, 53, TEAL if 1 <= i <= 6 else DEEP)
            self.text(x + span/2, y+9, name, 9.8, WHITE, BOLD, "center")
            self.text(x + span/2, y+30, width+" B", 9.6, WHITE, MONO, "center")
            x += span
        y = self.para(y + 65, "图中按字段分段。各域的标签后均有 61 B 公共字段，依次为版本 01、LE32 网络魔数、线序 core20、线序 accountId20、BE64(epoch) 和 BE64(第二计数器)。", size=10.65)
        y = self.table(y + 14, [125, 111, 94], [
            ("域与前像", "UTF-8 标签", "第二计数器", "附加字段"),
            ("DsaTx 101 B", "NeoSA/Tx", "rosterGen", "线序交易哈希 32 B"),
            ("DsaAdmin 105 B", "NeoSA/Admin", "rosterGen", "动作 1 B 与载荷哈希 32 B"),
            ("DsaGuardian 108 B", "NeoSA/Guardian", "guardianGen", "动作 01 与恢复载荷哈希"),
            ("DsaMsg 134 B", "NeoSA/Msg", "rosterGen", "应用域哈希与载荷哈希"),
        ], 9.35, 8.5, (1, 2))
        y = self.title(y + 20, "用公开向量复算交易摘要")
        sample = self.data.v["signingDomains"]["DsaTx"]
        y = self.code(y, ["network = 860833102   epoch = 1   rosterGen = 0",
                          "account = " + self.data.v["fixtures"]["sampleAccountIdWireHex"],
                          "tx.Hash = 00 01 02 ... 1D 1E 1F   (32 B)",
                          sample["digestHex"]])
        y = self.para(y + 12, "最后一行是摘要。此处使用协议黄金向量，账户与第 4 页的交易样本不同。应用消息的 appDomain 为 1 至 256 字节，先哈希再拼接，payloadHash 固定为 32 字节。", size=10.5, leading=18)
        self.finish(y, "签名器应当显示原始意图", "硬件钱包应从结构化字段重建摘要，展示网络、账户、操作和目标，再请用户确认。链下登录须绑定挑战并实时查询授权状态，不能长期沿用已缓存公钥。")

    def rotation(self):
        y = self.begin("04    /    更换算法", "四笔互操作样本，地址逐字节相同",
                       "小林换算法后还要通知付款人吗？用第 4 页的脚本核对四份完整交易。样本从 ML-DSA-65 转向 secp256r1，独立于第 10 页本地链。图中长度包含整笔交易。",
                       "交易样本    tests/fixtures/sa-registered-key.json    /    协议 §5.1 · rotateCustody")
        for i, (label, kind) in enumerate([("开户", "04"), ("首次付款", "04"), ("换钥", "04"), ("换钥后付款", "01")]):
            self.text(X, y, label, 10.8, NAVY, BOLD)
            self.text(X + 81, y + 1, "ID " + kind, 10.2, GREY, MONO)
            n = self.data.sizes[i]
            self.rect(X + 134, y + 1, 286, 11, PALE)
            self.rect(X + 134, y + 1, 286 * n / max(self.data.sizes), 11, TEAL if i < 3 else BLUE)
            self.text(R, y - 1, f"{n:,} B", 11.8, NAVY, LAT, "right")
            y += 30
        y = self.para(y + 2, "图中 ID 指见证的算法编号。换钥由原权限批准，新钥另签接管摘要。最后一笔以较短的经典签名付款。地址未变，无须通知付款人。下一笔须按新的签名长度重新估费。", size=10.5)
        y = self.title(y + 19, "换钥前后，钱包要核对三件事")
        y = self.steps(y, [
            ("先登记新公钥，核实算法仍为 Active",
             "registerKey 将编号与公钥写入登记表，返回新 keyHash。检查它与本机计算值一致。登记同一把钥不会自动改变账户权限。"),
            ("让原权限和新钥共同确认",
             "rotateCustody 绑定目标算法、新 keyHash 和到期高度。原权限可签 DsaAdmin，或在满足入口和作用域条件时使用本笔账户见证。新钥必须签署接受变更的 DsaAdmin。"),
            ("等待成功执行，再更新钱包",
             "核对 CustodyRotated、原地址和 getAccount 返回的新钥。此例 epoch 从 1 变成 2，rosterGen 仍为 0。旧会话失效，待处理门限和恢复请求一并取消。"),
        ])
        y = self.code(y + 13, ["before  04  " + self.data.f["keyHash"], "after   01  " + self.data.f["newKeyHash"]], 10)
        self.finish(y, "同地址不代表同等保护", "样本刻意展示由后量子方案切到经典方案，不能将最后一笔标为抗量子支付。反向迁移同样需要新钥登记与接受签名。门限模式下换钥只替换后备钥，主权限仍属于名单。")

    def state(self):
        y = self.begin("04    /    更换算法", "换钥后，节点如何找到新公钥？",
                       "小林用原收款地址定位账户标识。日常单签读取控制记录，再按完整密钥哈希取出算法与公钥。多人签名时，节点改从生效名单确定本笔参与者。",
                       "协议 §5.1、§5.2    /    REQ-SA-STORE-001 至 003    /    recordSchemaVersion = 1")
        y = self.flow(y, [("0x11", "地址定位账户"), ("0x51", "确定当前模式"),
                          ("单钥或 0x57", "取得 keyHash"), ("0x60", "算法与公钥")])
        y = self.title(y + 21, "八种账户记录，另有计划 0x5C 与使用记录 0x5D")
        y = self.table(y, [60, 157, 103], [
            ("前缀", "逻辑后缀", "记录长度", "用途"),
            ("0x11", "收款地址的线序哈希", "20 B", "反向定位 accountId"),
            ("0x51", "accountId", "67 B", "托管钥、模式与四个计数器"),
            ("0x57", "accountId", "3 + 32N B", "生效中的门限名单"),
            ("0x58", "accountId", "61 + 32N B", "待处理门限提案及窗口"),
            ("0x59", "accountId + 会话钥哈希", "58 B 或 25 B", "会话授权或同代际撤销标记"),
            ("0x5A", "accountId", "3 + 32N B", "恢复守护人名单"),
            ("0x5B", "accountId", "90 B", "恢复目标、窗口与代际"),
            ("0x60", "keyHash", "1 + 公钥长度", "全局共享的带编号公钥"),
        ], 9.9, 7.1, (0,))
        y = self.title(y + 21, "控制记录如何装入 67 字节")
        y = self.code(y, ["[00] schema    [01] scheme    [02..33] custodyKeyHash    [34] mode",
                          "[35..42] epoch              [43..50] rosterGen",
                          "[51..58] sessionEpoch       [59..66] guardianGen"], 10.3)
        y = self.para(y + 13, "偏移从 0 开始，四个计数器均为无符号大端 64 位整数。控制记录只持有托管钥承诺，公钥放在共享表中。数据库键另计 4 字节合约 ID、1 字节前缀和后缀。", size=10.45, leading=17.5)
        self.finish(y, "钱包读取顺序", "已知 accountId 时直接读取 getAccount，再按需要查 getKey、getRecovery 和已知会话。仅有收款地址时先借助反向索引定位标识，随后重算地址并核验当前权限。")

    def threshold(self):
        y = self.begin("05    /    共同管理", "三人管钱，至少两人同意才付款",
                       "规则推演从这里开始。小林希望和两位家人共同管理这个账户。先登记成员公钥，再由当前权限提出门限提案。到执行窗口内应用提案，地址继续沿用。",
                       "协议 §4.2、§4.5、§5.1    /    REQ-SA-ABI-006    /    1 ≤ M ≤ N ≤ 10")
        y = self.flow(y, [("proposeThreshold", "当前权限提出名单"),
                          ("等待区块窗口", "核对 rid 与目标"),
                          ("applyThreshold", "生效后按门限支付")])
        y = self.title(y + 21, "示例    索引 0 与 2 的成员共同签名")
        w = (D - 20) / 3
        for i, (a, b) in enumerate([("索引 0   /   已签", "ML-DSA-65"),
                                    ("索引 1   /   未签", "secp256r1"),
                                    ("索引 2   /   已签", "ML-DSA-65")]):
            x = X + (w + 10) * i
            self.rect(x, y, w, 54, MINT if i != 1 else PALE, 4)
            self.text(x+w/2, y+9, a, 10.25, TEAL if i != 1 else GREY, BOLD, "center")
            self.text(x+w/2, y+30, b, 10.8, NAVY, MONO, "center")
        y = self.code(y + 66, ["02 | 05 00 | rawSig[0] | rawSig[2]     = 6,621 B",
                                "mask = LE16(2^0 + 2^2)                 = 05 00"])
        y = self.para(y + 12, "名单按 keyHash 严格升序，索引由排序决定。位图恰好置 M 位，签名按索引升序排列。两名签署者都使用 04，因此证明占 3 + 2 × 3,309 B，调用脚本占 6,624 B。", size=10.55)
        y = self.title(y + 13, "直接门限开户走另一种证明")
        y = self.code(y, ["accountId = SHA256(02 || M || N || sortedKeyHashes)[0:20]",
                          "04 | M | N | (schemeId + publicKey) x N | LE16(mask) | signatures"])
        y = self.para(y + 12, "若另开新户，首次见证含 N 把带编号公钥及 M 份签名。开户时 epoch 和 rosterGen 均为 1。首个成员的哈希占据后备槽位，后备钥本身不能绕过门限。", size=10.5, leading=17.8)
        self.finish(y, "从门限退回单钥", "提案必须写明 M=0、N=1、members=[custodyKeyHash]。提案和执行时均复核该钥是当前已登记后备钥，且仍为 Active 或 Retiring。若要选另一把钥，先完成换钥并重读代际。")

    def fees(self):
        y = self.begin("05    /    共同管理", "多人签名，怎样估算费用？",
                       "小林沿用已有地址，需要估算密钥登记、提案和执行费用。若直接开一个多人账户，还要单算首次见证和登记。本页比较十人使用同一种算法的情形。",
                       "协议 §6    /    草案 PR #252 · Payment and opening sizes    /    1 GAS = 100,000,000 datoshi")
        y = self.table(y, [106, 56, 102, 109], [
            ("方案", "M/N", "付款调用 / B", "开户调用 / B", "付款验证 / datoshi"),
            ("ECDSA 01 或 02", "10/10", "646", "988", "11,797,002"),
            ("ML-DSA-65", "10/10", "33,096", "52,628", "316,539,402"),
            ("UOV 03", "10/10", "966", "666,740", "11,797,002"),
            ("SLH 07（保留）", "8/10", "62,854", "63,186", "127,795,722"),
        ], 9.5, 8.5)
        y = self.para(y + 13, "示例采用 Huyao、F=300,000 和单个代理见证。付款与开户使用相同的 M/N。保留方案只作容量估算。表中 03 门限开户超过 67,072 B 调用上限和 102,400 B 整笔交易上限。", size=10.5, leading=18)
        y = self.title(y + 15, "以十把全新 ML-DSA-65 公钥为例")
        y = self.code(y, ["0x02  3 + 10 x 3,309                          = 33,093 B",
                          "0x04  5 + 10 x (1 + 1,952) + 10 x 3,309     = 52,625 B",
                          "store 165 + 32 x 10 + 10 x (38 + 1,952)     = 20,385 B"])
        y = self.para(y + 12, "前两行是证明长度，各加 3 B 推入前缀，得到表内调用脚本长度。最后一行是新增存储，其中 165 B 包含反向索引、控制记录与名单固定部分。", size=10.5, leading=18)
        y = self.para(y + 6, "若 StoragePrice 为 100,000 datoshi/B，仅存储就需 20.385 GAS。假设目标网络每块系统费上限为 20 GAS，这笔开户需要先分批登记部分公钥，再模拟开户执行。", size=10.5, leading=18)
        y = self.title(y + 12, "网络费和系统费要分开估算")
        y = self.para(y, "NetworkFee 扣除字节与属性费用后，各签名者共享至多 30 GAS 验证预算。SystemFee 还要覆盖开户复验、写入和后续调用。异构名单要分别检查尺寸最大与验签最贵的 M 人组合。", size=10.45, leading=17.5)
        self.finish(y, "预登记改变的是当笔写入量", "已登记的密钥无需重复支付新增登记费。0x04 仍然携带全体公钥，不能靠预登记压缩首次见证。分批登记也有交易成本，应对全程重新估费。")

    def sessions(self):
        y = self.begin("06    /    委托付款", "订阅服务能从这个地址扣多少钱？",
                       "小林希望每月从原地址付订阅费。两位成员按生效门限批准会话密钥。之后服务用会话钥签名，受目标合约、有效期和单笔费用约束。",
                       "协议 §4.2、§5.1、§8    /    REQ-SA-SESSION-001    /    草案 PR #254")
        y = self.flow(y, [("账户持有人", "grantSessionKey"), ("受托服务", "0x03 会话见证"),
                          ("PolicyGuard", "读取会话并核对配额"), ("资产合约", "CheckWitness")])
        y = self.para(y + 9, "图示为经过外部守卫的路径。PolicyGuard 可用只读 getTxSessionKey(accountId) 取得本笔经核验的会话哈希，检查订阅收款方与额度，再由守卫调用资产合约。", size=10.45, leading=18)
        y = self.title(y + 11, "三种作用域")
        y = self.table(y, [135, 127], [
            ("模式", "授权边界", "交易签名者的限制"),
            ("1  DirectContract", "指定的目标合约", "CustomContracts 仅含该目标，或每条允许规则均限定其脚本哈希"),
            ("2  CalledByGuard", "指定守卫的直接调用", "使用 WitnessRules，所有允许规则均须蕴含 CalledByContract(guard)"),
            ("3  BoundCall", "指定合约的一次确定调用", "脚本必须恰为该调用，压栈均为最短编码；约束随会话签名并存储在原生层"),
        ], 9.9, 9)
        y = self.title(y + 13, "单笔费用上限与业务金额分开管理")
        y = self.code(y, ["NetworkFee + SystemFee <= maxFeePerTx",
                          "verifyHeight <= validUntilBlock",
                          "tx.ValidUntilBlock <= validUntilBlock"])
        y = self.para(y + 9, "费用上限约束整笔交易。报价时须以完整网络费替代草稿值。若要限制订阅可支付的代币数额、收款方或频率，需要由业务合约或守卫另行检查。", size=10.4, leading=17.8)
        y = self.para(y + 3, "单个会话撤销后，同一代际保留撤销标记。批量撤销推进 sessionEpoch，无须遍历历史会话。会话证明不能代替账户主权限办理管理操作或调用 verifyMessage 完成认证。", size=10.4, leading=17.8)
        self.finish(y, "钱包如何展示授权", "显示谁能调用哪个合约、何时到期、单笔最高费用和会话钥所用算法。即使主授权要求后量子签名，现有委托的算法和权限也需要单独说明。")

    def sponsorship(self):
        y = self.begin("02    /    首次迁入", "把 1 GAS 全部迁入，谁付手续费？",
                       "小林希望有人代付开户和迁入的费用。普通 v1 代付要求代付人逐笔签名，即使 Scope=None 也要提供有效见证。以下离线账本示例用同一付款人为两人分别代付。",
                       "协议 §4.6 · REQ-SA-TX-002    /    docs/engineering/SPONSORED-PQ-OPENING.zh-CN.md")
        y = self.table(y, [75, 149], [
            ("签名位置", "角色与作用域", "为这笔交易授权的内容"),
            ("第 0 位", "代付人  /  None", "承担 NetworkFee 与 SystemFee。"),
            ("第 1 位", "新代理  /  CalledByEntry", "用 ML-DSA-65 签交易，提交 0x01 开户证明。"),
            ("第 2 位", "来源  /  CalledByEntry", "授权 NEP-17 合约从来源地址转出代币。"),
        ], 9.9, 8)
        y = self.title(y + 16, "一位用户一笔交易")
        y = self.code(y, ["SmartAccount.bootstrapAccount(accountId)",
                          "GAS.transfer(source, proxyAddress, amount, null)",
                          "ASSERT"])
        y = self.para(y + 12, "付款人先报价，固定两项费用、签名者顺序、脚本、Nonce 和有效高度。三方按各自规则签署同一 tx.Hash，用户的开户摘要使用 0/0。付款人签名留空时，测试中的三笔交易都在入块前被拒绝，余额未变。", size=10.5, leading=17.5)
        y = self.title(y + 15, "补齐签名后，谁的 GAS 余额发生了变化？")
        y = self.table(y, [157, 71, 75, 73, 63], [
            ("区块与操作", "结果", "代付人", "来源", "用户 A", "用户 B"),
            ("第 1 块    准备资金", "HALT", "18", "2", "0", "0"),
            ("第 2 块    给 A 转入 1", "HALT", "12", "1", "1", "0"),
            ("第 3 块    给 B 转入 2", "FAULT", "6", "1", "1", "0"),
            ("第 4 块    给 B 转入 1", "HALT", "0", "0", "1", "1"),
        ], 9.7, 7)
        y = self.para(y + 10, "单验证人内存链，单位为 GAS。系统费 5、网络费 1。轮到 B 时，来源和小林的旧地址一样只剩 1。第 3 块转出 2 失败，第 4 块改签 1 才完成开户。", size=10.4, leading=17)
        self.finish(y, "入块和执行成功要分开看", "第 3 块中 transfer 返回 false，ASSERT 触发 FAULT。开户与转账写入回滚，代付人仍支付 6 GAS。如果社区只愿为成功迁入付费，可按下一页的方式批准条件代付计划。")

    def paymaster_plan(self):
        y = self.begin("02    /    条件代付", "已有地址也能申请应用代付",
                       "小林用已有地址签名就能参加活动，无需持币或另行开户。赞助人用 SmartAccount 预先批准 Paymaster 计划。符合条件的操作成功入块后，费用从赞助人原地址扣除。",
                       "Iara 代付草案    /    protocol/neps/nep-smartaccount-paymaster.md    /    离线模型见 formal/research")
        y = self.flow(y, [("赞助人", "一次批准计划"), ("小林", "核对计划并签名"),
                          ("节点", "按顺序试执行全块"), ("有效块提交", "原地址扣费一次")])
        y = self.title(y + 14, "一份计划选择一种操作")
        y = self.table(y, [105, 151], [
            ("基础模式", "赞助范围", "限制条件"),
            ("模式 3", "已有账户调用应用", "按地址限次，1 ≤ perUser ≤ 计划总笔数"),
            ("模式 0  /  29 B", "仅限原子开户", "Active 单钥 03、04、08、09，须符合费用上限"),
            ("模式 1  /  113 B", "开户，可选一次迁入", "迁入资产和金额须符合计划，来源另签"),
            ("模式 2  /  113 B", "开户且必须迁入", "0x40 可指定来源，追加 20 B"),
        ], 9.8, 5.9)
        y = self.para(y + 9, "表中为基础长度。加 0x80 时，末尾附 1 至 64 个按线序升序排列的不同脚本哈希。应用核对签名地址，开户核对新代理地址。模式 0 至 2 每个账户标识限一次。", size=10.4, leading=16.8)
        y = self.para(y + 5, "主钥或门限可撤换唯一计划。替换生成新 planId。epoch 或 rosterGen 改变使计划失效。hasUsedFeePlan 为真只表示用过，仍可能有余次。", size=10.4, leading=16.8)
        y = self.title(y + 12, "离线模型    /    有预算也可能没有名额")
        y = self.para(y, "高度 1,000,001 至 1,100,000，含两端。交易须在计划截止前或当块到期。单笔上限 6 GAS，按每笔 4 GAS 推演 100 次开户。", size=10.25, leading=16.5)
        y = self.table(y + 7, [166, 104, 111], [
            ("计划进度", "账户余额", "剩余预算", "剩余名额"),
            ("批准计划后", "700 GAS", "600 GAS", "100"),
            ("首笔成功后", "696 GAS", "596 GAS", "99"),
            ("第 100 次成功，第 101 次被拒绝", "300 GAS", "200 GAS", "0"),
        ], 9.8, 5.2)
        y = self.para(y + 9, "预算不锁定 GAS。同块累计地址次数、总笔数和费用。若剩 10 GAS，6 加 4 刚好，6 加 6 超支。另有普通交易付 3 GAS 时，父状态余额至少需 13 GAS。", size=10.3, leading=16.7)
        self.finish(y, "用户无需垫付，赞助人须先批准计划", "这是独立 NEP 草案，无正式编号。若 H 块首次部署，最早 H+2 才能使用父状态中已批准的计划。更换计划、代付人或改成自付时，钱包要再次征得用户同意。")

    def paymaster_wire(self):
        y = self.begin("02    /    条件代付", "小林签名时，怎样限定应用和操作？",
                       "tx.Hash 不含见证。Paymaster 将赞助人列为首签名者，把 planId 写入脚本。小林用传统单签、多签或已登记的 SmartAccount 主权限签名，赞助人无需逐笔签名。",
                       "应用实测    /    docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json")
        y = self.title(y, "模式 3    /    指定应用领取权益")
        y = self.code(y, ["0C 20 <planId32> 45  |  0C 02 07 01  |  0C 14 <actor20>",
                          "12 C0 1B  |  0C 05 63 6C 61 69 6D  |  0C 14 <target20> 41 62 7D 5B 52 39"])
        y = self.para(y + 10, "本例脚本 99 B，调用 claim(actor, 07 01)。计划绑定目标合约、部署编号 1、更新计数 0、方法与固定参数。设立时、父状态及执行前均核验部署和 ABI。1B 压入调用标志 0x0B。", size=10.4, leading=16.8)
        y = self.para(y + 5, "从初始化到返回，应用与迁入合约均不得向外转调、执行 CALLT、加载动态脚本、回调或重入。应用需 HALT，返回布尔 true 并通过 ASSERT。", size=10.4, leading=16.8)
        y = self.title(y + 14, "四节点应用实测    /    每地址两次，合计三笔")
        rows = [("名单计划 0x83", "结果", "A / B 次数", "预算 / 笔数")]
        labels = [("A 首次", "第 17 块成功"), ("A 再次", "第 18 块成功"),
                  ("A 第三次", "超限，拒绝"), ("B 首次", "第 19 块成功")]
        rows.extend((*label, *values) for label, values in zip(labels, application_trial(), strict=True))
        y = self.table(y, [129, 125, 107], rows, 10, 6.5)
        y = self.para(y + 9, "第 15 块建立公开计划。合约写入后返回 false，试写丢弃。第 16 块改为名单 A、B，预算 18 GAS。C 未获邀，A 的参数 07 02 不符。四次拒绝均不扣费、不计次。每笔成功实扣 6 GAS。", size=10.4, leading=16.8)
        y = self.title(y + 14, "签名位置与候选代付见证    /    65 B")
        y = self.code(y, ["03  |  0C 01 05  |  3C  |  proxyScript[60]     = 1 + 3 + 1 + 60 B"])
        y = self.para(y + 9, "位置 0 为赞助账户，None 作用域的 0x05 仅付费。位置 1 为应用用户或新代理（0x01 开户）。迁入时另加位置 2 的来源。各地址不同，用户与来源均用 CalledByEntry。", size=10.4, leading=16.8)
        self.finish(y, "开户脚本的 35 B 计划承诺在偏移 70", "开户先执行 70 B 的 bootstrapAccount，再用 0C 20 压入 planId，45 丢弃它。仅开户共 105 B。迁入再追加 transfer(source, newProxy, amount, null) 和 ASSERT。")

    def migration_receipts(self):
        y = self.begin("02    /    首次迁入", "余额只有 1 GAS，转出 2 GAS 会怎样？",
                       "在较早的 Neo Express 四节点本地链上，Paymaster 专用于开户迁入。第 8 块后，小林只有 1 GAS。四个节点均拒绝迁入 2 GAS。她重新签名，第 9 块成功迁入 1 GAS。",
                       "docs/engineering/NEO-EXPRESS-PAYMASTER.json    /    PAYMASTER-VERIFICATION.zh-CN.md")
        y = self.title(y, "入块前后    /    余额与预算的单位为 GAS")
        proof = read("docs/engineering/NEO-EXPRESS-PAYMASTER.json")
        records = {(r["stage"], r["outcome"]): r for r in proof["observations"]}
        receipts = {r["txid"]: r for r in proof["receipts"]}
        rows = [("区块与操作", "结果", "赞助方余额", "来源", "预算 / 名额")]
        for stage, height, label, status in [
                ("opening", 8, "第 8 块    另一人开户", "成功"),
                ("insufficient-source", None, "小林请求迁入 2", "未入块"),
                ("retry", 9, "第 9 块    小林改签 1", "开户并到账"),
                ("competition", 18, "第 18 块    两笔竞争", "迁入 1")]:
            item = records[stage, "HALT" if height else "Invalid"]
            receipt = receipts.get(item["txid"])
            if height:
                if (not receipt or receipt["height"] != height or receipt["vmState"] != "HALT"
                        or {r["node"] for r in receipt["observers"]} != {0, 1, 2, 3}
                        or any(len(set(r["signers"])) != 3 for r in receipt["observers"])
                        or int(receipt["systemFee"]) != 500_000_000 or int(receipt["networkFee"]) != 100_000_000):
                    raise ValueError(f"Revisit local-chain receipt at height {height}.")
            elif receipt:
                raise ValueError("The unsuccessful transfer must not appear in a block.")
            payer, source, budget = (Decimal(item[k]) / 100_000_000 for k in ("payerGas", "sourceGas", "budget"))
            rows.append((label, status, f"{payer:.8f}", str(source), f"{budget} / {item['count']}"))
        rebuild = proof["rebuild"]
        if (proof["consensusNodes"] != 4 or rows[1][2:] != rows[2][2:]
                or rebuild["height"] != 18 or int(rebuild["amount"]) != 100_000_000
                or rebuild["winner"] != records["competition", "HALT"]["txid"]
                or rebuild["discarded"] != records["competition", "Discarded"]["txid"]
                or rebuild["discarded"] in receipts):
            raise ValueError("Review the four-node rejection and rebuilt block before publication.")
        y = self.table(y, [145, 85, 107, 66], rows, 10, 8)
        y = self.para(y + 12, "第 7 块的计划有 18 GAS 和 2 个名额。每笔系统费 5、网络费 1，管理费用另计。小林首次申请被拒后，余额、预算与名额均未变化。第 9 块只扣一次 6 GAS。", size=10.45, leading=17.6)
        y = self.para(y + 5, "这些区块由三名验证人联合签名。四个节点对区块和执行结果的观测一致。费用由本次试验指定，实际报价取决于交易和网络参数。", size=10.4, leading=17)
        y = self.title(y + 16, "为什么两笔都能进内存池，却只有一笔入块？")
        y = self.flow(y, [("第 16 块    新计划", "来源 2，预算 12，名额 2"),
                          ("两笔竞争", "分别请求迁入 1 和 2"),
                          ("第 18 块    重建", "本轮迁入 1，来源剩 1")])
        y = self.para(y + 11, "补款后，两笔请求单独看都付得起，但合计需要 3 GAS。本轮另一账户未开户，也未登记公钥。另一轮先收录了 2 GAS，协议不保证小额优先。", size=10.4, leading=17.3)
        y = self.title(y + 14, "入块条件    /    开户与迁入的执行结果")
        y = self.para(y, "提议人和每个验证人从父状态建立隔离快照，费用先行，按真实顺序试执行完整候选块。开户须 HALT，AccountCreated 中的账户和算法须匹配。若迁入，转账须返回布尔 true，ASSERT 通过，并由指定合约发出来源、目标与金额都匹配的 Transfer 事件。", size=10.4, leading=17)
        self.finish(y, "代付交易出现 FAULT 或条件不符，候选块无效", "丢弃整份试算。提议人移除失败交易后，从父状态重建并重验全块。未入块的请求不扣费、不消耗预算、不占名额。四个节点在同一台机器上运行，本次实测不表示公共网络已启用。")

    def recovery(self):
        y = self.begin("07    /    失钥恢复", "凑不齐两份签名，怎样取回控制权？",
                       "小林丢失设备，剩余成员也凑不齐门限。幸好此前已设置三位守护人。按三选二规则，他们可以提议恢复到已登记的 ML-DSA-65 新钥。提交交易仍需安排付款人。",
                       "协议 §4.5、§5.1、§6    /    REQ-SA-REC-001、REQ-SA-THRESH-001")
        y = self.steps(y, [
            ("申请  /  initiateRecovery",
             "守护人用 DsaGuardian 签署恢复目标、到期高度和当前代际。成功申请推进 guardianGen，并写入独立的请求编号与执行窗口，当前付款权限暂时保留。"),
            ("等待与否决  /  cancelRecovery",
             "钱包显示目标密钥和生效区间。原有账户权限可撤销匹配编号的申请。到达起始高度不会自动换钥，需要链上调用完成恢复。"),
            ("执行  /  finalizeRecovery",
             "任何人可在窗口内提交执行。节点根据当前请求重新核对代际、守护人及目标钥的 Active 状态。成功后回到单钥，保留地址和守护人，清除生效门限名单及挂起提案。"),
        ])
        y = self.title(y + 20, "按区块高度计算，两个端点均可执行")
        self.rect(X, y, D, 116, DEEP, 5)
        left, mid, right = X + 24, X + D / 2, R - 24
        self.line(left, y+56, mid, y+56, "#7393A6", 2.5)
        self.line(mid, y+56, right, y+56, AQUA, 3.8)
        for x, a, b, align in [(left, "申请块", "1,000,000", "left"),
                                (mid, "readyHeight", "1,201,600", "center"),
                                (right, "endHeight", "1,403,200", "right")]:
            self.dot(x, y+56, 5, WHITE)
            self.text(x, y+16, a, 9.7, WHITE, BOLD, align)
            self.text(x, y+33, b, 10.5, AQUA, MONO, align)
        self.text((left + mid) / 2, y+77, "等待 201,600 块", 10.7, WHITE, REG, "center")
        self.text((mid + right) / 2, y+77, "201,601 个有效高度", 10.7, AQUA, BOLD, "center")
        y = self.para(y + 130, "示例采用 3 秒区块间隔。等待和窗口分别按 max(基线块数, 向上取整(基线块数 × 15,000 / 间隔毫秒数)) 计算。基线在 15 秒时为 40,320 块，3 秒时为 201,600 块。", size=10.5, leading=18)
        y = self.para(y + 6, "两次高度加法都必须落在 UInt32 内。间隔变化只影响新申请与预计时间。现有记录按写入时的高度执行。门限提案和恢复各有独立的等待参数和窗口参数。", size=10.45, leading=17)
        self.finish(y, "下一块还能执行吗？", "取同一快照已确认高度 h，检查 h < endHeight 且 h + 1 ≥ readyHeight，并复核请求版本。若已确认最后有效块，新交易便无法进入该窗口。到期不会自动删除请求。")

    def counters(self):
        y = self.begin("07    /    失钥恢复", "恢复期间，旧授权何时失效？",
                       "小林的恢复请求已经发出，订阅服务还能划款吗？在恢复完成前，申请本身不使会话失效。执行后，钱包核对四个计数器，判断哪些签名与请求仍然有效。",
                       "协议 §4.5、§5.1    /    对照 AccountControlRecord 与治理事件顺序")
        y = self.table(y, [173, 60, 82, 93], [
            ("成功的操作", "epoch", "rosterGen", "sessionEpoch", "guardianGen"),
            ("换钥", "+1", "保持", "保持", "保持"),
            ("首次提出门限变更", "保持", "保持", "保持", "保持"),
            ("替换或撤销门限提案", "保持", "+1", "保持", "保持"),
            ("执行门限变更", "+1", "+1", "保持", "保持"),
            ("撤销全部会话", "保持", "保持", "+1", "保持"),
            ("设置守护人、申请或取消恢复", "保持", "保持", "保持", "+1"),
            ("完成恢复", "+1", "+1", "保持", "保持"),
        ], 9.5, 8)
        y = self.para(y + 14, "epoch、rosterGen 或 sessionEpoch 任一变化都会使旧会话失效。只修改守护人或发起恢复时，现有会话仍可使用。撤销守护人配置采用 M=0、空名单，与门限退出所需的唯一目标不同。", size=10.5, leading=18)
        y = self.title(y + 16, "门限提案和恢复请求同时存在时")
        y = self.table(y, [107], [
            ("先成功的操作", "该调用内的事件顺序"),
            ("换钥", "ThresholdCancelled  /  RecoveryCancelled  /  CustodyRotated"),
            ("门限落地", "RecoveryCancelled  /  ThresholdApplied"),
            ("恢复完成", "ThresholdCancelled  /  RecoveryFinalized"),
        ], 9.75, 8, (1,))
        y = self.para(y + 12, "以账本先成功执行的变更为准。三种情形都会清空两项待处理记录，连带取消不额外增加代际。若只是单独取消其中一项，另一项仍保留。", size=10.4, leading=17)
        self.finish(y, "签名前再次读取请求", "applyThreshold 和 finalizeRecovery 只接收 accountId，根据执行时存在的请求操作。钱包应展示并复核两项请求的编号、目标、窗口及连带取消影响。")

    def wallet(self):
        y = self.begin("07    /    失钥恢复", "在新设备上确认，找回的是原账户",
                       "小林确认恢复交易成功后，用备份里的原账户标识找回收款地址，再核对新钥。助记词可以重新派生密钥，但新公钥无法反推原账户标识。开户、换钥和恢复后都应更新备份。",
                       "协议 §7    /    草案 PR #261、#253、#260、#254、#255")
        y = self.flow(y, [("取得身份", "原地址或 accountId"), ("重建脚本", "核对代理地址"),
                          ("读当前权限", "getAccount"), ("匹配设备", "确认可用签名者")])
        y = self.title(y + 21, "要备份哪些材料？")
        y = self.table(y, [126, 173], [
            ("材料", "作用", "恢复时的处理"),
            ("账户身份记录", "网络、accountId、原收款地址", "重算脚本哈希，核对地址和网络"),
            ("加密密钥或硬件引用", "获得实际可用的签名能力", "恢复当前钥或连接硬件设备"),
            ("派生路径与公钥标签", "确定算法、账户序号及索引", "按派生规范重算带编号公钥"),
            ("可选的历史提示", "从事件或索引器发现候选账户", "以当前链上授权核实，避免沿用旧钥"),
        ], 10.1, 8.4)
        y = self.title(y + 20, "密钥容器属于钱包")
        y = self.para(y, "neo-pq-keystore 使用 Argon2id 从口令派生密钥，并以 AES-256-GCM 加密。钱包应按草案校验参数和认证标签。验签节点只需公钥。后量子种子不装入传统 NEP-2 载荷。", size=10.6, leading=18)
        y = self.title(y + 15, "可选的独立开户凭据")
        y = self.para(y, "另选 neo-sa-origin/v1 时，从 (04, account, 0xffffffff) 派生 ML-DSA-65 开户钥，首笔切到日常钥。两者须 Active。第 9 页的固定代付模板不允许追加这些调用。", size=10.6, leading=18)
        y = self.code(y + 9, ["bootstrapAccount   >   registerKey   >   DROP   >   rotateCustody"])
        y = self.para(y + 10, "开户见证使用 0/0，换钥摘要使用 1/0。确认执行成功、原地址、日常钥和 epoch=2 后再展示为已完成。开户钥没有永久后备控制权。", size=10.4, leading=17)
        self.finish(y, "重新绑定和守护人恢复的区别", "新设备能够签署当前权限时，只需重新绑定。若已经丢失所需密钥，应检查既有门限和守护人路径。知道地址、持有旧公钥或曾经完成开户都不能独立恢复控制权。")

    def review(self):
        y = self.begin("08    /    核对结果", "现在付款，至少要几份后量子签名？",
                       "小林恢复为单钥模式，使用 Active 的 ML-DSA-65 密钥，付款需一份后量子签名。判断整体保护还要检查守护人，并另列会话和待处理变更。回看第 15 页的三人名单，结果又会不同。",
                       "协议 §2、§7、§9    /    REQ-SA-WALLET-004、REQ-SA-GATE-001")
        y = self.title(y, "同样是三选二，最少需要几份后量子签名？")
        y = self.table(y, [169, 79, 92], [
            ("三位成员的签名方案", "最少 PQ", "最少经典", "可行的授权"),
            ("04、04、01", "1 份", "0 份", "两份 04，或 04 与 01"),
            ("04、01、02", "0 份", "1 份", "两把经典钥即可满足门限"),
            ("04、04、04", "2 份", "0 份", "任两位，均使用 04"),
        ], 10.15, 9)
        y = self.para(y + 13, "表中各方案均为 Active。设 V 为可验签成员集合，Q 为其中确认属于 Active PQ 的成员。若 |V| 小于 M，当前门限不可达。否则，任一可行组合中这类签名的最少数量为", size=10.45, leading=18)
        y = self.code(y + 7, ["minActivePQ = max(0, M - (|V| - |Q|))"])
        y = self.para(y + 12, "保留、过渡与未知方案不计入已确认的 Active PQ。保护标签还要求生效名单中其他成员总数小于 M，并对已配置的守护人做同样检查。单钥主授权必须是 Active PQ。", size=10.4, leading=17.8)
        y = self.title(y + 15, "发布前仍需哪些证据？")
        y = self.steps(y, [
            ("协议与实现逐项对照", "核验跨语言向量、正式模型与实际执行路径。长度证明只区分前像宽度，不能单独证明整套原生实现或密码算法。"),
            ("端到端演练", "确认换钥后旧钥不能付款或登录，验证多节点回放、大型门限交易和备用设备恢复。"),
            ("启用新算法前复核", "固定实现与构建产物，完成独立实现的已知答案测试、资源预算和外部审查，再通过协调升级启用。"),
        ], 8)
        self.finish(y, "建议的账户状态展示", "“主授权至少需要一份 Active PQ 签名，守护人允许纯经典组合，委托清单未知。”这样用户可以直接看出剩余风险。不要把未知会话数量显示为零。")

    def references(self):
        y = self.begin("08    /    核对结果", "九份草案如何描述同一套账户系统",
                       "HF_Iara 同时引入签名注册表、SmartAccount 和 Paymaster。代付讨论 #262 对应 PR #263，尚无正式 NEP 编号。点击各行查看上游评审稿。当前参数以本地规范为准。",
                       "技术资料索引    /    protocol/neps/README.md    /    总讨论 #245")
        rows = [(251, "算法表与验签", "nep-pq-native-witness.md"),
                (259, "固定代理验证脚本", "nep-smartaccount-verification-script.md"),
                (252, "原生账户与治理", "nep-smartaccount.md"),
                (261, "密钥派生", "nep-pq-key-derivation.md"),
                (253, "私钥加密容器", "nep-pq-keystore.md"),
                (260, "NEP-6 钱包扩展", "nep-pq-wallet.md"),
                (254, "钱包运行时互操作", "nep-smartaccount-client-interop.md"),
                (255, "硬件签名器传输", "nep-pq-hardware-signer.md"),
                (263, "Paymaster · Iara", "nep-smartaccount-paymaster.md")]
        for number, topic, file in rows:
            if not (ROOT / "protocol/neps" / file).is_file():
                raise FileNotFoundError(file)
            if number == 263:
                self.rect(X, y, D, 30, MINT)
            else:
                self.line(X, y, R, y)
            self.text(X + 3, y + 9, "#" + str(number), 10.4, TEAL, LAT)
            self.text(X + 58, y + 9, topic, 10.45, NAVY, BOLD, limit=134)
            self.text(X + 197, y + 10, file, 10.4, INK, MONO, limit=D - 199)
            self.c.linkURL(f"https://github.com/neo-project/proposals/pull/{number}",
                           (X, H-y-30, R, H-y), relative=0, thickness=0)
            y += 30
        self.line(X, y, R, y)
        y = self.title(y + 15, "复算与实现对照")
        methods, events = len(self.data.abi["methods"]), len(self.data.abi["events"])
        y = self.table(y, [263], [
            ("仓库文件", "复核内容"),
            ("protocol/NEO_SmartAccount_Protocol.md", "账户、签名域、治理与激活的规范性定义"),
            ("protocol/smartaccount-native.abi.json",
             self.localize("原生 ABI v1 的 {methods} 个方法和 {events} 个事件").format(methods=methods, events=events)),
            ("protocol/vectors.json", "线序、脚本、签名域与门限开户黄金向量"),
            ("tests/fixtures/sa-registered-key.json", "第 2、4、5 页与第 13 页的互操作样本"),
            ("docs/engineering/NEO-EXPRESS-PAYMASTER.json", "第 10 页的本地链回执及余额观测"),
        ], 9.55, 4.9, (0,))
        y = self.code(y + 12, ["protocol/profile.json    /    profileDigest", self.data.v["profileDigest"]], 10.35)
        self.finish(y, "如何使用版本指纹", "指纹只承诺首发参数。按网络和高度查询 getProtocolInfo 与 getSchemeInfo。Paymaster 另有 14 条证明和 40 种变体检查，覆盖抽象结算规则，未证明原生实现等价。")

    def build(self):
        for draw in (self.cover, self.contents, self.architecture, self.script_layout, self.identity,
                     self.activation, self.sponsorship, self.paymaster_plan, self.paymaster_wire,
                     self.migration_receipts, self.proofs, self.domains, self.rotation, self.state,
                     self.threshold, self.fees, self.sessions, self.recovery, self.counters, self.wallet,
                     self.review, self.references):
            draw()
        self.c.save()
        self.output.write_bytes(self.buffer.getvalue())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--font-dir", type=Path, default=Path(os.environ.get("WINDIR", "C:/Windows")) / "Fonts")
    parser.add_argument("--language", choices=("zh-CN", "en-US"), default="zh-CN")
    args = parser.parse_args()
    Paper(args.font_dir, args.language).build()
