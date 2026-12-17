// Copyright (C) 2015-2026 The Neo Project.
//
// CryptoLib.PostQuantum.cs file belongs to the neo project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the repository or
// http://www.opensource.org/licenses/mit-license.php
// for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.Cryptography;
using Neo.Cryptography.ECC;
using Neo.Persistence;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Security.Cryptography;
using Array = Neo.VM.Types.Array;
using ECCurve = Neo.Cryptography.ECC.ECCurve;
using ECPoint = Neo.Cryptography.ECC.ECPoint;

namespace Neo.SmartContract.Native
{
    /// <summary>
    /// Extensible cross-family identifier space (<c>0x01..0xFF</c>; initial table <c>0x01..0x09</c>).
    /// An assigned id is never reused for another algorithm; <c>0x00</c> is invalid and <c>0x05</c> is permanently reserved.
    /// </summary>
    public static class SignatureScheme
    {
        /// <summary>secp256r1 + SHA-256, 33-byte compressed point, 64-byte signature, prehashed.</summary>
        public const byte Secp256r1Sha256 = 0x01;

        /// <summary>secp256k1 + SHA-256, 33-byte compressed point, 64-byte signature, prehashed.</summary>
        public const byte Secp256k1Sha256 = 0x02;

        /// <summary>UOV-Is-pkc (OV(16,160,64)), 66,576-byte public key, 96-byte signature, pure.</summary>
        public const byte UovIsPkc = 0x03;

        /// <summary>ML-DSA-65 (FIPS 204, empty context), 1,952-byte public key, 3,309-byte signature, pure. Active at HF_Iara.</summary>
        public const byte MlDsa65 = 0x04;

        /// <summary>FN-DSA-512 profile id, permanently reserved for an independently vetted profile.</summary>
        public const byte FnDsa512 = 0x05;

        /// <summary>Falcon-padded-512, 897-byte public key, 666-byte signature, pure. Reserved at launch.</summary>
        public const byte FalconPadded512 = 0x06;

        /// <summary>SLH-DSA-SHA2-128s-pure (FIPS 205), 32-byte public key, 7,856-byte signature, pure. Reserved at launch.</summary>
        public const byte SlhDsaSha2128s = 0x07;

        /// <summary>SQIsign-I p324_3 with direct basis hints, 83-byte public key and 200-byte signature.</summary>
        public const byte SqiSignI = 0x08;

        /// <summary>Falcon-padded-1024 with a 1,793-byte public key and 1,280-byte signature.</summary>
        public const byte FalconPadded1024 = 0x09;
    }

    /// <summary>
    /// Wire adoption status of a signature scheme at an execution height (spec §2 / REQ-SA-SCHEME-002).
    /// </summary>
    internal enum SignatureSchemeStatus : byte
    {
        /// <summary>Reserved (<c>05/06/07</c> at launch), not yet active, or fully retired.</summary>
        ReservedOrInactive = 0,

        /// <summary>New registration, bootstrap, custody rotation, threshold membership, and verification allowed.</summary>
        Active = 1,

        /// <summary>Existing registered credentials keep verifying; no new registration, rotation target, or new member adoption.</summary>
        Retiring = 2,
    }

    /// <summary>
    /// Cross-family scheme registry metadata, key-hash derivation, and fail-closed verifiers for <see cref="CryptoLib"/>.
    /// Live public keys reside exclusively in <see cref="SmartAccount"/> storage prefix <c>0x60</c>.
    /// </summary>
    public sealed partial class CryptoLib
    {
        /// <summary>Size of a SHA-256 key hash or 32-byte signing digest.</summary>
        internal const int KeyHashSize = 32;

        internal const string ErrorSchemeInvalid = "The signature scheme id is not assigned.";
        internal const string ErrorSchemeUnavailable = "The signature scheme is reserved or not active at this height.";
        internal const string ErrorKeySizeMismatch = "The public key length does not match the signature scheme.";
        internal const string ErrorKeyHashMalformed = "The key hash must be exactly 32 bytes.";

        internal delegate bool KeyFormatValidator(ReadOnlySpan<byte> publicKey);

        internal delegate bool SchemeSignatureVerifier(
            ReadOnlySpan<byte> message, ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature);

