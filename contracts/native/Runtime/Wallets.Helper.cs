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
using Neo.Extensions;
using Neo.Network.P2P;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using Neo.VM.Types;
using System;
using System.Numerics;
using static Neo.SmartContract.Helper;
using Array = System.Array;
using ECCurve = Neo.Cryptography.ECC.ECCurve;
using ECPoint = Neo.Cryptography.ECC.ECPoint;

namespace Neo.Wallets
{
    /// <summary>
    /// A helper class related to wallets.
    /// </summary>
    public static class Helper
    {
        /// <summary>
        /// Signs an <see cref="IVerifiable"/> with the specified private key.
        /// </summary>
        /// <param name="verifiable">The <see cref="IVerifiable"/> to sign.</param>
        /// <param name="key">The private key to be used.</param>
        /// <param name="network">The magic number of the NEO network.</param>
        /// <returns>The signature for the <see cref="IVerifiable"/>.</returns>
        public static byte[] Sign(this IVerifiable verifiable, KeyPair key, uint network)
        {
            return Crypto.Sign(verifiable.GetSignData(network), key);
        }

        /// <summary>
        /// Converts the specified script hash to an address.
        /// </summary>
        /// <param name="scriptHash">The script hash to convert.</param>
        /// <param name="version">The address version.</param>
        /// <returns>The converted address.</returns>
        public static string ToAddress(this UInt160 scriptHash, byte version)
        {
            Span<byte> data = stackalloc byte[21];
            data[0] = version;
            scriptHash.Serialize(data[1..]);
            return Base58.Base58CheckEncode(data);
        }

        /// <summary>
        /// Converts the specified address to a script hash.
        /// </summary>
        /// <param name="address">The address to convert.</param>
        /// <param name="version">The address version.</param>
        /// <returns>The converted script hash.</returns>
        public static UInt160 ToScriptHash(this string address, byte version)
        {
            var data = address.Base58CheckDecode();
            if (data.Length != 21)
                throw new FormatException($"Invalid address format: expected 21 bytes after Base58Check decoding, but got {data.Length} bytes. The address may be corrupted or in an invalid format.");
            if (data[0] != version)
                throw new FormatException($"Invalid address version: expected version {version}, but got {data[0]}. The address may be for a different network.");
            return new UInt160(data.AsSpan(1));
        }

        internal static byte[] XOR(byte[] x, byte[] y)
        {
            if (x.Length != y.Length)
                throw new ArgumentException($"The x.Length({x.Length}) and y.Length({y.Length}) must be equal.");
            var r = new byte[x.Length];
            for (var i = 0; i < r.Length; i++)
                r[i] = (byte)(x[i] ^ y[i]);
            return r;
        }

        public static Contract CreateWalletContract(byte schemeId, ReadOnlySpan<byte> publicKey)
        {
            if (!CryptoLib.TryGetScheme(schemeId, out CryptoLib.SignatureSchemeInfo info)
                || info.PublicKeySize is not { } pkLen)
                throw new ArgumentException(CryptoLib.ErrorSchemeInvalid, nameof(schemeId));
            if (publicKey.Length != pkLen)
                throw new ArgumentException(CryptoLib.ErrorKeySizeMismatch, nameof(publicKey));
            bool legacyR1 = schemeId == SignatureScheme.Secp256r1Sha256;
            byte[] script = legacyR1
                ? Contract.CreateSignatureRedeemScript(ECPoint.DecodePoint(publicKey, ECCurve.Secp256r1))
                : Contract.CreateUnifiedSignatureRedeemScript(CryptoLib.ComputeKeyHash(schemeId, publicKey));
            return new Contract
            {
                Script = script,
                ParameterList = legacyR1
                    ? new[] { ContractParameterType.Signature }
                    : new[] { ContractParameterType.ByteArray, ContractParameterType.ByteArray, ContractParameterType.Integer },
            };
        }

