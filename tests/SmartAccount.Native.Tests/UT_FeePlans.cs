#if SMARTACCOUNT_PAYMASTER
// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using System;
using System.Buffers.Binary;
using System.Linq;
using System.Numerics;
using Array = Neo.VM.Types.Array;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class UT_FeePlans
{
    private const long Unit = 100_000_000;
    private const uint Start = 1_000_001;
    private const uint End = 1_100_000;
    private static byte[] Terms => Convert.FromHexString("0041420f00e0c810000046c32300000000005847f80d00000064000000");

    private static ProtocolSettings Settings => SaSettings with
    {
        Hardforks = SaSettings.Hardforks.SetItem(Hardfork.HF_Paymaster, 0)
    };

    private static Transaction Manage(UInt160 id, byte[] expected, byte[] terms,
        WitnessScope scope = WitnessScope.CalledByEntry, Action<Transaction> edit = null)
    {
        using ScriptBuilder script = new();
        if (terms is null)
            script.EmitDynamicCall(NativeContract.SmartAccount.Hash, "revokeFeePlan", CallFlags.All, id.ToArray(), expected);
        else
            script.EmitDynamicCall(NativeContract.SmartAccount.Hash, "setFeePlan", CallFlags.All, id.ToArray(), expected, terms);
        var tx = new Transaction
        {
            Version = 0, SystemFee = Unit, NetworkFee = Unit, ValidUntilBlock = End,
            Attributes = [], Script = script.ToArray(), Witnesses = [],
            Signers = [new Signer { Account = SmartAccountProtocol.GetAccountAddress(id), Scopes = scope }]
        };
        edit?.Invoke(tx);
        return tx;
    }

    private static byte[] Execute(DataCache snapshot, Transaction tx, uint height, VMState expected,
        ProtocolSettings settings = null)
    {
        using var app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot,
            MakeBlock(height), settings ?? Settings, 10_000_000_000);
        app.LoadScript(tx.Script);
        Assert.AreEqual(expected, app.Execute(), app.FaultException?.ToString());
        if (expected != VMState.HALT) return null;
        app.SnapshotCache.Commit();
        var result = app.ResultStack.Pop();
        return result.IsNull ? null : result.GetSpan().ToArray();
    }

    private static byte[] Apply(DataCache snapshot, TestSignerKey owner, byte[] expectedId, byte[] terms,
        uint height = 2, VMState expected = VMState.HALT)
    {
        var tx = Manage(owner.AccountId, expectedId, terms);
        tx.Witnesses = [PaymentWitness(owner, Settings, tx)];
        return Execute(snapshot, tx, height, expected);
    }

    private static (DataCache Snapshot, TestSignerKey Owner) Open()
    {
        var snapshot = CreateSnapshot(Settings);
        var owner = TestSignerKey.CreateEcdsa(0x43);
        BootstrapAccountOnChain(snapshot, Settings, owner);
        return (snapshot, owner);
    }

    private static Array Read(DataCache snapshot, UInt160 sponsor, uint height)
    {
        using var engine = InvokeNative(snapshot, Settings, "getFeePlan", persistingBlock: MakeBlock(height),
            args: [sponsor.ToArray()]);
        Assert.AreEqual(VMState.HALT, engine.State, engine.FaultException?.ToString());
        return (Array)engine.ResultStack.Pop();
    }

    private static bool Used(DataCache snapshot, UInt160 sponsor, byte[] plan, UInt160 account, uint height)
    {
        using var engine = InvokeNative(snapshot, Settings, "hasUsedFeePlan", persistingBlock: MakeBlock(height),
            args: [sponsor.ToArray(), plan, account.ToArray()]);
        Assert.AreEqual(VMState.HALT, engine.State, engine.FaultException?.ToString());
        return engine.ResultStack.Pop().GetBoolean();
    }

    [TestMethod]
    public void PublishedPlanIdUsesWireHashesAndMixedEndianCounters()
    {
        var sponsor = new UInt160(Enumerable.Repeat((byte)0x53, 20).ToArray());
        var admin = new UInt256(Enumerable.Repeat((byte)0x67, 32).ToArray());
        var id = SmartAccount.ComputeFeePlanId(860833102, sponsor, 2, 1, admin);
        Assert.AreSequenceEqual(Convert.FromHexString("9e25c3d7c26a8e6aa0ab73b967a43e45d7b0243e4b14b51caf102d836c06a593"), id);
    }

    [TestMethod]
    public void ManifestAndQueryExposeExactPlanBeforeStartThroughLastHeight()
    {
        var (snapshot, owner) = Open();
        var abi = NativeContract.SmartAccount.GetContractState(Settings, 1).Manifest.Abi;
        foreach (var (name, result, safe, parameters) in new[]
        {
            ("setFeePlan", ContractParameterType.ByteArray, false, "sponsorId,expectedId,terms"),
            ("revokeFeePlan", ContractParameterType.Void, false, "sponsorId,expectedId"),
            ("getFeePlan", ContractParameterType.Array, true, "sponsorId"),
            ("hasUsedFeePlan", ContractParameterType.Boolean, true, "sponsorId,planId,accountId")
        })
        {
            var method = abi.GetMethod(name, -1);
            Assert.AreEqual(result, method.ReturnType);
            Assert.AreEqual(safe, method.Safe);
            Assert.AreEqual(parameters, string.Join(',', method.Parameters.Select(p => p.Name)));
        }
        var sponsor = owner.AccountId;
        Assert.HasCount(0, Read(snapshot, sponsor, 1));
        byte[] id = Apply(snapshot, owner, [], Terms);
        var admin = Manage(sponsor, [], Terms);
        Assert.AreSequenceEqual(SmartAccount.ComputeFeePlanId(Settings.Network, sponsor, 1, 0, admin.Hash), id);
        var plan = SmartAccount.ReadFeePlan(snapshot, sponsor, 2);
        Assert.AreEqual(Start, plan.Start);
        Assert.AreEqual(End, plan.End);
        Assert.AreEqual(6 * Unit, plan.Cap);
        plan.Terms[0] = 1;
        plan.Id[0] ^= 1;
        foreach (uint height in new uint[] { 2, Start - 1, Start, End })
        {
            var result = Read(snapshot, sponsor, height);
            Assert.HasCount(6, result);
            Assert.AreSequenceEqual(id, result[0].GetSpan().ToArray());
            Assert.AreSequenceEqual(Terms, result[1].GetSpan().ToArray());
            Assert.AreEqual(BigInteger.One, result[2].GetInteger());
            Assert.AreEqual(BigInteger.Zero, result[3].GetInteger());
            Assert.AreEqual((BigInteger)(600 * Unit), result[4].GetInteger());
            Assert.AreEqual((BigInteger)100, result[5].GetInteger());
        }
        Assert.HasCount(0, Read(snapshot, sponsor, End + 1));
        Apply(snapshot, owner, id, null, End + 1, VMState.FAULT);
        var later = Terms;
        BinaryPrimitives.WriteUInt32LittleEndian(later.AsSpan(5), End + 2);
        var replacement = Manage(sponsor, [], later, edit: tx => tx.ValidUntilBlock = End + 2);
        replacement.Witnesses = [PaymentWitness(owner, Settings, replacement)];
        var replacementId = Execute(snapshot, replacement, End + 1, VMState.HALT);
        Assert.AreSequenceEqual(replacementId, SmartAccount.ReadFeePlan(snapshot, sponsor, End + 2).Id);
    }

    [TestMethod]
    public void ReplacementAndRevocationRequireMatchingPlanEvenBeforeStart()
    {
        var (snapshot, owner) = Open();
        Apply(snapshot, owner, [], null, expected: VMState.FAULT);
        Apply(snapshot, owner, new byte[32], Terms, expected: VMState.FAULT);
        byte[] id = Apply(snapshot, owner, [], Terms);
        Apply(snapshot, owner, [], Terms, expected: VMState.FAULT);
        Apply(snapshot, owner, [], null, expected: VMState.FAULT);
        Apply(snapshot, owner, [0], Terms, expected: VMState.FAULT);
        byte[] next = Apply(snapshot, owner, id, Terms);
        Assert.IsFalse(next.AsSpan().SequenceEqual(id));
        Apply(snapshot, owner, id, null, expected: VMState.FAULT);
        Apply(snapshot, owner, id, Terms, expected: VMState.FAULT);
        Assert.AreSequenceEqual(next, SmartAccount.ReadFeePlan(snapshot, owner.AccountId, 2).Id);
        Apply(snapshot, owner, next, null);
        Assert.IsNull(SmartAccount.ReadFeePlan(snapshot, owner.AccountId, 2));
    }

    [TestMethod]
    public void MalformedTermsAndExpiredManagementDoNotInstall()
    {
        var (snapshot, owner) = Open();
        var extended = new byte[113];
        Terms.CopyTo(extended, 0);
        extended[0] = 1;
        NativeContract.GAS.Hash.GetSpan().CopyTo(extended.AsSpan(29));
        extended[49] = 1;
        extended.AsSpan(81).Fill(0xff);
        extended[^1] = 0x7f;
        foreach (var invalid in new byte[][] { [], Terms[..28], [.. Terms, 0], extended[..112],
            [.. extended, 0], [1, .. Terms[1..]], [0, .. extended[1..]], [2, .. Terms[1..]] })
            Apply(snapshot, owner, [], invalid, expected: VMState.FAULT);
        foreach (var (offset, length) in new[] { (5, 4), (9, 8), (17, 8), (25, 4), (29, 20), (49, 32), (81, 32) })
        {
            byte[] invalid = [.. extended];
            invalid.AsSpan(offset, length).Clear();
            Apply(snapshot, owner, [], invalid, expected: VMState.FAULT);
        }
        foreach (int offset in new[] { 16, 24, 80, 112 })
        {
            byte[] invalid = [.. extended];
            invalid[offset] = 0x80;
            Apply(snapshot, owner, [], invalid, expected: VMState.FAULT);
        }
        Apply(snapshot, owner, [], Terms, End, VMState.FAULT);
        Assert.IsNull(SmartAccount.ReadFeePlan(snapshot, owner.AccountId, 2));
        byte[] id = Apply(snapshot, owner, [], extended, End - 1);
        Assert.AreSequenceEqual(extended, SmartAccount.ReadFeePlan(snapshot, owner.AccountId, End).Terms);
        extended.AsSpan(81).Clear();
        extended[81] = 1;
        extended[49] = 2;
        Apply(snapshot, owner, id, extended, End - 1, VMState.FAULT);
        extended[81] = 2;
        Apply(snapshot, owner, id, extended, End - 1);
    }

    [TestMethod]
    public void InvitationListsAreMandatoryWhenFlaggedBoundedAndCanonical()
    {
        var (snapshot, owner) = Open();
        byte[] header = [0x80, .. Terms[1..]];
        byte[] list = Enumerable.Range(1, 64).SelectMany(i => Enumerable.Repeat((byte)i, 20)).ToArray();
        byte[] first = list[..20];
        foreach (byte[] invalid in new byte[][] {
            header, [.. header, .. new byte[20]], [.. header, .. list[..19]],
            [.. header, .. first, .. first], [.. header, .. list, .. first],
            [.. header, .. list[20..40], .. first], [.. header, .. list, .. Enumerable.Repeat((byte)65, 20)],
            [.. Terms, .. first], [0x40, .. Terms[1..], .. first], [0x84, .. Terms[1..], .. first] })
            Apply(snapshot, owner, [], invalid, expected: VMState.FAULT);
        Assert.IsNull(SmartAccount.ReadFeePlan(snapshot, owner.AccountId, 2));
        byte[] id = Apply(snapshot, owner, [], [.. header, .. first]);
        Apply(snapshot, owner, id, [.. header, .. list]);
        Assert.AreSequenceEqual(list, SmartAccount.ReadFeePlan(snapshot, owner.AccountId, 2).Terms[29..]);
    }

    [TestMethod]
    public void AdministrationRequiresDirectOwnerCallAndParentService()
    {
        var (snapshot, owner) = Open();
        using var unsigned = InvokeNative(snapshot, Settings, "setFeePlan", persistingBlock: MakeBlock(2),
            args: [owner.AccountId.ToArray(), System.Array.Empty<byte>(), Terms]);
        Assert.AreEqual(VMState.FAULT, unsigned.State);
        foreach (var scope in new[] { WitnessScope.None, WitnessScope.Global })
        {
            var tx = Manage(owner.AccountId, [], Terms, scope);
            tx.Witnesses = [PaymentWitness(owner, Settings, tx)];
            Execute(snapshot, tx, 2, VMState.FAULT);
        }
        foreach (var edit in new Action<Transaction>[]
        {
            tx => tx.Version = 1, tx => tx.Attributes = [new HighPriorityAttribute()],
            tx => tx.Script = tx.Script.ToArray().Append((byte)OpCode.DROP).ToArray()
        })
        {
            var tx = Manage(owner.AccountId, [], Terms, edit: edit);
            tx.Witnesses = [PaymentWitness(owner, Settings, tx)];
            Execute(snapshot, tx, 2, VMState.FAULT);
        }
        var request = Manage(owner.AccountId, [], Terms);
        Execute(snapshot, request, 2, VMState.FAULT);
        foreach (var proof in new byte[][] { [3], [5], [0, .. new byte[64]] })
        {
            request.Witnesses = [new Witness { VerificationScript = owner.ProxyScript, InvocationScript = PushMinimal(proof) }];
            Execute(snapshot, request, 2, VMState.FAULT);
        }
        request.Witnesses = [PaymentWitness(owner, Settings, request)];
        var activating = Settings with { Hardforks = Settings.Hardforks.SetItem(Hardfork.HF_Paymaster, 2) };
        Execute(snapshot, request, 2, VMState.FAULT, activating);
        Assert.IsNull(SmartAccount.ReadFeePlan(snapshot, owner.AccountId, 2));
    }

    [TestMethod]
    public void QuorumUsesCurrentTransactionDomainForManagement()
    {
        var snapshot = CreateSnapshot(Settings);
        var roster = new[] { TestSignerKey.CreateEcdsa(0x16), TestSignerKey.CreateEcdsa(0x28) }
            .OrderBy(key => Convert.ToHexString(key.KeyHash), StringComparer.Ordinal).ToArray();
        var sponsor = SmartAccountProtocol.ComputeThresholdGenesisAccountId(2,
            roster.Select(key => key.KeyHash).ToArray(), out _);
        byte[] proxy = SmartAccountProtocol.CreateProxyScript(sponsor);
        var genesis = Manage(sponsor, [], Terms, edit: tx => tx.Script = SmartAccountProtocol.BuildBootstrapPrefixScript(sponsor));
        byte[] Digest(Transaction tx, ulong epoch) => SmartAccountProtocol.ComputeTxDigest(Settings.Network,
            NativeContract.SmartAccount.Hash, sponsor, epoch, epoch, tx.Hash.GetSpan());
        Witness Proof(byte[] blob) => new() { VerificationScript = proxy, InvocationScript = PushMinimal(blob) };
        genesis.Witnesses = [Proof(BuildThresholdBootstrapProofBlob(2, roster,
            roster.Select(k => (k, k.Sign(Digest(genesis, 0)))).ToArray()))];
        Execute(snapshot, genesis, 1, VMState.HALT);
        var management = Manage(sponsor, [], Terms);
        var signatures = roster.Select(k => (k, k.Sign(Digest(management, 1)))).ToArray();
        management.Witnesses = [Proof(BuildThresholdProofBlob(roster, signatures[..1]))];
        Execute(snapshot, management, 2, VMState.FAULT);
        management.Witnesses = [Proof(BuildThresholdProofBlob(roster, signatures))];
        byte[] id = Execute(snapshot, management, 2, VMState.HALT);
        Assert.AreSequenceEqual(id, SmartAccount.ReadFeePlan(snapshot, sponsor, 2).Id);
        Assert.AreEqual(BigInteger.One, Read(snapshot, sponsor, 2)[3].GetInteger());
    }

    [TestMethod]
    public void TrialDebitsPreserveParentUntilCommitAndEnforceAllLimits()
    {
        var (parent, owner) = Open();
        var sponsor = owner.AccountId;
        var first = TestSignerKey.CreateEcdsa(0x21).AccountId;
        var second = TestSignerKey.CreateEcdsa(0x22).AccountId;
        var id = Apply(parent, owner, [], Terms);
        var trial = parent.CloneCache();
        foreach (var (height, fee) in new[] { (Start - 1, Unit), (End + 1, Unit), (Start, 0L), (Start, -1L), (Start, 6 * Unit + 1) })
            Assert.ThrowsExactly<InvalidOperationException>(() => SmartAccount.DebitFeePlan(trial, sponsor, id, first, fee, height));
        Assert.ThrowsExactly<InvalidOperationException>(() => SmartAccount.DebitFeePlan(trial, sponsor, new byte[32], first, Unit, Start));
        SmartAccount.DebitFeePlan(trial, sponsor, id, first, 4 * Unit, Start);
        Assert.IsFalse(Used(parent, sponsor, id, first, Start));
        Assert.IsTrue(Used(trial, sponsor, id, first, Start));
        Assert.IsFalse(Used(trial, sponsor, id, second, Start));
        Assert.ThrowsExactly<InvalidOperationException>(() => SmartAccount.DebitFeePlan(trial, sponsor, id, first, Unit, Start));
        var plan = SmartAccount.ReadFeePlan(trial, sponsor, Start);
        Assert.AreEqual(596 * Unit, plan.RemainingFee);
        Assert.AreEqual(99u, plan.RemainingCount);
        Assert.AreEqual(600 * Unit, SmartAccount.ReadFeePlan(parent, sponsor, Start).RemainingFee);
        trial.Commit();
        Assert.IsTrue(Used(parent, sponsor, id, first, End));
        Assert.IsFalse(Used(parent, sponsor, id, first, End + 1));
        foreach (var (budget, count) in new[] { (6 * Unit, 2u), (7 * Unit, 1u) })
        {
            var limited = Terms;
            BinaryPrimitives.WriteUInt32LittleEndian(limited.AsSpan(25), count);
            BinaryPrimitives.WriteInt64LittleEndian(limited.AsSpan(17), budget);
            var next = Apply(parent, owner, id, limited, Start + 1);
            Assert.IsFalse(Used(parent, sponsor, id, first, Start + 1));
            Assert.IsFalse(Used(parent, sponsor, next, first, Start + 1));
            SmartAccount.DebitFeePlan(parent, sponsor, next, first, 6 * Unit, End);
            Assert.ThrowsExactly<InvalidOperationException>(() => SmartAccount.DebitFeePlan(parent, sponsor, next, second, 1, End));
            Assert.AreEqual(budget - 6 * Unit, SmartAccount.ReadFeePlan(parent, sponsor, End).RemainingFee);
            Assert.AreEqual(count - 1, SmartAccount.ReadFeePlan(parent, sponsor, End).RemainingCount);
            id = next;
        }
    }

    [TestMethod]
    public void EitherOwnerCounterInvalidatesButSessionEpochDoesNot()
    {
        var (snapshot, owner) = Open();
        var sponsor = owner.AccountId;
        var id = Apply(snapshot, owner, [], Terms);
        var key = StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixAccountControl, sponsor);
        var missing = snapshot.CloneCache();
        missing.Delete(key);
        Assert.IsNull(SmartAccount.ReadFeePlan(missing, sponsor, 2));
        foreach (int field in new[] { 0, 1, 2 })
        {
            var trial = snapshot.CloneCache();
            var record = trial.GetAndChange(key);
            var control = SmartAccountRecordCodec.DecodeControl(record.Value);
            if (field == 0) control.AuthorityEpoch++;
            if (field == 1) control.RosterGen++;
            if (field == 2) control.SessionEpoch++;
            record.Value = SmartAccountRecordCodec.EncodeControl(control);
            Assert.AreEqual(field == 2, SmartAccount.ReadFeePlan(trial, sponsor, 3) is not null);
            if (field != 2)
                Assert.ThrowsExactly<InvalidOperationException>(() => SmartAccount.DebitFeePlan(
                    trial, sponsor, id, TestSignerKey.CreateEcdsa(0x19).AccountId, Unit, Start));
        }
    }

    [TestMethod]
    public void StoredPlanRejectsTruncationAndImpossibleCounters()
    {
        var (snapshot, owner) = Open();
        var sponsor = owner.AccountId;
        Apply(snapshot, owner, [], Terms);
        var key = StorageKey.Create(NativeContract.SmartAccount.Id, 0x5C, sponsor);
        var truncated = snapshot.CloneCache();
        truncated.GetAndChange(key).Value = new byte[59];
        var header = Assert.ThrowsExactly<SmartAccount.TruncatedFeeRecordException>(
            () => SmartAccount.ReadFeePlan(truncated, sponsor, 2));
        Assert.AreEqual("SA_FEE_PLAN_INVALID", header.Message);
        foreach (int offset in new[] { 55, 56 })
        {
            var trial = snapshot.CloneCache();
            var record = trial.GetAndChange(key);
            var bytes = record.Value.ToArray();
            bytes[offset] = 0xff;
            record.Value = bytes;
            var counter = Assert.ThrowsExactly<SmartAccount.InvalidFeeRecordException>(
                () => SmartAccount.ReadFeePlan(trial, sponsor, 2));
            Assert.AreEqual("SA_FEE_PLAN_INVALID", counter.Message);
        }
        Assert.AreEqual(100u, SmartAccount.ReadFeePlan(snapshot, sponsor, 2).RemainingCount);
    }
}
#endif