        internal readonly struct SignatureSchemeInfo
        {
            internal readonly byte Id;
            internal readonly string Name;
            internal readonly string Family;
            internal readonly bool IsPostQuantum;
            internal readonly int? PublicKeySize;
            internal readonly int? SignatureSize;
            internal readonly Hardfork Introduced;
            internal readonly Hardfork? Activation;
            internal readonly Hardfork? Retiring;
            internal readonly Hardfork? Retired;
            internal readonly long? VerificationCpuUnits;
            internal readonly KeyFormatValidator? KeyValidator;
            internal readonly SchemeSignatureVerifier? SignatureVerifier;

            internal SignatureSchemeInfo(
                byte id,
                string name,
                string family,
                bool isPostQuantum,
                int? publicKeySize,
                int? signatureSize,
                Hardfork? activation,
                Hardfork? retiring,
                long? verificationCpuUnits,
                KeyFormatValidator? keyValidator,
                SchemeSignatureVerifier? signatureVerifier,
                Hardfork? introduced = null,
                Hardfork? retired = null)
            {
                if ((retiring is not null && activation is null) || (retired is not null && retiring is null))
                    throw new ArgumentException("Scheme retirement requires each preceding stage.");
                Id = id;
                Name = name;
                Family = family;
                IsPostQuantum = isPostQuantum;
                PublicKeySize = publicKeySize;
                SignatureSize = signatureSize;
                // The launch table includes reserved IDs. Later IDs first appear at their
                // activation unless a separate fork explicitly publishes a reserved row.
                Introduced = introduced ?? (id <= SignatureScheme.FalconPadded1024
                    ? Hardfork.HF_Iara
                    : activation ?? throw new ArgumentException("A reserved extension needs an introduction fork.", nameof(introduced)));
                Activation = activation;
                Retiring = retiring;
                Retired = retired;
                VerificationCpuUnits = verificationCpuUnits;
                KeyValidator = keyValidator;
                SignatureVerifier = signatureVerifier;
            }
        }

        // Pluggable descriptor registry (0x01..0xFF; Iara table = 0x01..0x09).
        // Future PQ schemes and declarative Retiring transitions register here without changing callers; PQ CPU = 2x median ns, ratios 1:8:32:256.
        private static readonly SignatureSchemeInfo?[] s_schemeById = new SignatureSchemeInfo?[byte.MaxValue + 1];
        private static SignatureSchemeInfo[] s_registeredSchemes = [];

        static CryptoLib()
        {
            RegisterBuiltInScheme(new SignatureSchemeInfo(
                SignatureScheme.Secp256r1Sha256, "secp256r1-SHA256-prehashed", "ECDSA", false,
                33, 64, Hardfork.HF_Iara, null, 32768L,
                ValidateSecp256r1PublicKey, VerifySecp256r1Prehashed));
            RegisterBuiltInScheme(new SignatureSchemeInfo(
                SignatureScheme.Secp256k1Sha256, "secp256k1-SHA256-prehashed", "ECDSA", false,
                33, 64, Hardfork.HF_Iara, null, 32768L,
                ValidateSecp256k1PublicKey, VerifySecp256k1Prehashed));
            RegisterBuiltInScheme(new SignatureSchemeInfo(
                SignatureScheme.UovIsPkc, "UOV-Is-pkc-OV16-160-64", "MQ", true,
                UovIsPkcNative.PublicKeySize, UovIsPkcNative.SignatureSize, Hardfork.HF_Iara, null, 32768L,
                static _ => true, VerifyUovIsPkc));
            RegisterBuiltInScheme(new SignatureSchemeInfo(
                SignatureScheme.MlDsa65, "ML-DSA-65-pure", "Lattice", true,
                1952, 3309, Hardfork.HF_Iara, null, 1048576L,
                ValidateMlDsa65PublicKey, VerifyMlDsa65));
            RegisterBuiltInScheme(new SignatureSchemeInfo(
                SignatureScheme.FnDsa512, "FN-DSA-512-reserved", "Lattice", true,
                null, null, null, null, null,
                null, null));
            RegisterBuiltInScheme(new SignatureSchemeInfo(
                SignatureScheme.FalconPadded512, "Falcon-padded-512", "Lattice", true,
                897, 666, null, null, 524288L,
                static pk => pk[0] == 0x09, null));
            RegisterBuiltInScheme(new SignatureSchemeInfo(
                SignatureScheme.SlhDsaSha2128s, "SLH-DSA-SHA2-128s-pure", "Hash", true,
                32, 7856, null, null, 524288L,
                ValidateSlhDsaSha2128sPublicKey, VerifySlhDsaSha2128s));
            RegisterBuiltInScheme(new SignatureSchemeInfo(
                SignatureScheme.SqiSignI, "SQIsign-I-p324-3", "Isogeny", true,
                SqiSignI.PublicKeySize, SqiSignI.SignatureSize, Hardfork.HF_Iara, null, 8388608L,
                SqiSignI.ValidatePublicKey, SqiSignI.Verify));
            RegisterBuiltInScheme(new SignatureSchemeInfo(
                SignatureScheme.FalconPadded1024, "Falcon-padded-1024", "Lattice", true,
                Falcon1024.PublicKeySize, Falcon1024.SignatureSize, Hardfork.HF_Iara, null, 262144L,
                Falcon1024.ValidatePublicKey, Falcon1024.Verify));
        }

