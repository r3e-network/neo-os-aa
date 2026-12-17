"""Check the joint release and the inputs needed for a fresh offline rebuild."""
from hashlib import sha256
from pathlib import Path, PurePosixPath
from unittest import TestCase
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[2]
DOCS = ROOT / "docs"
ARCHIVE = DOCS / "Neo-SmartAccount-PQ-Sources.zip"


def manifest(files):
    return "".join(f"{sha256(data).hexdigest()}  {name}\n"
                   for name, data in sorted(files.items())).encode()


class PublicationArchiveTest(TestCase):
    def test_sponsorship_sources_use_the_same_fork(self):
        with ZipFile(ARCHIVE) as archive:
            for source in ("docs/engineering/PAYMASTER-SCOPES.md", "formal/research/fee_sponsorship.md"):
                text = archive.read(source).decode("utf-8")
                self.assertIn("HF_Iara", text)
                self.assertNotRegex(text, r"experimental Paymaster fork|扩展需要单独激活")

    def test_source_integrity(self):
        with ZipFile(ARCHIVE) as archive:
            names = archive.namelist()
            self.assertEqual(len(names), len({name.casefold() for name in names}))
            for name in names:
                self.assertFalse(PurePosixPath(name).is_absolute())
                self.assertNotIn("..", PurePosixPath(name).parts)
                self.assertNotRegex(name, r"[:\\]")
            files = {name: archive.read(name) for name in names}
        recorded = files.pop("SHA256SUMS.txt")
        self.assertEqual(recorded, manifest(files))

    def test_joint_release(self):
        files = {p.relative_to(ROOT).as_posix(): p.read_bytes()
                 for p in DOCS.glob("Neo-SmartAccount-PQ-*")
                 if p.suffix in (".md", ".pptx", ".pdf")}
        self.assertEqual(len(files), 12)
        with ZipFile(ARCHIVE) as archive:
            self.assertEqual(archive.read("release-sha256.txt"), manifest(files))

    def test_rebuild_inputs(self):
        with ZipFile(ARCHIVE) as archive:
            for name in ("run.mjs", "en-run.mjs", "meta.py", "en-meta.py", "publish.py",
                         "en-publish.py", "opszh.mjs", "opsen.mjs", "opsmeta.py", "opspublish.py"):
                self.assertTrue(archive.read("scripts/slides/" + name))
            inputs = list(Path(__file__).parent.glob("*joint*.*"))
            inputs += [DOCS / "engineering" / name for name in (
                "NEO-EXPRESS-PAYMASTER.json", "NEO-EXPRESS-PAYMASTER-APPLICATION.json",
                "NEO-EXPRESS-PAYMASTER-TARGETED.json", "PAYMASTER-SCOPES.md")]
            inputs += list((ROOT / "protocol" / "neps").glob("*.md"))
            inputs += [ROOT / name for name in (
                "protocol/NEO_SmartAccount_Protocol.md", "protocol/profile.json",
                "protocol/smartaccount-native.abi.json", "protocol/vectors.json",
                "formal/research/fee_sponsorship.md",
                "contracts/native/Runtime/PaymasterCandidate.cs",
                "contracts/native/SmartAccount/SmartAccount.FeeWitness.cs",
                "tests/SmartAccount.Native.Tests/UT_FeeScopes.cs", "tests/localchain/PAYMASTER.md",
                "docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md")]
            for path in inputs:
                name = path.relative_to(ROOT).as_posix()
                with self.subTest(name=name):
                    self.assertEqual(sha256(archive.read(name).replace(b"\r\n", b"\n")).digest(),
                                     sha256(path.read_bytes().replace(b"\r\n", b"\n")).digest(), name)
