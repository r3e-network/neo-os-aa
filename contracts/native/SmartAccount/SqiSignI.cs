// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Neo.SmartContract.Native;

/// <summary>Third-round SQIsign p324_3 with direct basis hints and canonical field encoding.</summary>
internal static class SqiSignI
{
    internal const int PublicKeySize = 83;
    internal const int SignatureSize = 200;
    internal const int SecretKeySize = 270;
    private const int FieldSize = 41;
    private const string Library = "neo_sqisign_i";
    private const string Prefix = "sqisign_p324_3_ref_sqisign_";

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [DllImport(Library, EntryPoint = "neo_sqisign_validate", CallingConvention = CallingConvention.Cdecl)]
    private static extern int ValidateNative(in byte publicKey);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [DllImport(Library, EntryPoint = Prefix + "verify", CallingConvention = CallingConvention.Cdecl)]
    private static extern int VerifyNative(in byte signature, ulong signatureLength, in byte message,
        ulong messageLength, in byte publicKey);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [DllImport(Library, EntryPoint = Prefix + "keypair", CallingConvention = CallingConvention.Cdecl)]
    private static extern int KeyPairNative(ref byte publicKey, ref byte secretKey);

    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory)]
    [DllImport(Library, EntryPoint = Prefix + "sign_signature", CallingConvention = CallingConvention.Cdecl)]
    private static extern int SignNative(ref byte signature, out ulong signatureLength, in byte message,
        ulong messageLength, in byte secretKey);

    // The prime 3 * 2^324 - 1 is 40 little-endian ff bytes followed by 2f.
    private static bool CanonicalField(ReadOnlySpan<byte> field) =>
        field[^1] < 0x2f || (field[^1] == 0x2f && field[..^1].ContainsAnyExcept((byte)0xff));

    private static bool CanonicalCurve(ReadOnlySpan<byte> bytes) =>
        CanonicalField(bytes[..FieldSize]) && CanonicalField(bytes.Slice(FieldSize, FieldSize));

    // Values 0 and 1 would enter the reference implementation's fallback search.
    internal static bool ValidatePublicKey(ReadOnlySpan<byte> publicKey)
    {
        if (publicKey.Length != PublicKeySize || publicKey[^1] < 2 || !CanonicalCurve(publicKey)) return false;
        try
        {
            ref byte keyRef = ref First(publicKey);
            return ValidateNative(in keyRef) == 1;
        }
        catch (Exception exception) when (IsMissingLibrary(exception))
        { throw new NotSupportedException(CryptoLib.ErrorSchemeUnavailable, exception); }
    }

    internal static bool Verify(ReadOnlySpan<byte> message, ReadOnlySpan<byte> publicKey,
        ReadOnlySpan<byte> signature)
    {
        if (signature.Length != SignatureSize || signature[^1] < 2 || signature[^2] < 2 ||
            !CanonicalCurve(signature) || !ValidatePublicKey(publicKey)) return false;
        try
        {
            ref byte signatureRef = ref First(signature);
            ref byte messageRef = ref First(message);
            ref byte publicKeyRef = ref First(publicKey);
            return VerifyNative(in signatureRef, SignatureSize, in messageRef,
                (ulong)message.Length, in publicKeyRef) == 0;
        }
        catch (Exception exception) when (IsMissingLibrary(exception))
        { throw new NotSupportedException(CryptoLib.ErrorSchemeUnavailable, exception); }
    }

    internal static (byte[] PublicKey, byte[] SecretKey) GenerateKeyPair()
    {
        byte[] pk = new byte[PublicKeySize];
        byte[] sk = new byte[SecretKeySize];
        try
        {
            int code;
            try
            {
                code = KeyPairNative(ref pk[0], ref sk[0]);
            }
            catch (Exception exception) when (IsMissingLibrary(exception))
            { throw new NotSupportedException(CryptoLib.ErrorSchemeUnavailable, exception); }
            if (code != 0 || !ValidatePublicKey(pk) || !pk.AsSpan().SequenceEqual(sk.AsSpan(0, PublicKeySize)))
                throw new CryptographicException("SQIsign-I did not generate a usable Neo key pair.");
            return (pk, sk);
        }
        catch { CryptographicOperations.ZeroMemory(sk); throw; }
    }

    // The reference signer accepts trusted secret material only. Its native encoding embeds the public key.
    internal static byte[] GetPublicKey(ReadOnlySpan<byte> secretKey)
    {
        if (secretKey.Length != SecretKeySize || !ValidatePublicKey(secretKey[..PublicKeySize]))
            throw new ArgumentException("Expected a 270-byte SQIsign-I key with a valid public prefix.", nameof(secretKey));
        return secretKey[..PublicKeySize].ToArray();
    }

    internal static byte[] Sign(ReadOnlySpan<byte> message, ReadOnlySpan<byte> secretKey)
    {
        var pk = GetPublicKey(secretKey);
        byte[] signature = new byte[SignatureSize];
        int code;
        ulong length = 0;
        try
        {
            ref byte signatureRef = ref signature[0];
            ref byte messageRef = ref First(message);
            ref byte secretKeyRef = ref First(secretKey);
            code = SignNative(ref signatureRef, out length, in messageRef,
                (ulong)message.Length, in secretKeyRef);
        }
        catch (Exception exception) when (IsMissingLibrary(exception))
        { throw new NotSupportedException(CryptoLib.ErrorSchemeUnavailable, exception); }
        if (code != 0 || length != SignatureSize || !Verify(message, pk, signature)) throw new CryptographicException("SQIsign-I did not produce a valid Neo signature.");
        return signature;
    }

    internal static void SelfTest(Func<byte[], byte[], byte[], bool>? verify = null)
    {
        // nist-v3 PQCsignKAT_270_SQIsign_p324_3.rsp, count = 0, detached signature prefix of sm.
        var message = Convert.FromHexString("D81C4D8D734FCBFBEADE3D3F8A039FAA2A2C9957E835AD55B22E75BF57BB556AC8");
        var publicKey = Convert.FromHexString(
            "AA943594EB7DCB5EEEBE30D1D266941B110C034804A958A151F308E8A3DFE05B4FEDF8D12FA25DA215" +
            "CA2EA5E7E346810A30D23E62C01536DAD9901901D1C72A81E912436CB95C0ED921300A9F1017309B2905");
        var signature = Convert.FromHexString(
            "AF9119C1D62766FE4FC73791F2DFE76016E57EED4FC02D9E1A34244262CFF1A352BFE6D09A98EEDB2E0C04E419B973696F5C" +
            "9F12135565EE410B05CB9B9DB2655218CA918D151DA2B36D5A14510D9F6CC729D1EBCF6D05702826D5A7013998E33A175011" +
            "7E4D665FFDD21ED048147A2F5F7955D463AF8CB53A673F66AE0DD5380F186302369A07D48FFDE881F955A871DDC372ACD4A6" +
            "401884530B6835FD5A050EEA188026474533AFA387C4CC966CEF0D81EC694F3C90E2CEE6C6C0CB0EBF82682562D6D7D80D02");
        verify ??= (m, key, raw) => Verify(m, key, raw);
        if (!verify(message, publicKey, signature))
            throw new InvalidOperationException("Startup self-check failed: SQIsign-I rejected known answer.");
        signature[182] ^= 1;
        if (verify(message, publicKey, signature))
            throw new InvalidOperationException("Startup self-check failed: SQIsign-I accepted tampered signature.");
    }

    /// <summary>A one-byte stand-in for an empty span, passed only together with a zero length.</summary>
    private static readonly byte[] s_empty = new byte[1];

    private static ref byte First(ReadOnlySpan<byte> span) =>
        ref MemoryMarshal.GetReference(span.Length != 0 ? span : new ReadOnlySpan<byte>(s_empty));

    private static bool IsMissingLibrary(Exception exception) =>
        exception is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException;
}
