// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Manifest;
using Neo.SmartContract.Native;
using Neo.UnitTests.Extensions;
using Neo.VM;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

#nullable enable
namespace Neo.UnitTests.SmartContract.Native;

/// <summary>
/// Randomized checks of the BoundCall session. Every property compares the contract with an independent model
/// written here. The model reads an invocation script forwards over symbolic values, while the contract reads it
/// backwards as a byte pattern. The two agree only if the contract accepts exactly the scripts that perform the
/// allowed call and nothing else. Runs are deterministic for a seed: <c>SA_FUZZ_SEED</c> changes the seed and
/// <c>SA_FUZZ_ITERATIONS</c> multiplies the number of rounds.
/// </summary>
[TestClass]
public class UT_SmartAccount_BoundCallFuzz
{
    public TestContext TestContext { get; set; }

    private static int Rounds(int baseline) =>
        baseline * Math.Max(1, int.Parse(Environment.GetEnvironmentVariable("SA_FUZZ_ITERATIONS") ?? "1"));

    private static ulong Seed() => ulong.Parse(Environment.GetEnvironmentVariable("SA_FUZZ_SEED") ?? "59032026",
        System.Globalization.NumberStyles.HexNumber);

    // ---------------------------------------------------------------- model of the call

    private sealed class Rng
    {
        private ulong _state;
        internal Rng(ulong seed) => _state = seed;

        internal ulong Next64()
        {
            _state += 0x9E3779B97F4A7C15UL;
            ulong z = _state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
        internal byte Byte() => (byte)Next64();
        internal int Next(int bound) => (int)(Next64() % (ulong)bound);
        internal bool Chance(int percent) => Next(100) < percent;
        internal T Pick<T>(params T[] items) => items[Next(items.Length)];
        internal byte[] Bytes(int length)
        {
            byte[] bytes = new byte[length];
            for (int i = 0; i < length; i++) bytes[i] = Byte();
            return bytes;
        }
        internal BigInteger Integer(int bits)
        {
            byte[] bytes = Bytes((bits + 7) / 8);
            if (bits % 8 != 0) bytes[^1] &= (byte)((1 << (bits % 8)) - 1);
            return new BigInteger(bytes, isUnsigned: true, isBigEndian: false);
        }
    }

    /// <summary>A symbolic value on the evaluation stack.</summary>
    private abstract record Item;
    private sealed record Num(BigInteger Value) : Item;
    private sealed record Blob(byte[] Value) : Item;
    private sealed record Args(Item[] Items) : Item;
    private sealed record CallResult : Item;

    private sealed record Call(byte[] Target, byte[] Method, Item[] Arguments, BigInteger Flags);

    /// <summary>A script that consists of one <c>ASSERT(Contract.Call(...))</c> and nothing else.</summary>
    private sealed record Program(Call Call, bool Canonical);

    private const byte Pack = 0xC0, AssertOp = 0x39, SysCall = 0x41, PushData1 = 0x0C, PushData2 = 0x0D, PushData4 = 0x0E;
    private static readonly BigInteger CallFlagsAll = 15;
    // SYSCALL carries the little-endian hash of System.Contract.Call.
    private static readonly byte[] CallBytes = BitConverter.GetBytes(ApplicationEngine.System_Contract_Call);

    // The shortest signed encoding, the one every wallet library emits.
    private static byte[] EncodeInt(BigInteger value)
    {
        if (value >= 0 && value <= 16) return [(byte)(0x10 + (int)value)];
        foreach (int width in new[] { 1, 2, 4, 8, 16, 32 })
        {
            if (value < -(BigInteger.One << (width * 8 - 1)) || value >= (BigInteger.One << (width * 8 - 1))) continue;
            byte[] body = value.ToByteArray(isUnsigned: false, isBigEndian: false);
            byte[] bytes = new byte[width];
            Array.Copy(body, bytes, Math.Min(body.Length, width));
            for (int i = body.Length; i < width; i++) bytes[i] = value.Sign < 0 ? (byte)0xFF : (byte)0;
            return [(byte)(width switch { 1 => 0x00, 2 => 0x01, 4 => 0x02, 8 => 0x03, 16 => 0x04, _ => 0x05 }), .. bytes];
        }
        return [];
    }

    private static byte[] EncodeBlob(byte[] data) => data.Length switch
    {
        0 => [0x10],
        <= byte.MaxValue => [PushData1, (byte)data.Length, .. data],
        <= ushort.MaxValue => [PushData2, .. BitConverter.GetBytes((ushort)data.Length), .. data],
        _ => [PushData4, .. BitConverter.GetBytes(data.Length), .. data],
    };

    private static byte[] EncodeCall(Call call)
    {
        List<byte> bytes = [];
        foreach (Item argument in call.Arguments.Reverse())
            bytes.AddRange(argument switch
            {
                Num n => EncodeInt(n.Value),
                Blob b => EncodeBlob(b.Value),
                _ => throw new InvalidOperationException("only constants are pushed"),
            });
        bytes.AddRange(EncodeInt(call.Arguments.Length));
        bytes.Add(Pack);
        bytes.AddRange(EncodeInt(call.Flags));
        bytes.AddRange(EncodeBlob(call.Method));
        bytes.AddRange(EncodeBlob(call.Target));
        bytes.Add(SysCall);
        bytes.AddRange(CallBytes);
        bytes.Add(AssertOp);
        return [.. bytes];
    }

