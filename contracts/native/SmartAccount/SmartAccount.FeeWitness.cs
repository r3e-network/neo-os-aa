// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

#if SMARTACCOUNT_PAYMASTER
using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using System;
using System.Buffers.Binary;
using System.Numerics;

namespace Neo.SmartContract.Native;

public sealed partial class SmartAccount
{
    internal const byte ProofTagFee = 0x05;

    internal sealed record Sponsorship(UInt160 SponsorId, byte[] PlanId, UInt160 AccountId, byte[] KeyHash,
        UInt160? Token, UInt160? Source, BigInteger Amount, SponsoredAction? Action = null);

    // Only a proxy can use the reserved tag. Other N3 programs may independently push the same byte.
    internal static bool IsFeeWitness(Transaction tx) => TryReadFeePayer(tx, out _);

    internal static bool TryReadFeePayer(Transaction tx, out UInt160 sponsorId)
    {
        sponsorId = UInt160.Zero;
        return tx.Witnesses is { Length: > 0 }
            && tx.Witnesses[0].InvocationScript.Span is [0x0C, 1, ProofTagFee]
            && SmartAccountProtocol.IsProxyVerificationScript(tx.Witnesses[0].VerificationScript.Span, out sponsorId);
    }

    private static bool TakeFeeArgument(ref ReadOnlyMemory<byte> script, ReadOnlySpan<byte> expected) =>
        SmartAccountProtocol.TryTakeMinimalPush(ref script, expected.Length, out var field)
        && field.Span.SequenceEqual(expected);

    private static bool TryTakePlanId(ref ReadOnlyMemory<byte> script, out ReadOnlyMemory<byte> planId)
    {
        if (!SmartAccountProtocol.TryTakeMinimalPush(ref script, UInt256.Length, out planId)
            || planId.Length != UInt256.Length || script.Span is not [0x45, ..]) return false;
        script = script[1..];
        return true;
    }

    private static bool TryReadFeeCall(ReadOnlyMemory<byte> script, byte arity, ReadOnlySpan<byte> method,
        out UInt160 target)
    {
        target = UInt160.Zero;
        if (script.Span is not [var count, 0xC0, 0x1F, ..] || count != 0x10 + arity) return false;
        script = script[3..];
        return TakeFeeArgument(ref script, method) && TryReadFeeTarget(script, out target);
    }

    private static bool TryReadFeeTarget(ReadOnlyMemory<byte> script, out UInt160 target)
    {
        target = UInt160.Zero;
        if (!SmartAccountProtocol.TryTakeMinimalPush(ref script, UInt160.Length, out var address)
            || address.Length != UInt160.Length || script.Length != 5 || script.Span[0] != 0x41
            || BinaryPrimitives.ReadUInt32LittleEndian(script.Span[1..]) != ApplicationEngine.System_Contract_Call)
            return false;
        target = new UInt160(address.Span);
        return target != UInt160.Zero;
    }

    private static bool TryReadMigration(ReadOnlyMemory<byte> script, UInt160 source, UInt160 destination,
        out UInt160? token, out BigInteger amount)
    {
        token = null;
        amount = BigInteger.Zero;
        // Fixed wire form: null, a positive integer, two Hash160 arguments, the transfer call, ASSERT.
        if (script.Span is not [0x0B, var encoding, .., 0x39]) return false;
        script = script[2..^1];
        if (encoding is >= 0x11 and <= 0x20)
            amount = encoding - 0x10;
        else
        {
            if (encoding > 5) return false;
            int width = 1 << encoding; // Signed little-endian fields of 1, 2, 4, 8, 16 or 32 bytes.
            if (script.Length < width) return false;
            amount = new BigInteger(script.Span[..width]);
            if (amount <= 16 || amount.GetByteCount() <= width / 2) return false;
            script = script[width..];
        }
        return TakeFeeArgument(ref script, destination.GetSpan()) && TakeFeeArgument(ref script, source.GetSpan())
            && TryReadFeeCall(script, 4, "transfer"u8, out token);
    }