        private static void RegisterBuiltInScheme(SignatureSchemeInfo info)
        {
            s_schemeById[info.Id] = info;
            RebuildRegisteredSchemes();
        }

        private static void RebuildRegisteredSchemes()
        {
            var list = new List<SignatureSchemeInfo>(16);
            for (int id = 1; id < s_schemeById.Length; id++)
            {
                if (s_schemeById[id] is { } registered)
                    list.Add(registered);
            }
            s_registeredSchemes = [.. list];
        }

        internal static IReadOnlyList<SignatureSchemeInfo> RegisteredSchemes => s_registeredSchemes;

#if SMARTACCOUNT_TEST_HOOKS
        /// <summary>
        /// Internal test seam for proving post-quantum agility with synthetic future schemes (<c>0x0A..0xFF</c>)
        /// or declarative <see cref="SignatureSchemeInfo.Retiring"/> transitions without editing consensus callers.
        /// </summary>
        internal static IDisposable RegisterSchemeForTesting(SignatureSchemeInfo info)
        {
            if (info.Id == 0 || info.Id == SignatureScheme.FnDsa512)
                throw new ArgumentException(ErrorSchemeInvalid, nameof(info));
            SignatureSchemeInfo? previous = s_schemeById[info.Id];
            s_schemeById[info.Id] = info;
            RebuildRegisteredSchemes();
            return new ScopedSchemeRegistration(info.Id, previous);
        }

        private sealed class ScopedSchemeRegistration : IDisposable
        {
            private readonly byte _id;
            private readonly SignatureSchemeInfo? _previous;
            private bool _disposed;

            internal ScopedSchemeRegistration(byte id, SignatureSchemeInfo? previous)
            {
                _id = id;
                _previous = previous;
            }

            public void Dispose()
            {
                if (_disposed) return;
                _disposed = true;
                s_schemeById[_id] = _previous;
                RebuildRegisteredSchemes();
            }
        }
#endif

        /// <summary>Looks up a local encoding descriptor. Visibility and authorization depend on height.</summary>
        internal static bool TryGetScheme(BigInteger schemeId, out SignatureSchemeInfo info)
        {
            info = default;
            if (schemeId < 1 || schemeId > byte.MaxValue)
                return false;
            if (s_schemeById[(int)schemeId] is not { } registered)
                return false;
            info = registered;
            return true;
        }

#if SMARTACCOUNT_TEST_HOOKS
        /// <summary>
        /// Internal test seam allowing unit tests to exercise Retiring rules or reserved schemes (such as 0x07
        /// SLH-DSA-SHA2-128s) deterministically.
        /// </summary>
        internal static SignatureSchemeStatus? StatusOverride { get; set; }

        /// <summary>
        /// Per-scheme test override map (only active inside test runs when set).
        /// </summary>
        internal static Func<byte, SignatureSchemeStatus?>? SchemeStatusOverride { get; set; }
#endif

        private static uint SchemeHeight(ApplicationEngine engine) => engine.PersistingBlock?.Index
            ?? (engine.SnapshotCache is not null ? ContractManagement.NextBlockIndex(engine.SnapshotCache) : 0u);

        internal static SignatureSchemeStatus GetSchemeStatus(ApplicationEngine engine, byte schemeId)
            => GetSchemeStatus(engine.ProtocolSettings, SchemeHeight(engine), schemeId);

        internal static SignatureSchemeStatus GetSchemeStatus(ProtocolSettings settings, uint height, byte schemeId)
        {
            if (!TryGetScheme(schemeId, out SignatureSchemeInfo info))
                return SignatureSchemeStatus.ReservedOrInactive;
            return GetVisibleSchemeStatus(settings, height, info) ?? SignatureSchemeStatus.ReservedOrInactive;
        }

        /// <summary>Null suppresses future entries in both discovery methods when replaying earlier blocks.</summary>
        internal static SignatureSchemeStatus? GetVisibleSchemeStatus(ApplicationEngine engine, in SignatureSchemeInfo info)
            => GetVisibleSchemeStatus(engine.ProtocolSettings, SchemeHeight(engine), info);

