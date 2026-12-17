"""The pre-launch account standard exposes one verification entry point."""
from pathlib import Path
import json
import re
import unittest

ROOT = Path(__file__).resolve().parents[1]


class SingleEntry(unittest.TestCase):
    def test_fee_witness_uses_the_same_account_script(self):
        for name in ("nep-smartaccount", "nep-smartaccount-verification-script",
                     "nep-smartaccount-paymaster", "nep-smartaccount-client-interop"):
            with self.subTest(draft=name):
                draft = (ROOT / f"protocol/neps/{name}.md").read_text("utf8")
                self.assertIn("0C 01 05", draft)
                self.assertIn("HF_Iara", draft)

    def test_publication_guidance_follows_the_registry_and_key_formats(self):
        for filename in ("CHANGELOG.md", "docs/engineering/NEP-REVIEW.zh-CN.md"):
            with self.subTest(filename=filename):
                body = (ROOT / filename).read_text("utf8")
                self.assertIsNone(re.search(r"two verification scripts|两类脚本的编码", body))
        for filename in ("SA-POST-QUANTUM.md", "SA-POST-QUANTUM.zh-CN.md"):
            with self.subTest(filename=filename):
                guide = (ROOT / "docs" / filename).read_text("utf8")
                for term in ("`06`", "`07`", "`sk`", "`ref`", "48", "64"):
                    self.assertTrue(term in guide, term)

    def test_one_account_script_and_four_domains(self):
        vectors = json.loads((ROOT / "protocol/vectors.json").read_text("utf8"))
        fx = vectors["fixtures"]
        domains = ("DsaTx", "DsaAdmin", "DsaGuardian", "DsaMsg")
        self.assertTrue(all(k.startswith(domains) for k in vectors["signingDomains"]))
        self.assertTrue(all(any(k.startswith(d) for k in vectors["signingDomains"]) for d in domains))
        self.assertNotIn("nativeUnifiedVerifScriptHex", fx)
        self.assertEqual(len(bytes.fromhex(fx["smartAccountProxyScriptHex"])), 60)

    def test_one_path_across_layers(self):
        for directory, glob in (("contracts/native", "*.cs"), ("shared", "*.mjs"),
                                ("protocol/neps", "*.md"), ("sdk/js/src/native", "*.*")):
            for f in (ROOT / directory).rglob(glob):
                if "obj" in f.parts or "bin" in f.parts:
                    continue
                with self.subTest(path=str(f.relative_to(ROOT))):
                    text = f.read_text("utf8")
                    self.assertFalse(any(name in text for name in (
                        "CheckSigGeneric", "PostQuantumWitnessHeight", "pqWitnessHeight",
                        "NativeUnified", "nativeUnified", "Dnative", "Track A",
                        "CHECKSIG_GENERIC_INTEROP", "HUYAO_UNIFIED_OPCODE_FEMTO_UNITS"
                    )))


if __name__ == "__main__":
    unittest.main()