    /// <summary>
    /// Runs the script forwards. Any instruction other than a constant push, PACK, Contract.Call and ASSERT,
    /// an underflowing stack, a second call or a value left on the stack yields <c>null</c>.
    /// </summary>
    private static Program? Decode(byte[] script)
    {
        List<Item> stack = [];
        Call? call = null;
        bool canonical = true, asserted = false;

        Item Pop()
        {
            Item item = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            return item;
        }

        for (int pc = 0; pc < script.Length;)
        {
            byte op = script[pc++];
            if (op is >= 0x10 and <= 0x20)
            {
                stack.Add(new Num(op - 0x10));
                continue;
            }
            int width = op switch { 0x00 => 1, 0x01 => 2, 0x02 => 4, 0x03 => 8, 0x04 => 16, 0x05 => 32, _ => 0 };
            if (width > 0)
            {
                if (script.Length - pc < width) return null;
                BigInteger value = new(script[pc..(pc + width)], isUnsigned: false, isBigEndian: false);
                if (!EncodeInt(value).AsSpan().SequenceEqual(script.AsSpan(pc - 1, width + 1))) canonical = false;
                stack.Add(new Num(value));
                pc += width;
                continue;
            }
            int header = op switch { PushData1 => 2, PushData2 => 3, PushData4 => 5, _ => 0 };
            if (header > 0)
            {
                if (script.Length - pc < header - 1) return null;
                int length = header switch { 2 => script[pc], 3 => BitConverter.ToUInt16(script, pc), _ => BitConverter.ToInt32(script, pc) };
                if (length < 0 || script.Length - pc - (header - 1) < length) return null;
                byte[] data = script[(pc + header - 1)..(pc + header - 1 + length)];
                if (!EncodeBlob(data).AsSpan().SequenceEqual(script.AsSpan(pc - 1, header + length))) canonical = false;
                stack.Add(new Blob(data));
                pc += header - 1 + length;
                continue;
            }
            switch (op)
            {
                case Pack:
                    if (stack.Count == 0 || stack[^1] is not Num count || count.Value < 0 || count.Value > 32) return null;
                    if (stack.Count - 1 < (int)count.Value) return null;
                    // PACK reads the count, then fills the array from the top of the stack downwards.
                    Pop();
                    Item[] items = new Item[(int)count.Value];
                    for (int i = 0; i < items.Length; i++) items[i] = Pop();
                    stack.Add(new Args(items));
                    break;
                case SysCall:
                    if (script.Length - pc < 4 || !script.AsSpan(pc, 4).SequenceEqual(CallBytes)) return null;
                    if (call is not null || stack.Count < 4) return null;
                    // Contract.Call pops the arguments, then the flags, the method and the target.
                    if (stack[^4] is not Args args || stack[^3] is not Num flags || stack[^2] is not Blob method || stack[^1] is not Blob target) return null;
                    call = new Call(target.Value, method.Value, args.Items, flags.Value);
                    stack.RemoveRange(stack.Count - 4, 4);
                    stack.Add(new CallResult());
                    pc += 4;
                    break;
                case AssertOp:
                    if (asserted || stack.Count == 0 || stack[^1] is not CallResult) return null;
                    asserted = true;
                    Pop();
                    break;
                default:
                    return null;
            }
        }
        return asserted && call is not null && stack.Count == 0 ? new Program(call, canonical) : null;
    }

    /// <summary>Whether the call is the one the constraint permits. The amount may be any integer at this point.</summary>
    private static bool Shaped(Program program, ModelConstraint c, byte[] proxy, byte[] target, int transferArguments)
    {
        Call call = program.Call;
        if (!call.Target.AsSpan().SequenceEqual(target) || !call.Method.AsSpan().SequenceEqual(Encoding.ASCII.GetBytes(c.Method)) || call.Flags != CallFlagsAll)
            return false;
        Item[] a = call.Arguments;
        bool FromProxy(Item x) => x is Blob p && p.Value.AsSpan().SequenceEqual(proxy);
        BigInteger amount;
        switch (c.Kind)
        {
            case SmartAccount.CallKindFixedData:
                return c.Data is null
                    ? a.Length == 1 && FromProxy(a[0])
                    : a.Length == 2 && FromProxy(a[0]) && a[1] is Blob d && d.Value.AsSpan().SequenceEqual(c.Data);
            case SmartAccount.CallKindAmountCap:
                if (a.Length != 2 || !FromProxy(a[0]) || a[1] is not Num) return false;
                amount = ((Num)a[1]).Value;
                break;
            default:
                if (a.Length != transferArguments || !FromProxy(a[0]) || a[1] is not Blob to || !to.Value.AsSpan().SequenceEqual(c.Recipient!) || a[2] is not Num)
                    return false;
                if (a.Length == 4 && (a[3] is not Num data || data.Value != 0)) return false;
                amount = ((Num)a[2]).Value;
                break;
        }
        return amount.Sign > 0 && amount <= c.Cap;
    }

    // ---------------------------------------------------------------- model of the constraint

    private sealed record ModelConstraint(byte Kind, string Method, byte[]? Data, BigInteger Cap, byte[]? Recipient);

    private static bool MethodChars(string method) => method.Length is >= 1 and <= 32
        && char.IsAsciiLetter(method[0]) && method[1..].All(ch => ch == '_' || char.IsAsciiLetterOrDigit(ch));

    private static BigInteger Be64(byte[] bytes, int at) => new(bytes.Skip(at).Take(8).ToArray(), isUnsigned: true, isBigEndian: true);

    private static byte[] CapBytes(BigInteger cap)
    {
        byte[] body = cap.ToByteArray(isUnsigned: true, isBigEndian: true), bytes = new byte[8];
        if (body.Length > 8) throw new InvalidOperationException("cap outside UInt64");
        body.CopyTo(bytes, 8 - body.Length);
        return bytes;
    }

