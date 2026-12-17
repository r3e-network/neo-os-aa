"""Check the English book against its Chinese counterpart and the shared fixtures."""

import json
from pathlib import Path
import re
import unittest

import pymupdf


ROOT = Path(__file__).resolve().parents[2]
DOCS = ROOT / "docs"
TITLE = "Neo N3 Accounts in the Post-Quantum Era"


def compact(page):
    return "".join(page.get_text().split())


class EnglishWhitepaper(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.en, cls.zh = (pymupdf.open(DOCS / f"Neo-SmartAccount-PQ-Whitepaper-{lang}.pdf")
                          for lang in ("en-US", "zh-CN"))
        cls.addClassCleanup(cls.en.close)
        cls.addClassCleanup(cls.zh.close)
        cls.pages = [compact(page) for page in cls.en]

    def test_title_art_and_language(self):
        self.assertEqual(self.en.metadata["title"], TITLE)
        self.assertIn(TITLE, self.en[0].get_text().splitlines())
        self.assertEqual(self.en.xref_get_key(self.en.pdf_catalog(), "Lang")[1], "en-US")
        self.assertEqual(self.en[0].get_image_info(hashes=True), self.zh[0].get_image_info(hashes=True))
        self.assertIn("Lin", self.pages[1])
        self.assertIn("1GAS", self.pages[1])
        self.assertIn("No.", self.pages[1])
        for n in (2, 3, 5, 6, 7, 8, 9, 10, 11, 12, 13, 15, 16, 17, 18, 19, 20, 21):
            self.assertIn("Lin", self.pages[n - 1], n)
        for text in [*self.pages, *self.en.metadata.values(), *(e[1] for e in self.en.get_toc())]:
            self.assertNotRegex(text or "", r"[\u3400-\u9fff、。，（）\x00\ufffd]")

    def test_navigation_and_references(self):
        self.assertEqual(len(self.pages), 22)
        self.assertEqual([e[2] for e in self.en.get_toc()], list(range(1, 23)))
        for _, bookmark, page in self.en.get_toc():
            self.assertIn("".join(bookmark[2:].split()), self.pages[page - 1])
        self.assertEqual([a["page"] + 1 for a in self.en[1].get_links()],
                         [3, 6, 7, 10, 11, 13, 15, 17, 18, 22])
        for num, link in zip((251, 259, 252, 261, 253, 260, 254, 255, 263),
                             self.en[-1].get_links(), strict=True):
            self.assertEqual(link["uri"], f"https://github.com/neo-project/proposals/pull/{num}")
            text = self.en[-1].get_textbox(link["from"])
            self.assertIn(f"#{num}", text)
            self.assertIn(".md", text)
        for term in ("#262", "27methods", "13events", "Paymaster", "page13", "page10"):
            self.assertIn(term, self.pages[-1])

    def test_address_wire_data_and_account_rules(self):
        fixture = json.loads((ROOT / "tests/fixtures/sa-registered-key.json").read_text("utf8"))
        vectors = json.loads((ROOT / "protocol/vectors.json").read_text("utf8"))
        self.assertIn("NXquMi8jN6JtSjaYb2syaQJdBKX1rideKP", self.pages[1])
        self.assertIn(fixture["accountId"], self.pages[4])
        self.assertIn(fixture["newKeyHash"], self.pages[12])
        self.assertIn(vectors["signingDomains"]["DsaTx"]["digestHex"], self.pages[11])
        self.assertIn(vectors["profileDigest"], self.pages[-1])
        for expr, p in ((r"[a-f0-9]{120}", 4), (r"\d[\d,]*B", 13), (r"\d{1,3}(?:,\d{3})+", 16)):
            values = re.findall(expr, compact(self.zh[p - 1]))
            self.assertTrue(values)
            for value in values:
                self.assertIn(value, self.pages[p - 1])
        for n, terms in {
            6: ("HF_Iara", "parent", "Retiring", "H+1", "H+2", "SQIsign-I-p324-3", "Falcon-padded-1024"),
            11: ("5,330B", "3,377B", "1,953B", "0x04"),
            12: ("DsaTx101B", "DsaAdmin105B", "DsaGuardian108B", "DsaMsg134B"),
            13: ("5,478B", "3,518B", "3,678B", "270B", "secp256r1"),
            14: ("0x11", "0x51", "0x60", "sessionEpoch"),
            15: ("M=0", "N=1", "members=[custodyKeyHash]", "6,624B"),
            16: ("20.385GAS", "30GAS", "20GAS", "102,400B"),
            17: ("getTxSessionKey", "maxFeePerTx", "CalledByGuard"),
            18: ("1,201,600", "1,403,200", "201,601", "UInt32"),
            19: ("guardianGen", "sessionEpoch", "RecoveryFinalized"),
            20: ("Argon2id", "neo-sa-origin/v1", "0xffffffff", "AES-256-GCM"),
            21: ("minActivePQ", "guardian", "ActivePQ"),
        }.items():
            for term in terms:
                self.assertIn(term, self.pages[n - 1], n)

    def test_migration_evidence(self):
        for n, terms in {
            7: ("v1", "Scope=None", "6GAS", "FAULT", "ASSERT", "tx.Hash"),
            8: ("offlinemodel", "29B", "113B", "13GAS", "200GAS", "H+2", "03,04,08,09"),
            9: ("0C0105", "0x05", "65B", "105B", "CalledByEntry", "planId"),
            10: ("NeoExpress", "Paymaster", "2GAS", "1GAS", "block8", "block9", "block18",
                 "AccountCreated", "Transfer", "ASSERT", "true", "parent", "HALT", "FAULT", "four"),
            13: ("interoperability", "page10"),
        }.items():
            for term in terms:
                self.assertIn(term.lower(), self.pages[n - 1].lower(), n)
        for row in ("48.71280156112/1", "42.7128015606/0", "22.1770846816/1"):
            self.assertEqual(self.pages[9].count(row), compact(self.zh[9]).count(row))
            self.assertIn(row, self.pages[9])

    def test_application_evidence(self):
        plan, wire = self.pages[7:9]
        for term in ("existingaddress", "mode3", "peruser", "0x80", "0x40", "persigner"):
            self.assertIn(term, plan.lower())
        for term in ("claim", "0x83", "0701", "17", "18", "19", "dynamic", "downstream",
                     "0x0B", "1B", "99B", "four", "false", "2/06GAS/1", "2/10GAS/0"):
            self.assertIn(term.lower(), wire.lower())
        self.assertEqual(wire.count("2/06GAS/1"), 2)
        for term in ("14proofs", "40mutations", "local", "upstream"):
            self.assertIn(term, self.pages[-1].lower())

    def test_layout_and_fonts(self):
        for n, page in enumerate(self.en, 1):
            with self.subTest(page=n):
                self.assertEqual(page.rect, self.zh[n - 1].rect)
                self.assertGreater(len(self.pages[n - 1]), 90 if n == 1 else 600)
                if n > 1:
                    self.assertFalse(page.get_images())
                    self.assertGreaterEqual(len(page.get_drawings()), 4)
                self.assertTrue(all(20 <= x0 < x1 <= page.rect.width - 20 and
                                    15 <= y0 < y1 <= page.rect.height - 15
                                    for x0, y0, x1, y1, *_ in page.get_text("words")))
        fonts = {f[0] for page in self.en for f in page.get_fonts() if f[1] == "ttf"}
        self.assertGreaterEqual(len(fonts), 3)
        self.assertTrue(all(self.en.extract_font(xref)[3] for xref in fonts))


if __name__ == "__main__":
    unittest.main()
