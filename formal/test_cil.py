import contextlib
import copy
import io
import json
import os
from pathlib import Path
import shutil
import tempfile
import unittest

if __package__:
    from . import check_cil as cil
else:
    import check_cil as cil


class CilChecks(unittest.TestCase):
    def test_required_proofs(self):
        names = cil.verify.assumptions_to_audit((cil.ROOT / "coq/SmartAccountCil.v").read_text())
        for name in ("cil_quorum_exact", "cil_pq_selection", "cil_pq_iff", "cil_push_size", "cil_timelock"):
            self.assertIn(name, names)

    def test_no_receipt_on_failure(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            receipt = folder / "cil-result.json"
            receipt.write_text('{"cilChecksPassed":true}')
            with contextlib.redirect_stderr(io.StringIO()) as errors:
                self.assertEqual(cil.main([str(folder / "missing.dll"), "--output", tmp]), 1)
            self.assertIn("missing.dll", errors.getvalue())
            self.assertFalse(json.loads(receipt.read_text())["cilChecksPassed"])

    def test_release_image(self):
        image = Path(os.environ.get("SA_CIL_IMAGE", cil.ROOT.parent / "contracts/native/bin/Release/net10.0/Neo.dll"))
        if not image.exists() or not shutil.which(os.environ.get("PWSH", "pwsh")):
            self.skipTest("requires a Release overlay and PowerShell")
        manifest = cil.extract(image)
        self.assertEqual(len(manifest["methods"]), 3)
        source = cil.examples(manifest)
        self.assertEqual(len(cil.verify.assumptions_to_audit(source)), 3)
        for field, changed in (("signature", "00"), ("il", "ABCD"), ("locals", "00"),
                               ("call", "System.Math.Min"), ("maxStack", 0)):
            with self.subTest(field=field), self.assertRaisesRegex(ValueError, "MatchesQuorum"):
                bad = copy.deepcopy(manifest)
                bad["methods"]["MatchesQuorum"][field] = changed
                cil.examples(bad)
        if not all(shutil.which(os.environ.get(t, t.lower())) for t in ("COQC", "COQCHK")):
            self.skipTest("requires Coq and coqchk")
        with tempfile.TemporaryDirectory() as tmp:
            self.assertEqual(cil.main([str(image), "--output", tmp]), 0)
            result = json.loads((Path(tmp) / "cil-result.json").read_text())
            self.assertTrue(result["cilChecksPassed"])
            self.assertFalse(result["implementationVerified"])
            self.assertEqual(result["imageSha256"], manifest["imageSha256"])
            bad = copy.deepcopy(manifest)
            data = bad["methods"]["DataPushSize"]
            data["il"] = data["il"].replace("FF000000", "FE000000", 1)
            self.assertNotEqual(cil.examples(bad), source)
            with self.assertRaisesRegex(ValueError, "CompiledImage"):
                cil.prove(cil.sources(), cil.examples(bad), Path(tmp))
            self.assertIn("Unable to unify", (Path(tmp) / "CompiledImage.log").read_text())
