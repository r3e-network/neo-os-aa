// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.SmartContract.Native;
using System;
using System.Security.Cryptography;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class UT_SqiSign
{
    // Official nist-v3 PQCsignKAT_270_SQIsign_p324_3.rsp, count = 1.
    private static byte[] PublicKey => Convert.FromHexString(
        "1394272516F74B225BD562073AE400F8105D08E8666022606CB68BEA4272001F3FFC8C48A964BCCA21" +
        "B3319357BD3E8921F27B16E1D530D06894DB75A51C0F63AD9B22768C0CED87D9B4920B120ABEDD062605");

    private static byte[] Message => Convert.FromHexString(
        "225D5CE2CEAC61930A07503FB59F7C2F936A3E075481DA3CA299A80F8C5DF9223A" +
        "073E7B90E02EBF98CA2227EBA38C1AB2568209E46DBA961869C6F83983B17DCD49");

    private static byte[] Signature => Convert.FromHexString(
        "1059C8E3F6E44F6F97BF85B6A3AFE6045A72D81C5497A69D0D1A496515E2F0316F0B0275FA645A6A13A085E0A6E42B357441" +
        "CB16EC2D7AD73ACE32AC2FC5675A14039230B04CB1D7BCC401D3F4A71D77682FFA1A5B21EDCA8F64BE32D8437083DD3432D6" +
        "C825D66911F501B905DB22D93CBAD6A20986702358F63038F42A417E91B1B1128758BA2135726E7514971B2B778CA9CED247" +
        "B959DD6804E61BE0F7E21E5A9D90790351C7C321D1D934933AE960F6B7E48613FD740D8C896582FA124545A450F2AAEE0205");

    [TestMethod]
    public void OfficialResponsesVerifyExactly()
    {
        SqiSignI.SelfTest();
        Assert.IsTrue(SqiSignI.ValidatePublicKey(PublicKey));
        Assert.IsTrue(SqiSignI.Verify(Message, PublicKey, Signature));
        Assert.IsFalse(SqiSignI.Verify(Message.AsSpan(1), PublicKey, Signature));
        var signature = Signature;
        signature[182] ^= 1;
        Assert.IsFalse(SqiSignI.Verify(Message, PublicKey, signature));
        Assert.IsFalse(SqiSignI.Verify(Message, PublicKey, Signature.AsSpan(1)));
        Assert.IsFalse(SqiSignI.Verify(Message, PublicKey, [.. Signature, 0]));
        Assert.IsFalse(SqiSignI.Verify(Message, PublicKey.AsSpan(1), Signature));
        Assert.IsFalse(SqiSignI.ValidatePublicKey([.. PublicKey, 0]));
        Assert.IsFalse(SqiSignI.ValidatePublicKey(new byte[83]));
    }

    [TestMethod]
    public void CheckFieldBoundsAndPublicBasis()
    {
        foreach (int offset in new[] { 0, 41 })
        {
            var key = PublicKey;
            var signature = Signature;
            key.AsSpan(offset, 40).Fill(0xff);
            key[offset + 40] = 0x2f; // p
            key.AsSpan(offset, 41).CopyTo(signature.AsSpan(offset));
            Assert.IsFalse(SqiSignI.ValidatePublicKey(key));
            Assert.IsFalse(SqiSignI.Verify(Message, PublicKey, signature));
            key[offset + 40]++;
            Assert.IsFalse(SqiSignI.ValidatePublicKey(key));
        }
        var invalid = new byte[83];
        invalid[82] = 2;
        Assert.IsFalse(SqiSignI.ValidatePublicKey(invalid));
        invalid[0] = 2;
        Assert.IsFalse(SqiSignI.ValidatePublicKey(invalid));
        invalid = PublicKey;
        invalid[^1] ^= 1;
        Assert.IsFalse(SqiSignI.ValidatePublicKey(invalid));
        invalid = PublicKey;
        invalid[0] ^= 1;
        Assert.IsFalse(SqiSignI.ValidatePublicKey(invalid));
    }

    [TestMethod]
    public void FallbackHintsAreOutsideTheNeoProfile()
    {
        for (byte hint = 0; hint < 2; hint++)
        {
            var key = PublicKey;
            key[82] = hint;
            Assert.IsFalse(SqiSignI.ValidatePublicKey(key));
            Assert.IsFalse(SqiSignI.Verify(Message, key, Signature));
            foreach (int offset in new[] { 198, 199 })
            {
                var signature = Signature;
                signature[offset] = hint;
                Assert.IsFalse(SqiSignI.Verify(Message, PublicKey, signature));
            }
        }
    }

    [TestMethod]
    public void FreshKeysSignTheExactDigest()
    {
        var (pk, sk) = SqiSignI.GenerateKeyPair();
        try
        {
            Assert.HasCount(83, pk);
            Assert.HasCount(270, sk);
            Assert.AreSequenceEqual(pk, SqiSignI.GetPublicKey(sk));
            var digest = SHA256.HashData("Neo SQIsign-I interoperability"u8);
            var signature = SqiSignI.Sign(digest, sk);
            Assert.HasCount(200, signature);
            Assert.IsTrue(SqiSignI.Verify(digest, pk, signature));
            Assert.IsFalse(SqiSignI.Verify(digest, PublicKey, signature));
            var emptySignature = SqiSignI.Sign([], sk);
            Assert.HasCount(200, emptySignature);
            Assert.IsTrue(SqiSignI.Verify([], pk, emptySignature));
            Assert.IsFalse(SqiSignI.Verify([], PublicKey, Signature));
            digest[0] ^= 1;
            Assert.IsFalse(SqiSignI.Verify(digest, pk, signature));
            Assert.ThrowsExactly<ArgumentException>(() => SqiSignI.GetPublicKey(new byte[32]));
            Assert.ThrowsExactly<ArgumentException>(() => SqiSignI.Sign(digest, new byte[270]));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(sk);
        }
    }
}
