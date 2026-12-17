"""Inspect the saved PDF and independently check its protocol examples."""

import hashlib
import json
from decimal import Decimal
from pathlib import Path
import unittest

import pymupdf


ROOT = Path(__file__).resolve().parents[2]
PDF = ROOT / "docs/Neo-SmartAccount-PQ-Whitepaper-zh-CN.pdf"


class JointWhitepaper(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.reader = pymupdf.open(PDF)
        cls.addClassCleanup(cls.reader.close)
        cls.pages = ["".join(page.get_text().split()) for page in cls.reader]
        cls.vectors = json.loads((ROOT / "protocol/vectors.json").read_text("utf8"))
        cls.case = json.loads((ROOT / "tests/fixtures/sa-registered-key.json").read_text("utf8"))

    def test_publication(self):
        self.assertEqual(len(self.pages), 22)
        self.assertEqual([entry[2] for entry in self.reader.get_toc()], list(range(1, 23)))
        title = "Neo N3 的后量子时代账户系统"
        self.assertEqual(self.reader.metadata["title"], title)
        self.assertIn(title, self.reader[0].get_text().splitlines())
        self.assertEqual(self.pages[0].lower().count("neon3"), 1)
        self.assertIn("资产迁入新地址后，将来换签名算法还要再搬一次吗？", self.pages[0])
        self.assertIn("不用再搬", self.pages[1])
        self.assertIn("草案", self.pages[0])
        self.assertEqual([item["page"] + 1 for item in self.reader[1].get_links()],
                         [3, 6, 7, 10, 11, 13, 15, 17, 18, 22])
        self.assertIn(self.vectors["profileDigest"], self.pages[-1])

    def test_cover_art_and_continuity(self):
        cover = self.reader[0]
        image, = cover.get_image_info(hashes=True)
        expected = pymupdf.Pixmap(str(ROOT / "scripts/templates/account-lattice.png"))
        self.assertEqual(image["digest"], expected.digest)
        frame = pymupdf.Rect(image["bbox"])
        self.assertAlmostEqual(frame.width, frame.height, delta=0.1)
        self.assertGreater(frame.width, 500)
        self.assertGreater(frame.y0, cover.search_for("后量子时代账户系统")[0].y1)
        for p in (2, 3, 7, 8, 9, 10, 11, 13, 15, 17, 18, 20, 21):
            self.assertIn("小林", self.pages[p - 1], p)
        for p, label in ((2, "传统地址"), (7, "1GAS"), (8, "离线模型"), (10, "四节点"),
                         (12, "独立黄金向量"), (13, "四笔互操作样本"), (15, "规则推演")):
            self.assertIn(label, self.pages[p - 1])
        self.assertIn("第15页", self.pages[4])
        self.assertIn("第13页", self.pages[-1])

    def test_v1_and_paymaster_review_links(self):
        index = self.reader[-1]
        links = sorted(index.get_links(), key=lambda link: link["from"].y0)
        order = (251, 259, 252, 261, 253, 260, 254, 255, 263)
        self.assertEqual(len(links), len(order))
        for number, link in zip(order, links, strict=True):
            self.assertEqual(link["uri"], f"https://github.com/neo-project/proposals/pull/{number}")
            self.assertIn(f"#{number}", index.get_textbox(link["from"]))
        extension = index.get_textbox(links[-1]["from"])
        for text in ("Paymaster", "Iara", "nep-smartaccount-paymaster.md"):
            self.assertIn(text, extension)
        self.assertIn("九份草案", self.pages[-1])

    def test_wire_example(self):
        f = self.case
        account = bytes.fromhex(f["accountId"])
        self.assertEqual(hashlib.sha256(b"\x04" + bytes.fromhex(f["publicKey"])).digest()[:20], account)
        self.assertEqual(hashlib.sha256(b"\x01" + bytes.fromhex(f["newPublicKey"])).hexdigest(), f["newKeyHash"])
        core = bytes.fromhex(self.vectors["core"]["wireHex"])
        script = (bytes.fromhex("0c14") + account + bytes.fromhex("12c0150c06") + b"verify" +
                  bytes.fromhex("0c14") + core + bytes.fromhex("41627d5b52"))
        self.assertEqual(len(script), 60)
        self.assertIn(script.hex(), self.pages[3].lower())
        self.assertIn("NXquMi8jN6JtSjaYb2syaQJdBKX1rideKP", self.pages[1])
        for key in ("opening", "payment", "rotation", "rotatedPayment"):
            raw = bytes.fromhex(f[key])
            self.assertEqual(raw[26:46].hex(), f["receivingAddress"])
            self.assertEqual(raw[-61:], b"\x3c" + script)
            self.assertIn(f"{len(raw):,}B", self.pages[12])

    def test_distinct_protocol_boundaries(self):
        for item in ("HF_Iara", "Falcon-padded-1024", "SQIsign-I-p324-3", "H+1", "H+2"):
            self.assertIn(item, self.pages[5])
        self.assertIn("父状态", self.pages[5])
        self.assertIn("5,330B", self.pages[10])
        self.assertIn("3,377B", self.pages[10])
        for name, entry in self.vectors["signingDomains"].items():
            self.assertIn(f'{entry["preimageBytes"]}B', self.pages[11], name)
        self.assertIn(self.vectors["signingDomains"]["DsaTx"]["digestHex"], self.pages[11])
        self.assertIn("M=0", self.pages[14])
        self.assertIn("custodyKeyHash", self.pages[14])
        self.assertIn("20.385GAS", self.pages[15])
        for term in ("v1", "逐笔签名", "Scope=None", "有效见证", "tx.Hash", "ASSERT", "回滚", "离线账本"):
            self.assertIn(term, self.pages[6])
        self.assertIn("getTxSessionKey", self.pages[16])
        self.assertIn("201,600", self.pages[17])
        self.assertIn("guardianGen", self.pages[18])
        self.assertIn("Argon2id", self.pages[19])

    def test_paymaster_uses_confirmed_plan_after_iara(self):
        plan, wire, settlement = self.pages[7:10]
        for page in (plan, wire, settlement):
            self.assertIn("Paymaster", page)
        for text in ("独立NEP草案", "无正式编号", "无需持币", "03、04、08、09", "原地址", "每个账户标识",
                     "29B", "113B", "H+2", "父状态"):
            self.assertIn(text, plan)
        length = 1 + len(bytes.fromhex("0c0105")) + 1 + self.vectors["fixtures"]["smartAccountProxyScriptBytes"]
        for text in ("候选", "0x05", "0C0105", "0C20", "planId", f"{length}B", "CalledByEntry", "ASSERT"):
            self.assertIn(text, wire)
        spent = 100 * 4
        for text in ("离线模型", "名额", "第101次", f"{700 - spent}GAS", f"{600 - spent}GAS", "13GAS"):
            self.assertIn(text, plan)
        self.assertNotIn("0x05", self.pages[10])
        self.assertIn("Paymaster", self.pages[-1])

    def test_transfer_failure_keeps_the_plan_intact(self):
        self.assertIn("代付人仍支付6GAS", self.pages[6])
        extension = "".join(self.pages[7:10])
        for phrase in ("原子开户", "无需垫付", "计划", "105B", "提议人", "验证人", "隔离快照",
                       "费用先行", "完整候选块", "真实顺序", "AccountCreated", "HALT", "FAULT", "Transfer", "true", "ASSERT",
                       "候选块无效", "重建", "重验", "重新签名", "不扣费", "不消耗预算", "不占名额"):
            self.assertIn(phrase, extension)
        for phrase in ("失败费用承担者", "失败承担方", "已入块且FAULT", "预留足额GAS"):
            self.assertNotIn(phrase, extension)
        self.assertIn("讨论#262", self.pages[-1])

    def test_application_sponsorship(self):
        plan, wire = self.pages[7:9]
        for term in ("应用", "已有地址", "按地址", "指定来源", "模式3", "0x80", "0x40", "perUser"):
            self.assertIn(term, plan)
        for term in ("claim", "07 01", "部署", "更新", "1B", "0x0B", "动态脚本",
                     "转调", "四节点", "不扣费", "0x83", "99 B", "18 GAS", "6 GAS"):
            self.assertIn(term.replace(" ", ""), wire)
        proof = json.loads((ROOT / "docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json").read_text("utf8"))
        app = proof["application"]
        self.assertEqual((app["method"], app["perUser"], app["id"], app["revision"]), ("claim", 2, 1, 0))
        receipts = {r["txid"]: r for r in proof["receipts"]}
        expected = [("first-use", 17), ("second-use", 18), ("limit-reached", None), ("other-signer", 19)]
        for row, (stage, height) in zip(proof["observations"][-4:], expected, strict=True):
            self.assertEqual(row["stage"], stage)
            self.assertEqual(receipts.get(row["txid"], {}).get("height"), height)
            self.assertEqual(row["outcome"], "HALT" if height else "Invalid")
            a, b, _ = row["claims"]
            self.assertIn(f"{a}/{b}{int(row['budget']) // 100_000_000}GAS/{row['count']}", wire)
        for term in ("14条证明", "40种变体", "上游", "本地"):
            self.assertIn(term, self.pages[-1])

    def test_local_network_receipts(self):
        proof = json.loads((ROOT / "docs/engineering/NEO-EXPRESS-PAYMASTER.json").read_text("utf8"))
        page = self.pages[9]
        self.assertEqual(proof["consensusNodes"], 4)
        for term in ("NeoExpress", "本地链", "第8块后", "迁入2GAS", "拒绝", "第9块", "迁入1GAS",
                     "第18块", "竞争", "不保证", "公共网络", "系统费5", "网络费1", "三名验证人", "联合签名"):
            self.assertIn(term, page)
        by_id = {r["txid"]: r for r in proof["receipts"]}
        data = {r["stage"]: r for r in proof["observations"] if r["stage"] != "competition"}
        data["competition"] = next(r for r in proof["observations"] if r["txid"] == proof["rebuild"]["winner"])
        for stage, height in (("opening", 8), ("insufficient-source", None), ("retry", 9), ("competition", 18)):
            record = data[stage]
            self.assertEqual(by_id.get(record["txid"], {}).get("height"), height)
            payer, source, budget = (Decimal(record[k]) / 100_000_000 for k in ("payerGas", "sourceGas", "budget"))
            self.assertIn(f"{payer:.8f}{source}{budget}/{record['count']}", page)
        self.assertNotIn(proof["rebuild"]["discarded"], by_id)
        self.assertEqual(int(proof["rebuild"]["amount"]), 100_000_000)
        self.assertFalse(any("NEP草案#" in text for text in self.pages))

    def test_readable_bounds(self):
        for n, page in enumerate(self.reader, 1):
            with self.subTest(page=n):
                self.assertAlmostEqual(page.rect.width, 595.28, delta=0.1)
                self.assertAlmostEqual(page.rect.height, 841.89, delta=0.1)
                self.assertNotRegex(page.get_text(), r"(?m)^[\u3400-\u9fff]。$")
                self.assertGreater(len(self.pages[n - 1]), 55 if n == 1 else 270)
                self.assertNotIn("\ufffd", self.pages[n - 1])
                self.assertNotIn("\x00", self.pages[n - 1])
                self.assertTrue(all(x0 >= 20 and x1 <= page.rect.width - 20
                                    and y0 >= 15 and y1 <= page.rect.height - 15
                                    for x0, y0, x1, y1, *_ in page.get_text("words")))
                if n > 1:
                    self.assertFalse(page.get_images())
                    self.assertGreaterEqual(len(page.get_drawings()), 4)
        embedded = [font[0] for font in self.reader[-1].get_fonts() if font[1] == "ttf"]
        self.assertGreaterEqual(len(embedded), 4)
        self.assertTrue(all(self.reader.extract_font(ref)[3] for ref in embedded))


if __name__ == "__main__":
    unittest.main()
