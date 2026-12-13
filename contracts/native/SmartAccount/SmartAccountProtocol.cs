// Copyright (C) 2015-2026 The Neo Project.
//
// SmartAccountProtocol.cs file belongs to the neo project and is free
// software distributed under the MIT software license, see the
// accompanying file LICENSE in the main directory of the
// repository or http://www.opensource.org/licenses/mit-license.php
// for more details.
//
// Redistribution and use in source and binary forms with or without
// modifications are permitted.

using Neo.Cryptography;
using Neo.Extensions;
using Neo.Persistence;
using Neo.VM;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;
using System.Security.Cryptography;

namespace Neo.SmartContract.Native
{
    /// <summary>
    /// Witness-First protocol constants, binary framing, script templates, and domain-separated digests
    /// (normative source: <c>protocol/NEO_SmartAccount_Protocol.md</c> &amp; <c>profile.json</c>).
    /// </summary>
    internal static class SmartAccountProtocol
    {
        internal const byte ProtocolVersion = 1;
        internal const byte RecordSchemaVersion = 1;
        internal const byte PreferredPqcSchemeId = SignatureScheme.MlDsa65;

        internal const string ProfileDigestHex = "66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6";
        internal static readonly byte[] ProfileDigestBytes = Convert.FromHexString(ProfileDigestHex);

        internal const long BaseCpuUnits = 32768L;
        internal const int KeyHashSize = 32;
        internal const int ThresholdRosterMax = 10;
        internal const int GuardianRosterMax = 10;
        internal const uint ThresholdDelayBlocks = 40320u;
        internal const uint ThresholdWindowBlocks = 40320u;
        internal const uint RecoveryMinDelayBlocks = 40320u;
        internal const int AppDomainMaxBytes = 256;

        internal const int WitnessInvocationMaxBytes = 67072;
        internal const int VerificationScriptMaxBytes = 1024;
        internal const int TransactionMaxBytes = 102400;

        // Logical storage prefixes under native SmartAccount contract (database key adds 4-byte contract ID).
        internal const byte PrefixProxyIndex = 0x11;
        internal const byte PrefixAccountControl = 0x51;
        internal const byte PrefixThresholdRoster = 0x57;
        internal const byte PrefixPendingThreshold = 0x58;
        internal const byte PrefixSessionKey = 0x59;
        internal const byte PrefixGuardianRoster = 0x5A;
        internal const byte PrefixPendingRecovery = 0x5B;
        internal const byte PrefixKeyRegistry = 0x60;

        // Mode, session scope, and proof tags
        internal const byte ModeSingleKey = 0;
        internal const byte ModeThreshold = 1;

        internal const byte SessionScopeDirectContract = 1;
        internal const byte SessionScopeCalledByGuard = 2;

        internal const byte ProofTagSingle = 0x00;
        internal const byte ProofTagBootstrap = 0x01;
        internal const byte ProofTagThreshold = 0x02;
        internal const byte ProofTagSession = 0x03;

        // DsaAdmin & DsaGuardian action tags
        internal const byte AdminActionRotate = 0x01;
        internal const byte AdminActionProposeThreshold = 0x02;
        internal const byte AdminActionCancelThreshold = 0x03;
        internal const byte AdminActionGrantSession = 0x04;
        internal const byte AdminActionRevokeSession = 0x05;
        internal const byte AdminActionSetGuardians = 0x06;
        internal const byte AdminActionCancelRecovery = 0x07;
        internal const byte AdminActionRevokeAllSessions = 0x08;
        internal const byte GuardianActionInitiateRecovery = 0x01;

        // Error codes (fail closed with clear SA_* diagnostic prefix)
        internal const string ErrorProtocolVersion = "SA_PROTOCOL_VERSION";
        internal const string ErrorUnauthorized = "SA_UNAUTHORIZED";
        internal const string ErrorAccountNotFound = "SA_ACCOUNT_NOT_FOUND";
        internal const string ErrorAccountExists = "SA_ACCOUNT_EXISTS";
        internal const string ErrorAccountIdInvalid = "SA_ACCOUNT_ID_INVALID";
        internal const string ErrorDeadlineExpired = "SA_DEADLINE_EXPIRED";
        internal const string ErrorSchemeUnavailable = "SA_SCHEME_UNAVAILABLE";
        internal const string ErrorSchemeMismatch = "SA_SCHEME_MISMATCH";
        internal const string ErrorKeyHashMalformed = "SA_KEY_HASH_MALFORMED";
        internal const string ErrorKeyFormatInvalid = "SA_KEY_FORMAT_INVALID";
        internal const string ErrorKeyRegistryConflict = "SA_KEY_REGISTRY_CONFLICT";
        internal const string ErrorKeyRegistryMalformed = "SA_KEY_REGISTRY_MALFORMED";
        internal const string ErrorSignatureInvalid = "SA_SIGNATURE_INVALID";
        internal const string ErrorThresholdInvalid = "SA_THRESHOLD_INVALID";
        internal const string ErrorProposalNotFound = "SA_PROPOSAL_NOT_FOUND";
        internal const string ErrorProposalWindowInvalid = "SA_PROPOSAL_WINDOW_INVALID";
        internal const string ErrorProposalMismatch = "SA_PROPOSAL_MISMATCH";
        internal const string ErrorProofMalformed = "SA_PROOF_MALFORMED";
        internal const string ErrorModeMismatch = "SA_MODE_MISMATCH";
        internal const string ErrorSessionNotFound = "SA_SESSION_NOT_FOUND";
        internal const string ErrorSessionScopeInvalid = "SA_SESSION_SCOPE_INVALID";
        internal const string ErrorSessionFeeExceeded = "SA_SESSION_FEE_EXCEEDED";
        internal const string ErrorGuardianInvalid = "SA_GUARDIAN_INVALID";
        internal const string ErrorRecoveryNotFound = "SA_RECOVERY_NOT_FOUND";
        internal const string ErrorRecoveryExists = "SA_RECOVERY_EXISTS";
        internal const string ErrorRecoveryWindowInvalid = "SA_RECOVERY_WINDOW_INVALID";
        internal const string ErrorRecoveryMismatch = "SA_RECOVERY_MISMATCH";