        /// <summary>
        /// Calculates the network fee for the specified transaction.
        /// In the unit of datoshi, 1 datoshi = 1e-8 GAS
        /// </summary>
        /// <param name="tx">The transaction to calculate.</param>
        /// <param name="snapshot">The snapshot used to read data.</param>
        /// <param name="settings">Thr protocol settings to use.</param>
        /// <param name="wallet">User wallet.</param>
        /// <param name="maxExecutionCost">The maximum cost that can be spent when a contract is executed.</param>
        /// <returns>The network fee of the transaction.</returns>
        public static long CalculateNetworkFee(this Transaction tx, DataCache snapshot, ProtocolSettings settings, Wallet? wallet = null, long maxExecutionCost = ApplicationEngine.TestModeGas)
        {
            Func<UInt160, byte[]?>? accountScript = wallet != null ? (scriptHash) => wallet.GetAccount(scriptHash)?.Contract?.Script : null;
            Func<UInt160, byte>? accountScheme = wallet != null
                ? (scriptHash) => wallet.GetAccount(scriptHash) is { HasKey: true } acc && acc.GetKey() is { } kp ? kp.SchemeId : (byte)0
                : null;
            return CalculateNetworkFeeCore(tx, snapshot, settings, accountScript, accountScheme, maxExecutionCost);
        }

        /// <summary>
        /// Calculates the network fee for the specified transaction.
        /// In the unit of datoshi, 1 datoshi = 1e-8 GAS
        /// </summary>
        /// <param name="tx">The transaction to calculate.</param>
        /// <param name="snapshot">The snapshot used to read data.</param>
        /// <param name="settings">Thr protocol settings to use.</param>
        /// <param name="accountScript">Function to retrive the script's account from a hash.</param>
        /// <param name="maxExecutionCost">The maximum cost that can be spent when a contract is executed.</param>
        /// <returns>The network fee of the transaction.</returns>
        public static long CalculateNetworkFee(this Transaction tx, DataCache snapshot, ProtocolSettings settings,
            Func<UInt160, byte[]?>? accountScript, long maxExecutionCost = ApplicationEngine.TestModeGas) =>
            CalculateNetworkFeeCore(tx, snapshot, settings, accountScript, accountScheme: null, maxExecutionCost);

