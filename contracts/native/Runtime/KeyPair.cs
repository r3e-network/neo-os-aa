// Copyright (C) 2015-2026 The Neo Project.
//
// KeyPair.cs file belongs to the neo project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or http://www.opensource.org/licenses/mit-license.php
// for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.Cryptography;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.Wallets.NEP6;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using System;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using static Neo.Wallets.Helper;
using ECCurve = Neo.Cryptography.ECC.ECCurve;
using ECPoint = Neo.Cryptography.ECC.ECPoint;

namespace Neo.Wallets
{
    /// <summary>
    /// Represents a private/public key pair in wallets, under any signature scheme the platform can verify.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A key pair contains a scheme ID, its private material and the corresponding wire public key. The scheme
    /// decides everything else: the public key size, the signature size, the verification mode and the verification
    /// script the account's address is the hash of.
    /// </para>
    /// <para>
    /// SQIsign uses a trusted expanded key. Other active PQ providers use a 32-byte seed.
    /// Post-quantum secrets MUST NOT be encoded as NEP-2 or WIF.
    /// </para>
    /// </remarks>
    public class KeyPair : IEquatable<KeyPair>
    {
        /// <summary>
        /// The ECDSA scalar, PQ seed or expanded SQIsign secret key.
        /// </summary>
        public readonly byte[] PrivateKey;

        /// <summary>The elliptic-curve point of an ECDSA key, or <see langword="null"/> for a post-quantum key.</summary>
        private readonly ECPoint? m_publicKey;

        /// <summary>The signature scheme this key belongs to. Never <c>0x00</c>.</summary>
        public byte SchemeId { get; }

        /// <summary>The name the platform gives this scheme, for a message a human reads.</summary>
        public string SchemeName { get; }

        /// <summary>The public key in the wire encoding of <see cref="SchemeId"/>.</summary>
        public byte[] PublicKeyBytes { get; }

        /// <summary>
        /// The registry key hash of this key: <c>SHA-256(U8(schemeId) ‖ publicKey)</c>. The scheme id is hashed in, so
        /// the same key bytes can never resolve as the key of another scheme.
        /// </summary>
        public byte[] KeyHash { get; }

        /// <summary>
        /// The canonical verification script of this key. The account's address is its script hash, so no public key
        /// larger than a script ever enters an address: a new single-key account uses the initial key hash prefix in its proxy.
        /// </summary>
        public byte[] VerificationScript { get; }

        /// <summary>The address this key controls: the script hash of <see cref="VerificationScript"/>.</summary>
        public UInt160 ScriptHash => VerificationScript.ToScriptHash();

        /// <summary>
        /// The public key as an elliptic-curve point.
        /// </summary>
        /// <exception cref="InvalidOperationException">The scheme is not one of the two ECDSA schemes.</exception>
        public ECPoint PublicKey => m_publicKey ?? throw new InvalidOperationException(
            $"A {SchemeName} key has no elliptic-curve point; read {nameof(PublicKeyBytes)} instead.");

        /// <summary>
        /// The hash of the public key.
        /// </summary>
        /// <exception cref="InvalidOperationException">The scheme is not one of the two ECDSA schemes.</exception>
        public UInt160 PublicKeyHash => PublicKey.EncodePoint(true).ToScriptHash();

        /// <summary>
        /// Initializes a new instance of the KeyPair class using the specified private key.
        /// </summary>
        /// <remarks>This constructor defaults to using the Secp256r1 (NIST P-256) elliptic curve. Use the other
        /// constructor to specify a different curve if needed.</remarks>
        /// <param name="privateKey">A byte array containing the private key to use for generating the key pair.</param>
        public KeyPair(byte[] privateKey) : this(privateKey, ECCurve.Secp256r1)
        {
        }