        // Event names (exact 13 closed ABI events)
        internal const string EventKeyRegistered = "KeyRegistered";
        internal const string EventAccountCreated = "AccountCreated";
        internal const string EventCustodyRotated = "CustodyRotated";
        internal const string EventThresholdProposed = "ThresholdProposed";
        internal const string EventThresholdApplied = "ThresholdApplied";
        internal const string EventThresholdCancelled = "ThresholdCancelled";
        internal const string EventSessionKeyGranted = "SessionKeyGranted";
        internal const string EventSessionKeyRevoked = "SessionKeyRevoked";
        internal const string EventAllSessionsRevoked = "AllSessionsRevoked";
        internal const string EventGuardiansUpdated = "GuardiansUpdated";
        internal const string EventRecoveryInitiated = "RecoveryInitiated";
        internal const string EventRecoveryFinalized = "RecoveryFinalized";
        internal const string EventRecoveryCancelled = "RecoveryCancelled";

        private const byte PushData1 = 0x0C;
        private const byte PushData2 = 0x0D;
        private const byte PushData4 = 0x0E;
        private const byte Push0 = 0x10;
        private const byte Push1 = 0x11;
        private const byte Push16 = 0x20;

        internal static readonly byte[] ServiceHashBytes =
            Helper.GetContractHash(UInt160.Zero, 0, "SmartAccount").ToArray();
        internal static readonly UInt160 ServiceHash = new(ServiceHashBytes);

        private static ReadOnlySpan<byte> AccountPushHeader => [PushData1, (byte)UInt160.Length];
        private const int AccountPushLength = 2 + UInt160.Length;

        private static readonly byte[] ProxyTail = BuildCallTail(2, CallFlags.ReadOnly, "verify");
        private static readonly byte[] BootstrapTail = BuildCallTail(1, CallFlags.All, "bootstrapAccount");

        internal const int ProxyScriptLength = 60;
        internal const int BootstrapPrefixLength = 70;

        private static readonly byte[] TxDomainPrefix = "NeoSA/Tx"u8.ToArray();
        private static readonly byte[] AdminDomainPrefix = "NeoSA/Admin"u8.ToArray();
        private static readonly byte[] MsgDomainPrefix = "NeoSA/Msg"u8.ToArray();
        private static readonly byte[] GuardianDomainPrefix = "NeoSA/Guardian"u8.ToArray();

        private static byte[] BuildCallTail(int argCount, CallFlags flags, string method)
        {
            using ScriptBuilder sb = new();
            sb.EmitPush(argCount)
              .Emit(OpCode.PACK)
              .EmitPush((int)flags)
              .EmitPush(method)
              .EmitPush(ServiceHashBytes)
              .EmitSysCall(ApplicationEngine.System_Contract_Call);
            return sb.ToArray();
        }

        internal const uint BaselineMillisecondsPerBlock = 15000u;

        /// <summary>
        /// Scales a 15-second-baseline timelock block count to the active block interval
        /// while enforcing at least <paramref name="baseBlocks15s"/> blocks as a floor.
        /// </summary>
        internal static uint ComputeEffectiveTimelockBlocks(uint baseBlocks15s, uint millisecondsPerBlock)
        {
            uint effectiveMs = millisecondsPerBlock > 0 ? millisecondsPerBlock : BaselineMillisecondsPerBlock;
            ulong scaled = ((ulong)baseBlocks15s * BaselineMillisecondsPerBlock + effectiveMs - 1) / effectiveMs;
            return checked((uint)Math.Max(baseBlocks15s, scaled));
        }

        // Sample the interval once. Equal baselines share a calculation, not a policy parameter.
        internal static (uint Ready, uint End) ComputeTimelockWindow(
            uint height, uint delay, uint window, uint millisecondsPerBlock)
        {
            uint wait = ComputeEffectiveTimelockBlocks(delay, millisecondsPerBlock);
            uint ready = checked(height + wait);
            uint width = window == delay ? wait : ComputeEffectiveTimelockBlocks(window, millisecondsPerBlock);
            return (ready, checked(ready + width));
        }

        internal static void RequireNonZeroAccountId(UInt160 accountId)
        {
            if (accountId is null || accountId == UInt160.Zero)
                throw new ArgumentException($"{ErrorAccountIdInvalid} AccountId cannot be zero.", nameof(accountId));
        }

        internal static UInt160 GetAccountIdFromKeyHash(ReadOnlySpan<byte> keyHash)
        {
            if (keyHash.Length != KeyHashSize)
                throw new FormatException(ErrorKeyHashMalformed);
            UInt160 id = new(keyHash[..UInt160.Length]);
            RequireNonZeroAccountId(id);
            return id;
        }

        /// <summary>
        /// Deterministic 60-byte proxy VerificationScript:
        /// <c>0C 14 || accountId(20) || 12 C0 15 || 0C 06 "verify" || 0C 14 core20(20) || 41 62 7D 5B 52</c>.
        /// </summary>
        internal static byte[] CreateProxyScript(UInt160 accountId)
        {
            RequireNonZeroAccountId(accountId);
            byte[] script = new byte[AccountPushLength + ProxyTail.Length];
            WriteProxyScript(accountId, script);
            return script;
        }

        private static void WriteProxyScript(UInt160 accountId, Span<byte> destination)
        {
            AccountPushHeader.CopyTo(destination);
            accountId.GetSpan().CopyTo(destination[AccountPushHeader.Length..]);
            ProxyTail.CopyTo(destination[AccountPushLength..]);
        }

        internal static UInt160 GetAccountAddress(UInt160 accountId)
        {
            RequireNonZeroAccountId(accountId);
            Span<byte> script = stackalloc byte[AccountPushLength + ProxyTail.Length];
            WriteProxyScript(accountId, script);
            return script.ToScriptHash();
        }

        internal static bool IsProxyVerificationScript(ReadOnlySpan<byte> script, out UInt160 accountId)
        {
            accountId = UInt160.Zero;
            if (script.Length != AccountPushLength + ProxyTail.Length
                || !script[..AccountPushHeader.Length].SequenceEqual(AccountPushHeader)
                || !script[AccountPushLength..].SequenceEqual(ProxyTail))
                return false;
            accountId = new UInt160(script.Slice(AccountPushHeader.Length, UInt160.Length));
            return accountId != UInt160.Zero;
        }

