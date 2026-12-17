"""Read the two operations decks and their notes without an Office installation."""
import json
from decimal import Decimal
from pathlib import Path
import re
import unittest
from xml.etree import ElementTree as ET
from zipfile import ZipFile

DOCS = Path(__file__).resolve().parents[2] / "docs"
EDITIONS = (
    ("zh-CN", "Neo N3 的后量子时代账户系统", "运营指南"),
    ("en-US", "Neo N3 Accounts in the Post-Quantum Era", "Operations Guide"),
)


def text_of(xml):
    return [el.text for el in xml.findall(".//{*}t") if el.text]


class JointOperationsDeck(unittest.TestCase):
    def test_bilingual_content_and_editability(self):
        for language, title, subtitle in EDITIONS:
            with self.subTest(language=language):
                stem = DOCS / f"Neo-SmartAccount-PQ-Operations-{language}"
                script = stem.with_suffix(".script.md").read_text(encoding="utf-8")
                with ZipFile(stem.with_suffix(".pptx")) as deck:
                    self.assertIsNone(deck.testzip())
                    props = ET.fromstring(deck.read("docProps/core.xml"))
                    self.assertEqual(props.findtext("{*}title"), title)
                    self.assertEqual(props.findtext("{*}language"), language)
                    self.assertEqual(sum(bool(re.fullmatch(r"ppt/slides/slide\d+\.xml", name)) for name in deck.namelist()), 11)
                    sections = re.split(r"^## \d+\s+", script, flags=re.MULTILINE)[1:]
                    self.assertEqual(len(sections), 11)
                    pages = []
                    for number, section in enumerate(sections, 1):
                        slide = ET.fromstring(deck.read(f"ppt/slides/slide{number}.xml"))
                        notes = ET.fromstring(deck.read(f"ppt/notesSlides/notesSlide{number}.xml"))
                        page = " ".join(" ".join(text_of(slide)).split())
                        pages.append(page)
                        if number == 1:
                            self.assertIn(title, page)
                            self.assertIn(subtitle, page)
                            self.assertIsNotNone(slide.find(".//{*}pic"))
                        if number in (3, 7):
                            self.assertGreaterEqual(len(slide.findall(".//{*}cxnSp")), 2)
                        if number in (4, 6, 8):
                            self.assertIsNotNone(slide.find(".//{*}tbl"))
                        paragraphs = text_of(notes)
                        self.assertEqual(paragraphs[0], "Notes")
                        self.assertIn("Sources", paragraphs)
                        self.assertTrue(any("protocol/" in t or "docs/" in t for t in paragraphs))
                        self.assertGreaterEqual(len(notes.findall(".//{*}buChar")), 2)
                        for item in paragraphs:
                            if item not in ("Notes", "Sources"):
                                self.assertIn(item, section)
                    for slide, terms in (
                        (2, ("小林", "新地址", "量子计算", "授权") if language == "zh-CN"
                         else ("Lin", "new address", "quantum computers", "approval")),
                        (4, ("v1", "Paymaster", "Iara")),
                        (5, ("已有账户", "活动", "名单", "预算", "名额", "每地址", "其他合约", "动态")
                         if language == "zh-CN" else
                         ("existing account", "campaign", "list", "budget", "slots", "per address",
                          "another contract", "dynamic")),
                        (6, ("18 GAS", "0 GAS")),
                        (7, ("交易编号",) if language == "zh-CN" else ("transaction ID",)),
                        (8, ("四节点", "自付", "不扣费") if language == "zh-CN"
                         else ("four nodes", "self-payment", "no fee")),
                        (10, ("守护人", "助记词") if language == "zh-CN" else ("guardian", "recovery phrase")),
                        (11, ("主网",) if language == "zh-CN" else ("mainnet",)),
                    ):
                        for term in terms:
                            self.assertIn(term.casefold(), pages[slide - 1].casefold())

    def test_sponsor_balance_and_quotas_follow_public_receipts(self):
        data = json.loads((DOCS / "engineering/NEO-EXPRESS-PAYMASTER.json").read_bytes())
        self.assertEqual(data["consensusNodes"], 4)
        before, refused, after = data["observations"][:3]
        self.assertEqual([row["outcome"] for row in (before, refused, after)], ["HALT", "Invalid", "HALT"])
        self.assertEqual(int(before["payerGas"]) - int(after["payerGas"]), 600_000_000)
        for field in ("payerGas", "sourceGas", "budget", "count"):
            self.assertEqual(before[field], refused[field])
        expected = [[format(Decimal(row[k]) / 100_000_000, "f") for k in ("sourceGas", "payerGas", "budget")]
                    + [str(row["count"])] for row in (before, refused, after)]
        for language, *_ in EDITIONS:
            with ZipFile(DOCS / f"Neo-SmartAccount-PQ-Operations-{language}.pptx") as deck:
                slide = ET.fromstring(deck.read("ppt/slides/slide6.xml"))
                rows = slide.findall(".//{*}tbl/{*}tr")
                numbers = [["".join(text_of(cell)) for cell in row.findall("{*}tc")[1:]] for row in rows[1:]]
                self.assertEqual(numbers, expected)
                for term in ("2 GAS", "1 GAS", "6 GAS"):
                    self.assertIn(term, " ".join(text_of(slide)))

    def test_application_quota_is_per_signing_address(self):
        source = "engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json"
        data = json.loads((DOCS / source).read_bytes())
        self.assertEqual(data["consensusNodes"], 4)
        self.assertEqual(data["application"]["perUser"], 2)
        stages = {r["stage"]: r for r in data["observations"]}
        for name in ("unlisted-signer", "wrong-campaign"):
            result = stages[name]
            self.assertEqual((result["outcome"], int(result["budget"]), result["count"]),
                             ("Invalid", 1_800_000_000, 3))
        requests = [stages[s] for s in ("first-use", "second-use", "limit-reached", "other-signer")]
        self.assertEqual([r["signer"] for r in requests], [0, 0, 0, 1])
        self.assertEqual([r["outcome"] for r in requests], ["HALT", "HALT", "Invalid", "HALT"])
        self.assertEqual(len({r["planId"] for r in requests}), 1)
        for field in ("payerGas", "budget", "count", "claims"):
            self.assertEqual(requests[1][field], requests[2][field])
        expected = [[str(v) for v in r["claims"][:2]]
                    + [format(Decimal(r["budget"]) / 100_000_000, "f"), str(r["count"])] for r in requests]
        for language, *_ in EDITIONS:
            with self.subTest(language=language), ZipFile(
                    DOCS / f"Neo-SmartAccount-PQ-Operations-{language}.pptx") as deck:
                slide = ET.fromstring(deck.read("ppt/slides/slide8.xml"))
                rows = slide.findall(".//{*}tbl/{*}tr")[1:]
                cells = [["".join(text_of(c)) for c in row.findall("{*}tc")] for row in rows]
                self.assertEqual([r[2:] for r in cells], expected)
                self.assertEqual([r[0][0] for r in cells], list("AAAB"))
                self.assertIn("拒绝" if language == "zh-CN" else "Rejected", cells[2][1])
                notes = ET.fromstring(deck.read("ppt/notesSlides/notesSlide8.xml"))
                self.assertIn(source, " ".join(text_of(notes)))
