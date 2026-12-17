// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Digests;
using Org.BouncyCastle.Pqc.Crypto.Falcon;
using Org.BouncyCastle.Security;
using System;
using System.Security.Cryptography;

namespace Neo.SmartContract.Native;

/// <summary>Falcon-padded-1024 wire encoding over the pinned compressed Falcon provider.</summary>
internal static class Falcon1024
{
    internal const int PublicKeySize = 1793;
    internal const int SignatureSize = 1280;
    private const byte PublicKeyTag = 0x0a;
    private const byte SignatureTag = 0x3a;
    private const int DigestSize = 32;
    private const int NonceSize = 40;
    private const int Degree = 1024;
    private const int Modulus = 12289;

    internal static bool ValidatePublicKey(ReadOnlySpan<byte> publicKey)
    {
        if (publicKey.Length != PublicKeySize || publicKey[0] != PublicKeyTag) return false;
        // The 1,024 unsigned 14-bit coefficients fill exactly 1,792 bytes, MSB first.
        uint bits = 0;
        int available = 0;
        foreach (byte octet in publicKey[1..])
        {
            bits = (bits << 8) | octet;
            available += 8;
            if (available < 14) continue;
            available -= 14;
            if (((bits >> available) & 0x3fff) >= Modulus) return false;
        }
        return true;
    }

    internal static bool Verify(ReadOnlySpan<byte> message, ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature)
    {
        if (message.Length != DigestSize || signature.Length != SignatureSize ||
            signature[0] != SignatureTag || !ValidatePublicKey(publicKey)) return false;

        // Every coefficient ends in a one bit. Only padding can occupy an entire
        // trailing zero byte. The provider checks unused bits and exact consumption.
        var compressed = signature.TrimEnd((byte)0);
        if (compressed.Length < 1 + NonceSize + Degree * 9 / 8) return false;
        var verifier = new FalconSigner();
        verifier.Init(false, new FalconPublicKeyParameters(FalconParameters.falcon_1024, publicKey[1..].ToArray()));
        return verifier.VerifySignature(message.ToArray(), compressed.ToArray());
    }

    internal static byte[] DerivePublicKey(ReadOnlySpan<byte> seed)
    {
        var key = (FalconPublicKeyParameters)Generate(seed).Public;
        return [PublicKeyTag, .. key.GetEncoded()];
    }

    internal static byte[] Sign(ReadOnlySpan<byte> seed, ReadOnlySpan<byte> message)
    {
        if (message.Length != DigestSize)
            throw new ArgumentException("Falcon requires a 32-byte custody digest.", nameof(message));
        var signer = new FalconSigner();
        signer.Init(true, Generate(seed).Private);
        var digest = message.ToArray();
        // Fresh signing randomness for each attempt. Never truncate a long encoding.
        for (int attempt = 0; attempt < 16; attempt++)
        {
            var signature = signer.GenerateSignature(digest);
            if (signature.Length > SignatureSize) continue;
            Array.Resize(ref signature, SignatureSize);
            return signature;
        }
        throw new CryptographicException("Falcon signatures exceeded the padded wire size in 16 attempts.");
    }

    private static AsymmetricCipherKeyPair Generate(ReadOnlySpan<byte> seed)
    {
        if (seed.Length != 32)
            throw new ArgumentException("Falcon requires a 32-byte wallet seed.", nameof(seed));
        ReadOnlySpan<byte> domain = "neo-pq-falcon1024/v1"u8;
        var shake = new ShakeDigest(256);
        shake.Update((byte)domain.Length);
        shake.BlockUpdate(domain);
        shake.BlockUpdate(seed);
        byte[] material = new byte[48];
        try
        {
            shake.OutputFinal(material, 0, material.Length);
            var generator = new FalconKeyPairGenerator();
            generator.Init(new FalconKeyGenerationParameters(new KeyMaterial(material), FalconParameters.falcon_1024));
            return generator.GenerateKeyPair();
        }
        finally
        {
            CryptographicOperations.ZeroMemory(material);
        }
    }

    // Bouncy Castle 2.6.2 takes one 48-byte keygen seed. Fail on a changed
    // consumption pattern instead of repeating seed bytes or drawing fresh ones.
    private sealed class KeyMaterial(byte[] seed) : SecureRandom
    {
        private bool used;
        public override void NextBytes(byte[] buf) => NextBytes(buf.AsSpan());
        public override void NextBytes(byte[] buf, int off, int len) => NextBytes(buf.AsSpan(off, len));
        public override void NextBytes(Span<byte> buf)
        {
            if (used || buf.Length != seed.Length)
                throw new CryptographicException("Unexpected Falcon key generation randomness request.");
            used = true;
            seed.CopyTo(buf);
        }
    }

    internal static void SelfTest(Func<byte[], byte[], byte[], bool>? verify = null)
    {
        using var stream = typeof(Falcon1024).Assembly.GetManifestResourceStream("Neo.Falcon1024.kat");
        if (stream?.Length != DigestSize + PublicKeySize + SignatureSize)
            throw new InvalidOperationException("Startup self-check failed: Falcon-padded-1024 missing or malformed vector.");
        byte[] digest = new byte[DigestSize], publicKey = new byte[PublicKeySize], signature = new byte[SignatureSize];
        stream.ReadExactly(digest);
        stream.ReadExactly(publicKey);
        stream.ReadExactly(signature);
        verify ??= (message, key, raw) => Verify(message, key, raw);
        if (!verify(digest, publicKey, signature))
            throw new InvalidOperationException("Startup self-check failed: Falcon-padded-1024 rejected known answer.");
        signature[1] ^= 1;
        if (verify(digest, publicKey, signature))
            throw new InvalidOperationException("Startup self-check failed: Falcon-padded-1024 accepted tampered signature.");
    }
}