        /// <summary>
        /// Builds the 70-byte bootstrap entry prefix:
        /// <c>P(accountId) || PUSH1(0x11) || PACK(0xC0) || PUSH15(0x1F) || P("bootstrapAccount") || P(core20) || SYSCALL(627d5b52)</c>.
        /// Arbitrary NeoVM calls may follow in the same transaction script.
        /// </summary>
        internal static byte[] BuildBootstrapPrefixScript(UInt160 accountId)
        {
            RequireNonZeroAccountId(accountId);
            byte[] script = new byte[AccountPushLength + BootstrapTail.Length];
            AccountPushHeader.CopyTo(script);
            accountId.GetSpan().CopyTo(script.AsSpan(AccountPushHeader.Length));
            BootstrapTail.CopyTo(script.AsSpan(AccountPushLength));
            return script;
        }

        internal static bool TryReadBootstrapPrefix(ReadOnlyMemory<byte> script, out UInt160 accountId)
        {
            accountId = UInt160.Zero;
            int prefixLen = AccountPushLength + BootstrapTail.Length;
            ReadOnlySpan<byte> span = script.Span;
            if (span.Length < prefixLen
                || !span[..AccountPushHeader.Length].SequenceEqual(AccountPushHeader)
                || !span.Slice(AccountPushLength, BootstrapTail.Length).SequenceEqual(BootstrapTail))
                return false;
            accountId = new UInt160(span.Slice(AccountPushHeader.Length, UInt160.Length));
            return accountId != UInt160.Zero;
        }

        internal static int DataPushSize(int length) =>
            length + (length <= byte.MaxValue ? 2 : length <= ushort.MaxValue ? 3 : 5);

        /// <summary>Reads one minimal canonical data push at the front of <paramref name="program"/>.</summary>
        internal static bool TryTakeMinimalPush(ref ReadOnlyMemory<byte> program, int maxBytes, out ReadOnlyMemory<byte> data)
        {
            data = default;
            ReadOnlySpan<byte> bytes = program.Span;
            if (bytes.IsEmpty) return false;
            int header = bytes[0] switch
            {
                PushData1 => 2,
                PushData2 => 3,
                PushData4 => 5,
                _ => 0,
            };
            if (header == 0 || bytes.Length < header) return false;
            int length = header switch
            {
                2 => bytes[1],
                3 => BinaryPrimitives.ReadUInt16LittleEndian(bytes[1..]),
                _ => BinaryPrimitives.ReadInt32LittleEndian(bytes[1..]),
            };
            if (length < 0 || length > maxBytes || length > bytes.Length - header || header + length != DataPushSize(length))
                return false;
            data = program.Slice(header, length);
            program = program[(header + length)..];
            return true;
        }

        /// <summary>Extracts the single minimal canonical push <c>P(proofBlob)</c> from an InvocationScript.</summary>
        internal static bool TryReadSingleDataPush(ReadOnlyMemory<byte> invocationScript, int maxBytes, out ReadOnlyMemory<byte> data)
        {
            ReadOnlyMemory<byte> cursor = invocationScript;
            if (!TryTakeMinimalPush(ref cursor, maxBytes, out data) || !cursor.IsEmpty)
            {
                data = default;
                return false;
            }
            return true;
        }

        private const byte PushInt8Code = 0x00;
        private const byte PushInt16Code = 0x01;

        /// <summary>
        /// Minimal byte length required to push <paramref name="schemeId"/> onto the NeoVM stack
        /// (<c>PUSH1..PUSH16</c> for <c>1..16</c>, <c>PUSHINT8</c> for <c>17..127</c>, <c>PUSHINT16</c> for <c>128..255</c>).
        /// </summary>
        internal static int GetMinimalSchemePushSize(byte schemeId)
        {
            if (schemeId == 0)
                throw new FormatException(CryptoLib.ErrorSchemeInvalid);
            if (schemeId <= 16) return 1;
            if (schemeId <= 127) return 2;
            return 3;
        }

        /// <summary>
        /// Reads one minimal canonical positive integer (<c>schemeId ∈ 1..255</c>) at the front of
        /// <paramref name="program"/>: <c>PUSH1..16</c> (<c>1..16</c>), <c>PUSHINT8</c> (<c>17..127</c>), or
        /// <c>PUSHINT16</c> (<c>128..255</c>). Rejects non-minimal, zero, negative, or out-of-range encodings.
        /// </summary>
        internal static bool TryTakeMinimalSchemeId(ref ReadOnlyMemory<byte> program, out byte schemeId)
        {
            schemeId = 0;
            ReadOnlySpan<byte> span = program.Span;
            if (span.IsEmpty)
                return false;
            byte pushOp = span[0];
            if (pushOp >= Push1 && pushOp <= Push16)
            {
                schemeId = (byte)(pushOp - Push0);
                program = program[1..];
                return true;
            }
            if (pushOp == PushInt8Code)
            {
                if (span.Length < 2)
                    return false;
                byte val = span[1];
                if (val < 17 || val > 127)
                    return false;
                schemeId = val;
                program = program[2..];
                return true;
            }
            if (pushOp == PushInt16Code)
            {
                if (span.Length < 3 || span[2] != 0x00)
                    return false;
                byte lo = span[1];
                if (lo < 128)
                    return false;
                schemeId = lo;
                program = program[3..];
                return true;
            }
            return false;
        }

        /// <summary>
        /// Decodes the exact 3-item Track A unified witness invocation:
        /// <c>MinimalPushInt(schemeId) || P(publicKey) || P(rawSignature)</c>, with zero trailing bytes.
        /// </summary>
        internal static bool TryReadNativeUnifiedInvocation(ReadOnlyMemory<byte> invocationScript, int maxBytes,
            out byte schemeId, out ReadOnlyMemory<byte> publicKey, out ReadOnlyMemory<byte> signature)
        {
            schemeId = 0;
            publicKey = default;
            signature = default;
            if (invocationScript.IsEmpty || invocationScript.Length > maxBytes)
                return false;
            ReadOnlyMemory<byte> cursor = invocationScript;
            if (!TryTakeMinimalSchemeId(ref cursor, out schemeId))
                return false;
            if (!TryTakeMinimalPush(ref cursor, maxBytes, out publicKey) || publicKey.IsEmpty)
                return false;
            if (!TryTakeMinimalPush(ref cursor, maxBytes, out signature) || signature.IsEmpty)
                return false;
            return cursor.IsEmpty;
        }

