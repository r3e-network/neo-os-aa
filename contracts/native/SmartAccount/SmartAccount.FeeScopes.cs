#if SMARTACCOUNT_PAYMASTER
// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Neo.SmartContract.Native;

public sealed partial class SmartAccount
{
    private const byte ModeMask = 0x3F;
    private const byte FixedSource = 0x40;
    private const byte ListedUsers = 0x80;
    private const byte RequiredMigration = 2;
    private const byte ApplicationMode = 3;
    private const int MaxUsers = 64;
    private const int MaxMethod = 32;
    private const int MaxData = 64;

    private static bool PublicMethod(ReadOnlySpan<byte> name)
    {
        if (name.Length is < 1 or > MaxMethod || !char.IsAsciiLetter((char)name[0])) return false;
        foreach (byte b in name[1..])
            if (b != '_' && !char.IsAsciiLetterOrDigit((char)b)) return false;
        return true;
    }

    // Variable lengths are checked before locating the optional address list.
    private static int PolicyLength(ReadOnlySpan<byte> terms) => (terms[0] & ModeMask) switch
    {
        0 => 29,
        ApplicationMode => 61 + terms[59] + terms[60 + terms[59]],
        _ => (terms[0] & FixedSource) == 0 ? 113 : 133
    };

    private static void ValidateFeeScope(ReadOnlySpan<byte> terms, uint count)
    {
        int mode = terms[0] & ModeMask;
        RequireFeeRecord(mode <= ApplicationMode && ((terms[0] & FixedSource) == 0 || mode == RequiredMigration));
        if (mode == ApplicationMode)
        {
            RequireFeeRecord(terms.Length >= 62 && terms[29..49].ContainsAnyExcept((byte)0)
                && BinaryPrimitives.ReadInt32LittleEndian(terms[49..]) > 0);
            uint perUser = BinaryPrimitives.ReadUInt32LittleEndian(terms[55..]);
            int method = terms[59];
            RequireFeeRecord(perUser > 0 && perUser <= count && terms.Length > 60 + method
                && PublicMethod(terms.Slice(60, method)) && terms[60 + method] <= MaxData);
        }
        int length = PolicyLength(terms);
        RequireFeeRecord(terms.Length >= length);
        if (mode is 1 or RequiredMigration)
        {
            BigInteger minimum = new(terms[49..81]);
            BigInteger maximum = new(terms[81..113]);
            RequireFeeRecord(terms[29..49].ContainsAnyExcept((byte)0) && minimum > 0 && maximum >= minimum
                && (length == 113 || terms[113..133].ContainsAnyExcept((byte)0)));
        }
        var list = terms[length..];
        if ((terms[0] & ListedUsers) == 0)
        {
            RequireFeeRecord(list.IsEmpty);
            return;
        }
        RequireFeeRecord(list.Length is > 0 and <= MaxUsers * UInt160.Length && list.Length % UInt160.Length == 0
            && list[..UInt160.Length].ContainsAnyExcept((byte)0));
        for (int i = UInt160.Length; i < list.Length; i += UInt160.Length)
            RequireFeeRecord(list.Slice(i - UInt160.Length, UInt160.Length).SequenceCompareTo(list.Slice(i, UInt160.Length)) < 0);
    }

    private static bool MatchesDeployment(DataCache snapshot, ReadOnlySpan<byte> terms)
    {
        var target = ContractManagement.GetContract(snapshot, new UInt160(terms[29..49]));
        if (target is null || target.Id != BinaryPrimitives.ReadInt32LittleEndian(terms[49..])
            || target.UpdateCounter != BinaryPrimitives.ReadUInt16LittleEndian(terms[53..])) return false;
        int arity = terms[60 + terms[59]] == 0 ? 1 : 2;
        var method = target.Manifest.Abi.GetMethod(Encoding.ASCII.GetString(terms.Slice(60, terms[59])), arity);
        return method?.ReturnType == ContractParameterType.Boolean
            && method.Parameters[0].Type == ContractParameterType.Hash160
            && (arity == 1 || method.Parameters[1].Type == ContractParameterType.ByteArray);
    }

