// Copyright (C) 2015-2026 The Neo Project.
//
// Helper.cs file belongs to the neo project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or http://www.opensource.org/licenses/mit-license.php
// for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.Cryptography;
using Neo.Cryptography.ECC;
using Neo.Extensions;
using Neo.Network.P2P;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract.Manifest;
using Neo.SmartContract.Native;
using Neo.VM;
using Neo.VM.Types;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Neo.SmartContract
{
    /// <summary>
    /// A helper class related to smart contract.
    /// </summary>
    public static partial class Helper
    {
        /// <summary>
        /// The maximum GAS that can be consumed when <see cref="VerifyWitnesses"/> is called.
        /// The unit is datoshi, 1 datoshi = 1e-8 GAS
        /// </summary>
        public const long MaxVerificationGas = 1_50000000;

        /// <summary>
        /// Calculates the verification fee for a signature address.
        /// In the unit of datoshi, 1 datoshi = 1e-8 GAS
        /// </summary>
        /// <returns>The calculated cost.</returns>
        public static long SignatureContractCost() =>
            ApplicationEngine.OpCodePriceTable[(byte)OpCode.PUSHDATA1] * 2 +
            ApplicationEngine.OpCodePriceTable[(byte)OpCode.SYSCALL] +
            ApplicationEngine.CheckSigPrice;

        /// <summary>
        /// Calculates the verification fee for a multi-signature address.
        /// In the unit of datoshi, 1 datoshi = 1e-8 GAS
        /// </summary>
        /// <param name="m">The number of correct signatures that need to be provided in order for the verification to pass.</param>
        /// <param name="n">The number of public keys in the account.</param>
        /// <returns>The calculated cost.</returns>
        public static long MultiSignatureContractCost(int m, int n)
        {
            long fee = ApplicationEngine.OpCodePriceTable[(byte)OpCode.PUSHDATA1] * (m + n);
            using (ScriptBuilder sb = new())
                fee += ApplicationEngine.OpCodePriceTable[(byte)(OpCode)sb.EmitPush(m).ToArray()[0]];
            using (ScriptBuilder sb = new())
                fee += ApplicationEngine.OpCodePriceTable[(byte)(OpCode)sb.EmitPush(n).ToArray()[0]];
            fee += ApplicationEngine.OpCodePriceTable[(byte)OpCode.SYSCALL];
            fee += ApplicationEngine.CheckSigPrice * n;
            return fee;
        }

        /// <summary>
        /// Check the correctness of the script and ABI.
        /// </summary>
        /// <param name="script">The script of the contract.</param>
        /// <param name="abi">The ABI of the contract.</param>
        public static void Check(byte[] script, ContractAbi abi)
        {
            Check(new Script(script, true), abi);
        }

        /// <summary>
        /// Check the correctness of the script and ABI.
        /// </summary>
        /// <param name="script">The script of the contract.</param>
        /// <param name="abi">The ABI of the contract.</param>
        /// <remarks>Note: The <see cref="Script"/> passed to this method should be constructed with strict mode.</remarks>
        public static void Check(this Script script, ContractAbi abi)
        {
            foreach (ContractMethodDescriptor method in abi.Methods)
                script.GetInstruction(method.Offset);
            abi.GetMethod(string.Empty, 0); // Trigger the construction of ContractAbi.methodDictionary to check the uniqueness of the method names.
            _ = abi.Events.ToDictionary(p => p.Name); // Check the uniqueness of the event names.
        }

        /// <summary>
        /// Computes the hash of a deployed contract.
        /// </summary>
        /// <param name="sender">The sender of the transaction that deployed the contract.</param>
        /// <param name="nefCheckSum">The checksum of the nef file of the contract.</param>
        /// <param name="name">The name of the contract.</param>
        /// <returns>The hash of the contract.</returns>
        public static UInt160 GetContractHash(UInt160 sender, uint nefCheckSum, string name)
        {
            using var sb = new ScriptBuilder();
            sb.Emit(OpCode.ABORT);
            sb.EmitPush(sender);
            sb.EmitPush(nefCheckSum);
            sb.EmitPush(name);

            return sb.ToArray().ToScriptHash();
        }

        /// <summary>
        /// Gets the script hash of the specified <see cref="ExecutionContext"/>.
        /// </summary>
        /// <param name="context">The specified <see cref="ExecutionContext"/>.</param>
        /// <returns>The script hash of the context.</returns>
        public static UInt160 GetScriptHash(this ExecutionContext context)
        {
            return context.GetState<ExecutionContextState>().ScriptHash!;
        }

        /// <summary>
        /// Determines whether the specified contract is a multi-signature contract.
        /// </summary>
        /// <param name="script">The script of the contract.</param>
        /// <returns><see langword="true"/> if the contract is a multi-signature contract; otherwise, <see langword="false"/>.</returns>
        public static bool IsMultiSigContract(ReadOnlySpan<byte> script)
        {
            return IsMultiSigContract(script, out _, out _, null);
        }

        /// <summary>
        /// Determines whether the specified contract is a multi-signature contract.
        /// </summary>
        /// <param name="script">The script of the contract.</param>
        /// <param name="m">The number of correct signatures that need to be provided in order for the verification to pass.</param>
        /// <param name="n">The number of public keys in the account.</param>
        /// <returns><see langword="true"/> if the contract is a multi-signature contract; otherwise, <see langword="false"/>.</returns>
        public static bool IsMultiSigContract(ReadOnlySpan<byte> script, out int m, out int n)
        {
            return IsMultiSigContract(script, out m, out n, null);
        }

        /// <summary>
        /// Determines whether the specified contract is a multi-signature contract.
        /// </summary>
        /// <param name="script">The script of the contract.</param>
        /// <param name="m">The number of correct signatures that need to be provided in order for the verification to pass.</param>
        /// <param name="points">The public keys in the account.</param>
        /// <returns><see langword="true"/> if the contract is a multi-signature contract; otherwise, <see langword="false"/>.</returns>
        public static bool IsMultiSigContract(ReadOnlySpan<byte> script, out int m, [NotNullWhen(true)] out ECPoint[]? points)
        {
            List<ECPoint> list = new();
            if (IsMultiSigContract(script, out m, out _, list))
            {
                points = list.ToArray();
                return true;
            }
            else
            {
                points = null;
                return false;
            }
        }

        private static bool IsMultiSigContract(ReadOnlySpan<byte> script, out int m, out int n, List<ECPoint>? points)
        {
            m = 0; n = 0;
            int i = 0;
            if (script.Length < 42) return false;
            switch (script[i])
            {
                case (byte)OpCode.PUSHINT8:
                    m = script[++i];
                    ++i;
                    break;
                case (byte)OpCode.PUSHINT16:
                    m = BinaryPrimitives.ReadUInt16LittleEndian(script[++i..]);
                    i += 2;
                    break;
                case byte b when b >= (byte)OpCode.PUSH1 && b <= (byte)OpCode.PUSH16:
                    m = b - (byte)OpCode.PUSH0;
                    ++i;
                    break;
                default:
                    return false;
            }
            if (m < 1 || m > 1024) return false;
            while (script[i] == (byte)OpCode.PUSHDATA1)
            {
                if (script.Length <= i + 35) return false;
                if (script[++i] != 33) return false;
                try
                {
                    points?.Add(ECPoint.DecodePoint(script.Slice(i + 1, 33), ECCurve.Secp256r1));
                }
                catch (Exception) // Script may contain any data, thus exceptions are allowed on point decoding.
                {
                    return false;
                }
                i += 34;
                ++n;
            }
            if (n < m || n > 1024) return false;
            switch (script[i])
            {
                case (byte)OpCode.PUSHINT8:
                    if (script.Length <= i + 1 || n != script[++i]) return false;
                    ++i;
                    break;
                case (byte)OpCode.PUSHINT16:
                    if (script.Length < i + 3 || n != BinaryPrimitives.ReadUInt16LittleEndian(script[++i..])) return false;
                    i += 2;
                    break;
                case byte b when b >= (byte)OpCode.PUSH1 && b <= (byte)OpCode.PUSH16:
                    if (n != b - (byte)OpCode.PUSH0) return false;
                    ++i;
                    break;
                default:
                    return false;
            }
            if (script.Length != i + 5) return false;
            if (script[i++] != (byte)OpCode.SYSCALL) return false;
            if (BinaryPrimitives.ReadUInt32LittleEndian(script[i..]) != ApplicationEngine.System_Crypto_CheckMultisig)
                return false;
            return true;
        }

        /// <summary>
        /// Determines whether the specified contract is a signature contract.
        /// </summary>
        /// <param name="script">The script of the contract.</param>
        /// <returns><see langword="true"/> if the contract is a signature contract; otherwise, <see langword="false"/>.</returns>
        public static bool IsSignatureContract(ReadOnlySpan<byte> script)
        {
            if (script.Length != 40) return false;
            if (script[0] != (byte)OpCode.PUSHDATA1
                || script[1] != 33
                || script[35] != (byte)OpCode.SYSCALL
                || BinaryPrimitives.ReadUInt32LittleEndian(script[36..]) != ApplicationEngine.System_Crypto_CheckSig)
                return false;
            return true;
        }

        /// <summary>
        /// Determines whether the specified script is the fixed 39-byte Track A unified witness contract
        /// (<c>0C 20 || C(32) || 41 || 2D 9C 41 32</c>).
        /// </summary>
        public static bool IsUnifiedSignatureContract(ReadOnlySpan<byte> script)
        {
            if (script.Length != 39) return false;
            return script[0] == (byte)OpCode.PUSHDATA1
                && script[1] == 32
                && script[34] == (byte)OpCode.SYSCALL
                && BinaryPrimitives.ReadUInt32LittleEndian(script[35..]) == ApplicationEngine.System_Crypto_CheckSigGeneric;
        }

        internal static bool IsLongWitnessAllowed(ProtocolSettings settings, DataCache? snapshot,
            uint activationHeight, Witness witness)
        {
            if (witness.VerificationScript.Length > Witness.MaxVerificationScript
                || witness.InvocationScript.Length > Witness.MaxInvocationScript)
                return false;

            if (SmartAccountProtocol.IsProxyVerificationScript(witness.VerificationScript.Span, out _))
            {
                return snapshot is not null
                    && settings.IsSmartAccountEnabled(activationHeight)
                    && NativeContract.ContractManagement.GetContract(snapshot, NativeContract.SmartAccount.Hash) is not null
                    && SmartAccountProtocol.TryReadSingleDataPush(witness.InvocationScript, Witness.MaxInvocationScript, out _);
            }

            if (IsUnifiedSignatureContract(witness.VerificationScript.Span))
            {
                if (!settings.IsPostQuantumWitnessEnabled(activationHeight))
                    return false;
                if (!SmartAccountProtocol.TryReadNativeUnifiedInvocation(witness.InvocationScript, Witness.MaxInvocationScript,
                        out byte schemeId, out var pk, out var sig))
                    return false;
                if (!CryptoLib.TryGetScheme(schemeId, out CryptoLib.SignatureSchemeInfo info)
                    || info.PublicKeySize is not { } pkLen || info.SignatureSize is not { } sigLen)
                    return false;
                if (CryptoLib.GetSchemeStatus(settings, activationHeight, schemeId) is not (SignatureSchemeStatus.Active or SignatureSchemeStatus.Retiring))
                    return false;
                return pk.Length == pkLen && sig.Length == sigLen;
            }

            return false;
        }

        internal static long EstimateProxyWitnessMinimumFee(DataCache? snapshot, ProtocolSettings settings,
            uint parentHeight, uint activationHeight, Transaction tx, UInt160 accountId, ReadOnlyMemory<byte> proofBlob,
            bool checkCurrentNetFee = true)
        {
            return EstimateProxyWitnessMinimumFee(snapshot, settings, parentHeight, activationHeight, tx, accountId, proofBlob,
                checkCurrentNetFee, out _);
        }

        internal static long EstimateProxyWitnessMinimumFee(DataCache? snapshot, ProtocolSettings settings,
            uint parentHeight, uint activationHeight, Transaction tx, UInt160 accountId, ReadOnlyMemory<byte> proofBlob,
            bool checkCurrentNetFee, out ulong? sessionMaxFeePerTx)
        {
            sessionMaxFeePerTx = null;
            if (snapshot is null || proofBlob.IsEmpty) return -1;
            int saContractId = NativeContract.SmartAccount.Id;
            ReadOnlySpan<byte> proof = proofBlob.Span;
            switch (proof[0])
            {
                case SmartAccountProtocol.ProofTagSingle:
                {
                    if (!snapshot.TryGet(StorageKey.Create(saContractId, SmartAccountProtocol.PrefixAccountControl, accountId), out StorageItem? item)
                        || item is null)
                        return -1;
                    AccountControlRecord control;
                    try { control = SmartAccountRecordCodec.DecodeControl(item.Value); }
                    catch (FormatException) { return -1; }
                    if (control.Mode != SmartAccountProtocol.ModeSingleKey) return -1;
                    if (CryptoLib.GetSchemeStatus(settings, activationHeight, control.CustodySchemeId) is not (SignatureSchemeStatus.Active or SignatureSchemeStatus.Retiring))
                        return -1;
                    if (!CryptoLib.TryGetScheme(control.CustodySchemeId, out CryptoLib.SignatureSchemeInfo info)
                        || info.SignatureSize is not { } sigLen || info.VerificationCpuUnits is not { } cpu)
                        return -1;
                    if (proof.Length != 1 + sigLen) return -1;
                    return SmartAccountProtocol.ComputeProxyWitnessFee(settings, snapshot, parentHeight, proof.Length, cpu);
                }
                case SmartAccountProtocol.ProofTagBootstrap:
                {
                    if (!SmartAccountProtocol.TryReadBootstrapPrefix(tx.Script, out UInt160 scriptAccount)
                        || scriptAccount != accountId
                        || SmartAccount.AccountExists(snapshot, accountId))
                        return -1;
                    if (!SmartAccountProtocol.TryParseBootstrapProof(proof, out byte schemeId, out _, out _))
                        return -1;
                    if (CryptoLib.GetSchemeStatus(settings, activationHeight, schemeId) != SignatureSchemeStatus.Active)
                        return -1;
                    if (!CryptoLib.TryGetScheme(schemeId, out CryptoLib.SignatureSchemeInfo info)
                        || info.VerificationCpuUnits is not { } cpu)
                        return -1;
                    return SmartAccountProtocol.ComputeProxyWitnessFee(settings, snapshot, parentHeight, proof.Length, cpu);
                }
                case SmartAccountProtocol.ProofTagThreshold:
                {
                    if (!snapshot.TryGet(StorageKey.Create(saContractId, SmartAccountProtocol.PrefixAccountControl, accountId), out StorageItem? acItem)
                        || acItem is null
                        || !snapshot.TryGet(StorageKey.Create(saContractId, SmartAccountProtocol.PrefixThresholdRoster, accountId), out StorageItem? trItem)
                        || trItem is null)
                        return -1;
                    AccountControlRecord control;
                    ThresholdRosterRecord roster;
                    try
                    {
                        control = SmartAccountRecordCodec.DecodeControl(acItem.Value);
                        roster = SmartAccountRecordCodec.DecodeRoster(trItem.Value);
                    }
                    catch (FormatException) { return -1; }
                    if (control.Mode != SmartAccountProtocol.ModeThreshold) return -1;
                    try
                    {
                        if (!SmartAccountProtocol.TryParseThresholdProof(snapshot, proofBlob, roster.ThresholdM, roster.Members,
                                sid => CryptoLib.GetSchemeStatus(settings, activationHeight, sid), default, out long sum))
                            return -1;
                        return SmartAccountProtocol.ComputeProxyWitnessFee(settings, snapshot, parentHeight, proof.Length, sum);
                    }
                    catch (FormatException) { return -1; }
                }
                case SmartAccountProtocol.ProofTagSession:
                {
                    if (proof.Length <= 1 + SmartAccountProtocol.KeyHashSize)
                        return -1;
                    ReadOnlySpan<byte> sessionKeyHashSlice = proof.Slice(1, SmartAccountProtocol.KeyHashSize);
                    try
                    {
                        if (!SmartAccount.TryReadCurrentSession(snapshot, accountId, sessionKeyHashSlice, out SessionKeyRecord session))
                            return -1;
                        UInt160 proxy = SmartAccountProtocol.GetAccountAddress(accountId);
                        if (!SmartAccount.AllowsSessionTransaction(tx, proxy, session, activationHeight,
                            checkCurrentNetFee ? SmartAccount.SessionCheck.Transaction : SmartAccount.SessionCheck.Quote))
                            return -1;
                        sessionMaxFeePerTx = session.MaxFeePerTx;
                    }
                    catch (FormatException) { return -1; }
                    if (!SmartAccountProtocol.TryParseSessionProof(snapshot, proofBlob,
                            sid => CryptoLib.GetSchemeStatus(settings, activationHeight, sid), out _, out var entry))
                        return -1;
                    return SmartAccountProtocol.ComputeProxyWitnessFee(settings, snapshot, parentHeight, proof.Length, entry.CpuUnits);
                }
                case SmartAccountProtocol.ProofTagBootstrapThreshold:
                {
                    if (!SmartAccountProtocol.TryReadBootstrapPrefix(tx.Script, out UInt160 scriptAccount)
                        || scriptAccount != accountId
                        || SmartAccount.AccountExists(snapshot, accountId))
                        return -1;
                    if (!SmartAccountProtocol.TryParseBootstrapThresholdProof(
                            proofBlob,
                            sid => CryptoLib.GetSchemeStatus(settings, activationHeight, sid),
                            out byte m,
                            out byte[][] sortedKeyHashes,
                            out SmartAccountProtocol.BootstrapThresholdMember[] members,
                            out long signerCpuSum))
                        return -1;
                    UInt160 derived;
                    try { derived = SmartAccountProtocol.ComputeThresholdGenesisAccountId(m, sortedKeyHashes, out _); }
                    catch (FormatException) { return -1; }
                    if (derived != accountId) return -1;
                    if (!SmartAccountProtocol.IsGenesisRosterExpressible(settings, snapshot, parentHeight, m, members))
                        return -1;
                    return SmartAccountProtocol.ComputeProxyWitnessFee(settings, snapshot, parentHeight, proof.Length, signerCpuSum);
                }
                default:
                    return -1;
            }
        }

        /// <summary>
        /// Determines whether the specified contract is a standard contract. A standard contract is either a signature contract or a multi-signature contract.
        /// </summary>
        /// <param name="script">The script of the contract.</param>
        /// <returns><see langword="true"/> if the contract is a standard contract; otherwise, <see langword="false"/>.</returns>
        public static bool IsStandardContract(ReadOnlySpan<byte> script)
        {
            return IsSignatureContract(script) || IsMultiSigContract(script);
        }

        /// <summary>
        /// Convert the <see cref="StackItem"/> to an <see cref="IInteroperable"/>.
        /// </summary>
        /// <typeparam name="T">The type of the <see cref="IInteroperable"/>.</typeparam>
        /// <param name="item">The <see cref="StackItem"/> to convert.</param>
        /// <returns>The converted <see cref="IInteroperable"/>.</returns>
        public static T ToInteroperable<T>(this StackItem item) where T : IInteroperable
        {
            T t = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
            t.FromStackItem(item);
            return t;
        }

        /// <summary>
        /// Computes the hash of the specified script.
        /// </summary>
        /// <param name="script">The specified script.</param>
        /// <returns>The hash of the script.</returns>
        public static UInt160 ToScriptHash(this byte[] script)
        {
            return new UInt160(Crypto.Hash160(script));
        }

        /// <summary>
        /// Computes the hash of the specified script.
        /// </summary>
        /// <param name="script">The specified script.</param>
        /// <returns>The hash of the script.</returns>
        public static UInt160 ToScriptHash(this ReadOnlySpan<byte> script)
        {
            return new UInt160(Crypto.Hash160(script));
        }

        /// <summary>
        /// Verifies the witnesses of the specified <see cref="IVerifiable"/>.
        /// </summary>
        /// <param name="verifiable">The <see cref="IVerifiable"/> to be verified.</param>
        /// <param name="settings">The <see cref="ProtocolSettings"/> to be used for the verification.</param>
        /// <param name="snapshot">The snapshot used to read data.</param>
        /// <param name="datoshi">The maximum GAS that can be used, in the unit of datoshi, 1 datoshi = 1e-8 GAS.</param>
        /// <returns><see langword="true"/> if the <see cref="IVerifiable"/> is verified as valid; otherwise, <see langword="false"/>.</returns>
        public static bool VerifyWitnesses(this IVerifiable verifiable, ProtocolSettings settings, DataCache? snapshot, long datoshi)
        {
            if (datoshi < 0) return false;
            if (datoshi > MaxVerificationGas) datoshi = MaxVerificationGas;

            UInt160[] hashes;
            try
            {
                hashes = verifiable.GetScriptHashesForVerifying(snapshot!);
            }
            catch (InvalidOperationException)
            {
                return false;
            }
            if (verifiable.Witnesses == null) return false;
            if (hashes.Length != verifiable.Witnesses.Length) return false;
            if (verifiable is Transaction vTx && snapshot is not null)
            {
                uint pHeight = NativeContract.Ledger.CurrentIndex(snapshot);
                uint aHeight = Native.ContractManagement.NextBlockIndex(snapshot);
                long execFactor = NativeContract.Policy.GetExecFeeFactor(settings, snapshot, pHeight);
                if (!TrySumDeterministicWitnessMinimumFees(vTx, settings, snapshot, pHeight, aHeight, execFactor, hashes,
                        out bool invalidTemplate, out long totalMinFee)
                    || invalidTemplate
                    || totalMinFee > datoshi)
                {
                    return false;
                }
            }
            for (int i = 0; i < hashes.Length; i++)
            {
                if (!verifiable.VerifyWitness(settings, snapshot, hashes[i], verifiable.Witnesses[i], datoshi, out long fee))
                    return false;
                datoshi -= fee;
            }
            return true;
        }

        internal static bool TryvalidateUnifiedWitnessHeader(
            ProtocolSettings settings, DataCache? snapshot, uint parentHeight, uint activationHeight,
            UInt160 hash, Witness witness, out long minFee)
        {
            minFee = -1;
            if (snapshot is null || !settings.IsPostQuantumWitnessEnabled(activationHeight))
                return false;
            if (NativeContract.IsNative(hash) || hash != witness.ScriptHash)
                return false;
            if (!SmartAccountProtocol.TryReadNativeUnifiedInvocation(witness.InvocationScript, Witness.MaxInvocationScript,
                    out byte schemeId, out var pk, out var sig))
                return false;
            if (!CryptoLib.TryGetScheme(schemeId, out CryptoLib.SignatureSchemeInfo info)
                || info.PublicKeySize is not { } pkLen || info.SignatureSize is not { } sigLen
                || info.VerificationCpuUnits is not { } cpu)
                return false;
            if (CryptoLib.GetSchemeStatus(settings, activationHeight, schemeId) is not (SignatureSchemeStatus.Active or SignatureSchemeStatus.Retiring)
                || pk.Length != pkLen || sig.Length != sigLen)
                return false;
            Span<byte> pkDigest = stackalloc byte[32];
            CryptoLib.ComputeKeyHash(info.Id, pk.Span, pkDigest);
            if (!pkDigest.SequenceEqual(witness.VerificationScript.Span.Slice(2, 32)))
                return false;
            minFee = SmartAccountProtocol.ComputeUnifiedWitnessFee(settings, snapshot, parentHeight, pkLen, sigLen, cpu, schemeId);
            return minFee >= 0;
        }

        internal static bool TrySumDeterministicWitnessMinimumFees(
            Transaction tx, ProtocolSettings settings, DataCache? snapshot, uint parentHeight, uint activationHeight,
            long execFeeFactor, UInt160[] hashes, out bool hasInvalidTemplateWitness, out long totalMinFee)
        {
            hasInvalidTemplateWitness = false;
            totalMinFee = 0;
            if (tx.Witnesses is null || tx.Witnesses.Length != hashes.Length) return false;
            for (int i = 0; i < hashes.Length; i++)
            {
                Witness w = tx.Witnesses[i];
                ReadOnlySpan<byte> vSpan = w.VerificationScript.Span;
                long minFee = 0;
                if (IsSignatureContract(vSpan))
                {
                    if (!Transaction.IsSingleSignatureInvocationScript(w.InvocationScript, out _)
                        || NativeContract.IsNative(hashes[i]) || hashes[i] != w.ScriptHash)
                    {
                        hasInvalidTemplateWitness = true;
                        return true;
                    }
                    minFee = execFeeFactor * SignatureContractCost();
                }
                else if (IsMultiSigContract(vSpan, out int m, out int n))
                {
                    if (!Transaction.IsMultiSignatureInvocationScript(m, w.InvocationScript, out _)
                        || NativeContract.IsNative(hashes[i]) || hashes[i] != w.ScriptHash)
                    {
                        hasInvalidTemplateWitness = true;
                        return true;
                    }
                    minFee = execFeeFactor * MultiSignatureContractCost(m, n);
                }
                else if (IsUnifiedSignatureContract(vSpan))
                {
                    if (!TryvalidateUnifiedWitnessHeader(settings, snapshot, parentHeight, activationHeight, hashes[i], w, out minFee))
                    {
                        hasInvalidTemplateWitness = true;
                        return true;
                    }
                }
                else if (SmartAccountProtocol.IsProxyVerificationScript(vSpan, out UInt160 accountId))
                {
                    if (snapshot is null
                        || NativeContract.IsNative(hashes[i])
                        || hashes[i] != w.ScriptHash
                        || !settings.IsSmartAccountEnabled(activationHeight)
                        || NativeContract.ContractManagement.GetContract(snapshot, NativeContract.SmartAccount.Hash) is null
                        || !SmartAccountProtocol.TryReadSingleDataPush(w.InvocationScript, Witness.MaxInvocationScript, out var proofBlob))
                    {
                        hasInvalidTemplateWitness = true;
                        return true;
                    }
                    minFee = EstimateProxyWitnessMinimumFee(snapshot, settings, parentHeight, activationHeight, tx, accountId, proofBlob);
                    if (minFee < 0)
                    {
                        hasInvalidTemplateWitness = true;
                        return true;
                    }
                }

                if (minFee > long.MaxValue - totalMinFee)
                    totalMinFee = long.MaxValue;
                else
                    totalMinFee += minFee;
            }
            return true;
        }

        internal static void RethrowIfFatalVerifierUnavailable(Exception? faultException)
        {
            for (Exception? cur = faultException; cur is not null; cur = cur.InnerException)
            {
                if (cur is NotSupportedException
                    && cur.InnerException is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(cur).Throw();
                }
            }
        }

        internal static bool VerifyWitness(this IVerifiable verifiable, ProtocolSettings settings, DataCache? snapshot, UInt160 hash, Witness witness, long datoshi, out long fee)
        {
            return VerifyOrdinaryWitness(verifiable, settings, snapshot, hash, witness, datoshi, out fee);
        }

        private static bool VerifyOrdinaryWitness(IVerifiable verifiable, ProtocolSettings settings, DataCache? snapshot, UInt160 hash, Witness witness, long datoshi, out long fee)
        {
            fee = 0;
            if (datoshi < 0 || witness.VerificationScript.Length > Witness.MaxVerificationScript || witness.InvocationScript.Length > Witness.MaxInvocationScript) return false;
            if (witness.VerificationScript.Length > 0 && (NativeContract.IsNative(hash) || hash != witness.ScriptHash))
                return false;
            uint parentHeight = snapshot is null ? 0 : NativeContract.Ledger.CurrentIndex(snapshot);
            uint activationHeight = snapshot is null ? 0 : Native.ContractManagement.NextBlockIndex(snapshot);
            if (witness.InvocationScript.Length > Witness.LegacyMaxInvocationScript
                && (verifiable is not Transaction || !IsLongWitnessAllowed(settings, snapshot, activationHeight, witness)))
                return false;
            if (verifiable is Transaction && IsUnifiedSignatureContract(witness.VerificationScript.Span))
            {
                if (!TryvalidateUnifiedWitnessHeader(settings, snapshot, parentHeight, activationHeight, hash, witness, out long minFee)
                    || datoshi < minFee)
                    return false;
            }
            if (verifiable is Transaction tx && SmartAccountProtocol.IsProxyVerificationScript(witness.VerificationScript.Span, out UInt160 accountId))
            {
                if (snapshot is null
                    || !settings.IsSmartAccountEnabled(activationHeight)
                    || NativeContract.ContractManagement.GetContract(snapshot, NativeContract.SmartAccount.Hash) is null)
                    return false;
                if (!SmartAccountProtocol.TryReadSingleDataPush(witness.InvocationScript, Witness.MaxInvocationScript, out var proofBlob))
                    return false;
                long minFee = EstimateProxyWitnessMinimumFee(snapshot, settings, parentHeight, activationHeight, tx, accountId, proofBlob);
                if (minFee < 0 || datoshi < minFee) return false;
            }
            Script invocationScript;
            try
            {
                invocationScript = new Script(witness.InvocationScript, true);
            }
            catch (BadScriptException)
            {
                return false;
            }
            using (ApplicationEngine engine = ApplicationEngine.Create(TriggerType.Verification, verifiable, snapshot?.CloneCache()!, null, settings, datoshi))
            {
                if (witness.VerificationScript.Length == 0)
                {
                    if (snapshot is null) throw new ArgumentNullException(nameof(snapshot), "Snapshot cannot be null when verification script is empty.");
                    ContractState? cs = NativeContract.ContractManagement.GetContract(snapshot, hash);
                    if (cs is null) return false;
                    ContractMethodDescriptor? md = cs.Manifest.Abi.GetMethod(ContractBasicMethod.Verify, ContractBasicMethod.VerifyPCount);
                    if (md?.ReturnType != ContractParameterType.Boolean) return false;
                    engine.LoadContract(cs, md, CallFlags.ReadOnly);
                }
                else
                {
                    if (NativeContract.IsNative(hash)) return false;
                    if (hash != witness.ScriptHash) return false;
                    Script verificationScript;
                    try
                    {
                        verificationScript = new Script(witness.VerificationScript, true);
                    }
                    catch (BadScriptException)
                    {
                        return false;
                    }
                    engine.LoadScript(verificationScript, initialPosition: 0, configureState: p =>
                    {
                        p.CallFlags = CallFlags.ReadOnly;
                        p.ScriptHash = hash;
                    });
                }

                engine.LoadScript(invocationScript, configureState: p => p.CallFlags = CallFlags.None);

                if (engine.Execute() == VMState.FAULT)
                {
                    RethrowIfFatalVerifierUnavailable(engine.FaultException);
                    return false;
                }
                if (engine.ResultStack.Count != 1) return false;
                try
                {
                    if (!engine.ResultStack.Peek().GetBoolean()) return false;
                }
                catch
                {
                    return false;
                }
                fee = engine.FeeConsumed;
            }
            return true;
        }
    }
}