        // ==================================================================== Signing domains (5 total)

        private const byte Push2 = 0x12;
        private const byte Push5 = 0x15;
        private const byte Pack = 0xC0;

        /// <summary>
        /// Pre-<c>HF_Huyao</c> NeoVM opcode CPU units for the 60-byte <c>proxyScript</c> (excluding <c>System.Contract.Call</c>
        /// which is accounted in <see cref="ComputeProxyWitnessFee"/>):
        /// 3 * PUSHDATA1 + PUSH2 + PACK + PUSH5 + native PUSH0.
        /// </summary>
        internal static readonly long PreHuyaoProxyOpcodeCpuUnits =
            ApplicationEngine.OpCodePriceTable[PushData1] * 3L
            + ApplicationEngine.OpCodePriceTable[Push2]
            + ApplicationEngine.OpCodePriceTable[Pack]
            + ApplicationEngine.OpCodePriceTable[Push5]
            + ApplicationEngine.OpCodePriceTable[Push0];

        /// <summary>
        /// Exact Huyao+ opcode femto-price units for one <c>proxyScript</c> execution:
        /// PUSHDATA{1,2,4}*4 (4*1685) + (PUSH2+PUSH5+PUSH0) (3*2187) + PACK(2) (173*2+2649=2995) + RET (1085) = 17,381.
        /// Scaled by <c>1 / OpcodePriceMultiplier</c> (1/1000 CPU unit) alongside <c>System.Contract.Call</c> (32,768 CPU).
        /// </summary>
        internal const long HuyaoProxyOpcodeFemtoUnits = 17_381L;

        /// <summary>
        /// Exact Huyao+ opcode femto-price units for one 39-byte Track A unified witness execution with <c>schemeId ∈ 1..16</c>:
        /// PUSHn(schemeId) (2187) + PUSHDATA{1,2,4}(pk) (1685) + PUSHDATA{1,2}(sig) (1685) + PUSHDATA1(C32) (1685) + SYSCALL (0) = 7,242.
        /// </summary>
        internal const long HuyaoUnifiedOpcodeFemtoUnits = 7_242L;

        /// <summary>
        /// Exact Huyao+ opcode femto-price units for one 39-byte Track A unified witness with <c>PUSHINT8</c> (<c>schemeId ∈ 17..127</c>):
        /// PUSHINT8 (2798) + 3 * 1685 = 7,853.
        /// </summary>
        internal const long HuyaoUnifiedPushInt8FemtoUnits = 7853L;

        /// <summary>
        /// Exact Huyao+ opcode femto-price units for one 39-byte Track A unified witness with <c>PUSHINT16</c> (<c>schemeId ∈ 128..255</c>):
        /// PUSHINT16 (2845) + 3 * 1685 = 7,900.
        /// </summary>
        internal const long HuyaoUnifiedPushInt16FemtoUnits = 7900L;

        internal static long GetHuyaoUnifiedOpcodeFemtoUnits(byte schemeId)
            => schemeId <= 16 ? HuyaoUnifiedOpcodeFemtoUnits
                : schemeId <= 127 ? HuyaoUnifiedPushInt8FemtoUnits
                : HuyaoUnifiedPushInt16FemtoUnits;

        internal static long PushDataCpuUnits(int dataLength) =>
            ApplicationEngine.OpCodePriceTable[dataLength <= byte.MaxValue ? PushData1 : dataLength <= ushort.MaxValue ? PushData2 : PushData4];

        /// <summary>
        /// Computes exact NeoVM verification fee (in datoshi) for a 39-byte Track A unified witness,
        /// accounting for scheme <paramref name="signatureCpuUnits"/> and all 5 NeoVM opcodes.
        /// </summary>
        internal static long ComputeUnifiedWitnessFee(ProtocolSettings settings, IReadOnlyStore snapshot,
            uint parentHeight, int publicKeySize, int signatureSize, long signatureCpuUnits, byte schemeId = 1)
        {
            if (!settings.IsHardforkEnabled(Hardfork.HF_Huyao, parentHeight))
            {
                byte schemePushCode = schemeId <= 16 ? Push1 : schemeId <= 127 ? PushInt8Code : PushInt16Code;
                long preHuyaoOpcodes = ApplicationEngine.OpCodePriceTable[PushData1]
                    + ApplicationEngine.OpCodePriceTable[schemePushCode]
                    + PushDataCpuUnits(publicKeySize)
                    + PushDataCpuUnits(signatureSize)
                    + ApplicationEngine.OpCodePriceTable[0x41]; // SYSCALL
                return NativeContract.Policy.GetWitnessFee(settings, snapshot, parentHeight, checked(preHuyaoOpcodes + signatureCpuUnits));
            }

            long cpuScaled = checked(signatureCpuUnits * ApplicationEngine.OpcodePriceMultiplier + GetHuyaoUnifiedOpcodeFemtoUnits(schemeId));
            return ScaleFemtoCpuToDatoshi(settings, snapshot, parentHeight, cpuScaled);
        }

        /// <summary>
        /// Computes exact NeoVM verification fee (in datoshi) for a <c>proxyScript</c> witness,
        /// accounting for <c>System.Contract.Call</c> (32,768 CPU), <c>BaseCpuUnits</c> (32,768 CPU),
        /// all signature <paramref name="signatureCpuUnits"/>, and opcode fees (Huyao+ femtoGAS vs pre-Huyao table).
        /// </summary>
        internal static long ComputeProxyWitnessFee(ProtocolSettings settings, IReadOnlyStore snapshot,
            uint parentHeight, int proofLength, long signatureCpuUnits)
        {
            long fixedCpu = checked(ApplicationEngine.System_Contract_Call.FixedPrice + BaseCpuUnits + signatureCpuUnits);
            if (!settings.IsHardforkEnabled(Hardfork.HF_Huyao, parentHeight))
            {
                long totalCpu = checked(PushDataCpuUnits(proofLength) + PreHuyaoProxyOpcodeCpuUnits + fixedCpu);
                return NativeContract.Policy.GetWitnessFee(settings, snapshot, parentHeight, totalCpu);
            }

            long cpuScaled = checked(fixedCpu * ApplicationEngine.OpcodePriceMultiplier + HuyaoProxyOpcodeFemtoUnits);
            return ScaleFemtoCpuToDatoshi(settings, snapshot, parentHeight, cpuScaled);
        }

