// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.SmartContract.Native;
using System;
using System.Linq;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class UT_Falcon1024
{
    private static (byte[] Digest, byte[] PublicKey, byte[] Signature) Vector()
    {
        using var stream = typeof(Falcon1024).Assembly.GetManifestResourceStream("Neo.Falcon1024.kat");
        Assert.IsNotNull(stream);
        Assert.AreEqual(3105L, stream.Length);
        byte[] digest = new byte[32], publicKey = new byte[1793], signature = new byte[1280];
        stream.ReadExactly(digest);
        stream.ReadExactly(publicKey);
        stream.ReadExactly(signature);
        return (digest, publicKey, signature);
    }

    [TestMethod]
    public void PqCleanKnownAnswerAndSeedAgree()
    {
        var (digest, key, signature) = Vector();
        Falcon1024.SelfTest();
        Assert.IsTrue(Falcon1024.ValidatePublicKey(key));
        Assert.IsTrue(Falcon1024.Verify(digest, key, signature));
        var seed = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        Assert.AreSequenceEqual(seed.Reverse().ToArray(), digest);
        Assert.AreSequenceEqual(key, Falcon1024.DerivePublicKey(seed));
        var signed = Falcon1024.Sign(seed, digest);
        Assert.HasCount(1280, signed);
        Assert.AreEqual((byte)0x3a, signed[0]);
        Assert.IsTrue(Falcon1024.Verify(digest, key, signed));
    }

    [TestMethod]
    public void EncodedPublicKeyRequiresExactHeaderAndEveryCoefficientInRange()
    {
        var (digest, key, signature) = Vector();
        Assert.IsFalse(Falcon1024.ValidatePublicKey(key.AsSpan(1)));
        Assert.IsFalse(Falcon1024.ValidatePublicKey([.. key, 0]));
        key[0] = 0x09;
        Assert.IsFalse(Falcon1024.ValidatePublicKey(key));
        Assert.IsFalse(Falcon1024.Verify(digest, key, signature));
        key[0] = 0x0a;
        key[1] = 0xc0;
        key[2] &= 3; // 12288, last valid coefficient.
        Assert.IsTrue(Falcon1024.ValidatePublicKey(key));
        key[2] |= 4;
        Assert.IsFalse(Falcon1024.ValidatePublicKey(key));
        key[2] &= 3;
        key[^2] |= 0x3f;
        key[^1] = 0xff;
        Assert.IsFalse(Falcon1024.ValidatePublicKey(key));
    }

    [TestMethod]
    public void DigestAndDetachedSignatureMustMatchExactly()
    {
        var (digest, key, signature) = Vector();
        Assert.IsFalse(Falcon1024.Verify(digest.AsSpan(1), key, signature));
        Assert.IsFalse(Falcon1024.Verify([.. digest, 0], key, signature));
        Assert.IsFalse(Falcon1024.Verify(digest, key, signature.AsSpan(0, 1279)));
        Assert.IsFalse(Falcon1024.Verify(digest, key, [.. signature, 0]));
        digest[0] ^= 1;
        Assert.IsFalse(Falcon1024.Verify(digest, key, signature));
        digest[0] ^= 1;
        Assert.AreEqual((byte)0, signature[416]); // coefficient 312 is +0
        signature[416] ^= 0x80;
        Assert.IsFalse(Falcon1024.Verify(digest, key, signature), "negative zero");
        signature[416] ^= 0x80;
        Assert.AreEqual((byte)8, signature[1268]); // terminator, three unused bits
        foreach (int index in new[] { 0, 1, 40, 41, 1268, 1269, signature.Length - 1 })
        {
            signature[index] ^= 1;
            Assert.IsFalse(Falcon1024.Verify(digest, key, signature), $"byte {index}");
            signature[index] ^= 1;
        }
        signature.AsSpan(41).Clear();
        Assert.IsFalse(Falcon1024.Verify(digest, key, signature));
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(31)]
    [DataRow(33)]
    public void InvalidWalletInputFailsBeforeKeyGeneration(int size)
    {
        byte[] bad = new byte[size];
        Assert.ThrowsExactly<ArgumentException>(() => Falcon1024.DerivePublicKey(bad));
        Assert.ThrowsExactly<ArgumentException>(() => Falcon1024.Sign(bad, new byte[32]));
        Assert.ThrowsExactly<ArgumentException>(() => Falcon1024.Sign(new byte[32], bad));
    }
}
