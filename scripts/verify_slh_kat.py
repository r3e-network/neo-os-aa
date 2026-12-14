#!/usr/bin/env python3
"""Rebuild the public SLH-DSA startup vector offline using OpenSSL alone."""
import hashlib
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[1]
VECTOR = ROOT / "contracts/native/SmartAccount/SlhDsaSha2128s.kat"
KEY_SIZE = 32
SIGNATURE_SIZE = 7856


def require_version(version: bytes) -> None:
    match = re.match(rb"OpenSSL (\d+)\.(\d+)\.", version)
    if not match or tuple(map(int, match.groups())) < (3, 5):
        raise ValueError("OpenSSL 3.5 or newer is required. Set OPENSSL to the executable path.")


def check_rejection(result: subprocess.CompletedProcess) -> None:
    if result.returncode != 1 or result.stdout.strip() != b"Signature Verification Failure":
        raise ValueError("OpenSSL did not explicitly reject the tampered signature")


def verify(executable: str, vector: bytes) -> None:
    if len(vector) != KEY_SIZE + SIGNATURE_SIZE:
        raise ValueError(f"expected {KEY_SIZE + SIGNATURE_SIZE} vector bytes, got {len(vector)}")
    scratch = Path(tempfile.gettempdir()).resolve()
    if scratch.is_relative_to(ROOT):
        raise ValueError("select a system temporary directory outside the checkout")
    path = shutil.which(executable)
    if not path:
        raise FileNotFoundError(f"cannot find {executable}. Set OPENSSL to the executable path.")
    openssl = Path(path).resolve()
    with tempfile.TemporaryDirectory(prefix="neo-slh-", dir=scratch) as directory:
        work = Path(directory)

        def run(*args: str, check: bool = True) -> subprocess.CompletedProcess:
            return subprocess.run([openssl, *args], cwd=work, stdin=subprocess.DEVNULL,
                                  capture_output=True, check=check, timeout=60)

        require_version(run("version").stdout)
        # Public test input only. No node key or wallet data is used.
        run("genpkey", "-algorithm", "SLH-DSA-SHA2-128s", "-pkeyopt",
            "hexseed:" + bytes(range(48)).hex(), "-out", "test.pem")
        public = run("pkey", "-in", "test.pem", "-pubout", "-outform", "DER").stdout
        if public[-KEY_SIZE:] != vector[:KEY_SIZE]:
            raise ValueError("derived public key differs from the startup vector")
        (work / "public.der").write_bytes(public)
        (work / "digest").write_bytes(hashlib.sha256(b"NeoSmartAccount/StartupSelfCheck").digest())
        signed = run("pkeyutl", "-sign", "-rawin", "-inkey", "test.pem", "-in", "digest",
                     "-pkeyopt", "deterministic:1").stdout
        signature = vector[KEY_SIZE:]
        if signed != signature:
            raise ValueError("rebuilt signature differs from the startup vector")
        verify_args = ("pkeyutl", "-verify", "-rawin", "-pubin", "-inkey", "public.der",
                       "-keyform", "DER", "-in", "digest", "-sigfile", "signature")
        target = work / "signature"
        target.write_bytes(signature)
        run(*verify_args)
        target.write_bytes(bytes([signature[0] ^ 1]) + signature[1:])
        check_rejection(run(*verify_args, check=False))


def main() -> int:
    try:
        vector = VECTOR.read_bytes()
        verify(os.environ.get("OPENSSL", "openssl"), vector)
    except (OSError, ValueError, subprocess.SubprocessError) as exc:
        print(f"SLH-DSA startup vector failed — {exc}", file=sys.stderr)
        return 1
    print(f"SLH-DSA startup vector verified, {len(vector)} bytes, SHA-256 {hashlib.sha256(vector).hexdigest()}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
