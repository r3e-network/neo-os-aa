// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.SmartContract.Native;
using System;
using System.Security.Cryptography;

namespace Neo.UnitTests.SmartContract.Native
{
    [TestClass]
    public class UT_CryptoLib_Startup
    {
        private const byte Slh = SignatureScheme.SlhDsaSha2128s;

        [TestMethod]
        public void EmbeddedSlhAnswerMatchesTheStartupDigestAndDoesNotActivateTheScheme()
        {
            CryptoLib.ValidateStartupCryptoModules();
            using var kat = typeof(CryptoLib).Assembly.GetManifestResourceStream("Neo.SlhDsaSha2128s.kat");
            Assert.IsNotNull(kat);
            Assert.AreEqual(32L + 7856, kat.Length);
            byte[] key = new byte[32], sig = new byte[7856];
            kat.ReadExactly(key);
            kat.ReadExactly(sig);
            var digest = SHA256.HashData("NeoSmartAccount/StartupSelfCheck"u8);
            Assert.IsTrue(CryptoLib.VerifySchemeSignature(Slh, digest, key, sig));
            digest[0] ^= 1;
            Assert.IsFalse(CryptoLib.VerifySchemeSignature(Slh, digest, key, sig));

            var settings = SmartAccountTestSupport.SaSettings;
            settings = settings with { Hardforks = settings.Hardforks.SetItem(Hardfork.HF_Iara, 5) };
            Assert.IsTrue(CryptoLib.TryGetScheme(Slh, out var info));
            Assert.IsNull(CryptoLib.GetVisibleSchemeStatus(settings, 4, info));
            foreach (uint height in new uint[] { 5, 6, uint.MaxValue })
                Assert.AreEqual(SignatureSchemeStatus.ReservedOrInactive, CryptoLib.GetVisibleSchemeStatus(settings, height, info));
        }

        [TestMethod]
        [DataRow(Slh, false, "SLH-DSA-SHA2-128s", "known answer")]
        [DataRow(Slh, true, "SLH-DSA-SHA2-128s", "tampered signature")]
        [DataRow(SignatureScheme.UovIsPkc, false, "UOV-Is-pkc", "known answer")]
        [DataRow(SignatureScheme.UovIsPkc, true, "UOV-Is-pkc", "tampered signature")]
        [DataRow(SignatureScheme.MlDsa65, false, "ML-DSA-65", "known answer")]
        [DataRow(SignatureScheme.MlDsa65, true, "ML-DSA-65", "tampered signature")]
        [DataRow(SignatureScheme.SqiSignI, false, "SQIsign-I", "known answer")]
        [DataRow(SignatureScheme.SqiSignI, true, "SQIsign-I", "tampered signature")]
        [DataRow(SignatureScheme.FalconPadded1024, false, "Falcon-padded-1024", "known answer")]
        [DataRow(SignatureScheme.FalconPadded1024, true, "Falcon-padded-1024", "tampered signature")]
        [DataRow(SignatureScheme.Secp256r1Sha256, false, "ECDSA scheme 0x01", "known answer")]
        [DataRow(SignatureScheme.Secp256r1Sha256, true, "ECDSA scheme 0x01", "tampered signature")]
        [DataRow(SignatureScheme.Secp256k1Sha256, false, "ECDSA scheme 0x02", "known answer")]
        [DataRow(SignatureScheme.Secp256k1Sha256, true, "ECDSA scheme 0x02", "tampered signature")]
        public void VerifierFaultStopsStartup(byte scheme, bool result, string algorithm, string failure)
        {
            // Initialize the native singleton before changing the test-only descriptor.
            _ = NativeContract.SmartAccount;
            Assert.IsTrue(CryptoLib.TryGetScheme(scheme, out var s));
            using var replacement = CryptoLib.RegisterSchemeForTesting(new CryptoLib.SignatureSchemeInfo(
                s.Id, s.Name, s.Family, s.IsPostQuantum, s.PublicKeySize, s.SignatureSize,
                s.Activation, s.Retiring, s.VerificationCpuUnits, s.KeyValidator, (_, _, _) => result));
            var error = Assert.ThrowsExactly<InvalidOperationException>(() => CryptoLib.ValidateStartupCryptoModules());
            Assert.Contains(algorithm, error.Message);
            Assert.Contains(failure, error.Message);
        }
    }
}
