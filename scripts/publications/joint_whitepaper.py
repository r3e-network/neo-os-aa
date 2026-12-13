"""Build the Chinese joint protocol paper as a deterministic vector PDF."""

import argparse
import hashlib
import io
import json
import os
from pathlib import Path
import re

from reportlab.lib.colors import HexColor
from reportlab.lib.pagesizes import A4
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
TITLE = "Neo N3 智能账户与后量子签名"
SUBTITLE = "跨算法保留同一个收款地址"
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


class Paper:
    def __init__(self, font_dir):
        for name, file in ((REG, "msyh.ttc"), (BOLD, "msyhbd.ttc"),
                           (MONO, "consola.ttf"), (LAT, "segoeuib.ttf")):
            pdfmetrics.registerFont(TTFont(name, str(font_dir / file)))
        self.data = Example()
        self.buffer = io.BytesIO()
        self.c = Canvas(self.buffer, pagesize=A4, pageCompression=1, invariant=1, lang="zh-CN")
        self.c.setTitle(TITLE + " | " + SUBTITLE)
        self.c.setAuthor("Neo N3 SmartAccount")
        self.c.setSubject("智能账户与后量子签名联合技术白皮书 · v1 协议草案")
        self.page = 0
        self.ink_bottom = 0

    def text(self, x, y, s, size=10.8, color=INK, font=REG, align="left", limit=None):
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
        for row in wrap(text, width, size, font):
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
                cells.append((font, fs, wrap(value, widths[j] - 18, fs, font)))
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
        c.addOutlineEntry(f"{self.page:02d}   {title}", f"p{self.page}")
        self.rect(0, 0, W, H, WARM)
        self.ink_bottom = 0
        self.text(X, 32, "NEO N3    /    SMARTACCOUNT   +   PQ", 8.7, TEAL, LAT)
        self.text(R, 31, section, 9, GREY, BOLD, "right")
        self.line(X, 52, R, 52)
        self.text(X, 74, title, 24, NAVY, BOLD, limit=D)
        self.ref = ref
        return self.para(115, intro, size=11.55, color=GREY, leading=20) + 17

    def finish(self, y, label, text):
        note = wrap(text, D - 30, 10.4, REG)
        h = 47 + len(note) * 17
        top = 764 - h
        if y > top - 8 or self.ink_bottom > top - 7:
            raise ValueError(f"p{self.page} content to {max(y,self.ink_bottom):.1f}, note begins {top:.1f}")
        self.rect(X, top, D, h, MINT, 4)
        self.text(X + 15, top + 12, label, 10.8, TEAL, BOLD, limit=D - 30)
        self.para(top + 33, text, X + 15, D - 30, 10.4, INK, 17)
        self.line(X, 784, R, 784)
        self.text(X, 797, self.ref, 8.5, GREY, limit=D - 80)
        self.text(R, 796, f"{self.page:02d}   /   19", 9.5, TEAL, LAT, "right")
        self.c.showPage()

    def cover(self):
        self.page = 1
        self.c.bookmarkPage("p1")
        self.c.addOutlineEntry("01   " + TITLE, "p1")
        self.rect(0, 0, W, H, NAVY)
        self.rect(X, 49, 20, 4, AQUA)
        self.text(X + 31, 45, "NEO N3    /    PROTOCOL SERIES", 10, WHITE, LAT)
        self.text(R, 45, "联合技术白皮书     /     v1 草案", 10, AQUA, BOLD, "right")
        self.text(X, 115, TITLE, 31.6, WHITE, BOLD, limit=D)
        self.text(X, 171, SUBTITLE, 19.6, AQUA, REG)
        self.line(X, 222, R, 222, BLUE)
        # Three isometric planes share the same projected address pin.
        cx, a, b = 217, 163, 72
        for i in (2, 1, 0):
            cy = 335 + i * 106
            shade = ["#124F61", "#143F58", "#15334F"][i]
            edge = [AQUA, "#65B1C9", "#698EA9"][i]
            pts = [(cx, cy-b), (cx+a, cy), (cx, cy+b), (cx-a, cy)]
            self.poly(pts, shade)
            for p, q in zip(pts, pts[1:] + pts[:1]):
                self.line(*p, *q, edge, .95)
            for j in range(-3, 4):
                inset = (j + 4) / 8
                for sign in (-1, 1):
                    self.line(cx + sign*a*inset, cy-b+b*inset,
                              cx - sign*a*(1-inset), cy+b*inset, "#286077", .5)
            self.line(cx + a, cy, 405, cy, edge, 1)
            self.dot(cx + a, cy, 3.2, edge)
            self.text(418, cy-17, ["固定收款地址", "当前授权策略", "登记的算法与公钥"][i], 12.2, WHITE, BOLD)
            self.text(418, cy+6, ["60 B  /  proxyScript", "0x51  /  control", "0x60  /  registry"][i],
                      9.7, AQUA, MONO)
        self.line(cx, 335, cx, 547, AQUA, 1.4)
        for cy in (335, 441, 547):
            self.dot(cx, cy, 11, NAVY)
            self.dot(cx, cy, 7, AQUA)
            self.dot(cx, cy, 3, NAVY)
        self.line(X, 672, R, 672, BLUE)
        self.text(X, 698, "从第一笔交易到更换签名算法，再到设备遗失后的账户恢复。", 13, WHITE, BOLD)
        self.text(X, 730, "以同一份验证脚本为线索，追踪每次授权由谁签名、节点读取什么、钱包如何确认。", 10.9, "#C5D9E2")
        self.text(X, 789, "SMARTACCOUNT     /     POST-QUANTUM SIGNATURES", 9, AQUA, LAT)
        self.text(R, 788, "中文技术版", 9, WHITE, REG, "right")
        self.c.showPage()

    def contents(self):
        y = self.begin("阅读指南", "收款人记住的是地址",
                       "账户持有人更换算法后，付款人还可以使用原地址。理解这一点，需要把地址如何生成、谁有权付款、每次用什么算法验签分别考察。",
                       "示例来源    tests/fixtures/sa-registered-key.json    /    非主网交易记录")
        self.rect(X, y, D, 100, DEEP, 6)
        self.text(X + 17, y + 15, "贯穿全书的示例收款地址", 10, AQUA, BOLD)
        self.text(X + 17, y + 37, self.data.address, 18.7, WHITE, MONO)
        self.text(X + 17, y + 73, "同一地址    /    4 笔序列化交易样本    /    2 种签名算法", 10, WHITE)
        y = self.para(y + 119, "样本从 ML-DSA-65 换到经典 ECDSA，用来检验跨算法互操作。地址保持不变，主授权却失去了抗量子属性。第 9 页以后用假设的后续操作说明怎样调整权限、配置恢复和核对风险。")
        y = self.title(y + 15, "阅读路径")
        rows = [(3, "节点与钱包", "沿一笔交易看地址、脚本和状态的分工"),
                (6, "开户条件", "判断服务和算法是否可用"),
                (7, "证明与签名", "区分见证、摘要与完整交易的字节数"),
                (9, "跨算法换钥", "比对四笔样本与链上记录"),
                (11, "多人授权", "选择门限，分别核算验证与存储成本"),
                (13, "代付与恢复", "区分付费、出资与授权，核对恢复窗口"),
                (17, "钱包实现", "更换设备，重建身份并核实当前权限"),
                (19, "规范与证据", "查找八份草案与可复算数据")]
        for n, topic, desc in rows:
            self.line(X, y, R, y)
            self.text(X + 2, y + 9, f"{n:02d}", 11.3, TEAL, LAT)
            self.text(X + 49, y + 9, topic, 10.8, NAVY, BOLD)
            self.text(X + 165, y + 9, desc, 10.45, INK)
            self.c.linkRect("", f"p{n}", (X, H-y-31, R, H-y), relative=0, thickness=0)
            y += 32
        self.finish(y, "读者须知", "本书说明 v1 设计草案。传统 Neo N3 单签和多签继续按原规则工作。已有传统地址不能直接换成这种脚本并保留原地址，实际可用性取决于目标网络。")

    def architecture(self):
        y = self.begin("01    /    账户模型", "一笔转账，三层职责",
                       "钱包为同一个签名者准备见证。NeoVM 运行固定的代理脚本，SmartAccount 确认当前授权，CryptoLib 按已登记的算法执行验签。",
                       "协议 §3、§4.1、§4.6    /    NEP 草案 #251、#252、#259")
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
        y = self.title(y + 137, "同一笔 Neo N3 交易的两个阶段")
        y = self.steps(y, [
            ("Verification  /  只读验证",
             "引擎依次执行 InvocationScript 和 VerificationScript。节点读取账户权限并检查签名。首次开户时，从见证取得初始公钥材料，重算账户标识。此阶段不写入登记表。"),
            ("Application  /  执行业务脚本",
             "开户脚本首先从入口调用 bootstrapAccount，再次验证开户材料并写入状态。日常付款可以直接调用 NEP-17 的 transfer，转出方填写原代理地址。"),
            ("资产合约检查当前授权",
             "Runtime.CheckWitness(proxy) 同时受交易作用域和当前快照约束。若执行中已完成换钥，先前通过的旧授权不能继续代替新权限。钱包最终还要核对执行结果。"),
        ])
        self.finish(y, "付款人不需要选择第二个账户", "钱包可在同一账户页提供付款、换钥、多人管理和恢复入口。日常交易仍使用 Neo N3 的交易、签名者与见证结构，无需另建操作队列。")

    def script_layout(self):
        y = self.begin("01    /    账户模型", "60 字节验证脚本，逐字节读",
                       "下图按线序列出示例账户的全部 VerificationScript。每格一个字节，偏移从 0 起算。青色为开户时确定的账户标识，蓝色为固定原生合约哈希。",
                       "协议 §1.2、§4.1    /    REQ-SA-SA-001、REQ-SA-SA-002    /    NEP 草案 #259")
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
        y = self.begin("01    /    账户模型", "从公钥算出收款地址",
                       "下面用样本的初始 ML-DSA-65 公钥重建账户。只在开户时从初始授权材料派生 accountId。随后任何设备都用同一标识重建代理脚本。",
                       "协议 §1.1、§1.2    /    REQ-SA-IDENT-001 至 004    /    公钥方案 04")
        y = self.flow(y, [("公钥承诺", "keyHash · 32 B"), ("账户标识", "accountId · 20 B"),
                          ("验证脚本", "proxyScript · 60 B"), ("收款地址", "Base58Check")])
        y = self.title(y + 23, "第一步    给初始公钥加上算法编号")
        y = self.code(y, ["keyHash   = SHA256(04 || publicKey[1952])",
                          self.data.f["keyHash"], "accountId = " + self.data.account])
        y = self.para(y + 12, "取上述哈希的前 20 字节作为单钥账户标识，禁止全零。直接门限开户改用按成员承诺排序的名单推导标识，详见第 11 页。登记密钥本身不会取得控制权。", size=10.6)
        y = self.title(y + 16, "第二步    把标识写入第 4 页的固定模板")
        y = self.code(y, ["core20     = " + self.data.core,
                          "scriptHash = " + self.data.wire.hex(),
                          "address    = " + self.data.address])
        y = self.para(y + 12, "scriptHash 为 RIPEMD160(SHA256(proxyScript))。Neo N3 地址将版本字节 0x35 与线序哈希拼接，再做 Base58Check。只有展示为 0x 开头的合约哈希时才反序。", size=10.6)
        y = self.title(y + 16, "第三步    将控制权和地址分别保存")
        y = self.para(y, "账户记录指向完整的 32 字节 keyHash。新钥登记后，原有地址不会自动切换控制权。换钥交易成功执行时才更新指针。仅持有新公钥，无法反推出原 accountId。", size=10.6)
        self.finish(y, "钱包自检", "core20 来自固定的 38 字节原生合约派生脚本。核对显示值与线序值时要注意顺序。导入已换钥账户时，用原标识重算地址，并实查当前授权。")

    def activation(self):
        y = self.begin("02    /    网络与算法", "什么时候可以发出第一笔交易？",
                       "算法表和账户服务有各自的启用条件。钱包先核实目标网络是否部署服务，再按候选区块高度查询签名算法状态，不能用本地支持列表替代网络状态。",
                       "协议 §2、§7    /    REQ-SA-SCHEME-002、005    /    REQ-SA-ACT-001")
        y = self.code(y, ["H_SA = SmartAccountActivationHeight ?? HF_PostQuantum",
                          "SmartAccountEnabled  &&  H_SA >= HF_PostQuantum"])
        y = self.para(y + 12, "服务开启时，显式激活高度不能早于算法表分叉。验证既要求候选高度达到 H_SA，也要求已提交的父状态中存在原生服务。若在 H_SA 的 OnPersist 首次部署，通常从下一块可用。", size=10.6)
        y = self.flow(y + 11, [("H_SA 前", "开户未启用"), ("H_SA 当块", "示例中首次部署"),
                               ("H_SA + 1", "父状态已有服务")])
        y = self.title(y + 20, "首发算法表    公钥与签名均以字节计")
        rows = [("编号", "签名方案", "公钥", "签名", "首发状态")]
        for item, name in zip(self.data.profile["scheme"], ("secp256r1", "secp256k1", "UOV-Is-pkc", "ML-DSA-65", "FN-DSA-512", "Falcon-padded-512", "SLH-DSA-SHA2-128s"), strict=True):
            lengths = [f"{item[k]:,}" if item[k] is not None else "未分配" for k in ("keyBytes", "signatureBytes")]
            status = "可用" if item["launchStatus"] == "Active" else "永久保留" if item["id"] == 5 else "保留"
            rows.append((f'{item["id"]:02d}', name, *lengths, status))
        y = self.table(y, [57, 165, 81, 82], rows, 9.7, 7)
        y = self.para(y + 13, "引入前单查返回 Null，列表省略。引入后未启用为 0，可用为 1（Active）。过渡期为 2（Retiring），现有凭据仍可验签，须及时迁移，禁止新增使用。各阶段包含起始块。停用后回到 0，保留描述，历史回放按当时高度处理。", size=10.35, leading=17)
        self.finish(y, "边界情况", "创世已部署时，按首个交易块的父状态判断。服务关闭、激活高度为 -1 或尚未发现所需算法时，钱包应暂停新户付款。账户层升级不改变 dBFT 验证人规则。")

    def proofs(self):
        y = self.begin("02    /    网络与算法", "开户发公钥，以后只发签名",
                       "以方案 04 的单钥支付为例。公钥占 1,952 字节，签名占 3,309 字节。节点从登记表读取当前算法和公钥，后续单签无须重复携带这两项。",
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
            self.text(X, y + 51, f"证明 {proof} B    /    最小推入前缀 3 B    /    完整见证另加 64 B", 9.6, GREY)
            y += 77
        y = self.para(y, "两笔见证相差 1,953 B，正好是一个算法字节加一份公钥。完整见证还包括调用脚本长度 3 B、验证脚本长度 1 B 与脚本 60 B。整笔交易还会包含签名者、属性和业务脚本。", size=10.5, leading=18)
        y = self.title(y + 16, "五种证明，共用一个验证入口")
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
        y = self.begin("02    /    网络与算法", "签名究竟承诺了哪些字节？",
                       "四个域分别标识交易、管理操作、守护人恢复和应用消息。将完整前像做一次 SHA-256，得到送入签名方案的 32 字节摘要。",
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
        y = self.para(y + 65, "图中格宽仅便于阅读。各域的标签后均有 61 B 公共字段，依次为版本 01、LE32 网络魔数、线序 core20、线序 accountId20、BE64(epoch) 和 BE64(第二计数器)。", size=10.65)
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
        y = self.begin("03    /    账户演进", "四笔交易，地址逐字节相同",
                       "在第 4 页的示例中，账户先使用 ML-DSA-65 完成开户与支付，再把控制权交给 secp256r1，最后从原地址再次付款。下列长度均为整笔交易。",
                       "交易样本    tests/fixtures/sa-registered-key.json    /    协议 §5.1 · rotateCustody")
        for i, (label, kind) in enumerate([("开户", "04"), ("首次付款", "04"), ("换钥", "04"), ("换钥后付款", "01")]):
            self.text(X, y, label, 10.8, NAVY, BOLD)
            self.text(X + 81, y + 1, "ID " + kind, 10.2, GREY, MONO)
            n = self.data.sizes[i]
            self.rect(X + 134, y + 1, 286, 11, PALE)
            self.rect(X + 134, y + 1, 286 * n / max(self.data.sizes), 11, TEAL if i < 3 else BLUE)
            self.text(R, y - 1, f"{n:,} B", 11.8, NAVY, LAT, "right")
            y += 30
        y = self.para(y + 2, "图中 ID 是交易见证所用的算法编号。换钥时仍由原有账户授权，还需要新钥签署接管摘要。最后一笔的长度变化来自算法与签名尺寸变化。", size=10.5)
        y = self.title(y + 19, "换钥前后，钱包要核对三件事")
        y = self.steps(y, [
            ("先登记新公钥，核实算法仍为 Active",
             "registerKey 将编号与公钥写入登记表，返回新 keyHash。检查它与本机计算值一致。登记同一把钥不会自动改变账户权限。"),
            ("让原权限和新钥共同确认",
             "rotateCustody 绑定目标算法、新 keyHash 和到期高度。原权限可签 DsaAdmin，或在满足入口和作用域条件时使用本笔账户见证。新钥必须签署接受变更的 DsaAdmin。"),
            ("等待成功执行，再更新钱包",
             "核对 CustodyRotated、原收款地址和 getAccount 返回的新钥。此例 epoch 从 1 变成 2，rosterGen 仍为 0。旧会话失效，待处理门限和恢复请求一并取消。"),
        ])
        y = self.code(y + 13, ["before  04  " + self.data.f["keyHash"], "after   01  " + self.data.f["newKeyHash"]], 10)
        self.finish(y, "同地址不代表同等保护", "样本刻意展示由后量子方案切到经典方案，不能将最后一笔标为抗量子支付。反向迁移同样需要新钥登记与接受签名。门限模式下换钥只替换后备钥，主权限仍属于名单。")

    def state(self):
        y = self.begin("03    /    账户演进", "节点从哪几条记录找到签名者？",
                       "原始地址映射到永久账户标识。日常单签读取控制记录，再按完整密钥哈希取出算法与公钥。多人签名时，节点改从生效名单确定本笔参与者。",
                       "协议 §5.1、§5.2    /    REQ-SA-STORE-001 至 003    /    recordSchemaVersion = 1")
        y = self.flow(y, [("0x11", "地址定位账户"), ("0x51", "确定当前模式"),
                          ("单钥或 0x57", "取得 keyHash"), ("0x60", "算法与公钥")])
        y = self.title(y + 21, "八种存储前缀")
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
        y = self.begin("03    /    账户演进", "从个人账户扩展到两人共同批准",
                       "以下为后续操作推演。账户持有人希望三人中至少两人同意才能付款。已有账户可以延迟启用门限。如果一开始就需要多人管理，也可以直接门限开户。",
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
        y = self.para(y + 12, "首次见证包含全部 N 把带编号公钥及 M 份签名。开户直接进入门限模式，epoch 和 rosterGen 均为 1。首个成员的哈希占据后备槽位，不能单独支付。", size=10.5, leading=17.8)
        self.finish(y, "从门限退回单钥", "提案必须写明 M=0、N=1、members=[custodyKeyHash]。提案和执行时均复核该钥是当前已登记后备钥，且仍为 Active 或 Retiring。若要选另一把钥，先完成换钥并重读代际。")

    def fees(self):
        y = self.begin("03    /    账户演进", "能装进见证，还要付得起开户费",
                       "一笔交易要分别满足调用脚本大小、整笔交易大小、共享验证预算和应用执行预算。下列比较假定每行十名成员都使用同一种算法。",
                       "协议 §6    /    NEP 草案 #252 · Payment and opening sizes    /    1 GAS = 100,000,000 datoshi")
        y = self.table(y, [106, 56, 102, 109], [
            ("方案", "M/N", "付款调用 / B", "开户调用 / B", "付款验证 / datoshi"),
            ("ECDSA 01 或 02", "10/10", "646", "988", "11,797,002"),
            ("ML-DSA-65", "10/10", "33,096", "52,628", "80,609,802"),
            ("UOV 03（保留）", "9/10", "870", "666,644", "143,524,362"),
            ("SLH 07（保留）", "8/10", "62,854", "63,186", "127,795,722"),
        ], 9.5, 8.5)
        y = self.para(y + 13, "示例采用 Huyao、F=300,000 和单个代理见证。付款与开户使用相同的 M/N。保留方案只作容量估算。03 的开户尺寸已超过 67,072 B 调用上限和 102,400 B 整笔交易上限。", size=10.5, leading=18)
        y = self.title(y + 15, "以十把全新 ML-DSA-65 公钥为例")
        y = self.code(y, ["0x02  3 + 10 x 3,309                          = 33,093 B",
                          "0x04  5 + 10 x (1 + 1,952) + 10 x 3,309     = 52,625 B",
                          "store 165 + 32 x 10 + 10 x (38 + 1,952)     = 20,385 B"])
        y = self.para(y + 12, "前两行是证明长度，各加 3 B 推入前缀，得到表内调用脚本长度。最后一行是新增存储，其中 165 B 包含反向索引、控制记录与名单固定部分。", size=10.5, leading=18)
        y = self.para(y + 6, "若 StoragePrice 为 100,000 datoshi/B，仅存储就需 20.385 GAS。假设目标网络每块系统费上限为 20 GAS，这笔开户需要先分批登记部分公钥，再模拟开户执行。", size=10.5, leading=18)
        y = self.title(y + 12, "网络费和系统费要分开估算")
        y = self.para(y, "NetworkFee 扣除字节与属性费用后，各签名者共享至多 1.5 GAS 验证预算。SystemFee 还要覆盖开户复验、写入和后续调用。异构名单要分别检查尺寸最大与验签最贵的 M 人组合。", size=10.45, leading=17.5)
        self.finish(y, "预登记改变的是当笔写入量", "已登记的密钥无需重复支付新增登记费。0x04 仍然携带全体公钥，不能靠预登记压缩首次见证。分批登记也有交易成本，应对全程重新估费。")

    def sessions(self):
        y = self.begin("04    /    授权与恢复", "让自动任务只做获准的事",
                       "考虑一个代为支付订阅费的服务。账户持有人可以给它一把会话密钥，约束能调用的合约、有效期与单笔费用。收款地址仍由本人控制。",
                       "协议 §4.2、§5.1、§8    /    REQ-SA-SESSION-001    /    NEP 草案 #254")
        y = self.flow(y, [("账户持有人", "grantSessionKey"), ("受托服务", "0x03 会话见证"),
                          ("PolicyGuard", "读取会话并核对配额"), ("资产合约", "CheckWitness")])
        y = self.para(y + 13, "图示为经过外部守卫的路径。PolicyGuard 可用只读 getTxSessionKey(accountId) 取得本笔经核验的会话哈希，检查订阅收款方与额度，再由守卫调用资产合约。", size=10.45, leading=18)
        y = self.title(y + 15, "两种作用域")
        y = self.table(y, [135, 127], [
            ("模式", "授权边界", "交易签名者的限制"),
            ("1  DirectContract", "指定的目标合约", "CustomContracts 仅含该目标，或每条允许规则均限定其脚本哈希"),
            ("2  CalledByGuard", "指定守卫的直接调用", "使用 WitnessRules，所有允许规则均须蕴含 CalledByContract(guard)"),
        ], 9.9, 9)
        y = self.title(y + 17, "单笔费用上限与业务金额分开管理")
        y = self.code(y, ["NetworkFee + SystemFee <= maxFeePerTx",
                          "verifyHeight <= validUntilBlock",
                          "tx.ValidUntilBlock <= validUntilBlock"])
        y = self.para(y + 13, "费用上限约束整笔交易。报价时须以完整网络费替代草稿值。若要限制订阅可支付的代币数额、收款方或频率，需要由业务合约或守卫另行检查。", size=10.4, leading=17.8)
        y = self.para(y + 5, "单个会话撤销后，同一代际保留撤销标记。批量撤销推进 sessionEpoch，无须遍历历史会话。会话证明不能代替账户主权限办理管理操作或调用 verifyMessage 完成认证。", size=10.4, leading=17.8)
        self.finish(y, "钱包如何展示授权", "显示谁能调用哪个合约、何时到期、单笔最高费用和会话钥所用算法。即使主授权要求后量子签名，现有委托的算法和权限也需要单独说明。")

    def sponsorship(self):
        y = self.begin("03    /    账户演进", "同一赞助人怎样为多人开户并转入代币？",
                       "同一机构可为多人代付，建议每人一笔。即使 Scope=None，代付方每笔仍须提供有效见证。现有五种账户证明没有免逐笔授权的条件自动扣费机制。",
                       "协议 §4.6    /    REQ-SA-TX-002、004    /    原生逐笔代付的设计示例")
        y = self.table(y, [78, 128], [
            ("签名位置", "角色与作用域", "为这笔交易授权的内容"),
            ("第 0 位", "代付人  /  None", "承担 NetworkFee 与 SystemFee，不授权转出代币。"),
            ("第 1 位", "用户  /  新代理地址", "用户以 0x01 单钥开户见证授权整笔交易。"),
            ("第 2 位", "出资账户  /  source", "授权 NEP-17 转出，直接调用可用 CalledByEntry。"),
        ], 9.8, 8)
        y = self.title(y + 15, "一个用户的入口脚本")
        y = self.code(y, ["Signers[0] = payer (Scope=None)",
                          "SmartAccount.bootstrapAccount(accountId)",
                          "Token.transfer(source, proxy, amount, data)",
                          "ASSERT"])
        y = self.para(y + 11, "伪代码省略压栈细节。首条业务调用必须保留规范开户前缀，开户会登记公钥并初始化控制记录。如需设置守护人，可在开户后加入经授权的初始化调用，再转账。", size=10.4, leading=17.5)
        y = self.title(y + 13, "每位用户独立走完三个步骤")
        y = self.steps(y, [
            ("生成地址并锁定报价",
             "用户核对新地址、代币、数量和来源。代付方估算调用与见证费用，锁定两项费用、Nonce 和有效期 ValidUntilBlock。"),
            ("三方逐笔确认同一份交易",
             "各方按对应签名规则绑定同一 tx.Hash。用户开户的 DsaTx 使用 0/0。任何一方改动费用、脚本或有效期后，都须重新收集签名。"),
            ("按交易核对结果",
             "分别核对 HALT、开户状态、转账事件与到账余额。按节点策略控制并发量。"),
        ], 8)
        self.finish(y, "付费与出资要分开", "同一家机构可以管理两个不同地址。None 不能授权代币转出。若 transfer 返回 false，ASSERT 使执行失败，开户和转账的业务写入回滚，已入块交易仍可能收取费用。")

    def recovery(self):
        y = self.begin("04    /    授权与恢复", "丢失设备后，如何恢复到原地址？",
                       "守护人须在失去控制权之前设好。假设三位守护人中至少两位同意，就可以提出恢复申请。目标是已登记且当前允许换入的密钥。",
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
        y = self.begin("04    /    授权与恢复", "哪一次变更会让旧授权失效？",
                       "一笔交易的签名依赖当前账户代际与名单版本。会话和恢复另有计数器。钱包应在执行后读取这四项，判断哪些签名和待处理事项仍然有效。",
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
        y = self.para(y + 14, "前三列中任一项变化都会使旧会话失效。只修改守护人或发起恢复时，现有会话仍可使用。撤销守护人配置采用 M=0、空名单，与门限退出所需的唯一目标不同。", size=10.5, leading=18)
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
        y = self.begin("05    /    钱包与验收", "换一台设备，还能找回原账户吗？",
                       "恢复签名材料和定位账户是两个步骤。助记词可以重新派生密钥，但新公钥无法反推出换钥前的账户标识。钱包应在开户与每次换钥成功后提示更新备份。",
                       "协议 §7    /    NEP 草案 #261、#253、#260、#254、#255")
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
        y = self.para(y, "采用 neo-sa-origin/v1 时，从 (04, account, 0xffffffff) 派生 ML-DSA-65 开户钥，再在首笔交易切换到不同的日常钥。两项方案都必须 Active。", size=10.6, leading=18)
        y = self.code(y + 9, ["bootstrapAccount   >   registerKey   >   DROP   >   rotateCustody"])
        y = self.para(y + 10, "开户见证使用 0/0，换钥摘要使用 1/0。确认执行成功、原地址、日常钥和 epoch=2 后再展示为已完成。开户钥没有永久后备控制权。", size=10.4, leading=17)
        self.finish(y, "重新绑定和守护人恢复的区别", "新设备能够签署当前权限时，只需重新绑定。若已经丢失所需密钥，应检查既有门限和守护人路径。知道地址、持有旧公钥或曾经完成开户都不能独立恢复控制权。")

    def review(self):
        y = self.begin("05    /    钱包与验收", "什么时候可以称为抗量子授权？",
                       "网络支持后量子签名，只表明有可选算法。钱包还要分别检查主授权与守护人是否必须使用有效的后量子凭据，并单独列出会话和待处理变更。",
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
            ("端到端演练", "验证换钥后旧权限不可再用于支付与登录，完成多节点回放、大尺寸门限链路及脱离原设备的恢复演练。"),
            ("启用新算法前复核", "固定实现与构建产物，完成独立实现的已知答案测试、资源预算和外部审查，再通过协调升级启用。"),
        ], 8)
        self.finish(y, "建议的账户状态展示", "“主授权至少需要一份 Active PQ 签名，守护人允许纯经典组合，委托清单未知。”这样用户可以直接看出剩余风险。不要把未知会话数量显示为零。")

    def references(self):
        y = self.begin("06    /    技术索引", "八份草案，分别回答什么问题？",
                       "以下编号对应 neo-project/proposals 中的评审请求，点击任一行可打开对应草案。接口和向量以仓库内同一版次的协议文件为准。",
                       "技术资料索引    /    protocol/neps/README.md    /    总讨论 #245")
        rows = [(251, "算法表与验签", "nep-pq-native-witness.md"),
                (259, "固定代理验证脚本", "nep-smartaccount-verification-script.md"),
                (252, "原生账户与治理", "nep-smartaccount.md"),
                (261, "密钥派生", "nep-pq-key-derivation.md"),
                (253, "私钥加密容器", "nep-pq-keystore.md"),
                (260, "NEP-6 钱包扩展", "nep-pq-wallet.md"),
                (254, "钱包运行时互操作", "nep-smartaccount-client-interop.md"),
                (255, "硬件签名器传输", "nep-pq-hardware-signer.md")]
        for number, topic, file in rows:
            if not (ROOT / "protocol/neps" / file).is_file():
                raise FileNotFoundError(file)
            self.line(X, y, R, y)
            self.text(X + 3, y + 9, "#" + str(number), 10.4, TEAL, LAT)
            self.text(X + 58, y + 9, topic, 10.45, NAVY, BOLD)
            self.text(X + 197, y + 10, file, 10.4, INK, MONO, limit=D - 199)
            self.c.linkURL(f"https://github.com/neo-project/proposals/pull/{number}",
                           (X, H-y-31, R, H-y), relative=0, thickness=0)
            y += 32
        self.line(X, y, R, y)
        y = self.title(y + 21, "复算与实现对照")
        methods, events = len(self.data.abi["methods"]), len(self.data.abi["events"])
        y = self.table(y, [239], [
            ("仓库文件", "复核内容"),
            ("protocol/NEO_SmartAccount_Protocol.md", "账户、签名域、治理与激活的规范性定义"),
            ("protocol/smartaccount-native.abi.json", f"原生 ABI v1 的 {methods} 个方法和 {events} 个事件"),
            ("protocol/vectors.json", "线序、脚本、签名域与门限开户黄金向量"),
            ("tests/fixtures/sa-registered-key.json", "第 2 至 5 页与第 9 页的账户交易样本"),
        ], 9.8, 7.5, (0,))
        y = self.code(y + 16, ["protocol/profile.json    /    profileDigest", self.data.v["profileDigest"]], 10.35)
        self.finish(y, "如何使用版本指纹", "指纹承诺静态首发参数。它不代表网络已经激活账户服务，也不反映后续所有算法状态。实现仍需按目标网络和候选高度读取 getProtocolInfo 与 getSchemeInfo。")

    def build(self):
        for draw in (self.cover, self.contents, self.architecture, self.script_layout, self.identity,
                     self.activation, self.proofs, self.domains, self.rotation, self.state, self.threshold,
                     self.fees, self.sponsorship, self.sessions, self.recovery, self.counters, self.wallet,
                     self.review, self.references):
            draw()
        self.c.save()
        OUTPUT.write_bytes(self.buffer.getvalue())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--font-dir", type=Path, default=Path(os.environ.get("WINDIR", "C:/Windows")) / "Fonts")
    Paper(parser.parse_args().font_dir).build()
