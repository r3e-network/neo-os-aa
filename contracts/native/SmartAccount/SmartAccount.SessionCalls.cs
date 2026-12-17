// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Manifest;
using Neo.VM;
using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace Neo.SmartContract.Native;

public sealed partial class SmartAccount
{
    /// <summary>
    /// Call constraint of a <see cref="SmartAccountProtocol.SessionScopeBoundCall"/> session:
    /// <c>U8(kind) || U8(methodLength) || method || kind-specific terms</c>. It narrows a session to one
    /// exact call of <c>allowedContract</c>. The transaction script is the only input it is checked against.
    /// </summary>
    internal readonly record struct CallConstraint(byte Kind, ReadOnlyMemory<byte> Encoded, int MethodOffset, int FixedDataOffset,
        ulong MaxAmount, UInt160 Recipient, int TransferArguments = 3)
    {
        private ReadOnlyMemory<byte> Field(int offset) => Encoded.Slice(offset, Encoded.Span[offset - 1]);
        internal ReadOnlyMemory<byte> Method => Field(MethodOffset);
        /// <summary>Empty for a call without fixed data.</summary>
        internal ReadOnlyMemory<byte> FixedData => FixedDataOffset < 0 ? default : Field(FixedDataOffset);
    }

    /// <summary><c>U8(dataLength) || data</c>: <c>method(proxyAddress)</c> or <c>method(proxyAddress, data)</c>.</summary>
    internal const byte CallKindFixedData = 0x01;
    /// <summary><c>BE64(maxAmount)</c>: <c>method(proxyAddress, amount)</c> with <c>0 &lt; amount &lt;= maxAmount</c>.</summary>
    internal const byte CallKindAmountCap = 0x02;
    /// <summary>
    /// <c>BE64(maxAmount) || recipient20</c>: <c>transfer(proxyAddress, recipient, amount)</c> of a NEP-17 token, or the same
    /// call with a trailing <c>null</c> data argument when the token's ABI declares one.
    /// </summary>
    internal const byte CallKindTransferCap = 0x03;

    private const int CallConstraintHeaderSize = 2;
    private const int CallConstraintMaxSize = CallConstraintHeaderSize + MaxMethod + 1 + MaxData;
    private const int TransferCapTermsSize = sizeof(ulong) + UInt160.Length;

