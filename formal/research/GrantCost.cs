// Local protocol review. Compile only through GrantCost.targets.
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Network.P2P;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VmArray = Neo.VM.Types.Array;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class GrantCost
{
    private sealed record Quote(int bytes, int script, long network, long system, string[] events);

    [TestMethod]
    public void ComparePlannedRenewal()
    {
        var rows = new List<object>();
        var root = CreateSnapshot(SaSettings);
        var info = (VmArray)InvokeReadOnly(root, SaSettings, "getProtocolInfo");
        Assert.HasCount(9, info);
        Assert.AreEqual(NativeContract.Policy.GetStoragePrice(root), (uint)info[7].GetInteger());
        Assert.AreEqual(32768, (int)info[8].GetInteger());
        var session = TestSignerKey.CreateMlDsa65(0x2A);
        RegisterKeyOnChain(root, SaSettings, session);
        int before = 0, after = 0;
        foreach (var owner in new[] { TestSignerKey.CreateEcdsa(0x28), TestSignerKey.CreateMlDsa65(0x28) })
        {
            var snapshot = root.CloneCache();
            VmArray Account(DataCache db) => (VmArray)InvokeReadOnly(db, SaSettings, "getAccount", owner.AccountId);
            VmArray Session(DataCache db) => (VmArray)InvokeReadOnly(db, SaSettings, "getSessionKey", owner.AccountId, session.KeyHash);
            before = Account(snapshot).Count;
            BootstrapAccountOnChain(snapshot, SaSettings, owner);
            after = Account(snapshot).Count;
            Assert.AreEqual(10, before);
            Assert.AreEqual(10, after);

            byte[] Grant(uint end) => Call("grantSessionKey", owner.AccountId, session.KeyHash,
                1, NativeContract.GAS.Hash, end, 1_000_000_000L, Array.Empty<byte>(), 90, Array.Empty<byte>());
            var revoke = Call("revokeAllSessions", owner.AccountId, 90, Array.Empty<byte>());
            var grant = Grant(150);
            Measure(snapshot, owner, Grant(140), 1);
            var pair = snapshot.CloneCache();
            var batch = snapshot.CloneCache();
            var first = Measure(pair, owner, revoke, 2);
            var second = Measure(pair, owner, grant, 3);
            var combined = Measure(batch, owner, [.. revoke, .. grant], 4);
            string[] events = [.. first.events, .. second.events];
            Assert.AreSequenceEqual(new[] { "AllSessionsRevoked", "SessionKeyGranted" }, events);
            Assert.AreSequenceEqual(events, combined.events);
            Assert.IsLessThan(first.network + second.network, combined.network);
            Assert.AreEqual(1, (int)Account(pair)[9].GetInteger());
            Assert.AreEqual(1, (int)Account(batch)[9].GetInteger());
            var one = Session(pair);
            var two = Session(batch);
            Assert.HasCount(7, one);
            Assert.HasCount(7, two);
            for (int i = 0; i < one.Count; i++)
                Assert.AreSequenceEqual(one[i].GetSpan().ToArray(), two[i].GetSpan().ToArray());
            Assert.AreEqual(150, (int)two[0].GetInteger());
            int sessionEpoch = (int)two[6].GetInteger();
            Assert.AreEqual(1, sessionEpoch);

            // The second action is out of its allowed time window. Discard the failed VM snapshot.
            var failure = Signed(owner, [.. revoke, .. Grant(2)], 5, 50_000_000, 100_000_000);
            Assert.IsTrue(failure.VerifyWitnesses(SaSettings, snapshot, failure.NetworkFee));
            using var app = ApplicationEngine.Create(TriggerType.Application, failure, snapshot.CloneCache(),
                MakeBlock(2), SaSettings, failure.SystemFee);
            app.LoadScript(failure.Script);
            Assert.AreEqual(VMState.FAULT, app.Execute());
            Assert.AreEqual(0, (int)Account(snapshot)[9].GetInteger());
            Assert.AreEqual(140, (int)Session(snapshot)[0].GetInteger());
            rows.Add(new { owner = owner.SchemeId, first, second, combined, events, sessionEpoch });
        }
        var discovery = new { protocol = info.Count, accountBefore = before, accountAfter = after,
            storagePrice = (long)info[7].GetInteger(), baseCpu = (long)info[8].GetInteger() };
        string path = Environment.GetEnvironmentVariable("SA_REVIEW_OUTPUT");
        if (!string.IsNullOrWhiteSpace(path))
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new { discovery, rows },
                new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    private static byte[] Call(string method, params object[] args)
    {
        using var builder = new ScriptBuilder();
        builder.EmitDynamicCall(NativeContract.SmartAccount.Hash, method, args);
        return builder.ToArray();
    }

    private static Transaction Signed(TestSignerKey owner, byte[] script, uint nonce, long network, long system)
    {
        var tx = new Transaction
        {
            Nonce = nonce, ValidUntilBlock = 90, NetworkFee = network, SystemFee = system,
            Attributes = [], Witnesses = [], Script = script,
            Signers = [new Signer { Account = owner.ProxyAddress, Scopes = WitnessScope.CalledByEntry }]
        };
        tx.Witnesses = [PaymentWitness(owner, SaSettings, tx)];
        return tx;
    }

    private static Quote Measure(DataCache parent, TestSignerKey owner, byte[] script, uint nonce)
    {
        Quote Execute(Transaction tx, bool commit)
        {
            var child = parent.CloneCache();
            using var engine = ApplicationEngine.Create(TriggerType.Application, tx, child, MakeBlock(2), SaSettings, tx.SystemFee);
            engine.LoadScript(script);
            Assert.AreEqual(VMState.HALT, engine.Execute(), engine.FaultException?.ToString());
            if (commit) child.Commit();
            return new Quote(tx.ToArray().Length, script.Length, tx.NetworkFee, engine.FeeConsumed,
                engine.Notifications.Select(e => e.EventName).ToArray());
        }
        var draft = Signed(owner, script, nonce, 0, 100_000_000);
        long network = Neo.Wallets.Helper.CalculateNetworkFee(draft, parent, SaSettings);
        long system = Execute(draft, false).system;
        var final = Signed(owner, script, nonce, network, system);
        Assert.AreEqual(network, Neo.Wallets.Helper.CalculateNetworkFee(final, parent, SaSettings));
        Assert.IsTrue(final.VerifyWitnesses(SaSettings, parent, network));
        var result = Execute(final, true);
        Assert.AreEqual(system, result.system);
        return result;
    }
}
