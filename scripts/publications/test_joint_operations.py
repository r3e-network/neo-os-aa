"""Verify the two delivered operations guides independently of the typesetter."""

import json
from pathlib import Path
import unittest

import pymupdf


DOCS = Path(__file__).resolve().parents[2] / "docs"
LANGUAGES = {
    "zh-CN": ("Neo N3 的后量子时代账户系统", "运营指南"),
    "en-US": ("Neo N3 Accounts in the Post-Quantum Era", "Operations Guide"),
}


class OperationsGuides(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.files = {}
        cls.pages = {}
        for lang in LANGUAGES:
            pdf = pymupdf.open(DOCS / f"Neo-SmartAccount-PQ-Operations-{lang}.pdf")
            cls.addClassCleanup(pdf.close)
            cls.files[lang] = pdf
            cls.pages[lang] = ["".join(page.get_text().split()) for page in pdf]

    def test_identity_and_navigation(self):
        for lang, pdf in self.files.items():
            title, subtitle = LANGUAGES[lang]
            self.assertEqual(len(pdf), 9)
            self.assertEqual(pdf.metadata["title"], title)
            self.assertEqual(pdf.metadata["subject"], subtitle)
            self.assertIn(title, pdf[0].get_text().splitlines())
            self.assertIn(subtitle, pdf[0].get_text().splitlines())
            self.assertEqual([entry[2] for entry in pdf.get_toc()], list(range(1, 10)))
            self.assertEqual(sorted(link["page"] for link in pdf[1].get_links()), list(range(2, 9)))
            self.assertEqual([link["uri"] for link in pdf[-1].get_links()],
                             [f"https://github.com/neo-project/proposals/pull/{n}"
                              for n in (251, 252, 254, 263)])
        self.assertNotRegex("".join(self.pages["en-US"]), r"[\u3400-\u9fff]")

    def test_readable_text_and_margins(self):
        for lang, pdf in self.files.items():
            self.assertTrue(pdf[0].get_images())
            for page in pdf:
                with self.subTest(language=lang, page=page.number + 1):
                    self.assertNotIn("\ufffd", page.get_text())
                    for block in page.get_text("blocks"):
                        if block[6] == 0:
                            self.assertTrue(pymupdf.Rect(18, 15, 578, 829).contains(
                                pymupdf.Rect(block[:4])), block)
                    if page.number:
                        self.assertGreater(len(self.pages[lang][page.number]), 175)
                        self.assertIn(f"{page.number + 1:02d}/09", self.pages[lang][page.number])

    def test_operational_distinctions(self):
        for lang, pages in self.pages.items():
            words = {
                2: ("传统地址", "traditionaladdress"),
                3: ("小林", "Lin"),
                4: ("逐笔签名", "pertransaction"),
                5: ("单笔上限", "per-transactioncap"),
                6: ("重新授权", "signagain"),
                7: ("交易编号（哈希）", "transactionhash"),
                8: ("守护人", "guardians"),
                9: ("上线", "launch"),
            }
            for number, pair in words.items():
                self.assertIn(pair[lang == "en-US"].lower(), pages[number - 1].lower())
            for term in ("FAULT", "Paymaster", "GAS"):
                self.assertIn(term, pages[3])
            for term in ("18GAS", "6GAS", "Paymaster"):
                self.assertIn(term, pages[4])
            for term in ("ML-DSA-65", "18GAS", "6GAS", "NEP-17"):
                self.assertIn(term, pages[5])
            self.assertIn("10", pages[8])
        self.assertIn("记录在区块中", self.pages["zh-CN"][3])
        for page in self.files["zh-CN"]:
            for line in page.get_text().splitlines():
                self.assertFalse(line.endswith(("(", "（")), line)
                self.assertNotRegex(line, r"^[\u3400-\u9fff][。！？]?$")

    def test_application_plan_is_separate_from_the_opening_plan(self):
        report = json.loads((DOCS / "engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json").read_text("utf8"))
        rows = report["observations"]
        self.assertEqual([r["stage"] for r in rows], [
            "false-return", "unlisted-signer", "wrong-campaign",
            "first-use", "second-use", "limit-reached", "other-signer"])
        self.assertEqual([r["outcome"] for r in rows], [
            "Invalid", "Invalid", "Invalid", "HALT", "HALT", "Invalid", "HALT"])
        self.assertEqual([r["claims"] for r in rows[-4:]], [[1, 0, 0], [2, 0, 0], [2, 0, 0], [2, 1, 0]])
        self.assertEqual([r["count"] for r in rows[-4:]], [2, 1, 1, 0])
        self.assertEqual(rows[-3]["payerGas"], rows[-2]["payerGas"])
        self.assertEqual(report["application"]["perUser"], 2)
        for lang, pages in self.pages.items():
            page = pages[4].lower()
            terms = ("已有地址", "每个地址", "转调", "加载脚本", "A第三次", "B首次") if lang == "zh-CN" else (
                "existingaddress", "peraddress", "anothercontract", "loadascript", "a’s third", "b’s first")
            for value in terms:
                self.assertIn(value.replace(" ", "").lower(), page)
            for row in rows[-4:]:
                self.assertIn(f"{int(row['budget']) // 100_000_000}gas", page)
            self.assertNotIn("ML-DSA-65", pages[4])
            self.assertIn("2个开户名额" if lang == "zh-CN" else "twoopenings", pages[5])

    def test_lab_results_match_the_saved_case(self):
        report = json.loads((DOCS / "engineering/NEO-EXPRESS-PAYMASTER.json").read_text("utf8"))
        before, denied, included, full = report["observations"][:4]
        self.assertEqual([x["stage"] for x in (before, denied, included, full)],
                         ["opening", "insufficient-source", "retry", "no-slots"])
        self.assertEqual([x["outcome"] for x in (before, denied, included, full)],
                         ["HALT", "Invalid", "HALT", "Invalid"])
        self.assertEqual(len({x["planId"] for x in (before, denied, included, full)}), 1)
        for key in ("payerGas", "sourceGas", "budget", "count"):
            self.assertEqual(before[key], denied[key])
            self.assertEqual(included[key], full[key])
        receipts = {r["txid"]: r for r in report["receipts"]}
        self.assertNotIn(denied["txid"], receipts)
        self.assertNotIn(full["txid"], receipts)
        retry = receipts[included["txid"]]
        self.assertEqual(len({o["node"] for o in retry["observers"]}), 4)
        fee = int(retry["networkFee"]) + int(retry["systemFee"])
        self.assertEqual(int(before["payerGas"]) - int(included["payerGas"]), fee)
        self.assertEqual(int(before["budget"]) - int(included["budget"]), fee)
        self.assertEqual((before["count"], included["count"]), (1, 0))
        for pages in self.pages.values():
            for raw in (before["budget"], included["budget"], retry["networkFee"],
                        retry["systemFee"], before["sourceGas"], included["sourceGas"]):
                self.assertIn(f"{int(raw) // 100_000_000}GAS", pages[5])
            self.assertIn("2GAS", pages[5])


if __name__ == "__main__":
    unittest.main()
