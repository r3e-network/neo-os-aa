// This suite only runs when explicitly imported with Experiment.targets.
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Cryptography;
using Neo.Extensions;
using Neo.Ledger;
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
using System.Numerics;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;
using P = Neo.SmartContract.Native.SmartAccountProtocol;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class GenesisReferences
{
    private const uint H = 3;
    private const long Budget = 3_000_000_000L;
    private const byte CurrentBlock = 12; // LedgerContract.Prefix_CurrentBlock
    private sealed record Cost(int bytes, int invocation, long network, long system, long verification, string[] events);

    private sealed record Group(byte M, TestSignerKey[] Keys)
    {
        internal UInt160 Id => P.ComputeThresholdGenesisAccountId(M, Keys.Select(k => k.KeyHash).ToArray(), out _);
        internal UInt160 Address => P.GetAccountAddress(Id);
        internal TestSignerKey[] Large => Keys.Where(k => k.PublicKey.Length > 33).ToArray();

        internal Transaction Opening(int count, long network, long system, bool payment = false, bool check = false)
        {
            using var guard = new ScriptBuilder();
            guard.EmitPush(Address.ToArray());
            guard.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness);
            guard.Emit(OpCode.ASSERT);
            byte[] script = payment ? guard.ToArray() : P.BuildBootstrapPrefixScript(Id);
            if (check) script = [.. script, .. guard.ToArray(), .. guard.ToArray()];
            var tx = Unsigned(Address, script, network, system);
            var digest = P.ComputeTxDigest(SaSettings.Network, NativeContract.SmartAccount.Hash, Id,
                payment ? 1UL : 0UL, payment ? 1UL : 0UL, tx.Hash.GetSpan());
            var signatures = Keys.Take(M).Select(key => (key, key.Sign(digest))).ToArray();
            byte[] proof = payment ? BuildThresholdProofBlob(Keys, signatures)
                : BuildThresholdBootstrapProofBlob(M, Keys, signatures);
            if (count > 0)
            {
                var refs = Large.Take(count).ToHashSet();
                var result = new List<byte>(proof[..3]);
                int offset = 3;
                foreach (var key in Keys)
                {
                    int end = offset + 1 + key.PublicKey.Length;
                    if (refs.Contains(key)) result.AddRange([0, key.SchemeId, .. key.KeyHash]);
                    else result.AddRange(proof[offset..end]);
                    offset = end;
                }
                result.AddRange(proof[offset..]);
                proof = result.ToArray();
            }
            tx.Witnesses = [new Witness { VerificationScript = P.CreateProxyScript(Id), InvocationScript = PushMinimal(proof) }];
            return tx;
        }
    }

    private static Group Roster(byte m, int n, bool mixed = false)
    {
        var keys = Enumerable.Range(1, n).Select(i => mixed && i == 1
            ? TestSignerKey.CreateEcdsa((byte)i) : TestSignerKey.CreateMlDsa65((byte)i)).ToArray();
        Array.Sort(keys, (a, b) => a.KeyHash.AsSpan().SequenceCompareTo(b.KeyHash));
        return new Group(m, keys);
    }

    private static Transaction Unsigned(UInt160 address, byte[] script, long network, long system) => new()
    {
        Nonce = 11, NetworkFee = network, SystemFee = system, ValidUntilBlock = 40, Script = script,
        Attributes = [], Witnesses = [], Signers = [new Signer { Account = address, Scopes = WitnessScope.CalledByEntry }]
    };

    private static void SetParent(DataCache db, uint index)
    {
        var slot = StorageKey.Create(NativeContract.Ledger.Id, CurrentBlock);
        db.GetAndChange(slot, () => new StorageItem(new HashIndexState())).GetInteroperable<HashIndexState>().Index = index;
        Assert.AreEqual(index, NativeContract.Ledger.CurrentIndex(db));
    }

    private static DataCache Parent(Group group, int registered = 0, uint height = H)
    {
        var db = CreateSnapshot(SaSettings);
        MintGas(db, SaSettings, group.Address, 10_000_000_000L);
        Assert.AreEqual((BigInteger)10_000_000_000L, NativeContract.GAS.BalanceOf(db, group.Address));
        foreach (var key in group.Large.Take(registered)) RegisterKeyOnChain(db, SaSettings, key);
        SetParent(db, height - 1);
        return db;
    }

    private static bool BlockCheck(DataCache parent, params Transaction[] transactions)
    {
        var block = MakeBlock(NativeContract.Ledger.CurrentIndex(parent) + 1);
        Assert.AreEqual(0u, block.Version);
        block.Header.PrevHash = NativeContract.Ledger.CurrentHash(parent);
        block.Transactions = transactions;
        block.Header.MerkleRoot = MerkleTree.ComputeRoot(transactions.Select(tx => tx.Hash).ToArray());
        return block.VerifyTransactionsAgainstParent(SaSettings, parent);
    }

    private static long Run(DataCache parent, Transaction tx, bool commit, out string[] events, bool valid = true)
    {
        var child = parent.CloneCache();
        using var vm = ApplicationEngine.Create(TriggerType.Application, tx, child,
            MakeBlock(NativeContract.Ledger.CurrentIndex(parent) + 1), SaSettings, tx.SystemFee);
        vm.LoadScript(tx.Script);
        Assert.AreEqual(valid ? VMState.HALT : VMState.FAULT, vm.Execute(), vm.FaultException?.ToString());
        events = vm.Notifications.Select(e => e.EventName).ToArray();
        if (commit) child.Commit();
        return vm.FeeConsumed;
    }

    private static (Cost cost, Transaction tx) Price(DataCache parent, Func<long, long, Transaction> sign)
    {
        var draft = sign(0, Budget);
        long network = Neo.Wallets.Helper.CalculateNetworkFee(draft, parent, SaSettings);
        long system = Run(parent, draft, false, out _);
        var tx = sign(network, system);
        Assert.AreEqual((byte)0, tx.Version);
        long verification = network - tx.Size * NativeContract.Policy.GetFeePerByte(parent);
        Assert.AreEqual(network, Neo.Wallets.Helper.CalculateNetworkFee(tx, parent, SaSettings));
        Assert.IsFalse(tx.VerifyWitnesses(SaSettings, parent, verification - 1));
        Assert.IsTrue(tx.VerifyWitnesses(SaSettings, parent, verification));
        Assert.AreEqual(VerifyResult.Succeed, tx.Verify(SaSettings, parent, new TransactionVerificationContext(), []));
        Assert.IsTrue(BlockCheck(parent, tx));
        Assert.AreEqual(system, Run(parent, tx, true, out var events));
        return (new Cost(tx.ToArray().Length, tx.Witnesses[0].InvocationScript.Length, network, system, verification, events), tx);
    }

    private static (Cost cost, Transaction tx) Register(DataCache db, TestSignerKey payer, TestSignerKey[] keys)
    {
        using var builder = new ScriptBuilder();
        foreach (var key in keys)
        {
            builder.EmitDynamicCall(NativeContract.SmartAccount.Hash, "registerKey", (BigInteger)key.SchemeId, key.PublicKey);
            builder.Emit(OpCode.DROP);
        }
        return Price(db, (network, system) =>
        {
            var tx = Unsigned(payer.ProxyAddress, builder.ToArray(), network, system);
            tx.Witnesses = [PaymentWitness(payer, SaSettings, tx)];
            return tx;
        });
    }

    private static object[] NewAccountCosts()
    {
        const long sampleLimit = 2_000_000_000; // 20 GAS per-block example policy
        var group = Roster(10, 10);
        var payer = TestSignerKey.CreateEcdsa(0x35);
        var root = Parent(group);
        BootstrapAccountOnChain(root, SaSettings, payer);
        MintGas(root, SaSettings, payer.ProxyAddress, 10_000_000_000L);
        var cases = new List<object>();
        for (int k = 0; k <= group.Keys.Length; k++)
        {
            var db = root.CloneCache();
            var registrations = new List<Cost>();
            foreach (var keys in group.Keys.Take(k).Chunk(9))
            {
                var (cost, tx) = Register(db, payer, keys);
                Assert.HasCount(keys.Length, cost.events);
                registrations.Add(cost);
                if (k == 1)
                {
                    // Both transactions are checked against the unmodified parent.
                    Assert.IsTrue(BlockCheck(root, tx, group.Opening(0, Budget, Budget)));
                    Assert.IsFalse(BlockCheck(root, tx, group.Opening(1, Budget, Budget)));
                }
                SetParent(db, H - 1 + (uint)registrations.Count);
            }
            var full = db.CloneCache();
            var compact = db.CloneCache();
            var (baseline, _) = Price(full, (n, s) => group.Opening(0, n, s));
            var (candidate, _) = Price(compact, (n, s) => group.Opening(k, n, s));
            Assert.AreEqual(baseline.system, candidate.system);
            Assert.HasCount(group.Keys.Length - k + 2, candidate.events);
            SetParent(compact, H + (uint)registrations.Count);
            var (daily, _) = Price(compact, (n, s) => group.Opening(0, n, s, payment: true));
            long other = registrations.Sum(c => c.network + c.system) + daily.network + daily.system;
            long fullTotal = other + baseline.network + baseline.system;
            long compactTotal = other + candidate.network + candidate.system;
            bool fits = registrations.Append(candidate).Append(daily).All(cost => cost.system <= sampleLimit);
            // Under measured CPU pricing, a 10/10 ML-DSA opening fits the 20 GAS sample
            // policy only when at least two public keys have already been registered.
            Assert.AreEqual(k > 1, fits);
            cases.Add(new { k, fits, registrations, baseline, candidate, daily, fullTotal, compactTotal });
        }
        return cases.ToArray();
    }

    [TestMethod]
    public void ActivationAndOriginalForm()
    {
        var group = Roster(2, 3);
        var reference = group.Opening(1, 80_000_000, Budget, check: true);
        var original = group.Opening(0, 80_000_000, Budget, check: true);
        Assert.AreEqual(original.Hash, reference.Hash);
        Assert.AreEqual(VerifyResult.Succeed, reference.VerifyStateIndependent(SaSettings));
        var withoutIara = SaSettings with { Hardforks = SaSettings.Hardforks.Remove(Hardfork.HF_Iara) };
        foreach (uint height in new[] { H - 1, H, H + 1 })
        {
            var db = Parent(group, 1, height);
            Assert.IsTrue(BlockCheck(db, original));
            Assert.AreEqual(height >= H, BlockCheck(db, reference));
            Run(db, original, false, out var events);
            Run(db, reference, false, out var other, height >= H);
            if (height >= H) Assert.AreSequenceEqual(events, other);
            Assert.IsFalse(SmartAccount.AccountExists(db, group.Id));
            Assert.IsFalse(reference.VerifyWitnesses(withoutIara, db, reference.NetworkFee));
        }
    }

    [TestMethod]
    public void MemberEncodingAndState()
    {
        var group = Roster(2, 3);
        var tx = group.Opening(3, 80_000_000, Budget);
        Assert.IsTrue(P.TryReadSingleDataPush(tx.Witnesses[0].InvocationScript, Witness.MaxInvocationScript, out var memory));
        byte[] proof = memory.ToArray();
        bool Parses(byte[] data) => P.TryParseBootstrapThresholdProof(data, SaSettings, inclusionHeight: null,
            out _, out _, out _, out _);
        Assert.IsTrue(Parses(proof));
        Assert.IsFalse(Parses([4, 0, 3, 0, 0]));
        Assert.IsFalse(Parses([4, 3, 2, 0, 0]));
        Assert.IsFalse(Parses([4, 1, 11, 0, 0]));
        Assert.IsFalse(Parses([3, .. proof[1..]]));
        Assert.IsFalse(Parses(proof[..4]));
        Assert.IsFalse(Parses(proof[..36]));
        Assert.IsFalse(Parses(proof[..37]));
        Assert.IsFalse(Parses(proof[..106]));
        Assert.IsFalse(Parses([.. proof[..105], 1, 0, .. proof[107..]]));
        Assert.IsFalse(Parses(proof[..^1]));
        Assert.IsFalse(Parses([.. proof, 0]));
        Assert.IsFalse(Parses([.. proof[..4], 1, .. proof[5..]]));
        Assert.IsFalse(Parses([.. proof[..4], 0, .. proof[5..]]));
        Assert.IsFalse(Parses([.. proof[..37], .. proof[3..37], .. proof[71..]]));
        var missing = Parent(group, 2);
        Assert.IsFalse(BlockCheck(missing, tx));
        Run(missing, tx, false, out _, false);
        var db = Parent(group, 3);
        Assert.IsTrue(BlockCheck(db, tx));
        // Structural parsing of an unselected member cannot prove the announced
        // scheme. The registered row must agree even when the member did not sign.
        var structural = proof.ToArray();
        structural[3 + 2 * 34 + 1] = 3;
        Assert.IsTrue(Parses(structural));
        var declared = group.Opening(3, 80_000_000, Budget);
        declared.Witnesses[0].InvocationScript = PushMinimal(structural);
        Assert.AreEqual(VerifyResult.Succeed, declared.VerifyStateIndependent(SaSettings));
        var saved = CryptoLib.SchemeStatusOverride;
        try
        {
            CryptoLib.SchemeStatusOverride = _ => SignatureSchemeStatus.Retiring;
            Assert.IsFalse(P.TryParseBootstrapThresholdProof(proof, SaSettings, H, out _, out _, out _, out _));
            CryptoLib.SchemeStatusOverride = sid => sid == 3 ? SignatureSchemeStatus.Active : null;
            Assert.IsFalse(BlockCheck(db, declared));
        }
        finally
        {
            CryptoLib.SchemeStatusOverride = saved;
        }
        var slot = StorageKey.Create(NativeContract.SmartAccount.Id, P.PrefixKeyRegistry, group.Keys[2].KeyHash);
        var wrong = db.CloneCache();
        var other = TestSignerKey.CreateEcdsa(0x2A);
        wrong.GetAndChange(slot).Value = new byte[] { other.SchemeId }.Concat(other.PublicKey).ToArray();
        Assert.IsFalse(tx.VerifyWitnesses(SaSettings, wrong, tx.NetworkFee));
    }

    [TestMethod]
    public void FeeEnvelope()
    {
        var group = Roster(10, 10);
        var db = Parent(group, 10);
        const byte execFactor = 18; // PolicyContract.Prefix_ExecFeeFactor
        var policy = StorageKey.Create(NativeContract.Policy.Id, execFactor);
        var rows = new List<object>();
        foreach (int factor in new[] { 30, 275, 276, 283, 284, 285 })
        {
            var parent = db.CloneCache();
            var scale = SaSettings.IsHardforkEnabled(Hardfork.HF_Faun, H - 1) ? ApplicationEngine.FeeFactor : 1;
            parent.GetAndChange(policy).Set(factor * scale);
            Assert.AreEqual((long)factor, NativeContract.Policy.GetExecFeeFactor(SaSettings, parent, H - 1));
            int last = -1;
            var fees = new List<long>();
            for (int refs = 0; refs <= 10; refs++)
            {
                var tx = group.Opening(refs, 4_000_000_000, Budget);
                Assert.IsTrue(P.TryReadSingleDataPush(tx.Witnesses[0].InvocationScript, Witness.MaxInvocationScript, out var proof));
                var fee = P.ComputeProxyWitnessFee(SaSettings, parent, H - 1, proof.Length,
                    10 * CryptoLib.VerificationCpuUnits(4) + refs * P.BaseCpuUnits);
                fees.Add(fee);
                bool fits = fee <= Neo.SmartContract.Helper.MaxVerificationGas;
                Assert.AreEqual(fits, BlockCheck(parent, tx));
                if (fits)
                {
                    last = refs;
                    Assert.AreEqual(tx.Size * NativeContract.Policy.GetFeePerByte(parent) + fee,
                        Neo.Wallets.Helper.CalculateNetworkFee(tx, parent, SaSettings));
                }
                else if (fees[0] > Neo.SmartContract.Helper.MaxVerificationGas)
                    // The underlying daily quorum itself exceeds the shared budget.
                    Assert.ThrowsExactly<ArgumentException>(() => Neo.Wallets.Helper.CalculateNetworkFee(tx, parent, SaSettings));
                else
                    Assert.ThrowsExactly<InvalidOperationException>(() => Neo.Wallets.Helper.CalculateNetworkFee(tx, parent, SaSettings));
            }
            rows.Add(new { factor, last, fees });
            Assert.AreEqual(factor switch { 30 or 275 => 10, 276 => 9, 283 => 1, 284 => 0, _ => -1 }, last);
        }
        var path = Environment.GetEnvironmentVariable("SA_GENESIS_REPORT");
        Assert.IsFalse(string.IsNullOrEmpty(path));
        File.WriteAllText(Path.ChangeExtension(path, "fees.json"), System.Text.Json.JsonSerializer.Serialize(rows,
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }

    [TestMethod]
    public void Lifecycle()
    {
        var rows = new List<object>();
        foreach (var group in new[] { Roster(2, 3), Roster(2, 3, true), Roster(10, 10) })
        {
            foreach (int count in new[] { 1, group.Large.Length / 2, group.Large.Length }.Distinct())
            {
                var parent = Parent(group, count);
                var full = parent.CloneCache();
                var compact = parent.CloneCache();
                var (baseline, _) = Price(full, (n, s) => group.Opening(0, n, s));
                var (candidate, _) = Price(compact, (n, s) => group.Opening(count, n, s));
                Assert.AreEqual(1919 * count, baseline.bytes - candidate.bytes);
                Assert.AreEqual(baseline.system, candidate.system);
                Assert.AreSequenceEqual(baseline.events, candidate.events);
                foreach (byte prefix in new[] { P.PrefixAccountControl, P.PrefixThresholdRoster, P.PrefixProxyIndex })
                {
                    var slot = StorageKey.Create(NativeContract.SmartAccount.Id, prefix,
                        (prefix == P.PrefixProxyIndex ? group.Address : group.Id).ToArray());
                    Assert.AreSequenceEqual(full[slot].Value.ToArray(), compact[slot].Value.ToArray());
                }
                foreach (var key in group.Keys)
                {
                    var slot = StorageKey.Create(NativeContract.SmartAccount.Id, P.PrefixKeyRegistry, key.KeyHash);
                    Assert.AreSequenceEqual(full[slot].Value.ToArray(), compact[slot].Value.ToArray());
                }
                SetParent(full, H);
                SetParent(compact, H);
                Transaction Payment(long n, long s) => group.Opening(0, n, s, payment: true);
                var (daily, tx) = Price(full, Payment);
                var (repeat, other) = Price(compact, Payment);
                Assert.AreEqual(tx.Hash, other.Hash);
                Assert.AreEqual(daily.network, repeat.network);
                Assert.AreEqual(daily.system, repeat.system);
                rows.Add(new { m = group.M, n = group.Keys.Length, pq = group.Large.Length, count, baseline, candidate, daily });
            }
        }
        var path = Environment.GetEnvironmentVariable("SA_GENESIS_REPORT");
        Assert.IsFalse(string.IsNullOrEmpty(path));
        var staged = NewAccountCosts();
        File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(new { rows, staged },
            new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}