    /// <summary>The encoding rules of the call constraint, written from the specification.</summary>
    private static ModelConstraint? ModelParse(byte[] b)
    {
        if (b.Length is < 3 or > 2 + 32 + 1 + 64 || b[1] is 0 or > 32 || b.Length < 2 + b[1]) return null;
        string method = Encoding.ASCII.GetString(b, 2, b[1]);
        if (!MethodChars(method)) return null;
        int terms = 2 + b[1];
        switch (b[0])
        {
            case SmartAccount.CallKindFixedData:
                if (b.Length <= terms || b[terms] > 64 || b.Length != terms + 1 + b[terms]) return null;
                return new ModelConstraint(b[0], method, b[terms] == 0 ? null : b[(terms + 1)..], 0, null);
            case SmartAccount.CallKindAmountCap:
                if (b.Length == terms + 8) break;
                return null;
            case SmartAccount.CallKindTransferCap:
                if (b.Length != terms + 28 || method != "transfer") return null;
                byte[] recipient = b[(terms + 8)..];
                return recipient.All(x => x == 0) || Be64(b, terms) == 0 ? null : new ModelConstraint(b[0], method, null, Be64(b, terms), recipient);
            default:
                return null;
        }
        return Be64(b, terms) == 0 ? null : new ModelConstraint(b[0], method, null, Be64(b, terms), null);
    }

    private static string DescribeConstraint(ModelConstraint? c) => c is null ? "invalid"
        : $"kind={c.Kind} method={c.Method} data={(c.Data is null ? "-" : Convert.ToHexString(c.Data))} cap={c.Cap} recipient={(c.Recipient is null ? "-" : Convert.ToHexString(c.Recipient))}";

    private static byte[] Encode(ModelConstraint c)
    {
        List<byte> bytes = [c.Kind, (byte)c.Method.Length, .. Encoding.ASCII.GetBytes(c.Method)];
        if (c.Kind == SmartAccount.CallKindFixedData) bytes.AddRange(c.Data is null ? [0] : [(byte)c.Data.Length, .. c.Data]);
        else bytes.AddRange(CapBytes(c.Cap));
        if (c.Recipient is not null) bytes.AddRange(c.Recipient);
        return [.. bytes];
    }

    private sealed record MethodAbi(string Name, ContractParameterType[] Parameters, ContractParameterType Return);

    /// <summary>The ABI rule of the grant, written from the specification. Native tokens take transfer(from, to, amount, data).</summary>
    private static bool ModelAbi(ModelConstraint c, MethodAbi[] methods, bool nativeToken)
    {
        if (c.Kind == SmartAccount.CallKindTransferCap)
            return nativeToken || methods.Any(m => m.Name == "transfer" && m.Return == ContractParameterType.Boolean && m.Parameters is
                [ContractParameterType.Hash160, ContractParameterType.Hash160, ContractParameterType.Integer]
                or [ContractParameterType.Hash160, ContractParameterType.Hash160, ContractParameterType.Integer, ContractParameterType.Any]);
        int arity = c.Kind == SmartAccount.CallKindAmountCap || c.Data is not null ? 2 : 1;
        MethodAbi? method = methods.FirstOrDefault(m => m.Name == c.Method && m.Parameters.Length == arity && m.Return == ContractParameterType.Boolean);
        if (method is null) return false;
        return method.Parameters[0] == ContractParameterType.Hash160
            && (arity == 1 || method.Parameters[1] == (c.Kind == SmartAccount.CallKindAmountCap ? ContractParameterType.Integer : ContractParameterType.ByteArray));
    }

    // ---------------------------------------------------------------- generators

    private sealed record Scene(ModelConstraint Constraint, UInt160 Proxy, UInt160 Target, int TransferArguments);

    private static readonly string[] Methods = ["spend", "tip", "a", "Zz_9", "transfer", "withdraw_all"];

    private static ModelConstraint RandomConstraint(Rng r, bool nativeToken)
    {
        BigInteger cap = nativeToken ? r.Pick(new BigInteger[] { 1, 5, 3_00000000 })
            : r.Pick(new BigInteger[] { 1, 5, 1_000, ulong.MaxValue, (BigInteger)1 << 63 });
        return r.Next(4) switch
        {
            0 => new(SmartAccount.CallKindFixedData, r.Pick(Methods), null, 0, null),
            1 => new(SmartAccount.CallKindFixedData, r.Pick("spend", "tip"), r.Bytes(r.Pick([1, 2, 8, 64])), 0, null),
            2 => new(SmartAccount.CallKindAmountCap, r.Pick("spend", "tip", "Zz_9"), null, cap, null),
            _ => new(SmartAccount.CallKindTransferCap, "transfer", null, cap, NonZero(r)),
        };
    }

    private static byte[] NonZero(Rng r)
    {
        byte[] bytes = r.Bytes(20);
        bytes[r.Next(20)] |= 1;
        return bytes;
    }

    private static BigInteger RandomAmount(Rng r, BigInteger cap) => r.Pick(new Func<BigInteger>[]
    {
        () => BigInteger.One, () => cap, () => cap - 1, () => cap + 1, () => BigInteger.Zero, () => -1,
        () => r.Integer(64) + 1, () => r.Integer(200), () => (BigInteger)1 << 96,
    })();