    /// <summary>Parses the constraint stored at <paramref name="offset"/> of <paramref name="source"/> without copying.</summary>
    internal static bool TryParseCallConstraint(ReadOnlyMemory<byte> source, int offset, out CallConstraint constraint)
    {
        constraint = default;
        ReadOnlySpan<byte> s = source.Span[offset..];
        if (s.Length is < CallConstraintHeaderSize + 1 or > CallConstraintMaxSize) return false;
        byte kind = s[0];
        int methodLength = s[1];
        if (methodLength is < 1 or > MaxMethod || s.Length < CallConstraintHeaderSize + methodLength) return false;
        if (!PublicMethod(s.Slice(CallConstraintHeaderSize, methodLength))) return false;
        int terms = CallConstraintHeaderSize + methodLength;
        switch (kind)
        {
            case CallKindFixedData:
                if (s.Length <= terms || s[terms] > MaxData || s.Length != terms + 1 + s[terms]) return false;
                constraint = new CallConstraint(kind, source, offset + CallConstraintHeaderSize,
                    s[terms] == 0 ? -1 : offset + terms + 1, 0, UInt160.Zero);
                return true;
            case CallKindAmountCap:
                if (s.Length != terms + sizeof(ulong)) return false;
                break;
            case CallKindTransferCap:
                if (s.Length != terms + TransferCapTermsSize || !s.Slice(CallConstraintHeaderSize, methodLength).SequenceEqual("transfer"u8))
                    return false;
                UInt160 recipient = new(s.Slice(terms + sizeof(ulong), UInt160.Length));
                ulong cap = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(terms));
                if (cap == 0 || recipient == UInt160.Zero) return false;
                constraint = new CallConstraint(kind, source, offset + CallConstraintHeaderSize, -1,
                    cap, recipient);
                return true;
            default:
                return false;
        }
        ulong maxAmount = BinaryPrimitives.ReadUInt64BigEndian(s.Slice(terms));
        if (maxAmount == 0) return false;
        constraint = new CallConstraint(kind, source, offset + CallConstraintHeaderSize, -1, maxAmount, UInt160.Zero);
        return true;
    }

    /// <summary>Syntactic validity plus the ABI of the deployed target.</summary>
    internal static bool TryReadCallConstraint(DataCache snapshot, UInt160 target, ReadOnlyMemory<byte> bytes,
        out CallConstraint constraint) =>
        TryParseCallConstraint(bytes, 0, out constraint) && CallConstraintMatchesDeployment(snapshot, target, ref constraint);

    /// <summary>
    /// The approved ABI of the constrained method. It is checked at grant and again at every use, and fixes the
    /// argument count a kind 0x03 call must carry.
    /// </summary>
    private static bool CallConstraintMatchesDeployment(DataCache snapshot, UInt160 target, ref CallConstraint constraint)
    {
        // Same source System.Contract.Call dispatches on, so native targets such as GAS resolve too.
        var contract = ContractManagement.GetContract(snapshot, target);
        if (contract is null) return false;
        var abi = contract.Manifest.Abi;
        if (constraint.Kind == CallKindTransferCap)
        {
            // NEP-17 transfer(from, to, amount); the native tokens append a data argument that the call passes as null.
            if (MatchesParameters(abi.GetMethod("transfer", 3),
                ContractParameterType.Hash160, ContractParameterType.Hash160, ContractParameterType.Integer))
            {
                constraint = constraint with { TransferArguments = 3 };
                return true;
            }
            if (MatchesParameters(abi.GetMethod("transfer", 4),
                ContractParameterType.Hash160, ContractParameterType.Hash160, ContractParameterType.Integer, ContractParameterType.Any))
            {
                constraint = constraint with { TransferArguments = 4 };
                return true;
            }
            return false;
        }
        int arity = constraint.Kind == CallKindAmountCap || !constraint.FixedData.IsEmpty ? 2 : 1;
        return arity == 1
            ? MatchesParameters(abi.GetMethod(Encoding.ASCII.GetString(constraint.Method.Span), 1),
                ContractParameterType.Hash160)
            : MatchesParameters(abi.GetMethod(Encoding.ASCII.GetString(constraint.Method.Span), 2),
                ContractParameterType.Hash160,
                constraint.Kind == CallKindAmountCap ? ContractParameterType.Integer : ContractParameterType.ByteArray);
    }

    private static bool MatchesParameters(ContractMethodDescriptor? method, params ContractParameterType?[] expected)
    {
        if (method?.ReturnType != ContractParameterType.Boolean || method.Parameters.Length != expected.Length) return false;
        for (int i = 0; i < expected.Length; i++)
            if (expected[i] is ContractParameterType type && type != method.Parameters[i].Type) return false;
        return true;
    }

    /// <summary>
    /// Accepts only one script. PACK takes the stack top as the first argument, so arguments are pushed in reverse
    /// call order: <c>[PUSH amount] [PUSH fixedData] PUSH proxy PACK PUSHn PUSH15 PUSH method PUSH target SYSCALL
    /// Contract.Call ASSERT</c> for kinds 0x01/0x02, and <c>[PUSH0] PUSH amount PUSH recipient PUSH proxy PACK PUSHn
    /// PUSH "transfer" PUSH token SYSCALL Contract.Call ASSERT</c> for kind 0x03. PUSH0 is present exactly when the
    /// token's transfer takes a data argument, n is the argument count and PUSH15 is <see cref="CallFlags.All"/>.
    /// Every push is minimal.
    /// </summary>
    internal static bool MatchesCallConstraint(Transaction tx, UInt160 proxy, UInt160 target, in CallConstraint constraint)
    {
        var script = tx.Script;
        if (script.Span is not [.., 0x39]) return false;
        script = script[..^1];

        int arguments;
        if (constraint.Kind == CallKindTransferCap)
        {
            arguments = constraint.TransferArguments;
            if (arguments == 4)
            {
                if (script.Span is not [(byte)OpCode.PUSH0, ..]) return false;
                script = script[1..];
            }
            if (!TryTakeCappedAmount(ref script, constraint.MaxAmount, out _)) return false;
            if (!TakeFeeArgument(ref script, constraint.Recipient.GetSpan()) || !TakeFeeArgument(ref script, proxy.GetSpan()))
                return false;
        }
        else
        {
            if (!constraint.FixedData.IsEmpty
                && (!SmartAccountProtocol.TryTakeMinimalPush(ref script, MaxData, out var data)
                    || !data.Span.SequenceEqual(constraint.FixedData.Span))) return false;
            if (constraint.Kind == CallKindAmountCap && !TryTakeCappedAmount(ref script, constraint.MaxAmount, out _))
                return false;
            if (!TakeFeeArgument(ref script, proxy.GetSpan())) return false;
            arguments = constraint.Kind == CallKindAmountCap || !constraint.FixedData.IsEmpty ? 2 : 1;
        }

        // PACK, then CallFlags.All, which the native token transfer requires.
        if (script.Span is not [var count, 0xC0, (byte)OpCode.PUSH15, ..] || count != 0x10 + arguments) return false;
        script = script[3..];
        if (!SmartAccountProtocol.TryTakeMinimalPush(ref script, MaxMethod, out var method)
            || !method.Span.SequenceEqual(constraint.Method.Span)) return false;
        return TryReadFeeTarget(script, out UInt160 callTarget) && callTarget == target;
    }

    // Reads one canonical integer push. Anything above the cap, zero or a negative value is rejected.
    private static bool TryTakeCappedAmount(ref ReadOnlyMemory<byte> script, ulong cap, out BigInteger amount)
    {
        amount = BigInteger.Zero;
        ReadOnlySpan<byte> s = script.Span;
        if (s.IsEmpty) return false;
        BigInteger value;
        int size = s[0] switch
        {
            (byte)OpCode.PUSHINT8 => 1,
            (byte)OpCode.PUSHINT16 => 2,
            (byte)OpCode.PUSHINT32 => 4,
            (byte)OpCode.PUSHINT64 => 8,
            (byte)OpCode.PUSHINT128 => 16,
            (byte)OpCode.PUSHINT256 => 32,
            >= (byte)OpCode.PUSH0 and <= (byte)OpCode.PUSH16 => 0,
            _ => -1,
        };
        if (size < 0) return false;
        if (size == 0)
        {
            value = s[0] - (byte)OpCode.PUSH0;
            script = script[1..];
        }
        else
        {
            if (s.Length < 1 + size) return false;
            Span<byte> wide = stackalloc byte[33];
            wide.Clear();
            s.Slice(1, size).CopyTo(wide);
            value = new BigInteger(wide, isUnsigned: false, isBigEndian: false);
            script = script[(1 + size)..];
        }
        if (value.Sign <= 0 || value > cap) return false;
        // Only the shortest encoding is accepted, so one amount has exactly one accepted script.
        byte[] canonical = new ScriptBuilder().EmitPush(value).ToArray();
        if (!s[..canonical.Length].SequenceEqual(canonical)) return false;
        amount = value;
        return true;
    }
}
