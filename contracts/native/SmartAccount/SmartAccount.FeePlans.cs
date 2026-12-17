// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using Array = Neo.VM.Types.Array;

namespace Neo.SmartContract.Native;

public sealed partial class SmartAccount
{
    private const byte PrefixFeePlan = 0x5C;
    private const byte PrefixFeeUsage = 0x5D;
    private const int FeePlanHeaderSize = 60;
    private const string InvalidPlan = "SA_FEE_PLAN_INVALID";

    internal sealed record class FeePlan(byte[] Id, byte[] Terms, ulong Epoch, ulong RosterGen,
        long RemainingFee, uint RemainingCount)
    {
        internal uint Start => BinaryPrimitives.ReadUInt32LittleEndian(Terms.AsSpan(1));
        internal uint End => BinaryPrimitives.ReadUInt32LittleEndian(Terms.AsSpan(5));
        internal long Cap => BinaryPrimitives.ReadInt64LittleEndian(Terms.AsSpan(9));
        internal bool IsApplication => (Terms[0] & ModeMask) == ApplicationMode;
        internal uint PerUser => IsApplication ? BinaryPrimitives.ReadUInt32LittleEndian(Terms.AsSpan(55)) : 1;

        internal byte[] Encode()
        {
            byte[] data = new byte[FeePlanHeaderSize + Terms.Length];
            Id.CopyTo(data, 0);
            BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(32), Epoch);
            BinaryPrimitives.WriteUInt64BigEndian(data.AsSpan(40), RosterGen);
            BinaryPrimitives.WriteInt64LittleEndian(data.AsSpan(48), RemainingFee);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(56), RemainingCount);
            Terms.CopyTo(data, FeePlanHeaderSize);
            return data;
        }
    }

    internal static byte[] ComputeFeePlanId(uint network, UInt160 sponsorId, ulong epoch, ulong rosterGen, UInt256 adminTxHash)
    {
        Span<byte> input = stackalloc byte[106];
        "NeoSA/FeePlan\x01"u8.CopyTo(input);
        BinaryPrimitives.WriteUInt32LittleEndian(input[14..], network);
        NativeContract.SmartAccount.Hash.GetSpan().CopyTo(input[18..]);
        sponsorId.GetSpan().CopyTo(input[38..]);
        BinaryPrimitives.WriteUInt64BigEndian(input[58..], epoch);
        BinaryPrimitives.WriteUInt64BigEndian(input[66..], rosterGen);
        adminTxHash.GetSpan().CopyTo(input[74..]);
        return SHA256.HashData(input);
    }

    // Keep malformed fee data distinct from storage failures and other record codecs.
    internal sealed class TruncatedFeeRecordException() : FormatException(InvalidPlan) { }
    internal sealed class InvalidFeeRecordException() : InvalidOperationException(InvalidPlan) { }

    private static void RequireFeeRecord(bool valid)
    {
        if (!valid) throw new InvalidFeeRecordException();
    }

    private static (long Budget, uint Count) ValidateFeeTerms(ReadOnlySpan<byte> terms)
    {
        RequireFeeRecord(terms.Length >= 29);
        long budget = BinaryPrimitives.ReadInt64LittleEndian(terms[17..]);
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(terms[25..]);
        RequireFeeRecord(BinaryPrimitives.ReadUInt32LittleEndian(terms[1..]) <= BinaryPrimitives.ReadUInt32LittleEndian(terms[5..])
            && BinaryPrimitives.ReadInt64LittleEndian(terms[9..]) > 0 && budget > 0 && count > 0);
        ValidateFeeScope(terms, count);
        return (budget, count);
    }

    private static StorageKey FeePlanKey(UInt160 sponsorId) =>
        StorageKey.Create(NativeContract.SmartAccount.Id, PrefixFeePlan, sponsorId);

    private static StorageKey FeeUsageKey(UInt160 sponsorId, UInt160 accountId)
    {
        Span<byte> pair = stackalloc byte[2 * UInt160.Length];
        sponsorId.GetSpan().CopyTo(pair);
        accountId.GetSpan().CopyTo(pair[UInt160.Length..]);
        return StorageKey.Create(NativeContract.SmartAccount.Id, PrefixFeeUsage, pair);
    }

    internal static FeePlan? ReadFeePlan(DataCache snapshot, UInt160 sponsorId, uint height)
    {
        SmartAccountProtocol.RequireNonZeroAccountId(sponsorId);
        if (!TryRead(snapshot, FeePlanKey(sponsorId), out var bytes)) return null;
        var raw = bytes.Span;
        if (raw.Length < FeePlanHeaderSize) throw new TruncatedFeeRecordException();
        var terms = raw[FeePlanHeaderSize..];
        var (budget, count) = ValidateFeeTerms(terms);
        if (height > BinaryPrimitives.ReadUInt32LittleEndian(terms[5..])) return null;
        var key = StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixAccountControl, sponsorId);
        if (!TryRead(snapshot, key, out var record)) return null;
        var owner = SmartAccountRecordCodec.ReadControlFields(record.Span);
        if (BinaryPrimitives.ReadUInt64BigEndian(raw[32..]) != owner.AuthorityEpoch ||
            BinaryPrimitives.ReadUInt64BigEndian(raw[40..]) != owner.RosterGen) return null;
        long remaining = BinaryPrimitives.ReadInt64LittleEndian(raw[48..]);
        uint available = BinaryPrimitives.ReadUInt32LittleEndian(raw[56..]);
        RequireFeeRecord(remaining >= 0 && remaining <= budget && available <= count);
        return new FeePlan(raw[..32].ToArray(), terms.ToArray(), owner.AuthorityEpoch, owner.RosterGen, remaining, available);
    }

    // Callers resolve the active ID first. A replacement ignores the previous plan's markers.
    private static uint FeeUses(DataCache snapshot, UInt160 sponsorId, byte[] planId, UInt160 accountId)
    {
        if (planId is not { Length: UInt256.Length } || !TryRead(snapshot, FeeUsageKey(sponsorId, accountId), out var mark))
            return 0;
        RequireFeeRecord(mark.Length is 32 or 36);
        if (!mark.Span[..32].SequenceEqual(planId)) return 0;
        if (mark.Length == 32) return 1;
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(mark.Span[32..]);
        RequireFeeRecord(count != 0);
        return count;
    }

    internal static bool IsFeePlanUsed(DataCache snapshot, UInt160 sponsorId, byte[] planId, UInt160 accountId) =>
        FeeUses(snapshot, sponsorId, planId, accountId) != 0;

    internal static void DebitFeePlan(DataCache snapshot, UInt160 sponsorId, byte[] planId, UInt160 accountId,
        long fee, uint height)
    {
        SmartAccountProtocol.RequireNonZeroAccountId(accountId);
        FeePlan plan = ReadFeePlan(snapshot, sponsorId, height) ?? throw new InvalidOperationException(InvalidPlan);
        uint uses = FeeUses(snapshot, sponsorId, planId, accountId);
        Require(plan.Id.AsSpan().SequenceEqual(planId) && height >= plan.Start && fee > 0 && fee <= plan.Cap
            && fee <= plan.RemainingFee && plan.RemainingCount > 0 && uses < plan.PerUser
            && accountId != (plan.IsApplication ? SmartAccountProtocol.GetAccountAddress(sponsorId) : sponsorId), InvalidPlan);
        byte[] mark = plan.Id;
        if (plan.IsApplication)
        {
            mark = new byte[36];
            plan.Id.CopyTo(mark, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(mark.AsSpan(32), uses + 1);
        }
        var charged = plan with { RemainingFee = plan.RemainingFee - fee, RemainingCount = plan.RemainingCount - 1 };
        snapshot.GetAndChange(FeePlanKey(sponsorId))!.Value = charged.Encode();
        snapshot.GetAndChange(FeeUsageKey(sponsorId, accountId), () => new StorageItem())!.Value = mark;
    }

    private (AccountControlRecord Owner, Transaction Tx) RequireFeeManager(ApplicationEngine engine,
        UInt160 sponsorId, byte[] expectedId, byte[]? terms)
    {
        RequireFeeService(engine);
        AccountControlRecord owner = RequireManagedAccount(engine, sponsorId);
        uint height = CurrentHeight(engine);
        if (engine.ScriptContainer is not Transaction { Version: 0, Attributes.Length: 0 } tx)
            throw new InvalidOperationException(SmartAccountProtocol.ErrorUnauthorized);
        int slot = FindProxySignerSlot(tx, SmartAccountProtocol.GetAccountAddress(sponsorId), sponsorId);
        Require(slot >= 0 && tx.Signers[slot].Scopes == WitnessScope.CalledByEntry, SmartAccountProtocol.ErrorUnauthorized);
        FeePlan? current = ReadFeePlan(engine.SnapshotCache, sponsorId, height);
        Require(current is null ? terms is not null && expectedId is { Length: 0 } :
            current.Id.AsSpan().SequenceEqual(expectedId), InvalidPlan);
        var script = tx.Script;
        Require((terms is null || TakeFeeArgument(ref script, terms))
            && TakeFeeArgument(ref script, expectedId) && TakeFeeArgument(ref script, sponsorId.GetSpan())
            && TryReadFeeCall(script, terms is null ? (byte)2 : (byte)3,
                terms is null ? "revokeFeePlan"u8 : "setFeePlan"u8, out var target)
            && target == Hash, SmartAccountProtocol.ErrorUnauthorized);
        // The single-call transaction commits all arguments. Reuse live owner authorization only.
        RequireAuthorizeAdmin(engine, sponsorId, owner, [], []);
        return (owner, tx);
    }

    [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
    private byte[] SetFeePlan(ApplicationEngine engine, UInt160 sponsorId, byte[] expectedId, byte[] terms)
    {
        var (budget, count) = ValidateFeeTerms(terms);
        Require(BinaryPrimitives.ReadUInt32LittleEndian(terms.AsSpan(5)) > CurrentHeight(engine), InvalidPlan);
        var (owner, tx) = RequireFeeManager(engine, sponsorId, expectedId, terms);
        if ((terms[0] & ModeMask) == ApplicationMode)
            Require(MatchesDeployment(engine.SnapshotCache, terms), InvalidPlan);
        byte[] id = ComputeFeePlanId(engine.ProtocolSettings.Network, sponsorId, owner.AuthorityEpoch, owner.RosterGen, tx.Hash);
        var plan = new FeePlan(id, terms, owner.AuthorityEpoch, owner.RosterGen, budget, count);
        Write(engine, FeePlanKey(sponsorId), plan.Encode());
        return id;
    }

    [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.All)]
    private void RevokeFeePlan(ApplicationEngine engine, UInt160 sponsorId, byte[] expectedId)
    {
        RequireFeeManager(engine, sponsorId, expectedId, null);
        Delete(engine, FeePlanKey(sponsorId));
    }

    private static void RequireFeeService(ApplicationEngine engine) =>
        Require(FeeServiceReady(engine.ProtocolSettings, engine.SnapshotCache, CurrentHeight(engine)),
            SmartAccountProtocol.ErrorProtocolVersion);

    [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]
    private static Array GetFeePlan(ApplicationEngine engine, UInt160 sponsorId)
    {
        RequireFeeService(engine);
        var plan = ReadFeePlan(engine.SnapshotCache, sponsorId, CurrentHeight(engine));
        return plan is null ? new Array() : new Array([plan.Id, plan.Terms, (BigInteger)plan.Epoch,
            (BigInteger)plan.RosterGen, (BigInteger)plan.RemainingFee, (BigInteger)plan.RemainingCount]);
    }

    [ContractMethod(Hardfork.HF_Iara, CpuFee = BaseCpuFee, RequiredCallFlags = CallFlags.ReadStates)]
    private static bool HasUsedFeePlan(ApplicationEngine engine, UInt160 sponsorId, byte[] planId, UInt160 accountId)
    {
        RequireFeeService(engine);
        SmartAccountProtocol.RequireNonZeroAccountId(accountId);
        return ReadFeePlan(engine.SnapshotCache, sponsorId, CurrentHeight(engine)) is { } plan
            && plan.Id.AsSpan().SequenceEqual(planId) && IsFeePlanUsed(engine.SnapshotCache, sponsorId, planId, accountId);
    }
}