        private static long ScaleFemtoCpuToDatoshi(ProtocolSettings settings, IReadOnlyStore? snapshot,
            uint parentHeight, long cpuScaled)
        {
            if (!settings.IsHardforkEnabled(Hardfork.HF_Faun, parentHeight))
            {
                long factor = snapshot is not null
                    ? NativeContract.Policy.GetExecFeeFactor(settings, snapshot, parentHeight)
                    : PolicyContract.DefaultExecFeeFactor;
                BigInteger femto = new BigInteger(cpuScaled) * factor;
                return checked((long)((femto + ApplicationEngine.OpcodePriceMultiplier - 1) / ApplicationEngine.OpcodePriceMultiplier));
            }

            // HF_Faun enabled: Policy storage prefix 18 holds ExecPicoFeeFactor directly.
            BigInteger execPico = (BigInteger)PolicyContract.DefaultExecFeeFactor * ApplicationEngine.FeeFactor;
            if (snapshot is not null
                && snapshot.TryGet(StorageKey.Create(NativeContract.Policy.Id, 18), out StorageItem? item)
                && item is not null)
            {
                execPico = (BigInteger)item;
            }
            BigInteger totalFemto = new BigInteger(cpuScaled) * execPico;
            BigInteger denom = ApplicationEngine.FeeFactor * ApplicationEngine.OpcodePriceMultiplier;
            return checked((long)((totalFemto + denom - 1) / denom));
        }

        /// <summary>Dnative (37 B preimage): <c>SHA256(LE32(networkMagic) || raw32(tx.Hash) || U8(schemeId))</c>.</summary>
        internal static byte[] ComputeNativeDigest(uint network, ReadOnlySpan<byte> rawTxHash, byte schemeId)
        {
            if (rawTxHash.Length != UInt256.Length)
                throw new FormatException("Transaction hash must be 32 bytes.");
            Span<byte> preimage = stackalloc byte[37];
            BinaryPrimitives.WriteUInt32LittleEndian(preimage[..4], network);
            rawTxHash.CopyTo(preimage.Slice(4, 32));
            preimage[36] = schemeId;
            return SHA256.HashData(preimage);
        }

        /// <summary>
        /// DsaTx (101 B preimage):
        /// <c>SHA256("NeoSA/Tx" || 0x01 || LE32(network) || core20 || accountId20 || BE64(epoch) || BE64(rosterGen) || raw32(tx.Hash))</c>.
        /// </summary>
        internal static byte[] ComputeTxDigest(uint network, UInt160 coreHash, UInt160 accountId,
            ulong epoch, ulong rosterGen, ReadOnlySpan<byte> rawTxHash)
        {
            if (rawTxHash.Length != UInt256.Length)
                throw new FormatException("Transaction hash must be 32 bytes.");
            Span<byte> preimage = stackalloc byte[101];
            int o = 0;
            TxDomainPrefix.CopyTo(preimage[o..]); o += TxDomainPrefix.Length; // 8
            preimage[o++] = ProtocolVersion;                                 // 1
            BinaryPrimitives.WriteUInt32LittleEndian(preimage[o..], network); o += 4;
            coreHash.GetSpan().CopyTo(preimage[o..]); o += 20;
            accountId.GetSpan().CopyTo(preimage[o..]); o += 20;
            BinaryPrimitives.WriteUInt64BigEndian(preimage[o..], epoch); o += 8;
            BinaryPrimitives.WriteUInt64BigEndian(preimage[o..], rosterGen); o += 8;
            rawTxHash.CopyTo(preimage[o..]);
            return SHA256.HashData(preimage);
        }

        /// <summary>
        /// Shared domain-separated action digest:
        /// <c>SHA256(prefix || 0x01 || LE32(network) || core20 || accountId20 || BE64(counterA) || BE64(counterB) || U8(actionTag) || payloadHash32)</c>.
        /// Produces DsaAdmin (105 B preimage) and DsaGuardian (108 B preimage).
        /// </summary>
        private static byte[] ComputeScopedActionDigest(ReadOnlySpan<byte> domainPrefix, uint network, UInt160 coreHash,
            UInt160 accountId, ulong counterA, ulong counterB, byte actionTag, ReadOnlySpan<byte> payloadHash32)
        {
            if (payloadHash32.Length != 32)
                throw new FormatException("Action payload hash must be 32 bytes.");
            Span<byte> preimage = stackalloc byte[domainPrefix.Length + 94];
            int o = 0;
            domainPrefix.CopyTo(preimage[o..]); o += domainPrefix.Length;
            preimage[o++] = ProtocolVersion;
            BinaryPrimitives.WriteUInt32LittleEndian(preimage[o..], network); o += 4;
            coreHash.GetSpan().CopyTo(preimage[o..]); o += 20;
            accountId.GetSpan().CopyTo(preimage[o..]); o += 20;
            BinaryPrimitives.WriteUInt64BigEndian(preimage[o..], counterA); o += 8;
            BinaryPrimitives.WriteUInt64BigEndian(preimage[o..], counterB); o += 8;
            preimage[o++] = actionTag;
            payloadHash32.CopyTo(preimage[o..]);
            return SHA256.HashData(preimage);
        }

        internal static byte[] ComputeAdminDigest(uint network, UInt160 coreHash, UInt160 accountId,
            ulong epoch, ulong rosterGen, byte actionTag, ReadOnlySpan<byte> payloadHash32)
            => ComputeScopedActionDigest(AdminDomainPrefix, network, coreHash, accountId, epoch, rosterGen, actionTag, payloadHash32);

        internal static byte[] ComputeGuardianDigest(uint network, UInt160 coreHash, UInt160 accountId,
            ulong epoch, ulong guardianGen, byte actionTag, ReadOnlySpan<byte> payloadHash32)
            => ComputeScopedActionDigest(GuardianDomainPrefix, network, coreHash, accountId, epoch, guardianGen, actionTag, payloadHash32);