        internal static SignatureSchemeStatus? GetVisibleSchemeStatus(ProtocolSettings settings, uint height, in SignatureSchemeInfo info)
        {
            uint? At(Hardfork? fork) => fork is { } key && settings.Hardforks.TryGetValue(key, out uint h) ? h : null;

            uint? introduced = At(info.Introduced);
            uint? active = info.Activation == info.Introduced ? introduced : At(info.Activation);
            uint? retiring = At(info.Retiring);
            uint? retired = At(info.Retired);
            // A missing suffix leaves the previous stage in force. A configured later
            // stage with no predecessor or no migration window is a settings error.
            if ((active.HasValue && !(introduced <= active))
                || (retiring.HasValue && !(active < retiring))
                || (retired.HasValue && !(retiring < retired)))
                throw new InvalidOperationException($"Invalid signature scheme schedule for ID {info.Id}.");

            if (!introduced.HasValue || height < introduced) return null;
            if (info.Id == SignatureScheme.FnDsa512 || height >= retired)
                return SignatureSchemeStatus.ReservedOrInactive;
#if SMARTACCOUNT_TEST_HOOKS
            if (SchemeStatusOverride?.Invoke(info.Id) is { } scoped)
                return scoped;
            if (StatusOverride is { } status)
                return info.Activation is not null || status == SignatureSchemeStatus.Retiring ? status : SignatureSchemeStatus.ReservedOrInactive;
#endif
            if (!active.HasValue || height < active)
                return SignatureSchemeStatus.ReservedOrInactive;
            return height >= retiring ? SignatureSchemeStatus.Retiring : SignatureSchemeStatus.Active;
        }

        internal static long VerificationCpuUnits(byte schemeId)
            => TryGetScheme(schemeId, out SignatureSchemeInfo info) && info.VerificationCpuUnits is { } units ? units : 0L;

        /// <summary>
        /// Startup verifier self-check (REQ-SA-SCHEME-004, REQ-SA-ENC-003). Verifies every active verifier runtime,
        /// deterministic core20 derivation, and native library WireSizes/SigningSizes; throws immediately (fail-stop)
        /// on any mismatch or broken verifier.
        /// </summary>
        internal static void ValidateStartupCryptoModules()
        {
            if (ECCurve.Secp256r1.G.EncodePoint(true).Length != 33 || ECCurve.Secp256k1.G.EncodePoint(true).Length != 33)
                throw new InvalidOperationException("Startup self-check failed: unexpected EC curve sizes.");

            // Deterministic core20 check (REQ-SA-ENC-003)
            UInt160 derivedCore = Helper.GetContractHash(UInt160.Zero, 0, "SmartAccount");
            if (!derivedCore.GetSpan().SequenceEqual(Convert.FromHexString("8480150c393799ced53e53c5fa7e7d22f0c38d39")))
                throw new InvalidOperationException("Startup self-check failed: SmartAccount core20 derivation mismatch.");

            // Active ECDSA (0x01 secp256r1 & 0x02 secp256k1) cross-platform low-S round-trip & negative KATs
            byte[] katDigest = SHA256.HashData("NeoSmartAccount/StartupSelfCheck"u8);
            byte[] katScalar = new byte[32];
            System.Array.Fill<byte>(katScalar, 0x11);
            foreach ((byte sid, ECCurve curve) in new[] { (SignatureScheme.Secp256r1Sha256, ECCurve.Secp256r1), (SignatureScheme.Secp256k1Sha256, ECCurve.Secp256k1) })
            {
                byte[] pk = (curve.G * katScalar).EncodePoint(true);
                byte[] sig = SignEcdsaPrehashedCanonical(sid, katDigest, katScalar);
                if (pk.Length != 33 || sig.Length != 64 || !VerifySchemeSignature(sid, katDigest, pk, sig))
                    throw new InvalidOperationException($"Startup self-check failed: ECDSA scheme 0x{sid:x2} rejected known answer.");
                sig[0] ^= 0x01;
                if (VerifySchemeSignature(sid, katDigest, pk, sig))
                    throw new InvalidOperationException($"Startup self-check failed: ECDSA scheme 0x{sid:x2} accepted tampered signature.");
            }

            // Active ML-DSA-65 (0x04) round trip and negative check.
            MLDsaPrivateKeyParameters mlPriv = MLDsaPrivateKeyParameters.FromSeed(MLDsaParameters.ml_dsa_65, katScalar);
            byte[] mlPk = mlPriv.GetPublicKeyEncoded();
            var mlSigner = new MLDsaSigner(MLDsaParameters.ml_dsa_65, true);
            mlSigner.Init(true, mlPriv);
            mlSigner.BlockUpdate(katDigest, 0, katDigest.Length);
            byte[] mlSig = mlSigner.GenerateSignature();
            if (mlPk.Length != 1952 || mlSig.Length != 3309 || !VerifySchemeSignature(SignatureScheme.MlDsa65, katDigest, mlPk, mlSig))
                throw new InvalidOperationException("Startup self-check failed: ML-DSA-65 rejected known answer.");
            mlSig[0] ^= 0x01;
            if (VerifySchemeSignature(SignatureScheme.MlDsa65, katDigest, mlPk, mlSig))
                throw new InvalidOperationException("Startup self-check failed: ML-DSA-65 accepted tampered signature.");

            // Verify an independent OpenSSL known answer without generating a hash-based key at startup.
            using var slhKat = typeof(CryptoLib).Assembly.GetManifestResourceStream("Neo.SlhDsaSha2128s.kat");
            Span<byte> slhPk = stackalloc byte[32];
            byte[] slhSig = new byte[7856];
            if (slhKat?.Length != slhPk.Length + slhSig.Length)
                throw new InvalidOperationException("Startup self-check failed: SLH-DSA-SHA2-128s missing or malformed vector.");
            slhKat.ReadExactly(slhPk);
            slhKat.ReadExactly(slhSig);
            if (!VerifySchemeSignature(SignatureScheme.SlhDsaSha2128s, katDigest, slhPk, slhSig))
                throw new InvalidOperationException("Startup self-check failed: SLH-DSA-SHA2-128s rejected known answer.");
            slhSig[0] ^= 0x01;
            if (VerifySchemeSignature(SignatureScheme.SlhDsaSha2128s, katDigest, slhPk, slhSig))
                throw new InvalidOperationException("Startup self-check failed: SLH-DSA-SHA2-128s accepted tampered signature.");

            Falcon1024.SelfTest((m, p, s) => VerifySchemeSignature(SignatureScheme.FalconPadded1024, m, p, s));
            SqiSignI.SelfTest((m, p, s) => VerifySchemeSignatureCore(SignatureScheme.SqiSignI, m, p, s));
            CheckUovProvider(katDigest);
        }

