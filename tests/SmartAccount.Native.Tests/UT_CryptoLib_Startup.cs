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
            settings = settings with { Hardforks = settings.Hardforks.SetItem(Hardfork.HF_PostQuantum, 5) };
            Assert.IsTrue(CryptoLib.TryGetScheme(Slh, out var info));
            Assert.IsNull(CryptoLib.GetVisibleSchemeStatus(settings, 4, info));
            foreach (uint height in new uint[] { 5, 6, uint.MaxValue })
                Assert.AreEqual(SignatureSchemeStatus.ReservedOrInactive, CryptoLib.GetVisibleSchemeStatus(settings, height, info));
        }

        [TestMethod]
        [DataRow(false, "known answer")]
        [DataRow(true, "tampered signature")]
        public void SlhVerifierFaultStopsStartup(bool result, string failure)
        {
            // Initialize the native singleton before changing the test-only descriptor.
            _ = NativeContract.SmartAccount;
            Assert.IsTrue(CryptoLib.TryGetScheme(Slh, out var s));
            using var replacement = CryptoLib.RegisterSchemeForTesting(new CryptoLib.SignatureSchemeInfo(
                s.Id, s.Name, s.Family, s.IsPostQuantum, s.PublicKeySize, s.SignatureSize,
                s.Activation, s.Retiring, s.VerificationCpuUnits, s.KeyValidator, (_, _, _) => result));
            var error = Assert.ThrowsExactly<InvalidOperationException>(() => CryptoLib.ValidateStartupCryptoModules());
            Assert.Contains("SLH-DSA-SHA2-128s", error.Message);
            Assert.Contains(failure, error.Message);
        }
    }
}