    /// <summary>Builds a call. Each element is in bounds, or is chosen in or out of bounds at random.</summary>
    private static Call RandomCall(Rng r, Scene scene, bool faithful = false)
    {
        static T Choose<T>(Rng r, bool faithful, T right, T[] wrong) => faithful || r.Chance(80) ? right : r.Pick(wrong);
        ModelConstraint c = scene.Constraint;
        bool native = scene.TransferArguments == 4;
        List<Item> arguments = [new Blob(Choose(r, faithful, scene.Proxy.ToArray(), [r.Bytes(20), r.Bytes(19), r.Bytes(21)]))];
        if (c.Kind == SmartAccount.CallKindTransferCap)
            arguments.Add(new Blob(Choose(r, faithful, c.Recipient!, [r.Bytes(20), new byte[20], scene.Proxy.ToArray()])));
        if (c.Data is not null)
            arguments.Add(new Blob(Choose(r, faithful, c.Data, [r.Bytes(c.Data.Length), c.Data[..^1], [.. c.Data, 0], []])));
        if (c.Kind is SmartAccount.CallKindAmountCap or SmartAccount.CallKindTransferCap)
            arguments.Add(new Num(faithful ? r.Pick([BigInteger.One, c.Cap, r.Integer(64) % c.Cap + 1]) : RandomAmount(r, c.Cap)));
        if (c.Kind == SmartAccount.CallKindTransferCap && native) arguments.Add(new Num(0));
        if (!faithful)
        {
            if (r.Chance(10)) arguments.Insert(r.Next(arguments.Count + 1), new Num(r.Integer(8)));
            if (r.Chance(10) && arguments.Count > 1) arguments.RemoveAt(r.Next(arguments.Count));
            if (r.Chance(10)) r.Pick(new Action[] { () => arguments.Reverse(), () => (arguments[0], arguments[^1]) = (arguments[^1], arguments[0]) })();
        }
        string method = faithful || r.Chance(85) ? c.Method : r.Pick([c.Method.ToUpperInvariant(), c.Method + "x", "other", "transfer"]);
        return new Call(
            Choose(r, faithful, scene.Target.ToArray(), [r.Bytes(20), new byte[20], NativeContract.GAS.Hash.ToArray()]),
            Encoding.ASCII.GetBytes(method), [.. arguments],
            faithful ? CallFlagsAll : r.Chance(75) ? CallFlagsAll : r.Pick([CallFlagsAll - 4, CallFlagsAll - 8, BigInteger.Zero, 16, 255, -1, r.Integer(16)]));
    }

    private static readonly byte[] HotOpcodes =
        [0x00, 0x01, 0x02, 0x03, 0x04, 0x05, 0x0B, 0x0C, 0x0D, 0x10, 0x11, 0x12, 0x13, 0x15, 0x1B, 0x1C, 0x1F, 0x20, 0x21, 0x39, 0x40, 0x41, 0x45, 0x4D, 0x51, 0x62, 0xC0, 0xC2];

    private static byte[] Soup(Rng r)
    {
        byte[] soup = new byte[r.Next(90)];
        for (int i = 0; i < soup.Length; i++) soup[i] = r.Chance(70) ? r.Pick(HotOpcodes) : r.Byte();
        return soup;
    }

    /// <summary>Re-encodes one push in a longer form that pushes the same value.</summary>
    private static byte[] Padded(byte[] script, Rng r)
    {
        for (int attempt = 0; attempt < 12; attempt++)
        {
            int at = r.Next(script.Length);
            List<byte> head = [.. script[..at]], tail = [.. script[at..]];
            if (tail.Count > 0 && tail[0] is >= 0x11 and <= 0x20)
            {
                byte value = (byte)(tail[0] - 0x10);
                head.AddRange(r.Pick(new byte[][]
                {
                    [0x00, value], [0x01, value, 0], [0x02, value, 0, 0, 0], [0x03, value, 0, 0, 0, 0, 0, 0, 0], [0x04, value, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0],
                }));
                tail.RemoveAt(0);
            }
            else if (tail.Count >= 2 && tail[0] == PushData1 && tail[1] is > 0 and <= 66 && tail.Count - 2 >= tail[1])
            {
                int length = tail[1];
                head.AddRange([PushData2, (byte)length, 0, .. tail.GetRange(2, length)]);
                tail.RemoveRange(0, 2 + length);
            }
            else continue;
            return [.. head, .. tail];
        }
        return script;
    }

    private static byte[] Mutate(byte[] script, Rng r)
    {
        if (script.Length == 0) return [AssertOp];
        List<byte> bytes = [.. script];
        int at = r.Next(bytes.Count), other = r.Next(bytes.Count);
        switch (r.Next(9))
        {
            case 0: bytes[at] ^= (byte)(1 << r.Next(8)); break;
            case 1: bytes[at] = r.Pick(HotOpcodes); break;
            case 2: bytes.Insert(at, r.Pick(HotOpcodes)); break;
            case 3: bytes.RemoveAt(at); break;
            case 4: bytes.RemoveRange(at, bytes.Count - at); break;
            case 5:
                int tail = bytes.Count - at;
                if (tail > 0) bytes.AddRange(bytes.GetRange(at, Math.Min(r.Next(12) + 1, tail)));
                break;
            case 6: (bytes[at], bytes[other]) = (bytes[other], bytes[at]); break;
            case 7:
                byte[] lead = Soup(r);
                bytes = [.. lead[..r.Next(Math.Max(1, Math.Min(8, lead.Length)))], .. bytes, .. r.Pick(new byte[][] { [AssertOp], [0x21], [0x51, 0x75], [] })];
                break;
            default: bytes = [.. bytes, .. Soup(r)]; break;
        }
        return [.. bytes];
    }

    private static byte[] RandomScript(Rng r, Scene scene) => r.Next(8) switch
    {
        0 => Soup(r),
        1 => EncodeCall(RandomCall(r, scene, faithful: true)),
        2 => ScriptBuilderCall(RandomCall(r, scene)),
        3 => EncodeCall(RandomCall(r, scene)),
        4 => Mutate(EncodeCall(RandomCall(r, scene)), r),
        5 => Padded(EncodeCall(RandomCall(r, scene)), r),
        6 => Mutate(EncodeCall(RandomCall(r, scene, faithful: true)), r),
        _ => Mutate(r.Chance(50) ? Soup(r) : EncodeCall(RandomCall(r, scene)), r),
    };

