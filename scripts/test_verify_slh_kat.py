"""Offline tests for the independent OpenSSL startup-vector check."""
import contextlib
import hashlib
import io
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parent))
import verify_slh_kat as kat  # noqa: E402


class StartupVectorTests(unittest.TestCase):
    def test_version_boundary(self):
        for version in (b"OpenSSL 3.4.9", b"LibreSSL 3.9.1", b""):
            with self.subTest(version=version), self.assertRaisesRegex(ValueError, "OpenSSL 3.5"):
                kat.require_version(version)
        kat.require_version(b"OpenSSL 3.5.0 8 Apr 2025")
        kat.require_version(b"OpenSSL 4.0.0")

    def test_wrong_length_is_rejected_before_running_openssl(self):
        for size in (0, 7887, 7889):
            with self.subTest(size=size), self.assertRaisesRegex(ValueError, "7888"):
                kat.verify("missing-openssl", bytes(size))

    def test_temporary_keys_cannot_be_created_inside_checkout(self):
        with patch.object(tempfile, "gettempdir", return_value=str(kat.ROOT / "tmp")):
            with self.assertRaisesRegex(ValueError, "temporary directory"):
                kat.verify("missing-openssl", bytes(7888))

    def test_provider_errors_do_not_count_as_signature_rejection(self):
        for code, output in ((0, b"Signature Verified Successfully"), (1, b""), (2, b"Signature Verification Failure")):
            with self.subTest(code=code, output=output), self.assertRaisesRegex(ValueError, "tampered"):
                kat.check_rejection(subprocess.CompletedProcess([], code, output))

    def test_missing_executable_has_a_nonzero_exit(self):
        errors = io.StringIO()
        with patch.dict(os.environ, OPENSSL="no-such-openssl-kat"), contextlib.redirect_stderr(errors):
            self.assertEqual(kat.main(), 1)
        self.assertIn("no-such-openssl-kat", errors.getvalue())


class OpenSslTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        # A deliberately configured checker must fail loudly if unavailable.
        cls.openssl = os.environ.get("OPENSSL") or shutil.which("openssl")
        if "OPENSSL" not in os.environ:
            if cls.openssl is None:
                raise unittest.SkipTest("OpenSSL 3.5+ unavailable")
            version = subprocess.check_output([cls.openssl, "version"], timeout=10)
            try:
                kat.require_version(version)
            except ValueError as exc:
                raise unittest.SkipTest(str(exc)) from exc

    def test_rebuild_and_verify_without_modifying_the_vector(self):
        before = kat.VECTOR.read_bytes()
        self.assertEqual(hashlib.sha256(before).hexdigest(), "133db3eb9b20a447e47f46062d19f70b62787e2572844fe7f0318219963e564f")
        with tempfile.TemporaryDirectory() as directory, patch.object(tempfile, "gettempdir", return_value=directory):
            with contextlib.redirect_stdout(io.StringIO()) as output:
                self.assertEqual(kat.main(), 0)
            self.assertIn(hashlib.sha256(before).hexdigest(), output.getvalue())
            self.assertEqual(list(Path(directory).iterdir()), [])
        self.assertEqual(kat.VECTOR.read_bytes(), before)

    def test_rebuilt_bytes_reject_an_altered_key_or_signature(self):
        for offset, message in ((0, "public key"), (-1, "signature")):
            altered = bytearray(kat.VECTOR.read_bytes())
            altered[offset] ^= 1
            with self.subTest(offset=offset), self.assertRaisesRegex(ValueError, message):
                kat.verify(self.openssl, bytes(altered))
