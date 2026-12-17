// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.SmartContract.Native;
using Neo.Wallets;
using System;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class UT_Iara
{
    [TestMethod]
    [Timeout(5000, CooperativeCancellation = true)]
    public void UnknownSignerIsNotRetriedAsAnInvalidScalar()
    {
        Assert.ThrowsExactly<ArgumentException>(() => KeyPair.Create(0));
        Assert.ThrowsExactly<ArgumentException>(() => new KeyPair(new byte[32], 8));
    }

    [TestMethod]
    public void OmittedIaraPreservesTheHistoricalGenesis()
    {
        var network = ProtocolSettings.Default;
        Assert.IsFalse(network.IsHardforkEnabled(Hardfork.HF_Iara, uint.MaxValue));
        Assert.IsFalse(NativeContract.SmartAccount.IsActive(network, uint.MaxValue));
        Assert.IsNull(NativeContract.CryptoLib.GetContractState(network, 0).Manifest.Abi.GetMethod("verifyByKeyHash", 3));
    }

    [TestMethod]
    public void OneForkPublishesAllMethodsAndSigners()
    {
        var settings = TestProtocolSettings.Default with
        {
            Hardforks = TestProtocolSettings.Default.Hardforks.SetItem(Hardfork.HF_Iara, 7)
        };
        var service = NativeContract.SmartAccount;
        Assert.IsFalse(service.IsActive(settings, 6));
        Assert.IsTrue(service.IsInitializeBlock(settings, 7, out var forks));
        Assert.AreSequenceEqual(new[] { Hardfork.HF_Iara }, forks);
        Assert.IsFalse(service.IsInitializeBlock(settings, 8, out _));
        foreach (uint height in new uint[] { 6, 7, 8 })
        {
            var abi = service.GetContractState(settings, height).Manifest.Abi;
            Assert.HasCount(height >= 7 ? 27 : 0, abi.Methods);
            Assert.HasCount(height >= 7 ? 13 : 0, abi.Events);
            var active = CryptoLib.RegisteredSchemes
                .Where(s => CryptoLib.GetSchemeStatus(settings, height, s.Id) == SignatureSchemeStatus.Active)
                .Select(s => s.Id).ToArray();
            Assert.AreSequenceEqual(height >= 7 ? new byte[] { 1, 2, 3, 4, 8, 9 } : Array.Empty<byte>(), active);
        }
        byte preferred = SmartAccountProtocol.PreferredPqcSchemeId;
        Assert.AreEqual((byte)9, preferred);
    }

    [TestMethod]
    [DataRow(3, 66576, 96)]
    [DataRow(4, 1952, 3309)]
    [DataRow(8, 83, 200)]
    [DataRow(9, 1793, 1280)]
    public void AccountSignerRoundTrip(int id, int keyBytes, int signatureBytes)
    {
        var key = KeyPair.Create((byte)id);
        var digest = SHA256.HashData("Iara account signer"u8);
        byte[] signature = key.Sign(digest);
        Assert.HasCount(keyBytes, key.PublicKeyBytes);
        Assert.HasCount(signatureBytes, signature);
        Assert.HasCount(60, key.VerificationScript);
        Assert.IsTrue(CryptoLib.TryGetScheme(key.SchemeId, out var descriptor));
        Assert.AreEqual(descriptor.Name, key.SchemeName);
        Assert.AreEqual(key.ScriptHash, Neo.Wallets.Helper.CreateWalletContract(key.SchemeId, key.PublicKeyBytes).ScriptHash);
        Assert.ThrowsExactly<ArgumentException>(() => key.Sign(digest[..31]));
        Assert.ThrowsExactly<ArgumentException>(() => key.Sign(new byte[33]));
        Assert.ThrowsExactly<ArgumentException>(() => Neo.Wallets.Helper.CreateWalletContract(key.SchemeId, key.PublicKeyBytes[..^1]));
        Assert.IsTrue(CryptoLib.ValidatePublicKeyFormat((byte)id, key.PublicKeyBytes));
        Assert.IsTrue(CryptoLib.VerifySchemeSignature((byte)id, digest, key.PublicKeyBytes, signature));
        Assert.IsFalse(CryptoLib.VerifySchemeSignature((byte)id, digest, key.PublicKeyBytes, signature[..^1]));
        digest[0] ^= 1;
        Assert.IsFalse(CryptoLib.VerifySchemeSignature((byte)id, digest, key.PublicKeyBytes, signature));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(31)]
    [DataRow(33)]
    public void StaticWalletSigningRejectsNonProtocolDigests(int size)
    {
        byte[] digest = new byte[size], seed = new byte[32];
        Assert.ThrowsExactly<ArgumentException>(() => KeyPair.SignUovIsPkc(digest, seed));
        Assert.ThrowsExactly<ArgumentException>(() => KeyPair.SignMlDsa65(digest, seed));
        Assert.ThrowsExactly<ArgumentException>(() => KeyPair.SignSlhDsa128s(digest, seed));
        Assert.ThrowsExactly<ArgumentException>(() => CryptoLib.SignEcdsaPrehashedCanonical(1, digest, seed));
    }

    [TestMethod]
    public void WrongKeyWidthsFailBeforeProviderDispatch()
    {
        byte[] digest = SHA256.HashData("Iara input boundaries"u8);
        foreach (byte id in new byte[] { 1, 2, 3, 4, 7, 8, 9 })
            Assert.ThrowsExactly<ArgumentException>(() => new KeyPair(new byte[31], id));
        Assert.ThrowsExactly<ArgumentException>(() => Neo.Wallets.Helper.CreateWalletContract(0, []));
        Assert.ThrowsExactly<NotSupportedException>(() => KeyPair.Create(SignatureScheme.FalconPadded512));
        Assert.ThrowsExactly<ArgumentException>(() => KeyPair.SignMlDsa65(digest, new byte[31]));
        Assert.ThrowsExactly<ArgumentException>(() => KeyPair.SignUovIsPkc(digest, new byte[33]));
        Assert.ThrowsExactly<ArgumentException>(() => KeyPair.SignSlhDsa128s(digest, new byte[47]));
        Assert.ThrowsExactly<ArgumentException>(() => Neo.Wallets.Helper.CreateWalletContract(1, new byte[33]));
        Assert.ThrowsExactly<ArgumentException>(() => Neo.Wallets.Helper.CreateWalletContract(8, new byte[83]));
        Assert.ThrowsExactly<ArgumentException>(() => Neo.Wallets.Helper.CreateWalletContract(9, new byte[1793]));
        Assert.ThrowsExactly<ArgumentException>(() => KeyPair.ExpandSlhDsa128sSeed(new byte[31]));
        Assert.ThrowsExactly<ArgumentException>(() => UovIsPkcNative.GenerateKeyPair(new byte[31]));
        Assert.ThrowsExactly<ArgumentException>(() => UovIsPkcNative.Sign(digest, new byte[32], new byte[16]));
        Assert.ThrowsExactly<ArgumentException>(() => UovIsPkcNative.Sign(digest, new byte[UovIsPkcNative.SecretKeySize], new byte[15]));
        Assert.IsFalse(UovIsPkcNative.Verify([], [], []));
        Assert.ThrowsExactly<ArgumentException>(() => CryptoLib.SignEcdsaPrehashedCanonical(9, digest, new byte[32]));
        Assert.ThrowsExactly<ArgumentException>(() => CryptoLib.SignEcdsaPrehashedCanonical(2, digest, new byte[33]));
        Assert.ThrowsExactly<ArgumentException>(() => CryptoLib.NormalizeLowSEcdsa(1, new byte[63]));
        var canonical = new byte[64];
        canonical[31] = canonical[63] = 1;
        Assert.AreSequenceEqual(canonical, CryptoLib.NormalizeLowSEcdsa(1, canonical));
    }

    [TestMethod]
    [DataRow(3, 66576, 96)]
    [DataRow(4, 1952, 3309)]
    [DataRow(8, 83, 200)]
    [DataRow(9, 1793, 1280)]
    public void MalformedEncodingsFailClosedWithoutThrowing(int id, int keyBytes, int signatureBytes)
    {
        byte[] digest = SHA256.HashData("Iara malformed encodings"u8);
        var key = KeyPair.Create((byte)id);
        byte[] publicKey = key.PublicKeyBytes, signature = key.Sign(digest);
        var random = new Random(0x1A4A + id);
        for (int i = 0; i < 32; i++)
        {
            byte[] badKey = (byte[])publicKey.Clone();
            badKey[random.Next(badKey.Length)] ^= (byte)(1 << random.Next(8));
            // A mutated valid key may still verify this one signature (e.g. an unused UOV product);
            // the contract is that malformed input returns a bool instead of faulting.
            _ = CryptoLib.ValidatePublicKeyFormat((byte)id, badKey);
            _ = CryptoLib.VerifySchemeSignature((byte)id, digest, badKey, signature);
            byte[] badSignature = (byte[])signature.Clone();
            badSignature[random.Next(badSignature.Length)] ^= (byte)(1 << random.Next(8));
            Assert.IsFalse(CryptoLib.VerifySchemeSignature((byte)id, digest, publicKey, badSignature));
        }
        byte[] garbageKey = new byte[keyBytes], garbageSignature = new byte[signatureBytes];
        for (int i = 0; i < 16; i++)
        {
            random.NextBytes(garbageKey);
            random.NextBytes(garbageSignature);
            _ = CryptoLib.ValidatePublicKeyFormat((byte)id, garbageKey);
            Assert.IsFalse(CryptoLib.VerifySchemeSignature((byte)id, digest, garbageKey, garbageSignature));
            Assert.IsFalse(CryptoLib.VerifySchemeSignature((byte)id, digest, publicKey, garbageSignature));
        }
        foreach (int length in new[] { 0, 1, keyBytes - 1, keyBytes + 1 })
        {
            Assert.IsFalse(CryptoLib.ValidatePublicKeyFormat((byte)id, new byte[length]));
            Assert.IsFalse(CryptoLib.VerifySchemeSignature((byte)id, digest, new byte[Math.Max(0, length)], signature));
        }
    }

    [TestMethod]
    [TestCategory("Performance")]
    public void AccountVerificationTimings()
    {
        byte[] digest = SHA256.HashData("Iara account signer"u8);
        foreach (byte id in new byte[] { 1, 2, 3, 4, 8, 9 })
        {
            var key = KeyPair.Create(id);
            byte[] pk = key.PublicKeyBytes, signature = key.Sign(digest);
            double[] samples = new double[100];
            for (int i = -10; i < samples.Length; i++)
            {
                long start = Stopwatch.GetTimestamp();
                bool accepted = CryptoLib.VerifySchemeSignature(id, digest, pk, signature);
                double elapsed = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                Assert.IsTrue(accepted);
                if (i >= 0) samples[i] = elapsed;
            }
            Array.Sort(samples);
            Console.WriteLine($"Scheme {id:X2} verification in us: median={(samples[49] + samples[50]) / 2:F1}, p95={samples[94]:F1}");
        }
    }
}
