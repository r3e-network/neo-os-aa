"""Build only the portable p324_3 provider from the pinned third-round archive."""

import hashlib
import os
import platform
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import urllib.request
import zipfile

COMMIT = "6d017708db403bf83977fa70770fc4f7f9e9ff21"
ARCHIVE_SHA256 = "95308dd39f618e19ff8c9334989426f958a56e3dd64b829906e35c089865d07f"
URL = f"https://codeload.github.com/SQISign/the-sqisign/zip/{COMMIT}"


def unpack(folder: Path) -> Path:
    archive = Path(os.environ.get("SQISIGN_ARCHIVE", folder.parent / f"{COMMIT}.zip"))
    if not archive.exists() and "SQISIGN_ARCHIVE" not in os.environ:
        downloaded = folder / "download.zip"
        with urllib.request.urlopen(URL, timeout=60) as response, downloaded.open("wb") as out:
            shutil.copyfileobj(response, out)
        downloaded.replace(archive)
    with archive.open("rb") as source:
        if hashlib.sha256(source.read()).hexdigest() != ARCHIVE_SHA256:
            raise ValueError(f"Unexpected SQIsign archive SHA-256 in {archive}")
        source.seek(0)
        with zipfile.ZipFile(source) as package:
            package.extractall(folder)
    return folder / f"the-sqisign-{COMMIT}"


def build(output: Path) -> None:
    if sys.byteorder != "little" or sys.maxsize <= 2**32:
        raise RuntimeError("SQIsign requires a little-endian 64-bit build host")
    compiler = os.environ.get("CC", "clang" if sys.platform == "win32" else "cc")
    arch = {"x86_64": "AMD64", "amd64": "AMD64", "arm64": "ARM64", "aarch64": "ARM64"}
    cpu = arch[platform.machine().lower()]
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as work:
        folder = Path(work)
        root = unpack(folder)
        includes = ["include", "src/common/generic/include", "src/precomp/ref/p324_3/include"]
        includes += ["src/quaternion/ref/lvlx/internal_quaternion_headers", "src/quaternion/ref/lvlx/lll"]
        includes += [str(p.relative_to(root)) for p in sorted(root.glob("src/*/ref/include"))]
        sources = ["src/sqisign.c", str(Path(__file__).with_name("validate.c").resolve())]
        sources += [f"src/common/generic/{name}.c" for name in ("fips202", "mem", "prng", "randombytes_system")]
        for mask in ("src/*/ref/lvlx/*.c", "src/*/ref/p324_3/*.c", "src/quaternion/ref/lvlx/lll/*.c"):
            sources.extend(str(p.relative_to(root)) for p in sorted(root.glob(mask))
                           if not p.name.startswith("lll_ct_"))
        flags = ["-O2", "-std=gnu11", "-DNDEBUG", "-DSQISIGN_BUILD_TYPE_REF", "-DSQISIGN_GF_IMPL_REF",
                 "-DSQISIGN_VARIANT=p324_3", "-DRADIX_64", "-DHAVE_UINT128", "-DENABLE_SIGN",
                 "-DRANDOMBYTES_SYSTEM", f"-DTARGET_{cpu}", "-fno-strict-aliasing", "-fvisibility=hidden"]
        flags += ["-shared", "-static-libgcc", "-Wl,--no-insert-timestamp"] if sys.platform == "win32" else [
            "-dynamiclib" if sys.platform == "darwin" else "-shared", "-fPIC"]
        native = folder / output.name
        subprocess.run([compiler, *flags, *("-I" + inc for inc in includes), *sources,
                        "-o", str(native), "-lm"], cwd=root, check=True)
        for name in ("LICENSE", "NOTICE"):
            shutil.copyfile(root / name, output.parent / f"SQIsign.{name}")
        native.replace(output)


if __name__ == "__main__":
    build(Path(sys.argv[1]).resolve())