        private static byte[] ComputeSchemeKeyExpiryPayloadHash(byte schemeId, ReadOnlySpan<byte> keyHash, uint expiryBlock)
        {
            if (keyHash.Length != KeyHashSize) throw new FormatException(ErrorKeyHashMalformed);
            Span<byte> preimage = stackalloc byte[1 + KeyHashSize + sizeof(uint)];
            preimage[0] = schemeId;
            keyHash.CopyTo(preimage.Slice(1, KeyHashSize));
            BinaryPrimitives.WriteUInt32LittleEndian(preimage[(1 + KeyHashSize)..], expiryBlock);
            return SHA256.HashData(preimage);
        }

        internal static byte[] ComputeRotatePayloadHash(byte newSchemeId, ReadOnlySpan<byte> newKeyHash, uint expiryBlock)
            => ComputeSchemeKeyExpiryPayloadHash(newSchemeId, newKeyHash, expiryBlock);

        internal static byte[] ComputeInitiateRecoveryPayloadHash(byte newSchemeId, ReadOnlySpan<byte> newKeyHash, uint expiryBlock)
            => ComputeSchemeKeyExpiryPayloadHash(newSchemeId, newKeyHash, expiryBlock);

        // O(N) with a bounded 334-byte workspace. Generation zero still occupies eight bytes.
        private static byte[] ComputeRosterPayloadHash(uint expiryBlock, byte m, byte[][] members, ulong? guardianGen)
        {
            if (members.Length > (guardianGen.HasValue ? GuardianRosterMax : ThresholdRosterMax))
                throw new FormatException(guardianGen.HasValue ? ErrorGuardianInvalid : ErrorThresholdInvalid);
            int header = sizeof(uint) + (guardianGen.HasValue ? sizeof(ulong) : 0) + 2;
            Span<byte> preimage = stackalloc byte[header + members.Length * KeyHashSize];
            BinaryPrimitives.WriteUInt32LittleEndian(preimage, expiryBlock);
            if (guardianGen is ulong generation)
                BinaryPrimitives.WriteUInt64BigEndian(preimage[sizeof(uint)..], generation);
            preimage[header - 2] = m;
            preimage[header - 1] = (byte)members.Length;
            Span<byte> remaining = preimage[header..];
            foreach (byte[] member in members)
            {
                if (member.Length != KeyHashSize) throw new FormatException(ErrorKeyHashMalformed);
                member.AsSpan().CopyTo(remaining);
                remaining = remaining[KeyHashSize..];
            }
            return SHA256.HashData(preimage);
        }

        internal static byte[] ComputeProposeThresholdPayloadHash(uint expiryBlock, byte m, byte[][] members)
            => ComputeRosterPayloadHash(expiryBlock, m, members, null);

        internal static byte[] ComputeSetGuardiansPayloadHash(uint expiryBlock, ulong guardianGen, byte m, byte[][] guardians)
            => ComputeRosterPayloadHash(expiryBlock, m, guardians, guardianGen);

        /// <summary>
        /// DsaMsg (134 B preimage):
        /// <c>SHA256("NeoSA/Msg" || 0x01 || LE32(network) || core20 || accountId20 || BE64(epoch) || BE64(rosterGen) || SHA256(appDomain) || payloadHash32)</c>.
        /// </summary>
        internal static byte[] ComputeMessageDigest(uint network, UInt160 coreHash, UInt160 accountId,
            ulong epoch, ulong rosterGen, ReadOnlySpan<byte> appDomain, ReadOnlySpan<byte> payloadHash32)
        {
            if (appDomain.IsEmpty || appDomain.Length > AppDomainMaxBytes)
                throw new FormatException("Message appDomain must be 1..256 bytes.");
            if (payloadHash32.Length != KeyHashSize)
                throw new FormatException("Message payload hash must be 32 bytes.");
            Span<byte> preimage = stackalloc byte[134];
            int o = 0;
            MsgDomainPrefix.CopyTo(preimage[o..]); o += MsgDomainPrefix.Length; // 9
            preimage[o++] = ProtocolVersion;                                   // 1
            BinaryPrimitives.WriteUInt32LittleEndian(preimage[o..], network); o += 4;
            coreHash.GetSpan().CopyTo(preimage[o..]); o += 20;
            accountId.GetSpan().CopyTo(preimage[o..]); o += 20;
            BinaryPrimitives.WriteUInt64BigEndian(preimage[o..], epoch); o += 8;
            BinaryPrimitives.WriteUInt64BigEndian(preimage[o..], rosterGen); o += 8;
            SHA256.HashData(appDomain, preimage.Slice(o, 32)); o += 32;
            payloadHash32.CopyTo(preimage[o..]);
            return SHA256.HashData(preimage);
        }

        internal static byte[] ComputeGrantSessionPayloadHash(ReadOnlySpan<byte> sessionKeyHash,
            byte scopeMode, UInt160 allowedContract, uint validUntilBlock, ulong maxFeePerTx, uint expiryBlock, ulong sessionEpoch)
        {
            if (sessionKeyHash.Length != KeyHashSize) throw new FormatException(ErrorKeyHashMalformed);
            Span<byte> preimage = stackalloc byte[KeyHashSize + 1 + UInt160.Length + sizeof(uint) + sizeof(ulong) + sizeof(uint) + sizeof(ulong)];
            int o = 0;
            sessionKeyHash.CopyTo(preimage[o..]); o += KeyHashSize;
            preimage[o++] = scopeMode;
            allowedContract.GetSpan().CopyTo(preimage[o..]); o += UInt160.Length;
            BinaryPrimitives.WriteUInt32LittleEndian(preimage[o..], validUntilBlock); o += sizeof(uint);
            BinaryPrimitives.WriteUInt64LittleEndian(preimage[o..], maxFeePerTx); o += sizeof(ulong);
            BinaryPrimitives.WriteUInt32LittleEndian(preimage[o..], expiryBlock); o += sizeof(uint);
            BinaryPrimitives.WriteUInt64BigEndian(preimage[o..], sessionEpoch);
            return SHA256.HashData(preimage);
        }

        internal static byte[] ComputeRevokeSessionPayloadHash(ReadOnlySpan<byte> sessionKeyHash, uint expiryBlock)
        {
            if (sessionKeyHash.Length != KeyHashSize) throw new FormatException(ErrorKeyHashMalformed);
            Span<byte> preimage = stackalloc byte[KeyHashSize + sizeof(uint)];
            sessionKeyHash.CopyTo(preimage[..KeyHashSize]);
            BinaryPrimitives.WriteUInt32LittleEndian(preimage[KeyHashSize..], expiryBlock);
            return SHA256.HashData(preimage);
        }

