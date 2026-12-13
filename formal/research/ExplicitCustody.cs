// Isolated regression for a 2-of-3 exit with and without prior custody rotation.
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using System;
using System.Linq;
using System.Numerics;
using VmArray = Neo.VM.Types.Array;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class ExplicitCustody
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void CompareExit(bool rotate)
    {
        var settings = SaSettings;
        var snapshot = CreateSnapshot(settings);
        var service = NativeContract.SmartAccount;
        var keys = new[] { TestSignerKey.CreateEcdsa(0x31), TestSignerKey.CreateEcdsa(0x32), TestSignerKey.CreateEcdsa(0x33) }
            .OrderBy(key => Convert.ToHexString(key.KeyHash), StringComparer.Ordinal).ToArray();
        var hashes = keys.Select(key => key.KeyHash).ToArray();
        var account = SmartAccountProtocol.ComputeThresholdGenesisAccountId(2, hashes, out _);
        var proxy = SmartAccountProtocol.CreateProxyScript(account);
        var tx = new Transaction
        {
            Nonce = 1, ValidUntilBlock = 50, SystemFee = 1_000_000_000, NetworkFee = 50_000_000, Attributes = [],
            Script = SmartAccountProtocol.BuildBootstrapPrefixScript(account),
            Signers = [new Signer { Account = proxy.ToScriptHash(), Scopes = WitnessScope.CalledByEntry }], Witnesses = []
        };
        var digest = SmartAccountProtocol.ComputeTxDigest(settings.Network, service.Hash, account, 0, 0, tx.Hash.GetSpan());
        var genesis = BuildThresholdBootstrapProofBlob(2, keys, [(keys[1], keys[1].Sign(digest)), (keys[2], keys[2].Sign(digest))]);
        tx.Witnesses = [new Witness { InvocationScript = PushMinimal(genesis), VerificationScript = proxy }];
        Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, tx.NetworkFee));
        using (var app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(1), settings, tx.SystemFee))
        {
            app.LoadScript(tx.Script);
            Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
            app.SnapshotCache.Commit();
        }

        VmArray State() => (VmArray)InvokeReadOnly(snapshot, settings, "getAccount", account.ToArray());
        Assert.AreSequenceEqual(hashes[0], State()[2].GetSpan().ToArray());
        var replacement = TestSignerKey.CreateMlDsa65(0x41);
        RegisterKeyOnChain(snapshot, settings, replacement, 2);
        const uint expiry = 100;
        byte[] Admin(ulong epoch, byte action, byte[] payload) =>
            SmartAccountProtocol.ComputeAdminDigest(settings.Network, service.Hash, account, epoch, 1, action, payload);
        byte[] Quorum(byte[] message) =>
            BuildThresholdProofBlob(keys, [(keys[1], keys[1].Sign(message)), (keys[2], keys[2].Sign(message))]);
        byte[] Rid(ulong epoch, byte[][] target) => Admin(epoch, SmartAccountProtocol.AdminActionProposeThreshold,
            SmartAccountProtocol.ComputeProposeThresholdPayloadHash(expiry, 0, target));
        var slot = StorageKey.Create(service.Id, SmartAccountProtocol.PrefixPendingThreshold, account);
        (long fee, int bytes) Propose(ulong epoch, byte[][] targets, uint height, VMState expected)
        {
            var rid = Rid(epoch, targets);
            object[] args = [account.ToArray(), (BigInteger)expiry, BigInteger.Zero, MembersParam(targets), Quorum(rid)];
            using var proposal = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(height), args: args);
            Assert.AreEqual(expected, proposal.State, proposal.FaultException?.ToString());
            if (expected == VMState.HALT)
            {
                Assert.AreSequenceEqual(rid, proposal.ResultStack.Pop().GetSpan().ToArray());
                proposal.SnapshotCache.Commit();
            }
            using ScriptBuilder script = new();
            script.EmitDynamicCall(service.Hash, "proposeThreshold", CallFlags.All, args);
            return (proposal.FeeConsumed, script.ToArray().Length);
        }

        if (rotate)
        {
            Propose(1, [hashes[0]], 3, VMState.HALT);
            var rotation = Admin(1, SmartAccountProtocol.AdminActionRotate,
                SmartAccountProtocol.ComputeRotatePayloadHash(replacement.SchemeId, replacement.KeyHash, expiry));
            using var change = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(4),
                args: [account.ToArray(), (BigInteger)replacement.SchemeId, replacement.KeyHash, (BigInteger)expiry,
                    Quorum(rotation), replacement.Sign(rotation)]);
            Assert.AreEqual(VMState.HALT, change.State, change.FaultException?.ToString());
            change.SnapshotCache.Commit();
            Assert.IsTrue(State()[8].IsNull);
            Assert.IsFalse(snapshot.Contains(slot));
        }
        ulong epoch = rotate ? 2UL : 1UL;
        var target = rotate ? replacement.KeyHash : hashes[0];
        var before = State();
        Assert.AreEqual(1, (int)before[3].GetInteger());
        Assert.AreEqual(epoch, (ulong)before[4].GetInteger());
        Assert.AreSequenceEqual(target, before[2].GetSpan().ToArray());
        Assert.AreEqual(2, (int)before[6].GetInteger());
        for (int i = 0; i < hashes.Length; i++)
            Assert.AreSequenceEqual(hashes[i], ((VmArray)before[7])[i].GetSpan().ToArray());

        Assert.IsFalse(Rid(epoch, []).AsSpan().SequenceEqual(Rid(epoch, [target])));
        Assert.IsFalse(Rid(epoch, [hashes[0]]).AsSpan().SequenceEqual(Rid(epoch, [replacement.KeyHash])));
        byte[][] expectedTargets = [target];
        Propose(epoch, [], 5, VMState.FAULT);
        Propose(epoch, [rotate ? hashes[0] : replacement.KeyHash], 5, VMState.FAULT);
        Propose(epoch, [hashes[0], hashes[1]], 5, VMState.FAULT);
        var quote = Propose(epoch, expectedTargets, 5, VMState.HALT);
        var pending = (VmArray)State()[8];
        Assert.AreSequenceEqual(Rid(epoch, expectedTargets), pending[0].GetSpan().ToArray());
        var list = (VmArray)pending[6];
        Assert.AreEqual(1, list.Count);
        Assert.AreSequenceEqual(target, list[0].GetSpan().ToArray());
        int stored = snapshot.TryGet(slot).Value.Length;
        Assert.AreEqual(93, stored);
        uint ready = (uint)pending[1].GetInteger();
        uint end = (uint)pending[2].GetInteger();
        foreach (uint height in new[] { ready - 1, end + 1, ready, end })
        {
            var child = snapshot.CloneCache();
            using var apply = InvokeNative(child, settings, "applyThreshold", persistingBlock: MakeBlock(height), args: [account.ToArray()]);
            if (height < ready || height > end)
            {
                Assert.AreEqual(VMState.FAULT, apply.State);
                continue;
            }
            Assert.AreEqual(VMState.HALT, apply.State, apply.FaultException?.ToString());
            var after = (VmArray)InvokeReadOnly(child, settings, "getAccount", account.ToArray());
            Assert.AreEqual(0, (int)after[3].GetInteger());
            Assert.AreSequenceEqual(target, after[2].GetSpan().ToArray());
            Assert.AreEqual(epoch + 1, (ulong)after[4].GetInteger());
            Assert.AreEqual(2, (int)after[5].GetInteger());
            Assert.IsTrue(after[8].IsNull);
            Assert.AreSequenceEqual(proxy.ToScriptHash().ToArray(),
                InvokeReadOnly(child, settings, "getAccountAddress", account.ToArray()).GetSpan().ToArray());
            if (height == ready)
                Console.WriteLine($"EXIT rotate={rotate} script={quote.bytes} stored={stored} proposal={quote.fee} apply={apply.FeeConsumed}");
        }
    }
}
