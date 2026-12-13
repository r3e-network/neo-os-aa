// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class UT_SmartAccount_LeaseResearch
{
    private const ulong Start = 1_765_000_000_000;
    private const ulong Day = 86_400_000;
    private const ulong Horizon = 7 * Day;
    private const long Budget = 1_000_000_000;
    private static readonly byte[] Key = new byte[52];
    private static TemporaryStorage Store => NativeContract.TemporaryStorage;
    private static StorageKey Record => new KeyBuilder(Store.Id, 1).AddLittleEndian(NativeContract.GAS.Id).Add(Key);
    private static StorageKey Index(ulong deadline) =>
        new KeyBuilder(Store.Id, 2).AddBigEndian(deadline).AddLittleEndian(NativeContract.GAS.Id).Add(Key);

    [TestMethod]
    public void CompareLeaseOverwrites()
    {
        var root = TestBlockchain.GetTestSnapshotCache();
        var storagePrice = NativeContract.Policy.GetStoragePrice(root);
        var maxTTL = NativeContract.Policy.GetTemporaryStorageMaxTTL(root);
        Assert.IsGreaterThanOrEqualTo(Horizon, maxTTL);
        var rows = new List<object>();
        foreach (var (scheme, size) in new[] { (1, 67), (4, 1986) })
        foreach (var (name, at, duration) in new[]
        {
            ("before", Day - 1, Day), ("equal", Day, Day), ("expired", Day + 1, Day),
            ("cleaned", Day + 2, Day), ("shorter", 1UL, 1UL), ("unchanged", 1UL, Day - 1)
        })
        {
            var snapshot = root.CloneCache();
            var first = new byte[size];
            var next = new byte[size];
            next[0] = 1;
            var initial = Put(snapshot, Start, Day, first);
            Assert.AreEqual((57L + size) * storagePrice / 10, initial.Storage);
            ulong oldDeadline = Start + Day;
            ulong now = Start + at;
            ulong deadline = now + duration;
            CheckRow(snapshot, oldDeadline, first);
            if (name == "cleaned") Cleanup(snapshot, oldDeadline + 1);
            bool oldPhysical = snapshot.Contains(Record);
            bool oldReadable = Read(snapshot, now, first);
            Assert.AreEqual(name != "cleaned", oldPhysical);
            Assert.AreEqual(now <= oldDeadline, oldReadable);

            Put(snapshot, now, duration, next, abort: true);
            CheckRow(snapshot, oldDeadline, oldPhysical ? first : null);
            if (deadline != oldDeadline) Assert.IsFalse(snapshot.Contains(Index(deadline)));

            var replacement = Put(snapshot, now, duration, next);
            long units = oldReadable ? (size + 3) / 4 : 57 + size;
            Assert.AreEqual(units * storagePrice / 10, replacement.Storage);
            Assert.AreEqual(initial.Total - initial.Storage, replacement.Total - replacement.Storage);
            if (deadline != oldDeadline) Assert.IsFalse(snapshot.Contains(Index(oldDeadline)));
            if (oldDeadline < deadline) Cleanup(snapshot, Math.Max(now, oldDeadline + 1));
            CheckRow(snapshot, deadline, next);
            Cleanup(snapshot, deadline);
            Assert.IsTrue(Read(snapshot, deadline, next));
            int atExpiryBytes = CheckRow(snapshot, deadline, next);
            Assert.IsFalse(Read(snapshot, deadline + 1, next));
            Cleanup(snapshot, deadline + 1);
            int afterExpiryBytes = CheckRow(snapshot, deadline, null);
            rows.Add(new
            {
                scheme, name, atMs = at, durationMs = duration, payloadBytes = size, oldPhysical, oldReadable,
                firstStorage = initial.Storage, nextStorage = replacement.Storage,
                firstTotal = initial.Total, nextTotal = replacement.Total, atExpiryBytes, afterExpiryBytes
            });
        }
        var windows = new List<object>();
        foreach (var scheme in new[] { 1, 4 })
        foreach (ulong gap in new[] { 0UL, 1UL })
            windows.Add(KeyWindow(root.CloneCache(), scheme, gap, storagePrice));
        Assert.IsFalse(root.Contains(Record));
        string output = Environment.GetEnvironmentVariable("SA_LEASE_REPORT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            var report = new { runtime = RuntimeInformation.FrameworkDescription, storagePrice, maxTTL, rows, windows };
            File.WriteAllText(output, System.Text.Json.JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
        }
    }

    // Storage costs only. The permanent value has a type, one-byte generation,
    // 33 bytes of session parameters and an independent millisecond deadline.
    private static object KeyWindow(DataCache snapshot, int scheme, ulong gap, long price)
    {
        const ulong duration = Day / 2;
        var method = typeof(Neo.SmartContract.Native.SmartAccount)
            .GetMethod("Write", BindingFlags.NonPublic | BindingFlags.Static,
                [typeof(ApplicationEngine), typeof(StorageKey), typeof(byte[])]);
        Assert.IsNotNull(method, "Expected SmartAccount.Write(ApplicationEngine, StorageKey, byte[])");
        var write = method.CreateDelegate<Action<ApplicationEngine, StorageKey, byte[]>>();
        var slot = StorageKey.Create(int.MaxValue, 0, Key);
        var tagged = new byte[scheme == 4 ? 1953 : 34];
        tagged[0] = (byte)scheme;
        var lease = Put(snapshot, Start, Horizon, tagged);
        long cumulative = lease.Storage;
        Assert.AreEqual((57 + tagged.Length) * price / 10, lease.Storage);
        int temporary = CheckRow(snapshot, Start + Horizon, tagged);
        var grants = new List<object>();
        for (byte generation = 1; generation <= 7; generation++)
        {
            ulong atMs = (ulong)(generation - 1) * (duration + gap);
            ulong untilMs = atMs + duration;
            Assert.IsLessThanOrEqualTo(Horizon, untilMs);
            Assert.IsTrue(Read(snapshot, Start + atMs, tagged, out long readTotal));
            var row = new byte[43];
            row[1] = generation;
            BinaryPrimitives.WriteUInt64LittleEndian(row.AsSpan(35), Start + untilMs);
            using var engine = ApplicationEngine.Create(TriggerType.Application, null, snapshot,
                MakeBlock(2, Start + atMs), TestProtocolSettings.Default, Budget);
            engine.LoadScript(Array.Empty<byte>());
            write(engine, slot, row);
            engine.SnapshotCache.Commit();
            long writeFee = engine.FeeConsumed;
            Assert.AreEqual((generation == 1 ? 100 : 11) * price, writeFee);
            Assert.AreSequenceEqual(row, snapshot.TryGet(slot).Value.ToArray());
            cumulative += writeFee;
            grants.Add(new { atMs, untilMs, writeFee, cumulativeStorage = cumulative, readTotal });
        }
        ulong last = BinaryPrimitives.ReadUInt64LittleEndian(snapshot.TryGet(slot).Value.Span[35..]);
        Assert.IsLessThan(Start + Horizon, last);
        Assert.IsTrue(Read(snapshot, last + 1, tagged));
        Assert.IsTrue(Read(snapshot, Start + Horizon, tagged));
        Cleanup(snapshot, Start + Horizon + 1);
        CheckRow(snapshot, Start + Horizon, null);
        int retainedBytes = sizeof(int) + slot.Key.Length + snapshot.TryGet(slot).Value.Length;
        Assert.AreEqual(100, retainedBytes);
        return new { scheme, gap, keyStorage = lease.Storage, liveBytes = temporary + retainedBytes, retainedBytes, grants };
    }

    private static int CheckRow(DataCache snapshot, ulong deadline, byte[] value)
    {
        var row = snapshot.TryGet(Record);
        var index = snapshot.TryGet(Index(deadline));
        if (value is null)
        {
            Assert.IsNull(row);
            Assert.IsNull(index);
            return 0;
        }
        Assert.IsNotNull(row);
        Assert.IsNotNull(index);
        Assert.AreEqual(deadline, BinaryPrimitives.ReadUInt64BigEndian(row.Value.Span));
        Assert.AreSequenceEqual(value, row.Value[8..].ToArray());
        return 2 * sizeof(int) + Record.Key.Length + row.Value.Length + Index(deadline).Key.Length + index.Value.Length;
    }

    private static void Load(ApplicationEngine engine, ScriptBuilder script)
    {
        engine.LoadScript(script.ToArray());
        var state = engine.CurrentContext!.GetState<ExecutionContextState>();
        state.NativeCallingScriptHash = NativeContract.GAS.Hash;
        state.ScriptHash = NativeContract.GAS.Hash;
    }

    private static (long Storage, long Total) Put(DataCache snapshot, ulong now, ulong duration, byte[] value, bool abort = false)
    {
        var child = snapshot.CloneCache();
        using var engine = ApplicationEngine.Create(TriggerType.Application, null, child, MakeBlock(2, now), TestProtocolSettings.Default, Budget);
        long quote = Store.CalculateStoragePrice(engine, Record.Key, value, duration, out _);
        using var script = new ScriptBuilder();
        script.EmitDynamicCall(Store.Hash, "put", Key, value, now + duration);
        if (abort) script.Emit(OpCode.ABORT);
        Load(engine, script);
        var state = engine.Execute();
        if (abort)
        {
            Assert.AreEqual(VMState.FAULT, state);
            Assert.IsTrue(engine.FaultException!.Message.Contains("ABORT", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            Assert.AreEqual(VMState.HALT, state, engine.FaultException?.ToString());
            child.Commit();
        }
        return (quote, engine.FeeConsumed);
    }

    private static bool Read(DataCache snapshot, ulong now, byte[] expected) => Read(snapshot, now, expected, out _);

    private static bool Read(DataCache snapshot, ulong now, byte[] expected, out long fee)
    {
        using var engine = ApplicationEngine.Create(TriggerType.Application, null, snapshot, MakeBlock(2, now), TestProtocolSettings.Default, Budget);
        using var script = new ScriptBuilder();
        script.EmitDynamicCall(Store.Hash, "get", Key);
        Load(engine, script);
        Assert.AreEqual(VMState.HALT, engine.Execute(), engine.FaultException?.ToString());
        fee = engine.FeeConsumed;
        var result = engine.ResultStack.Pop();
        if (result.IsNull) return false;
        Assert.AreSequenceEqual(expected, result.GetSpan().ToArray());
        return true;
    }

    private static void Cleanup(DataCache snapshot, ulong now)
    {
        using var engine = ApplicationEngine.Create(TriggerType.PostPersist, null, snapshot, MakeBlock(2, now), TestProtocolSettings.Default, Budget);
        using var script = new ScriptBuilder();
        script.EmitSysCall(ApplicationEngine.System_Contract_NativePostPersist);
        engine.LoadScript(script.ToArray());
        Assert.AreEqual(VMState.HALT, engine.Execute(), engine.FaultException?.ToString());
    }
}
