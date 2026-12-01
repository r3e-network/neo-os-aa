"""Fail-closed tests for the CI evidence boundary; no compilation or network."""

import base64
import copy
import fnmatch
import hashlib
import json
import re
import sys
from pathlib import Path
import tempfile
import unittest
import subprocess

import native_profile_ci as ci


# The retained v4 benchmark receipt carries the probe's semantic controls: real VM rows, not
# fabricated PASS data. Timing and storage values are never read here.
RETAINED = Path(__file__).resolve().parents[1] / "docs/reports/sa-native-validator-benchmark-20261130.json"
# Execution row order of the reviewed matrix; the three semantic controls follow.
OK, OK_MAXIMUM, REJECTED, EXPIRED_DEADLINE, STALE_GENERATION, DOMAIN, ISOLATION = 0, 1, 2, 7, 8, 14, 16


class NativeProfileCiTests(unittest.TestCase):
    def test_sdk_pin_is_exact_and_never_overwrites_an_existing_selector(self):
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            selector = ci.pin_sdk(root)
            before = selector.read_bytes()
            self.assertEqual(json.loads(before)["sdk"], {"version": ci.SDK, "rollForward": "disable", "allowPrerelease": False})
            ci.pin_sdk(root)
            self.assertEqual(selector.read_bytes(), before)
            selector.write_text('{"sdk":{"version":"10.0.401"}}')
            other = selector.read_bytes()
            with self.assertRaisesRegex(ValueError, "will not be overwritten"):
                ci.pin_sdk(root)
            self.assertEqual(selector.read_bytes(), other)

    def test_real_sdk_resolver_inherits_the_pin_in_compiler_scratch_directories(self):
        with tempfile.TemporaryDirectory() as temp:
            work = Path(temp)
            env = ci.build_environment(work, work / "packages")
            # A separate Python process honors TMPDIR exactly as the native
            # module build does; it must not escape into the system /tmp tree.
            scratch = Path(subprocess.check_output([sys.executable, "-c", "import tempfile; print(tempfile.mkdtemp())"], env=env, text=True).strip())
            self.assertTrue(scratch.resolve().is_relative_to(work.resolve()))
            actual = subprocess.check_output(["dotnet", "--version"], cwd=scratch, env=env, text=True).strip()
            self.assertEqual(actual, ci.SDK)
            installed = subprocess.check_output(["dotnet", "--list-sdks"], env=env, text=True).strip()
            print("SDK selection regression: " + installed.replace("\n", "; ") + " -> " + actual)

    def test_mismatched_module_bytes_are_rejected_even_with_equal_build_counts(self):
        with tempfile.TemporaryDirectory() as temp:
            modules = Path(temp)
            for name in range(6):
                (modules / f"module{name}.nef").write_bytes(b"compiled")
                (modules / f"module{name}.manifest.json").write_text("{}")
            actual = {p.name: ci.sha256(p) for p in modules.iterdir()}
            receipt = {"schema": "smartaccount-native-module-build/v2", "status": "PASS", "publicNetworksTouched": False,
                       "nefRewritten": False, "reproducible": True, "builds": [actual, copy.deepcopy(actual)]}
            self.assertEqual(ci.validate_module_receipt(receipt, modules), actual)
            receipt["builds"][1]["module0.nef"] = "f" * 64
            with self.assertRaisesRegex(ValueError, "Independent module bytes differ"):
                ci.validate_module_receipt(receipt, modules)
            receipt["builds"][1] = copy.deepcopy(actual)
            (modules / "module0.nef").write_bytes(b"substituted")
            with self.assertRaisesRegex(ValueError, "Retained module bytes differ"):
                ci.validate_module_receipt(receipt, modules)

    def fixture(self):
        runtime = {name + ".dll": "1" * 64 for name in (*ci.CORE_PROJECTS, "Neo.VM")}
        modules = {name + suffix: "2" * 64 for name in ci.PROBE_MODULES for suffix in (".nef", ".manifest.json")}
        sources = {name: "3" * 64 for name in ci.PROBE_FILES}
        # Retained real VM trace supplies schema-valid cases, not fabricated PASS
        # rows. The current source/artifact identity guard is exercised separately.
        retained = json.loads(RETAINED.read_text())
        receipt = {key: copy.deepcopy(retained[key]) for key in ("status", "publicNetworksTouched", "coreHash", "pricing")}
        receipt.update(schema=ci.PROBE_SCHEMA, cases=copy.deepcopy(retained["semanticControls"]), runtimeAssemblyHashes=copy.deepcopy(runtime),
                       artifactHashes=copy.deepcopy(modules), probeSourceHashes=copy.deepcopy(sources))
        # The fixture must be exactly the retained control set; nothing is projected.
        self.assertEqual(ci.validate_probe_cases(receipt), ci.validate_probe_cases({"pricing": receipt["pricing"], "cases": retained["semanticControls"]}))
        return receipt, runtime, modules, sources

    def test_probe_requires_each_real_scenario_once_and_rejects_unknown_cases(self):
        for kind in ("empty", "missing", "duplicate", "unknown", "extra", "numeric-boolean", "alias-missing"):
            receipt, runtime, modules, sources = self.fixture()
            if kind == "empty": receipt["cases"] = [{}] * 17
            elif kind == "missing": receipt["cases"].pop(0)
            elif kind == "duplicate": receipt["cases"][1] = copy.deepcopy(receipt["cases"][0])
            elif kind == "unknown": receipt["cases"][0]["scenario"]["route"] = "X"
            elif kind == "extra": receipt["cases"].append({"label": "unreviewed"})
            elif kind == "numeric-boolean": receipt["cases"][0]["scenario"]["maximum"] = 0
            else: receipt["cases"][15] = copy.deepcopy(receipt["cases"][14])
            with self.subTest(kind=kind), self.assertRaises(ValueError):
                ci.validate_probe(receipt, runtime, modules, sources)

    def test_probe_checks_execution_verification_admissibility_and_rollback_outcomes(self):
        changes = (
            (OK, ("result", "state"), "FAULT"), (OK, ("verification", "state"), "FAULT"),
            (REJECTED, ("result", "state"), "HALT"), (REJECTED, ("verification", "state"), "FAULT"),
            (REJECTED, ("result", "error"), "Insufficient GAS"), (REJECTED, ("result", "error"), "SA_CREDENTIAL_STALE"),
            (OK, ("result", "notifications"), 0), (REJECTED, ("result", "notifications"), 2), (OK, ("result", "gas"), 0),
            (OK, ("verification", "authorized"), False), (EXPIRED_DEADLINE, ("verification", "authorized"), True),
            (EXPIRED_DEADLINE, ("verification", "state"), "HALT"), (STALE_GENERATION, ("verification", "authorized"), False),
            (EXPIRED_DEADLINE, ("verification", "exception"), None), (EXPIRED_DEADLINE, ("verification", "resultCount"), 1),
            (OK, ("verification", "exception"), "SA_UNAUTHORIZED"),
            (OK, ("verification", "gasConsumedDatoshi"), 0),
            (OK, ("verification", "resultCount"), 0), (OK, ("verification", "resultCount"), 2),
            (OK, ("verification", "resultType"), "Integer"), (OK, ("verification", "booleanResult"), False),
            (OK, ("verification", "booleanResult"), 1),
            (OK, ("verification", "gasConsumedDatoshi"), 150000001),
            (OK, ("verification", "gasLimitDatoshi"), 150000001),
            (OK, ("phases", 0, "consumedDatoshi"), "01"),
            (OK, ("phases", 0, "consumedDatoshi"), "-1"),
            (OK, ("phases", 0, "consumedDatoshi"), True),
            (OK, ("phases",), []), (REJECTED, ("phases",), []), (STALE_GENERATION, ("phases",), [{"phase": "validateUserOp", "consumedDatoshi": "1"}]),
            (OK, ("phases", 1, "phase"), "validateUserOp"), (OK, ("phases", 0, "phase"), "postExecuteComposite"),
            (DOMAIN + 1, ("uncompressed",), False), (DOMAIN, ("uncompressed",), "true"),
            (DOMAIN, ("domain",), "0" * 64), (DOMAIN, ("memberDigest",), "0" * 64), (DOMAIN, ("sessionModuleId",), 2),
            (ISOLATION, ("accountPersisted",), True), (ISOLATION, ("accountPersisted",), 0),
            (ISOLATION, ("result", "error"), "SA_VALIDATION_REJECTED"), (ISOLATION, ("result", "state"), "HALT"),
            (OK, ("scenario", "descriptionBytes"), 0), (OK_MAXIMUM, ("scenario", "amount"), "1"), (OK, ("scenario", "amount"), str(2 ** 255)),
            (OK, ("scenario", "dataLength"), 1), (3, ("scenario", "signatureBytes"), 96), (3, ("scenario", "signatureBytes"), 64.0),
            (OK, ("scenario", "methodBytes"), 7), (4, ("scenario", "methodBytes"), 8),
            (5, ("scenario", "timestamp"), str(ci.PROBE_TIMESTAMP)), (OK, ("scenario", "timestamp"), "1"),
            (STALE_GENERATION, ("scenario", "credentialGeneration"), "1"), (OK, ("scenario", "credentialGeneration"), 1),
            (OK, ("scenario", "validatorId"), "2"), (OK, ("scenario", "argumentDepth"), 2),
            (OK, ("scenario", "unreviewed"), 0),
            (OK, ("accountId",), "0x" + "0" * 40), (REJECTED, ("accountId",), "0x" + "0" * 40),
        )
        for index, path, value in changes:
            receipt, runtime, modules, sources = self.fixture()
            target = receipt["cases"][index]
            for key in path[:-1]: target = target[key]
            target[path[-1]] = value
            with self.subTest(index=index, path=path, value=value), self.assertRaises(ValueError):
                ci.validate_probe(receipt, runtime, modules, sources)
        receipt, runtime, modules, sources = self.fixture()
        receipt["pricing"]["executionFeeFactor"] = 1
        with self.assertRaises(ValueError): ci.validate_probe(receipt, runtime, modules, sources)

    def test_nonce_channel_is_derived_from_core_account_validator_and_generation(self):
        receipt, *_ = self.fixture()
        account = ci.validate_probe_cases(receipt)
        # Independent replay of §6: U1 ‖ core ‖ account ‖ U64BE(1) ‖ U64BE(validatorId) ‖ U64BE(1) ‖ subkey,
        # bytes 8..31 big-endian with the top bit clear. A stale generation names a different channel.
        core, custody = bytes.fromhex(ci.PROBE_CORE[2:])[::-1], bytes.fromhex(account[2:])[::-1]
        epoch = (1).to_bytes(8, "big")
        for validator in ("1", "2", "3"):
            digest = hashlib.sha256(b"\x04" + core + custody + epoch + int(validator).to_bytes(8, "big") + epoch + bytes(32)).digest()
            self.assertEqual(ci.derived_channel(account, validator, "1"), int.from_bytes(bytes([digest[8] & 0x7F]) + digest[9:], "big"))
            self.assertNotEqual(ci.derived_channel(account, validator, "2"), ci.derived_channel(account, validator, "1"))
        self.assertEqual(len({ci.derived_channel(account, validator, "1") for validator in ("1", "2", "3")}), 3)

    def test_workflow_triggers_on_policy_specification_and_evidence_guard_inputs(self):
        workflow = (Path(__file__).resolve().parents[1] / ".github/workflows/native-profile.yml").read_text()
        sections = re.findall(r"    paths:\n((?:      - [^\n]+\n)+)", workflow)
        self.assertEqual(len(sections), 2, "Both push and pull_request must select the input graph")
        for section in sections:
            patterns = re.findall(r"      - '([^']+)'", section)
            for changed in (".editorconfig", "global.json", "Directory.Build.props", "Directory.Build.targets", "nuget.config",
                    "docs/SA-MODULE-PROTOCOL.md", "docs/proposals/smartaccount-native-profile-parameters.json",
                    "docs/proposals/validate-native-smartaccount-profile.py", "docs/reports/sa-native-validator-benchmark-20261130.json",
                    "contracts/native/profile.json", "shared/nativeSmartAccountClient.mjs",
                    "frontend/src/features/native/NativeAccountWorkspace.vue", "frontend/tests/fixtures/nativeRpcFixture.js",
                    "sdk/js/src/native.js", "sdk/js/tests/fixtures/native-signed-execution.json",
                    "scripts/native_profile_ci.py", "scripts/native-profile-core-locks.json", "tests/NativeMultiSigProbe/Program.cs",
                    "scripts/verify_repo.sh", "scripts/verify_repo.test.mjs", "tests/NativeEpochProbe/Program.cs",
                    "tests/NativeEpochProbe/contracts/NativeEpochCore.cs", "tests/SmartAccount.Contracts.Tests/RuntimeTestSupport.cs"):
                with self.subTest(changed=changed):
                    self.assertTrue(any(fnmatch.fnmatchcase(changed, pattern) for pattern in patterns), changed)
        self.assertIn("./scripts/verify_repo.sh --profile native --contracts-only", workflow)
        self.assertNotIn("python3 -m unittest discover -s docs/proposals -p test_native_profile_v2.py -v", workflow)

    def test_probe_rejects_binary_overlay_wrong_artifacts_and_incomplete_matrix(self):
        receipt, runtime, modules, sources = self.fixture()
        ci.validate_probe(receipt, runtime, modules, sources)
        for field, key in (("runtimeAssemblyHashes", "Neo.dll"), ("artifactHashes", "MultiSigValidator.nef"), ("probeSourceHashes", "Program.cs")):
            changed = copy.deepcopy(receipt)
            changed[field][key] = "f" * 64
            with self.subTest(field=field), self.assertRaises(ValueError):
                ci.validate_probe(changed, runtime, modules, sources)
        for change in ({"status": "FAIL"}, {"publicNetworksTouched": True}, {"cases": []}, {"runtimeAssemblyHashes": {}},
                       {"coreHash": "0x" + "0" * 40}, {"coreHash": None}):
            with self.subTest(change=change), self.assertRaises(ValueError):
                ci.validate_probe({**receipt, **change}, runtime, modules, sources)

    def test_probe_requires_one_receipt_and_does_not_mistake_build_output_for_it(self):
        receipt, *_ = self.fixture()
        output = "Restored project\n{\"build\":true}\n" + json.dumps(receipt, indent=2)
        self.assertEqual(ci.parse_probe_output(output), receipt)
        for malformed in ("Build succeeded", "{malformed}", output + "\n" + json.dumps(receipt)):
            with self.subTest(output=malformed), self.assertRaisesRegex(ValueError, "exactly one"):
                ci.parse_probe_output(malformed)

    def test_cached_package_archive_tampering_fails_before_publish(self):
        with tempfile.TemporaryDirectory() as temp:
            cache = Path(temp)
            archive = cache / "dependency/1.0.0/dependency.1.0.0.nupkg"
            archive.parent.mkdir(parents=True)
            archive.write_bytes(b"changed cached package")
            locked_hash = base64.b64encode(hashlib.sha512(b"reviewed package").digest()).decode()
            locks = {"src/Neo/packages.lock.json": {"dependencies": {"net10.0": {"Dependency": {"type": "Direct", "resolved": "1.0.0", "contentHash": locked_hash}}}}}
            with self.assertRaisesRegex(ValueError, "Restored archive differs"):
                ci.verify_package_archives(locks, cache, {"dependency/1.0.0": hashlib.sha256(b"reviewed package").hexdigest()})

    def test_checked_out_core_must_match_full_clean_commit(self):
        import subprocess
        with tempfile.TemporaryDirectory() as temp:
            core = Path(temp)
            subprocess.run(["git", "init", "--quiet", str(core)], check=True)
            (core / "source.cs").write_text("reviewed")
            (core / ".editorconfig").write_text("root = true\n")
            subprocess.run(["git", "add", "source.cs", ".editorconfig"], cwd=core, check=True)
            subprocess.run(["git", "-c", "user.name=CI test", "-c", "user.email=ci@example.invalid", "commit", "--quiet", "-m", "fixture"], cwd=core, check=True)
            head = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=core, text=True).strip()
            ci.check_core_identity(core, head)
            (core / "unreviewed.dll").write_bytes(b"local assembly overlay")
            snapshot = core / "snapshot"
            snapshot.mkdir()
            inputs = ci.snapshot_core(core, snapshot.resolve())
            self.assertEqual(set(inputs), {"source.cs", ".editorconfig"})
            self.assertEqual((snapshot / ".editorconfig").read_text(), "root = true\n")
            for wrong in (head[:8], "main", "0" * 40):
                with self.subTest(pin=wrong), self.assertRaises(ValueError):
                    ci.check_core_identity(core, wrong)
            (core / "source.cs").write_text("unreviewed")
            with self.assertRaisesRegex(ValueError, "tracked changes"):
                ci.check_core_identity(core, head)


if __name__ == "__main__":
    unittest.main()
