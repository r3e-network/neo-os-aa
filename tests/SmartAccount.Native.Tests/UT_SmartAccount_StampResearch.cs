// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class UT_SmartAccount_StampResearch
{
    private static readonly UInt128 Maximum = (UInt128)ulong.MaxValue * 3;
    private const byte ResearchType = 0;
    private static readonly Action<ApplicationEngine, StorageKey, byte[]> Write =
        typeof(Neo.SmartContract.Native.SmartAccount).GetMethod("Write", BindingFlags.Static | BindingFlags.NonPublic,
            [typeof(ApplicationEngine), typeof(StorageKey), typeof(byte[])])
            ?.CreateDelegate<Action<ApplicationEngine, StorageKey, byte[]>>()
            ?? throw new MissingMethodException("Expected SmartAccount.Write(ApplicationEngine, StorageKey, byte[])");

    private static byte[] Encode(UInt128 generation, bool compact)
    {
        if (generation > Maximum) throw new ArgumentOutOfRangeException(nameof(generation));
        Span<byte> stamp = stackalloc byte[9];
        stamp[0] = (byte)(generation >> 64);
        BinaryPrimitives.WriteUInt64BigEndian(stamp[1..], (ulong)generation);
        int start = 0;
        if (compact)
            while (start < 8 && stamp[start] == 0) start++;
        return [ResearchType, .. stamp[start..]];
    }

    private static UInt128 Decode(ReadOnlySpan<byte> row, bool compact)
    {
        if (row.Length is < 2 or > 10 || row[0] != ResearchType ||
            (compact ? row.Length > 2 && row[1] == 0 : row.Length != 10))
            throw new FormatException("Noncanonical session stamp");
        Span<byte> stamp = stackalloc byte[9];
        stamp.Clear();
        row[1..].CopyTo(stamp[(10 - row.Length)..]);
        UInt128 generation = ((UInt128)stamp[0] << 64) | BinaryPrimitives.ReadUInt64BigEndian(stamp[1..]);
        return generation <= Maximum ? generation : throw new FormatException("Session stamp exceeds the counter sum");
    }

    private static bool Store(ApplicationEngine engine, StorageKey key, UInt128 generation, bool compact)
    {
        if (engine.SnapshotCache.TryGet(key) is StorageItem item)
        {
            UInt128 previous = Decode(item.Value.Span, compact);
            if (generation < previous) throw new InvalidOperationException("Generation decreased");
            if (generation == previous) return false;
        }
        Write(engine, key, Encode(generation, compact));
        return true;
    }

    // A synthetic contract ID keeps these rows outside all native namespaces.
    private static StorageKey Key(int index)
    {
        Span<byte> key = stackalloc byte[20 + 32];
        key.Clear();
        BinaryPrimitives.WriteInt32BigEndian(key[^4..], index);
        return StorageKey.Create(int.MaxValue, 0, key);
    }

    private static ApplicationEngine Open(DataCache snapshot, long budget)
    {
        var engine = ApplicationEngine.Create(TriggerType.Application, null, snapshot, MakeBlock(2), SaSettings, budget);
        engine.LoadScript(System.Array.Empty<byte>());
        return engine;
    }

    [TestMethod]
    public void EveryWidthChargesTheExpectedPriceAndPreservesTheParentOnFailure()
    {
        var parent = CreateSnapshot(SaSettings);
        long price = NativeContract.Policy.GetStoragePrice(parent);
        Assert.IsGreaterThan(0L, price);
        foreach (bool compact in new[] { false, true })
        for (int from = 1; from <= 9; from++)
        for (int to = from; to <= 9; to++)
        {
            var key = Key((compact ? 100 : 0) + from * 10 + to);
            UInt128 start = UInt128.One << (8 * (from - 1));
            if (from == 1) start = to == 1 ? 0u : 255u;
            UInt128 end = to == from ? start + 1 : UInt128.One << (8 * (to - 1));
            if (to == 9) end = Maximum;
            int prior = compact ? from + 1 : 10;
            int next = compact ? to + 1 : 10;
            long create = (57 + prior) * price;
            long rewrite = ((prior + 3) / 4 + next - prior) * price;
            using (var insufficient = Open(parent, create - 1))
            {
                var error = Assert.ThrowsExactly<InvalidOperationException>(() => Store(insufficient, key, start, compact));
                Assert.AreEqual("Insufficient GAS.", error.Message);
                Assert.IsNull(insufficient.SnapshotCache.TryGet(key));
                Assert.IsNull(parent.TryGet(key));
            }
            using (var initial = Open(parent, create))
            {
                Assert.IsTrue(Store(initial, key, start, compact));
                Assert.IsFalse(Store(initial, key, start, compact));
                Assert.AreEqual(create, initial.FeeConsumed);
                Assert.IsNull(parent.TryGet(key));
                initial.SnapshotCache.Commit();
            }
            byte[] original = parent.TryGet(key).Value.ToArray();
            Assert.HasCount(prior, original);
            using (var insufficient = Open(parent, rewrite - 1))
            {
                var error = Assert.ThrowsExactly<InvalidOperationException>(() => Store(insufficient, key, end, compact));
                Assert.AreEqual("Insufficient GAS.", error.Message);
                Assert.AreSequenceEqual(original, insufficient.SnapshotCache.TryGet(key).Value.ToArray());
            }
            using (var exact = Open(parent, rewrite))
            {
                Assert.IsTrue(Store(exact, key, end, compact));
                Assert.IsFalse(Store(exact, key, end, compact));
                Assert.AreEqual(rewrite, exact.FeeConsumed);
                Assert.HasCount(next, exact.SnapshotCache.TryGet(key).Value.ToArray());
                Assert.ThrowsExactly<InvalidOperationException>(() => Store(exact, key, start, compact));
                Assert.AreSequenceEqual(original, parent.TryGet(key).Value.ToArray());
                exact.SnapshotCache.Commit();
            }
            Assert.AreEqual(end, Decode(parent.TryGet(key).Value.Span, compact));
        }
    }

    [TestMethod]
    public void RejectMalformedOrAmbiguousGenerations()
    {
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Encode(Maximum + 1, true));
        foreach (var row in new byte[][] { [], [0], [0, 0, 1], [1, 1], new byte[11], [0, 3, 0, 0, 0, 0, 0, 0, 0, 0] })
            Assert.ThrowsExactly<FormatException>(() => Decode(row, true));
        Assert.ThrowsExactly<FormatException>(() => Decode([0, 1], false));
        Assert.AreEqual(UInt128.Zero, Decode([0, 0], true));
        Assert.AreEqual("000100", Convert.ToHexString(Encode(256, true)));
        Assert.AreEqual("0002FFFFFFFFFFFFFFFD", Convert.ToHexString(Encode(Maximum, true)));
    }

    private const int Batch = 1024;
    private const int Samples = 24;
    private const int Warmup = 4;

    private static object CommittedHistory(DataCache root, bool compact)
    {
        var snapshot = root.CloneCache();
        var key = Key(0);
        long price = NativeContract.Policy.GetStoragePrice(snapshot);
        long total = 0, at256 = 0;
        for (uint generation = 1; generation <= 365; generation++)
        {
            using var engine = Open(snapshot, 67 * price);
            Assert.IsTrue(Store(engine, key, generation, compact));
            long expectedBytes = compact ? generation switch { 1 => 59, 256 => 2, _ => 1 }
                                         : generation == 1 ? 67 : 3;
            Assert.AreEqual(expectedBytes * price, engine.FeeConsumed);
            total += engine.FeeConsumed;
            if (generation == 256) at256 = engine.FeeConsumed;
            engine.SnapshotCache.Commit();
            Assert.AreEqual((UInt128)generation, Decode(snapshot.TryGet(key).Value.Span, compact));
        }
        Assert.IsNull(root.TryGet(key));
        return new { total, at256 };
    }

    private sealed class Measurements
    {
        public long Datoshi { get; set; }
        public double[] NsPerOp { get; } = new double[Samples];
        public double[] BytesPerOp { get; } = new double[Samples];
    }

    private static void Measure(DataCache parent, StorageKey[] keys, UInt128 after, bool compact,
        bool expectedWrite, int round, Measurements result)
    {
        using var engine = Open(parent, 10_000_000_000L);
        int count = 0;
        long initial = engine.FeeConsumed;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        foreach (StorageKey key in keys)
            if (Store(engine, key, after, compact)) count++;
        double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;

        Assert.AreEqual(expectedWrite ? Batch : 0, count);
        long total = engine.FeeConsumed - initial;
        Assert.AreEqual(0L, total % Batch);
        if (round < 0) return;
        if (round == 0) result.Datoshi = total / Batch;
        Assert.AreEqual(result.Datoshi * Batch, total);
        result.NsPerOp[round] = Math.Round(ns / Batch, 2);
        result.BytesPerOp[round] = (double)allocated / Batch;
        // The engine's child cache is deliberately never committed in timed samples.
    }

    [TestMethod]
    public void CompareNativeWritesOnIdenticalSnapshots()
    {
        var root = CreateSnapshot(SaSettings);
        var committed = new { @fixed = CommittedHistory(root, false), compact = CommittedHistory(root, true) };
        var keys = Enumerable.Range(0, Batch).Select(Key).ToArray();
        var cases = new List<object>();
        (UInt128? Before, UInt128 After)[] transitions =
        [
            (null, 1), (1, 1), (1, 2), (255, 256), (256, 257),
            (16_777_215, 16_777_216), (1, Maximum), (Maximum - 1, Maximum)
        ];
        foreach (var (before, after) in transitions)
        {
            DataCache[] parents = [root.CloneCache(), root.CloneCache()];
            Measurements[] results = [new(), new()];
            if (before.HasValue)
                for (int i = 0; i < parents.Length; i++)
                    foreach (var key in keys)
                        parents[i].Add(key, new StorageItem(Encode(before.Value, i == 1)));
            for (int round = -Warmup; round < Samples; round++)
                for (int pass = 0; pass < 2; pass++)
                {
                    int i = (round + pass) & 1;
                    Measure(parents[i], keys, after, i == 1, before != after, round, results[i]);
                }
            for (int i = 0; i < parents.Length; i++)
                foreach (var key in keys)
                {
                    var row = parents[i].TryGet(key);
                    if (before.HasValue) Assert.AreEqual(before.Value, Decode(row.Value.Span, i == 1));
                    else Assert.IsNull(row);
                }
            cases.Add(new { before = before?.ToString(), after = after.ToString(), @fixed = results[0], compact = results[1] });
        }
        string report = Environment.GetEnvironmentVariable("SA_STAMP_REPORT");
        if (string.IsNullOrEmpty(report)) return;
        var evidence = new
        {
            neoSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(typeof(ApplicationEngine).Assembly.Location))),
            runtime = RuntimeInformation.FrameworkDescription,
            architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            tieredCompilation = Environment.GetEnvironmentVariable("DOTNET_TieredCompilation"),
            storagePrice = NativeContract.Policy.GetStoragePrice(root),
            batch = Batch, samples = Samples, warmup = Warmup, committed, cases
        };
        File.WriteAllText(report, System.Text.Json.JsonSerializer.Serialize(evidence,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true }) + "\n");
    }
}
