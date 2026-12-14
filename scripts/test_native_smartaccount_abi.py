"""Native SmartAccount ABI pin tests: fail on source, manifest fixture, shared manifest, or profile drift."""
from pathlib import Path
import shutil
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parent))
import check_native_smartaccount_abi as abi  # noqa: E402


class NativeSmartAccountAbiTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        root = Path(temp.name)
        self.native = root / "native"
        shutil.copytree(abi.NATIVE, self.native)
        self.profile = root / "profile.json"
        shutil.copyfile(abi.PARAMETERS, self.profile)
        self.shared_manifest = root / "nativeManifest.mjs"
        shutil.copyfile(abi.SHARED_MANIFEST, self.shared_manifest)
        self.shared_sdk = root / "nativeSmartAccount.mjs"
        shutil.copyfile(abi.SHARED_SDK, self.shared_sdk)
        self.sdk_dts = root / "smartAccount.d.ts"
        shutil.copyfile(abi.SDK_DTS, self.sdk_dts)
        self.declaration = abi.load(abi.ABI)
        self.fixture = abi.load(abi.FIXTURE)

    def check(self):
        abi.validate(self.declaration, self.fixture, self.profile, self.native, self.shared_manifest, self.shared_sdk, self.sdk_dts)

    def replace(self, filename, old, new):
        path = self.native / filename
        source = path.read_text(encoding="utf-8")
        self.assertIn(old, source)
        path.write_text(source.replace(old, new, 1), encoding="utf-8")
        self.addCleanup(path.write_text, source, encoding="utf-8")

    def test_checked_in_sources_manifest_and_shared_match_canonical_abi(self):
        self.check()

    def test_test_hooks_are_excluded_only_in_crypto_registry(self):
        name = "CryptoLib.PostQuantum.cs"
        guard = "#if SMARTACCOUNT_TEST_HOOKS"
        source = f"before\n{guard}\ntest-only\n#endif\nafter"
        for enabled in (False, True):
            self.assertEqual(abi.project_source(source, name, enabled), "before\nafter")
            for file, text in (
                ("SmartAccount.cs", source),
                (name, source.replace("test-only", "#else")),
                (name, source.replace("test-only", "#if SMARTACCOUNT_PAYMASTER\n#endif")),
                (name, source.replace("#endif", "")),
            ):
                with self.assertRaisesRegex(ValueError, "conditional"):
                    abi.project_source(text, file, enabled)

    def test_paymaster_exports_belong_only_to_the_opt_in_build(self):
        base, events, *_ = abi.source_abi(self.native, 32768)
        enabled, fee_events, *_ = abi.source_abi(self.native, 32768, paymaster=True)
        self.assertEqual(len(base), 23)
        self.assertEqual(len(enabled), 27)
        self.assertEqual(events, fee_events)
        self.assertEqual({m["name"] for m in enabled if m not in base},
                         {"setFeePlan", "revokeFeePlan", "getFeePlan", "hasUsedFeePlan"})

    def test_paymaster_declarations_are_checked_in_both_projections(self):
        source = self.native / "SmartAccount.FeePlans.cs"
        original = source.read_text(encoding="utf-8")
        for old, new, error in (
            ("#if SMARTACCOUNT_PAYMASTER", "#if UNRELATED", "conditional"),
            ("#endif", "", "conditional"),
            ("Hardfork.HF_Paymaster", "Hardfork.HF_PostQuantum", "getFeePlan.*activeIn"),
            ("CallFlags.ReadStates", "CallFlags.ReadOnly", "getFeePlan.*callFlags"),
            ("byte[] planId, UInt160 accountId)", "UInt160 planId, UInt160 accountId)", "hasUsedFeePlan.*parameters"),
            ("static Array GetFeePlan", "static bool GetFeePlan", "getFeePlan.*returntype"),
            ("void RevokeFeePlan", "void RemoveFeePlan", "removeFeePlan"),
        ):
            with self.subTest(change=old):
                self.assertIn(old, original)
                source.write_text(original.replace(old, new), encoding="utf-8")
                with self.assertRaisesRegex(ValueError, error):
                    self.check()
        source.write_text(original.replace("#if SMARTACCOUNT_PAYMASTER", "").replace("#endif", ""), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "source method.*extra.*getFeePlan"):
            self.check()

    def test_signature_drift_rejected_even_when_fixture_follows_source(self):
        self.replace(
            "SmartAccount.cs",
            "private bool Verify(ApplicationEngine engine, UInt160 accountId, byte[] proof)",
            "private bool Verify(ApplicationEngine engine, UInt160 accountId, Array proof)",
        )
        method = next(row for row in self.fixture["abi"]["methods"] if row["name"] == "verify")
        method["parameters"][1]["type"] = "Array"
        with self.assertRaisesRegex(ValueError, "verify.*parameters"):
            self.check()

    def test_method_fee_attribute_is_checked_against_source(self):
        self.replace("SmartAccount.cs", "CpuFee = BaseCpuFee", "CpuFee = 16")
        with self.assertRaisesRegex(ValueError, "cpuFee"):
            self.check()

    def test_base_cpu_units_constant_is_checked_against_profile(self):
        self.replace("SmartAccountProtocol.cs", "BaseCpuUnits = 32768L", "BaseCpuUnits = 65536L")
        with self.assertRaisesRegex(ValueError, "BaseCpuUnits"):
            self.check()

    def test_every_flag_in_composite_expression_is_checked(self):
        self.replace("SmartAccount.cs", "CallFlags.States | CallFlags.AllowNotify", "CallFlags.States")
        with self.assertRaisesRegex(ValueError, "registerKey.*callFlags"):
            self.check()

    def test_new_source_export_missing_from_manifest_is_rejected(self):
        declaration = "private Array GetProtocolInfo(ApplicationEngine engine)"
        self.replace(
            "SmartAccount.cs",
            declaration,
            "private Array Other(ApplicationEngine engine) => throw new NotSupportedException();\n"
            "        [ContractMethod(Hardfork.HF_PostQuantum, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]\n"
            f"        {declaration}",
        )
        with self.assertRaisesRegex(ValueError, "other"):
            self.check()

    def test_event_id_swap_is_rejected(self):
        self.replace("SmartAccount.cs", "0, SmartAccountProtocol.EventKeyRegistered", "1, SmartAccountProtocol.EventKeyRegistered")
        self.replace("SmartAccount.cs", "1, SmartAccountProtocol.EventAccountCreated", "0, SmartAccountProtocol.EventAccountCreated")
        with self.assertRaisesRegex(ValueError, "(KeyRegistered|AccountCreated).*id"):
            self.check()

    def test_manifest_version_or_digest_drift_rejected(self):
        self.fixture["extra"]["smartAccount"]["abiVersion"] = 0
        with self.assertRaisesRegex(ValueError, "manifest.*abiVersion"):
            self.check()
        self.fixture["extra"]["smartAccount"]["abiVersion"] = 1
        self.fixture["extra"]["smartAccount"]["profileParameterDigest"] = "0" * 64
        with self.assertRaisesRegex(ValueError, "manifest.*profileParameterDigest"):
            self.check()

    def test_shared_manifest_drift_rejected(self):
        text = self.shared_manifest.read_text(encoding="utf-8")
        self.shared_manifest.write_text(text.replace("'verify', 'Boolean', true", "'verify', 'Void', true"), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "shared method.*returntype"):
            self.check()

    def test_native_profile_metadata_uses_canonical_parameter_table(self):
        metadata = abi.load(abi.PROFILE)
        abi.check_profile_metadata(metadata)
        for key, value in (("protocolVersion", 0), ("recordSchemaVersion", 0), ("protocolParameters", "legacy.json")):
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, key):
                abi.check_profile_metadata({**metadata, key: value})

    def test_wire_and_storage_constants_pinned_against_profile(self):
        for old, new in (
            ("RecordSchemaVersion = 1", "RecordSchemaVersion = 2"),
            ("ThresholdDelayBlocks = 40320u", "ThresholdDelayBlocks = 5760u"),
            ("PrefixPendingThreshold = 0x58", "PrefixPendingThreshold = 0x5c"),
        ):
            with self.subTest(old=old):
                self.replace("SmartAccountProtocol.cs", old, new)
                with self.assertRaisesRegex(ValueError, "canonical"):
                    self.check()

    def test_cryptolib_verify_by_key_hash_signature_and_fee_pinned(self):
        self.replace(
            "CryptoLib.PostQuantum.cs",
            "[ContractMethod(Hardfork.HF_PostQuantum, CpuFee = 1 << 15, RequiredCallFlags = CallFlags.ReadOnly)]",
            "[ContractMethod(Hardfork.HF_PostQuantum, CpuFee = 1 << 14, RequiredCallFlags = CallFlags.ReadOnly)]",
        )
        with self.assertRaisesRegex(ValueError, "VerifyByKeyHash"):
            self.check()

    def test_shared_sdk_constants_and_schemes_pinned_against_profile(self):
        original = self.shared_sdk.read_text(encoding="utf-8")
        self.shared_sdk.write_text(original.replace("THRESHOLD_DELAY_BLOCKS = 40320;", "THRESHOLD_DELAY_BLOCKS = 5760;"), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "THRESHOLD_DELAY_BLOCKS"):
            self.check()
        self.shared_sdk.write_text(original.replace("launchStatus: 'Reserved'", "launchStatus: 'Active'", 1), encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "SCHEMES"):
            self.check()

    def test_sdk_dts_and_fixed_protocol_literals_pinned(self):
        dts_orig = self.sdk_dts.read_text(encoding="utf-8")
        self.sdk_dts.write_text(
            dts_orig.replace("HUYAO_PROXY_OPCODE_FEMTO_UNITS: 17381;", "HUYAO_PROXY_OPCODE_FEMTO_UNITS: 99999;"),
            encoding="utf-8",
        )
        with self.assertRaisesRegex(ValueError, "HUYAO_PROXY_OPCODE_FEMTO_UNITS"):
            self.check()
        self.sdk_dts.write_text(dts_orig, encoding="utf-8")

        sdk_orig = self.shared_sdk.read_text(encoding="utf-8")
        self.shared_sdk.write_text(
            sdk_orig.replace("ACTION_REVOKE_ALL_SESSIONS = 8;", "ACTION_REVOKE_ALL_SESSIONS = 9;"),
            encoding="utf-8",
        )
        with self.assertRaisesRegex(ValueError, "ACTION_REVOKE_ALL_SESSIONS"):
            self.check()


if __name__ == "__main__":
    unittest.main()
