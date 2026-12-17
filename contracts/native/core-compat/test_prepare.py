"""Integration checks for a local clone containing the pinned public Neo commit."""

import argparse
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

import prepare


class ExportTests(unittest.TestCase):
    source: Path

    def setUp(self):
        work = tempfile.TemporaryDirectory()
        self.addCleanup(work.cleanup)
        self.output = Path(work.name) / "export"

    def test_exact_public_tree_and_reviewed_change_set(self):
        completed = subprocess.run([sys.executable, "-B", str(prepare.ROOT / "prepare.py"),
                                    "--source", str(self.source), "--output", str(self.output)],
                                   check=True, text=True, stdout=subprocess.PIPE)
        self.assertIn(str(self.output.resolve()), completed.stdout)
        self.assertFalse((self.output / ".git").exists())
        self.assertTrue((self.output / ".editorconfig").is_file())
        self.assertTrue((self.output / "tests/.editorconfig").is_file())
        license_text = (self.output / "LICENSE").read_text(encoding="utf-8")
        normalized = "\n".join(line.rstrip() for line in license_text.rstrip().splitlines()) + "\n"
        self.assertEqual(normalized, (prepare.ROOT / "LICENSE").read_text(encoding="utf-8"))
        # Compare every exported source, including files that are unchanged by the patches.
        expected = subprocess.check_output([
            "git", "--no-replace-objects", "ls-tree", "-r", prepare.COMMIT, "--", *prepare.PATHS,
        ], cwd=self.source).decode().splitlines()
        baseline = {path: info.split()[2] for info, path in (line.split("\t", 1) for line in expected)}
        exported = sorted(p.relative_to(self.output).as_posix() for p in self.output.rglob("*") if p.is_file())
        self.assertFalse(set(baseline) - set(exported))
        hashes = subprocess.check_output(["git", "hash-object", "--no-filters", "--stdin-paths"],
                                         cwd=self.output, input="".join(f"{p}\n" for p in exported).encode())
        changed = {path for path, blob in zip(exported, hashes.decode().splitlines(), strict=True)
                   if baseline.get(path) != blob}
        self.assertEqual(changed, {
            "src/Neo/Hardfork.cs", "src/Neo/Ledger/Blockchain.cs",
            "src/Neo/Network/P2P/Payloads/Witness.cs", "src/Neo/Network/P2P/TaskManager.cs",
            "src/Neo/SmartContract/ApplicationEngine.cs", "src/Neo/SmartContract/Native/ContractManagement.cs",
            "src/Neo/SmartContract/Native/CryptoLib.UovIsPkc.cs", "src/Neo/SmartContract/Native/LedgerContract.cs",
            "src/Neo/SmartContract/Native/NeoToken.cs", "src/Neo/SmartContract/Native/PolicyContract.cs",
            "src/Neo/Targets/UovIsPkc.targets",
            "tests/Neo.UnitTests/Ledger/UT_Blockchain_ImplicitWitness.cs",
            "tests/Neo.UnitTests/Network/P2P/Payloads/UT_Header_ImplicitWitness.cs",
            "tests/Neo.UnitTests/Network/P2P/Payloads/UT_Transaction.cs",
            "tests/Neo.UnitTests/Network/P2P/Payloads/UT_Witness.cs",
            "tests/Neo.UnitTests/Network/P2P/UT_TaskManager_HeaderStall.cs",
        })
        targets = (self.output / "src/Neo/Targets/UovIsPkc.targets").read_text(encoding="utf-8")
        self.assertIn("rustup run $(UovIsPkcToolchain) cargo", targets)
        self.assertIn("stable-x86_64-pc-windows-msvc", targets)
        self.assertIn("EnvironmentVariables=\"RUSTC=$(UovIsPkcRustc)\"", targets)

    def test_existing_output_and_source_are_untouched(self):
        self.output.mkdir()
        marker = self.output / "keep"
        marker.write_bytes(b"existing")
        with self.assertRaises(FileExistsError):
            prepare.export(self.source, self.output)
        self.assertEqual(list(self.output.iterdir()), [marker])
        self.assertEqual(marker.read_bytes(), b"existing")
        with self.assertRaises(ValueError):
            prepare.export(self.source, self.source / "nested-output")

    def test_missing_commit_does_not_publish_a_tree(self):
        empty = self.output.parent / "empty"
        subprocess.run(["git", "init", "-q", str(empty)], check=True)
        with self.assertRaises(subprocess.CalledProcessError):
            prepare.export(empty, self.output)
        self.assertFalse(self.output.exists())

    def test_modified_patch_is_rejected(self):
        patch = self.output.with_suffix(".patch")
        patch.write_bytes((prepare.ROOT / "iara.patch").read_bytes() + b"\n")
        with self.assertRaisesRegex(ValueError, "SHA-256"):
            prepare.checked_patch(patch, prepare.PATCHES["iara.patch"])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, required=True)
    ExportTests.source = parser.parse_args().source.resolve()
    unittest.main(argv=[__file__])