        /// <summary>
        /// Initializes a new instance of the KeyPair class using the specified private key and elliptic curve.
        /// </summary>
        /// <remarks>If privateKey is 32 bytes, the public key is derived from the curve's generator point and the
        /// private key. For longer privateKey values, the public key is extracted from the provided bytes. The format of
        /// privateKey must match the expected format for the specified curve.</remarks>
        /// <param name="privateKey">A byte array containing the private key. Must be 32, 96, or 104 bytes in length, depending on the key format.</param>
        /// <param name="curve">The elliptic curve to use for key generation and public key derivation.</param>
        /// <exception cref="ArgumentException">Thrown if privateKey is not 32, 96, or 104 bytes in length.</exception>
        private static void ValidateEcdsaScalar(ReadOnlySpan<byte> scalar, ECCurve curve)
        {
            var d = new Org.BouncyCastle.Math.BigInteger(1, scalar);
            if (d.SignValue <= 0 || d.CompareTo(curve.BouncyCastleDomainParams.N) >= 0)
                throw new ArgumentException("ECDSA private scalar must be in [1, n - 1].", nameof(scalar));
        }

        public KeyPair(byte[] privateKey, ECCurve curve)
        {
            if (privateKey.Length != 32 && privateKey.Length != 96 && privateKey.Length != 104)
                throw new ArgumentException($"Invalid private key length: {privateKey.Length}", nameof(privateKey));
            PrivateKey = privateKey[^32..];
            m_publicKey = privateKey.Length == 32 ? curve.G * privateKey : ECPoint.FromBytes(privateKey, curve);
            SchemeId = curve == ECCurve.Secp256k1
                ? SignatureScheme.Secp256k1Sha256
                : SignatureScheme.Secp256r1Sha256;
            SchemeName = SchemeId == SignatureScheme.Secp256k1Sha256 ? "secp256k1SHA256" : "secp256r1SHA256";
            PublicKeyBytes = m_publicKey.EncodePoint(true);
            KeyHash = CryptoLib.ComputeKeyHash(SchemeId, PublicKeyBytes);
            // secp256r1 keeps the 40-byte legacy template; non-legacy schemes use the account proxy.
            VerificationScript = SchemeId == SignatureScheme.Secp256r1Sha256
                ? Contract.CreateSignatureRedeemScript(m_publicKey)
                : SmartAccountProtocol.CreateProxyScript(SmartAccountProtocol.GetAccountIdFromKeyHash(KeyHash));
        }

        /// <summary>
        /// Initializes a key pair from trusted scheme-specific private material.
        /// </summary>
        /// <remarks>
        /// SQIsign embeds the public key in the provider's expanded secret. The signer verifies
        /// the resulting signature before returning it. Only import authenticated provider output.
        /// </remarks>
        /// <param name="secret">An ECDSA scalar, a PQ seed or the SQIsign provider's 270-byte secret.</param>
        /// <param name="schemeId">The signature scheme id, from <see cref="SignatureScheme"/>.</param>
        /// <exception cref="ArgumentException">Unknown ID or invalid private material.</exception>
        /// <exception cref="NotSupportedException">The scheme is assigned but has no vetted implementation.</exception>
        public KeyPair(byte[] secret, byte schemeId)
        {
            ArgumentNullException.ThrowIfNull(secret);
            if (!CryptoLib.TryGetScheme(schemeId, out CryptoLib.SignatureSchemeInfo info))
                throw new ArgumentException(CryptoLib.ErrorSchemeInvalid, nameof(schemeId));
            bool isSlh = info.Id == SignatureScheme.SlhDsaSha2128s;
            if (info.Id != SignatureScheme.SqiSignI && secret.Length != 32 && !(isSlh && secret.Length == 48))
                throw new ArgumentException(
                    isSlh ? $"A {info.Name} key requires a 32-byte xi seed or 48-byte FIPS 205 seed." : $"A {info.Name} key is derived from exactly 32 bytes.",
                    nameof(secret));

            byte[] publicKeyBytes;
            ECPoint? point = null;
            switch (info.Id)
            {
                case SignatureScheme.Secp256r1Sha256:
                case SignatureScheme.Secp256k1Sha256:
                    ECCurve ecCurve = info.Id == SignatureScheme.Secp256r1Sha256 ? ECCurve.Secp256r1 : ECCurve.Secp256k1;
                    ValidateEcdsaScalar(secret, ecCurve);
                    point = ecCurve.G * secret;
                    publicKeyBytes = point.EncodePoint(true);
                    break;
                case SignatureScheme.UovIsPkc:
                    (publicKeyBytes, byte[] secretKey) = UovIsPkcNative.GenerateKeyPair(secret);
                    CryptographicOperations.ZeroMemory(secretKey);
                    break;
                case SignatureScheme.SqiSignI:
                    publicKeyBytes = SqiSignI.GetPublicKey(secret);
                    break;
                case SignatureScheme.FalconPadded1024:
                    publicKeyBytes = Falcon1024.DerivePublicKey(secret);
                    break;
                case SignatureScheme.MlDsa65:
                    publicKeyBytes = MLDsaPrivateKeyParameters
                        .FromSeed(MLDsaParameters.ml_dsa_65, secret)
                        .GetPublicKeyEncoded();
                    break;
                case SignatureScheme.SlhDsaSha2128s:
                    byte[] seed48 = secret.Length == 32 ? ExpandSlhDsa128sSeed(secret) : secret[..];
                    try
                    {
                        publicKeyBytes = DeriveSlhDsa128sKeyPair(seed48).Public.GetEncoded();
                    }
                    finally
                    {
                        CryptographicOperations.ZeroMemory(seed48);
                    }
                    break;
                default:
                    throw new NotSupportedException(CryptoLib.ErrorSchemeUnavailable);
            }

            PrivateKey = secret[..];
            SchemeId = info.Id;
            SchemeName = info.Name;
            PublicKeyBytes = publicKeyBytes;
            KeyHash = CryptoLib.ComputeKeyHash(info.Id, publicKeyBytes);
            VerificationScript = point is not null && info.Id == SignatureScheme.Secp256r1Sha256
                ? Contract.CreateSignatureRedeemScript(point)
                : SmartAccountProtocol.CreateProxyScript(SmartAccountProtocol.GetAccountIdFromKeyHash(KeyHash));
            m_publicKey = point;
        }