        private static bool VerifySchemeSignatureCore(byte schemeId, ReadOnlySpan<byte> message,
            ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature)
        {
            if (!TryGetScheme(schemeId, out var info) || info.Id == SignatureScheme.FnDsa512
                || info.PublicKeySize != publicKey.Length || info.SignatureSize != signature.Length
                || info.SignatureVerifier is null
                || (info.KeyValidator is not null && !info.KeyValidator(publicKey)))
                return false;
            return info.SignatureVerifier(message, publicKey, signature);
        }

        private static void CheckUovProvider(ReadOnlySpan<byte> digest)
        {
            (int pk, int sig) = UovIsPkcNative.WireSizes();
            (int sk, int seed, int salt) = UovIsPkcNative.SigningSizes();
            if (pk != UovIsPkcNative.PublicKeySize || sig != UovIsPkcNative.SignatureSize
                || sk != UovIsPkcNative.SecretKeySize || seed != UovIsPkcNative.SeedSize || salt != UovIsPkcNative.SaltSize)
            {
                throw new InvalidOperationException(
                    $"Startup self-check failed: UOV-Is-pkc WireSizes/SigningSizes mismatch ({pk},{sig},{sk},{seed},{salt}).");
            }
            // Rust UOV-Is-pkc test vector with a zero seed and salt. Derive the 66,576 B key once.
            (byte[] publicKey, byte[] expanded) = UovIsPkcNative.GenerateKeyPair(new byte[UovIsPkcNative.SeedSize]);
            CryptographicOperations.ZeroMemory(expanded);
            byte[] expectedHash = Convert.FromHexString("e68c1be8e3927345c3e29115e0247ff7c844af1f44274869cc8cf60472f1f0ea");
            byte[] signature = Convert.FromHexString(
                "6d842300e1798a975bfa92d443cdbf5be10565eef65a0f4356a116bb15211ed7889d5f64275e36a2dba03355ce22ec01" +
                "8a738eb48f5cdd6c19a2e0d214f19caaf0c84fc45a33160ff9735c09558e1a2100000000000000000000000000000000");
            if (!SHA256.HashData(publicKey).AsSpan().SequenceEqual(expectedHash)
                || !VerifySchemeSignature(SignatureScheme.UovIsPkc, digest, publicKey, signature))
                throw new InvalidOperationException("Startup self-check failed: UOV-Is-pkc rejected known answer.");
            signature[0] ^= 1;
            if (VerifySchemeSignature(SignatureScheme.UovIsPkc, digest, publicKey, signature))
                throw new InvalidOperationException("Startup self-check failed: UOV-Is-pkc accepted tampered signature.");
        }

        internal static bool ValidatePublicKeyFormat(byte schemeId, ReadOnlySpan<byte> publicKey)
            => TryGetScheme(schemeId, out var info) && ValidatePublicKeyFormat(info, publicKey);

