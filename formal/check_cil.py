"""Compare a Release Neo.dll with the CIL arithmetic proved by Coq."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

if __package__:
    from . import verify
else:
    import verify

ROOT = verify.ROOT
READER = ROOT / "read_cil.ps1"
# CIL signatures, locals, stack lower bound, total bytes, verified call
# location and its relocation in the interpreter. No other bytes change.
METHODS = {
    "MatchesQuorum": ("quorum_il", "000302070808", "", 3, 20,
                      9, "System.Numerics.BitOperations.PopCount/00010809", 1),
    "DataPushSize": ("push_il", "00010808", "", 3, 26, None, "", None),
    "ComputeEffectiveTimelockBlocks": ("clock_il", "0002090909", "0702090B", 2, 42,
                                       35, "System.Math.Max/00020B0B0B", 0),
}


def extract(image):
    digest = hashlib.sha256(image.read_bytes()).hexdigest()
    shell = os.environ.get("PWSH", "pwsh")

    def host_path(path):
        if os.name != "nt" and shell.lower().endswith(".exe"):
            return subprocess.check_output(["wslpath", "-w", str(path.resolve())], text=True, timeout=15).strip()
        return str(path.resolve())

    command = [shell, "-NoProfile", "-NonInteractive", "-File", host_path(READER), "-Image", host_path(image)]
    result = subprocess.run(command, capture_output=True, timeout=60)
    verify.require(result.returncode == 0, result.stderr.decode(errors="replace") or "PE reader failed")
    data = json.loads(result.stdout, object_pairs_hook=verify.unique_object)
    verify.require(data["imageSha256"] == digest, "Image changed while reading CIL")
    return data


def examples(data):
    methods = data["methods"]
    verify.require(set(methods) == set(METHODS), "Incomplete CIL inventory")
    lines = ["From Coq Require Import Lists.List.", "Require Import SmartAccountCil.", "Import ListNotations."]
    for name, (code, sig, locals_sig, stack, size, offset, call, relocation) in METHODS.items():
        method = methods[name]
        raw = bytearray.fromhex(method["il"])
        verify.require(method["signature"] == sig and method["locals"] == locals_sig
                       and method["maxStack"] >= stack and method["call"] == call and len(raw) == size,
                       f"Unsupported CIL layout for {name}")
        if offset is not None:
            verify.require(raw[offset] == 40 and raw[offset + 4] == 10, f"Unexpected MemberRef in {name}")
            raw[offset + 1:offset + 5] = relocation.to_bytes(4, "little")
        octets = "; ".join(map(str, raw))
        lines += [f"Example image_{name} : [{octets}] = {code}.",
                  "Proof. reflexivity. Qed.", f"Print Assumptions image_{name}."]
    return "\n".join(lines) + "\n"


def sources():
    snapshot = verify.snapshot(ROOT.parent)
    return {Path(module).stem: snapshot[f"formal/{module}"].decode("utf-8")
            for module in (verify.MODEL, verify.JOINT)} | {
        "SmartAccountCil": (ROOT / "coq/SmartAccountCil.v").read_text(encoding="utf-8")}


def prove(models, witness, logs):
    coqc = os.environ.get("COQC", "coqc")
    checker = os.environ.get("COQCHK", "coqchk")
    modules = dict(models, CompiledImage=witness)
    with tempfile.TemporaryDirectory() as temp:
        base = Path(temp)
        for module, source in modules.items():
            names = verify.assumptions_to_audit(source)
            path = base / f"{module}.v"
            path.write_text(source, encoding="utf-8")
            log = logs / f"{module}.log"
            result = verify.run([coqc, "-q", path.name], base, log)
            verify.require(result.returncode == 0 and "Axioms:" not in result.stdout
                           and result.stdout.splitlines().count("Closed under the global context") == len(names),
                           f"Failed {module} proof or assumption check, see {log}")
        result = verify.run([checker, "-silent", *modules], base, logs / "coqchk.log")
        verify.require(result.returncode == 0, "CIL kernel check failed, see coqchk.log")
    return list(modules)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("image", type=Path)
    parser.add_argument("--output", type=Path, default=ROOT / ".runs/cil")
    args = parser.parse_args(argv)
    out = args.output.resolve()
    out.mkdir(parents=True, exist_ok=True)
    receipt = out / "cil-result.json"
    report = dict(schema="sa-cil-arithmetic/v1", implementationVerified=False,
                  releaseGatePassed=False, cilChecksPassed=False)
    receipt.write_text(json.dumps(report) + "\n", encoding="utf-8")
    try:
        models = sources()
        data = extract(args.image)
        witness = examples(data)
        (out / "CompiledImage.v").write_text(witness, encoding="utf-8")
        modules = prove(models, witness, out)
        verify.require(models == sources() and data == extract(args.image), "Inputs changed during checking")
        report.update(data, profileDigest=verify.PROFILE_DIGEST, cilChecksPassed=True, kernelModules=modules,
                      proofs=verify.assumptions_to_audit(models["SmartAccountCil"]),
                      modelSha256={k: hashlib.sha256(v.encode()).hexdigest() for k, v in models.items()})
        print(f"PASS: compiled arithmetic for {len(METHODS)} methods, implementation gate OPEN")
        return 0
    except (ValueError, OSError, subprocess.SubprocessError, KeyError, TypeError) as error:
        report["failure"] = str(error)
        print(f"FAIL: {error}", file=sys.stderr)
        return 1
    finally:
        receipt.write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    sys.exit(main())
