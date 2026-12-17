"""Check both editions of the technical deck against local protocol evidence."""
import hashlib
import json
from pathlib import Path
import re
import unittest
from xml.etree import ElementTree as ET
from zipfile import ZipFile


ROOT = Path(__file__).resolve().parents[2]
DECK = ROOT / "docs/Neo-SmartAccount-PQ-Protocol-Design-zh-CN.pptx"
ENGLISH = ROOT / "docs/Neo-SmartAccount-PQ-Protocol-Design-en-US.pptx"
DRAW = "{http://schemas.openxmlformats.org/drawingml/2006/main}"


def address(script_hash):
    payload = bytes([53]) + script_hash
    check = hashlib.sha256(hashlib.sha256(payload).digest()).digest()[:4]
    value = int.from_bytes(payload + check, "big")
    digits = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz"
    text = ""
    while value:
        value, index = divmod(value, 58)
        text = digits[index] + text
    return text


class JointDeck(unittest.TestCase):
    @staticmethod
    def read_deck(path):
        with ZipFile(path) as package:
            if package.testzip() is not None:
                raise ValueError("Damaged presentation part")
            props = ET.fromstring(package.read("docProps/core.xml"))
            count = sum(bool(re.fullmatch(r"ppt/slides/slide\d+\.xml", n)) for n in package.namelist())
            slides, notes = [], []
            for number in range(1, count + 1):
                for nodes, name in ((slides, "slide"), (notes, "notesSlide")):
                    nodes.append(ET.fromstring(package.read(f"ppt/{name}s/{name}{number}.xml")))
        return props, slides, notes

    @classmethod
    def setUpClass(cls):
        props, cls.slides, cls.notes = cls.read_deck(DECK)
        cls.title = props.findtext("{http://purl.org/dc/elements/1.1/}title")
        cls.content = "\n".join(cls.text(page) for page in cls.slides)

    @staticmethod
    def text(page):
        return " ".join(part.text or "" for part in page.iter(DRAW + "t"))

    def data_cells(self, page):
        table = page.find(".//" + DRAW + "tbl")
        self.assertIsNotNone(table)
        return [[self.text(c) for c in row.findall(DRAW + "tc")[1:]]
                for row in table.findall(DRAW + "tr")[1:]]

    def test_account_and_size(self):
        case = json.loads((ROOT / "tests/fixtures/sa-registered-key.json").read_bytes())
        ids = []
        for stage in ("opening", "payment", "rotation", "rotatedPayment"):
            tx = bytes.fromhex(case[stage])
            script = tx[-60:]
            self.assertEqual(tx[-61], 60)
            self.assertEqual(script[:2].hex(), "0c14")
            self.assertEqual(script[2:22].hex(), case["accountId"])
            self.assertEqual(script[22:35], bytes.fromhex("12c0150c06") + b"verify" + bytes.fromhex("0c14"))
            self.assertEqual(script[55:].hex(), "41627d5b52")
            ids.append(hashlib.new("ripemd160", hashlib.sha256(script).digest()).digest())
            self.assertIn(f"{len(tx):,}", self.content)
        self.assertEqual(set(ids), {bytes.fromhex(case["receivingAddress"])})
        self.assertIn(address(ids[0]), self.content)

    def test_presentation(self):
        self.assertGreaterEqual(len(self.slides), 16)
        for page, notes in zip(self.slides, self.notes):
            self.assertTrue(self.text(page).strip())
            self.assertIn("依据", self.text(notes))
        for term in ("SmartAccount.verify", "ML-DSA-65", "secp256r1", "60 B", "门限", "会话", "恢复", "主网"):
            self.assertIn(term, self.content)
        self.assertGreaterEqual(sum(page.find(".//" + DRAW + "tbl") is not None for page in self.slides), 3)
        self.assertTrue(any(page.find(".//{*}cxnSp") is not None for page in self.slides))

    def test_account_lifecycle_and_settlement(self):
        self.assertEqual(len(self.slides), 22)
        self.assertEqual(self.title, "Neo N3 的后量子时代账户系统")
        self.assertIn(self.title, self.text(self.slides[0]))
        self.assertIn("小林", self.text(self.slides[1]))
        for term in ("单钥", "门限", "会话", "SmartAccount.verify", "恢复", "ML-DSA-65"):
            self.assertIn(term, self.text(self.slides[2]))
        for term in ("0C 14", "12 C0 15", "verify", "41 62 7D 5B 52", "accountId", "core20"):
            self.assertIn(term, self.text(self.slides[4]))
        for page in (3, 10, 12):
            self.assertIsNotNone(self.slides[page - 1].find(".//{*}cxnSp"))
        for term in ("v1", "逐笔签名", "Paymaster", "Iara", "无需逐笔签名", "0x05"):
            self.assertIn(term, self.text(self.slides[8]))
        for term in ("0C 01 05", "65 B", "105 B"):
            self.assertIn(term, self.text(self.notes[8]))
        for term in ("隔离快照", "完整候选块", "HALT", "AccountCreated", "Transfer", "ASSERT", "FAULT"):
            self.assertIn(term, self.text(self.notes[9]))
        for notes in self.notes[8:10]:
            self.assertIn("protocol/neps/nep-smartaccount-paymaster.md", self.text(notes))
        report = json.loads((ROOT / "docs/engineering/NEO-EXPRESS-PAYMASTER.json").read_bytes())
        rows = report["observations"][:3]
        self.assertEqual([row["stage"] for row in rows], ["opening", "insufficient-source", "retry"])
        cells = self.data_cells(self.slides[10])
        for row, rendered in zip(rows, cells, strict=True):
            money = int(row["payerGas"])
            self.assertEqual(rendered, [str(int(row["sourceGas"]) // 10**8),
                                        f"{money // 10**8}.{money % 10**8:08d}",
                                        str(int(row["budget"]) // 10**8), str(row["count"])])
        self.assertIn("重签", self.text(self.slides[10]))
        self.assertIn(f'第 {report["rebuild"]["height"]} 块', self.text(self.slides[11]))
        self.assertIn("四节点", self.text(self.slides[14]))
        self.assertIn("互操作样本", self.text(self.slides[15]))
        self.assertIn("守护人", self.text(self.slides[19]))

    def test_paymaster_actions_and_targeted_migration(self):
        archive = ROOT / "docs/engineering"
        actions = json.loads((archive / "NEO-EXPRESS-PAYMASTER-APPLICATION.json").read_bytes())
        transfers = json.loads((archive / "NEO-EXPRESS-PAYMASTER-TARGETED.json").read_bytes())
        self.assertEqual((actions["consensusNodes"], transfers["consensusNodes"]), (4, 4))
        self.assertNotEqual(actions["genesisHash"], transfers["genesisHash"])
        self.assertEqual(actions["neoAssemblySha256"], transfers["neoAssemblySha256"])
        opening = bytes.fromhex(transfers["targeted"]["terms"])
        self.assertEqual((opening[0], len(opening)), (0xC2, 173))
        self.assertEqual([r["outcome"] for r in transfers["observations"]], ["Invalid"] * 3 + ["HALT"] * 2)
        application = actions["application"]
        terms = bytes.fromhex(application["plans"][1]["terms"])
        self.assertEqual((terms[0], len(terms), int.from_bytes(terms[55:59], "little")), (0x83, 108, 2))
        self.assertEqual(terms[59:68], b"\x05claim\x02\x07\x01")
        rows = actions["observations"][-4:]
        self.assertEqual([r["stage"] for r in rows], ["first-use", "second-use", "limit-reached", "other-signer"])
        expected = [[str(a), str(b), str(int(row["budget"]) // 10**8), str(row["count"])]
                    for row in rows for a, b, _ in [row["claims"]]]
        self.assertEqual(expected, [["1", "0", "12", "2"], ["2", "0", "6", "1"],
                                    ["2", "0", "6", "1"], ["2", "1", "0", "0"]])
        for deck in (DECK, ENGLISH):
            with self.subTest(language=deck.stem):
                _, slides, notes = self.read_deck(deck)
                opening, plans, usage = [self.text(slide) for slide in slides[7:10]]
                self.assertIn("0xC2", opening)
                self.assertIn("NEO-EXPRESS-PAYMASTER-TARGETED.json", self.text(notes[7]))
                for term in ("0x03", "0x83", "claim", "07 01", "18 GAS", "0x05"):
                    self.assertIn(term, plans)
                details = self.text(notes[8]) + self.text(notes[9])
                for term in ("NEO-EXPRESS-PAYMASTER-APPLICATION.json", "PAYMASTER-SCOPES.md",
                             "deploymentId", "updateCounter", "perUser", "0x0B", "Runtime.LoadScript",
                             "hasUsedFeePlan", "52.57859234", "34.57859234"):
                    self.assertIn(term, details)
                for word in (("签名地址", "拒绝", "不扣费") if deck == DECK else
                             ("address", "rejected", "no fee")):
                    self.assertIn(word, usage.lower())
                self.assertEqual(self.data_cells(slides[9]), expected)

    def test_rotation_and_algorithm_status(self):
        evidence = json.loads((ROOT / "docs/engineering/NEO-EXPRESS-PQ-ROTATION.json").read_bytes())
        rotation = self.text(self.slides[14])
        self.assertIn(evidence["proxy"], rotation)
        self.assertEqual(evidence["consensusNodes"], 4)
        self.assertEqual([r["epoch"] for r in evidence["results"]], [1, 2, 2])
        for row in evidence["results"]:
            self.assertIn(f'第 {row["height"]} 块', rotation)
            self.assertEqual(row["custodyScheme"], 4)
            self.assertEqual(row["vmState"], "HALT")
        states = self.text(self.slides[16])
        for term in ("状态码", "01 可用  Active", "02 退役中  Retiring", "00 未启用  Inactive"):
            self.assertIn(" ".join(term.split()), " ".join(states.split()))

    def check_script(self, deck, slides, speaker_notes, separator):
        script = deck.with_suffix(".script.md").read_text(encoding="utf-8")
        sections = re.split(r"(?m)^## ", script)[1:]
        self.assertEqual(len(sections), len(slides))
        for i, (section, page, notes) in enumerate(zip(sections, slides, speaker_notes, strict=True), 1):
            heading, _, speech = section.partition("\n\n")
            self.assertTrue(heading.startswith(f"{i}{separator}"))
            title = heading.split(separator, 1)[1]
            self.assertIn("".join(title.split()), "".join(self.text(page).split()))
            self.assertIn("".join(self.text(notes).split()), "".join(speech.split()))

    def test_script_matches_slide_order_and_speaker_notes(self):
        self.check_script(DECK, self.slides, self.notes, "　")

    def test_english_edition(self):
        props, slides, notes = self.read_deck(ENGLISH)
        dc = "{http://purl.org/dc/elements/1.1/}"
        title = "Neo N3 Accounts in the Post-Quantum Era"
        self.assertEqual(props.findtext(dc + "title"), title)
        self.assertEqual(props.findtext(dc + "language"), "en-US")
        self.assertEqual(len(slides), 22)
        self.assertIn(title, " ".join(self.text(slides[0]).split()))
        self.check_script(ENGLISH, slides, notes, ". ")
        self.assertNotRegex(ENGLISH.with_suffix(".script.md").read_text(encoding="utf-8"), r"[\u3400-\u9fff]")
        for i, (page, note) in enumerate(zip(slides, notes, strict=True), 1):
            with self.subTest(slide=i):
                self.assertNotRegex(self.text(page) + self.text(note), r"[\u3400-\u9fff]")
                self.assertIn("Sources", self.text(note))
                self.assertRegex(self.text(note), r"\.(md|json)\b")
        for i, terms in {
                2: ("Lin", "1 GAS"),
                3: ("SmartAccount.verify", "ML-DSA-65", "Threshold", "Session"),
                5: ("0C 14", "12 C0 15", "verify", "41 62 7D 5B 52", "accountId", "core20"),
                7: ("5,263 B", "3,310 B", "1,953 B"),
                9: ("Paymaster", "v1", "0x05", "18 GAS", "Iara"),
                12: ("Block 18", "2 GAS", "3 GAS"),
                14: ("DsaTx", "DsaAdmin", "DsaGuardian", "DsaMsg"),
                16: ("5,478 B", "3,518 B", "3,678 B", "270 B", "secp256r1"),
                19: ("maxFeePerTx", "PolicyGuard"),
                20: ("1,000,000", "1,201,600", "1,403,200"),
                22: ("MainNet", "Paymaster"),
        }.items():
            for text in terms:
                self.assertIn(text, self.text(slides[i - 1]), i)
        for page in (3, 10, 12):
            self.assertIsNotNone(slides[page - 1].find(".//{*}cxnSp"))
        for term in ("HALT", "AccountCreated", "Transfer", "ASSERT", "FAULT"):
            self.assertIn(term, self.text(notes[9]))
        for i in (6, 8, 11, 14, 16, 18):
            zh, en = self.data_cells(self.slides[i - 1]), self.data_cells(slides[i - 1])
            self.assertEqual(len(zh), len(en))
            if i == 11:
                self.assertEqual(zh, en)
            elif i in (14, 16):
                self.assertEqual([r[-1] for r in zh], [r[-1] for r in en])
        for index in (4, 15):
            pattern = r"\bN[a-km-zA-HJ-NP-Z1-9]{33}\b"
            addresses = re.findall(pattern, self.text(self.slides[index - 1]))
            self.assertEqual(len(addresses), 1)
            self.assertIn(addresses[0], self.text(slides[index - 1]))