        internal static byte[] ComputeRevokeAllSessionsPayloadHash(uint expiryBlock, ulong sessionEpoch)
        {
            Span<byte> preimage = stackalloc byte[sizeof(uint) + sizeof(ulong)];
            BinaryPrimitives.WriteUInt32LittleEndian(preimage[..sizeof(uint)], expiryBlock);
            BinaryPrimitives.WriteUInt64BigEndian(preimage[sizeof(uint)..], sessionEpoch);
            return SHA256.HashData(preimage);
        }

        // ==================================================================== proofBlob decoders

        internal static bool TryParseSingleProof(ReadOnlySpan<byte> proof, int expectedSigSize, out ReadOnlySpan<byte> rawSig)
        {
            rawSig = default;
            if (proof.Length != 1 + expectedSigSize || proof[0] != ProofTagSingle)
                return false;
            rawSig = proof[1..];
            return true;
        }

        internal static bool TryParseBootstrapProof(ReadOnlySpan<byte> proof,
            out byte schemeId, out ReadOnlySpan<byte> publicKey, out ReadOnlySpan<byte> rawSig)
        {
            schemeId = 0;
            publicKey = default;
            rawSig = default;
            if (proof.Length < 2 || proof[0] != ProofTagBootstrap)
                return false;
            schemeId = proof[1];
            if (!CryptoLib.TryGetScheme(schemeId, out CryptoLib.SignatureSchemeInfo info)
                || info.PublicKeySize is not { } pkLen || info.SignatureSize is not { } sigLen)
                return false;
            if (proof.Length != 2 + pkLen + sigLen)
                return false;
            publicKey = proof.Slice(2, pkLen);
            rawSig = proof.Slice(2 + pkLen, sigLen);
            return true;
        }

        internal readonly record struct RegisteredSignature(byte SchemeId, ReadOnlyMemory<byte> PublicKey,
            ReadOnlyMemory<byte> Signature, long CpuUnits);

        [System.Runtime.CompilerServices.InlineArray(ThresholdRosterMax)]
        internal struct SignatureBuffer
        {
            private RegisteredSignature _first;
        }

        private static bool MatchesQuorum(ushort mask, int m, int n) =>
            (mask >> n) == 0 && BitOperations.PopCount(mask) == m;

        private static bool TryReadRegisteredSignature(IReadOnlyStore snapshot, ReadOnlySpan<byte> keyHash,
            ReadOnlyMemory<byte> remaining, Func<byte, SignatureSchemeStatus> statusLookup,
            out RegisteredSignature entry)
        {
            entry = default;
            if (!SmartAccount.TryResolveRegisteredKey(snapshot, keyHash, out byte schemeId, out var publicKey)
                || statusLookup(schemeId) is not (SignatureSchemeStatus.Active or SignatureSchemeStatus.Retiring)
                || !CryptoLib.TryGetScheme(schemeId, out var info)
                || info.SignatureSize is not { } size || info.VerificationCpuUnits is not { } cpu
                || remaining.Length < size)
                return false;
            entry = new RegisteredSignature(schemeId, publicKey, remaining[..size], cpu);
            return true;
        }

        /// <summary>Parse in ascending bit order. An empty destination requests only the selected signers' cost.</summary>
        internal static bool TryParseThresholdProof(IReadOnlyStore snapshot, ReadOnlyMemory<byte> proof, int expectedM,
            IReadOnlyList<byte[]> committedRoster, Func<byte, SignatureSchemeStatus> statusLookup,
            Span<RegisteredSignature> entries, out long signerCpuSum)
        {
            signerCpuSum = 0;
            int n = committedRoster.Count;
            if (expectedM < 1 || n < expectedM || n > ThresholdRosterMax
                || (!entries.IsEmpty && entries.Length < expectedM)
                || proof.Length < 3 || proof.Span[0] != ProofTagThreshold)
                return false;
            ushort mask = BinaryPrimitives.ReadUInt16LittleEndian(proof.Span[1..]);
            if (!MatchesQuorum(mask, expectedM, n)) return false;

            var remaining = proof[3..];
            long cpu = 0;
            int pos = 0;
            for (int i = 0; i < n; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                if (!TryReadRegisteredSignature(snapshot, committedRoster[i], remaining, statusLookup, out var entry))
                    return false;
                remaining = remaining[entry.Signature.Length..];
                if (!entries.IsEmpty) entries[pos++] = entry;
                cpu = checked(cpu + entry.CpuUnits);
            }
            if (!remaining.IsEmpty) return false;
            signerCpuSum = cpu;
            return true;
        }

        internal static bool TryParseSessionProof(IReadOnlyStore snapshot, ReadOnlyMemory<byte> proof,
            Func<byte, SignatureSchemeStatus> statusLookup, out ReadOnlyMemory<byte> sessionKeyHash, out RegisteredSignature entry)
        {
            sessionKeyHash = default;
            entry = default;
            if (proof.Length <= 1 + KeyHashSize || proof.Span[0] != ProofTagSession) return false;
            var keyHash = proof.Slice(1, KeyHashSize);
            var signature = proof[(1 + KeyHashSize)..];
            if (!TryReadRegisteredSignature(snapshot, keyHash.Span, signature, statusLookup, out var parsed)
                || signature.Length != parsed.Signature.Length)
                return false;
            sessionKeyHash = keyHash;
            entry = parsed;
            return true;
        }

        // Appended below BuildCallTail (line 152..162) to preserve scripts/native_purity.py anchor offsets.
        internal const uint RecoveryWindowBlocks = 40320u;
        internal const byte ProofTagBootstrapThreshold = 0x04;
        internal const byte ThresholdGenesisDomainByte = 0x02;

