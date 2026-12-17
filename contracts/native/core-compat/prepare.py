"""Export the pinned public Neo sources and apply the reviewed Iara compatibility changes."""

import argparse
import hashlib
import io
import os
from pathlib import Path
import subprocess
import sys
import tarfile
import tempfile

ROOT = Path(__file__).resolve().parent
COMMIT = "d1c844fc6b8981a1970668a6f590943e3ed33aba"
PATHS = (
    ".editorconfig", "LICENSE", "README.md", "neo.png", "src/Directory.Build.props",
    "src/Neo", "src/Neo.Extensions", "src/Neo.IO", "src/Neo.Json",
    "tests/.editorconfig", "tests/AssemblyInfo.cs", "tests/Neo.UnitTests",
)
PATCHES = {
    "iara.patch": "d9b4b412282e3ca63699fd26d8c94b1eba0cd67dccedf07c9d838c45ace04098",
    "tests.patch": "e070a034dbbb35e2311051d4a07e00dc4d3a7639bfa89a11a918cd72d969372a",
}


def checked_patch(path: Path, expected: str) -> bytes:
    data = path.read_bytes()
    if hashlib.sha256(data).hexdigest() != expected:
        raise ValueError(f"Unexpected SHA-256 for {path.name}")
    return data


def export(source: Path, output: Path) -> None:
    source = source.resolve(strict=True)
    output = output.parent.resolve(strict=True) / output.name
    if output.resolve().is_relative_to(source):
        raise ValueError("The export must be outside the source checkout")
    if output.exists() or output.is_symlink():
        raise FileExistsError(f"Choose a new export directory, {output} already exists")

    patches = [checked_patch(ROOT / name, digest) for name, digest in PATCHES.items()]
    archive = subprocess.check_output([
        "git", "--no-replace-objects", "archive", "--format=tar", COMMIT, "--", *PATHS,
    ], cwd=source, stderr=subprocess.PIPE, env={**os.environ, "GIT_NO_LAZY_FETCH": "1"})
    # Apply outside any enclosing checkout, including when the export is under a CI workspace.
    with tempfile.TemporaryDirectory(dir=output.parent) as work:
        staged = Path(work) / "core"
        with tarfile.open(fileobj=io.BytesIO(archive)) as files:
            files.extractall(staged, filter="data")
        env = {**os.environ, "GIT_CEILING_DIRECTORIES": work}
        for patch in patches:
            for options in (["--check"], []):
                subprocess.run(["git", "apply", *options, "-"], cwd=staged, env=env,
                               input=patch, check=True, stderr=subprocess.PIPE)
        staged.rename(output)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, required=True, help="Local Neo checkout containing " + COMMIT)
    parser.add_argument("--output", type=Path, required=True, help="New export directory in an existing parent")
    args = parser.parse_args()
    try:
        export(args.source, args.output)
    except subprocess.CalledProcessError as exc:
        sys.exit(f"Could not prepare Neo {COMMIT}. {exc.stderr.decode(errors='replace').strip()}")
    except (ValueError, OSError, tarfile.TarError) as exc:
        sys.exit(str(exc))
    print(f"Prepared Neo {COMMIT} with the Iara compatibility patches at {args.output.resolve()}")