        /// <summary>
        /// Generates a fresh key pair of one scheme from a cryptographically secure source.
        /// </summary>
        /// <param name="schemeId">The signature scheme id, from <see cref="SignatureScheme"/>.</param>
        /// <exception cref="ArgumentException">The scheme id is not assigned.</exception>
        /// <exception cref="NotSupportedException">The scheme is assigned but has no vetted implementation.</exception>
        public static KeyPair Create(byte schemeId)
        {
            if (schemeId == SignatureScheme.SqiSignI)
            {
                var (_, expanded) = SqiSignI.GenerateKeyPair();
                try { return new KeyPair(expanded, schemeId); }
                finally { CryptographicOperations.ZeroMemory(expanded); }
            }
            byte[] secret = new byte[32];
            try
            {
                while (true)
                {
                    RandomNumberGenerator.Fill(secret);
                    try
                    {
                        return new KeyPair(secret, schemeId);
                    }
                    catch (ArgumentException) when (schemeId is SignatureScheme.Secp256r1Sha256 or SignatureScheme.Secp256k1Sha256)
                    {
                        // An ECDSA scalar outside [1, n-1]: draw again.
                    }
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(secret);
            }
        }

        /// <summary>
        /// Signs a 32-byte digest exactly as the scheme verifies it. The ECDSA schemes sign the digest prehashed and
        /// the post-quantum schemes sign it in pure mode, so a signer never hashes a second time: the digest handed
        /// here is the protocol digest (<c>DsaTx</c>, or <c>DsaAdmin</c>).
        /// </summary>
        /// <param name="digest">The 32-byte digest to sign.</param>
        /// <returns>The signature in the wire encoding of <see cref="SchemeId"/>.</returns>
        /// <exception cref="ArgumentException">The digest is not 32 bytes.</exception>
        /// <exception cref="NotSupportedException">The scheme is assigned but has no vetted implementation.</exception>
        public byte[] Sign(ReadOnlySpan<byte> digest)
        {
            RequireProtocolDigest(digest);
            return SchemeId switch
            {
                SignatureScheme.Secp256r1Sha256 or SignatureScheme.Secp256k1Sha256 =>
                    CryptoLib.SignEcdsaPrehashedCanonical(SchemeId, digest, PrivateKey),
                SignatureScheme.MlDsa65 => SignMlDsa65(digest, PrivateKey),
                SignatureScheme.UovIsPkc => SignUovIsPkc(digest, PrivateKey),
                SignatureScheme.SqiSignI => SqiSignI.Sign(digest, PrivateKey),
                SignatureScheme.FalconPadded1024 => Falcon1024.Sign(PrivateKey, digest),
                SignatureScheme.SlhDsaSha2128s => SignSlhDsa128s(digest, PrivateKey),
                _ => throw new NotSupportedException(CryptoLib.ErrorSchemeUnavailable),
            };
        }

        private static void RequireProtocolDigest(ReadOnlySpan<byte> digest)
        {
            if (digest.Length != CryptoLib.KeyHashSize)
                throw new ArgumentException($"A custody digest is exactly {CryptoLib.KeyHashSize} bytes.", nameof(digest));
        }

        /// <summary>
        /// Deterministically expands a 32-byte <c>neo-pq-seed/v1</c> <c>xi</c> seed into the 48-byte FIPS 205
        /// <c>(SK.seed[16] || SK.prf[16] || PK.seed[16])</c> material for <c>SLH-DSA-SHA2-128s-pure</c>:
        /// <c>SHAKE256(U8(17) || UTF8("neo-pq-slh128s/v1") || xi(32 B), 48 bytes)</c>.
        /// </summary>
        public static byte[] ExpandSlhDsa128sSeed(ReadOnlySpan<byte> xi32)
        {
            if (xi32.Length != 32)
                throw new ArgumentException("A neo-pq-seed/v1 xi seed is 32 bytes.", nameof(xi32));
            ReadOnlySpan<byte> domain = "neo-pq-slh128s/v1"u8;
            var shake = new Org.BouncyCastle.Crypto.Digests.ShakeDigest(256);
            shake.Update((byte)domain.Length);
            shake.BlockUpdate(domain);
            shake.BlockUpdate(xi32);
            byte[] seed48 = new byte[48];
            shake.OutputFinal(seed48, 0, seed48.Length);
            return seed48;
        }

        private static (SlhDsaPublicKeyParameters Public, SlhDsaPrivateKeyParameters Private) DeriveSlhDsa128sKeyPair(byte[] seed48)
        {
            var gen = new SlhDsaKeyPairGenerator();
            gen.Init(new SlhDsaKeyGenerationParameters(new FixedSeedSecureRandom(seed48), SlhDsaParameters.slh_dsa_sha2_128s));
            var kp = gen.GenerateKeyPair();
            return ((SlhDsaPublicKeyParameters)kp.Public, (SlhDsaPrivateKeyParameters)kp.Private);
        }

        /// <summary>Signs a 32-byte digest with SLH-DSA-SHA2-128s (FIPS 205, pure mode) from a 32-byte xi or 48-byte FIPS 205 seed.</summary>
        public static byte[] SignSlhDsa128s(ReadOnlySpan<byte> digest, ReadOnlySpan<byte> seed)
        {
            RequireProtocolDigest(digest);
            if (seed.Length != 32 && seed.Length != 48)
                throw new ArgumentException("An SLH-DSA-SHA2-128s seed must be 32 bytes (xi) or 48 bytes (SK.seed || SK.prf || PK.seed).", nameof(seed));
            byte[] seed48 = seed.Length == 32 ? ExpandSlhDsa128sSeed(seed) : seed.ToArray();
            try
            {
                (_, SlhDsaPrivateKeyParameters key) = DeriveSlhDsa128sKeyPair(seed48);
                SlhDsaSigner signer = new(SlhDsaParameters.slh_dsa_sha2_128s, false);
                signer.Init(true, key);
                byte[] message = digest.ToArray();
                signer.BlockUpdate(message, 0, message.Length);
                return signer.GenerateSignature();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(seed48);
            }
        }

        private sealed class FixedSeedSecureRandom(byte[] seed) : Org.BouncyCastle.Security.SecureRandom
        {
            private int _pos;
            public override void NextBytes(byte[] buf) => NextBytes(buf.AsSpan());
            public override void NextBytes(byte[] buf, int off, int len) => NextBytes(buf.AsSpan(off, len));
            public override void NextBytes(Span<byte> buf)
            {
                for (int i = 0; i < buf.Length; i++) buf[i] = seed[_pos++ % seed.Length];
            }
        }

        /// <summary>
        /// Signs a 32-byte digest with UOV-Is-pkc, in pure mode, through the platform's own native library: the very
        /// implementation a node later verifies with, so a wallet and the chain can never disagree about a signature.
        /// </summary>
        /// <remarks>
        /// The 348,704-byte secret key is expanded from the 32-byte seed and cleared again before this returns, so a
        /// wallet never holds more than the seed. The 16-byte salt is not secret (it is carried in the signature), but
        /// it must be freshly drawn from a cryptographically secure source for every signature as the scheme's usage
        /// contract requires; repeating the same key, message and salt reproduces the same signature deterministically.
        /// </remarks>
        /// <param name="digest">The 32-byte digest to sign.</param>
        /// <param name="seed">The 32-byte seed the key pair is derived from.</param>
        /// <returns>The 96-byte signature.</returns>
        /// <exception cref="ArgumentException">A buffer is not the exact wire length.</exception>
        /// <exception cref="NotSupportedException">The native library is not present or does not export the entry point.</exception>
        public static byte[] SignUovIsPkc(ReadOnlySpan<byte> digest, ReadOnlySpan<byte> seed)
        {
            RequireProtocolDigest(digest);
            if (seed.Length != UovIsPkcNative.SeedSize)
                throw new ArgumentException($"A UOV-Is-pkc seed is exactly {UovIsPkcNative.SeedSize} bytes.", nameof(seed));
            (_, byte[] secretKey) = UovIsPkcNative.GenerateKeyPair(seed);
            try
            {
                Span<byte> salt = stackalloc byte[UovIsPkcNative.SaltSize];
                RandomNumberGenerator.Fill(salt);
                return UovIsPkcNative.Sign(digest, secretKey, salt);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(secretKey);
            }
        }

        /// <summary>
        /// Signs a 32-byte digest with ML-DSA-65, in pure mode. The key pair is derived from the 32-byte seed exactly
        /// as <see cref="MLDsaPrivateKeyParameters.FromSeed(MLDsaParameters, byte[])"/> defines it.
        /// </summary>
        /// <param name="digest">The 32-byte digest to sign.</param>
        /// <param name="seed">The 32-byte seed the key pair is derived from.</param>
        /// <returns>The 3,309-byte signature.</returns>
        /// <exception cref="ArgumentException">The seed is not the length FIPS 204 requires.</exception>
        public static byte[] SignMlDsa65(ReadOnlySpan<byte> digest, ReadOnlySpan<byte> seed)
        {
            RequireProtocolDigest(digest);
            if (seed.Length != 32)
                throw new ArgumentException("An ML-DSA-65 seed is exactly 32 bytes.", nameof(seed));
            byte[] seedCopy = seed.ToArray();
            try
            {
                MLDsaPrivateKeyParameters key = MLDsaPrivateKeyParameters.FromSeed(MLDsaParameters.ml_dsa_65, seedCopy);
                // Hedged, not deterministic: FIPS 204's own default, so a fault or a repeated message can never reuse a nonce.
                MLDsaSigner signer = new(MLDsaParameters.ml_dsa_65, false);
                signer.Init(true, key);
                byte[] message = digest.ToArray();
                signer.BlockUpdate(message, 0, message.Length);
                return signer.GenerateSignature();
            }
            finally
            {
                CryptographicOperations.ZeroMemory(seedCopy);
            }
        }

        public bool Equals(KeyPair? other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (other is null) return false;
            return SchemeId == other.SchemeId && PublicKeyBytes.AsSpan().SequenceEqual(other.PublicKeyBytes);
        }

        public override bool Equals(object? obj)
        {
            return Equals(obj as KeyPair);
        }

        /// <summary>
        /// Exports the private key in WIF format.
        /// </summary>
        /// <returns>The private key in WIF format.</returns>
        /// <exception cref="InvalidOperationException">The scheme is not one of the two ECDSA schemes; WIF carries no scheme id.</exception>
        public string Export()
        {
            if (m_publicKey is null)
                throw new InvalidOperationException($"WIF names no scheme, so a {SchemeName} key cannot be exported as WIF.");
            Span<byte> data = stackalloc byte[34];
            data[0] = 0x80;
            PrivateKey.CopyTo(data[1..]);
            data[33] = 0x01;
            string wif = Base58.Base58CheckEncode(data);
            CryptographicOperations.ZeroMemory(data);
            return wif;
        }

        /// <summary>
        /// Exports the private key in NEP-2 format.
        /// </summary>
        /// <param name="passphrase">The passphrase of the private key.</param>
        /// <param name="version">The address version.</param>
        /// <param name="N">The N field of the <see cref="ScryptParameters"/> to be used.</param>
        /// <param name="r">The R field of the <see cref="ScryptParameters"/> to be used.</param>
        /// <param name="p">The P field of the <see cref="ScryptParameters"/> to be used.</param>
        /// <returns>The private key in NEP-2 format.</returns>
        public string Export(string passphrase, byte version, int N = 16384, int r = 8, int p = 8)
        {
            byte[] passphrasedata = Encoding.UTF8.GetBytes(passphrase);
            try
            {
                return Export(passphrasedata, version, N, r, p);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(passphrasedata);
            }
        }

        /// <summary>
        /// Exports the private key in NEP-2 format.
        /// </summary>
        /// <remarks>
        /// The 32-byte payload is the secret of every scheme, and the address hash is taken over the scheme's own
        /// verification script, so one NEP-2 string identifies exactly one key of exactly one scheme.
        /// </remarks>
        /// <param name="passphrase">The passphrase of the private key.</param>
        /// <param name="version">The address version.</param>
        /// <param name="N">The N field of the <see cref="ScryptParameters"/> to be used.</param>
        /// <param name="r">The R field of the <see cref="ScryptParameters"/> to be used.</param>
        /// <param name="p">The P field of the <see cref="ScryptParameters"/> to be used.</param>
        /// <returns>The private key in NEP-2 format.</returns>
        public string Export(byte[] passphrase, byte version, int N = 16384, int r = 8, int p = 8)
        {
            if (m_publicKey is null)
                throw new InvalidOperationException("Post-quantum keys MUST NOT be exported in NEP-2 format (REQ-SA-WALLET-001).");
            UInt160 script_hash = VerificationScript.ToScriptHash();
            string address = script_hash.ToAddress(version);
            byte[] addresshash = Encoding.ASCII.GetBytes(address).Sha256().Sha256()[..4];
            byte[] derivedkey = SCrypt.Generate(passphrase, addresshash, N, r, p, 64);
            byte[] derivedhalf1 = derivedkey[..32];
            byte[] derivedhalf2 = derivedkey[32..];
            byte[] xored = XOR(PrivateKey, derivedhalf1);
            byte[] encryptedkey;
            try
            {
                encryptedkey = Encrypt(xored, derivedhalf2);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(derivedkey);
                CryptographicOperations.ZeroMemory(derivedhalf1);
                CryptographicOperations.ZeroMemory(derivedhalf2);
                CryptographicOperations.ZeroMemory(xored);
            }
            Span<byte> buffer = stackalloc byte[39];
            buffer[0] = 0x01;
            buffer[1] = 0x42;
            buffer[2] = 0xe0;
            addresshash.CopyTo(buffer[3..]);
            encryptedkey.CopyTo(buffer[7..]);
            return Base58.Base58CheckEncode(buffer);
        }

        private static byte[] Encrypt(byte[] data, byte[] key)
        {
            using Aes aes = Aes.Create();
            aes.Key = key;
            aes.Mode = CipherMode.ECB;
            aes.Padding = PaddingMode.None;
            using ICryptoTransform encryptor = aes.CreateEncryptor();
            return encryptor.TransformFinalBlock(data, 0, data.Length);
        }

        public override int GetHashCode()
        {
            HashCode hash = new();
            hash.Add(SchemeId);
            hash.AddBytes(PublicKeyBytes);
            return hash.ToHashCode();
        }

        public override string ToString()
        {
            // An ECDSA key prints as its compressed point, exactly as it always has.
            return m_publicKey is not null ? m_publicKey.ToString() : Convert.ToHexString(PublicKeyBytes).ToLowerInvariant();
        }
    }
}