        internal static bool ValidatePublicKeyFormat(in SignatureSchemeInfo info, ReadOnlySpan<byte> publicKey)
            => info.Id != SignatureScheme.FnDsa512 && info.PublicKeySize == publicKey.Length
                && info.KeyValidator is not null && info.KeyValidator(publicKey);

        private static bool ValidateSecp256r1PublicKey(ReadOnlySpan<byte> publicKey)
            => ValidateEcdsaPublicKey(ECCurve.Secp256r1, publicKey);

        private static bool ValidateSecp256k1PublicKey(ReadOnlySpan<byte> publicKey)
            => ValidateEcdsaPublicKey(ECCurve.Secp256k1, publicKey);

        private static bool ValidateEcdsaPublicKey(ECCurve curve, ReadOnlySpan<byte> publicKey)
        {
            try
            {
                return !ECPoint.DecodePoint(publicKey, curve).IsInfinity;
            }
            catch (Exception ex) when (ex is FormatException or ArgumentException or ArithmeticException)
            {
                return false;
            }
        }

        private static bool ValidateMlDsa65PublicKey(ReadOnlySpan<byte> publicKey)
        {
            try
            {
                _ = MLDsaPublicKeyParameters.FromEncoding(MLDsaParameters.ml_dsa_65, publicKey.ToArray());
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                return false;
            }
        }

        private static bool ValidateSlhDsaSha2128sPublicKey(ReadOnlySpan<byte> publicKey)
        {
            try
            {
                _ = SlhDsaPublicKeyParameters.FromEncoding(SlhDsaParameters.slh_dsa_sha2_128s, publicKey.ToArray());
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException)
            {
                return false;
            }
        }

        /// <summary>
        /// Public <c>getSchemeInfo</c> tuple (spec §5.1):
        /// <c>[schemeId, name, keyBytes, signatureBytes, verifyCpuUnits, statusAtHeight]</c>, or <c>null</c>.
        /// </summary>
        internal static Array? BuildSchemeInfo(ApplicationEngine engine, BigInteger schemeId)
        {
            if (!TryGetScheme(schemeId, out SignatureSchemeInfo info) || GetVisibleSchemeStatus(engine, info) is not { } status)
                return null;
            VM.Types.StackItem keyBytes = info.PublicKeySize is { } pk ? (BigInteger)pk : VM.Types.StackItem.Null;
            VM.Types.StackItem sigBytes = info.SignatureSize is { } sig ? (BigInteger)sig : VM.Types.StackItem.Null;
            VM.Types.StackItem cpuUnits = info.VerificationCpuUnits is { } cpu ? (BigInteger)cpu : VM.Types.StackItem.Null;
            return new Array([
                (BigInteger)info.Id,
                info.Name,
                keyBytes,
                sigBytes,
                cpuUnits,
                (BigInteger)(byte)status
            ]);
        }

        internal static byte RequireSchemeId(BigInteger schemeId)
        {
            if (!TryGetScheme(schemeId, out SignatureSchemeInfo info))
                throw new ArgumentException(ErrorSchemeInvalid);
            return info.Id;
        }

        /// <summary>Computes the unified scheme-bound key hash: <c>SHA256(U8(schemeId) || publicKey)</c>.</summary>
        internal static byte[] ComputeKeyHash(byte schemeId, ReadOnlySpan<byte> publicKey)
        {
            byte[] keyHash = new byte[KeyHashSize];
            ComputeKeyHash(schemeId, publicKey, keyHash);
            return keyHash;
        }

        internal static void ComputeKeyHash(byte schemeId, ReadOnlySpan<byte> publicKey, Span<byte> destination)
        {
            if (publicKey.Length <= 2048)
            {
                Span<byte> stackPayload = stackalloc byte[1 + publicKey.Length];
                stackPayload[0] = schemeId;
                publicKey.CopyTo(stackPayload[1..]);
                SHA256.HashData(stackPayload, destination);
                return;
            }
            using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Span<byte> prefix = stackalloc byte[1] { schemeId };
            hasher.AppendData(prefix);
            hasher.AppendData(publicKey);
            hasher.GetHashAndReset(destination);
        }

        internal static bool VerifySchemeSignature(byte schemeId, ReadOnlySpan<byte> message,
            ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature)
            => TryGetScheme(schemeId, out var info) && VerifySchemeSignature(info, message, publicKey, signature);

        internal static bool VerifySchemeSignature(in SignatureSchemeInfo info, ReadOnlySpan<byte> message,
            ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature)
            => message.Length == KeyHashSize && VerifySchemeSignatureCore(info.Id, message, publicKey, signature);

