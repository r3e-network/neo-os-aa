"""Check the joint presentation against the published wire fixture, offline."""
import hashlib
import json
from pathlib import Path
import re
import unittest
from xml.etree import ElementTree as ET
from zipfile import ZipFile


ROOT = Path(__file__).resolve().parents[2]
DECK = ROOT / "docs/Neo-SmartAccount-PQ-Protocol-Design-zh-CN.pptx"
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
    @classmethod
    def setUpClass(cls):
        with ZipFile(DECK) as package:
            if package.testzip() is not None:
                raise ValueError("Damaged presentation part")
            count = sum(bool(re.fullmatch(r"ppt/slides/slide\d+\.xml", n)) for n in package.namelist())
            cls.slides, cls.notes = [], []
            for number in range(1, count + 1):
                for nodes, name in ((cls.slides, "slide"), (cls.notes, "notesSlide")):
                    nodes.append(ET.fromstring(package.read(f"ppt/{name}s/{name}{number}.xml")))
        cls.content = "\n".join(cls.text(page) for page in cls.slides)

    @staticmethod
    def text(page):
        return " ".join(part.text or "" for part in page.iter(DRAW + "t"))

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