        internal static UInt160 ComputeThresholdGenesisAccountId(byte thresholdM, IReadOnlyList<byte[]> sortedKeyHashes, out byte[] genesisHash32)
        {
            if (thresholdM < 1 || sortedKeyHashes.Count < thresholdM || sortedKeyHashes.Count > ThresholdRosterMax)
                throw new FormatException(ErrorThresholdInvalid);
            Span<byte> preimage = stackalloc byte[3 + sortedKeyHashes.Count * KeyHashSize];
            preimage[0] = ThresholdGenesisDomainByte;
            preimage[1] = thresholdM;
            preimage[2] = (byte)sortedKeyHashes.Count;
            byte[]? prev = null;
            int offset = 3;
            for (int i = 0; i < sortedKeyHashes.Count; i++)
            {
                byte[] kh = sortedKeyHashes[i];
                if (kh.Length != KeyHashSize)
                    throw new FormatException(ErrorKeyHashMalformed);
                if (prev is not null && prev.AsSpan().SequenceCompareTo(kh) >= 0)
                    throw new FormatException(ErrorThresholdInvalid);
                prev = kh;
                kh.AsSpan().CopyTo(preimage[offset..]);
                offset += KeyHashSize;
            }
            genesisHash32 = SHA256.HashData(preimage);
            UInt160 id = new(genesisHash32.AsSpan(0, UInt160.Length));
            RequireNonZeroAccountId(id);
            return id;
        }

        internal static bool TryGetThresholdCost(byte thresholdM, ReadOnlySpan<int> memberSigSizes,
            ReadOnlySpan<long> memberCpus, out int maxProofLen, out long sigCpuSum)
        {
            maxProofLen = 0;
            sigCpuSum = 0;
            int n = memberSigSizes.Length;
            if (thresholdM < 1 || n < thresholdM || n > ThresholdRosterMax || memberCpus.Length != n)
                return false;
            // Keep the original index order for callers. The two worst-case subsets can differ.
            Span<int> sizes = stackalloc int[n];
            Span<long> cpus = stackalloc long[n];
            memberSigSizes.CopyTo(sizes);
            memberCpus.CopyTo(cpus);
            sizes.Sort();
            cpus.Sort();
            maxProofLen = 3; // Proof tag and LE16 signer mask.
            for (int i = n - thresholdM; i < n; i++)
            {
                maxProofLen += sizes[i];
                sigCpuSum = checked(sigCpuSum + cpus[i]);
            }
            return true;
        }

        internal static bool IsThresholdRosterExpressible(ProtocolSettings settings, IReadOnlyStore snapshot, uint height,
            byte thresholdM, ReadOnlySpan<int> memberSigSizes, ReadOnlySpan<long> memberCpus) =>
            TryGetThresholdCost(thresholdM, memberSigSizes, memberCpus, out int size, out long cpu)
            && DataPushSize(size) <= WitnessInvocationMaxBytes
            && ComputeProxyWitnessFee(settings, snapshot, height, size, cpu) <= Helper.MaxVerificationGas;

        internal static bool IsGenesisRosterExpressible(ProtocolSettings settings, IReadOnlyStore snapshot, uint height,
            byte thresholdM, ReadOnlySpan<BootstrapThresholdMember> members)
        {
            if (members.Length > ThresholdRosterMax) return false;
            Span<int> sizes = stackalloc int[members.Length];
            Span<long> cpus = stackalloc long[members.Length];
            for (int i = 0; i < members.Length; i++)
            {
                sizes[i] = members[i].SignatureSize;
                cpus[i] = members[i].CpuUnits;
            }
            return IsThresholdRosterExpressible(settings, snapshot, height, thresholdM, sizes, cpus);
        }

        internal readonly record struct BootstrapThresholdMember(
            byte SchemeId, byte[] KeyHash, ReadOnlyMemory<byte> PublicKey, bool IsSigner,
            ReadOnlyMemory<byte> Signature, long CpuUnits, int SignatureSize);

        internal static bool TryParseBootstrapThresholdProof(ReadOnlyMemory<byte> proof, Func<byte, SignatureSchemeStatus> statusLookup,
            out byte thresholdM, out byte[][] sortedKeyHashes, out BootstrapThresholdMember[] members, out long signerCpuSum)
        {
            thresholdM = 0;
            sortedKeyHashes = [];
            members = [];
            signerCpuSum = 0;
            ReadOnlySpan<byte> span = proof.Span;
            if (span.Length < 5 || span[0] != ProofTagBootstrapThreshold)
                return false;
            byte m = span[1];
            byte n = span[2];
            if (m < 1 || n < m || n > ThresholdRosterMax)
                return false;

            int offset = 3;
            var parsed = new BootstrapThresholdMember[n];
            var keyHashes = new byte[n][];
            for (int i = 0; i < n; i++)
            {
                if (offset >= span.Length) return false;
                byte sid = span[offset++];
                if (statusLookup(sid) != SignatureSchemeStatus.Active)
                    return false;
                if (!CryptoLib.TryGetScheme(sid, out CryptoLib.SignatureSchemeInfo info)
                    || info.PublicKeySize is not { } pkLen || info.SignatureSize is not { } sigLen || info.VerificationCpuUnits is not { } cpu)
                    return false;
                if (offset + pkLen > span.Length)
                    return false;
                ReadOnlyMemory<byte> pkMem = proof.Slice(offset, pkLen);
                offset += pkLen;
                byte[] kh = CryptoLib.ComputeKeyHash(sid, pkMem.Span);
                if (i > 0 && keyHashes[i - 1].AsSpan().SequenceCompareTo(kh) >= 0)
                    return false;
                parsed[i] = new BootstrapThresholdMember(sid, kh, pkMem, false, default, cpu, sigLen);
                keyHashes[i] = kh;
            }

            if (offset + 2 > span.Length)
                return false;
            ushort mask = BinaryPrimitives.ReadUInt16LittleEndian(span.Slice(offset, 2));
            offset += 2;
            if (!MatchesQuorum(mask, m, n)) return false;

            long cpuSum = 0;
            for (int i = 0; i < n; i++)
            {
                if ((mask & (1 << i)) == 0) continue;
                ref var member = ref parsed[i];
                if (member.SignatureSize > proof.Length - offset) return false;
                member = member with { IsSigner = true, Signature = proof.Slice(offset, member.SignatureSize) };
                offset += member.SignatureSize;
                cpuSum = checked(cpuSum + member.CpuUnits);
            }
            if (offset != span.Length)
                return false;
            thresholdM = m;
            sortedKeyHashes = keyHashes;
            members = parsed;
            signerCpuSum = cpuSum;
            return true;
        }
    }
}