        private static bool VerifySecp256r1Prehashed(ReadOnlySpan<byte> message, ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature)
            => VerifyEcdsaPrehashed(SignatureScheme.Secp256r1Sha256, message, publicKey, signature);

        private static bool VerifySecp256k1Prehashed(ReadOnlySpan<byte> message, ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature)
            => VerifyEcdsaPrehashed(SignatureScheme.Secp256k1Sha256, message, publicKey, signature);

        internal static byte[] NormalizeLowSEcdsa(byte schemeId, ReadOnlySpan<byte> signature)
        {
            if (schemeId is not (SignatureScheme.Secp256r1Sha256 or SignatureScheme.Secp256k1Sha256))
                throw new ArgumentException(ErrorSchemeInvalid, nameof(schemeId));
            if (signature.Length != 64)
                throw new ArgumentException("ECDSA signature must be 64 bytes.", nameof(signature));
            ECCurve curve = schemeId == SignatureScheme.Secp256r1Sha256 ? ECCurve.Secp256r1 : ECCurve.Secp256k1;
            Org.BouncyCastle.Math.BigInteger n = curve.BouncyCastleDomainParams.N;
            Org.BouncyCastle.Math.BigInteger halfN = n.ShiftRight(1);
            var r = new Org.BouncyCastle.Math.BigInteger(1, signature[..32]);
            var s = new Org.BouncyCastle.Math.BigInteger(1, signature[32..]);
            if (r.SignValue <= 0 || r.CompareTo(n) >= 0 || s.SignValue <= 0 || s.CompareTo(n) >= 0)
                throw new ArgumentOutOfRangeException(nameof(signature), "ECDSA signature r and s must be in [1, n - 1].");
            if (s.CompareTo(halfN) <= 0)
                return signature.ToArray();
            byte[] normalized = signature.ToArray();
            System.Array.Clear(normalized, 32, 32);
            byte[] lowS = n.Subtract(s).ToByteArrayUnsigned();
            Buffer.BlockCopy(lowS, 0, normalized, 64 - lowS.Length, lowS.Length);
            return normalized;
        }

        internal static byte[] SignEcdsaPrehashedCanonical(byte schemeId, ReadOnlySpan<byte> digest, ReadOnlySpan<byte> privateKey)
        {
            if (schemeId is not (SignatureScheme.Secp256r1Sha256 or SignatureScheme.Secp256k1Sha256))
                throw new ArgumentException(ErrorSchemeInvalid, nameof(schemeId));
            if (digest.Length != KeyHashSize)
                throw new ArgumentException("Digest must be 32 bytes.", nameof(digest));
            if (privateKey.Length != 32)
                throw new ArgumentException("ECDSA private key must be 32 bytes.", nameof(privateKey));
            ECCurve curve = schemeId == SignatureScheme.Secp256r1Sha256 ? ECCurve.Secp256r1 : ECCurve.Secp256k1;
            var signer = new ECDsaSigner(new Org.BouncyCastle.Crypto.Signers.HMacDsaKCalculator(new Org.BouncyCastle.Crypto.Digests.Sha256Digest()));
            var d = new Org.BouncyCastle.Math.BigInteger(1, privateKey);
            Org.BouncyCastle.Math.BigInteger n = curve.BouncyCastleDomainParams.N;
            if (d.SignValue <= 0 || d.CompareTo(n) >= 0)
                throw new ArgumentException("ECDSA private scalar must be in [1, n - 1].", nameof(privateKey));
            signer.Init(true, new ECPrivateKeyParameters(d, curve.BouncyCastleDomainParams));
            Org.BouncyCastle.Math.BigInteger[] rs = signer.GenerateSignature(digest.ToArray());
            Org.BouncyCastle.Math.BigInteger r = rs[0];
            Org.BouncyCastle.Math.BigInteger s = rs[1].CompareTo(n.ShiftRight(1)) > 0 ? n.Subtract(rs[1]) : rs[1];
            byte[] sig = new byte[64];
            byte[] rBytes = r.ToByteArrayUnsigned();
            byte[] sBytes = s.ToByteArrayUnsigned();
            Buffer.BlockCopy(rBytes, 0, sig, 32 - rBytes.Length, rBytes.Length);
            Buffer.BlockCopy(sBytes, 0, sig, 64 - sBytes.Length, sBytes.Length);
            return sig;
        }

