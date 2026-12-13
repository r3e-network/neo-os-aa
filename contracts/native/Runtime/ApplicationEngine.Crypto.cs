// Copyright (C) 2015-2026 The Neo Project.
//
// ApplicationEngine.Crypto.cs file belongs to the neo project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or http://www.opensource.org/licenses/mit-license.php
// for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.Cryptography;
using Neo.Cryptography.ECC;
using Neo.Network.P2P;
using System;
using System.Numerics;

namespace Neo.SmartContract
{
    partial class ApplicationEngine
    {
        /// <summary>
        /// The price of System.Crypto.CheckSig.
        /// In the unit of datoshi, 1 datoshi = 1e-8 GAS
        /// </summary>
        public const long CheckSigPrice = 1 << 15;

        /// <summary>
        /// The <see cref="InteropDescriptor"/> of System.Crypto.CheckSig.
        /// Checks the signature for the current script container.
        /// </summary>
        public static readonly InteropDescriptor System_Crypto_CheckSig = Register("System.Crypto.CheckSig", nameof(CheckSig), CheckSigPrice, CallFlags.None);

        /// <summary>
        /// The <see cref="InteropDescriptor"/> of System.Crypto.CheckMultisig.
        /// Checks the signatures for the current script container.
        /// </summary>
        public static readonly InteropDescriptor System_Crypto_CheckMultisig = Register("System.Crypto.CheckMultisig", nameof(CheckMultisig), 0, CallFlags.None);

        /// <summary>
        /// The <see cref="InteropDescriptor"/> of System.Crypto.CheckSigGeneric.
        /// Statelessly verifies a signature under an assigned scheme (<c>0x01..0xFF</c>) against a 32-byte unified
        /// key-hash commitment <c>C = SHA256(U8(schemeId) || publicKey)</c> over domain <c>Dnative</c> (Track A, REQ-SA-NATIVE-004).
        /// </summary>
        public static readonly InteropDescriptor System_Crypto_CheckSigGeneric = Register(
            "System.Crypto.CheckSigGeneric",
            nameof(CheckSigGeneric),
            0,
            CallFlags.None,
            Hardfork.HF_PostQuantum);

        /// <summary>
        /// The implementation of System.Crypto.CheckSig.
        /// Checks the signature for the current script container.
        /// </summary>
        /// <param name="pubkey">The public key of the account.</param>
        /// <param name="signature">The signature of the current script container.</param>
        /// <returns><see langword="true"/> if the signature is valid; otherwise, <see langword="false"/>.</returns>
        protected internal bool CheckSig(byte[] pubkey, byte[] signature)
        {
            if (IsHardforkEnabled(Hardfork.HF_Gorgon))
                return Crypto.VerifySignature(ScriptContainer!.GetSignData(ProtocolSettings.Network), signature, pubkey, ECCurve.Secp256r1);
            return Crypto.VerifySignatureV0(ScriptContainer!.GetSignData(ProtocolSettings.Network), signature, pubkey, ECCurve.Secp256r1);
        }

        /// <summary>
        /// The implementation of System.Crypto.CheckMultisig.
        /// Checks the signatures for the current script container.
        /// </summary>
        /// <param name="pubkeys">The public keys of the account.</param>
        /// <param name="signatures">The signatures of the current script container.</param>
        /// <returns><see langword="true"/> if the signatures are valid; otherwise, <see langword="false"/>.</returns>
        protected internal bool CheckMultisig(byte[][] pubkeys, byte[][] signatures)
        {
            var message = ScriptContainer!.GetSignData(ProtocolSettings.Network);
            int m = signatures.Length, n = pubkeys.Length;
            if (n == 0) throw new ArgumentException("pubkeys array cannot be empty.");
            if (m == 0) throw new ArgumentException("signatures array cannot be empty.");
            if (m > n) throw new ArgumentException($"signatures count ({m}) cannot be greater than pubkeys count ({n}).");
            AddFee(CheckSigPrice * n * _execFeeFactor, false);
            var isGorgon = IsHardforkEnabled(Hardfork.HF_Gorgon);
            for (int i = 0, j = 0; i < m && j < n;)
            {
                var ok = isGorgon ? Crypto.VerifySignature(message, signatures[i], pubkeys[j], ECCurve.Secp256r1) : Crypto.VerifySignatureV0(message, signatures[i], pubkeys[j], ECCurve.Secp256r1);
                if (ok)
                    i++;
                j++;
                if (m - i > n - j)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Stateless unified post-quantum witness check (REQ-SA-NATIVE-004).
        /// Evaluation stack from top downward: <c>[C32, signature, publicKey, schemeId]</c>.
        /// </summary>
        protected internal bool CheckSigGeneric(byte[] commitment, byte[] signature, byte[] publicKey, BigInteger schemeId)
        {
            if (Trigger != TriggerType.Verification || ScriptContainer is not Network.P2P.Payloads.Transaction tx)
                return false;
            if (PersistingBlock is null && SnapshotCache is null)
                return false;

            uint verifyHeight = PersistingBlock?.Index ?? Native.ContractManagement.NextBlockIndex(SnapshotCache!);
            if (!ProtocolSettings.IsPostQuantumWitnessEnabled(verifyHeight))
                return false;

            if (commitment is null || signature is null || publicKey is null
                || commitment.Length != Native.CryptoLib.KeyHashSize)
                return false;

            if (!Native.CryptoLib.TryGetScheme(schemeId, out Native.CryptoLib.SignatureSchemeInfo info)
                || info.PublicKeySize is not { } pkLen
                || info.SignatureSize is not { } sigLen
                || info.VerificationCpuUnits is not { } cpuUnits)
                return false;

            if (Native.CryptoLib.GetSchemeStatus(this, info.Id) is not (Native.SignatureSchemeStatus.Active or Native.SignatureSchemeStatus.Retiring))
                return false;

            if (publicKey.Length != pkLen || signature.Length != sigLen)
                return false;

            AddRequiredCpuFee(cpuUnits);
            Span<byte> computedCommitment = stackalloc byte[32];
            Native.CryptoLib.ComputeKeyHash(info.Id, publicKey, computedCommitment);
            if (!computedCommitment.SequenceEqual(commitment))
                return false;

            byte[] digest = Native.SmartAccountProtocol.ComputeNativeDigest(ProtocolSettings.Network, tx.Hash.GetSpan(), info.Id);
            return Native.CryptoLib.VerifySchemeSignature(info.Id, digest, publicKey, signature);
        }
    }
}
