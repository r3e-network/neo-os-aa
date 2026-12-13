// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using System;
using System.Linq;
using System.Numerics;
using System.Reflection;
using Array = Neo.VM.Types.Array;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class UT_SmartAccount_PendingGovernance
{
    public TestContext TestContext { get; set; }

    private static ProtocolSettings Settings => SaSettings;
    private const uint ProposedAt = 4;
    private const uint Expiry = 100;
    private const uint AfterSubmission = ProposedAt + 1;

    private static byte[] Admin(TestSignerKey owner, byte action, byte[] payload) =>
        SmartAccountProtocol.ComputeAdminDigest(Settings.Network, NativeContract.SmartAccount.Hash,
            owner.AccountId, 1, 0, action, payload);

    private static (DataCache Snapshot, byte[] Proposal, byte[] Recovery) Prepare(
        TestSignerKey owner, TestSignerKey target, int count)
    {
        DataCache snapshot = CreateSnapshot(Settings);
        BootstrapAccountOnChain(snapshot, Settings, owner);
        RegisterKeyOnChain(snapshot, Settings, target, 2);
        var keys = Enumerable.Range(1, SmartAccountProtocol.ThresholdRosterMax).Select(i => TestSignerKey.CreateEcdsa((byte)i)).ToArray();
        foreach (var key in keys) RegisterKeyOnChain(snapshot, Settings, key, 2);
        var guardian = keys[0];
        byte[][] members = keys.Take(count).Select(k => k.KeyHash).ToArray();
        SortMembersAscending(members);

        void Commit(uint height, string method, params object[] args)
        {
            using var app = InvokeNative(snapshot, Settings, method, persistingBlock: MakeBlock(height), args: args);
            Assert.AreEqual(VMState.HALT, app.State, app.FaultException?.ToString());
            app.SnapshotCache.Commit();
        }

        byte[] account = owner.AccountId.ToArray();
        byte[] set = Admin(owner, SmartAccountProtocol.AdminActionSetGuardians,
            SmartAccountProtocol.ComputeSetGuardiansPayloadHash(Expiry, 0, 1, [guardian.KeyHash]));
        Commit(3, "setGuardians", account, (BigInteger)Expiry, BigInteger.One,
            MembersParam([guardian.KeyHash]), BuildSingleProofBlob(owner.Sign(set)));
        byte[] proposal = Admin(owner, SmartAccountProtocol.AdminActionProposeThreshold,
            SmartAccountProtocol.ComputeProposeThresholdPayloadHash(Expiry, 1, members));
        Commit(ProposedAt, "proposeThreshold", account, (BigInteger)Expiry, BigInteger.One,
            MembersParam(members), BuildSingleProofBlob(owner.Sign(proposal)));
        byte[] recovery = SmartAccountProtocol.ComputeGuardianDigest(Settings.Network, NativeContract.SmartAccount.Hash,
            owner.AccountId, 1, 1, SmartAccountProtocol.GuardianActionInitiateRecovery,
            SmartAccountProtocol.ComputeInitiateRecoveryPayloadHash(target.SchemeId, target.KeyHash, Expiry));
        Commit(ProposedAt, "initiateRecovery", account, (BigInteger)target.SchemeId, target.KeyHash, (BigInteger)Expiry,
            BuildThresholdProofBlob([guardian], [(guardian, guardian.Sign(recovery))]));
        return (snapshot, proposal, recovery);
    }

    private static object[] Rotation(TestSignerKey owner, TestSignerKey target, uint expiry)
    {
        var digest = Admin(owner, SmartAccountProtocol.AdminActionRotate,
            SmartAccountProtocol.ComputeRotatePayloadHash(target.SchemeId, target.KeyHash, expiry));
        return [owner.AccountId.ToArray(), (BigInteger)target.SchemeId, target.KeyHash, (BigInteger)expiry,
            BuildSingleProofBlob(owner.Sign(digest)), target.Sign(digest)];
    }

    [TestMethod]
    [DataRow("rotateCustody", false)]
    [DataRow("rotateCustody", true)]
    [DataRow("applyThreshold", false)]
    [DataRow("finalizeRecovery", false)]
    [DataRow("cancelThreshold", false)]
    [DataRow("cancelRecovery", false)]
    public void ConcurrentRequestsPreserveEventOrderAndIndependentCounters(string method, bool afterExpiry)
    {
        var owner = TestSignerKey.CreateEcdsa(11);
        var target = TestSignerKey.CreateMlDsa65(12);
        var (snapshot, proposal, recovery) = Prepare(owner, target, 10);
        byte[] id = owner.AccountId.ToArray();
        var thresholdRequest = (Array)((Array)InvokeReadOnly(snapshot, Settings, "getAccount", id))[8];
        var recoveryRequest = (Array)((Array)InvokeReadOnly(snapshot, Settings, "getRecovery", id))[3];
        uint thresholdReady = (uint)thresholdRequest[1].GetInteger();
        uint thresholdEnd = (uint)thresholdRequest[2].GetInteger();
        uint recoveryReady = (uint)recoveryRequest[3].GetInteger();
        uint recoveryEnd = (uint)recoveryRequest[4].GetInteger();
        Assert.AreEqual(ProposedAt + SmartAccountProtocol.ThresholdDelayBlocks, thresholdReady);
        Assert.AreEqual(thresholdReady + SmartAccountProtocol.ThresholdWindowBlocks, thresholdEnd);
        Assert.AreEqual(ProposedAt + SmartAccountProtocol.RecoveryMinDelayBlocks, recoveryReady);
        Assert.AreEqual(recoveryReady + SmartAccountProtocol.RecoveryWindowBlocks, recoveryEnd);
        uint height = afterExpiry ? checked(Math.Max(thresholdEnd, recoveryEnd) + 1) : method switch
        {
            "finalizeRecovery" => recoveryEnd,
            "cancelRecovery" => recoveryReady,
            _ => thresholdReady,
        };
        object[] Cancel(byte action, byte[] rid) => [id, rid, BuildSingleProofBlob(owner.Sign(Admin(owner, action, rid)))];
        object[] args = method switch
        {
            "rotateCustody" => Rotation(owner, target, height),
            "cancelThreshold" => Cancel(SmartAccountProtocol.AdminActionCancelThreshold, proposal),
            "cancelRecovery" => Cancel(SmartAccountProtocol.AdminActionCancelRecovery, recovery),
            _ => [id]
        };
        using var app = InvokeNative(snapshot, Settings, method, persistingBlock: MakeBlock(height), args: args);
        Assert.AreEqual(VMState.HALT, app.State, app.FaultException?.ToString());
        TestContext.WriteLine($"{method} fee={app.FeeConsumed}");
        string[] events = method switch
        {
            "rotateCustody" => ["ThresholdCancelled", "RecoveryCancelled", "CustodyRotated"],
            "applyThreshold" => ["RecoveryCancelled", "ThresholdApplied"],
            "finalizeRecovery" => ["ThresholdCancelled", "RecoveryFinalized"],
            "cancelThreshold" => ["ThresholdCancelled"],
            "cancelRecovery" => ["RecoveryCancelled"],
            _ => throw new ArgumentOutOfRangeException(nameof(method))
        };
        Assert.AreSequenceEqual(events, app.Notifications.Select(n => n.EventName).ToArray());
        foreach (var notification in app.Notifications)
        {
            Assert.AreSequenceEqual(id, notification.State[0].GetSpan().ToArray());
            if (notification.EventName != "CustodyRotated")
                Assert.AreSequenceEqual(notification.EventName.StartsWith("Threshold", StringComparison.Ordinal) ? proposal : recovery,
                    notification.State[1].GetSpan().ToArray());
        }
        app.SnapshotCache.Commit();
        var account = (Array)InvokeReadOnly(snapshot, Settings, "getAccount", id);
        var guardians = (Array)InvokeReadOnly(snapshot, Settings, "getRecovery", id);
        Assert.AreSequenceEqual(method is "rotateCustody" or "finalizeRecovery" ? target.KeyHash : owner.KeyHash,
            account[2].GetSpan().ToArray());
        Assert.AreEqual(method == "applyThreshold" ? 1 : 0, (int)account[3].GetInteger());
        Assert.AreEqual(method is "cancelThreshold" or "cancelRecovery" ? 1 : 2, (int)account[4].GetInteger());
        Assert.AreEqual(method is "rotateCustody" or "cancelRecovery" ? 0 : 1, (int)account[5].GetInteger());
        Assert.AreEqual(method == "applyThreshold" ? 10 : 0, ((Array)account[7]).Count);
        Assert.AreEqual(method != "cancelRecovery", account[8].IsNull);
        Assert.AreEqual(BigInteger.Zero, account[9].GetInteger());
        Assert.AreEqual(method == "cancelRecovery" ? 3 : 2, (int)guardians[1].GetInteger());
        Assert.AreEqual(1, ((Array)guardians[2]).Count);
        Assert.AreEqual(method != "cancelThreshold", guardians[3].IsNull);
    }

    [TestMethod]
    [DataRow("cancelThreshold", SmartAccountProtocol.ErrorProposalMismatch, SmartAccountProtocol.ErrorProposalNotFound)]
    [DataRow("cancelRecovery", SmartAccountProtocol.ErrorRecoveryMismatch, SmartAccountProtocol.ErrorRecoveryNotFound)]
    public void ExplicitCancellationKeepsMissingAndMismatchedRequestsDistinct(string method, string mismatch, string missing)
    {
        var owner = TestSignerKey.CreateEcdsa(11);
        var target = TestSignerKey.CreateMlDsa65(12);
        var (snapshot, proposal, recovery) = Prepare(owner, target, 1);
        byte[] id = owner.AccountId.ToArray();
        void ExpectFailure(byte[] rid, string error)
        {
            using var app = InvokeNative(snapshot, Settings, method, persistingBlock: MakeBlock(AfterSubmission),
                args: [id, rid, System.Array.Empty<byte>()]);
            Assert.AreEqual(VMState.FAULT, app.State);
            Assert.AreEqual(error, app.FaultException.GetBaseException().Message);
            Assert.HasCount(0, app.Notifications);
        }
        ExpectFailure([], mismatch);
        ExpectFailure(proposal[..31], mismatch);
        ExpectFailure([.. recovery, 0], mismatch);
        ExpectFailure(method == "cancelThreshold" ? recovery : proposal, mismatch);
        using var rotation = InvokeNative(snapshot, Settings, "rotateCustody", persistingBlock: MakeBlock(AfterSubmission),
            args: Rotation(owner, target, AfterSubmission));
        Assert.AreEqual(VMState.HALT, rotation.State, rotation.FaultException?.ToString());
        Assert.HasCount(3, rotation.Notifications);
        rotation.SnapshotCache.Commit();
        ExpectFailure(method == "cancelThreshold" ? proposal : recovery, missing);
    }

    [TestMethod]
    public void RequestIdViewsPreserveSchemaChecksAndDoNotAllocate()
    {
        byte[] rid = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        byte[] hash = new byte[32];
        var target = SmartAccountRecordCodec.ReadMemberArray(new Array([hash]), 1, 1);
        Assert.AreSequenceEqual(hash, target.Single());
        Assert.ThrowsExactly<FormatException>(() => SmartAccountRecordCodec.ReadMemberArray(hash, 1, 1));
        foreach (var invalid in new[] { new Array(), new Array([hash, rid]), new Array([hash[..31]]),
            new Array([new byte[33]]), new Array([Neo.VM.Types.StackItem.Null]) })
            Assert.ThrowsExactly<FormatException>(() => SmartAccountRecordCodec.ReadMemberArray(invalid, 1, 1));
        Assert.ThrowsExactly<FormatException>(() => SmartAccountRecordCodec.ReadMemberArray(new Array([rid, hash]), 1, 2));
        var proposal = SmartAccountRecordCodec.EncodeProposal(new PendingThresholdRecord(rid, 2, 3, 1, 0, 1, [hash, rid]));
        var disable = SmartAccountRecordCodec.EncodeProposal(new PendingThresholdRecord(rid, 2, 3, 1, 0, 0, [hash]));
        Assert.HasCount(93, disable);
        var oldExit = disable[..61];
        oldExit[58] = 0;
        Reject(oldExit, true);
        var recovery = SmartAccountRecordCodec.EncodePendingRecovery(new PendingRecoveryRecord(rid, 4, hash, 2, 3, 1, 1));
        Assert.IsTrue(SmartAccountRecordCodec.ReadProposalRid(disable).SequenceEqual(rid));
        Assert.IsTrue(SmartAccountRecordCodec.ReadProposalRid(proposal).SequenceEqual(rid));
        Assert.IsTrue(SmartAccountRecordCodec.ReadRecoveryRid(recovery).SequenceEqual(rid));

        // Both representations must reject the same invalid stored records with the original error.
        static void Reject(byte[] raw, bool threshold)
        {
            var full = Assert.ThrowsExactly<FormatException>(() =>
            {
                if (threshold) SmartAccountRecordCodec.DecodeProposal(raw);
                else SmartAccountRecordCodec.DecodePendingRecovery(raw);
            });
            var view = Assert.ThrowsExactly<FormatException>(() =>
            {
                if (threshold) SmartAccountRecordCodec.ReadProposalRid(raw);
                else SmartAccountRecordCodec.ReadRecoveryRid(raw);
            });
            Assert.AreEqual(full.Message, view.Message);
        }
        foreach (var raw in new[] { proposal, recovery })
        {
            bool threshold = raw == proposal;
            Reject([], threshold);
            Reject(raw[..^1], threshold);
            Reject([.. raw, 0], threshold);
            (int Offset, byte Value)[] changes = threshold
                ? [(0, 0), (57, 0), (57, 3), (58, 11), (59, 1), (60, 1), (61, 2)]
                : [(0, 0), (33, 0), (69, 4), (81, 0), (89, 0)];
            foreach (var (offset, value) in changes)
            {
                var changed = raw.ToArray();
                changed[offset] = value;
                Reject(changed, threshold);
            }
        }
        Reject([.. proposal[..93], .. hash], true);
        long before = GC.GetAllocatedBytesForCurrentThread();
        int total = 0;
        for (int i = 0; i < 1024; i++)
            total += SmartAccountRecordCodec.ReadProposalRid(proposal)[0] + SmartAccountRecordCodec.ReadRecoveryRid(recovery)[0];
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.AreEqual(2048, total);
        Assert.AreEqual(0L, allocated);
    }

    [TestMethod]
    public void CleanupAllocationDoesNotGrowWithCancelledMemberCount()
    {
        static Action<ApplicationEngine, UInt160> Bind(string method) =>
            NativeContract.SmartAccount.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)
                ?.CreateDelegate<Action<ApplicationEngine, UInt160>>(NativeContract.SmartAccount)
                ?? throw new MissingMethodException(method);

        var threshold = Bind("CancelStalePendingThreshold");
        var recovery = Bind("CancelStalePendingRecovery");
        var owner = TestSignerKey.CreateEcdsa(11);
        var target = TestSignerKey.CreateMlDsa65(12);
        var one = Prepare(owner, target, 1).Snapshot;
        var ten = Prepare(owner, target, 10).Snapshot;
        long Measure(DataCache snapshot)
        {
            using var app = ApplicationEngine.Create(TriggerType.Application, null, snapshot.CloneCache(),
                MakeBlock(AfterSubmission), Settings, 10_000_000_000);
            app.LoadScript(System.Array.Empty<byte>());
            long start = GC.GetAllocatedBytesForCurrentThread();
            threshold(app, owner.AccountId);
            recovery(app, owner.AccountId);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            Assert.HasCount(2, app.Notifications);
            return bytes;
        }
        const int samples = 33;
        var small = new long[samples];
        var large = new long[samples];
        for (int i = 0; i < samples; i++)
        {
            small[i] = Measure(one);
            large[i] = Measure(ten);
        }
        System.Array.Sort(small);
        System.Array.Sort(large);
        long first = small[samples / 2], last = large[samples / 2];
        TestContext.WriteLine($"Cleanup median B/op, one member={first}, ten members={last}");
        Assert.AreEqual(first, last);
    }
}
