// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license. Isolated VM measurement only.
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Network.P2P;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Manifest;
using Neo.SmartContract.Native;
using Neo.UnitTests.Extensions;
using Neo.VM;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class LeaseLayoutExperiment
{
    private const ulong Start = 1_765_000_000_000;
    private const ulong Period = 43_200_000;
    private const ulong Horizon = Start + 14 * Period;
    private const long Budget = 1_000_000_000;
    private const int ProbeId = 7210;
    private TestSignerKey Owner { get; set; }
    private readonly List<Receipt> _receipts = new();
    private static readonly UInt160 Target = NativeContract.GAS.Hash;
    private static readonly UInt160 Smart = NativeContract.SmartAccount.Hash;
    private sealed record Receipt(int bytes, long network, long system);

    [TestMethod]
    public void MeasureSignedTransactions()
    {
        string dir = Environment.GetEnvironmentVariable("SA_LAYOUT_DIR");
        Assert.IsFalse(string.IsNullOrEmpty(dir));
        string source = File.ReadAllText(Environment.GetEnvironmentVariable("SA_LAYOUT_SOURCE")).Replace("\r\n", "\n");
        var nef = NefFile.Parse(File.ReadAllBytes(Path.Combine(dir, "LeaseLayoutProbe.nef")));
        var contract = new ContractState
        {
            Id = ProbeId, Hash = nef.Script.ToArray().ToScriptHash(), Nef = nef,
            Manifest = ContractManifest.Parse(File.ReadAllBytes(Path.Combine(dir, "LeaseLayoutProbe.manifest.json")))
        };
        var root = CreateSnapshot(SaSettings);
        root.AddContract(contract.Hash, contract);
        (List<object> baseline, List<object> series, Receipt[] receipts) Run(TestSignerKey signer)
        {
            Owner = signer;
            _receipts.Clear();
            var snapshot = root.CloneCache();
            BootstrapAccountOnChain(snapshot, SaSettings, Owner);
            var series = new List<object>();
            var baseline = new List<object>();
            foreach (var session in new[] { TestSignerKey.CreateEcdsa(0x29), TestSignerKey.CreateMlDsa65(0x2A) })
            {
                baseline.Add(Baseline(snapshot.CloneCache(), session, false));
                baseline.Add(Baseline(snapshot.CloneCache(), session, true));
                foreach (ulong gap in new[] { 0UL, 1UL })
                for (int layout = 1; layout <= 3; layout++)
                    series.Add(Window(snapshot.CloneCache(), contract.Hash, session, layout, gap));
            }
            return (baseline, series, _receipts.ToArray());
        }
        var ec = Run(TestSignerKey.CreateEcdsa(0x28));
        var pq = Run(TestSignerKey.CreateMlDsa65(0x28));
        Assert.HasCount(240, ec.receipts);
        Assert.HasCount(ec.receipts.Length, pq.receipts);
        var differences = pq.receipts.Zip(ec.receipts, (a, b) => new
        {
            compared = ec.receipts.Length, extraBytes = a.bytes - b.bytes,
            extraNetwork = a.network - b.network, extraSystem = a.system - b.system
        }).Distinct().ToArray();
        Assert.HasCount(1, differences);
        Assert.AreEqual(0L, differences[0].extraSystem);
        var report = new
        {
            sourceHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source))),
            compiler = nef.Compiler, storagePrice = NativeContract.Policy.GetStoragePrice(root),
            maxTTL = NativeContract.Policy.GetTemporaryStorageMaxTTL(root),
            feePerByte = NativeContract.Policy.GetFeePerByte(root), pqOwner = differences[0], ec.baseline, ec.series
        };
        File.WriteAllText(Path.Combine(dir, "layouts.json"), System.Text.Json.JsonSerializer.Serialize(report,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    private static byte[] Call(UInt160 contract, string method, params object[] args)
    {
        using var script = new ScriptBuilder();
        script.EmitDynamicCall(contract, method, args);
        return script.ToArray();
    }

    private Transaction Signed(byte[] script, uint nonce, long network, long system)
    {
        var tx = new Transaction
        {
            Nonce = nonce, ValidUntilBlock = 100, NetworkFee = network, SystemFee = system,
            Attributes = [], Witnesses = [], Script = script, Signers = [new Signer
                { Account = Owner.ProxyAddress, Scopes = WitnessScope.CalledByEntry }]
        };
        tx.Witnesses = [PaymentWitness(Owner, SaSettings, tx)];
        return tx;
    }

    // Recreate the transaction after sizing so neither the hash nor the witness
    // can be carried over from the provisional fee calculation.
    private Receipt Measure(DataCache snapshot, ulong at, byte[] script, uint nonce,
        Action<ApplicationEngine> check = null, int repetitions = 1)
    {
        script = Enumerable.Repeat(script, repetitions).SelectMany(part => part).ToArray();
        long Execute(Transaction tx, bool commit)
        {
            var child = snapshot.CloneCache();
            using var app = ApplicationEngine.Create(TriggerType.Application, tx, child, MakeBlock(2, at), SaSettings, tx.SystemFee);
            app.LoadScript(script);
            Assert.AreEqual(VMState.HALT, app.Execute(), $"nonce={nonce}, at={at}, {app.FaultException}");
            if (check != null)
            {
                for (int i = 0; i < repetitions; i++) check(app);
                Assert.AreEqual(0, app.ResultStack.Count);
            }
            if (commit) child.Commit();
            return app.FeeConsumed;
        }
        var draft = Signed(script, nonce, 0, Budget);
        long network = Neo.Wallets.Helper.CalculateNetworkFee(draft, snapshot, SaSettings);
        long system = Execute(draft, false);
        var final = Signed(script, nonce, network, system);
        Assert.AreEqual(network, Neo.Wallets.Helper.CalculateNetworkFee(final, snapshot, SaSettings));
        Assert.IsTrue(final.VerifyWitnesses(SaSettings, snapshot, network));
        Assert.AreEqual(system, Execute(final, true));
        Assert.HasCount(final.Size, final.ToArray());
        var receipt = new Receipt(final.Size, network, system);
        _receipts.Add(receipt);
        return receipt;
    }

    private object Baseline(DataCache snapshot, TestSignerKey session, bool registered)
    {
        if (registered) RegisterKeyOnChain(snapshot, SaSettings, session);
        var rows = new List<Receipt>();
        var advance = new List<Receipt>();
        for (uint i = 0; i < 7; i++)
        {
            ulong at = Start + i * Period;
            if (i != 0)
                advance.Add(Measure(snapshot, at, Call(Smart, "revokeAllSessions", Owner.AccountId, 90, Array.Empty<byte>()), 10 * i));
            using var script = new ScriptBuilder();
            script.EmitPush(Array.Empty<byte>()).EmitPush(90).EmitPush(Array.Empty<byte>()).EmitPush(Budget).EmitPush(150).EmitPush(Target).EmitPush(1);
            if (i == 0 && !registered)
                script.EmitDynamicCall(Smart, "registerKey", session.SchemeId, session.PublicKey);
            else script.EmitPush(session.KeyHash);
            script.EmitPush(Owner.AccountId).EmitPush(9).Emit(OpCode.PACK).EmitPush(CallFlags.All)
                .EmitPush("grantSessionKey").EmitPush(Smart).EmitSysCall(ApplicationEngine.System_Contract_Call);
            rows.Add(Measure(snapshot, at, script.ToArray(), 10 * i + 1));
        }
        byte[] query = [.. Call(Smart, "getSessionKey", Owner.AccountId, session.KeyHash),
            .. Call(Smart, "getKey", session.KeyHash)];
        void Verify(ApplicationEngine app)
        {
            var key = (Neo.VM.Types.Array)app.ResultStack.Pop();
            var terms = (Neo.VM.Types.Array)app.ResultStack.Pop();
            Assert.AreEqual(session.SchemeId, (byte)key[0].GetInteger());
            Assert.AreSequenceEqual(session.PublicKey, key[1].GetSpan().ToArray());
            Assert.AreEqual(150, (int)terms[0].GetInteger());
            Assert.AreSequenceEqual(Target.ToArray(), terms[1].GetSpan().ToArray());
            Assert.AreEqual(Budget, (long)terms[5].GetInteger());
            Assert.AreEqual(6, (int)terms[6].GetInteger());
        }
        var read = Measure(snapshot, Start + 6 * Period, query, 62, Verify);
        var batch = Measure(snapshot, Start + 6 * Period, query, 63, Verify, 8);
        return new { scheme = session.SchemeId, registered, rows, advance, read, batch, grantTotal = rows.Sum(x => x.network + x.system) };
    }

    private object Window(DataCache snapshot, UInt160 probe, TestSignerKey session, int layout, ulong gap)
    {
        byte[] tagged = [session.SchemeId, .. session.PublicKey];
        byte[] terms = new byte[33];
        terms[0] = 1;
        BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(1), 150);
        Target.ToArray().CopyTo(terms, 5);
        BinaryPrimitives.WriteUInt64LittleEndian(terms.AsSpan(25), Budget);
        var rows = new List<object>();
        long grantTotal = 0, readTotal = 0;
        ulong last = 0;
        byte[] payload = [.. terms, .. tagged];
        void Verify(ApplicationEngine app) => Assert.AreSequenceEqual(payload, app.ResultStack.Pop().GetSpan().ToArray());
        byte[] Read(uint generation) => Call(probe, "read", Owner.ProxyAddress, session.KeyHash, generation);
        for (uint i = 0; i < 7; i++)
        {
            ulong atMs = i * (Period + gap);
            ulong at = Start + atMs;
            last = at + Period;
            var material = layout == 1 || i == 0 ? tagged : session.KeyHash;
            byte[] Grant(ulong end) => Call(probe, "grant", layout, Owner.ProxyAddress, material, terms, end, Horizon, i + 1);
            if (i == 0)
            {
                Check(snapshot, at, Grant(at), null);
                Check(snapshot, at, Grant(Horizon + 1), null);
                Assert.AreEqual(0, CountBytes(snapshot));
            }
            var grant = Measure(snapshot, at, Grant(last), 10 * i + 1);
            var read = Measure(snapshot, at, Read(i + 1), 10 * i + 2, Verify);
            rows.Add(new { atMs, grant, read });
            grantTotal += grant.network + grant.system;
            readTotal += read.network + read.system;
            Check(snapshot, at, Grant(last), null);
            Check(snapshot, at, Read(i), []);
            Check(snapshot, last, Read(i + 1), payload);
            Check(snapshot, last + 1, Read(i + 1), []);
        }
        var batch = Measure(snapshot, last - Period, Read(7), 63, Verify, 8);
        int live = CountBytes(snapshot);
        Cleanup(snapshot, last + 1);
        int interim = CountBytes(snapshot);
        Cleanup(snapshot, Horizon + 1);
        int clean = CountBytes(snapshot);
        Assert.AreEqual(layout == 2 ? 100 : 59, clean);
        return new { scheme = session.SchemeId, gap, layout, live, interim, clean, rows, batch, grantTotal, readTotal };
    }

    private static int CountBytes(DataCache snapshot)
    {
        int bytes = 0;
        foreach (int id in new[] { ProbeId, NativeContract.TemporaryStorage.Id })
        foreach (var (key, value) in snapshot.Find(BitConverter.GetBytes(id)))
            bytes += sizeof(int) + key.Key.Length + value.Value.Length;
        return bytes;
    }

    private void Check(DataCache snapshot, ulong at, byte[] script, byte[] expected)
    {
        // Sign the same owner-authorized entry even when the operation should fail.
        var tx = Signed(script, 0, Budget, Budget);
        using var app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot.CloneCache(), MakeBlock(2, at), SaSettings, Budget);
        app.LoadScript(script);
        var state = app.Execute();
        if (expected == null) Assert.AreEqual(VMState.FAULT, state);
        else
        {
            Assert.AreEqual(VMState.HALT, state, app.FaultException?.ToString());
            Assert.AreSequenceEqual(expected, app.ResultStack.Pop().GetSpan().ToArray());
        }
    }

    private static void Cleanup(DataCache snapshot, ulong at)
    {
        using var app = ApplicationEngine.Create(TriggerType.PostPersist, null, snapshot, MakeBlock(2, at), SaSettings, Budget);
        using var script = new ScriptBuilder();
        script.EmitSysCall(ApplicationEngine.System_Contract_NativePostPersist);
        app.LoadScript(script.ToArray());
        Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
    }
}