    internal static bool TryReadSponsorshipTemplate(Transaction tx, out Sponsorship claim)
    {
        claim = null!;
        if (tx.Version != 0 || tx.Attributes.Length != 0 || tx.Signers.Length is not (2 or 3)
            || tx.Witnesses.Length != tx.Signers.Length || !TryReadFeePayer(tx, out var sponsorId)
            || tx.Signers[0].Scopes != WitnessScope.None || tx.Signers[0].Account != tx.Witnesses[0].ScriptHash
            || tx.Signers[1].Scopes != WitnessScope.CalledByEntry || tx.Signers[1].Account == tx.Signers[0].Account
            || tx.Signers[1].Account != tx.Witnesses[1].ScriptHash)
            return false;
        if (tx.Script.Span is [0x0C, UInt256.Length, ..])
            return TryReadApplication(tx, sponsorId, out claim);
        if (!SmartAccountProtocol.IsProxyVerificationScript(tx.Witnesses[1].VerificationScript.Span, out var accountId)
            || !TryReadProxyProof(tx, 1, out var opening)
            || !SmartAccountProtocol.TryParseBootstrapProof(opening.Span, out var scheme, out var publicKey, out _)
            || scheme.Id != SignatureScheme.MlDsa65)
            return false;

        if (!SmartAccountProtocol.TryReadBootstrapPrefix(tx.Script, out var requestedId) || requestedId != accountId)
            return false;
        var script = tx.Script[SmartAccountProtocol.BootstrapPrefixLength..];
        if (!TryTakePlanId(ref script, out var planId)) return false;
        UInt160? source = null, token = null;
        BigInteger amount = BigInteger.Zero;
        if (tx.Signers.Length == 3)
        {
            source = tx.Signers[2].Account;
            if (tx.Signers[2].Scopes != WitnessScope.CalledByEntry || !IsFeeUser(tx, 2)
                || source == tx.Signers[0].Account || source == tx.Signers[1].Account
                || !TryReadMigration(script, source, tx.Signers[1].Account, out token, out amount))
                return false;
        }
        else if (!script.IsEmpty) return false;

        byte[] keyHash = CryptoLib.ComputeKeyHash(scheme.Id, publicKey);
        if (SmartAccountProtocol.GetAccountIdFromKeyHash(keyHash) != accountId) return false;
        claim = new(sponsorId, planId.ToArray(), accountId, keyHash, token, source, amount);
        return true;
    }

    // This check never consumes a place. All signatures, including the opening and the optional
    // source, still run through the ordinary witness loop. The block trial accounts for aggregate use.
    internal static bool TryGetSponsorship(ProtocolSettings settings, DataCache snapshot, uint height,
        Transaction tx, out Sponsorship claim) =>
        TryMatchFeePlan(settings, snapshot, height, tx, out claim, out _, quote: false);

    internal static bool TryMatchFeePlan(ProtocolSettings settings, DataCache snapshot, uint height,
        Transaction tx, out Sponsorship claim, out ulong feeLimit, bool quote)
    {
        claim = null!;
        feeLimit = 0;
        if (!FeeServiceReady(settings, snapshot, height) || !TryReadSponsorshipTemplate(tx, out var request)
            || tx.ValidUntilBlock < height)
            return false;
        if (request.Action is null && (AccountExists(snapshot, request.AccountId)
            || CryptoLib.GetSchemeStatus(settings, height, SignatureScheme.MlDsa65) != SignatureSchemeStatus.Active))
            return false;
        try
        {
            var plan = ReadFeePlan(snapshot, request.SponsorId, height);
            if (plan is null || !request.PlanId.AsSpan().SequenceEqual(plan.Id)
                || height < plan.Start || tx.ValidUntilBlock > plan.End || plan.RemainingCount == 0)
                return false;
            long limit = Math.Min(plan.Cap, plan.RemainingFee);
            if (limit < 1 || tx.SystemFee < 0 || tx.SystemFee > limit) return false;
            // During quoting the network fee is an output. The wallet compares its computed fee with this limit.
            if (!quote && (tx.NetworkFee < 0 || tx.NetworkFee > limit - tx.SystemFee
                || (tx.SystemFee == 0 && tx.NetworkFee == 0)))
                return false;
            if (!MatchesFeeScope(snapshot, plan, request, tx.Signers[1].Account)
                || FeeUses(snapshot, request.SponsorId, request.PlanId, request.AccountId) >= plan.PerUser) return false;
            feeLimit = (ulong)limit;
        }
        catch (Exception ex) when (ex is TruncatedFeeRecordException or InvalidFeeRecordException)
        {
            // Only fee-record validation has a Boolean failure here. Storage and verifier failures propagate.
            return false;
        }
        claim = request;
        return true;
    }
}
#endif