        private static bool VerifyEcdsaPrehashed(byte schemeId, ReadOnlySpan<byte> message,
            ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature)
        {
            if (publicKey.Length != 33 || signature.Length != 64 || (publicKey[0] != 0x02 && publicKey[0] != 0x03))
                return false;
            ECCurve curve = schemeId == SignatureScheme.Secp256r1Sha256 ? ECCurve.Secp256r1 : ECCurve.Secp256k1;
            try
            {
                Org.BouncyCastle.Math.BigInteger n = curve.BouncyCastleDomainParams.N;
                Org.BouncyCastle.Math.BigInteger halfN = n.ShiftRight(1);
                var r = new Org.BouncyCastle.Math.BigInteger(1, signature[..32]);
                var s = new Org.BouncyCastle.Math.BigInteger(1, signature[32..]);
                // Enforce strict canonical low-S (1 <= r < n && 1 <= s <= n / 2) across all OS runtimes.
                if (r.SignValue <= 0 || r.CompareTo(n) >= 0 || s.SignValue <= 0 || s.CompareTo(halfN) > 0)
                    return false;
                Org.BouncyCastle.Math.EC.ECPoint bcPoint = curve.BouncyCastleDomainParams.Curve.DecodePoint(publicKey.ToArray());
                if (bcPoint.IsInfinity || !bcPoint.IsValid()) return false;
                var verifier = new ECDsaSigner();
                verifier.Init(false, new ECPublicKeyParameters("ECDSA", bcPoint, curve.BouncyCastleDomainParams));
                return verifier.VerifySignature(message.ToArray(), r, s);
            }
            catch (Exception ex) when (ex is FormatException or ArithmeticException
                or ArgumentException or InvalidOperationException or CryptographicException)
            {
                return false;
            }
        }

        private static bool VerifyMlDsa65(ReadOnlySpan<byte> message, ReadOnlySpan<byte> publicKey,
            ReadOnlySpan<byte> signature)
        {
            if (publicKey.Length != 1952 || signature.Length != 3309) return false;
            try
            {
                MLDsaPublicKeyParameters key = MLDsaPublicKeyParameters.FromEncoding(MLDsaParameters.ml_dsa_65, publicKey.ToArray());
                MLDsaSigner verifier = new(MLDsaParameters.ml_dsa_65, true);
                verifier.Init(false, key);
                byte[] data = message.ToArray();
                verifier.BlockUpdate(data, 0, data.Length);
                return verifier.VerifySignature(signature.ToArray());
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                return false;
            }
        }

        private static bool VerifySlhDsaSha2128s(ReadOnlySpan<byte> message, ReadOnlySpan<byte> publicKey,
            ReadOnlySpan<byte> signature)
        {
            if (publicKey.Length != 32 || signature.Length != 7856) return false;
            try
            {
                SlhDsaPublicKeyParameters key = SlhDsaPublicKeyParameters.FromEncoding(SlhDsaParameters.slh_dsa_sha2_128s, publicKey.ToArray());
                SlhDsaSigner verifier = new(SlhDsaParameters.slh_dsa_sha2_128s, true);
                verifier.Init(false, key);
                byte[] data = message.ToArray();
                verifier.BlockUpdate(data, 0, data.Length);
                return verifier.VerifySignature(signature.ToArray());
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                return false;
            }
        }

        private static bool VerifyUovIsPkc(ReadOnlySpan<byte> message, ReadOnlySpan<byte> publicKey,
            ReadOnlySpan<byte> signature)
        {
            if (publicKey.Length != UovIsPkcNative.PublicKeySize || signature.Length != UovIsPkcNative.SignatureSize)
                return false;
            // Fail-stop propagation on missing/corrupt library (REQ-SA-SCHEME-004).
            return UovIsPkcNative.Verify(message, publicKey, signature);
        }

        /// <summary>
        /// Companion application verifier (spec §5.1 / REQ-SA-ABI-001): verifies a 32-byte digest against a keyHash
        /// registered in SmartAccount <c>0x60</c>. Accepts Active and Retiring schemes; does not read account control state.
        /// </summary>
        [ContractMethod(Hardfork.HF_Iara, CpuFee = 1 << 15, RequiredCallFlags = CallFlags.ReadOnly)]
        private bool VerifyByKeyHash(ApplicationEngine engine, byte[] message, byte[] keyHash, byte[] signature)
        {
            if (message is null || keyHash is null || signature is null) return false;
            if (message.Length != KeyHashSize || keyHash.Length != KeyHashSize) return false;
            if (!SmartAccount.TryResolveRegisteredKey(engine.SnapshotCache, keyHash, out var info, out var publicKey)
                || GetVisibleSchemeStatus(engine, info) is not (SignatureSchemeStatus.Active or SignatureSchemeStatus.Retiring)
                || info.SignatureSize != signature.Length)
                return false;
            engine.AddNativeCpuFee(info.VerificationCpuUnits ?? 0L);
            return VerifySchemeSignature(info, message, publicKey.Span, signature);
        }
    }
}
