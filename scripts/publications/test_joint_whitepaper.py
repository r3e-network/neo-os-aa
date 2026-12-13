"""Inspect the saved PDF and independently check its protocol examples."""

import hashlib
import json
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
        self.assertEqual(len(self.pages), 19)
        self.assertEqual([entry[2] for entry in self.reader.get_toc()], list(range(1, 20)))
        self.assertIn("NeoN3智能账户与后量子签名", self.pages[0])
        self.assertIn("跨算法保留同一个收款地址", self.pages[0])
        self.assertIn("草案", self.pages[0])
        self.assertEqual([item["page"] + 1 for item in self.reader[1].get_links()], [3, 6, 7, 9, 11, 13, 17, 19])
        links = {a["uri"] for a in self.reader[-1].get_links()}
        self.assertEqual(links, {f"https://github.com/neo-project/proposals/pull/{n}"
                                 for n in (251, 252, 253, 254, 255, 259, 260, 261)})
        self.assertIn(self.vectors["profileDigest"], self.pages[-1])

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
            self.assertIn(f"{len(raw):,}B", self.pages[8])

    def test_distinct_protocol_boundaries(self):
        self.assertIn("HF_PostQuantum", self.pages[5])
        self.assertIn("父状态", self.pages[5])
        self.assertIn("5,330B", self.pages[6])
        self.assertIn("3,377B", self.pages[6])
        for name, entry in self.vectors["signingDomains"].items():
            self.assertIn(f'{entry["preimageBytes"]}B', self.pages[7], name)
        self.assertIn(self.vectors["signingDomains"]["DsaTx"]["digestHex"], self.pages[7])
        self.assertIn("M=0", self.pages[10])
        self.assertIn("custodyKeyHash", self.pages[10])
        self.assertIn("20.385GAS", self.pages[11])
        for term in ("Scope=None", "有效见证", "条件自动扣费", "tx.Hash", "ASSERT", "回滚"):
            self.assertIn(term, self.pages[12])
        self.assertIn("getTxSessionKey", self.pages[13])
        self.assertIn("201,600", self.pages[14])
        self.assertIn("guardianGen", self.pages[15])
        self.assertIn("Argon2id", self.pages[16])

    def test_readable_bounds(self):
        for n, page in enumerate(self.reader, 1):
            with self.subTest(page=n):
                self.assertAlmostEqual(page.rect.width, 595.28, delta=0.1)
                self.assertAlmostEqual(page.rect.height, 841.89, delta=0.1)
                self.assertGreater(len(self.pages[n - 1]), 55 if n == 1 else 270)
                self.assertNotIn("\ufffd", self.pages[n - 1])
                self.assertNotIn("\x00", self.pages[n - 1])
                self.assertTrue(all(x0 >= 20 and x1 <= page.rect.width - 20
                                    and y0 >= 15 and y1 <= page.rect.height - 15
                                    for x0, y0, x1, y1, *_ in page.get_text("words")))
                self.assertFalse(page.get_images())
                self.assertGreaterEqual(len(page.get_drawings()), 4)
        embedded = [font[0] for font in self.reader[-1].get_fonts() if font[1] == "ttf"]
        self.assertGreaterEqual(len(embedded), 4)
        self.assertTrue(all(self.reader.extract_font(ref)[3] for ref in embedded))


if __name__ == "__main__":
    unittest.main()