        internal static long CalculateNetworkFeeCore(Transaction tx, DataCache snapshot, ProtocolSettings settings,
            Func<UInt160, byte[]?>? accountScript, Func<UInt160, byte>? accountScheme, long maxExecutionCost = ApplicationEngine.TestModeGas)
        {
            var hashes = tx.GetScriptHashesForVerifying(snapshot);
            if (tx.Witnesses is { Length: > 0 } && tx.Witnesses.Length != hashes.Length)
                throw new ArgumentException("The witness count must match the signer count.", nameof(tx));
            long remainingWitnessGas = Math.Min(maxExecutionCost, MaxVerificationGas);
            if (remainingWitnessGas <= 0) throw new ArgumentOutOfRangeException(nameof(maxExecutionCost));

            // base size for transaction: includes const_header + signers + attributes + script + hashes
            int size = Transaction.HeaderSize + tx.Signers.GetVarSize() + tx.Attributes.GetVarSize()
                + tx.Script.GetVarSize() + hashes.Length.GetVarSize();
            int index = -1;
            uint tipHeight = NativeContract.Ledger.CurrentIndex(snapshot);
            uint height = ContractManagement.NextBlockIndex(snapshot);
            var simulation = tx;
            var execFeeFactor = NativeContract.Policy.GetExecFeeFactor(settings, snapshot, tipHeight);
            BigInteger networkFee = 0;
            ulong? minSessionFeeCap = null;
            // In Transaction.VerifyStateDependent, MaxVerificationGas caps witness execution fees AFTER
            // deducting byte fees and attribute fees from NetworkFee.
            long feePerByte = NativeContract.Policy.GetFeePerByte(snapshot);
            BigInteger attributeFee = 0;
            foreach (var attr in tx.Attributes)
            {
                attributeFee += attr.CalculateNetworkFee(snapshot, tx);
            }
            long VerificationGas()
            {
                if (remainingWitnessGas <= 0) throw new InvalidOperationException("Insufficient GAS.");
                return remainingWitnessGas;
            }
            void ChargeWitnessGas(long consumed)
            {
                remainingWitnessGas -= consumed;
                maxExecutionCost -= consumed;
                if (remainingWitnessGas < 0 || maxExecutionCost < 0)
                    throw new InvalidOperationException("Insufficient GAS.");
                networkFee += consumed;
            }
            (int Length, long Cpu) UnsignedThresholdCost(ThresholdRosterRecord roster)
            {
                int count = roster.Members.Length; // DecodeRoster enforces ThresholdRosterMax.
                Span<int> sizes = stackalloc int[count];
                Span<long> cpus = stackalloc long[count];
                for (int i = 0; i < count; i++)
                {
                    if (!SmartAccount.TryResolveRegisteredKey(snapshot, roster.Members[i], out byte sid, out _)
                        || CryptoLib.GetSchemeStatus(settings, height, sid) is not (SignatureSchemeStatus.Active or SignatureSchemeStatus.Retiring)
                        || !CryptoLib.TryGetScheme(sid, out var info)
                        || info.SignatureSize is not { } size || info.VerificationCpuUnits is not { } cpu)
                        throw new ArgumentException("A threshold member scheme is unavailable for fee estimation.", nameof(tx));
                    sizes[i] = size;
                    cpus[i] = cpu;
                }
                if (!SmartAccountProtocol.TryGetThresholdCost(roster.ThresholdM, sizes, cpus, out int length, out long sum))
                    throw new ArgumentException("Invalid threshold roster for fee estimation.", nameof(tx));
                return (length, sum);
            }

            Span<byte> uniPkDigest = stackalloc byte[32];
            foreach (var hash in hashes)
            {
                index++;
                ReadOnlyMemory<byte> witnessScriptMem = accountScript != null && accountScript(hash) is { } accScript
                    ? accScript
                    : default;
                ReadOnlyMemory<byte> invocationMem = tx.Witnesses is not null && index < tx.Witnesses.Length && tx.Witnesses[index] is { } wSlot
                    ? wSlot.InvocationScript
                    : default;

                if (tx.Witnesses is not null && index < tx.Witnesses.Length && witnessScriptMem.IsEmpty)
                {
                    var witness = tx.Witnesses[index];
                    if (witness is not null)
                    {
                        witnessScriptMem = witness.VerificationScript;
                        if (witnessScriptMem.IsEmpty)
                            invocationMem = witness.InvocationScript;
                    }
                }

                if (witnessScriptMem.IsEmpty)
                {
                    // Contract-based verification
                    var contract = NativeContract.ContractManagement.GetContract(snapshot, hash);
                    if (contract is null)
                        throw new ArgumentException($"The smart contract or address {hash} ({hash.ToAddress(settings.AddressVersion)}) is not found. " +
                            $"If this is your wallet address and you want to sign a transaction with it, make sure you have opened this wallet.");
                    var md = contract.Manifest.Abi.GetMethod(ContractBasicMethod.Verify, ContractBasicMethod.VerifyPCount);
                    if (md is null)
                        throw new ArgumentException($"The smart contract {contract.Hash} haven't got verify method");
                    if (md.ReturnType != ContractParameterType.Boolean)
                        throw new ArgumentException("The verify method doesn't return boolean value.");
                    if (md.Parameters.Length > 0 && invocationMem.IsEmpty && (tx.Witnesses is null || index >= tx.Witnesses.Length || tx.Witnesses[index] is null))
                    {
                        var script = new ScriptBuilder();
                        foreach (var par in md.Parameters)
                        {
                            switch (par.Type)
                            {
                                case ContractParameterType.Any:
                                case ContractParameterType.Signature:
                                case ContractParameterType.String:
                                case ContractParameterType.ByteArray:
                                    script.EmitPush(new byte[64]);
                                    break;
                                case ContractParameterType.Boolean:
                                    script.EmitPush(true);
                                    break;
                                case ContractParameterType.Integer:
                                    script.Emit(OpCode.PUSHINT256, new byte[Integer.MaxSize]);
                                    break;
                                case ContractParameterType.Hash160:
                                    script.EmitPush(new byte[UInt160.Length]);
                                    break;
                                case ContractParameterType.Hash256:
                                    script.EmitPush(new byte[UInt256.Length]);
                                    break;
                                case ContractParameterType.PublicKey:
                                    script.EmitPush(new byte[33]);
                                    break;
                                case ContractParameterType.Array:
                                    script.Emit(OpCode.NEWARRAY0);
                                    break;
                            }
                        }
                        invocationMem = script.ToArray();
                    }

                    // Empty verification and non-empty invocation scripts
                    var invSize = invocationMem.Length.GetVarSize() + invocationMem.Length;
                    size += Array.Empty<byte>().GetVarSize() + invSize;

                    // Check verify cost
                    using ApplicationEngine engine = ApplicationEngine.Create(TriggerType.Verification, simulation,
                        snapshot.CloneCache(), settings: settings, gas: VerificationGas());

                    engine.LoadContract(contract, md, CallFlags.ReadOnly);
                    if (!invocationMem.IsEmpty) engine.LoadScript(new Script(invocationMem, false), configureState: p => p.CallFlags = CallFlags.None);
                    if (engine.Execute() == VMState.HALT)
                    {
                        // https://github.com/neo-project/neo/issues/2805
                        if (engine.ResultStack.Count != 1) throw new ArgumentException($"Smart contract {contract.Hash} verification fault.");
                        _ = engine.ResultStack.Pop().GetBoolean(); // Ensure that the result is boolean
                    }
                    else
                    {
                        SmartContract.Helper.RethrowIfFatalVerifierUnavailable(engine.FaultException);
                    }
                    ChargeWitnessGas(engine.FeeConsumed);
                }
                else
                {
                    ReadOnlySpan<byte> witnessScript = witnessScriptMem.Span;
                    int witnessScriptVarSize = witnessScript.Length.GetVarSize() + witnessScript.Length;
                    // Regular signature verification.
                    if (IsSignatureContract(witnessScript))
                    {
                        size += 67 + witnessScriptVarSize;
                        ChargeWitnessGas(execFeeFactor * SignatureContractCost());
                    }
                    else if (IsMultiSigContract(witnessScript, out int m, out int n))
                    {
                        var sizeInv = 66 * m;
                        size += sizeInv.GetVarSize() + sizeInv + witnessScriptVarSize;
                        ChargeWitnessGas(execFeeFactor * MultiSignatureContractCost(m, n));
                    }
                    else if (IsUnifiedSignatureContract(witnessScript))
                    {
                        if (!settings.IsPostQuantumWitnessEnabled(height))
                            throw new ArgumentException("Unified post-quantum witnesses are not enabled at this block height.", nameof(tx));
                        if (NativeContract.IsNative(hash) || witnessScript.ToScriptHash() != hash)
                            throw new ArgumentException($"The verification script does not match account {hash}.", nameof(tx));
                        int uniPkLen, uniSigLen;
                        long uniCpu;
                        byte resolvedSchemeId;
                        if (!invocationMem.IsEmpty
                            && SmartAccountProtocol.TryReadNativeUnifiedInvocation(invocationMem, Witness.MaxInvocationScript,
                                out byte uniSchemeId, out var uniPk, out var uniSig)
                            && CryptoLib.TryGetScheme(uniSchemeId, out var uniInfo)
                            && CryptoLib.GetSchemeStatus(settings, height, uniSchemeId) is SignatureSchemeStatus.Active or SignatureSchemeStatus.Retiring
                            && uniInfo.PublicKeySize is { } pkL
                            && uniInfo.SignatureSize is { } sigL
                            && uniInfo.VerificationCpuUnits is { } cpuU
                            && uniPk.Length == pkL
                            && uniSig.Length == sigL
                            && CompareUnifiedCommitment(uniInfo.Id, uniPk.Span, witnessScript.Slice(2, 32), uniPkDigest))
                        {
                            resolvedSchemeId = uniSchemeId;
                            uniPkLen = pkL;
                            uniSigLen = sigL;
                            uniCpu = cpuU;
                            size += invocationMem.Length.GetVarSize() + invocationMem.Length + witnessScriptVarSize;
                        }
                        else if (invocationMem.IsEmpty
                            && accountScheme is not null
                            && accountScheme(hash) is byte wSid && wSid != 0
                            && CryptoLib.TryGetScheme(wSid, out var wInfo)
                            && CryptoLib.GetSchemeStatus(settings, height, wSid) is SignatureSchemeStatus.Active or SignatureSchemeStatus.Retiring
                            && wInfo.PublicKeySize is { } wPkL
                            && wInfo.SignatureSize is { } wSigL
                            && wInfo.VerificationCpuUnits is { } wCpuU)
                        {
                            resolvedSchemeId = wSid;
                            uniPkLen = wPkL;
                            uniSigLen = wSigL;
                            uniCpu = wCpuU;
                            int invLen = SmartAccountProtocol.GetMinimalSchemePushSize(wSid)
                                + SmartAccountProtocol.DataPushSize(uniPkLen) + SmartAccountProtocol.DataPushSize(uniSigLen);
                            size += invLen.GetVarSize() + invLen + witnessScriptVarSize;
                        }
                        else
                        {
                            throw new ArgumentException("A 39-byte unified witness requires a populated 3-item invocation script or an unlocked wallet account to estimate NetworkFee.", nameof(tx));
                        }
                        ChargeWitnessGas(SmartAccountProtocol.ComputeUnifiedWitnessFee(settings, snapshot, tipHeight, uniPkLen, uniSigLen, uniCpu, resolvedSchemeId));
                    }
                    else if (SmartAccountProtocol.IsProxyVerificationScript(witnessScript, out UInt160 proxyAccountId))
                    {
                        if (!settings.IsSmartAccountEnabled(height)
                            || NativeContract.ContractManagement.GetContract(snapshot, NativeContract.SmartAccount.Hash) is null)
                        {
                            throw new ArgumentException("SmartAccount is not active at this block height.", nameof(tx));
                        }
                        if (NativeContract.IsNative(hash) || witnessScript.ToScriptHash() != hash)
                            throw new ArgumentException($"The verification script does not match account {hash}.", nameof(tx));
                        if (!invocationMem.IsEmpty
                            && SmartAccountProtocol.TryReadSingleDataPush(invocationMem, Witness.MaxInvocationScript, out var proofBlob))
                        {
                            long proxyFee = EstimateProxyWitnessMinimumFee(snapshot, settings, tipHeight, height, tx, proxyAccountId, proofBlob,
                                checkCurrentNetFee: false, out ulong? sessionFeeCap);
                            if (proxyFee < 0)
                                throw new ArgumentException("The SmartAccount proxy witness proof is malformed or ineligible.", nameof(tx));
                            if (sessionFeeCap is { } cap && (minSessionFeeCap is null || cap < minSessionFeeCap.Value))
                                minSessionFeeCap = cap;
                            size += invocationMem.Length.GetVarSize() + invocationMem.Length + witnessScriptVarSize;
                            ChargeWitnessGas(proxyFee);
                        }
                        else if (invocationMem.IsEmpty
                            && snapshot.TryGet(StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixAccountControl, proxyAccountId), out var acItem)
                            && acItem is not null)
                        {
                            AccountControlRecord control = SmartAccountRecordCodec.DecodeControl(acItem.Value);
                            int proofLen;
                            long cpuSum;
                            if (control.Mode == SmartAccountProtocol.ModeSingleKey)
                            {
                                if (!CryptoLib.TryGetScheme(control.CustodySchemeId, out var cInfo)
                                    || CryptoLib.GetSchemeStatus(settings, height, control.CustodySchemeId) is not (SignatureSchemeStatus.Active or SignatureSchemeStatus.Retiring)
                                    || cInfo.SignatureSize is not { } cSigLen
                                    || cInfo.VerificationCpuUnits is not { } cCpu)
                                {
                                    throw new ArgumentException("The SmartAccount single-key custody scheme is unavailable for fee estimation.", nameof(tx));
                                }
                                proofLen = 1 + cSigLen;
                                cpuSum = cCpu;
                            }
                            else if (control.Mode == SmartAccountProtocol.ModeThreshold
                                && snapshot.TryGet(StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixThresholdRoster, proxyAccountId), out var trItem)
                                && trItem is not null)
                            {
                                (proofLen, cpuSum) = UnsignedThresholdCost(SmartAccountRecordCodec.DecodeRoster(trItem.Value));
                            }
                            else
                            {
                                throw new ArgumentException("A session SmartAccount witness requires a sized proof template to estimate NetworkFee.", nameof(tx));
                            }
                            int invLen = SmartAccountProtocol.DataPushSize(proofLen);
                            size += invLen.GetVarSize() + invLen + witnessScriptVarSize;
                            ChargeWitnessGas(SmartAccountProtocol.ComputeProxyWitnessFee(settings, snapshot, tipHeight, proofLen, cpuSum));
                        }
                        else
                        {
                            throw new ArgumentException("The SmartAccount proxy witness invocation script is malformed.", nameof(tx));
                        }
                    }
                    else
                    {
                        // Arbitrary non-empty witnesses
                        // must be executed and sized; they are neither standard signatures
                        // nor deployed-contract witnesses with an empty verification script.
                        if (NativeContract.IsNative(hash) || witnessScript.ToScriptHash() != hash)
                            throw new ArgumentException($"The verification script does not match account {hash}.", nameof(tx));
                        Script verification;
                        Script invocation;
                        try
                        {
                            verification = new Script(witnessScriptMem, true);
                            invocation = new Script(invocationMem, true);
                        }
                        catch (BadScriptException error)
                        {
                            throw new ArgumentException("The custom witness script is malformed.", nameof(tx), error);
                        }
                        size += invocationMem.Length.GetVarSize() + invocationMem.Length + witnessScriptVarSize;
                        using ApplicationEngine engine = ApplicationEngine.Create(TriggerType.Verification, simulation,
                            snapshot.CloneCache(), settings: settings, gas: VerificationGas());
                        engine.LoadScript(verification, configureState: state =>
                        {
                            state.CallFlags = CallFlags.ReadOnly;
                            state.ScriptHash = hash;
                        });
                        engine.LoadScript(invocation, configureState: state => state.CallFlags = CallFlags.None);
                        if (engine.Execute() != VMState.HALT || engine.ResultStack.Count != 1)
                        {
                            SmartContract.Helper.RethrowIfFatalVerifierUnavailable(engine.FaultException);
                            throw new ArgumentException("The custom witness verification failed within the available GAS budget.", nameof(tx), engine.FaultException);
                        }
                        bool valid;
                        try { valid = engine.ResultStack.Peek().GetBoolean(); }
                        catch (Exception error) when (error is InvalidCastException or InvalidOperationException)
                        {
                            throw new ArgumentException("The custom witness must return a Boolean-compatible result.", nameof(tx), error);
                        }
                        if (!valid) throw new ArgumentException("The custom witness verification returned false.", nameof(tx));
                        ChargeWitnessGas(engine.FeeConsumed);
                    }
                }
            }
            if (size > Transaction.MaxTransactionSize)
                throw new ArgumentException($"Transaction size ({size} B) exceeds MaxTransactionSize ({Transaction.MaxTransactionSize} B).", nameof(tx));
            networkFee += size * feePerByte + attributeFee;
            long computedFee = (long)networkFee;
            if (minSessionFeeCap is { } maxCap && !SmartAccount.WithinSessionFeeCap(tx.SystemFee, computedFee, maxCap))
                throw new ArgumentException("The transaction fees exceed the SmartAccount session MaxFeePerTx cap.", nameof(tx));
            return computedFee;
        }

        private static bool CompareUnifiedCommitment(byte schemeId, ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> expected, Span<byte> scratch)
        {
            CryptoLib.ComputeKeyHash(schemeId, publicKey, scratch);
            return scratch.SequenceEqual(expected);
        }
    }
}