    // The same call through the class every wallet uses, to compare the two encoders.
    private static byte[] ScriptBuilderCall(Call call)
    {
        using ScriptBuilder sb = new();
        foreach (Item argument in call.Arguments.Reverse())
        {
            switch (argument)
            {
                case Num n: sb.EmitPush(n.Value); break;
                case Blob b: sb.EmitPush(b.Value); break;
            }
        }
        sb.EmitPush(call.Arguments.Length);
        sb.Emit(OpCode.PACK);
        sb.EmitPush(call.Flags);
        sb.EmitPush(call.Method);
        sb.EmitPush(call.Target);
        sb.EmitSysCall(ApplicationEngine.System_Contract_Call);
        sb.Emit(OpCode.ASSERT);
        return sb.ToArray();
    }

    // ---------------------------------------------------------------- checks

    private static string Describe(Program? program) => program is null ? "not a single call"
        : $"{(program.Canonical ? "canonical" : "padded")} call {Convert.ToHexString(program.Call.Target)}.{Encoding.ASCII.GetString(program.Call.Method)}" +
          $" flags={program.Call.Flags} args=[{string.Join(", ", program.Call.Arguments.Select(a => a switch
          {
              Num n => $"int {n.Value}",
              Blob b => $"bytes {Convert.ToHexString(b.Value)}",
              _ => a.ToString() ?? "?",
          }))}]";

    private static void CheckScript(byte[] script, Scene scene, DataCache snapshot, string context)
    {
        Assert.IsTrue(SmartAccount.TryParseCallConstraint(Encode(scene.Constraint), 0, out var constraint));
        if (scene.Constraint.Kind == SmartAccount.CallKindTransferCap)
            Assert.IsTrue(SmartAccount.TryReadCallConstraint(snapshot, scene.Target, Encode(scene.Constraint), out constraint));
        bool accepted = SmartAccount.MatchesCallConstraint(
            new Transaction { Script = script, Signers = [], Attributes = [], Witnesses = [] }, scene.Proxy, scene.Target, in constraint);
        Program? program = Decode(script);
        bool allowed = program is not null && Shaped(program, scene.Constraint, scene.Proxy.ToArray(), scene.Target.ToArray(), scene.TransferArguments);
        string details = $"{context}\nconstraint={Convert.ToHexString(Encode(scene.Constraint))} kind={scene.Constraint.Kind} cap={scene.Constraint.Cap}" +
            $" method={scene.Constraint.Method} args={scene.TransferArguments}\nproxy={Convert.ToHexString(scene.Proxy.ToArray())} target={Convert.ToHexString(scene.Target.ToArray())}" +
            $"\nprogram={Describe(program)}\nscript={Convert.ToHexString(script)}";

        // An accepted script is the allowed call, uses the shortest encodings and carries nothing else.
        Assert.IsTrue(!accepted || (allowed && program!.Canonical), $"accepted a script outside the template: {details}");
        // Every shortest encoding of the allowed call is accepted.
        Assert.IsTrue(!allowed || !program!.Canonical || accepted, $"rejected the template: {details}");
        // The same call in a longer encoding is not the template.
        Assert.IsTrue(!allowed || program!.Canonical || !accepted, $"accepted a longer encoding: {details}");
    }

    [TestMethod]
    public void ConstraintEncodingAgreesWithTheModelAndIsCanonical()
    {
        Rng r = new(Seed());
        int parsed = 0;
        for (int i = 0; i < Rounds(4000); i++)
        {
            ModelConstraint model = RandomConstraint(r, r.Chance(30));
            byte[] encoded = r.Chance(55) ? Encode(model) : Mutate(Encode(model), r);
            int prefix = r.Next(4);
            byte[] stored = [.. r.Bytes(prefix), .. encoded, .. r.Bytes(r.Next(4))];
            // The constraint is the whole tail of its record, so the contract sees exactly the generated bytes.
            bool contract = SmartAccount.TryParseCallConstraint(stored.AsMemory(prefix, encoded.Length), 0, out var constraint);
            ModelConstraint? expected = ModelParse(encoded);
            Assert.AreEqual(expected is not null, contract, $"round {i} offset {prefix} constraint {Convert.ToHexString(encoded)} stored {Convert.ToHexString(stored)}");
            if (expected is null) continue;
            parsed++;
            // Whatever parses is the canonical encoding of the value it parses to.
            Assert.IsTrue(Encode(expected).AsSpan().SequenceEqual(encoded), $"non-canonical {Convert.ToHexString(encoded)}");
            Assert.AreEqual(expected.Kind, constraint.Kind);
            Assert.AreEqual(expected.Method, Encoding.ASCII.GetString(constraint.Method.Span));
            Assert.IsTrue(expected.Data is null ? constraint.FixedData.IsEmpty : constraint.FixedData.Span.SequenceEqual(expected.Data));
            Assert.AreEqual(expected.Cap, (BigInteger)constraint.MaxAmount);
            Assert.IsTrue(expected.Recipient is null || constraint.Recipient.ToArray().SequenceEqual(expected.Recipient));
        }
        Assert.IsGreaterThan(Rounds(1000), parsed);
        TestContext.WriteLine($"Constraint rounds: {Rounds(4000)}, parsed: {parsed}.");
    }

    [TestMethod]
    public void MatcherAgreesWithTheForwardModel()
    {
        Rng r = new(Seed() + 1);
        var owner = TestSignerKey.CreateEcdsa(0x71);
        var (snapshot, app, _) = DeployApp(r, ["spend:Hash160", "spend:Hash160,Integer", "tip:Hash160,ByteArray", "transfer:Hash160,Hash160,Integer"]);
        int accepted = 0, rejected = 0;
        for (int i = 0; i < Rounds(6000); i++)
        {
            bool native = r.Chance(30);
            ModelConstraint constraint = RandomConstraint(r, native);
            Scene scene = new(constraint, owner.ProxyAddress, native ? NativeContract.GAS.Hash : app.Hash, native ? 4 : 3);
            byte[] script = RandomScript(r, scene);
            CheckScript(script, scene, snapshot, $"round {i}");
            Program? program = Decode(script);
            if (program is { Canonical: true } && Shaped(program, constraint, owner.ProxyAddress.ToArray(), scene.Target.ToArray(), scene.TransferArguments)) accepted++;
            else rejected++;

            // The two encoders agree on every canonical call.
            Program? built = Decode(ScriptBuilderCall(RandomCall(r, scene)));
            if (built is { Canonical: true })
                Assert.IsTrue(ScriptBuilderCall(built.Call).AsSpan().SequenceEqual(EncodeCall(built.Call)), "the encoders disagree");
        }
        Assert.IsGreaterThan(100, accepted, "the generator must reach the accepted set");
        Assert.IsGreaterThan(1000, rejected, "the generator must reach the rejected set");
        TestContext.WriteLine($"Matcher rounds: {Rounds(6000)}, template: {accepted}, other: {rejected}.");
    }

    // ---------------------------------------------------------------- deployed applications

    private static MethodAbi ParseAbi(string text)
    {
        string[] parts = text.Split(':');
        return new MethodAbi(parts[0], parts[1].Split(',').Select(Enum.Parse<ContractParameterType>).ToArray(), ContractParameterType.Boolean);
    }

    // The body publishes its arguments as the event "a<n>" and then returns Runtime.CheckWitness(args[0]).
    private static byte[] RecordingBody(int arity)
    {
        List<byte> body = [(byte)OpCode.INITSLOT, 0, (byte)arity];
        // PACK reads the stack top first, so the arguments go on in reverse call order.
        for (int i = arity - 1; i >= 0; i--)
            body.Add((byte)((byte)OpCode.LDARG0 + i));
        body.AddRange(EncodeInt(arity));
        body.Add(Pack);
        body.AddRange(EncodeBlob(Encoding.ASCII.GetBytes("a" + arity)));
        body.Add(SysCall);
        body.AddRange(BitConverter.GetBytes(ApplicationEngine.System_Runtime_Notify));
        body.Add((byte)OpCode.LDARG0);
        body.Add(SysCall);
        body.AddRange(BitConverter.GetBytes(ApplicationEngine.System_Runtime_CheckWitness));
        body.Add((byte)OpCode.RET);
        return [.. body];
    }

    private static (DataCache Snapshot, ContractState App, MethodAbi[] Methods) DeployApp(Rng r, string[] signatures)
    {
        DataCache snapshot = CreateSnapshot();
        MethodAbi[] methods = signatures.Select(ParseAbi).ToArray();
        // Every arity gets its own entry point, because INITSLOT moves exactly as many arguments as the method takes.
        List<byte> script = [];
        Dictionary<int, int> offsets = [];
        foreach (int arity in methods.Select(m => m.Parameters.Length).Distinct())
        {
            offsets[arity] = script.Count;
            script.AddRange(RecordingBody(arity));
        }
        var manifest = TestUtils.CreateDefaultManifest();
        manifest.Abi.Events = offsets.Keys.Select(a => new ContractEventDescriptor
        {
            Name = "a" + a, Parameters = Enumerable.Range(0, a).Select(_ => new ContractParameterDefinition { Name = "p", Type = ContractParameterType.Any }).ToArray(),
        }).ToArray();
        manifest.Abi.Methods = methods.Select(m => new ContractMethodDescriptor
        {
            Name = m.Name, ReturnType = m.Return, Offset = (ushort)offsets[m.Parameters.Length],
            Parameters = m.Parameters.Select((p, j) => new ContractParameterDefinition { Name = $"p{j}", Type = p }).ToArray(),
        }).ToArray();
        var app = TestUtils.GetContract([.. script], manifest);
        snapshot.AddContract(app.Hash, app);
        return (snapshot, app, methods);
    }

    private static ContractState Token(string transfer) => DeployApp(new Rng(1), [transfer]).App;

    private static void Register(DataCache snapshot, TestSignerKey key)
    {
        snapshot.Add(StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixAccountControl, key.AccountId),
            new StorageItem(SmartAccountRecordCodec.EncodeControl(
                new AccountControlRecord(key.SchemeId, key.KeyHash, SmartAccountProtocol.ModeSingleKey, 1, 0, 0, 0))));
        snapshot.Add(StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixKeyRegistry, key.KeyHash),
            new StorageItem([key.SchemeId, .. key.PublicKey]));
    }

    // The application checks the witness again from inside its call, so the cap covers two verifications.
    private const ulong FeeCap = 5_000_000_000;

    private static ApplicationEngine Grant(DataCache snapshot, ProtocolSettings settings, TestSignerKey owner, TestSignerKey agent,
        byte mode, UInt160 target, byte[] constraint, bool signConstraint)
    {
        byte[] payload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(agent.KeyHash, mode, target, 200, FeeCap, 60, 0UL,
            mode == SmartAccountProtocol.SessionScopeBoundCall && signConstraint ? constraint : default);
        byte[] digest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
            owner.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, payload);
        return InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(3),
            args: [owner.AccountId.ToArray(), agent.KeyHash, (BigInteger)mode, target.ToArray(),
                (BigInteger)200, (BigInteger)FeeCap, constraint, (BigInteger)60, BuildSingleProofBlob(owner.Sign(digest))]);
    }

    private static Transaction SessionTransaction(ProtocolSettings settings, TestSignerKey owner, TestSignerKey agent, UInt160 target, byte[] script)
    {
        var tx = new Transaction
        {
            Nonce = (uint)(script.Length + 700), SystemFee = 1_000_000, NetworkFee = 4_000_000_000, ValidUntilBlock = 200, Attributes = [],
            Signers = [new Signer { Account = owner.ProxyAddress, Scopes = WitnessScope.CustomContracts, AllowedContracts = [target] }],
            Script = script, Witnesses = [],
        };
        byte[] digest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
            owner.AccountId, 1UL, 0UL, tx.Hash.GetSpan());
        tx.Witnesses = [new Witness { InvocationScript = PushMinimal(BuildSessionProofBlob(agent.KeyHash, agent.Sign(digest))), VerificationScript = owner.ProxyScript }];
        return tx;
    }

    /// <summary>
    /// The shared corpus holds invocation scripts built by the JavaScript SDK builder, with near misses added by hand.
    /// The native matcher must reach the recorded verdict for every one of them.
    /// </summary>
    [TestMethod]
    public void SharedCorpusReachesTheRecordedVerdict()
    {
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "bound-call-corpus.json")));
        var root = document.RootElement;
        int checkedScripts = 0;
        foreach (var entry in root.GetProperty("cases").EnumerateArray())
        {
            byte[] Hex(string field) => Convert.FromHexString(entry.GetProperty(field).GetString()!);
            byte[] script = Hex("script"), constraint = Hex("constraint");
            UInt160 proxy = new(Hex("proxyWire")), target = new(Hex("targetWire"));
            string token = entry.GetProperty("token").GetString()!, name = entry.GetProperty("name").GetString()!;
            bool accepted = entry.GetProperty("accepted").GetBoolean();
            DataCache snapshot = CreateSnapshot();
            // The corpus fixes the token addresses, so the native token is registered under its public address
            // and a deployed token under the corpus address.
            ContractState? tokenContract = token switch
            {
                "native" => NativeContract.GAS.GetContractState(SaSettings, 1),
                "deployed4" => Token("transfer:Hash160,Hash160,Integer,Any"),
                "deployed3" => Token("transfer:Hash160,Hash160,Integer"),
                _ => null,
            };
            // The snapshot already holds the native contract under its real address, so only a deployed token is added.
            if (tokenContract is not null && token is not "native") snapshot.AddContract(target, tokenContract);
            SmartAccount.CallConstraint parsed;
            bool readable = token is "native" or "deployed3" or "deployed4"
                ? SmartAccount.TryReadCallConstraint(snapshot, target, constraint, out parsed)
                : SmartAccount.TryParseCallConstraint(constraint, 0, out parsed);
            Assert.IsTrue(readable, $"{name}: every corpus constraint is well formed for its token");
            if (token is "native") Assert.AreEqual(NativeContract.GAS.Hash, target, $"{name}: native cases name the real token");
            bool actual = SmartAccount.MatchesCallConstraint(
                new Transaction { Script = script, Signers = [], Attributes = [], Witnesses = [] }, proxy, target, in parsed);
            Assert.AreEqual(accepted, actual, name);
            checkedScripts++;
        }
        Assert.AreEqual(root.GetProperty("counts").GetProperty("cases").GetInt32(), checkedScripts);
        TestContext.WriteLine($"Corpus scripts checked: {checkedScripts}.");
    }

    [TestMethod]
    public void TransferCapOnADeployedTokenWithADataArgumentCompletes()
    {
        Rng r = new(1);
        ProtocolSettings settings = SaSettings;
        var (snapshot, app, _) = DeployApp(r, ["transfer:Hash160,Hash160,Integer,Any"]);
        var owner = TestSignerKey.CreateEcdsa(0x72);
        var agent = TestSignerKey.CreateEcdsa(0x73);
        Register(snapshot, owner);
        Register(snapshot, agent);
        MintGas(snapshot, settings, owner.ProxyAddress, 100_00000000);
        byte[] recipient = NonZero(r);
        byte[] constraint = Encode(new ModelConstraint(SmartAccount.CallKindTransferCap, "transfer", null, 5, recipient));
        ApplicationEngine grant = Grant(snapshot, settings, owner, agent, SmartAccountProtocol.SessionScopeBoundCall, app.Hash, constraint, true);
        Assert.AreEqual(VMState.HALT, grant.State, grant.FaultException?.ToString());
        grant.SnapshotCache.Commit();
        byte[] script = EncodeCall(new Call(app.Hash.ToArray(), "transfer"u8.ToArray(), [new Blob(owner.ProxyAddress.ToArray()), new Blob(recipient), new Num(3), new Num(0)], CallFlagsAll));
        Transaction tx = SessionTransaction(settings, owner, agent, app.Hash, script);
        Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 100_000_000));
        using ApplicationEngine run = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(4), settings, 10_000_000_000);
        run.LoadScript(script);
        Assert.AreEqual(VMState.HALT, run.Execute(), $"{run.FaultException} notifications={run.Notifications.Count} fee={run.FeeConsumed}");
        Assert.HasCount(1, run.Notifications);
    }

    [TestMethod]
    public void GrantAndSessionUseAgreeWithTheModel()
    {
        Rng r = new(Seed() + 2);
        ProtocolSettings settings = SaSettings;
        int grants = 0, uses = 0, authorized = 0, executed = 0;
        for (int i = 0; i < Rounds(300); i++)
        {
            string[] signatures =
            [
                "spend:Hash160", "spend:Hash160,Integer", "tip:Hash160,ByteArray", "a1:Hash160",
                r.Pick(["transfer:Hash160,Hash160,Integer", "transfer:Hash160,Hash160,Integer,Any", "transfer:Hash160,Hash160,ByteArray", "transfer:Hash160,Hash160,Integer,Integer", "pay:Integer", "claim:Hash160,Array"]),
            ];
            var (snapshot, app, methods) = DeployApp(r, signatures);
            var owner = TestSignerKey.CreateEcdsa(0x72);
            var agent = TestSignerKey.CreateEcdsa(0x73);
            Register(snapshot, owner);
            Register(snapshot, agent);
            // Enough for every random transfer of the native token.
            MintGas(snapshot, settings, owner.ProxyAddress, (BigInteger)1 << 90);

            bool native = r.Chance(30);
            UInt160 target = native ? NativeContract.GAS.Hash : app.Hash;
            bool bound = r.Chance(80);
            byte mode = bound ? SmartAccountProtocol.SessionScopeBoundCall : SmartAccountProtocol.SessionScopeDirectContract;
            bool signConstraint = r.Chance(75);
            byte[] wellFormed = Encode(RandomConstraint(r, native));
            byte[] constraint = bound ? (r.Chance(70) ? wellFormed : Mutate(wellFormed, r)) : r.Chance(40) ? [] : wellFormed;
            ModelConstraint? expected = ModelParse(constraint);
            bool model = bound
                ? expected is not null && ModelAbi(expected, native ? [] : methods, native) && signConstraint
                : constraint.Length == 0;
            ApplicationEngine grant = Grant(snapshot, settings, owner, agent, mode, target, constraint, signConstraint);
            Assert.AreEqual(model, grant.State == VMState.HALT, $"grant {i} of kind {constraint.FirstOrDefault()}: {grant.FaultException}\nconstraint={Convert.ToHexString(constraint)} model={DescribeConstraint(expected)} native={native} target={Convert.ToHexString(target.ToArray())} abi=[{string.Join(" ", signatures)}]");
            if (!model || !bound) continue;
            grants++;
            grant.SnapshotCache.Commit();
            var row = (Neo.VM.Types.Array)InvokeReadOnly(snapshot, settings, "getSessionKey", owner.AccountId.ToArray(), agent.KeyHash);
            Assert.IsTrue(row![7].GetSpan().SequenceEqual(constraint), "the stored constraint is the signed bytes");

            // A deployed token whose transfer takes a data argument uses the four-argument form, like the native ones.
            Scene scene = new(expected!, owner.ProxyAddress, target, native || signatures.Contains("transfer:Hash160,Hash160,Integer,Any") ? 4 : 3);
            for (int j = 0; j < 8; j++)
            {
                byte[] script = RandomScript(r, scene);
                Program? program = Decode(script);
                bool allowed = program is { Canonical: true } && Shaped(program, expected!, owner.ProxyAddress.ToArray(), target.ToArray(), scene.TransferArguments);
                Transaction tx = SessionTransaction(settings, owner, agent, target, script);
                bool verified = tx.VerifyWitnesses(settings, snapshot, 100_000_000);
                uses++;
                Assert.AreEqual(allowed, verified, $"use {j} of grant {i}: {Convert.ToHexString(script)}");
                authorized += verified ? 1 : 0;

                // The session witness is the enforcement point: an unauthorized script never reaches execution. An
                // authorized one must execute as the allowed call when it runs under its session witness.
                if (!allowed) continue;
                using ApplicationEngine run = ApplicationEngine.Create(TriggerType.Application, tx, snapshot.CloneCache(), MakeBlock(4), settings, 10_000_000_000);
                run.LoadScript(script);
                VMState state = run.Execute();
                Assert.AreEqual(VMState.HALT, state, $"{run.FaultException}\n{Describe(program)}\n{Convert.ToHexString(script)}\ngrant {i} use {j}");
                if (native)
                {
                    // The native token reports the transfer itself: the listed recipient gains and the proxy loses exactly the amount.
                    BigInteger amount = ((Num)program!.Call.Arguments[2]).Value;
                    Assert.AreEqual(amount, NativeContract.GAS.BalanceOf(run.SnapshotCache, new UInt160(expected!.Recipient!)) - NativeContract.GAS.BalanceOf(snapshot, new UInt160(expected!.Recipient!)));
                    Assert.AreEqual(amount, NativeContract.GAS.BalanceOf(snapshot, owner.ProxyAddress) - NativeContract.GAS.BalanceOf(run.SnapshotCache, owner.ProxyAddress));
                }
                else
                {
                    Assert.HasCount(1, run.Notifications);
                    Neo.VM.Types.Array arguments = run.Notifications[0].State;
                    Assert.HasCount(program!.Call.Arguments.Length, arguments);
                    for (int k = 0; k < arguments.Count; k++)
                    {
                        Item item = program.Call.Arguments[k];
                        Assert.AreEqual(item is Num ? typeof(Neo.VM.Types.Integer) : typeof(Neo.VM.Types.ByteString), arguments[k].GetType());
                        Assert.IsTrue(item switch
                        {
                            Num n => n.Value == arguments[k].GetInteger(),
                            Blob b => b.Value.AsSpan().SequenceEqual(arguments[k].GetSpan()),
                            _ => false,
                        }, $"argument {k} of use {j} of grant {i}: expected {Describe(program)}");
                    }
                }
                executed++;
            }
        }
        Assert.IsGreaterThan(25, grants);
        Assert.IsGreaterThan(25, authorized);
        Assert.IsGreaterThan(25, executed);
        TestContext.WriteLine($"Session rounds: {Rounds(300)}, grants: {grants}, uses: {uses}, authorized: {authorized}, executed: {executed}.");
    }
}