    private static bool MatchesFeeScope(DataCache parent, FeePlan plan, Sponsorship request, UInt160 beneficiary)
    {
        ReadOnlySpan<byte> terms = plan.Terms;
        if ((terms[0] & ListedUsers) != 0)
        {
            var list = terms[PolicyLength(terms)..];
            while (!list.IsEmpty && !list[..UInt160.Length].SequenceEqual(beneficiary.GetSpan()))
                list = list[UInt160.Length..];
            if (list.IsEmpty) return false;
        }
        if (request.Action is { } action)
        {
            if (!plan.IsApplication || !terms[29..49].SequenceEqual(action.Target.GetSpan())
                || !terms.Slice(60, terms[59]).SequenceEqual(action.Method.Span)) return false;
            int offset = 60 + terms[59];
            return terms.Slice(offset + 1, terms[offset]).SequenceEqual(action.Data.Span)
                && MatchesDeployment(parent, terms);
        }
        int mode = terms[0] & ModeMask;
        if (request.Token is not { } token) return mode is 0 or 1;
        return mode is 1 or RequiredMigration && terms[29..49].SequenceEqual(token.GetSpan())
            && request.Amount >= new BigInteger(terms[49..81]) && request.Amount <= new BigInteger(terms[81..113])
            && ((terms[0] & FixedSource) == 0 || terms[113..133].SequenceEqual(request.Source!.GetSpan()));
    }

    private static bool IsFeeUser(Transaction tx, int slot)
    {
        var witness = tx.Witnesses[slot];
        var script = witness.VerificationScript.Span;
        if (tx.Signers[slot].Account != witness.ScriptHash || tx.Signers[slot].Account == UInt160.Zero) return false;
        return (Helper.IsSignatureContract(script) && Transaction.IsSingleSignatureInvocationScript(witness.InvocationScript, out _))
            || (Helper.IsMultiSigContract(script, out int required, out int _) &&
                Transaction.IsMultiSignatureInvocationScript(required, witness.InvocationScript, out _))
            || (SmartAccountProtocol.IsProxyVerificationScript(script, out _) && TryReadProxyProof(tx, slot, out var proof)
                && proof.Span[0] is SmartAccountProtocol.ProofTagSingle or SmartAccountProtocol.ProofTagThreshold);
    }

    internal sealed record SponsoredAction(UInt160 Target, ReadOnlyMemory<byte> Method, ReadOnlyMemory<byte> Data);

    private static bool TryReadApplication(Transaction tx, UInt160 sponsorId, out Sponsorship claim)
    {
        claim = null!;
        var script = tx.Script;
        var actor = tx.Signers[1].Account;
        if (tx.Signers.Length != 2 || !IsFeeUser(tx, 1)
            || !TryTakePlanId(ref script, out var id) || script.Span is not [.., 0x39]) return false;
        script = script[..^1];
        ReadOnlyMemory<byte> data = default;
        if (!SmartAccountProtocol.TryTakeMinimalPush(ref script, MaxData, out var first)) return false;
        if (script.Span is [0x0C, ..])
        {
            data = first;
            if (data.IsEmpty || !TakeFeeArgument(ref script, actor.GetSpan())) return false;
        }
        else if (!first.Span.SequenceEqual(actor.GetSpan())) return false;
        // PUSH11 selects States | AllowNotify. The approved method never receives AllowCall.
        if (script.Span is not [var count, 0xC0, 0x1B, ..] || count != (data.IsEmpty ? 0x11 : 0x12)) return false;
        script = script[3..];
        if (!SmartAccountProtocol.TryTakeMinimalPush(ref script, MaxMethod, out var method) || !PublicMethod(method.Span)
            || !TryReadFeeTarget(script, out var target)) return false;
        claim = new(sponsorId, id.ToArray(), actor, [], null, null, 0, new(target, method, data));
        return true;
    }

    // A preceding transaction can change a contract between parent verification and execution.
    internal static bool DeploymentStillMatches(DataCache parent, DataCache current, SponsoredAction action)
    {
        var expected = ContractManagement.GetContract(parent, action.Target);
        var live = ContractManagement.GetContract(current, action.Target);
        return live is not null && expected is not null && live.Id == expected.Id && live.UpdateCounter == expected.UpdateCounter;
    }
}
#endif
