// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Ledger;
using Neo.Network.P2P.Payloads;
using Neo.Network.P2P.Payloads.Conditions;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Manifest;
using Neo.SmartContract.Native;
using Neo.UnitTests.Extensions;
using Neo.VM;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Array = Neo.VM.Types.Array;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native
{
    [TestClass]
    public class UT_SmartAccount_RotationAndThreshold
    {
        private static void BootstrapAccount(DataCache snapshot, ProtocolSettings settings, TestSignerKey key, uint blockIndex = 1)
        {
            byte[] script = SmartAccountProtocol.BuildBootstrapPrefixScript(key.AccountId);
            var tx = new Transaction
            {
                Version = 0,
                Nonce = 1,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = blockIndex + 50,
                Attributes = [],
                Signers = [new Signer { Account = key.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = script,
                Witnesses = []
            };
            byte[] dsatx = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, key.AccountId, 0UL, 0UL, tx.Hash.GetSpan());
            byte[] proof = BuildBootstrapProofBlob(key.SchemeId, key.PublicKey, key.Sign(dsatx));
            tx.Witnesses = [new Witness { InvocationScript = PushMinimal(proof), VerificationScript = key.ProxyScript }];

            // Use the same VM-only allowance as RegisterKeyOnChain. A fresh UOV row costs over 66 GAS.
            using ApplicationEngine app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(blockIndex), settings, 10_000_000_000);
            app.LoadScript(script);
            Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
            app.SnapshotCache.Commit();
        }

        private static Transaction MakeDailyTx(TestSignerKey identity, ProtocolSettings settings, ulong epoch, ulong rosterGen,
            Func<byte[], byte[]> makeProofBlob, long networkFee = 400_000_000)
        {
            byte[] script = [(byte)OpCode.PUSH1];
            var tx = new Transaction
            {
                Version = 0,
                Nonce = (uint)(epoch * 100 + rosterGen + 10),
                SystemFee = 0,
                NetworkFee = networkFee,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = identity.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = script,
                Witnesses = []
            };
            byte[] dsatx = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                identity.AccountId, epoch, rosterGen, tx.Hash.GetSpan());
            tx.Witnesses = [new Witness { InvocationScript = PushMinimal(makeProofBlob(dsatx)), VerificationScript = identity.ProxyScript }];
            return tx;
        }

        private static void RotateInitialCustody(DataCache snapshot, ProtocolSettings settings,
            TestSignerKey oldKey, TestSignerKey newKey)
        {
            RegisterKeyOnChain(snapshot, settings, newKey, blockIndex: 2);
            uint expiry = 100;
            byte[] payloadHash = SmartAccountProtocol.ComputeRotatePayloadHash(newKey.SchemeId, newKey.KeyHash, expiry);
            byte[] rotDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                oldKey.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRotate, payloadHash);

            using (ApplicationEngine rot = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(3),
                args: [oldKey.AccountId.ToArray(), (BigInteger)newKey.SchemeId, newKey.KeyHash, (BigInteger)expiry,
                    BuildSingleProofBlob(oldKey.Sign(rotDigest)), newKey.Sign(rotDigest)]))
            {
                Assert.AreEqual(VMState.HALT, rot.State, rot.FaultException?.ToString());
                rot.SnapshotCache.Commit();
            }
        }

        [TestMethod]
        public void PostQuantumPaymentsKeepOneScriptThroughRotation()
        {
            ProtocolSettings settings = SaSettings;
            Assert.IsTrue(settings.IsSmartAccountEnabled(1));
            DataCache snapshot = CreateSnapshot(settings);
            var oldKey = TestSignerKey.CreateMlDsa65(0x11);
            var newKey = TestSignerKey.CreateMlDsa65(0x22);
            Assert.HasCount(60, oldKey.ProxyScript);
            var recipient = new UInt160(Enumerable.Repeat((byte)0x34, UInt160.Length).ToArray());
            MintGas(snapshot, settings, oldKey.ProxyAddress, 10_000_000_000L);

            void Send(TestSignerKey signer, uint block, ulong epoch)
            {
                using var sb = new ScriptBuilder();
                if (epoch == 0)
                    sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "bootstrapAccount", CallFlags.All, oldKey.AccountId.ToArray());
                sb.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", CallFlags.All, oldKey.ProxyAddress.ToArray(), recipient.ToArray(), (BigInteger)100_000_000, null);
                var tx = new Transaction
                {
                    Version = 0, Nonce = block, ValidUntilBlock = 100, Attributes = [],
                    NetworkFee = 50_000_000, SystemFee = 4_000_000_000L,
                    Signers = [new Signer { Account = oldKey.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                    Script = sb.ToArray(), Witnesses = [],
                };
                var digest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    oldKey.AccountId, epoch, 0UL, tx.Hash.GetSpan());
                var sig = signer.Sign(digest);
                var proof = epoch == 0 ? BuildBootstrapProofBlob(signer.SchemeId, signer.PublicKey, sig) : BuildSingleProofBlob(sig);
                tx.Witnesses = [new Witness { InvocationScript = PushMinimal(proof), VerificationScript = oldKey.ProxyScript }];
                Assert.AreEqual(oldKey.ProxyAddress, tx.Sender);
                Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 400_000_000));
                using var app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(block), settings, tx.SystemFee);
                app.LoadScript(tx.Script);
                Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
                Assert.IsTrue(app.ResultStack.Peek().GetBoolean());
                app.SnapshotCache.Commit();
            }

            Send(oldKey, block: 1, epoch: 0);
            Assert.AreEqual(100_000_000L, NativeContract.GAS.BalanceOf(snapshot, recipient));
            RotateInitialCustody(snapshot, settings, oldKey, newKey);
            Send(newKey, block: 4, epoch: 2);
            Assert.AreEqual(200_000_000L, NativeContract.GAS.BalanceOf(snapshot, recipient));
        }

        [TestMethod]
        public void RotateCustodyPreservesAddressAndRejectsOldKeyImmediately()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var oldKey = TestSignerKey.CreateEcdsa(0x11, SignatureScheme.Secp256r1Sha256);
            var newKey = TestSignerKey.CreateMlDsa65(0x22);

            CheckRotation(snapshot, settings, oldKey, newKey);
        }

        [TestMethod]
        [DataRow(3)]
        [DataRow(4)]
        [DataRow(8)]
        [DataRow(9)]
        public void IaraCrossFamilyRotationPreservesTheOriginalProxy(int openingScheme)
        {
            static TestSignerKey NewSigner(byte scheme)
            {
                var key = Neo.Wallets.KeyPair.Create(scheme);
                return TestSignerKey.CreateCustomForTesting(scheme, key.PublicKeyBytes, digest => key.Sign(digest));
            }

            var identity = NewSigner((byte)openingScheme);
            foreach (byte target in new byte[] { 3, 4, 8, 9 })
                if (target != openingScheme)
                    CheckRotation(CreateSnapshot(SaSettings), SaSettings, identity, NewSigner(target));
        }

        private static void CheckRotation(DataCache snapshot, ProtocolSettings settings,
            TestSignerKey oldKey, TestSignerKey newKey)
        {
            BootstrapAccount(snapshot, settings, oldKey, blockIndex: 1);
            RotateInitialCustody(snapshot, settings, oldKey, newKey);

            // Receiving address is preserved, epoch incremented to 2
            Array state = (Array)InvokeReadOnly(snapshot, settings, "getAccount", oldKey.AccountId.ToArray());
            Assert.AreEqual((BigInteger)newKey.SchemeId, state[1].GetInteger());
            Assert.AreSequenceEqual(newKey.KeyHash, state[2].GetSpan().ToArray());
            Assert.AreEqual((BigInteger)2, state[4].GetInteger());

            // Old key signature is rejected even under new epoch=2 (zero dual-active window!)
            Transaction oldSignedEpoch2 = MakeDailyTx(oldKey, settings, 2UL, 0UL, dsatx => BuildSingleProofBlob(oldKey.Sign(dsatx)));
            Assert.IsFalse(oldSignedEpoch2.VerifyWitnesses(settings, snapshot, 400_000_000));

            // Old epoch=1 signed by newKey is also rejected
            Transaction newSignedOldEpoch1 = MakeDailyTx(oldKey, settings, 1UL, 0UL, dsatx => BuildSingleProofBlob(newKey.Sign(dsatx)));
            Assert.IsFalse(newSignedOldEpoch1.VerifyWitnesses(settings, snapshot, 400_000_000));

            // New key at epoch=2 verifies under the exact original proxyAddress
            Transaction newSignedEpoch2 = MakeDailyTx(oldKey, settings, 2UL, 0UL, dsatx => BuildSingleProofBlob(newKey.Sign(dsatx)));
            Assert.AreEqual(oldKey.ProxyAddress, newSignedEpoch2.Sender);
            Assert.AreSequenceEqual(oldKey.ProxyScript, newSignedEpoch2.Witnesses[0].VerificationScript.ToArray());
            Assert.IsTrue(newSignedEpoch2.VerifyWitnesses(settings, snapshot, 400_000_000));
        }

        [TestMethod]
        public void ThresholdLifecycleEnforces40320BlockDelayAnd10Of10MlDsaCapacity()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateMlDsa65(0x01);
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            // Create & register 10 ML-DSA-65 roster members
            var roster = new List<TestSignerKey>();
            for (int i = 0; i < 10; i++)
            {
                var k = TestSignerKey.CreateMlDsa65((byte)(0x10 + i));
                roster.Add(k);
                using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)k.SchemeId, k.PublicKey]);
                Assert.AreEqual(VMState.HALT, reg.State);
                reg.SnapshotCache.Commit();
            }

            var sortedRoster = SortKeysAscending(roster);
            byte[][] memberHashes = sortedRoster.Select(r => r.KeyHash).ToArray();

            uint proposeHeight = 10;
            uint expiry = 500;
            byte m = 10;
            byte[] propPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(expiry, m, memberHashes);
            byte[] rid = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, propPayload);

            var membersArg = MembersParam(memberHashes);

            using (ApplicationEngine prop = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(proposeHeight),
                args: [custody.AccountId.ToArray(), (BigInteger)expiry, (BigInteger)m, membersArg, BuildSingleProofBlob(custody.Sign(rid))]))
            {
                Assert.AreEqual(VMState.HALT, prop.State, prop.FaultException?.ToString());
                Assert.AreSequenceEqual(rid, prop.ResultStack.Pop().GetSpan().ToArray());
                prop.SnapshotCache.Commit();
            }

            uint readyHeight = proposeHeight + SmartAccountProtocol.ThresholdDelayBlocks; // 40,330
            uint endHeight = readyHeight + SmartAccountProtocol.ThresholdWindowBlocks;    // 80,650

            // readyHeight - 1 MUST FAULT
            using (ApplicationEngine early = InvokeNative(snapshot, settings, "applyThreshold", persistingBlock: MakeBlock(readyHeight - 1),
                args: [custody.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.FAULT, early.State);
            }

            // Permissionless apply at readyHeight MUST HALT
            using (ApplicationEngine apply = InvokeNative(snapshot, settings, "applyThreshold", persistingBlock: MakeBlock(readyHeight),
                args: [custody.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, apply.State, apply.FaultException?.ToString());
                apply.SnapshotCache.Commit();
            }

            // Single-key tag 0x00 is rejected now that mode == 1
            Transaction singleBlocked = MakeDailyTx(custody, settings, 2UL, 1UL, dsatx => BuildSingleProofBlob(custody.Sign(dsatx)));
            Assert.IsFalse(singleBlocked.VerifyWitnesses(settings, snapshot, 400_000_000));

            // 10-of-10 ML-DSA-65 compact bitmask proofBlob = 33,093 B, InvocationScript = 33,096 B -> PASS!
            MintGas(snapshot, settings, custody.ProxyAddress, 10_00000000);
            Transaction tx10of10 = MakeDailyTx(custody, settings, 2UL, 1UL, dsatx =>
                BuildThresholdProofBlob(sortedRoster, sortedRoster.Select(k => (k, k.Sign(dsatx))).ToList()));
            Assert.HasCount(33096, tx10of10.Witnesses[0].InvocationScript.ToArray());
            Assert.IsTrue(tx10of10.VerifyWitnesses(settings, snapshot, 400_000_000));
            Assert.AreEqual(VerifyResult.Succeed, tx10of10.Verify(settings, snapshot, new TransactionVerificationContext(), []));

            // Mode 1 unified quorum authority: single custody 0x00 MUST FAULT on proposeThreshold & rotateCustody,
            // while M-of-N 0x02 bitmask quorum succeeds for proposeThreshold + cancelThreshold + rotateCustody!
            byte[] closePayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(readyHeight + 100, 0, [custody.KeyHash]);
            byte[] ridClose = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 2UL, 1UL, SmartAccountProtocol.AdminActionProposeThreshold, closePayload);
            using (ApplicationEngine singleProp = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(readyHeight + 1),
                args: [custody.AccountId.ToArray(), (BigInteger)(readyHeight + 100), BigInteger.Zero, MembersParam([custody.KeyHash]), BuildSingleProofBlob(custody.Sign(ridClose))]))
            {
                Assert.AreEqual(VMState.FAULT, singleProp.State);
            }

            byte[] closeQuorum = BuildThresholdProofBlob(sortedRoster, sortedRoster.Select(k => (k, k.Sign(ridClose))).ToList());
            using (ApplicationEngine propClose = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(readyHeight + 1),
                args: [custody.AccountId.ToArray(), (BigInteger)(readyHeight + 100), BigInteger.Zero, MembersParam([custody.KeyHash]), closeQuorum]))
            {
                Assert.AreEqual(VMState.HALT, propClose.State, propClose.FaultException?.ToString());
                propClose.SnapshotCache.Commit();
            }

            byte[] cancelDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 2UL, 1UL, SmartAccountProtocol.AdminActionCancelThreshold, ridClose);
            byte[] cancelQuorum = BuildThresholdProofBlob(sortedRoster, sortedRoster.Select(k => (k, k.Sign(cancelDigest))).ToList());
            using (ApplicationEngine cancel = InvokeNative(snapshot, settings, "cancelThreshold", persistingBlock: MakeBlock(readyHeight + 2),
                args: [custody.AccountId.ToArray(), ridClose, cancelQuorum]))
            {
                Assert.AreEqual(VMState.HALT, cancel.State, cancel.FaultException?.ToString());
                cancel.SnapshotCache.Commit();
            }

            // Quorum rotates custody in Mode 1 even without old single custody key (cancelThreshold bumped rosterGen 1 -> 2)
            var newCustody = roster[0];
            byte[] rotInMode1Payload = SmartAccountProtocol.ComputeRotatePayloadHash(newCustody.SchemeId, newCustody.KeyHash, readyHeight + 100);
            byte[] rotInMode1Digest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 2UL, 2UL, SmartAccountProtocol.AdminActionRotate, rotInMode1Payload);
            using (ApplicationEngine singleRot = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(readyHeight + 3),
                args: [custody.AccountId.ToArray(), (BigInteger)newCustody.SchemeId, newCustody.KeyHash, (BigInteger)(readyHeight + 100),
                    BuildSingleProofBlob(custody.Sign(rotInMode1Digest)), newCustody.Sign(rotInMode1Digest)]))
            {
                Assert.AreEqual(VMState.FAULT, singleRot.State);
            }
            byte[] quorumRotProof = BuildThresholdProofBlob(sortedRoster, sortedRoster.Select(k => (k, k.Sign(rotInMode1Digest))).ToList());
            using (ApplicationEngine quorumRot = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(readyHeight + 3),
                args: [custody.AccountId.ToArray(), (BigInteger)newCustody.SchemeId, newCustody.KeyHash, (BigInteger)(readyHeight + 100),
                    quorumRotProof, newCustody.Sign(rotInMode1Digest)]))
            {
                Assert.AreEqual(VMState.HALT, quorumRot.State, quorumRot.FaultException?.ToString());
                quorumRot.SnapshotCache.Commit();
            }

            // After cancellation, applyThreshold at future readyHeight MUST FAULT
            using ApplicationEngine afterCancel = InvokeNative(snapshot, settings, "applyThreshold",
                persistingBlock: MakeBlock(readyHeight + 1 + SmartAccountProtocol.ThresholdDelayBlocks),
                args: [custody.AccountId.ToArray()]);
            Assert.AreEqual(VMState.FAULT, afterCancel.State);
        }

        [TestMethod]
        public void ThresholdExpiredWindowFaultsAndCanSwitchBackToSingleKey()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateEcdsa(0x61);
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            var m1 = TestSignerKey.CreateEcdsa(0x62);
            var m2 = TestSignerKey.CreateMlDsa65(0x63);
            foreach (var mk in new[] { m1, m2 })
            {
                using ApplicationEngine r = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)mk.SchemeId, mk.PublicKey]);
                r.SnapshotCache.Commit();
            }
            var sortedTwo = SortKeysAscending([m1, m2]);
            byte[][] hashes = sortedTwo.Select(r => r.KeyHash).ToArray();
            var membersArg = MembersParam(hashes);

            byte[] prop1Payload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(100, 1, hashes);
            byte[] rid1 = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, prop1Payload);
            using (ApplicationEngine p1 = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(5),
                args: [custody.AccountId.ToArray(), (BigInteger)100, (BigInteger)1, membersArg, BuildSingleProofBlob(custody.Sign(rid1))]))
            {
                Assert.AreEqual(VMState.HALT, p1.State);
                p1.SnapshotCache.Commit();
            }

            uint ready = 5 + SmartAccountProtocol.ThresholdDelayBlocks;
            uint end = ready + SmartAccountProtocol.ThresholdWindowBlocks;

            // Expired (endHeight + 1) FAULTs
            using (ApplicationEngine late = InvokeNative(snapshot, settings, "applyThreshold", persistingBlock: MakeBlock(end + 1),
                args: [custody.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.FAULT, late.State);
            }

            // At endHeight it still succeeds (inclusive upper bound)
            using (ApplicationEngine onTime = InvokeNative(snapshot, settings, "applyThreshold", persistingBlock: MakeBlock(end),
                args: [custody.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, onTime.State);
                onTime.SnapshotCache.Commit();
            }

            // Now in mode == 1 (epoch=2, rosterGen=1), propose disabling back to single-key (signed by active M=1 quorum!) and apply
            uint h2 = end + 1;
            // A valid quorum signs each alternative independently. Only the incumbent's explicit hash is eligible.
            foreach (byte[][] targets in new byte[][][] { [], [sortedTwo[0].KeyHash], hashes })
            {
                byte[] payload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(h2 + 10, 0, targets);
                byte[] request = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    custody.AccountId, 2UL, 1UL, SmartAccountProtocol.AdminActionProposeThreshold, payload);
                using ApplicationEngine rejected = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(h2),
                    args: [custody.AccountId.ToArray(), (BigInteger)(h2 + 10), BigInteger.Zero, MembersParam(targets),
                        BuildThresholdProofBlob(sortedTwo, [(sortedTwo[0], sortedTwo[0].Sign(request))])]);
                Assert.AreEqual(VMState.FAULT, rejected.State);
                var unchanged = (Array)InvokeReadOnly(snapshot, settings, "getAccount", custody.AccountId.ToArray());
                Assert.IsTrue(unchanged[8].IsNull);
                Assert.AreEqual(BigInteger.One, unchanged[3].GetInteger());
            }
            byte[] prop2Payload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(h2 + 10, 0, [custody.KeyHash]);
            byte[] rid2 = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 2UL, 1UL, SmartAccountProtocol.AdminActionProposeThreshold, prop2Payload);
            byte[] disableAuth = BuildThresholdProofBlob(sortedTwo, [(sortedTwo[0], sortedTwo[0].Sign(rid2))]);
            using (ApplicationEngine p2 = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(h2),
                args: [custody.AccountId.ToArray(), (BigInteger)(h2 + 10), BigInteger.Zero, MembersParam([custody.KeyHash]), disableAuth]))
            {
                Assert.AreEqual(VMState.HALT, p2.State);
                p2.SnapshotCache.Commit();
            }

            using (ApplicationEngine a2 = InvokeNative(snapshot, settings, "applyThreshold",
                persistingBlock: MakeBlock(h2 + SmartAccountProtocol.ThresholdDelayBlocks),
                args: [custody.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, a2.State);
                a2.SnapshotCache.Commit();
            }

            Array state = (Array)InvokeReadOnly(snapshot, settings, "getAccount", custody.AccountId.ToArray());
            Assert.AreEqual((BigInteger)0, state[3].GetInteger()); // back to ModeSingleKey
            Assert.AreEqual((BigInteger)3, state[4].GetInteger()); // epoch 3
            Assert.AreEqual((BigInteger)2, state[5].GetInteger()); // rosterGen 2
        }

        [TestMethod]
        public void ThresholdSlhDsa8Of10VerifiesUnderCeilingAnd9Of10ProposalFaults()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateMlDsa65(0x41);
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            try
            {
                CryptoLib.SchemeStatusOverride = sid => sid == SignatureScheme.SlhDsaSha2128s ? SignatureSchemeStatus.Active : null;

                var roster = new List<TestSignerKey>();
                for (int i = 0; i < 10; i++)
                {
                    var k = TestSignerKey.CreateSlhDsa128s((byte)(0x30 + i));
                    roster.Add(k);
                    using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                        args: [(BigInteger)k.SchemeId, k.PublicKey]);
                    Assert.AreEqual(VMState.HALT, reg.State, reg.FaultException?.ToString());
                    reg.SnapshotCache.Commit();
                }

                var sortedRoster = SortKeysAscending(roster);
                byte[][] memberHashes = sortedRoster.Select(r => r.KeyHash).ToArray();
                var membersArg = MembersParam(memberHashes);

                // Worst-case heterogeneous check: [1 ECDSA + 9 SLH-DSA] at M=9 MUST FAULT even though [1 ECDSA + 8 SLH-DSA] fits!
                var ecKey = TestSignerKey.CreateEcdsa(0x3f);
                using (ApplicationEngine regEc = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)ecKey.SchemeId, ecKey.PublicKey]))
                {
                    Assert.AreEqual(VMState.HALT, regEc.State);
                    regEc.SnapshotCache.Commit();
                }
                var mixedRoster = SortKeysAscending([ecKey, .. roster.Take(9)]);
                byte[][] mixedHashes = mixedRoster.Select(r => r.KeyHash).ToArray();
                byte[] mixedPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(500, 9, mixedHashes);
                byte[] mixedRid = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, mixedPayload);
                using (ApplicationEngine propMixed = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(10),
                    args: [custody.AccountId.ToArray(), (BigInteger)500, (BigInteger)9, MembersParam(mixedHashes), BuildSingleProofBlob(custody.Sign(mixedRid))]))
                {
                    Assert.AreEqual(VMState.FAULT, propMixed.State);
                }

                // 9-of-10 SLH-DSA-SHA2-128s exceeds 67,072 B WitnessInvocationMaxBytes (70,710 B) -> proposeThreshold FAULTs
                byte[] prop9Payload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(500, 9, memberHashes);
                byte[] rid9 = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, prop9Payload);
                using (ApplicationEngine prop9 = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(10),
                    args: [custody.AccountId.ToArray(), (BigInteger)500, (BigInteger)9, membersArg, BuildSingleProofBlob(custody.Sign(rid9))]))
                {
                    Assert.AreEqual(VMState.FAULT, prop9.State);
                }

                // 8-of-10 SLH-DSA-SHA2-128s compact bitmask InvocationScript == 62,854 B (<= 67,072 B) -> PASS
                byte[] prop8Payload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(500, 8, memberHashes);
                byte[] rid8 = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, prop8Payload);
                using (ApplicationEngine prop8 = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(10),
                    args: [custody.AccountId.ToArray(), (BigInteger)500, (BigInteger)8, membersArg, BuildSingleProofBlob(custody.Sign(rid8))]))
                {
                    Assert.AreEqual(VMState.HALT, prop8.State, prop8.FaultException?.ToString());
                    prop8.SnapshotCache.Commit();
                }

                uint readyHeight = 10 + SmartAccountProtocol.ThresholdDelayBlocks;
                using (ApplicationEngine apply8 = InvokeNative(snapshot, settings, "applyThreshold", persistingBlock: MakeBlock(readyHeight),
                    args: [custody.AccountId.ToArray()]))
                {
                    Assert.AreEqual(VMState.HALT, apply8.State, apply8.FaultException?.ToString());
                    apply8.SnapshotCache.Commit();
                }

                MintGas(snapshot, settings, custody.ProxyAddress, 10_00000000);
                var selected8 = sortedRoster.Take(8).ToList();
                Transaction tx8of10 = MakeDailyTx(custody, settings, 2UL, 1UL, dsatx =>
                    BuildThresholdProofBlob(sortedRoster, selected8.Select(k => (k, k.Sign(dsatx))).ToList()), networkFee: 200_000_000);
                Assert.HasCount(62854, tx8of10.Witnesses[0].InvocationScript.ToArray());
                Assert.IsTrue(tx8of10.VerifyWitnesses(settings, snapshot, 200_000_000));
                Assert.AreEqual(VerifyResult.Succeed, tx8of10.Verify(settings, snapshot, new TransactionVerificationContext(), []));

                // Wallets.Helper.CalculateNetworkFee sizes 8-of-10 SLH-DSA (127.8M verify gas + ~62.9M byte fee) without deducting byte fee from 30 GAS MaxVerificationGas
                long sized8of10Fee = Neo.Wallets.Helper.CalculateNetworkFee(tx8of10, snapshot, settings);
                Assert.IsGreaterThan(190_000_000L, sized8of10Fee);
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = null;
            }
        }

        [TestMethod]
        public void Threshold4Of5MlDsa65AndAdversarialProofRejections()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateMlDsa65(0x51);
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            var roster = new List<TestSignerKey>();
            for (int i = 0; i < 5; i++)
            {
                var k = TestSignerKey.CreateMlDsa65((byte)(0x70 + i));
                roster.Add(k);
                using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)k.SchemeId, k.PublicKey]);
                Assert.AreEqual(VMState.HALT, reg.State);
                reg.SnapshotCache.Commit();
            }
            var outsider = TestSignerKey.CreateMlDsa65(0x9a);
            using (ApplicationEngine regOut = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                args: [(BigInteger)outsider.SchemeId, outsider.PublicKey]))
            {
                Assert.AreEqual(VMState.HALT, regOut.State);
                regOut.SnapshotCache.Commit();
            }

            var sortedRoster = SortKeysAscending(roster);
            byte[][] memberHashes = sortedRoster.Select(r => r.KeyHash).ToArray();
            byte[] propPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(500, 4, memberHashes);
            byte[] rid = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, propPayload);
            using (ApplicationEngine prop = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(10),
                args: [custody.AccountId.ToArray(), (BigInteger)500, (BigInteger)4, MembersParam(memberHashes), BuildSingleProofBlob(custody.Sign(rid))]))
            {
                Assert.AreEqual(VMState.HALT, prop.State, prop.FaultException?.ToString());
                prop.SnapshotCache.Commit();
            }
            using (ApplicationEngine apply = InvokeNative(snapshot, settings, "applyThreshold",
                persistingBlock: MakeBlock(10 + SmartAccountProtocol.ThresholdDelayBlocks),
                args: [custody.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, apply.State);
                apply.SnapshotCache.Commit();
            }

            MintGas(snapshot, settings, custody.ProxyAddress, 10_00000000);
            var signers4 = sortedRoster.Take(4).ToList();

            // Valid 4-of-5 ML-DSA-65 compact bitmask transaction succeeds
            Transaction validTx = MakeDailyTx(custody, settings, 2UL, 1UL, dsatx =>
                BuildThresholdProofBlob(sortedRoster, signers4.Select(k => (k, k.Sign(dsatx))).ToList()));
            Assert.IsTrue(validTx.VerifyWitnesses(settings, snapshot, 400_000_000));
            Assert.AreEqual(VerifyResult.Succeed, validTx.Verify(settings, snapshot, new TransactionVerificationContext(), []));

            // Out-of-bounds bit (bit 5 for N=5) with popcount 4 rejected
            Transaction outOfBoundsMaskTx = MakeDailyTx(custody, settings, 2UL, 1UL, dsatx =>
                BuildRawBitmaskProofBlob(0b100111, signers4.Select(k => k.Sign(dsatx)).ToList()));
            Assert.IsFalse(outOfBoundsMaskTx.VerifyWitnesses(settings, snapshot, 400_000_000));

            // Bitmask order mismatches signature order (bit 1..4 instead of 0..3) -> signature verification fails
            Transaction swappedBitmaskTx = MakeDailyTx(custody, settings, 2UL, 1UL, dsatx =>
                BuildRawBitmaskProofBlob(0b11110, signers4.Select(k => k.Sign(dsatx)).ToList()));
            Assert.IsFalse(swappedBitmaskTx.VerifyWitnesses(settings, snapshot, 400_000_000));

            // Zero mask or outsider keyHash cannot construct a valid bitmask
            Transaction zeroMaskTx = MakeDailyTx(custody, settings, 2UL, 1UL, _ => BuildRawBitmaskProofBlob(0, []));
            Assert.IsFalse(zeroMaskTx.VerifyWitnesses(settings, snapshot, 400_000_000));

            // Wrong signature count (m - 1 = 3) rejected
            Transaction shortCountTx = MakeDailyTx(custody, settings, 2UL, 1UL, dsatx =>
                BuildThresholdProofBlob(sortedRoster, signers4.Take(3).Select(k => (k, k.Sign(dsatx))).ToList()));
            Assert.IsFalse(shortCountTx.VerifyWitnesses(settings, snapshot, 400_000_000));

            // Tampered signature byte rejected
            Transaction tamperedSigTx = MakeDailyTx(custody, settings, 2UL, 1UL, dsatx =>
            {
                var entries = signers4.Select(k => (k, k.Sign(dsatx))).ToList();
                entries[2].Item2[10] ^= 0xff;
                return BuildThresholdProofBlob(sortedRoster, entries);
            });
            Assert.IsFalse(tamperedSigTx.VerifyWitnesses(settings, snapshot, 400_000_000));

            // Trailing garbage byte appended to 0x02 proof rejected
            Transaction trailingTx = MakeDailyTx(custody, settings, 2UL, 1UL, dsatx =>
            {
                byte[] valid = BuildThresholdProofBlob(sortedRoster, signers4.Select(k => (k, k.Sign(dsatx))).ToList());
                return [.. valid, 0x00];
            });
            Assert.IsFalse(trailingTx.VerifyWitnesses(settings, snapshot, 400_000_000));
        }

        [TestMethod]
        public void AdversarialRotateAndProposeThresholdFaultCases()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var oldKey = TestSignerKey.CreateEcdsa(0xa1, SignatureScheme.Secp256r1Sha256);
            var key2 = TestSignerKey.CreateMlDsa65(0xa2);
            var key3 = TestSignerKey.CreateMlDsa65(0xa3);
            BootstrapAccount(snapshot, settings, oldKey, blockIndex: 1);

            foreach (var k in new[] { key2, key3 })
            {
                using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)k.SchemeId, k.PublicKey]);
                Assert.AreEqual(VMState.HALT, reg.State);
                reg.SnapshotCache.Commit();
            }

            // 1. Expired expiryBlock < currentHeight FAULTs
            uint blockHeight = 20;
            byte[] pExpired = SmartAccountProtocol.ComputeRotatePayloadHash(key2.SchemeId, key2.KeyHash, 19);
            byte[] dExpired = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                oldKey.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRotate, pExpired);
            using (ApplicationEngine rotExpired = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(blockHeight),
                args: [oldKey.AccountId.ToArray(), (BigInteger)key2.SchemeId, key2.KeyHash, (BigInteger)19, BuildSingleProofBlob(oldKey.Sign(dExpired)), key2.Sign(dExpired)]))
            {
                Assert.AreEqual(VMState.FAULT, rotExpired.State);
            }

            // 2. Identical keyHash FAULTs
            byte[] pSame = SmartAccountProtocol.ComputeRotatePayloadHash(oldKey.SchemeId, oldKey.KeyHash, 50);
            byte[] dSame = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                oldKey.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRotate, pSame);
            using (ApplicationEngine rotSame = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(blockHeight),
                args: [oldKey.AccountId.ToArray(), (BigInteger)oldKey.SchemeId, oldKey.KeyHash, (BigInteger)50, BuildSingleProofBlob(oldKey.Sign(dSame)), oldKey.Sign(dSame)]))
            {
                Assert.AreEqual(VMState.FAULT, rotSame.State);
            }

            // 3. Forged oldAuth or forged newSig FAULTs
            byte[] pValid = SmartAccountProtocol.ComputeRotatePayloadHash(key2.SchemeId, key2.KeyHash, 50);
            byte[] dValid = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                oldKey.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRotate, pValid);
            byte[] badOldAuth = BuildSingleProofBlob(oldKey.Sign(dValid));
            badOldAuth[3] ^= 0xff;
            using (ApplicationEngine rotBadOld = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(blockHeight),
                args: [oldKey.AccountId.ToArray(), (BigInteger)key2.SchemeId, key2.KeyHash, (BigInteger)50, badOldAuth, key2.Sign(dValid)]))
            {
                Assert.AreEqual(VMState.FAULT, rotBadOld.State);
            }
            byte[] badNewSig = key2.Sign(dValid);
            badNewSig[0] ^= 0xff;
            using (ApplicationEngine rotBadNew = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(blockHeight),
                args: [oldKey.AccountId.ToArray(), (BigInteger)key2.SchemeId, key2.KeyHash, (BigInteger)50, BuildSingleProofBlob(oldKey.Sign(dValid)), badNewSig]))
            {
                Assert.AreEqual(VMState.FAULT, rotBadNew.State);
            }

            // 4. Malformed proposeThreshold cases FAULT in single-key mode (m==0, m>N, duplicate, unsorted)
            byte[][] sortedTwo = [key2.KeyHash, key3.KeyHash];
            SortMembersAscending(sortedTwo);
            byte[][] unsortedTwo = [sortedTwo[1], sortedTwo[0]];
            byte[][] dupTwo = [sortedTwo[0], sortedTwo[0]];

            foreach (var (mVal, list) in new (int, byte[][])[] { (0, System.Array.Empty<byte[]>()), (3, sortedTwo), (2, unsortedTwo), (2, dupTwo) })
            {
                byte[] pp = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(100, (byte)mVal, list);
                byte[] dp = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    oldKey.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, pp);
                using ApplicationEngine badProp = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(blockHeight),
                    args: [oldKey.AccountId.ToArray(), (BigInteger)100, (BigInteger)mVal, MembersParam(list), BuildSingleProofBlob(oldKey.Sign(dp))]);
                Assert.AreEqual(VMState.FAULT, badProp.State);
            }

            // 5. Propose valid 2-of-2 threshold at epoch=1, then rotate custody to key2 (epoch -> 2):
            //    pending proposal must fail at readyHeight due to epoch mismatch, AND replaying epoch=1 sig must FAULT.
            byte[] propOkPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(100, 2, sortedTwo);
            byte[] propOkDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                oldKey.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, propOkPayload);
            using (ApplicationEngine propOk = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(blockHeight),
                args: [oldKey.AccountId.ToArray(), (BigInteger)100, (BigInteger)2, MembersParam(sortedTwo), BuildSingleProofBlob(oldKey.Sign(propOkDigest))]))
            {
                Assert.AreEqual(VMState.HALT, propOk.State, propOk.FaultException?.ToString());
                propOk.SnapshotCache.Commit();
            }

            byte[] validOldAuthEpoch1 = BuildSingleProofBlob(oldKey.Sign(dValid));
            byte[] validKey2SigEpoch1 = key2.Sign(dValid);
            using (ApplicationEngine rotOk = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(blockHeight + 1),
                args: [oldKey.AccountId.ToArray(), (BigInteger)key2.SchemeId, key2.KeyHash, (BigInteger)50, validOldAuthEpoch1, validKey2SigEpoch1]))
            {
                Assert.AreEqual(VMState.HALT, rotOk.State, rotOk.FaultException?.ToString());
                Assert.Contains(n =>
                    n.EventName == SmartAccountProtocol.EventThresholdCancelled
                    && n.State[1].GetSpan().SequenceEqual(propOkDigest), rotOk.Notifications);
                rotOk.SnapshotCache.Commit();
            }

            // Rotating custody purges any stale 0x58 pending threshold proposal atomically
            Array afterRotateState = (Array)InvokeReadOnly(snapshot, settings, "getAccount", oldKey.AccountId.ToArray());
            Assert.IsTrue(afterRotateState[8].IsNull);

            // Replay of already-used epoch=1 signatures at epoch=2 FAULTs
            using (ApplicationEngine replayRot = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(blockHeight + 2),
                args: [oldKey.AccountId.ToArray(), (BigInteger)key2.SchemeId, key2.KeyHash, (BigInteger)50, validOldAuthEpoch1, validKey2SigEpoch1]))
            {
                Assert.AreEqual(VMState.FAULT, replayRot.State);
            }

            // Pending epoch=1 threshold proposal was deleted during custody rotation -> FAULTs at readyHeight
            using ApplicationEngine staleApply = InvokeNative(snapshot, settings, "applyThreshold",
                persistingBlock: MakeBlock(blockHeight + SmartAccountProtocol.ThresholdDelayBlocks),
                args: [oldKey.AccountId.ToArray()]);
            Assert.AreEqual(VMState.FAULT, staleApply.State);
        }

        [TestMethod]
        public void CancelThresholdWorksForCustodyInSingleModeAndRejectsSingleProofInThresholdMode()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateMlDsa65(0xb1);
            var m1 = TestSignerKey.CreateMlDsa65(0xb2);
            var m2 = TestSignerKey.CreateMlDsa65(0xb3);
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            foreach (var mk in new[] { m1, m2 })
            {
                using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)mk.SchemeId, mk.PublicKey]);
                Assert.AreEqual(VMState.HALT, reg.State);
                reg.SnapshotCache.Commit();
            }

            var sortedTwo = SortKeysAscending([m1, m2]);
            byte[][] hashes = sortedTwo.Select(r => r.KeyHash).ToArray();

            // In Mode 0 (Single-Key), custody can propose and cancel its own typo'd 0x58 proposal using tag 0x00 proof
            byte[] propPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(100, 2, hashes);
            byte[] rid0 = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, propPayload);
            using (ApplicationEngine p0 = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(5),
                args: [custody.AccountId.ToArray(), (BigInteger)100, (BigInteger)2, MembersParam(hashes), BuildSingleProofBlob(custody.Sign(rid0))]))
            {
                Assert.AreEqual(VMState.HALT, p0.State, p0.FaultException?.ToString());
                p0.SnapshotCache.Commit();
            }

            byte[] cancelDigest0 = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionCancelThreshold, rid0);
            byte[] badSigProof = BuildSingleProofBlob(custody.Sign(cancelDigest0));
            badSigProof[5] ^= 0xff;
            using (ApplicationEngine cancelForged = InvokeNative(snapshot, settings, "cancelThreshold", persistingBlock: MakeBlock(6),
                args: [custody.AccountId.ToArray(), rid0, badSigProof]))
            {
                Assert.AreEqual(VMState.FAULT, cancelForged.State);
            }

            byte[] wrongTagProof = BuildBootstrapProofBlob(custody.SchemeId, custody.PublicKey, custody.Sign(cancelDigest0));
            using (ApplicationEngine cancelWrongTag = InvokeNative(snapshot, settings, "cancelThreshold", persistingBlock: MakeBlock(6),
                args: [custody.AccountId.ToArray(), rid0, wrongTagProof]))
            {
                Assert.AreEqual(VMState.FAULT, cancelWrongTag.State);
            }

            using (ApplicationEngine cancelSingleOk = InvokeNative(snapshot, settings, "cancelThreshold", persistingBlock: MakeBlock(6),
                args: [custody.AccountId.ToArray(), rid0, BuildSingleProofBlob(custody.Sign(cancelDigest0))]))
            {
                Assert.AreEqual(VMState.HALT, cancelSingleOk.State, cancelSingleOk.FaultException?.ToString());
                Assert.Contains(n =>
                    n.EventName == SmartAccountProtocol.EventThresholdCancelled
                    && n.State[1].GetSpan().SequenceEqual(rid0), cancelSingleOk.Notifications);
                cancelSingleOk.SnapshotCache.Commit();
            }

            Array afterCancel0 = (Array)InvokeReadOnly(snapshot, settings, "getAccount", custody.AccountId.ToArray());
            Assert.IsTrue(afterCancel0[8].IsNull);
            Assert.AreEqual((BigInteger)1, afterCancel0[5].GetInteger()); // cancelThreshold bumped rosterGen 0 -> 1

            // Replaying cancelled rid0 proof MUST FAULT (cancelThreshold replay guard!)
            using (ApplicationEngine pReplay = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(7),
                args: [custody.AccountId.ToArray(), (BigInteger)100, (BigInteger)2, MembersParam(hashes), BuildSingleProofBlob(custody.Sign(rid0))]))
            {
                Assert.AreEqual(VMState.FAULT, pReplay.State);
            }

            // Fresh 2-of-2 proposal signed at (epoch=1, rosterGen=1) and apply -> Mode 1 (epoch=2, rosterGen=2)
            byte[] rid1Fresh = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 1UL, SmartAccountProtocol.AdminActionProposeThreshold, propPayload);
            using (ApplicationEngine p1 = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(7),
                args: [custody.AccountId.ToArray(), (BigInteger)100, (BigInteger)2, MembersParam(hashes), BuildSingleProofBlob(custody.Sign(rid1Fresh))]))
            {
                Assert.AreEqual(VMState.HALT, p1.State);
                p1.SnapshotCache.Commit();
            }
            uint ready1 = 7 + SmartAccountProtocol.ThresholdDelayBlocks;
            using (ApplicationEngine a1 = InvokeNative(snapshot, settings, "applyThreshold", persistingBlock: MakeBlock(ready1),
                args: [custody.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, a1.State);
                a1.SnapshotCache.Commit();
            }

            // Now in Mode 1 (epoch=2, rosterGen=2): propose disabling back to Mode 0 (quorum authorized!),
            // verify custody 0x00 cancel FAULTs, quorum 0x02 succeeds and bumps rosterGen 2 -> 3
            byte[] closePayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(ready1 + 100, 0, [custody.KeyHash]);
            byte[] ridClose = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 2UL, 2UL, SmartAccountProtocol.AdminActionProposeThreshold, closePayload);
            byte[] propCloseQuorum = BuildThresholdProofBlob(sortedTwo, sortedTwo.Select(k => (k, k.Sign(ridClose))).ToList());
            using (ApplicationEngine pClose = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(ready1 + 1),
                args: [custody.AccountId.ToArray(), (BigInteger)(ready1 + 100), BigInteger.Zero, MembersParam([custody.KeyHash]), propCloseQuorum]))
            {
                Assert.AreEqual(VMState.HALT, pClose.State);
                pClose.SnapshotCache.Commit();
            }

            byte[] cancelDigest1 = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 2UL, 2UL, SmartAccountProtocol.AdminActionCancelThreshold, ridClose);
            using (ApplicationEngine singleInThresholdMode = InvokeNative(snapshot, settings, "cancelThreshold", persistingBlock: MakeBlock(ready1 + 2),
                args: [custody.AccountId.ToArray(), ridClose, BuildSingleProofBlob(custody.Sign(cancelDigest1))]))
            {
                Assert.AreEqual(VMState.FAULT, singleInThresholdMode.State);
            }

            byte[] quorumProof = BuildThresholdProofBlob(sortedTwo, [(sortedTwo[0], sortedTwo[0].Sign(cancelDigest1)), (sortedTwo[1], sortedTwo[1].Sign(cancelDigest1))]);
            using (ApplicationEngine quorumOk = InvokeNative(snapshot, settings, "cancelThreshold", persistingBlock: MakeBlock(ready1 + 2),
                args: [custody.AccountId.ToArray(), ridClose, quorumProof]))
            {
                Assert.AreEqual(VMState.HALT, quorumOk.State, quorumOk.FaultException?.ToString());
                quorumOk.SnapshotCache.Commit();
            }

            // Replaying cancelled propCloseQuorum in Mode 1 also FAULTs
            using (ApplicationEngine replayClose = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(ready1 + 3),
                args: [custody.AccountId.ToArray(), (BigInteger)(ready1 + 100), BigInteger.Zero, MembersParam([custody.KeyHash]), propCloseQuorum]))
            {
                Assert.AreEqual(VMState.FAULT, replayClose.State);
            }
        }

        [TestMethod]
        public void ScopedSessionKeyEnforcesExpiryContractScopeAndAutoInvalidatesOnRotation()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateMlDsa65(0xc1);
            var sessionKey = TestSignerKey.CreateEcdsa(0xc2, SignatureScheme.Secp256r1Sha256);
            var sessionKey2 = TestSignerKey.CreateEcdsa(0xc4, SignatureScheme.Secp256r1Sha256);
            var nextCustody = TestSignerKey.CreateMlDsa65(0xc3);
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            // Cross-check the wallet's first-grant model against persisted schema-1 bytes.
            var contractId = NativeContract.SmartAccount.Id;
            StorageKey SessionSlot(byte[] keyHash) => StorageKey.Create(contractId,
                SmartAccountProtocol.PrefixSessionKey, custody.AccountId.ToArray().Concat(keyHash).ToArray());
            var firstSlot = SessionSlot(sessionKey.KeyHash);
            var secondSlot = SessionSlot(sessionKey2.KeyHash);
            var controlSlot = StorageKey.Create(contractId, SmartAccountProtocol.PrefixAccountControl, custody.AccountId.ToArray());
            var registrySlot = StorageKey.Create(contractId, SmartAccountProtocol.PrefixKeyRegistry, custody.KeyHash);
            Assert.AreEqual(1990, sizeof(int) + registrySlot.Key.Length + snapshot.TryGet(registrySlot)!.Value.Length);

            foreach (var k in new[] { sessionKey, sessionKey2, nextCustody })
            {
                using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)k.SchemeId, k.PublicKey]);
                Assert.AreEqual(VMState.HALT, reg.State);
                reg.SnapshotCache.Commit();
            }

            UInt160 allowedContract = NativeContract.GAS.Hash;
            uint sessionValidUntil = 150;
            ulong maxFeePerTx = 200_000_000UL;
            uint adminExpiry = 50;

            // Cannot grant session pointing to SmartAccount core itself (privilege escalation guard)
            byte[] badPayload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessionKey.KeyHash, SmartAccountProtocol.SessionScopeDirectContract,
                NativeContract.SmartAccount.Hash, sessionValidUntil, maxFeePerTx, adminExpiry, 0UL);
            byte[] badDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, badPayload);
            using (ApplicationEngine badGrant = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(5),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, NativeContract.SmartAccount.Hash.ToArray(),
                    (BigInteger)sessionValidUntil, (BigInteger)maxFeePerTx,
                    System.Array.Empty<byte>(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(badDigest))]))
            {
                Assert.AreEqual(VMState.FAULT, badGrant.State);
            }

            // Grant session scoped strictly to NativeContract.GAS.Hash until block 150 with maxFeePerTx = 2 GAS
            byte[] grantPayload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessionKey.KeyHash, SmartAccountProtocol.SessionScopeDirectContract,
                allowedContract, sessionValidUntil, maxFeePerTx, adminExpiry, 0UL);
            byte[] grantDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, grantPayload);
            long firstGrantFee;
            using (ApplicationEngine grant = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(5),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, allowedContract.ToArray(),
                    (BigInteger)sessionValidUntil, (BigInteger)maxFeePerTx,
                    System.Array.Empty<byte>(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(grantDigest))]))
            {
                Assert.AreEqual(VMState.HALT, grant.State, grant.FaultException?.ToString());
                Assert.Contains(n => n.EventName == SmartAccountProtocol.EventSessionKeyGranted, grant.Notifications);
                firstGrantFee = grant.FeeConsumed;
                grant.SnapshotCache.Commit();
            }

            Assert.AreEqual(115, sizeof(int) + firstSlot.Key.Length + snapshot.TryGet(firstSlot)!.Value.Length);

            Array info = (Array)InvokeReadOnly(snapshot, settings, "getSessionKey", custody.AccountId.ToArray(), sessionKey.KeyHash);
            Assert.AreEqual(8, info.Count);
            Assert.AreEqual((BigInteger)sessionValidUntil, info[0].GetInteger());
            Assert.AreSequenceEqual(allowedContract.ToArray(), info[1].GetSpan().ToArray());
            Assert.AreEqual((BigInteger)SmartAccountProtocol.SessionScopeDirectContract, info[4].GetInteger());
            Assert.AreEqual((BigInteger)maxFeePerTx, info[5].GetInteger());
            Assert.AreEqual((BigInteger)0, info[6].GetInteger());

            Transaction BuildSessionTx(WitnessScope scope, UInt160[] allowed, uint txValidUntil, long netFee = 120_000_000, long sysFee = 0)
            {
                var tx = new Transaction
                {
                    Version = 0,
                    Nonce = 900 + txValidUntil + (uint)(netFee / 1_000_000),
                    SystemFee = sysFee,
                    NetworkFee = netFee,
                    ValidUntilBlock = txValidUntil,
                    Attributes = [],
                    Signers = [new Signer { Account = custody.ProxyAddress, Scopes = scope, AllowedContracts = allowed }],
                    Script = new byte[] { (byte)OpCode.PUSH1 },
                    Witnesses = []
                };
                byte[] dsatx = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    custody.AccountId, 1UL, 0UL, tx.Hash.GetSpan());
                tx.Witnesses = [new Witness
                {
                    InvocationScript = PushMinimal(BuildSessionProofBlob(sessionKey.KeyHash, sessionKey.Sign(dsatx))),
                    VerificationScript = custody.ProxyScript
                }];
                return tx;
            }

            // Valid scoped session transaction (exact CustomContracts = [GAS], ValidUntilBlock <= 150, fee <= maxFeePerTx) passes!
            MintGas(snapshot, settings, custody.ProxyAddress, 10_00000000);
            Transaction validSessionTx = BuildSessionTx(WitnessScope.CustomContracts, [allowedContract], 150);
            Assert.IsTrue(validSessionTx.VerifyWitnesses(settings, snapshot, 400_000_000));
            Assert.AreEqual(VerifyResult.Succeed, validSessionTx.Verify(settings, snapshot, new TransactionVerificationContext(), []));

            // Fee-drain check: NetworkFee + SystemFee exceeding maxFeePerTx MUST FAIL
            Assert.IsFalse(BuildSessionTx(WitnessScope.CustomContracts, [allowedContract], 150, netFee: 200_000_001, sysFee: 0)
                .VerifyWitnesses(settings, snapshot, 300_000_000));
            Assert.IsFalse(BuildSessionTx(WitnessScope.CustomContracts, [allowedContract], 150, netFee: 100_000_000, sysFee: 100_000_001)
                .VerifyWitnesses(settings, snapshot, 300_000_000));

            // Wrong scope (CalledByEntry / Global / extra contract / wrong contract) MUST FAIL
            Assert.IsFalse(BuildSessionTx(WitnessScope.CalledByEntry, [], 150).VerifyWitnesses(settings, snapshot, 400_000_000));
            Assert.IsFalse(BuildSessionTx(WitnessScope.Global, [], 150).VerifyWitnesses(settings, snapshot, 400_000_000));
            Assert.IsFalse(BuildSessionTx(WitnessScope.CustomContracts, [allowedContract, NativeContract.NEO.Hash], 150).VerifyWitnesses(settings, snapshot, 400_000_000));
            Assert.IsFalse(BuildSessionTx(WitnessScope.CustomContracts, [NativeContract.NEO.Hash], 150).VerifyWitnesses(settings, snapshot, 400_000_000));

            // Transaction ValidUntilBlock exceeding sessionValidUntil MUST FAIL
            Assert.IsFalse(BuildSessionTx(WitnessScope.CustomContracts, [allowedContract], 151).VerifyWitnesses(settings, snapshot, 400_000_000));

            // Revoke session key works and blocks immediately
            byte[] revokePayload = SmartAccountProtocol.ComputeRevokeSessionPayloadHash(sessionKey.KeyHash, adminExpiry);
            byte[] revokeDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRevokeSession, revokePayload);
            using (ApplicationEngine rev = InvokeNative(snapshot, settings, "revokeSessionKey", persistingBlock: MakeBlock(6),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash, (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(revokeDigest))]))
            {
                Assert.AreEqual(VMState.HALT, rev.State, rev.FaultException?.ToString());
                Assert.Contains(n => n.EventName == SmartAccountProtocol.EventSessionKeyRevoked, rev.Notifications);
                var tombstone = rev.SnapshotCache.TryGet(firstSlot)!.Value;
                Assert.AreEqual(82, sizeof(int) + firstSlot.Key.Length + tombstone.Length);
                Assert.AreEqual(7, rev.CalculateChargableSize(firstSlot, tombstone, null, out _));
                rev.SnapshotCache.Commit();
            }
            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "getSessionKey", custody.AccountId.ToArray(), sessionKey.KeyHash).IsNull);
            Assert.IsFalse(validSessionTx.VerifyWitnesses(settings, snapshot, 400_000_000));

            // Revoked tombstone blocks replaying grantDigest AND blocks double-revocation in the same (epoch=1, rosterGen=0, sessionEpoch=0)
            using (ApplicationEngine replayRevokedGrant = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(7),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, allowedContract.ToArray(),
                    (BigInteger)sessionValidUntil, (BigInteger)maxFeePerTx,
                    System.Array.Empty<byte>(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(grantDigest))]))
            {
                Assert.AreEqual(VMState.FAULT, replayRevokedGrant.State);
            }
            using (ApplicationEngine doubleRev = InvokeNative(snapshot, settings, "revokeSessionKey", persistingBlock: MakeBlock(7),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash, (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(revokeDigest))]))
            {
                Assert.AreEqual(VMState.FAULT, doubleRev.State);
            }

            // Grant distinct sessionKey2 at (epoch=1, sessionEpoch=0), then call revokeAllSessions -> sessionEpoch=1 auto-invalidates in O(1)!
            byte[] grant2Payload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessionKey2.KeyHash, SmartAccountProtocol.SessionScopeDirectContract,
                allowedContract, sessionValidUntil, maxFeePerTx, adminExpiry, 0UL);
            byte[] grant2Digest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, grant2Payload);
            using (ApplicationEngine grantRe = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(7),
                args: [custody.AccountId.ToArray(), sessionKey2.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, allowedContract.ToArray(),
                    (BigInteger)sessionValidUntil, (BigInteger)maxFeePerTx,
                    System.Array.Empty<byte>(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(grant2Digest))]))
            {
                Assert.AreEqual(VMState.HALT, grantRe.State, grantRe.FaultException?.ToString());
                grantRe.SnapshotCache.Commit();
            }
            byte[] beforeInvalidation = snapshot.TryGet(secondSlot)!.Value.ToArray();
            byte[] revokeAllPayload = SmartAccountProtocol.ComputeRevokeAllSessionsPayloadHash(adminExpiry, 0UL);
            byte[] revokeAllDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRevokeAllSessions, revokeAllPayload);
            using (ApplicationEngine revAll = InvokeNative(snapshot, settings, "revokeAllSessions", persistingBlock: MakeBlock(7),
                args: [custody.AccountId.ToArray(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(revokeAllDigest))]))
            {
                Assert.AreEqual(VMState.HALT, revAll.State, revAll.FaultException?.ToString());
                Assert.Contains(n => n.EventName == SmartAccountProtocol.EventAllSessionsRevoked, revAll.Notifications);
                var updatedControl = revAll.SnapshotCache.TryGet(controlSlot)!.Value;
                Assert.AreEqual(17, revAll.CalculateChargableSize(controlSlot, updatedControl, null, out _));
                revAll.SnapshotCache.Commit();
            }
            Assert.AreSequenceEqual(beforeInvalidation, snapshot.TryGet(secondSlot)!.Value.ToArray());
            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "getSessionKey", custody.AccountId.ToArray(), sessionKey2.KeyHash).IsNull);
            Assert.IsFalse(validSessionTx.VerifyWitnesses(settings, snapshot, 400_000_000));

            // Replaying sessionEpoch=0 grant2Digest after revokeAllSessions MUST FAULT (sessionEpoch binding!)
            using (ApplicationEngine replayOldEpochGrant = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(8),
                args: [custody.AccountId.ToArray(), sessionKey2.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, allowedContract.ToArray(),
                    (BigInteger)sessionValidUntil, (BigInteger)maxFeePerTx,
                    System.Array.Empty<byte>(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(grant2Digest))]))
            {
                Assert.AreEqual(VMState.FAULT, replayOldEpochGrant.State);
            }

            // Same proof shape and CPU cost. Only the pre-existing slot changes the storage charge.
            foreach (var (key, slot, charge) in new[] { (sessionKey, firstSlot, 40L), (sessionKey2, secondSlot, 15L) })
            {
                byte[] payload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                    key.KeyHash, SmartAccountProtocol.SessionScopeDirectContract,
                    allowedContract, sessionValidUntil, maxFeePerTx, adminExpiry, 1UL);
                byte[] digest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, payload);
                using ApplicationEngine grant2 = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(8),
                    args: [custody.AccountId.ToArray(), key.KeyHash,
                        (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, allowedContract.ToArray(),
                        (BigInteger)sessionValidUntil, (BigInteger)maxFeePerTx,
                        System.Array.Empty<byte>(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(digest))]);
                Assert.AreEqual(VMState.HALT, grant2.State, grant2.FaultException?.ToString());
                Assert.AreEqual((115L - charge) * grant2.StoragePrice, firstGrantFee - grant2.FeeConsumed);
                Assert.AreEqual(115, sizeof(int) + slot.Key.Length + grant2.SnapshotCache.TryGet(slot)!.Value.Length);
                grant2.SnapshotCache.Commit();
            }
            byte[] rotPayload = SmartAccountProtocol.ComputeRotatePayloadHash(nextCustody.SchemeId, nextCustody.KeyHash, adminExpiry);
            byte[] rotDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRotate, rotPayload);
            using (ApplicationEngine rot = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(9),
                args: [custody.AccountId.ToArray(), (BigInteger)nextCustody.SchemeId, nextCustody.KeyHash, (BigInteger)adminExpiry,
                    BuildSingleProofBlob(custody.Sign(rotDigest)), nextCustody.Sign(rotDigest)]))
            {
                Assert.AreEqual(VMState.HALT, rot.State, rot.FaultException?.ToString());
                rot.SnapshotCache.Commit();
            }
            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "getSessionKey", custody.AccountId.ToArray(), sessionKey.KeyHash).IsNull);
            Assert.IsFalse(validSessionTx.VerifyWitnesses(settings, snapshot, 400_000_000));
        }

        [TestMethod]
        public void CalledByGuardSessionEnforcesLayer2GuardWithoutHooksAndExposesGetTxSessionKey()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateMlDsa65(0xe1);
            var agentKey = TestSignerKey.CreateEcdsa(0xe2, SignatureScheme.Secp256r1Sha256);
            var recipient = new UInt160(Enumerable.Repeat((byte)0x99, 20).ToArray());
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            using (ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                args: [(BigInteger)agentKey.SchemeId, agentKey.PublicKey]))
            {
                Assert.AreEqual(VMState.HALT, reg.State);
                reg.SnapshotCache.Commit();
            }

            // Deploy minimal Layer-2 AgentPolicyGuard contract that verifies getTxSessionKey(accountId) == expectedSession and calls GAS.transfer(proxy, recipient, amount, null)
            byte[] guardScript;
            using (ScriptBuilder gb = new())
            {
                gb.Emit(OpCode.INITSLOT, [0, 5]);
                // Call SmartAccount.getTxSessionKey(accountId)
                gb.Emit(OpCode.LDARG0);
                gb.EmitPush(1);
                gb.Emit(OpCode.PACK);
                gb.EmitPush((int)CallFlags.ReadStates);
                gb.EmitPush("getTxSessionKey");
                gb.EmitPush(NativeContract.SmartAccount.Hash.ToArray());
                gb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                gb.Emit(OpCode.LDARG2);
                gb.Emit(OpCode.EQUAL);
                gb.Emit(OpCode.ASSERT);
                // Call GAS.transfer(proxy, recipient, amount, null)
                gb.Emit(OpCode.PUSHNULL);
                gb.Emit(OpCode.LDARG4);
                gb.Emit(OpCode.LDARG3);
                gb.Emit(OpCode.LDARG1);
                gb.EmitPush(4);
                gb.Emit(OpCode.PACK);
                gb.EmitPush((int)CallFlags.All);
                gb.EmitPush("transfer");
                gb.EmitPush(NativeContract.GAS.Hash.ToArray());
                gb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                gb.Emit(OpCode.RET);
                guardScript = gb.ToArray();
            }
            var nef = new NefFile
            {
                Compiler = "test-guard",
                Source = string.Empty,
                Tokens = [],
                Script = guardScript
            };
            nef.CheckSum = NefFile.ComputeChecksum(nef);
            var manifest = new ContractManifest
            {
                Name = "AgentPolicyGuard",
                Groups = [],
                SupportedStandards = [],
                Abi = new ContractAbi
                {
                    Methods =
                    [
                        new ContractMethodDescriptor
                        {
                            Name = "execute",
                            Offset = 0,
                            Safe = false,
                            ReturnType = ContractParameterType.Boolean,
                            Parameters =
                            [
                                new ContractParameterDefinition { Name = "accountId", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "proxy", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "expectedSession", Type = ContractParameterType.ByteArray },
                                new ContractParameterDefinition { Name = "recipient", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "amount", Type = ContractParameterType.Integer },
                            ]
                        }
                    ],
                    Events = []
                },
                Permissions = [ContractPermission.DefaultPermission],
                Trusts = WildcardContainer<ContractPermissionDescriptor>.CreateWildcard(),
                Extra = null
            };
            UInt160 guardHash = Neo.SmartContract.Helper.GetContractHash(UInt160.Zero, nef.CheckSum, manifest.Name);
            snapshot.AddContract(guardHash, new ContractState { Id = 777, UpdateCounter = 0, Hash = guardHash, Nef = nef, Manifest = manifest });
            MintGas(snapshot, settings, custody.ProxyAddress, 10_00000000);

            // Grant agent session in Mode 2 (CalledByGuard = guardHash), maxFeePerTx = 2 GAS
            uint validUntil = 200;
            uint adminExpiry = 50;
            ulong maxFee = 200_000_000UL;
            byte[] grantPayload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                agentKey.KeyHash, SmartAccountProtocol.SessionScopeCalledByGuard, guardHash, validUntil, maxFee, adminExpiry, 0UL);
            byte[] grantDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, grantPayload);
            using (ApplicationEngine grant = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(3),
                args: [custody.AccountId.ToArray(), agentKey.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeCalledByGuard, guardHash.ToArray(),
                    (BigInteger)validUntil, (BigInteger)maxFee,
                    System.Array.Empty<byte>(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(grantDigest))]))
            {
                Assert.AreEqual(VMState.HALT, grant.State, grant.FaultException?.ToString());
                grant.SnapshotCache.Commit();
            }

            // Build tx calling guard.execute(...) with WitnessRules([Allow(CalledByContract(guardHash))])
            byte[] guardCallScript;
            using (ScriptBuilder sb = new())
            {
                sb.EmitDynamicCall(guardHash, "execute", CallFlags.All,
                    custody.AccountId.ToArray(), custody.ProxyAddress.ToArray(), agentKey.KeyHash, recipient.ToArray(), 50_000_000L);
                guardCallScript = sb.ToArray();
            }
            var txGuard = new Transaction
            {
                Version = 0,
                Nonce = 444,
                SystemFee = 50_000_000,
                NetworkFee = 100_000_000,
                ValidUntilBlock = validUntil,
                Attributes = [],
                Signers =
                [
                    new Signer
                    {
                        Account = custody.ProxyAddress,
                        Scopes = WitnessScope.WitnessRules,
                        Rules = [new WitnessRule { Action = WitnessRuleAction.Allow, Condition = new CalledByContractCondition { Hash = guardHash } }]
                    }
                ],
                Script = guardCallScript,
                Witnesses = []
            };
            byte[] txDigest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, txGuard.Hash.GetSpan());
            txGuard.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSessionProofBlob(agentKey.KeyHash, agentKey.Sign(txDigest))),
                VerificationScript = custody.ProxyScript
            }];

            Assert.IsTrue(txGuard.VerifyWitnesses(settings, snapshot, 100_000_000));
            using (ApplicationEngine app = ApplicationEngine.Create(TriggerType.Application, txGuard, snapshot, MakeBlock(4), settings, 1_000_000_000))
            {
                app.LoadScript(guardCallScript);
                Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
                Assert.IsTrue(app.ResultStack.Pop().GetBoolean());
                app.SnapshotCache.Commit();
            }
            Assert.AreEqual(50_000_000L, NativeContract.GAS.BalanceOf(snapshot, recipient));

            // Direct bypass GAS.transfer outside Guard MUST FAULT because WitnessRules require CallingScriptHash == guardHash
            byte[] directScript;
            using (ScriptBuilder sb = new())
            {
                sb.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", CallFlags.All,
                    custody.ProxyAddress.ToArray(), recipient.ToArray(), 50_000_000L, null!);
                directScript = sb.ToArray();
            }
            var txDirect = new Transaction
            {
                Version = 0,
                Nonce = 445,
                SystemFee = 50_000_000,
                NetworkFee = 100_000_000,
                ValidUntilBlock = validUntil,
                Attributes = [],
                Signers = txGuard.Signers,
                Script = directScript,
                Witnesses = []
            };
            byte[] directDigest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, txDirect.Hash.GetSpan());
            txDirect.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSessionProofBlob(agentKey.KeyHash, agentKey.Sign(directDigest))),
                VerificationScript = custody.ProxyScript
            }];
            using (ApplicationEngine directApp = ApplicationEngine.Create(TriggerType.Application, txDirect, snapshot, MakeBlock(4), settings, 1_000_000_000))
            {
                directApp.LoadScript(directScript);
                Assert.AreEqual(VMState.HALT, directApp.Execute(), directApp.FaultException?.ToString());
                Assert.IsFalse(directApp.ResultStack.Pop().GetBoolean());
            }
            Assert.AreEqual(50_000_000L, NativeContract.GAS.BalanceOf(snapshot, recipient));

            // Cross-contract spoofing check: top-level or non-allowedContract caller calling getTxSessionKey during txGuard receives Null
            using (ApplicationEngine spoofCheck = InvokeNative(snapshot, settings, "getTxSessionKey",
                container: txGuard, persistingBlock: MakeBlock(4), args: [custody.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, spoofCheck.State, spoofCheck.FaultException?.ToString());
                Assert.IsTrue(spoofCheck.ResultStack.Pop().IsNull);
            }

            // Master single-key tx causes getTxSessionKey(accountId) to return null
            var txMaster = MakeDailyTx(custody, settings, 1UL, 0UL, d => BuildSingleProofBlob(custody.Sign(d)));
            using (ApplicationEngine masterCheck = InvokeNative(snapshot, settings, "getTxSessionKey",
                container: txMaster, persistingBlock: MakeBlock(4), args: [custody.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, masterCheck.State, masterCheck.FaultException?.ToString());
                Assert.IsTrue(masterCheck.ResultStack.Pop().IsNull);
            }
        }

        [TestMethod]
        public void NativeSocialRecoveryFullLifecycleCancelReplayGuardAndThresholdReset()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var owner = TestSignerKey.CreateMlDsa65(0xf1);
            var g1 = TestSignerKey.CreateMlDsa65(0xf2);
            var g2 = TestSignerKey.CreateEcdsa(0xf3, SignatureScheme.Secp256r1Sha256);
            var g3 = TestSignerKey.CreateMlDsa65(0xf4);
            var recoveredKey = TestSignerKey.CreateMlDsa65(0xf5);

            Array ReadRecovery() => (Array)InvokeReadOnly(snapshot, settings, "getRecovery", owner.AccountId.ToArray());
            (uint Ready, uint End) RecoveryWindow(uint submittedAt, int generation, byte[] rid)
            {
                Array state = ReadRecovery();
                var pending = (Array)state[3];
                Assert.AreEqual((BigInteger)generation, state[1].GetInteger());
                Assert.AreEqual(state[1].GetInteger(), pending[6].GetInteger());
                Assert.AreSequenceEqual(rid, pending[0].GetSpan().ToArray());
                uint ready = (uint)pending[3].GetInteger();
                uint end = (uint)pending[4].GetInteger();
                Assert.AreEqual(submittedAt + SmartAccountProtocol.RecoveryMinDelayBlocks, ready);
                Assert.AreEqual(ready + SmartAccountProtocol.RecoveryWindowBlocks, end);
                return (ready, end);
            }

            BootstrapAccount(snapshot, settings, owner, blockIndex: 1);
            UInt160 missingAccountId = UInt160.Parse("0x0101010101010101010101010101010101010101");
            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "getRecovery", missingAccountId.ToArray()).IsNull);
            Array initRec = ReadRecovery();
            Assert.AreEqual(BigInteger.Zero, initRec[0].GetInteger());
            Assert.AreEqual(BigInteger.Zero, initRec[1].GetInteger());
            Assert.AreEqual(0, ((Array)initRec[2]).Count);
            Assert.IsTrue(initRec[3].IsNull);

            foreach (var k in new[] { g1, g2, g3, recoveredKey })
            {
                using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)k.SchemeId, k.PublicKey]);
                Assert.AreEqual(VMState.HALT, reg.State);
                reg.SnapshotCache.Commit();
            }

            // Move owner account into 2-of-2 threshold first to verify recovery also safely resets Mode 1 -> Mode 0
            var custodyRoster = SortKeysAscending([owner, g1]);
            byte[][] custodyHashes = custodyRoster.Select(k => k.KeyHash).ToArray();
            byte[] propPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(100, 2, custodyHashes);
            byte[] propDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, propPayload);
            using (ApplicationEngine p = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(3),
                args: [owner.AccountId.ToArray(), (BigInteger)100, (BigInteger)2, MembersParam(custodyHashes),
                    BuildSingleProofBlob(owner.Sign(propDigest))]))
            {
                Assert.AreEqual(VMState.HALT, p.State);
                p.SnapshotCache.Commit();
            }
            using (ApplicationEngine a = InvokeNative(snapshot, settings, "applyThreshold",
                persistingBlock: MakeBlock(3 + SmartAccountProtocol.ThresholdDelayBlocks),
                args: [owner.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, a.State);
                a.SnapshotCache.Commit();
            }

            // Set 2-of-3 guardian roster authorized by Mode 1 threshold (epoch=2, rosterGen=1)
            uint h0 = 4 + SmartAccountProtocol.ThresholdDelayBlocks;
            var guardians = SortKeysAscending([g1, g2, g3]);
            byte[][] guardianHashes = guardians.Select(k => k.KeyHash).ToArray();
            byte[] setGuardPayload = SmartAccountProtocol.ComputeSetGuardiansPayloadHash(h0 + 100, 0UL, 2, guardianHashes);
            byte[] setGuardDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 2UL, 1UL, SmartAccountProtocol.AdminActionSetGuardians, setGuardPayload);
            byte[] custodyThreshAuth = BuildThresholdProofBlob(custodyRoster, [(owner, owner.Sign(setGuardDigest)), (g1, g1.Sign(setGuardDigest))]);
            using (ApplicationEngine sg = InvokeNative(snapshot, settings, "setGuardians", persistingBlock: MakeBlock(h0),
                args: [owner.AccountId.ToArray(), (BigInteger)(h0 + 100), (BigInteger)2, MembersParam(guardianHashes), custodyThreshAuth]))
            {
                Assert.AreEqual(VMState.HALT, sg.State, sg.FaultException?.ToString());
                Assert.Contains(n => n.EventName == SmartAccountProtocol.EventGuardiansUpdated, sg.Notifications);
                sg.SnapshotCache.Commit();
            }

            Array recState = ReadRecovery();
            Assert.AreEqual((BigInteger)2, recState[0].GetInteger()); // M=2
            Assert.AreEqual((BigInteger)1, recState[1].GetInteger()); // guardianGen=1
            Assert.IsTrue(recState[3].IsNull);

            // Guardians (g1 + g2) initiate recovery at guardianGen=1
            uint initHeight = h0 + 1;
            uint initExpiry = initHeight + 1000;
            byte[] initPayload = SmartAccountProtocol.ComputeInitiateRecoveryPayloadHash(recoveredKey.SchemeId, recoveredKey.KeyHash, initExpiry);
            byte[] rid1 = SmartAccountProtocol.ComputeGuardianDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 2UL, 1UL, SmartAccountProtocol.GuardianActionInitiateRecovery, initPayload);
            byte[] guardianProof1 = BuildThresholdProofBlob(guardians, [(g1, g1.Sign(rid1)), (g2, g2.Sign(rid1))]);

            using (ApplicationEngine init1 = InvokeNative(snapshot, settings, "initiateRecovery", persistingBlock: MakeBlock(initHeight),
                args: [owner.AccountId.ToArray(), (BigInteger)recoveredKey.SchemeId, recoveredKey.KeyHash, (BigInteger)initExpiry, guardianProof1]))
            {
                Assert.AreEqual(VMState.HALT, init1.State, init1.FaultException?.ToString());
                Assert.Contains(n => n.EventName == SmartAccountProtocol.EventRecoveryInitiated, init1.Notifications);
                Assert.AreSequenceEqual(rid1, init1.ResultStack.Pop().GetSpan().ToArray());
                init1.SnapshotCache.Commit();
            }
            var first = RecoveryWindow(initHeight, 2, rid1);

            // Duplicate initiateRecovery rejected
            using (ApplicationEngine dup = InvokeNative(snapshot, settings, "initiateRecovery", persistingBlock: MakeBlock(initHeight + 1),
                args: [owner.AccountId.ToArray(), (BigInteger)recoveredKey.SchemeId, recoveredKey.KeyHash, (BigInteger)initExpiry, guardianProof1]))
            {
                Assert.AreEqual(VMState.FAULT, dup.State);
            }

            // Premature finalizeRecovery rejected
            using (ApplicationEngine earlyFin = InvokeNative(snapshot, settings, "finalizeRecovery", persistingBlock: MakeBlock(first.Ready - 1),
                args: [owner.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.FAULT, earlyFin.State);
                Assert.AreEqual(SmartAccountProtocol.ErrorRecoveryWindowInvalid, earlyFin.FaultException.GetBaseException().Message);
            }

            // The current threshold quorum cancels the request and advances guardianGen from 2 to 3.
            byte[] cancelDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 2UL, 1UL, SmartAccountProtocol.AdminActionCancelRecovery, rid1);
            byte[] cancelAuth = BuildThresholdProofBlob(custodyRoster, [(owner, owner.Sign(cancelDigest)), (g1, g1.Sign(cancelDigest))]);
            using (ApplicationEngine can = InvokeNative(snapshot, settings, "cancelRecovery", persistingBlock: MakeBlock(initHeight + 2),
                args: [owner.AccountId.ToArray(), rid1, cancelAuth]))
            {
                Assert.AreEqual(VMState.HALT, can.State, can.FaultException?.ToString());
                Assert.Contains(n => n.EventName == SmartAccountProtocol.EventRecoveryCancelled, can.Notifications);
                can.SnapshotCache.Commit();
            }
            Array cancelled = ReadRecovery();
            Assert.AreEqual((BigInteger)3, cancelled[1].GetInteger());
            Assert.IsTrue(cancelled[3].IsNull);
            using (ApplicationEngine replay = InvokeNative(snapshot, settings, "initiateRecovery", persistingBlock: MakeBlock(initHeight + 3),
                args: [owner.AccountId.ToArray(), (BigInteger)recoveredKey.SchemeId, recoveredKey.KeyHash, (BigInteger)initExpiry, guardianProof1]))
            {
                Assert.AreEqual(VMState.FAULT, replay.State);
            }

            // Guardians sign at generation 3. Submission advances it to 4. Finalization keeps it at 4.
            uint init2Height = initHeight + 5;
            byte[] init2Payload = SmartAccountProtocol.ComputeInitiateRecoveryPayloadHash(recoveredKey.SchemeId, recoveredKey.KeyHash, init2Height + 50);
            byte[] rid2 = SmartAccountProtocol.ComputeGuardianDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 2UL, 3UL, SmartAccountProtocol.GuardianActionInitiateRecovery, init2Payload);
            byte[] guardianProof2 = BuildThresholdProofBlob(guardians, [(g2, g2.Sign(rid2)), (g3, g3.Sign(rid2))]);
            using (ApplicationEngine init2 = InvokeNative(snapshot, settings, "initiateRecovery", persistingBlock: MakeBlock(init2Height),
                args: [owner.AccountId.ToArray(), (BigInteger)recoveredKey.SchemeId, recoveredKey.KeyHash, (BigInteger)(init2Height + 50), guardianProof2]))
            {
                Assert.AreEqual(VMState.HALT, init2.State, init2.FaultException?.ToString());
                init2.SnapshotCache.Commit();
            }

            uint finHeight = RecoveryWindow(init2Height, 4, rid2).Ready;
            using (ApplicationEngine fin = InvokeNative(snapshot, settings, "finalizeRecovery", persistingBlock: MakeBlock(finHeight),
                args: [owner.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, fin.State, fin.FaultException?.ToString());
                Assert.Contains(n => n.EventName == SmartAccountProtocol.EventRecoveryFinalized, fin.Notifications);
                fin.SnapshotCache.Commit();
            }
            Array finalized = ReadRecovery();
            Assert.AreEqual((BigInteger)4, finalized[1].GetInteger());
            Assert.IsTrue(finalized[3].IsNull);

            // Account is now Mode 0 SingleKey under recoveredKey at epoch=3, rosterGen=2, proxy address UNCHANGED!
            Array finalState = (Array)InvokeReadOnly(snapshot, settings, "getAccount", owner.AccountId.ToArray());
            Assert.AreEqual((BigInteger)recoveredKey.SchemeId, finalState[1].GetInteger());
            Assert.AreSequenceEqual(recoveredKey.KeyHash, finalState[2].GetSpan().ToArray());
            Assert.AreEqual((BigInteger)SmartAccountProtocol.ModeSingleKey, finalState[3].GetInteger());
            Assert.AreEqual((BigInteger)3, finalState[4].GetInteger());
            Assert.AreEqual((BigInteger)2, finalState[5].GetInteger());
            Assert.AreEqual((BigInteger)0, finalState[6].GetInteger());

            Transaction recoveredTx = MakeDailyTx(owner, settings, 3UL, 2UL, d => BuildSingleProofBlob(recoveredKey.Sign(d)));
            Assert.IsTrue(recoveredTx.VerifyWitnesses(settings, snapshot, 400_000_000));
            Transaction staleOldTx = MakeDailyTx(owner, settings, 2UL, 1UL,
                d => BuildThresholdProofBlob(custodyRoster, [(owner, owner.Sign(d)), (g1, g1.Sign(d))]));
            Assert.IsFalse(staleOldTx.VerifyWitnesses(settings, snapshot, 400_000_000));

            // (a) Clear-then-re-enable guardians binds guardianGen in setGuardians so pre-clear setGuardians proofs cannot replay!
            uint hClear = finHeight + 1;
            byte[] preClearSetPayload = SmartAccountProtocol.ComputeSetGuardiansPayloadHash(hClear + 50, 4UL, 2, guardianHashes);
            byte[] preClearSetDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 3UL, 2UL, SmartAccountProtocol.AdminActionSetGuardians, preClearSetPayload);
            byte[] preClearSetProof = BuildSingleProofBlob(recoveredKey.Sign(preClearSetDigest));

            byte[] clearPayload = SmartAccountProtocol.ComputeSetGuardiansPayloadHash(hClear + 50, 4UL, 0, []);
            byte[] clearDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 3UL, 2UL, SmartAccountProtocol.AdminActionSetGuardians, clearPayload);
            using (ApplicationEngine clr = InvokeNative(snapshot, settings, "setGuardians", persistingBlock: MakeBlock(hClear),
                args: [owner.AccountId.ToArray(), (BigInteger)(hClear + 50), (BigInteger)0, MembersParam([]),
                    BuildSingleProofBlob(recoveredKey.Sign(clearDigest))]))
            {
                Assert.AreEqual(VMState.HALT, clr.State, clr.FaultException?.ToString());
                clr.SnapshotCache.Commit();
            }
            Array clearedRec = ReadRecovery();
            Assert.AreEqual(BigInteger.Zero, clearedRec[0].GetInteger());
            Assert.AreEqual((BigInteger)5, clearedRec[1].GetInteger());
            Assert.AreEqual(0, ((Array)clearedRec[2]).Count);
            Assert.IsTrue(clearedRec[3].IsNull);

            // Replaying pre-clear setGuardians signature (signed at guardianGen=4, now 5) MUST FAULT!
            using (ApplicationEngine replayPreClearSet = InvokeNative(snapshot, settings, "setGuardians", persistingBlock: MakeBlock(hClear + 1),
                args: [owner.AccountId.ToArray(), (BigInteger)(hClear + 50), (BigInteger)2, MembersParam(guardianHashes), preClearSetProof]))
            {
                Assert.AreEqual(VMState.FAULT, replayPreClearSet.State);
            }

            byte[] reSetPayload = SmartAccountProtocol.ComputeSetGuardiansPayloadHash(hClear + 50, 5UL, 2, guardianHashes);
            byte[] reSetDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 3UL, 2UL, SmartAccountProtocol.AdminActionSetGuardians, reSetPayload);
            using (ApplicationEngine rsg = InvokeNative(snapshot, settings, "setGuardians", persistingBlock: MakeBlock(hClear + 1),
                args: [owner.AccountId.ToArray(), (BigInteger)(hClear + 50), (BigInteger)2, MembersParam(guardianHashes),
                    BuildSingleProofBlob(recoveredKey.Sign(reSetDigest))]))
            {
                Assert.AreEqual(VMState.HALT, rsg.State, rsg.FaultException?.ToString());
                rsg.SnapshotCache.Commit();
            }
            Array reSetState = ReadRecovery();
            Assert.AreEqual((BigInteger)6, reSetState[1].GetInteger()); // guardianGen advanced across initiate + clear + re-enable

            // (b) Expired recovery CANNOT be replayed with old guardianProof (initiateRecovery bumped guardianGen 6 -> 7),
            //     and CAN be replaced cleanly with a fresh guardianGen=7 signature instead of causing permanent lockout!
            uint expInitHeight = hClear + 2;
            // Keep the signing deadline independent of the recovery window under test.
            const uint expDeadline = uint.MaxValue;
            byte[] expPayload = SmartAccountProtocol.ComputeInitiateRecoveryPayloadHash(g1.SchemeId, g1.KeyHash, expDeadline);
            byte[] ridExp = SmartAccountProtocol.ComputeGuardianDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 3UL, 6UL, SmartAccountProtocol.GuardianActionInitiateRecovery, expPayload);
            byte[] expProof = BuildThresholdProofBlob(guardians, [(g1, g1.Sign(ridExp)), (g2, g2.Sign(ridExp))]);
            using (ApplicationEngine initExp = InvokeNative(snapshot, settings, "initiateRecovery", persistingBlock: MakeBlock(expInitHeight),
                args: [owner.AccountId.ToArray(), (BigInteger)g1.SchemeId, g1.KeyHash, (BigInteger)expDeadline, expProof]))
            {
                Assert.AreEqual(VMState.HALT, initExp.State, initExp.FaultException?.ToString());
                initExp.SnapshotCache.Commit();
            }

            var expired = RecoveryWindow(expInitHeight, 7, ridExp);
            byte[] ridFresh = SmartAccountProtocol.ComputeGuardianDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 3UL, 7UL, SmartAccountProtocol.GuardianActionInitiateRecovery, expPayload);
            byte[] freshProof = BuildThresholdProofBlob(guardians, [(g1, g1.Sign(ridFresh)), (g2, g2.Sign(ridFresh))]);
            using (ApplicationEngine atEnd = InvokeNative(snapshot, settings, "initiateRecovery", persistingBlock: MakeBlock(expired.End),
                args: [owner.AccountId.ToArray(), (BigInteger)g1.SchemeId, g1.KeyHash, (BigInteger)expDeadline, freshProof]))
            {
                Assert.AreEqual(VMState.FAULT, atEnd.State);
                Assert.AreEqual(SmartAccountProtocol.ErrorRecoveryExists, atEnd.FaultException.GetBaseException().Message);
            }
            uint afterEndHeight = checked(expired.End + 1);
            using (ApplicationEngine replayExp = InvokeNative(snapshot, settings, "initiateRecovery", persistingBlock: MakeBlock(afterEndHeight),
                args: [owner.AccountId.ToArray(), (BigInteger)g1.SchemeId, g1.KeyHash, (BigInteger)expDeadline, expProof]))
            {
                Assert.AreEqual(VMState.FAULT, replayExp.State);
            }

            using (ApplicationEngine initFresh = InvokeNative(snapshot, settings, "initiateRecovery", persistingBlock: MakeBlock(afterEndHeight),
                args: [owner.AccountId.ToArray(), (BigInteger)g1.SchemeId, g1.KeyHash, (BigInteger)expDeadline, freshProof]))
            {
                Assert.AreEqual(VMState.HALT, initFresh.State, initFresh.FaultException?.ToString());
                Assert.Contains(n => n.EventName == SmartAccountProtocol.EventRecoveryCancelled, initFresh.Notifications);
                Assert.Contains(n => n.EventName == SmartAccountProtocol.EventRecoveryInitiated, initFresh.Notifications);
                initFresh.SnapshotCache.Commit();
            }
            RecoveryWindow(afterEndHeight, 8, ridFresh);
        }

        [TestMethod]
        public void VerifyMessageSupportsSingleAndBitmaskThresholdAcrossDomainsAndEpoch()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateMlDsa65(0xd1);
            var m1 = TestSignerKey.CreateMlDsa65(0xd2);
            var m2 = TestSignerKey.CreateMlDsa65(0xd3);
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            byte[] domain = "dex.neo.org"u8.ToArray();
            byte[] payloadHash = System.Security.Cryptography.SHA256.HashData("order-42"u8.ToArray());

            byte[] msgDigest0 = SmartAccountProtocol.ComputeMessageDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, domain, payloadHash);
            byte[] proof0 = BuildSingleProofBlob(custody.Sign(msgDigest0));

            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "verifyMessage",
                custody.AccountId.ToArray(), domain, payloadHash, proof0).GetBoolean());
            // Different appDomain fails
            Assert.IsFalse(InvokeReadOnly(snapshot, settings, "verifyMessage",
                custody.AccountId.ToArray(), "other.neo.org"u8.ToArray(), payloadHash, proof0).GetBoolean());

            // Upgrade to 2-of-2 Mode 1 and verify bitmask proof over updated (epoch=2, rosterGen=1)
            foreach (var k in new[] { m1, m2 })
            {
                using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)k.SchemeId, k.PublicKey]);
                Assert.AreEqual(VMState.HALT, reg.State);
                reg.SnapshotCache.Commit();
            }
            var sorted = SortKeysAscending([m1, m2]);
            byte[][] hashes = sorted.Select(r => r.KeyHash).ToArray();
            byte[] propPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(100, 2, hashes);
            byte[] rid = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, propPayload);
            using (ApplicationEngine p = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(5),
                args: [custody.AccountId.ToArray(), (BigInteger)100, (BigInteger)2, MembersParam(hashes), BuildSingleProofBlob(custody.Sign(rid))]))
            {
                Assert.AreEqual(VMState.HALT, p.State);
                p.SnapshotCache.Commit();
            }
            using (ApplicationEngine a = InvokeNative(snapshot, settings, "applyThreshold",
                persistingBlock: MakeBlock(5 + SmartAccountProtocol.ThresholdDelayBlocks),
                args: [custody.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, a.State);
                a.SnapshotCache.Commit();
            }

            // Old epoch-1 single-key message proof rejected in Mode 1
            Assert.IsFalse(InvokeReadOnly(snapshot, settings, "verifyMessage",
                custody.AccountId.ToArray(), domain, payloadHash, proof0).GetBoolean());

            byte[] msgDigest1 = SmartAccountProtocol.ComputeMessageDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 2UL, 1UL, domain, payloadHash);
            byte[] quorumMsgProof = BuildThresholdProofBlob(sorted, sorted.Select(k => (k, k.Sign(msgDigest1))).ToList());
            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "verifyMessage",
                custody.AccountId.ToArray(), domain, payloadHash, quorumMsgProof).GetBoolean());
        }

        [TestMethod]
        public void VerifyMessageRejectsSessionKeyProofAndGrantRejectsOwnProxyAddress()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateMlDsa65(0xe1);
            var sessionKey = TestSignerKey.CreateMlDsa65(0xe2);
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            using (ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                args: [(BigInteger)sessionKey.SchemeId, sessionKey.PublicKey]))
            {
                Assert.AreEqual(VMState.HALT, reg.State);
                reg.SnapshotCache.Commit();
            }

            // Self-proxy session scope MUST fault
            byte[] selfPayload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessionKey.KeyHash, SmartAccountProtocol.SessionScopeDirectContract,
                custody.ProxyAddress, 200, 100_000_000UL, 50, 0UL);
            byte[] selfDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, selfPayload);
            using (ApplicationEngine selfGrant = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(3),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, custody.ProxyAddress.ToArray(),
                    (BigInteger)200, (BigInteger)100_000_000, System.Array.Empty<byte>(), (BigInteger)50, BuildSingleProofBlob(custody.Sign(selfDigest))]))
            {
                Assert.AreEqual(VMState.FAULT, selfGrant.State);
            }

            // Valid session grant targeting GAS
            byte[] okPayload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessionKey.KeyHash, SmartAccountProtocol.SessionScopeDirectContract,
                NativeContract.GAS.Hash, 200, 100_000_000UL, 50, 0UL);
            byte[] okDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, okPayload);
            using (ApplicationEngine grant = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(4),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, NativeContract.GAS.Hash.ToArray(),
                    (BigInteger)200, (BigInteger)100_000_000, System.Array.Empty<byte>(), (BigInteger)50, BuildSingleProofBlob(custody.Sign(okDigest))]))
            {
                Assert.AreEqual(VMState.HALT, grant.State);
                grant.SnapshotCache.Commit();
            }

            byte[] appDomain = "dapp.neo.org"u8.ToArray();
            byte[] msgHash = System.Security.Cryptography.SHA256.HashData("session-cannot-login"u8.ToArray());
            byte[] msgDigest = SmartAccountProtocol.ComputeMessageDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, appDomain, msgHash);
            byte[] sessionProof = BuildSessionProofBlob(sessionKey.KeyHash, sessionKey.Sign(msgDigest));

            // Session keys NEVER authorize verifyMessage (custody/quorum only)
            Assert.IsFalse(InvokeReadOnly(snapshot, settings, "verifyMessage",
                custody.AccountId.ToArray(), appDomain, msgHash, sessionProof).GetBoolean());
        }

        [TestMethod]
        public void ProposeThresholdAccountsForExactProxyWrapperCpuNearMaxVerificationGas()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateMlDsa65(0xe4);
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            // 1. Exact datoshi parity between VerifyWitness fee output and ComputeProxyWitnessFee on 0x00 single proof
            Transaction txSingle = MakeDailyTx(custody, settings, 1UL, 0UL, dsatx => BuildSingleProofBlob(custody.Sign(dsatx)));
            Assert.IsTrue(txSingle.VerifyWitness(settings, snapshot, custody.ProxyAddress, txSingle.Witnesses[0],
                Helper.MaxVerificationGas, out long singleConsumed));
            long expectedSingleFee = SmartAccountProtocol.ComputeProxyWitnessFee(settings, snapshot, 0, 1 + 3309, 1_048_576L);
            Assert.AreEqual(expectedSingleFee, singleConsumed);

            // 2. Raise ExecFeeFactor to 7,042,490 and test 8-of-10 SLH-DSA-SHA2-128s:
            //    Naive (BaseCpuUnits + 8*524288) = 4,227,072 * 704.249 = 2,976,911,229 <= 3 GAS (would falsely allow),
            //    while true NeoVM CPU including proxyScript wrapper (4,259,857,381 scaled units -> 3,000,000,301 > 3 GAS) exceeds MaxVerificationGas!
            try
            {
                CryptoLib.SchemeStatusOverride = id => id == SignatureScheme.SlhDsaSha2128s ? SignatureSchemeStatus.Active : null;
                var slhKeys = Enumerable.Range(0, 8).Select(i => TestSignerKey.CreateSlhDsa128s((byte)(0x70 + i))).ToList();
                foreach (var k in slhKeys)
                {
                    using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                        args: [(BigInteger)k.SchemeId, k.PublicKey]);
                    Assert.AreEqual(VMState.HALT, reg.State);
                    reg.SnapshotCache.Commit();
                }
                var sorted = SortKeysAscending(slhKeys);
                byte[][] hashes = sorted.Select(r => r.KeyHash).ToArray();

                StorageKey execFactorKey = new KeyBuilder(NativeContract.Policy.Id, 18); // Prefix_ExecFeeFactor
                snapshot.GetAndChange(execFactorKey)!.Set((BigInteger)7_042_490);

                byte[] propPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(500, 8, hashes);
                byte[] rid = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, propPayload);
                using ApplicationEngine propOver = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(5),
                    args: [custody.AccountId.ToArray(), (BigInteger)500, (BigInteger)8, MembersParam(hashes), BuildSingleProofBlob(custody.Sign(rid))]);
                Assert.AreEqual(VMState.FAULT, propOver.State);
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = null;
            }
        }

        [TestMethod]
        public void DisableThresholdBlockedWhenCustodySchemeInactive()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateEcdsa(0xe5, SignatureScheme.Secp256r1Sha256);
            var m1 = TestSignerKey.CreateMlDsa65(0xe6);
            var m2 = TestSignerKey.CreateMlDsa65(0xe7);
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            foreach (var k in new[] { m1, m2 })
            {
                using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)k.SchemeId, k.PublicKey]);
                Assert.AreEqual(VMState.HALT, reg.State);
                reg.SnapshotCache.Commit();
            }
            var sorted = SortKeysAscending([m1, m2]);
            byte[][] hashes = sorted.Select(r => r.KeyHash).ToArray();
            byte[] propPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(500, 2, hashes);
            byte[] rid1 = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, propPayload);
            using (ApplicationEngine p = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(5),
                args: [custody.AccountId.ToArray(), (BigInteger)500, (BigInteger)2, MembersParam(hashes), BuildSingleProofBlob(custody.Sign(rid1))]))
            {
                Assert.AreEqual(VMState.HALT, p.State);
                p.SnapshotCache.Commit();
            }
            uint h1 = 5 + SmartAccountProtocol.ThresholdDelayBlocks;
            using (ApplicationEngine a = InvokeNative(snapshot, settings, "applyThreshold", persistingBlock: MakeBlock(h1),
                args: [custody.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, a.State);
                a.SnapshotCache.Commit();
            }

            var newcomer = TestSignerKey.CreateMlDsa65(0xe8);
            RegisterKeyOnChain(snapshot, settings, newcomer, blockIndex: h1);
            try
            {
                // Registration alone does not make a key an incumbent during retirement.
                CryptoLib.SchemeStatusOverride = id => id == SignatureScheme.MlDsa65 ? SignatureSchemeStatus.Retiring : null;
                foreach (var (target, expected) in new[] { (hashes[1], VMState.HALT), (newcomer.KeyHash, VMState.FAULT) })
                {
                    DataCache branch = snapshot.CloneCache();
                    byte[] payload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(h1 + 200, 1, [target]);
                    byte[] digest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                        custody.AccountId, 2UL, 1UL, SmartAccountProtocol.AdminActionProposeThreshold, payload);
                    byte[] proof = BuildThresholdProofBlob(sorted, sorted.Select(k => (k, k.Sign(digest))).ToList());
                    using ApplicationEngine proposed = InvokeNative(branch, settings, "proposeThreshold", persistingBlock: MakeBlock(h1 + 1),
                        args: [custody.AccountId.ToArray(), (BigInteger)(h1 + 200), BigInteger.One, MembersParam([target]), proof]);
                    Assert.AreEqual(expected, proposed.State, proposed.FaultException?.ToString());
                    if (expected == VMState.FAULT) continue;
                    proposed.SnapshotCache.Commit();
                    using ApplicationEngine applied = InvokeNative(branch, settings, "applyThreshold",
                        persistingBlock: MakeBlock(h1 + 1 + SmartAccountProtocol.ThresholdDelayBlocks),
                        args: [custody.AccountId.ToArray()]);
                    Assert.AreEqual(VMState.HALT, applied.State, applied.FaultException?.ToString());
                }

                // If custody ECDSA scheme becomes ReservedOrInactive, proposing M=0 threshold disable MUST FAULT
                CryptoLib.SchemeStatusOverride = id => id == SignatureScheme.Secp256r1Sha256 ? SignatureSchemeStatus.ReservedOrInactive : null;
                byte[] closePayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(h1 + 200, 0, [custody.KeyHash]);
                byte[] closeRid = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    custody.AccountId, 2UL, 1UL, SmartAccountProtocol.AdminActionProposeThreshold, closePayload);
                byte[] quorumProof = BuildThresholdProofBlob(sorted, sorted.Select(k => (k, k.Sign(closeRid))).ToList());
                using (ApplicationEngine badCloseProp = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(h1 + 1),
                    args: [custody.AccountId.ToArray(), (BigInteger)(h1 + 200), BigInteger.Zero, MembersParam([custody.KeyHash]), quorumProof]))
                {
                    Assert.AreEqual(VMState.FAULT, badCloseProp.State);
                }

                // Propose M=0 while custody scheme is Active, then disable scheme before applyThreshold -> applyThreshold MUST FAULT
                CryptoLib.SchemeStatusOverride = null;
                using (ApplicationEngine okCloseProp = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(h1 + 2),
                    args: [custody.AccountId.ToArray(), (BigInteger)(h1 + 200), BigInteger.Zero, MembersParam([custody.KeyHash]), quorumProof]))
                {
                    Assert.AreEqual(VMState.HALT, okCloseProp.State, okCloseProp.FaultException?.ToString());
                    okCloseProp.SnapshotCache.Commit();
                }

                CryptoLib.SchemeStatusOverride = id => id == SignatureScheme.Secp256r1Sha256 ? SignatureSchemeStatus.ReservedOrInactive : null;
                using (ApplicationEngine blockedApply = InvokeNative(snapshot, settings, "applyThreshold",
                    persistingBlock: MakeBlock(h1 + 2 + SmartAccountProtocol.ThresholdDelayBlocks),
                    args: [custody.AccountId.ToArray()]))
                {
                    Assert.AreEqual(VMState.FAULT, blockedApply.State);
                }
                CryptoLib.SchemeStatusOverride = id => id == SignatureScheme.Secp256r1Sha256 ? SignatureSchemeStatus.Retiring : null;
                using ApplicationEngine incumbentApply = InvokeNative(snapshot.CloneCache(), settings, "applyThreshold",
                    persistingBlock: MakeBlock(h1 + 2 + SmartAccountProtocol.ThresholdDelayBlocks),
                    args: [custody.AccountId.ToArray()]);
                Assert.AreEqual(VMState.HALT, incumbentApply.State, incumbentApply.FaultException?.ToString());
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = null;
            }
        }

        [TestMethod]
        public void ProposeThresholdOverwriteEmitsThresholdCancelledAndFastRejectsMismatchedWitness()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var custody = TestSignerKey.CreateMlDsa65(0xe8);
            var m1 = TestSignerKey.CreateMlDsa65(0xe9);
            var m2 = TestSignerKey.CreateMlDsa65(0xea);
            BootstrapAccount(snapshot, settings, custody, blockIndex: 1);

            foreach (var k in new[] { m1, m2 })
            {
                using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)k.SchemeId, k.PublicKey]);
                Assert.AreEqual(VMState.HALT, reg.State);
                reg.SnapshotCache.Commit();
            }

            // First proposal (1-of-1)
            byte[] p1 = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(500, 1, [m1.KeyHash]);
            byte[] rid1 = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, p1);
            using (ApplicationEngine e1 = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(5),
                args: [custody.AccountId.ToArray(), (BigInteger)500, (BigInteger)1, MembersParam([m1.KeyHash]), BuildSingleProofBlob(custody.Sign(rid1))]))
            {
                Assert.AreEqual(VMState.HALT, e1.State);
                e1.SnapshotCache.Commit();
            }

            // Identical rid1 replay MUST FAULT (preventing infinite 7-day timelock reset griefing!)
            using (ApplicationEngine replaySame = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(6),
                args: [custody.AccountId.ToArray(), (BigInteger)500, (BigInteger)1, MembersParam([m1.KeyHash]), BuildSingleProofBlob(custody.Sign(rid1))]))
            {
                Assert.AreEqual(VMState.FAULT, replaySame.State);
            }

            // Overwriting with second proposal (1-of-1 with m2, passed as NeoVM Buffer via CONVERT) emits ThresholdCancelled(rid1) before ThresholdProposed(rid2) and bumps rosterGen 0 -> 1
            byte[] p2 = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(500, 1, [m2.KeyHash]);
            byte[] rid2 = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, p2);
            byte[] bufferMembersScript;
            using (ScriptBuilder sb = new())
            {
                sb.EmitPush(BuildSingleProofBlob(custody.Sign(rid2)));
                sb.EmitPush(m2.KeyHash);
                sb.Emit(OpCode.CONVERT, [(byte)Neo.VM.Types.StackItemType.Buffer]);
                sb.EmitPush(1);
                sb.Emit(OpCode.PACK);
                sb.EmitPush((BigInteger)1);
                sb.EmitPush((BigInteger)500);
                sb.EmitPush(custody.AccountId.ToArray());
                sb.EmitPush(5);
                sb.Emit(OpCode.PACK);
                sb.EmitPush((int)CallFlags.All);
                sb.EmitPush("proposeThreshold");
                sb.EmitPush(NativeContract.SmartAccount.Hash.ToArray());
                sb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                bufferMembersScript = sb.ToArray();
            }
            using (ApplicationEngine e2 = ApplicationEngine.Create(TriggerType.Application, null, snapshot, MakeBlock(6), settings, 10_000_000_000))
            {
                e2.LoadScript(bufferMembersScript);
                Assert.AreEqual(VMState.HALT, e2.Execute(), e2.FaultException?.ToString());
                Assert.HasCount(2, e2.Notifications);
                Assert.AreEqual(SmartAccountProtocol.EventThresholdCancelled, e2.Notifications[0].EventName);
                Assert.AreSequenceEqual(rid1, e2.Notifications[0].State[1].GetSpan().ToArray());
                Assert.AreEqual(SmartAccountProtocol.EventThresholdProposed, e2.Notifications[1].EventName);
                Assert.AreSequenceEqual(rid2, e2.Notifications[1].State[1].GetSpan().ToArray());
                e2.SnapshotCache.Commit();
            }

            // Replaying stale rid1 after overwrite MUST FAULT (because overwrite bumped rosterGen 0 -> 1!)
            using (ApplicationEngine replayAfterOverwrite = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(7),
                args: [custody.AccountId.ToArray(), (BigInteger)500, (BigInteger)1, MembersParam([m1.KeyHash]), BuildSingleProofBlob(custody.Sign(rid1))]))
            {
                Assert.AreEqual(VMState.FAULT, replayAfterOverwrite.State);
            }

            // VerifyWitness rejects a mismatch between Signers[0].Account and witness.ScriptHash.
            Transaction mismatched = MakeDailyTx(custody, settings, 1UL, 1UL, dsatx => BuildSingleProofBlob(custody.Sign(dsatx)));
            mismatched.Signers[0].Account = m1.ProxyAddress;
            Assert.IsFalse(mismatched.VerifyWitnesses(settings, snapshot, 400_000_000));
        }

        [TestMethod]
        public void SessionMidTxAndIntraBlockRevocationCannotEscalateToMasterOrSpend()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            var custody = TestSignerKey.CreateMlDsa65(0x91);
            var sessionKey = TestSignerKey.CreateEcdsa(0x92);
            BootstrapAccountOnChain(snapshot, settings, custody);
            RegisterKeyOnChain(snapshot, settings, sessionKey);
            MintGas(snapshot, settings, custody.ProxyAddress, 100_00000000);

            // Deploy a dual-authority guard contract that checks CheckWitness(proxy) AND SmartAccount.getTxSessionKey(accountId)
            byte[] guardScript;
            using (var sb = new ScriptBuilder())
            {
                // Entry: [accountId20, proxy20] -> pushes [CheckWitness(proxy), getTxSessionKey(accountId)] array
                int slotAcc = 0;
                int slotProxy = 1;
                sb.Emit(OpCode.INITSLOT, [0, 2]);
                sb.Emit(OpCode.LDARG0);
                sb.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness);
                sb.Emit(OpCode.LDARG1);
                sb.EmitPush(1);
                sb.Emit(OpCode.PACK);
                sb.EmitPush((int)CallFlags.ReadOnly);
                sb.EmitPush("getTxSessionKey");
                sb.EmitPush(NativeContract.SmartAccount.Hash.ToArray());
                sb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                sb.EmitPush(2);
                sb.Emit(OpCode.PACK);
                sb.Emit(OpCode.RET);
                _ = slotAcc;
                _ = slotProxy;
                guardScript = sb.ToArray();
            }
            var guardState = Neo.UnitTests.TestUtils.GetContract(guardScript, Neo.UnitTests.TestUtils.CreateManifest("checkAuth",
                ContractParameterType.Array, ContractParameterType.Hash160, ContractParameterType.Hash160));
            guardState.Manifest.Permissions = [ContractPermission.DefaultPermission];
            snapshot.AddContract(guardState.Hash, guardState);

            uint adminExpiry = 200;
            uint sessionValidUntil = 150;
            ulong maxFee = 50_000_000;
            byte[] grantPayload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessionKey.KeyHash, SmartAccountProtocol.SessionScopeCalledByGuard,
                guardState.Hash, sessionValidUntil, maxFee, adminExpiry, 0UL);
            byte[] grantDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, grantPayload);
            using (ApplicationEngine grant = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(3),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeCalledByGuard, guardState.Hash.ToArray(),
                    (BigInteger)sessionValidUntil, (BigInteger)maxFee,
                    System.Array.Empty<byte>(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(grantDigest))]))
            {
                Assert.AreEqual(VMState.HALT, grant.State, grant.FaultException?.ToString());
                grant.SnapshotCache.Commit();
            }

            // Build compound tx signed by 0x03 session key that first relays owner's revokeAllSessions proof, then calls guardState.checkAuth!
            byte[] revAllPayload = SmartAccountProtocol.ComputeRevokeAllSessionsPayloadHash(adminExpiry, 0UL);
            byte[] revAllDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRevokeAllSessions, revAllPayload);
            byte[] compoundMidTxRevokeScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "revokeAllSessions",
                    custody.AccountId.ToArray(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(revAllDigest)));
                sb.EmitDynamicCall(guardState.Hash, "checkAuth", custody.ProxyAddress.ToArray(), custody.AccountId.ToArray());
                compoundMidTxRevokeScript = sb.ToArray();
            }
            var sessionTx = new Transaction
            {
                Version = 0,
                Nonce = 9101,
                SystemFee = 10_000_000,
                NetworkFee = 15_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer
                {
                    Account = custody.ProxyAddress,
                    Scopes = WitnessScope.WitnessRules,
                    Rules = [new WitnessRule
                    {
                        Action = WitnessRuleAction.Allow,
                        Condition = new CalledByContractCondition { Hash = guardState.Hash },
                    }],
                }],
                Script = compoundMidTxRevokeScript,
                Witnesses = [],
            };
            byte[] txDigest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, sessionTx.Hash.GetSpan());
            sessionTx.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSessionProofBlob(sessionKey.KeyHash, sessionKey.Sign(txDigest))),
                VerificationScript = custody.ProxyScript,
            }];
            // Pre-block verification passes (session is still active before the block executes)
            Assert.IsTrue(sessionTx.VerifyWitnesses(settings, snapshot, 30_000_000));

            // During Application execution, once revokeAllSessions advances sessionEpoch, getTxSessionKey MUST FAULT (never return null!)
            using (ApplicationEngine midTxApp = ApplicationEngine.Create(TriggerType.Application, sessionTx, snapshot.CloneCache(), MakeBlock(4), settings, 1_000_000_000))
            {
                midTxApp.LoadScript(compoundMidTxRevokeScript);
                Assert.AreEqual(VMState.FAULT, midTxApp.Execute());
                Assert.Contains(SmartAccountProtocol.ErrorSessionNotFound, midTxApp.FaultException?.ToString() ?? string.Empty);
            }

            // Intra-block scenario: Tx0 commits revokeAllSessions first in Block 4; Tx1 (verified pre-block) then calls Guard to check CheckWitness(proxy)
            using (ApplicationEngine tx0RevAll = InvokeNative(snapshot, settings, "revokeAllSessions", persistingBlock: MakeBlock(4),
                args: [custody.AccountId.ToArray(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(revAllDigest))]))
            {
                Assert.AreEqual(VMState.HALT, tx0RevAll.State);
                tx0RevAll.SnapshotCache.Commit();
            }

            // Guard-only CheckWitness test script (without calling getTxSessionKey) MUST observe CheckWitness(proxy) == false!
            byte[] checkWitnessViaGuard;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitPush(custody.ProxyAddress.ToArray());
                sb.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness);
                sb.Emit(OpCode.RET);
                checkWitnessViaGuard = sb.ToArray();
            }
            var witnessProbeGuard = Neo.UnitTests.TestUtils.GetContract(checkWitnessViaGuard,
                Neo.UnitTests.TestUtils.CreateManifest("probeWitness", ContractParameterType.Boolean));
            snapshot.DeleteContract(guardState.Hash);
            // Install a direct probe contract at a new hash with matching session grant in SessionEpoch=1, then revoke mid-block
            var probeContract = witnessProbeGuard;
            snapshot.AddContract(probeContract.Hash, probeContract);

            byte[] grant1Payload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessionKey.KeyHash, SmartAccountProtocol.SessionScopeDirectContract,
                probeContract.Hash, sessionValidUntil, maxFee, adminExpiry, 1UL);
            byte[] grant1Digest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, grant1Payload);
            using (ApplicationEngine g1 = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(4),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, probeContract.Hash.ToArray(),
                    (BigInteger)sessionValidUntil, (BigInteger)maxFee,
                    System.Array.Empty<byte>(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(grant1Digest))]))
            {
                Assert.AreEqual(VMState.HALT, g1.State);
                g1.SnapshotCache.Commit();
            }

            byte[] callProbeScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(probeContract.Hash, "probeWitness");
                callProbeScript = sb.ToArray();
            }
            var probeTx = new Transaction
            {
                Version = 0,
                Nonce = 9102,
                SystemFee = 10_000_000,
                NetworkFee = 15_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer
                {
                    Account = custody.ProxyAddress,
                    Scopes = WitnessScope.CustomContracts,
                    AllowedContracts = [probeContract.Hash],
                }],
                Script = callProbeScript,
                Witnesses = [],
            };
            byte[] probeDigest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, probeTx.Hash.GetSpan());
            probeTx.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSessionProofBlob(sessionKey.KeyHash, sessionKey.Sign(probeDigest))),
                VerificationScript = custody.ProxyScript,
            }];
            Assert.IsTrue(probeTx.VerifyWitnesses(settings, snapshot, 30_000_000));

            // While session is active, probeWitness returns true
            using (ApplicationEngine activeApp = ApplicationEngine.Create(TriggerType.Application, probeTx, snapshot.CloneCache(), MakeBlock(5), settings, 500_000_000))
            {
                activeApp.LoadScript(callProbeScript);
                Assert.AreEqual(VMState.HALT, activeApp.Execute());
                Assert.IsTrue(activeApp.ResultStack.Pop().GetBoolean());
            }

            // Once earlier tx in Block 5 revokes the session key, CheckWitness(proxy) immediately returns false!
            byte[] revKeyPayload = SmartAccountProtocol.ComputeRevokeSessionPayloadHash(sessionKey.KeyHash, adminExpiry);
            byte[] revKeyDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRevokeSession, revKeyPayload);
            using (ApplicationEngine revKey = InvokeNative(snapshot, settings, "revokeSessionKey", persistingBlock: MakeBlock(5),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash, (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(revKeyDigest))]))
            {
                Assert.AreEqual(VMState.HALT, revKey.State);
                revKey.SnapshotCache.Commit();
            }
            using (ApplicationEngine postRevApp = ApplicationEngine.Create(TriggerType.Application, probeTx, snapshot.CloneCache(), MakeBlock(5), settings, 500_000_000))
            {
                postRevApp.LoadScript(callProbeScript);
                Assert.AreEqual(VMState.HALT, postRevApp.Execute());
                Assert.IsFalse(postRevApp.ResultStack.Pop().GetBoolean());
            }
        }

        [TestMethod]
        public void SessionDeadGenerationRevokeSameEpochOverwriteAndStorageUpdateBillingVerified()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            var custody = TestSignerKey.CreateMlDsa65(0x93);
            var sessionKey = TestSignerKey.CreateEcdsa(0x94);
            var m1 = TestSignerKey.CreateEcdsa(0x95);
            var m2 = TestSignerKey.CreateEcdsa(0x96);
            BootstrapAccountOnChain(snapshot, settings, custody);
            RegisterKeyOnChain(snapshot, settings, sessionKey);
            RegisterKeyOnChain(snapshot, settings, m1);
            RegisterKeyOnChain(snapshot, settings, m2);

            uint expiry = 300;
            byte[] grantHighPayload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessionKey.KeyHash, SmartAccountProtocol.SessionScopeDirectContract,
                NativeContract.GAS.Hash, 200, 100_000_000, expiry, 0UL);
            byte[] grantHighDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, grantHighPayload);
            using (ApplicationEngine gHigh = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(3),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, NativeContract.GAS.Hash.ToArray(),
                    (BigInteger)200, (BigInteger)100_000_000,
                    System.Array.Empty<byte>(), (BigInteger)expiry, BuildSingleProofBlob(custody.Sign(grantHighDigest))]))
            {
                Assert.AreEqual(VMState.HALT, gHigh.State);
                gHigh.SnapshotCache.Commit();
            }

            // 1. Overwriting an active session key in the same (Epoch=1, RosterGen=0, SessionEpoch=0) MUST FAULT (prevents downgrade-replay!)
            byte[] grantLowPayload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessionKey.KeyHash, SmartAccountProtocol.SessionScopeDirectContract,
                NativeContract.GAS.Hash, 200, 10_000_000, expiry, 0UL);
            byte[] grantLowDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, grantLowPayload);
            using (ApplicationEngine gDup = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(4),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, NativeContract.GAS.Hash.ToArray(),
                    (BigInteger)200, (BigInteger)10_000_000,
                    System.Array.Empty<byte>(), (BigInteger)expiry, BuildSingleProofBlob(custody.Sign(grantLowDigest))]))
            {
                Assert.AreEqual(VMState.FAULT, gDup.State);
            }

            // 2. After revokeAllSessions (SessionEpoch: 0 -> 1), calling revokeSessionKey on dead SessionEpoch=0 record MUST FAULT (no tombstone poisoning!)
            byte[] revAllPayload = SmartAccountProtocol.ComputeRevokeAllSessionsPayloadHash(expiry, 0UL);
            byte[] revAllDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRevokeAllSessions, revAllPayload);
            using (ApplicationEngine revAll = InvokeNative(snapshot, settings, "revokeAllSessions", persistingBlock: MakeBlock(4),
                args: [custody.AccountId.ToArray(), (BigInteger)expiry, BuildSingleProofBlob(custody.Sign(revAllDigest))]))
            {
                Assert.AreEqual(VMState.HALT, revAll.State);
                revAll.SnapshotCache.Commit();
            }

            byte[] staleRevokePayload = SmartAccountProtocol.ComputeRevokeSessionPayloadHash(sessionKey.KeyHash, expiry);
            byte[] staleRevokeDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRevokeSession, staleRevokePayload);
            using (ApplicationEngine revDead = InvokeNative(snapshot, settings, "revokeSessionKey", persistingBlock: MakeBlock(5),
                args: [custody.AccountId.ToArray(), sessionKey.KeyHash, (BigInteger)expiry, BuildSingleProofBlob(custody.Sign(staleRevokeDigest))]))
            {
                Assert.AreEqual(VMState.FAULT, revDead.State);
                Assert.Contains(SmartAccountProtocol.ErrorSessionNotFound, revDead.FaultException?.ToString() ?? string.Empty);
            }

            // 3. Overwriting an existing 0x58 proposal bills update storage, NOT full 25 B + 93 B new-key insertion!
            byte[] prop1Payload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(expiry, 1, [m1.KeyHash]);
            byte[] prop1Rid = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, prop1Payload);
            long firstInsertFee;
            using (ApplicationEngine p1 = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(5),
                args: [custody.AccountId.ToArray(), (BigInteger)expiry, (BigInteger)1, MembersParam([m1.KeyHash]), BuildSingleProofBlob(custody.Sign(prop1Rid))]))
            {
                Assert.AreEqual(VMState.HALT, p1.State);
                firstInsertFee = p1.FeeConsumed;
                p1.SnapshotCache.Commit();
            }

            byte[] prop2Payload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(expiry, 1, [m2.KeyHash]);
            byte[] prop2Rid = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, prop2Payload);
            using (ApplicationEngine p2 = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(6),
                args: [custody.AccountId.ToArray(), (BigInteger)expiry, (BigInteger)1, MembersParam([m2.KeyHash]), BuildSingleProofBlob(custody.Sign(prop2Rid))]))
            {
                Assert.AreEqual(VMState.HALT, p2.State);
                // Overwrite updates 0x51 (17 B bill) + 0x58 (24 B bill) = 4,100,000 datoshi storage vs 11,800,000 datoshi new insertion
                Assert.IsLessThan(firstInsertFee, p2.FeeConsumed);
                p2.SnapshotCache.Commit();
            }
        }

        [TestMethod]
        public void MultiSignerTrackASponsorAndDualSmartAccountsIsolateSessionIntrospection()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            var sponsor = TestSignerKey.CreateMlDsa65(0x97);
            var accountA = TestSignerKey.CreateEcdsa(0x98);
            var sessionA = TestSignerKey.CreateEcdsa(0x99);
            var accountB = TestSignerKey.CreateMlDsa65(0x9A);

            BootstrapAccountOnChain(snapshot, settings, accountA);
            BootstrapAccountOnChain(snapshot, settings, accountB);
            RegisterKeyOnChain(snapshot, settings, sessionA);
            BootstrapAccountOnChain(snapshot, settings, sponsor);
            MintGas(snapshot, settings, sponsor.ProxyAddress, 100_00000000);

            // Deploy allowed contract that reads getTxSessionKey(accountA) and getTxSessionKey(accountB)
            byte[] targetScript;
            using (var sb = new ScriptBuilder())
            {
                sb.Emit(OpCode.INITSLOT, [0, 2]);
                sb.Emit(OpCode.LDARG0);
                sb.EmitPush(1);
                sb.Emit(OpCode.PACK);
                sb.EmitPush((int)CallFlags.ReadOnly);
                sb.EmitPush("getTxSessionKey");
                sb.EmitPush(NativeContract.SmartAccount.Hash.ToArray());
                sb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                sb.Emit(OpCode.LDARG1);
                sb.EmitPush(1);
                sb.Emit(OpCode.PACK);
                sb.EmitPush((int)CallFlags.ReadOnly);
                sb.EmitPush("getTxSessionKey");
                sb.EmitPush(NativeContract.SmartAccount.Hash.ToArray());
                sb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                sb.EmitPush(2);
                sb.Emit(OpCode.PACK);
                sb.Emit(OpCode.RET);
                targetScript = sb.ToArray();
            }
            var targetContract = Neo.UnitTests.TestUtils.GetContract(targetScript, Neo.UnitTests.TestUtils.CreateManifest("inspectBoth",
                ContractParameterType.Array, ContractParameterType.Hash160, ContractParameterType.Hash160));
            targetContract.Manifest.Permissions = [ContractPermission.DefaultPermission];
            snapshot.AddContract(targetContract.Hash, targetContract);

            byte[] grantPayload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessionA.KeyHash, SmartAccountProtocol.SessionScopeDirectContract,
                targetContract.Hash, 150, 200_000_000, 200, 0UL);
            byte[] grantDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                accountA.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, grantPayload);
            using (ApplicationEngine g = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(3),
                args: [accountA.AccountId.ToArray(), sessionA.KeyHash,
                    (BigInteger)SmartAccountProtocol.SessionScopeDirectContract, targetContract.Hash.ToArray(),
                    (BigInteger)150, (BigInteger)200_000_000,
                    System.Array.Empty<byte>(), (BigInteger)200, BuildSingleProofBlob(accountA.Sign(grantDigest))]))
            {
                Assert.AreEqual(VMState.HALT, g.State);
                g.SnapshotCache.Commit();
            }

            byte[] callInspectScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(targetContract.Hash, "inspectBoth", accountA.AccountId.ToArray(), accountB.AccountId.ToArray());
                callInspectScript = sb.ToArray();
            }

            var multiTx = new Transaction
            {
                Version = 0,
                Nonce = 9900,
                SystemFee = 5_000_000,
                NetworkFee = 0,
                ValidUntilBlock = 80,
                Attributes = [],
                Signers = [
                    new Signer { Account = sponsor.ProxyAddress, Scopes = WitnessScope.None },
                    new Signer { Account = accountA.ProxyAddress, Scopes = WitnessScope.CustomContracts, AllowedContracts = [targetContract.Hash] },
                    new Signer { Account = accountB.ProxyAddress, Scopes = WitnessScope.CustomContracts, AllowedContracts = [targetContract.Hash] },
                ],
                Script = callInspectScript,
                Witnesses = [
                    new Witness
                    {
                        InvocationScript = PushMinimal(BuildSingleProofBlob(new byte[3309])),
                        VerificationScript = sponsor.ProxyScript,
                    },
                    new Witness
                    {
                        InvocationScript = PushMinimal(BuildSessionProofBlob(sessionA.KeyHash, new byte[64])),
                        VerificationScript = accountA.ProxyScript,
                    },
                    new Witness
                    {
                        InvocationScript = PushMinimal(BuildSingleProofBlob(new byte[3309])),
                        VerificationScript = accountB.ProxyScript,
                    },
                ],
            };

            long quotedFee = Neo.Wallets.Helper.CalculateNetworkFee(multiTx, snapshot, settings);
            multiTx.NetworkFee = quotedFee;

            byte[] dAccountA = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                accountA.AccountId, 1UL, 0UL, multiTx.Hash.GetSpan());
            byte[] dAccountB = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                accountB.AccountId, 1UL, 0UL, multiTx.Hash.GetSpan());
            multiTx.Witnesses = [
                new Witness
                {
                    InvocationScript = PaymentWitness(sponsor, settings, multiTx).InvocationScript,
                    VerificationScript = sponsor.ProxyScript,
                },
                new Witness
                {
                    InvocationScript = PushMinimal(BuildSessionProofBlob(sessionA.KeyHash, sessionA.Sign(dAccountA))),
                    VerificationScript = accountA.ProxyScript,
                },
                new Witness
                {
                    InvocationScript = PushMinimal(BuildSingleProofBlob(accountB.Sign(dAccountB))),
                    VerificationScript = accountB.ProxyScript,
                },
            ];

            Assert.AreEqual(VerifyResult.Succeed, multiTx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));

            using (ApplicationEngine app = ApplicationEngine.Create(TriggerType.Application, multiTx, snapshot, MakeBlock(4), settings, 500_000_000))
            {
                app.LoadScript(callInspectScript);
                Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
                var pair = (Neo.VM.Types.Array)app.ResultStack.Pop();
                Assert.HasCount(2, pair);
                // NeoVM PACK pops top-of-stack (accountB = Null) into pair[0] and accountA (= sessionA.KeyHash) into pair[1]
                Assert.IsTrue(pair[0].IsNull);
                Assert.AreSequenceEqual(sessionA.KeyHash, pair[1].GetSpan().ToArray());
            }
        }

        [TestMethod]
        public void StatefulAgentPolicyGuardEnforcesPerSessionQuotasMasterAdminAndBlocksOracleCallbackEscalation()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            var custody = TestSignerKey.CreateMlDsa65(0xA1);
            var agentA = TestSignerKey.CreateEcdsa(0xA2, SignatureScheme.Secp256r1Sha256);
            var agentB = TestSignerKey.CreateEcdsa(0xA3, SignatureScheme.Secp256k1Sha256);
            var recipientA = new UInt160(Enumerable.Repeat((byte)0xB1, 20).ToArray());
            var recipientB = new UInt160(Enumerable.Repeat((byte)0xB2, 20).ToArray());

            BootstrapAccountOnChain(snapshot, settings, custody, blockIndex: 1);
            RegisterKeyOnChain(snapshot, settings, agentA, blockIndex: 2);
            RegisterKeyOnChain(snapshot, settings, agentB, blockIndex: 2);
            MintGas(snapshot, settings, custody.ProxyAddress, 20_00000000);

            // Build stateful NeoVM AgentPolicyGuard with two methods:
            // - setPolicy(proxy, accountId, sessionKeyHash, quotaDatoshi, allowedRecipient) @ offset 0
            // - spend(proxy, accountId, recipient, amountDatoshi) @ spendOffset
            byte[] guardScript;
            int spendOffset;
            using (var gb = new ScriptBuilder())
            {
                // setPolicy(arg0=proxy, arg1=accountId, arg2=sessionKeyHash, arg3=quota, arg4=allowedRecipient)
                gb.Emit(OpCode.INITSLOT, [0, 5]);
                gb.Emit(OpCode.LDARG0);
                gb.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness);
                gb.Emit(OpCode.ASSERT);
                // Require master authority: SmartAccount.getTxSessionKey(accountId) MUST be Null!
                gb.Emit(OpCode.LDARG1);
                gb.EmitPush(1);
                gb.Emit(OpCode.PACK);
                gb.EmitPush((int)CallFlags.ReadStates);
                gb.EmitPush("getTxSessionKey");
                gb.EmitPush(NativeContract.SmartAccount.Hash.ToArray());
                gb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                gb.Emit(OpCode.ISNULL);
                gb.Emit(OpCode.ASSERT);
                // PutLocal(key: sessionKeyHash, value: ByteString(quota))
                gb.Emit(OpCode.LDARG3);
                gb.Emit(OpCode.CONVERT, [(byte)Neo.VM.Types.StackItemType.ByteString]);
                gb.Emit(OpCode.LDARG2);
                gb.EmitSysCall(ApplicationEngine.System_Storage_Local_Put);
                // PutLocal(key: 0xAA || sessionKeyHash, value: allowedRecipient)
                gb.Emit(OpCode.LDARG4);
                gb.EmitPush(new byte[] { 0xAA });
                gb.Emit(OpCode.LDARG2);
                gb.Emit(OpCode.CAT);
                gb.Emit(OpCode.CONVERT, [(byte)Neo.VM.Types.StackItemType.ByteString]);
                gb.EmitSysCall(ApplicationEngine.System_Storage_Local_Put);
                gb.Emit(OpCode.PUSHT);
                gb.Emit(OpCode.RET);

                spendOffset = gb.Length;
                // spend(arg0=proxy, arg1=accountId, arg2=recipient, arg3=amount)
                // loc0 = activeSessionKeyHash, loc1 = remainingQuota
                gb.Emit(OpCode.INITSLOT, [2, 4]);
                gb.Emit(OpCode.LDARG1);
                gb.EmitPush(1);
                gb.Emit(OpCode.PACK);
                gb.EmitPush((int)CallFlags.ReadStates);
                gb.EmitPush("getTxSessionKey");
                gb.EmitPush(NativeContract.SmartAccount.Hash.ToArray());
                gb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                gb.Emit(OpCode.DUP);
                gb.Emit(OpCode.ISNULL);
                gb.Emit(OpCode.NOT);
                gb.Emit(OpCode.ASSERT);
                gb.Emit(OpCode.STLOC0);

                // Verify allowedRecipient == GetLocal(0xAA || sessionKeyHash)
                gb.EmitPush(new byte[] { 0xAA });
                gb.Emit(OpCode.LDLOC0);
                gb.Emit(OpCode.CAT);
                gb.Emit(OpCode.CONVERT, [(byte)Neo.VM.Types.StackItemType.ByteString]);
                gb.EmitSysCall(ApplicationEngine.System_Storage_Local_Get);
                gb.Emit(OpCode.DUP);
                gb.Emit(OpCode.ISNULL);
                gb.Emit(OpCode.NOT);
                gb.Emit(OpCode.ASSERT);
                gb.Emit(OpCode.LDARG2);
                gb.Emit(OpCode.EQUAL);
                gb.Emit(OpCode.ASSERT);

                // Verify amount > 0 && remainingQuota >= amount, then decrement stored quota
                gb.Emit(OpCode.LDARG3);
                gb.EmitPush(0);
                gb.Emit(OpCode.GT);
                gb.Emit(OpCode.ASSERT);
                gb.Emit(OpCode.LDLOC0);
                gb.EmitSysCall(ApplicationEngine.System_Storage_Local_Get);
                gb.Emit(OpCode.DUP);
                gb.Emit(OpCode.ISNULL);
                gb.Emit(OpCode.NOT);
                gb.Emit(OpCode.ASSERT);
                gb.Emit(OpCode.CONVERT, [(byte)Neo.VM.Types.StackItemType.Integer]);
                gb.Emit(OpCode.DUP);
                gb.Emit(OpCode.LDARG3);
                gb.Emit(OpCode.GE);
                gb.Emit(OpCode.ASSERT);
                gb.Emit(OpCode.LDARG3);
                gb.Emit(OpCode.SUB);
                gb.Emit(OpCode.CONVERT, [(byte)Neo.VM.Types.StackItemType.ByteString]);
                gb.Emit(OpCode.LDLOC0);
                gb.EmitSysCall(ApplicationEngine.System_Storage_Local_Put);

                // Execute GAS.transfer(proxy, recipient, amount, null) and assert true
                gb.Emit(OpCode.PUSHNULL);
                gb.Emit(OpCode.LDARG3);
                gb.Emit(OpCode.LDARG2);
                gb.Emit(OpCode.LDARG0);
                gb.EmitPush(4);
                gb.Emit(OpCode.PACK);
                gb.EmitPush((int)CallFlags.All);
                gb.EmitPush("transfer");
                gb.EmitPush(NativeContract.GAS.Hash.ToArray());
                gb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                gb.Emit(OpCode.ASSERT);
                gb.Emit(OpCode.PUSHT);
                gb.Emit(OpCode.RET);

                guardScript = gb.ToArray();
            }

            var guardNef = new NefFile { Compiler = "stateful-guard", Source = string.Empty, Tokens = [], Script = guardScript };
            guardNef.CheckSum = NefFile.ComputeChecksum(guardNef);
            var guardManifest = new ContractManifest
            {
                Name = "StatefulAgentPolicyGuard",
                Groups = [],
                SupportedStandards = [],
                Abi = new ContractAbi
                {
                    Methods =
                    [
                        new ContractMethodDescriptor
                        {
                            Name = "setPolicy",
                            Offset = 0,
                            Safe = false,
                            ReturnType = ContractParameterType.Boolean,
                            Parameters =
                            [
                                new ContractParameterDefinition { Name = "proxy", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "accountId", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "sessionKeyHash", Type = ContractParameterType.ByteArray },
                                new ContractParameterDefinition { Name = "quota", Type = ContractParameterType.Integer },
                                new ContractParameterDefinition { Name = "allowedRecipient", Type = ContractParameterType.Hash160 },
                            ],
                        },
                        new ContractMethodDescriptor
                        {
                            Name = "spend",
                            Offset = spendOffset,
                            Safe = false,
                            ReturnType = ContractParameterType.Boolean,
                            Parameters =
                            [
                                new ContractParameterDefinition { Name = "proxy", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "accountId", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "recipient", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "amount", Type = ContractParameterType.Integer },
                            ],
                        },
                    ],
                    Events = [],
                },
                Permissions = [ContractPermission.DefaultPermission],
                Trusts = WildcardContainer<ContractPermissionDescriptor>.CreateWildcard(),
                Extra = null,
            };
            UInt160 guardHash = Neo.SmartContract.Helper.GetContractHash(UInt160.Zero, guardNef.CheckSum, guardManifest.Name);
            snapshot.AddContract(guardHash, new ContractState { Id = 888, UpdateCounter = 0, Hash = guardHash, Nef = guardNef, Manifest = guardManifest });

            // Grant Mode 2 (CalledByGuard) sessions for agentA and agentB
            uint sessionValidUntil = 200;
            uint adminExpiry = 80;
            ulong maxFee = 200_000_000UL;
            foreach (var ag in new[] { agentA, agentB })
            {
                byte[] gp = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                    ag.KeyHash, SmartAccountProtocol.SessionScopeCalledByGuard, guardHash, sessionValidUntil, maxFee, adminExpiry, 0UL);
                byte[] gd = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, gp);
                using ApplicationEngine g = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(3),
                    args: [custody.AccountId.ToArray(), ag.KeyHash,
                        (BigInteger)SmartAccountProtocol.SessionScopeCalledByGuard, guardHash.ToArray(),
                        (BigInteger)sessionValidUntil, (BigInteger)maxFee,
                        System.Array.Empty<byte>(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(gd))]);
                Assert.AreEqual(VMState.HALT, g.State, g.FaultException?.ToString());
                g.SnapshotCache.Commit();
            }

            // (a) Master 0x00 custody configures isolated quotas: agentA -> 1.00 GAS to recipientA, agentB -> 0.40 GAS to recipientB
            byte[] setPolicyScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(guardHash, "setPolicy", CallFlags.All,
                    custody.ProxyAddress.ToArray(), custody.AccountId.ToArray(), agentA.KeyHash, 100_000_000L, recipientA.ToArray());
                sb.Emit(OpCode.ASSERT);
                sb.EmitDynamicCall(guardHash, "setPolicy", CallFlags.All,
                    custody.ProxyAddress.ToArray(), custody.AccountId.ToArray(), agentB.KeyHash, 40_000_000L, recipientB.ToArray());
                sb.Emit(OpCode.ASSERT);
                setPolicyScript = sb.ToArray();
            }
            var masterConfigTx = new Transaction
            {
                Version = 0,
                Nonce = 5101,
                SystemFee = 50_000_000,
                NetworkFee = 100_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = custody.ProxyAddress, Scopes = WitnessScope.CustomContracts, AllowedContracts = [guardHash] }],
                Script = setPolicyScript,
                Witnesses = [],
            };
            byte[] masterConfigDigest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, masterConfigTx.Hash.GetSpan());
            masterConfigTx.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSingleProofBlob(custody.Sign(masterConfigDigest))),
                VerificationScript = custody.ProxyScript,
            }];
            Assert.IsTrue(masterConfigTx.VerifyWitnesses(settings, snapshot, 100_000_000));
            using (ApplicationEngine cfgApp = ApplicationEngine.Create(TriggerType.Application, masterConfigTx, snapshot, MakeBlock(4), settings, 1_000_000_000))
            {
                cfgApp.LoadScript(setPolicyScript);
                Assert.AreEqual(VMState.HALT, cfgApp.Execute(), cfgApp.FaultException?.ToString());
                cfgApp.SnapshotCache.Commit();
            }

            Transaction BuildAgentTx(TestSignerKey agent, uint nonce, byte[] script)
            {
                var tx = new Transaction
                {
                    Version = 0,
                    Nonce = nonce,
                    SystemFee = 50_000_000,
                    NetworkFee = 100_000_000,
                    ValidUntilBlock = sessionValidUntil,
                    Attributes = [],
                    Signers =
                    [
                        new Signer
                        {
                            Account = custody.ProxyAddress,
                            Scopes = WitnessScope.WitnessRules,
                            Rules = [new WitnessRule { Action = WitnessRuleAction.Allow, Condition = new CalledByContractCondition { Hash = guardHash } }],
                        },
                    ],
                    Script = script,
                    Witnesses = [],
                };
                byte[] digest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    custody.AccountId, 1UL, 0UL, tx.Hash.GetSpan());
                tx.Witnesses = [new Witness
                {
                    InvocationScript = PushMinimal(BuildSessionProofBlob(agent.KeyHash, agent.Sign(digest))),
                    VerificationScript = custody.ProxyScript,
                }];
                return tx;
            }

            // (b) Session key agentA attempting to self-raise its own quota via setPolicy MUST FAULT!
            byte[] hijackPolicyScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(guardHash, "setPolicy", CallFlags.All,
                    custody.ProxyAddress.ToArray(), custody.AccountId.ToArray(), agentA.KeyHash, 999_000_000L, recipientA.ToArray());
                hijackPolicyScript = sb.ToArray();
            }
            Transaction txHijack = BuildAgentTx(agentA, 5102, hijackPolicyScript);
            using (ApplicationEngine hijackApp = ApplicationEngine.Create(TriggerType.Application, txHijack, snapshot, MakeBlock(4), settings, 1_000_000_000))
            {
                hijackApp.LoadScript(hijackPolicyScript);
                Assert.AreEqual(VMState.FAULT, hijackApp.Execute());
            }

            // (c) Concurrent isolated agent spends: agentA spends 0.60 GAS -> recipientA; agentB spends 0.30 GAS -> recipientB
            byte[] spendA60;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(guardHash, "spend", CallFlags.All,
                    custody.ProxyAddress.ToArray(), custody.AccountId.ToArray(), recipientA.ToArray(), 60_000_000L);
                spendA60 = sb.ToArray();
            }
            Transaction txAgentA = BuildAgentTx(agentA, 5103, spendA60);
            Assert.IsTrue(txAgentA.VerifyWitnesses(settings, snapshot, 100_000_000));
            using (ApplicationEngine appA = ApplicationEngine.Create(TriggerType.Application, txAgentA, snapshot, MakeBlock(5), settings, 1_000_000_000))
            {
                appA.LoadScript(spendA60);
                Assert.AreEqual(VMState.HALT, appA.Execute(), appA.FaultException?.ToString());
                Assert.IsTrue(appA.ResultStack.Pop().GetBoolean());
                appA.SnapshotCache.Commit();
            }
            Assert.AreEqual(60_000_000L, NativeContract.GAS.BalanceOf(snapshot, recipientA));

            byte[] spendB30;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(guardHash, "spend", CallFlags.All,
                    custody.ProxyAddress.ToArray(), custody.AccountId.ToArray(), recipientB.ToArray(), 30_000_000L);
                spendB30 = sb.ToArray();
            }
            Transaction txAgentB = BuildAgentTx(agentB, 5104, spendB30);
            using (ApplicationEngine appB = ApplicationEngine.Create(TriggerType.Application, txAgentB, snapshot, MakeBlock(5), settings, 1_000_000_000))
            {
                appB.LoadScript(spendB30);
                Assert.AreEqual(VMState.HALT, appB.Execute(), appB.FaultException?.ToString());
                Assert.IsTrue(appB.ResultStack.Pop().GetBoolean());
                appB.SnapshotCache.Commit();
            }
            Assert.AreEqual(30_000_000L, NativeContract.GAS.BalanceOf(snapshot, recipientB));

            // (d) Mid-tx quota exhaustion atomic rollback: agentA remaining quota is 0.40 GAS; batched 0.30 + 0.20 = 0.50 GAS MUST FAULT & roll back!
            byte[] batchOverQuota;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(guardHash, "spend", CallFlags.All,
                    custody.ProxyAddress.ToArray(), custody.AccountId.ToArray(), recipientA.ToArray(), 30_000_000L);
                sb.Emit(OpCode.DROP);
                sb.EmitDynamicCall(guardHash, "spend", CallFlags.All,
                    custody.ProxyAddress.ToArray(), custody.AccountId.ToArray(), recipientA.ToArray(), 20_000_000L);
                batchOverQuota = sb.ToArray();
            }
            Transaction txOver = BuildAgentTx(agentA, 5105, batchOverQuota);
            using (ApplicationEngine overApp = ApplicationEngine.Create(TriggerType.Application, txOver, snapshot.CloneCache(), MakeBlock(5), settings, 1_000_000_000))
            {
                overApp.LoadScript(batchOverQuota);
                Assert.AreEqual(VMState.FAULT, overApp.Execute());
            }
            Assert.AreEqual(60_000_000L, NativeContract.GAS.BalanceOf(snapshot, recipientA));

            // (e) Wrong recipient check: agentA attempting to pay recipientB MUST FAULT
            byte[] wrongRecipientScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(guardHash, "spend", CallFlags.All,
                    custody.ProxyAddress.ToArray(), custody.AccountId.ToArray(), recipientB.ToArray(), 10_000_000L);
                wrongRecipientScript = sb.ToArray();
            }
            Transaction txWrongRecip = BuildAgentTx(agentA, 5106, wrongRecipientScript);
            using (ApplicationEngine wrongApp = ApplicationEngine.Create(TriggerType.Application, txWrongRecip, snapshot.CloneCache(), MakeBlock(5), settings, 1_000_000_000))
            {
                wrongApp.LoadScript(wrongRecipientScript);
                Assert.AreEqual(VMState.FAULT, wrongApp.Execute());
            }

            // (f) [P0-2] OracleResponse callback regression:
            // Seed txAgentA into Ledger (prefix 11) and OracleRequest #77 pointing OriginalTxid -> txAgentA.Hash into Oracle (prefix 7)
            snapshot.Add(
                new KeyBuilder(NativeContract.Ledger.Id, 11).Add(txAgentA.Hash),
                new StorageItem(new TransactionState { BlockIndex = 5, Transaction = txAgentA, State = VMState.HALT }));
            snapshot.Add(
                new KeyBuilder(NativeContract.Oracle.Id, 7).AddBigEndian(77UL),
                StorageItem.CreateSealed(new OracleRequest
                {
                    OriginalTxid = txAgentA.Hash,
                    GasForResponse = 10_00000000,
                    Url = "https://agent.neo/policy",
                    Filter = "$.ok",
                    CallbackContract = guardHash,
                    CallbackMethod = "spend",
                    UserData = [],
                }));

            var oracleCallbackTx = new Transaction
            {
                Version = 0,
                Nonce = 5107,
                SystemFee = 50_000_000,
                NetworkFee = 10_000_000,
                ValidUntilBlock = 250,
                Attributes = [new OracleResponse { Id = 77UL, Code = OracleResponseCode.Success, Result = "true"u8.ToArray() }],
                Signers = [new Signer { Account = NativeContract.Oracle.Hash, Scopes = WitnessScope.None }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [Witness.Empty],
            };

            // While agentA is active at block 6 (<= sessionValidUntil 200):
            // 1) An OracleResponse callback invoking setPolicy MUST STILL FAULT because getTxSessionKey resolves OriginalTxid -> agentA.KeyHash (NOT Null)!
            using (ApplicationEngine oracleEscalationAttempt = ApplicationEngine.Create(
                TriggerType.Application, oracleCallbackTx, snapshot.CloneCache(), MakeBlock(6), settings, 1_000_000_000))
            {
                oracleEscalationAttempt.LoadScript(hijackPolicyScript);
                Assert.AreEqual(VMState.FAULT, oracleEscalationAttempt.Execute());
            }
            // 2) An OracleResponse callback invoking spend(0.20 GAS) within agentA's remaining 0.40 GAS quota HALTs cleanly!
            byte[] spendA20;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(guardHash, "spend", CallFlags.All,
                    custody.ProxyAddress.ToArray(), custody.AccountId.ToArray(), recipientA.ToArray(), 20_000_000L);
                spendA20 = sb.ToArray();
            }
            using (ApplicationEngine oracleValidSpend = ApplicationEngine.Create(
                TriggerType.Application, oracleCallbackTx, snapshot, MakeBlock(6), settings, 1_000_000_000))
            {
                oracleValidSpend.LoadScript(spendA20);
                Assert.AreEqual(VMState.HALT, oracleValidSpend.Execute(), oracleValidSpend.FaultException?.ToString());
                Assert.IsTrue(oracleValidSpend.ResultStack.Pop().GetBoolean());
                oracleValidSpend.SnapshotCache.Commit();
            }
            Assert.AreEqual(80_000_000L, NativeContract.GAS.BalanceOf(snapshot, recipientA));

            // 3) Delayed OracleResponse arriving AFTER sessionValidUntil (at block 201 > 200) MUST FAULT (liveHeight expiry enforcement)!
            using (ApplicationEngine oracleAfterExpiry = ApplicationEngine.Create(
                TriggerType.Application, oracleCallbackTx, snapshot.CloneCache(), MakeBlock(sessionValidUntil + 1), settings, 1_000_000_000))
            {
                oracleAfterExpiry.LoadScript(spendA20);
                Assert.AreEqual(VMState.FAULT, oracleAfterExpiry.Execute());
            }

            // 4) Master custody calls revokeAllSessions at block 7 (< 200) -> subsequent OracleResponse callback immediately FAULTs!
            byte[] revAllPayload = SmartAccountProtocol.ComputeRevokeAllSessionsPayloadHash(adminExpiry, 0UL);
            byte[] revAllDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRevokeAllSessions, revAllPayload);
            using (ApplicationEngine revAll = InvokeNative(snapshot, settings, "revokeAllSessions", persistingBlock: MakeBlock(7),
                args: [custody.AccountId.ToArray(), (BigInteger)adminExpiry, BuildSingleProofBlob(custody.Sign(revAllDigest))]))
            {
                Assert.AreEqual(VMState.HALT, revAll.State, revAll.FaultException?.ToString());
                revAll.SnapshotCache.Commit();
            }
            using (ApplicationEngine oracleAfterRevoke = ApplicationEngine.Create(
                TriggerType.Application, oracleCallbackTx, snapshot.CloneCache(), MakeBlock(8), settings, 1_000_000_000))
            {
                oracleAfterRevoke.LoadScript(spendA20);
                Assert.AreEqual(VMState.FAULT, oracleAfterRevoke.Execute());
            }
        }

        [TestMethod]
        public void UnifiedLifecycleDrillsAndColdPersistenceReloadRoundTrip()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            // === Drill 1 (REQ-SA-GATE-001): Classical -> PQ Rotation On-Chain + Off-Chain Double Rejection ===
            var oldClassic = TestSignerKey.CreateEcdsa(0xC1, SignatureScheme.Secp256r1Sha256);
            byte[] pqSeed32 = Enumerable.Repeat((byte)0xC2, 32).ToArray();
            var newPq = TestSignerKey.CreateMlDsa65(pqSeed32);
            var recipient = new UInt160(Enumerable.Repeat((byte)0xD4, 20).ToArray());

            BootstrapAccountOnChain(snapshot, settings, oldClassic, blockIndex: 1);
            RegisterKeyOnChain(snapshot, settings, newPq, blockIndex: 2);
            MintGas(snapshot, settings, oldClassic.ProxyAddress, 15_00000000);

            byte[] appDomain = "neo-vault-login:v1"u8.ToArray();
            byte[] loginPayload = System.Security.Cryptography.SHA256.HashData("challenge-nonce-20261212"u8);
            byte[] dmsgEpoch1 = SmartAccountProtocol.ComputeMessageDigest(
                settings.Network, NativeContract.SmartAccount.Hash, oldClassic.AccountId, 1UL, 0UL, appDomain, loginPayload);
            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "verifyMessage",
                oldClassic.AccountId.ToArray(), appDomain, loginPayload, BuildSingleProofBlob(oldClassic.Sign(dmsgEpoch1))).GetBoolean());

            // Rotate custody from P-256 -> ML-DSA-65 (epoch: 1 -> 2), preserving original AccountId & ProxyAddress
            byte[] rotPayload = SmartAccountProtocol.ComputeRotatePayloadHash(newPq.SchemeId, newPq.KeyHash, 50);
            byte[] rotDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                oldClassic.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRotate, rotPayload);
            using (ApplicationEngine rot = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(3),
                args: [oldClassic.AccountId.ToArray(), (BigInteger)newPq.SchemeId, newPq.KeyHash, (BigInteger)50,
                    BuildSingleProofBlob(oldClassic.Sign(rotDigest)), newPq.Sign(rotDigest)]))
            {
                Assert.AreEqual(VMState.HALT, rot.State, rot.FaultException?.ToString());
                rot.SnapshotCache.Commit();
            }

            // Old key MUST be rejected on-chain (both epoch=1 and epoch=2 digests) AND off-chain via verifyMessage!
            Transaction txOldKey = new()
            {
                Version = 0,
                Nonce = 6101,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 80,
                Attributes = [],
                Signers = [new Signer { Account = oldClassic.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [],
            };
            byte[] dtxEpoch2 = SmartAccountProtocol.ComputeTxDigest(
                settings.Network, NativeContract.SmartAccount.Hash, oldClassic.AccountId, 2UL, 0UL, txOldKey.Hash.GetSpan());
            txOldKey.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSingleProofBlob(oldClassic.Sign(dtxEpoch2))),
                VerificationScript = oldClassic.ProxyScript,
            }];
            Assert.IsFalse(txOldKey.VerifyWitnesses(settings, snapshot, 50_000_000));
            Assert.IsFalse(InvokeReadOnly(snapshot, settings, "verifyMessage",
                oldClassic.AccountId.ToArray(), appDomain, loginPayload, BuildSingleProofBlob(oldClassic.Sign(dmsgEpoch1))).GetBoolean());
            byte[] dmsgEpoch2 = SmartAccountProtocol.ComputeMessageDigest(
                settings.Network, NativeContract.SmartAccount.Hash, oldClassic.AccountId, 2UL, 0UL, appDomain, loginPayload);
            Assert.IsFalse(InvokeReadOnly(snapshot, settings, "verifyMessage",
                oldClassic.AccountId.ToArray(), appDomain, loginPayload, BuildSingleProofBlob(oldClassic.Sign(dmsgEpoch2))).GetBoolean());
            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "verifyMessage",
                oldClassic.AccountId.ToArray(), appDomain, loginPayload, BuildSingleProofBlob(newPq.Sign(dmsgEpoch2))).GetBoolean());

            // === Drill 3 (REQ-SA-GATE-001): Spare-Device Seed Restore + Fail-Closed Rebind & Disbursement ===
            UInt160 originalAccountId = oldClassic.AccountId;
            UInt160 originalProxyAddress = oldClassic.ProxyAddress;
            TestSignerKey spareRestoredPq = TestSignerKey.CreateMlDsa65(pqSeed32);
            // Note: spareRestoredPq.AccountId != originalAccountId after rotation! Spare device MUST rebind via getAccount(originalAccountId).
            Assert.AreNotEqual(originalAccountId, spareRestoredPq.AccountId);
            var reboundState = (Array)InvokeReadOnly(snapshot, settings, "getAccount", originalAccountId.ToArray());
            Assert.IsTrue(reboundState[0].GetBoolean());
            Assert.AreEqual((BigInteger)SignatureScheme.MlDsa65, reboundState[1].GetInteger());
            Assert.AreSequenceEqual(spareRestoredPq.KeyHash, reboundState[2].GetSpan().ToArray());
            Assert.AreEqual(originalProxyAddress, new UInt160(InvokeReadOnly(snapshot, settings, "getAccountAddress", originalAccountId.ToArray()).GetSpan()));

            byte[] disburseScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", CallFlags.All,
                    originalProxyAddress.ToArray(), recipient.ToArray(), 25_000_000L, null!);
                disburseScript = sb.ToArray();
            }
            var spareDisburseTx = new Transaction
            {
                Version = 0,
                Nonce = 6102,
                SystemFee = 20_000_000,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 80,
                Attributes = [],
                Signers = [new Signer { Account = originalProxyAddress, Scopes = WitnessScope.CustomContracts, AllowedContracts = [NativeContract.GAS.Hash] }],
                Script = disburseScript,
                Witnesses = [],
            };
            byte[] spareTxDigest = SmartAccountProtocol.ComputeTxDigest(
                settings.Network, NativeContract.SmartAccount.Hash, originalAccountId, 2UL, 0UL, spareDisburseTx.Hash.GetSpan());
            spareDisburseTx.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSingleProofBlob(spareRestoredPq.Sign(spareTxDigest))),
                VerificationScript = SmartAccountProtocol.CreateProxyScript(originalAccountId),
            }];
            Assert.IsTrue(spareDisburseTx.VerifyWitnesses(settings, snapshot, 50_000_000));
            using (ApplicationEngine disbApp = ApplicationEngine.Create(TriggerType.Application, spareDisburseTx, snapshot, MakeBlock(4), settings, 500_000_000))
            {
                disbApp.LoadScript(disburseScript);
                Assert.AreEqual(VMState.HALT, disbApp.Execute(), disbApp.FaultException?.ToString());
                Assert.IsTrue(disbApp.ResultStack.Pop().GetBoolean());
                disbApp.SnapshotCache.Commit();
            }
            Assert.AreEqual(25_000_000L, NativeContract.GAS.BalanceOf(snapshot, recipient));

            // === Cold Snapshot Persistence Reload Round-Trip Across All 8 Storage Prefixes ===
            // Populate 0x57 (Mode 1 2-of-2 roster), 0x58 (pending threshold proposal), 0x59 (active + tombstoned sessions),
            // 0x5A (2-of-2 PQ guardians), and 0x5B (pending recovery), commit to backingStore, clone raw bytes into a cold store, and verify!
            var coSigner = TestSignerKey.CreateMlDsa65(0xC3);
            var sessActive = TestSignerKey.CreateEcdsa(0xC4);
            var sessRevoked = TestSignerKey.CreateEcdsa(0xC5);
            var guardian1 = TestSignerKey.CreateMlDsa65(0xC6);
            var guardian2 = TestSignerKey.CreateMlDsa65(0xC7);
            var recoveryTarget = TestSignerKey.CreateMlDsa65(0xC8);
            foreach (var k in new[] { coSigner, sessActive, sessRevoked, guardian1, guardian2, recoveryTarget })
                RegisterKeyOnChain(snapshot, settings, k, blockIndex: 4);

            // Configure 2-of-2 guardians (0x5A)
            var guardiansSorted = SortKeysAscending([guardian1, guardian2]);
            byte[][] gHashes = guardiansSorted.Select(k => k.KeyHash).ToArray();
            byte[] setGPayload = SmartAccountProtocol.ComputeSetGuardiansPayloadHash(90, 0UL, 2, gHashes);
            byte[] setGDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                originalAccountId, 2UL, 0UL, SmartAccountProtocol.AdminActionSetGuardians, setGPayload);
            using (ApplicationEngine sg = InvokeNative(snapshot, settings, "setGuardians", persistingBlock: MakeBlock(5),
                args: [originalAccountId.ToArray(), (BigInteger)90, (BigInteger)2, MembersParam(gHashes), BuildSingleProofBlob(spareRestoredPq.Sign(setGDigest))]))
            {
                Assert.AreEqual(VMState.HALT, sg.State, sg.FaultException?.ToString());
                sg.SnapshotCache.Commit();
            }

            // Grant two sessions in 0x59, then revoke sessRevoked to persist a live tombstone alongside sessActive
            foreach (var sk in new[] { sessActive, sessRevoked })
            {
                byte[] gp = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                    sk.KeyHash, SmartAccountProtocol.SessionScopeDirectContract, NativeContract.GAS.Hash, 90_000, 50_000_000, 90, 0UL);
                byte[] gd = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    originalAccountId, 2UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, gp);
                using ApplicationEngine gs = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(5),
                    args: [originalAccountId.ToArray(), sk.KeyHash, (BigInteger)SmartAccountProtocol.SessionScopeDirectContract,
                        NativeContract.GAS.Hash.ToArray(), (BigInteger)90_000, (BigInteger)50_000_000, System.Array.Empty<byte>(), (BigInteger)90,
                        BuildSingleProofBlob(spareRestoredPq.Sign(gd))]);
                Assert.AreEqual(VMState.HALT, gs.State, gs.FaultException?.ToString());
                gs.SnapshotCache.Commit();
            }
            byte[] revP = SmartAccountProtocol.ComputeRevokeSessionPayloadHash(sessRevoked.KeyHash, 90);
            byte[] revD = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                originalAccountId, 2UL, 0UL, SmartAccountProtocol.AdminActionRevokeSession, revP);
            using (ApplicationEngine rs = InvokeNative(snapshot, settings, "revokeSessionKey", persistingBlock: MakeBlock(5),
                args: [originalAccountId.ToArray(), sessRevoked.KeyHash, (BigInteger)90, BuildSingleProofBlob(spareRestoredPq.Sign(revD))]))
            {
                Assert.AreEqual(VMState.HALT, rs.State, rs.FaultException?.ToString());
                rs.SnapshotCache.Commit();
            }

            // Transition to Mode 1 2-of-2 threshold (0x57), then create a fresh pending threshold proposal (0x58) & pending recovery (0x5B)
            var rosterSorted = SortKeysAscending([spareRestoredPq, coSigner]);
            byte[][] rHashes = rosterSorted.Select(k => k.KeyHash).ToArray();
            byte[] prop1P = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(90, 2, rHashes);
            byte[] prop1D = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                originalAccountId, 2UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, prop1P);
            using (ApplicationEngine p1 = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(6),
                args: [originalAccountId.ToArray(), (BigInteger)90, (BigInteger)2, MembersParam(rHashes), BuildSingleProofBlob(spareRestoredPq.Sign(prop1D))]))
            {
                Assert.AreEqual(VMState.HALT, p1.State, p1.FaultException?.ToString());
                p1.SnapshotCache.Commit();
            }
            uint applyHeight = 6 + SmartAccountProtocol.ThresholdDelayBlocks;
            using (ApplicationEngine ap1 = InvokeNative(snapshot, settings, "applyThreshold", persistingBlock: MakeBlock(applyHeight),
                args: [originalAccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, ap1.State, ap1.FaultException?.ToString());
                ap1.SnapshotCache.Commit();
            }

            // Add pending proposal (0x58: M=0 disable back to single-key) & pending recovery (0x5B) at (epoch=3, rosterGen=1)
            uint postApplyExpiry = applyHeight + 100;
            byte[] propDisableP = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(postApplyExpiry, 0, [spareRestoredPq.KeyHash]);
            byte[] propDisableD = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                originalAccountId, 3UL, 1UL, SmartAccountProtocol.AdminActionProposeThreshold, propDisableP);
            using (ApplicationEngine p2 = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(applyHeight + 1),
                args: [originalAccountId.ToArray(), (BigInteger)postApplyExpiry, BigInteger.Zero, MembersParam([spareRestoredPq.KeyHash]),
                    BuildThresholdProofBlob(rosterSorted, rosterSorted.Select(k => (k, k.Sign(propDisableD))).ToList())]))
            {
                Assert.AreEqual(VMState.HALT, p2.State, p2.FaultException?.ToString());
                p2.SnapshotCache.Commit();
            }

            byte[] initRecP = SmartAccountProtocol.ComputeInitiateRecoveryPayloadHash(recoveryTarget.SchemeId, recoveryTarget.KeyHash, postApplyExpiry);
            byte[] initRecD = SmartAccountProtocol.ComputeGuardianDigest(settings.Network, NativeContract.SmartAccount.Hash,
                originalAccountId, 3UL, 1UL, SmartAccountProtocol.GuardianActionInitiateRecovery, initRecP);
            using (ApplicationEngine ir = InvokeNative(snapshot, settings, "initiateRecovery", persistingBlock: MakeBlock(applyHeight + 2),
                args: [originalAccountId.ToArray(), (BigInteger)recoveryTarget.SchemeId, recoveryTarget.KeyHash, (BigInteger)postApplyExpiry,
                    BuildThresholdProofBlob(guardiansSorted, guardiansSorted.Select(k => (k, k.Sign(initRecD))).ToList())]))
            {
                Assert.AreEqual(VMState.HALT, ir.State, ir.FaultException?.ToString());
                ir.SnapshotCache.Commit();
            }

            // Serialize every live (StorageKey, StorageItem) pair to flat byte[] arrays and load into a cold MemoryStore
            var coldBackingStore = new Neo.Persistence.Providers.MemoryStore();
            int copiedEntries = 0;
            foreach (var (skey, sitem) in snapshot.Find(SeekDirection.Forward))
            {
                coldBackingStore.Put(skey.ToArray(), sitem.Value.ToArray());
                copiedEntries++;
            }
            Assert.IsGreaterThan(10, copiedEntries);

            DataCache coldSnapshot = new StoreCache(coldBackingStore);
            var coldAcc = (Array)InvokeReadOnly(coldSnapshot, settings, "getAccount", originalAccountId.ToArray());
            Assert.IsTrue(coldAcc[0].GetBoolean());
            Assert.AreEqual((BigInteger)SmartAccountProtocol.ModeThreshold, coldAcc[3].GetInteger());
            Assert.AreEqual((BigInteger)3, coldAcc[4].GetInteger()); // epoch == 3 (rotateCustody -> 2, applyThreshold -> 3)
            Assert.AreEqual((BigInteger)1, coldAcc[5].GetInteger()); // rosterGen == 1
            Assert.AreEqual((BigInteger)2, coldAcc[6].GetInteger()); // thresholdM == 2
            var exit = (Array)coldAcc[8];
            Assert.AreEqual(BigInteger.Zero, exit[5].GetInteger());
            var targets = (Array)exit[6];
            Assert.HasCount(1, targets);
            Assert.AreSequenceEqual(spareRestoredPq.KeyHash, targets[0].GetSpan().ToArray());

            // Active session at (epoch=2, rosterGen=0) is invalidated after applyThreshold bumped (epoch=3, rosterGen=1), and tombstoned session remains null
            Assert.IsTrue(InvokeReadOnly(coldSnapshot, settings, "getSessionKey", originalAccountId.ToArray(), sessRevoked.KeyHash).IsNull);
            Assert.IsTrue(InvokeReadOnly(coldSnapshot, settings, "getSessionKey", originalAccountId.ToArray(), sessActive.KeyHash).IsNull);

            var coldRecovery = (Array)InvokeReadOnly(coldSnapshot, settings, "getRecovery", originalAccountId.ToArray());
            Assert.AreEqual((BigInteger)2, coldRecovery[0].GetInteger()); // guardianThresholdM == 2 (0x5A)
            Assert.AreEqual((BigInteger)2, coldRecovery[1].GetInteger()); // guardianGen == 2 (setGuardians -> 1, initiateRecovery -> 2)
            Assert.HasCount(2, (Array)coldRecovery[2]);
            var coldPendingRecovery = (Array)coldRecovery[3]; // pendingRecovery (0x5B)
            Assert.AreSequenceEqual(recoveryTarget.KeyHash, coldPendingRecovery[2].GetSpan().ToArray());

            // 2-of-2 PQ threshold witness verifies cleanly against cold-reloaded snapshot!
            var coldThresholdTx = new Transaction
            {
                Version = 0,
                Nonce = 6199,
                SystemFee = 0,
                NetworkFee = 100_000_000,
                ValidUntilBlock = 80,
                Attributes = [],
                Signers = [new Signer { Account = originalProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [],
            };
            byte[] coldTxDigest = SmartAccountProtocol.ComputeTxDigest(
                settings.Network, NativeContract.SmartAccount.Hash, originalAccountId, 3UL, 1UL, coldThresholdTx.Hash.GetSpan());
            coldThresholdTx.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildThresholdProofBlob(rosterSorted, rosterSorted.Select(k => (k, k.Sign(coldTxDigest))).ToList())),
                VerificationScript = SmartAccountProtocol.CreateProxyScript(originalAccountId),
            }];
            Assert.IsTrue(coldThresholdTx.VerifyWitnesses(settings, coldSnapshot, 100_000_000));
        }

        [TestMethod]
        public void NativeWitnessRulesBooleanSubScopingEnforcesSessionBoundariesForAiAgents()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            var custody = TestSignerKey.CreateMlDsa65(0xC1);
            var directAgent = TestSignerKey.CreateEcdsa(0xC2, SignatureScheme.Secp256r1Sha256);
            var guardedAgent = TestSignerKey.CreateEcdsa(0xC3, SignatureScheme.Secp256k1Sha256);
            var recipient = new UInt160(Enumerable.Repeat((byte)0xD1, 20).ToArray());

            BootstrapAccountOnChain(snapshot, settings, custody, blockIndex: 1);
            RegisterKeyOnChain(snapshot, settings, directAgent, blockIndex: 2);
            RegisterKeyOnChain(snapshot, settings, guardedAgent, blockIndex: 2);
            MintGas(snapshot, settings, custody.ProxyAddress, 20_00000000);

            // Deploy minimal guard that invokes getTxSessionKey then calls GAS.transfer or NEO.transfer
            byte[] guardScript;
            int callGasOffset;
            int callNeoOffset;
            using (var gb = new ScriptBuilder())
            {
                // callGas(proxy, accountId, recipient, amount)
                gb.Emit(OpCode.INITSLOT, [0, 4]);
                gb.Emit(OpCode.LDARG1);
                gb.EmitPush(1);
                gb.Emit(OpCode.PACK);
                gb.EmitPush((int)CallFlags.ReadStates);
                gb.EmitPush("getTxSessionKey");
                gb.EmitPush(NativeContract.SmartAccount.Hash.ToArray());
                gb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                gb.Emit(OpCode.ISNULL);
                gb.Emit(OpCode.NOT);
                gb.Emit(OpCode.ASSERT);
                gb.Emit(OpCode.PUSHNULL);
                gb.Emit(OpCode.LDARG3);
                gb.Emit(OpCode.LDARG2);
                gb.Emit(OpCode.LDARG0);
                gb.EmitPush(4);
                gb.Emit(OpCode.PACK);
                gb.EmitPush((int)CallFlags.All);
                gb.EmitPush("transfer");
                gb.EmitPush(NativeContract.GAS.Hash.ToArray());
                gb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                gb.Emit(OpCode.RET);

                callGasOffset = 0;
                callNeoOffset = gb.Length;
                // callNeo(proxy, accountId, recipient, amount)
                gb.Emit(OpCode.INITSLOT, [0, 4]);
                gb.Emit(OpCode.LDARG1);
                gb.EmitPush(1);
                gb.Emit(OpCode.PACK);
                gb.EmitPush((int)CallFlags.ReadStates);
                gb.EmitPush("getTxSessionKey");
                gb.EmitPush(NativeContract.SmartAccount.Hash.ToArray());
                gb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                gb.Emit(OpCode.ISNULL);
                gb.Emit(OpCode.NOT);
                gb.Emit(OpCode.ASSERT);
                gb.Emit(OpCode.PUSHNULL);
                gb.Emit(OpCode.LDARG3);
                gb.Emit(OpCode.LDARG2);
                gb.Emit(OpCode.LDARG0);
                gb.EmitPush(4);
                gb.Emit(OpCode.PACK);
                gb.EmitPush((int)CallFlags.All);
                gb.EmitPush("transfer");
                gb.EmitPush(NativeContract.NEO.Hash.ToArray());
                gb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                gb.Emit(OpCode.RET);

                guardScript = gb.ToArray();
            }
            var guardNef = new NefFile { Compiler = "subscope-guard", Source = string.Empty, Tokens = [], Script = guardScript };
            guardNef.CheckSum = NefFile.ComputeChecksum(guardNef);
            var guardManifest = new ContractManifest
            {
                Name = "SubScopeGuard",
                Groups = [],
                SupportedStandards = [],
                Abi = new ContractAbi
                {
                    Methods =
                    [
                        new ContractMethodDescriptor
                        {
                            Name = "callGas",
                            Offset = callGasOffset,
                            Safe = false,
                            ReturnType = ContractParameterType.Boolean,
                            Parameters =
                            [
                                new ContractParameterDefinition { Name = "proxy", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "accountId", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "recipient", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "amount", Type = ContractParameterType.Integer },
                            ],
                        },
                        new ContractMethodDescriptor
                        {
                            Name = "callNeo",
                            Offset = callNeoOffset,
                            Safe = false,
                            ReturnType = ContractParameterType.Boolean,
                            Parameters =
                            [
                                new ContractParameterDefinition { Name = "proxy", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "accountId", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "recipient", Type = ContractParameterType.Hash160 },
                                new ContractParameterDefinition { Name = "amount", Type = ContractParameterType.Integer },
                            ],
                        },
                    ],
                    Events = [],
                },
                Permissions = [ContractPermission.DefaultPermission],
                Trusts = WildcardContainer<ContractPermissionDescriptor>.CreateWildcard(),
                Extra = null,
            };
            UInt160 guardHash = Neo.SmartContract.Helper.GetContractHash(UInt160.Zero, guardNef.CheckSum, guardManifest.Name);
            snapshot.AddContract(guardHash, new ContractState { Id = 889, UpdateCounter = 0, Hash = guardHash, Nef = guardNef, Manifest = guardManifest });

            // Grant Mode 1 (DirectContract = GAS) and Mode 2 (CalledByGuard = guardHash)
            foreach (var (agent, mode, allowed) in new[] {
                (directAgent, SmartAccountProtocol.SessionScopeDirectContract, NativeContract.GAS.Hash),
                (guardedAgent, SmartAccountProtocol.SessionScopeCalledByGuard, guardHash)
            })
            {
                byte[] gp = SmartAccountProtocol.ComputeGrantSessionPayloadHash(agent.KeyHash, mode, allowed, 200, 100_000_000UL, 80, 0UL);
                byte[] gd = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    custody.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, gp);
                using ApplicationEngine g = InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(3),
                    args: [custody.AccountId.ToArray(), agent.KeyHash, (BigInteger)mode, allowed.ToArray(),
                        (BigInteger)200, (BigInteger)100_000_000UL, System.Array.Empty<byte>(), (BigInteger)80, BuildSingleProofBlob(custody.Sign(gd))]);
                Assert.AreEqual(VMState.HALT, g.State, g.FaultException?.ToString());
                g.SnapshotCache.Commit();
            }

            // 1. Mode 1 narrowed via WitnessRules: Allow(And(ScriptHash(GAS), CalledByEntry))
            byte[] directGasScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", CallFlags.All,
                    custody.ProxyAddress.ToArray(), recipient.ToArray(), 5_000_000L, null);
                sb.Emit(OpCode.ASSERT);
                sb.Emit(OpCode.RET);
                directGasScript = sb.ToArray();
            }
            var mode1NarrowTx = new Transaction
            {
                Version = 0,
                Nonce = 9101,
                SystemFee = 20_000_000,
                NetworkFee = 20_000_000,
                ValidUntilBlock = 150,
                Attributes = [],
                Signers = [new Signer
                {
                    Account = custody.ProxyAddress,
                    Scopes = WitnessScope.WitnessRules,
                    Rules =
                    [
                        new WitnessRule
                        {
                            Action = WitnessRuleAction.Allow,
                            Condition = new AndCondition
                            {
                                Expressions =
                                [
                                    new ScriptHashCondition { Hash = NativeContract.GAS.Hash },
                                    new CalledByEntryCondition(),
                                ],
                            },
                        },
                    ],
                }],
                Script = directGasScript,
                Witnesses = [],
            };
            byte[] d1 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, mode1NarrowTx.Hash.GetSpan());
            mode1NarrowTx.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSessionProofBlob(directAgent.KeyHash, directAgent.Sign(d1))),
                VerificationScript = custody.ProxyScript,
            }];
            Assert.IsTrue(mode1NarrowTx.VerifyWitnesses(settings, snapshot, 50_000_000));
            using (ApplicationEngine app1 = ApplicationEngine.Create(TriggerType.Application, mode1NarrowTx, snapshot.CloneCache(), MakeBlock(4), settings, mode1NarrowTx.SystemFee))
            {
                app1.LoadScript(mode1NarrowTx.Script);
                Assert.AreEqual(VMState.HALT, app1.Execute(), app1.FaultException?.ToString());
            }

            // 2. Mode 2 narrowed via WitnessRules: [Deny(ScriptHash(NEO)), Allow(And(CalledByContract(guardHash), ScriptHash(GAS)))]
            byte[] guardGasCallScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(guardHash, "callGas", CallFlags.All,
                    custody.ProxyAddress.ToArray(), custody.AccountId.ToArray(), recipient.ToArray(), 3_000_000L);
                sb.Emit(OpCode.ASSERT);
                guardGasCallScript = sb.ToArray();
            }
            var mode2NarrowGasTx = new Transaction
            {
                Version = 0,
                Nonce = 9102,
                SystemFee = 30_000_000,
                NetworkFee = 20_000_000,
                ValidUntilBlock = 150,
                Attributes = [],
                Signers = [new Signer
                {
                    Account = custody.ProxyAddress,
                    Scopes = WitnessScope.WitnessRules,
                    Rules =
                    [
                        new WitnessRule { Action = WitnessRuleAction.Deny, Condition = new ScriptHashCondition { Hash = NativeContract.NEO.Hash } },
                        new WitnessRule
                        {
                            Action = WitnessRuleAction.Allow,
                            Condition = new AndCondition
                            {
                                Expressions =
                                [
                                    new CalledByContractCondition { Hash = guardHash },
                                    new ScriptHashCondition { Hash = NativeContract.GAS.Hash },
                                ],
                            },
                        },
                    ],
                }],
                Script = guardGasCallScript,
                Witnesses = [],
            };
            byte[] d2 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, mode2NarrowGasTx.Hash.GetSpan());
            mode2NarrowGasTx.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSessionProofBlob(guardedAgent.KeyHash, guardedAgent.Sign(d2))),
                VerificationScript = custody.ProxyScript,
            }];
            Assert.IsTrue(mode2NarrowGasTx.VerifyWitnesses(settings, snapshot, 50_000_000));
            using (ApplicationEngine app2 = ApplicationEngine.Create(TriggerType.Application, mode2NarrowGasTx, snapshot.CloneCache(), MakeBlock(4), settings, mode2NarrowGasTx.SystemFee))
            {
                app2.LoadScript(mode2NarrowGasTx.Script);
                Assert.AreEqual(VMState.HALT, app2.Execute(), app2.FaultException?.ToString());
            }

            // Calling guard.callNeo under those exact narrowed WitnessRules passes VerifyWitnesses (guard IS caller)
            // yet fails inside NEO.transfer CheckWitness at NeoVM runtime because ScriptHash(GAS) + Deny(NEO) blocks NEO!
            byte[] guardNeoCallScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(guardHash, "callNeo", CallFlags.All,
                    custody.ProxyAddress.ToArray(), custody.AccountId.ToArray(), recipient.ToArray(), 1L);
                sb.Emit(OpCode.ASSERT);
                guardNeoCallScript = sb.ToArray();
            }
            var mode2BlockedNeoTx = new Transaction
            {
                Version = 0,
                Nonce = 9103,
                SystemFee = 30_000_000,
                NetworkFee = 20_000_000,
                ValidUntilBlock = 150,
                Attributes = [],
                Signers = mode2NarrowGasTx.Signers,
                Script = guardNeoCallScript,
                Witnesses = [],
            };
            byte[] d3 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                custody.AccountId, 1UL, 0UL, mode2BlockedNeoTx.Hash.GetSpan());
            mode2BlockedNeoTx.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSessionProofBlob(guardedAgent.KeyHash, guardedAgent.Sign(d3))),
                VerificationScript = custody.ProxyScript,
            }];
            Assert.IsTrue(mode2BlockedNeoTx.VerifyWitnesses(settings, snapshot, 50_000_000));
            using (ApplicationEngine app3 = ApplicationEngine.Create(TriggerType.Application, mode2BlockedNeoTx, snapshot.CloneCache(), MakeBlock(4), settings, mode2BlockedNeoTx.SystemFee))
            {
                app3.LoadScript(mode2BlockedNeoTx.Script);
                Assert.AreEqual(VMState.FAULT, app3.Execute());
            }

            // 3. Unsound WitnessRules shapes MUST fail closed in IsSessionScopeSatisfied / VerifyWitnesses
            var unsafeTx = new Transaction
            {
                Version = 0,
                Nonce = 9104,
                SystemFee = 10_000_000,
                NetworkFee = 20_000_000,
                ValidUntilBlock = 150,
                Attributes = [],
                Signers = [new Signer { Account = custody.ProxyAddress, Scopes = WitnessScope.WitnessRules, Rules = [] }],
                Script = directGasScript,
                Witnesses = [],
            };
            WitnessRule[][] unsafeRuleSets =
            [
                [new WitnessRule { Action = WitnessRuleAction.Allow, Condition = new BooleanCondition { Expression = true } }],
                [new WitnessRule { Action = WitnessRuleAction.Allow, Condition = new OrCondition { Expressions = [new CalledByContractCondition { Hash = guardHash }, new CalledByEntryCondition()] } }],
                [new WitnessRule { Action = WitnessRuleAction.Allow, Condition = new NotCondition { Expression = new CalledByContractCondition { Hash = NativeContract.NEO.Hash } } }],
                [new WitnessRule { Action = WitnessRuleAction.Deny, Condition = new ScriptHashCondition { Hash = NativeContract.NEO.Hash } }],
                [new WitnessRule { Action = WitnessRuleAction.Allow, Condition = new ScriptHashCondition { Hash = NativeContract.GAS.Hash } }], // Wrong condition type for Mode 2!
            ];
            foreach (WitnessRule[] badRules in unsafeRuleSets)
            {
                unsafeTx.Signers[0].Rules = badRules;
                Assert.IsFalse(SmartAccount.IsSessionScopeSatisfied(unsafeTx, custody.ProxyAddress, SmartAccountProtocol.SessionScopeCalledByGuard, guardHash));
            }
            // Wrong target ScriptHash (NEO instead of GAS) or wrong condition type (CalledByContract instead of ScriptHash) MUST fail Mode 1!
            unsafeTx.Signers[0].Rules = [new WitnessRule { Action = WitnessRuleAction.Allow, Condition = new ScriptHashCondition { Hash = NativeContract.NEO.Hash } }];
            Assert.IsFalse(SmartAccount.IsSessionScopeSatisfied(unsafeTx, custody.ProxyAddress, SmartAccountProtocol.SessionScopeDirectContract, NativeContract.GAS.Hash));
            unsafeTx.Signers[0].Rules = [new WitnessRule { Action = WitnessRuleAction.Allow, Condition = new CalledByContractCondition { Hash = NativeContract.GAS.Hash } }];
            Assert.IsFalse(SmartAccount.IsSessionScopeSatisfied(unsafeTx, custody.ProxyAddress, SmartAccountProtocol.SessionScopeDirectContract, NativeContract.GAS.Hash));
        }

        [TestMethod]
        public void LiveCheckWitnessRejectsStaleSingleBootstrapThresholdAndSessionAcrossTxBlockAndOracle()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            var k1 = TestSignerKey.CreateMlDsa65(0xD1);
            var k2 = TestSignerKey.CreateMlDsa65(0xD2);
            var k3 = TestSignerKey.CreateMlDsa65(0xD3);
            RegisterKeyOnChain(snapshot, settings, k2, blockIndex: 1);
            RegisterKeyOnChain(snapshot, settings, k3, blockIndex: 1);
            MintGas(snapshot, settings, k1.ProxyAddress, 100_00000000);

            // Probe contract: simply returns Runtime.CheckWitness(proxy)
            byte[] probeScript;
            using (var sb = new ScriptBuilder())
            {
                sb.Emit(OpCode.INITSLOT, [0, 1]);
                sb.Emit(OpCode.LDARG0);
                sb.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness);
                sb.Emit(OpCode.RET);
                probeScript = sb.ToArray();
            }
            var probeContract = Neo.UnitTests.TestUtils.GetContract(probeScript,
                Neo.UnitTests.TestUtils.CreateManifest("checkProxy", ContractParameterType.Boolean, ContractParameterType.Hash160));
            probeContract.Manifest.Permissions = [ContractPermission.DefaultPermission];
            snapshot.AddContract(probeContract.Hash, probeContract);

            // 1. Intra-tx invalidation from 0x01 bootstrap witness after immediate rotateCustody -> CheckWitness(proxy) == false
            byte[] rot0NewPayload = SmartAccountProtocol.ComputeRotatePayloadHash(k2.SchemeId, k2.KeyHash, 50);
            byte[] rot0NewDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                k1.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRotate, rot0NewPayload);
            byte[] compoundBootRotateProbe;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "bootstrapAccount", CallFlags.All, k1.AccountId.ToArray());
                sb.EmitDynamicCall(probeContract.Hash, "checkProxy", CallFlags.ReadStates, k1.ProxyAddress.ToArray());
                sb.Emit(OpCode.ASSERT);
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "rotateCustody", CallFlags.All,
                    k1.AccountId.ToArray(), (BigInteger)k2.SchemeId, k2.KeyHash, (BigInteger)50, System.Array.Empty<byte>(), k2.Sign(rot0NewDigest));
                sb.EmitDynamicCall(probeContract.Hash, "checkProxy", CallFlags.ReadStates, k1.ProxyAddress.ToArray());
                sb.Emit(OpCode.RET);
                compoundBootRotateProbe = sb.ToArray();
            }
            var txBootRot = new Transaction
            {
                Version = 0,
                Nonce = 9201,
                SystemFee = 20_000_000,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer { Account = k1.ProxyAddress, Scopes = WitnessScope.Global }],
                Script = compoundBootRotateProbe,
                Witnesses = [],
            };
            byte[] bootDsaTx = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                k1.AccountId, 0UL, 0UL, txBootRot.Hash.GetSpan());
            txBootRot.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildBootstrapProofBlob(k1.SchemeId, k1.PublicKey, k1.Sign(bootDsaTx))),
                VerificationScript = k1.ProxyScript,
            }];
            Assert.IsTrue(txBootRot.VerifyWitnesses(settings, snapshot, 60_000_000));
            using (ApplicationEngine bootApp = ApplicationEngine.Create(TriggerType.Application, txBootRot, snapshot, MakeBlock(2), settings, 1_000_000_000))
            {
                bootApp.LoadScript(compoundBootRotateProbe);
                Assert.AreEqual(VMState.HALT, bootApp.Execute(), bootApp.FaultException?.ToString());
                Assert.IsFalse(bootApp.ResultStack.Pop().GetBoolean());
                bootApp.SnapshotCache.Commit();
            }

            // 2. Intra-block + Cross-block OracleResponse invalidation for 0x00 SingleKey after rotateCustody(k2 -> k3)
            byte[] callProbeOnly;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(probeContract.Hash, "checkProxy", CallFlags.ReadStates, k1.ProxyAddress.ToArray());
                sb.Emit(OpCode.RET);
                callProbeOnly = sb.ToArray();
            }
            var txOldK2 = new Transaction
            {
                Version = 0,
                Nonce = 9202,
                SystemFee = 10_000_000,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 80,
                Attributes = [],
                Signers = [new Signer { Account = k1.ProxyAddress, Scopes = WitnessScope.Global }],
                Script = callProbeOnly,
                Witnesses = [],
            };
            byte[] dtxK2 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                k1.AccountId, 2UL, 0UL, txOldK2.Hash.GetSpan());
            txOldK2.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSingleProofBlob(k2.Sign(dtxK2))),
                VerificationScript = k1.ProxyScript,
            }];
            Assert.IsTrue(txOldK2.VerifyWitnesses(settings, snapshot, 60_000_000));

            using (ApplicationEngine beforeApp = ApplicationEngine.Create(TriggerType.Application, txOldK2, snapshot.CloneCache(), MakeBlock(3), settings, 500_000_000))
            {
                beforeApp.LoadScript(callProbeOnly);
                Assert.AreEqual(VMState.HALT, beforeApp.Execute());
                Assert.IsTrue(beforeApp.ResultStack.Pop().GetBoolean());
            }

            DataCache preRotOracleSnap = snapshot.CloneCache();
            preRotOracleSnap.Add(
                new KeyBuilder(NativeContract.Ledger.Id, 11).Add(txOldK2.Hash),
                new StorageItem(new TransactionState { BlockIndex = 3, Transaction = txOldK2, State = VMState.HALT }));
            preRotOracleSnap.Add(
                new KeyBuilder(NativeContract.Oracle.Id, 7).AddBigEndian(88UL),
                StorageItem.CreateSealed(new OracleRequest
                {
                    OriginalTxid = txOldK2.Hash,
                    GasForResponse = 10_00000000,
                    Url = "https://oracle.neo/live",
                    Filter = "$.ok",
                    CallbackContract = probeContract.Hash,
                    CallbackMethod = "checkProxy",
                    UserData = [],
                }));
            var oracleRespTx = new Transaction
            {
                Version = 0,
                Nonce = 9203,
                SystemFee = 50_000_000,
                NetworkFee = 10_000_000,
                ValidUntilBlock = 200,
                Attributes = [new OracleResponse { Id = 88UL, Code = OracleResponseCode.Success, Result = "true"u8.ToArray() }],
                Signers = [new Signer { Account = NativeContract.Oracle.Hash, Scopes = WitnessScope.None }],
                Script = callProbeOnly,
                Witnesses = [Witness.Empty],
            };
            using (ApplicationEngine oracleBefore = ApplicationEngine.Create(TriggerType.Application, oracleRespTx, preRotOracleSnap.CloneCache(), MakeBlock(4), settings, 500_000_000))
            {
                oracleBefore.LoadScript(callProbeOnly);
                Assert.AreEqual(VMState.HALT, oracleBefore.Execute());
                Assert.IsTrue(oracleBefore.ResultStack.Pop().GetBoolean());
            }

            byte[] rot2Payload = SmartAccountProtocol.ComputeRotatePayloadHash(k3.SchemeId, k3.KeyHash, 80);
            byte[] rot2Digest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                k1.AccountId, 2UL, 0UL, SmartAccountProtocol.AdminActionRotate, rot2Payload);
            using (ApplicationEngine rot2 = InvokeNative(preRotOracleSnap, settings, "rotateCustody", persistingBlock: MakeBlock(4),
                args: [k1.AccountId.ToArray(), (BigInteger)k3.SchemeId, k3.KeyHash, (BigInteger)80,
                    BuildSingleProofBlob(k2.Sign(rot2Digest)), k3.Sign(rot2Digest)]))
            {
                Assert.AreEqual(VMState.HALT, rot2.State, rot2.FaultException?.ToString());
                rot2.SnapshotCache.Commit();
            }

            using (ApplicationEngine afterSameBlock = ApplicationEngine.Create(TriggerType.Application, txOldK2, preRotOracleSnap.CloneCache(), MakeBlock(4), settings, 500_000_000))
            {
                afterSameBlock.LoadScript(callProbeOnly);
                Assert.AreEqual(VMState.HALT, afterSameBlock.Execute());
                Assert.IsFalse(afterSameBlock.ResultStack.Pop().GetBoolean());
            }
            using (ApplicationEngine oracleAfterRot = ApplicationEngine.Create(TriggerType.Application, oracleRespTx, preRotOracleSnap.CloneCache(), MakeBlock(5), settings, 500_000_000))
            {
                oracleAfterRot.LoadScript(callProbeOnly);
                Assert.AreEqual(VMState.HALT, oracleAfterRot.Execute());
                Assert.IsFalse(oracleAfterRot.ResultStack.Pop().GetBoolean());
            }
        }

        [TestMethod]
        public void WitnessFirstSelfAuthenticationAtomicOnboardingAndAdversarialRejections()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            var founder = TestSignerKey.CreateMlDsa65(0xE1);
            var g1 = TestSignerKey.CreateMlDsa65(0xE2);
            var agent = TestSignerKey.CreateEcdsa(0xE3);
            var newKey = TestSignerKey.CreateMlDsa65(0xE4);
            foreach (var k in new[] { g1, agent, newKey })
                RegisterKeyOnChain(snapshot, settings, k, blockIndex: 1);
            MintGas(snapshot, settings, founder.ProxyAddress, 100_00000000);

            // 1. Single-signature atomic onboarding tx: [bootstrapAccount, setGuardians(authProof=[]), grantSessionKey(authProof=[])]
            byte[] onboardScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "bootstrapAccount", CallFlags.All, founder.AccountId.ToArray());
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "setGuardians", CallFlags.All,
                    founder.AccountId.ToArray(), (BigInteger)80, (BigInteger)1, MembersParam([g1.KeyHash]), System.Array.Empty<byte>());
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "grantSessionKey", CallFlags.All,
                    founder.AccountId.ToArray(), agent.KeyHash, (BigInteger)SmartAccountProtocol.SessionScopeDirectContract,
                    NativeContract.GAS.Hash.ToArray(), (BigInteger)200, (BigInteger)50_000_000, System.Array.Empty<byte>(), (BigInteger)80, System.Array.Empty<byte>());
                onboardScript = sb.ToArray();
            }
            var txOnboard = new Transaction
            {
                Version = 0,
                Nonce = 9301,
                SystemFee = 30_000_000,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 80,
                Attributes = [],
                Signers = [new Signer { Account = founder.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = onboardScript,
                Witnesses = [],
            };
            byte[] dsaBoot = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                founder.AccountId, 0UL, 0UL, txOnboard.Hash.GetSpan());
            txOnboard.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildBootstrapProofBlob(founder.SchemeId, founder.PublicKey, founder.Sign(dsaBoot))),
                VerificationScript = founder.ProxyScript,
            }];
            Assert.IsTrue(txOnboard.VerifyWitnesses(settings, snapshot, 60_000_000));
            using (ApplicationEngine appOnboard = ApplicationEngine.Create(TriggerType.Application, txOnboard, snapshot, MakeBlock(2), settings, 1_000_000_000))
            {
                appOnboard.LoadScript(onboardScript);
                Assert.AreEqual(VMState.HALT, appOnboard.Execute(), appOnboard.FaultException?.ToString());
                appOnboard.SnapshotCache.Commit();
            }
            Array recState = (Array)InvokeReadOnly(snapshot, settings, "getRecovery", founder.AccountId.ToArray());
            Assert.AreEqual((BigInteger)1, recState[0].GetInteger());
            Assert.IsFalse(InvokeReadOnly(snapshot, settings, "getSessionKey", founder.AccountId.ToArray(), agent.KeyHash).IsNull);

            // 2a. Intermediate contract reentrant call to revokeAllSessions(authProof=[]) under WitnessScope.Global MUST FAULT!
            byte[] relayContractScript;
            using (var sb = new ScriptBuilder())
            {
                sb.Emit(OpCode.INITSLOT, [0, 1]);
                sb.EmitPush(System.Array.Empty<byte>());
                sb.EmitPush((BigInteger)80);
                sb.Emit(OpCode.LDARG0);
                sb.EmitPush(3);
                sb.Emit(OpCode.PACK);
                sb.EmitPush((int)CallFlags.All);
                sb.EmitPush("revokeAllSessions");
                sb.EmitPush(NativeContract.SmartAccount.Hash.ToArray());
                sb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                sb.Emit(OpCode.RET);
                relayContractScript = sb.ToArray();
            }
            var relayContract = Neo.UnitTests.TestUtils.GetContract(relayContractScript,
                Neo.UnitTests.TestUtils.CreateManifest("relayRevoke", ContractParameterType.Void, ContractParameterType.Hash160));
            relayContract.Manifest.Permissions = [ContractPermission.DefaultPermission];
            snapshot.AddContract(relayContract.Hash, relayContract);

            byte[] callRelayScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(relayContract.Hash, "relayRevoke", CallFlags.All, founder.AccountId.ToArray());
                callRelayScript = sb.ToArray();
            }
            var txRelayAttack = new Transaction
            {
                Version = 0,
                Nonce = 9302,
                SystemFee = 20_000_000,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 80,
                Attributes = [],
                Signers = [new Signer { Account = founder.ProxyAddress, Scopes = WitnessScope.Global }],
                Script = callRelayScript,
                Witnesses = [],
            };
            byte[] dtxFounder = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                founder.AccountId, 1UL, 0UL, txRelayAttack.Hash.GetSpan());
            txRelayAttack.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSingleProofBlob(founder.Sign(dtxFounder))),
                VerificationScript = founder.ProxyScript,
            }];
            using (ApplicationEngine relayApp = ApplicationEngine.Create(TriggerType.Application, txRelayAttack, snapshot.CloneCache(), MakeBlock(3), settings, 500_000_000))
            {
                relayApp.LoadScript(callRelayScript);
                Assert.AreEqual(VMState.FAULT, relayApp.Execute());
            }

            // 2b. Session key (0x03) trying Witness-First authProof=[] MUST FAULT
            byte[] callRevokeAllSelf;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "revokeAllSessions", CallFlags.All,
                    founder.AccountId.ToArray(), (BigInteger)80, System.Array.Empty<byte>());
                callRevokeAllSelf = sb.ToArray();
            }
            var txSessionAdmin = new Transaction
            {
                Version = 0,
                Nonce = 9303,
                SystemFee = 20_000_000,
                NetworkFee = 20_000_000,
                ValidUntilBlock = 80,
                Attributes = [],
                Signers = [new Signer { Account = founder.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = callRevokeAllSelf,
                Witnesses = [],
            };
            byte[] dtxSess = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                founder.AccountId, 1UL, 0UL, txSessionAdmin.Hash.GetSpan());
            txSessionAdmin.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSessionProofBlob(agent.KeyHash, agent.Sign(dtxSess))),
                VerificationScript = founder.ProxyScript,
            }];
            using (ApplicationEngine sessAdminApp = ApplicationEngine.Create(TriggerType.Application, txSessionAdmin, snapshot.CloneCache(), MakeBlock(3), settings, 500_000_000))
            {
                sessAdminApp.LoadScript(callRevokeAllSelf);
                Assert.AreEqual(VMState.FAULT, sessAdminApp.Execute());
            }

            // 2c. Master 0x00 with WitnessScope.None FAULTs, while WitnessScope.CalledByEntry executes revokeAllSessions(authProof=[]) cleanly
            var txMasterNone = new Transaction
            {
                Version = 0,
                Nonce = 9304,
                SystemFee = 20_000_000,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 80,
                Attributes = [],
                Signers = [new Signer { Account = founder.ProxyAddress, Scopes = WitnessScope.None }],
                Script = callRevokeAllSelf,
                Witnesses = [],
            };
            byte[] dtxMasterNone = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                founder.AccountId, 1UL, 0UL, txMasterNone.Hash.GetSpan());
            txMasterNone.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSingleProofBlob(founder.Sign(dtxMasterNone))),
                VerificationScript = founder.ProxyScript,
            }];
            using (ApplicationEngine noneApp = ApplicationEngine.Create(TriggerType.Application, txMasterNone, snapshot.CloneCache(), MakeBlock(3), settings, 500_000_000))
            {
                noneApp.LoadScript(callRevokeAllSelf);
                Assert.AreEqual(VMState.FAULT, noneApp.Execute());
            }

            var txMasterEntry = new Transaction
            {
                Version = 0,
                Nonce = 9305,
                SystemFee = 20_000_000,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 80,
                Attributes = [],
                Signers = [new Signer { Account = founder.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = callRevokeAllSelf,
                Witnesses = [],
            };
            byte[] dtxMasterEntry = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                founder.AccountId, 1UL, 0UL, txMasterEntry.Hash.GetSpan());
            txMasterEntry.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildSingleProofBlob(founder.Sign(dtxMasterEntry))),
                VerificationScript = founder.ProxyScript,
            }];
            using (ApplicationEngine entryApp = ApplicationEngine.Create(TriggerType.Application, txMasterEntry, snapshot, MakeBlock(3), settings, 500_000_000))
            {
                entryApp.LoadScript(callRevokeAllSelf);
                Assert.AreEqual(VMState.HALT, entryApp.Execute(), entryApp.FaultException?.ToString());
                entryApp.SnapshotCache.Commit();
            }
            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "getSessionKey", founder.AccountId.ToArray(), agent.KeyHash).IsNull);

            // 2d. verifyMessage with empty proof returns false; initiateRecovery in ModeSingleKey to CustodyKeyHash FAULTs!
            byte[] msgHash = System.Security.Cryptography.SHA256.HashData("witness-first-test"u8);
            Assert.IsFalse(InvokeReadOnly(snapshot, settings, "verifyMessage",
                founder.AccountId.ToArray(), "app.neo"u8.ToArray(), msgHash, System.Array.Empty<byte>()).GetBoolean());

            byte[] sameRecPayload = SmartAccountProtocol.ComputeInitiateRecoveryPayloadHash(founder.SchemeId, founder.KeyHash, 80);
            byte[] sameRecDigest = SmartAccountProtocol.ComputeGuardianDigest(settings.Network, NativeContract.SmartAccount.Hash,
                founder.AccountId, 1UL, 1UL, SmartAccountProtocol.GuardianActionInitiateRecovery, sameRecPayload);
            using (ApplicationEngine sameRecApp = InvokeNative(snapshot, settings, "initiateRecovery", persistingBlock: MakeBlock(3),
                args: [founder.AccountId.ToArray(), (BigInteger)founder.SchemeId, founder.KeyHash, (BigInteger)80,
                    BuildThresholdProofBlob([g1], [(g1, g1.Sign(sameRecDigest))])]))
            {
                Assert.AreEqual(VMState.FAULT, sameRecApp.State);
            }

            // 3. ModeThreshold 8-of-10 SLH-DSA-SHA2-128s self-sponsored setGuardians(authProof=[]) fits comfortably under 102,400 B!
            try
            {
                CryptoLib.SchemeStatusOverride = sid => sid == SignatureScheme.SlhDsaSha2128s ? SignatureSchemeStatus.Active : null;
                var slhMembers = Enumerable.Range(0, 10)
                    .Select(idx => TestSignerKey.CreateSlhDsa128s((byte)(0x10 + idx)))
                    .ToList();
                var slhFounder = slhMembers[0];
                BootstrapAccountOnChain(snapshot, settings, slhFounder, blockIndex: 2);
                for (int i = 1; i < slhMembers.Count; i++)
                    RegisterKeyOnChain(snapshot, settings, slhMembers[i], blockIndex: 2);

                var sortedSlh = SortKeysAscending(slhMembers);
                byte[][] slhHashes = sortedSlh.Select(k => k.KeyHash).ToArray();
                byte[] propSlhP = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(500, 8, slhHashes);
                byte[] propSlhD = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    slhFounder.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, propSlhP);
                using (ApplicationEngine pSlh = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(3),
                    args: [slhFounder.AccountId.ToArray(), (BigInteger)500, (BigInteger)8, MembersParam(slhHashes), BuildSingleProofBlob(slhFounder.Sign(propSlhD))]))
                {
                    Assert.AreEqual(VMState.HALT, pSlh.State, pSlh.FaultException?.ToString());
                    pSlh.SnapshotCache.Commit();
                }
                uint slhReady = 3 + SmartAccountProtocol.ThresholdDelayBlocks;
                using (ApplicationEngine apSlh = InvokeNative(snapshot, settings, "applyThreshold", persistingBlock: MakeBlock(slhReady),
                    args: [slhFounder.AccountId.ToArray()]))
                {
                    Assert.AreEqual(VMState.HALT, apSlh.State, apSlh.FaultException?.ToString());
                    apSlh.SnapshotCache.Commit();
                }

                byte[] selfGovScript;
                using (var sb = new ScriptBuilder())
                {
                    sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "setGuardians", CallFlags.All,
                        slhFounder.AccountId.ToArray(), (BigInteger)(slhReady + 100), (BigInteger)1, MembersParam([g1.KeyHash]), System.Array.Empty<byte>());
                    selfGovScript = sb.ToArray();
                }
                var tx8of10SelfGov = new Transaction
                {
                    Version = 0,
                    Nonce = 9306,
                    SystemFee = 20_000_000,
                    NetworkFee = 200_000_000,
                    ValidUntilBlock = slhReady + 100,
                    Attributes = [],
                    Signers = [new Signer { Account = slhFounder.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                    Script = selfGovScript,
                    Witnesses = [],
                };
                var selected8 = sortedSlh.Take(8).ToList();
                byte[] dtx8of10 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    slhFounder.AccountId, 2UL, 1UL, tx8of10SelfGov.Hash.GetSpan());
                tx8of10SelfGov.Witnesses = [new Witness
                {
                    InvocationScript = PushMinimal(BuildThresholdProofBlob(sortedSlh, selected8.Select(k => (k, k.Sign(dtx8of10))).ToList())),
                    VerificationScript = slhFounder.ProxyScript,
                }];
                Assert.IsLessThan(Transaction.MaxTransactionSize, tx8of10SelfGov.Size);
                MintGas(snapshot, settings, slhFounder.ProxyAddress, 10_00000000);
                Assert.IsTrue(tx8of10SelfGov.VerifyWitnesses(settings, snapshot, 200_000_000));
                using (ApplicationEngine app8of10 = ApplicationEngine.Create(TriggerType.Application, tx8of10SelfGov, snapshot, MakeBlock(slhReady + 1), settings, 500_000_000))
                {
                    app8of10.LoadScript(selfGovScript);
                    Assert.AreEqual(VMState.HALT, app8of10.Execute(), app8of10.FaultException?.ToString());
                    app8of10.SnapshotCache.Commit();
                }
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = null;
            }
        }

        private static List<TestSignerKey> SortKeysAscending(IEnumerable<TestSignerKey> keys) =>
            keys.OrderBy(k => k.KeyHash, Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))).ToList();

        private static byte[] BuildRawBitmaskProofBlob(ushort mask, IReadOnlyList<byte[]> signatures)
        {
            int len = 3 + signatures.Sum(s => s.Length);
            byte[] blob = new byte[len];
            blob[0] = SmartAccountProtocol.ProofTagThreshold;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(1, 2), mask);
            int offset = 3;
            foreach (byte[] sig in signatures)
            {
                sig.CopyTo(blob, offset);
                offset += sig.Length;
            }
            return blob;
        }

        [TestMethod]
        public void TimelockWindowChecksBothAdditionsAndScalesIndependentParameters()
        {
            Assert.AreEqual((25u, 50u), SmartAccountProtocol.ComputeTimelockWindow(10, 3, 5, 3000));
            Assert.AreEqual((17u, 28u), SmartAccountProtocol.ComputeTimelockWindow(10, 3, 5, 7000));
            Assert.AreEqual((13u, 18u), SmartAccountProtocol.ComputeTimelockWindow(10, 3, 5, 0));
            Assert.AreEqual((13u, 18u), SmartAccountProtocol.ComputeTimelockWindow(10, 3, 5, 30000));
            Assert.AreEqual((uint.MaxValue - 1, uint.MaxValue),
                SmartAccountProtocol.ComputeTimelockWindow(uint.MaxValue - 2, 1, 1, 15000));
            Assert.ThrowsExactly<OverflowException>(() =>
                SmartAccountProtocol.ComputeTimelockWindow(uint.MaxValue - 1, 1, 1, 15000));
            Assert.ThrowsExactly<OverflowException>(() =>
                SmartAccountProtocol.ComputeTimelockWindow(uint.MaxValue, 1, 1, 15000));
        }

        [TestMethod]
        [DataRow(3u, 40320u)]
        [DataRow(4u, 201600u)]
        [DataRow(5u, 201600u)]
        public void TimelockWindowSamplesPolicyAtCreationAcrossEchidna(uint height, uint delay)
        {
            var settings = SaSettings with
            {
                MillisecondsPerBlock = 15000,
                Hardforks = SaSettings.Hardforks.SetItem(Hardfork.HF_Echidna, 4)
            };
            DataCache snapshot = CreateSnapshot(settings);
            var policyKey = StorageKey.Create(NativeContract.Policy.Id, 21);
            snapshot.GetAndChange(policyKey, () => new StorageItem(3000))!.Set(3000);
            var owner = TestSignerKey.CreateMlDsa65(0x91);
            BootstrapAccount(snapshot, settings, owner);
            byte[][] roster = [owner.KeyHash];
            byte[] payload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(100, 1, roster);
            byte[] digest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, payload);
            using (var engine = InvokeNative(snapshot, settings, "proposeThreshold", persistingBlock: MakeBlock(height),
                args: [owner.AccountId.ToArray(), (BigInteger)100, (BigInteger)1, MembersParam(roster),
                    BuildSingleProofBlob(owner.Sign(digest))]))
            {
                Assert.AreEqual(VMState.HALT, engine.State, engine.FaultException?.ToString());
                engine.SnapshotCache.Commit();
            }
            snapshot.GetAndChange(policyKey)!.Set(6000);
            var account = (Array)InvokeReadOnly(snapshot, settings, "getAccount", owner.AccountId.ToArray());
            var pending = (Array)account[8];
            Assert.AreEqual((BigInteger)(height + delay), pending[1].GetInteger());
            Assert.AreEqual((BigInteger)(height + 2 * delay), pending[2].GetInteger());
        }

        [TestMethod]
        public void Policy3SecondBlockTimeScalesTimelocksTo201600AndGetRecoveryTracksGuardianGen0To3()
        {
            ProtocolSettings settings3s = SaSettings with
            {
                MillisecondsPerBlock = 3000,
                Hardforks = SaSettings.Hardforks.SetItem(Hardfork.HF_Echidna, 0)
            };
            DataCache snapshot = CreateSnapshot(settings3s);
            snapshot.GetAndChange(StorageKey.Create(NativeContract.Policy.Id, 21), () => new StorageItem(3000))!.Set(3000);
            Assert.AreEqual(3000u, NativeContract.Policy.GetMillisecondsPerBlock(snapshot));

            var owner = TestSignerKey.CreateMlDsa65(0x91);
            var g1 = TestSignerKey.CreateMlDsa65(0x92);
            var g2 = TestSignerKey.CreateMlDsa65(0x93);
            var recoveredKey = TestSignerKey.CreateMlDsa65(0x94);

            BootstrapAccount(snapshot, settings3s, owner, blockIndex: 1);
            Array rec0 = (Array)InvokeReadOnly(snapshot, settings3s, "getRecovery", owner.AccountId.ToArray());
            Assert.AreEqual(BigInteger.Zero, rec0[0].GetInteger());
            Assert.AreEqual(BigInteger.Zero, rec0[1].GetInteger());

            foreach (var k in new[] { g1, g2, recoveredKey })
            {
                using ApplicationEngine reg = InvokeNative(snapshot, settings3s, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)k.SchemeId, k.PublicKey]);
                Assert.AreEqual(VMState.HALT, reg.State, reg.FaultException?.ToString());
                reg.SnapshotCache.Commit();
            }

            // On 3-second blocks, both ProposeThreshold delay and window scale 40,320 -> 201,600 blocks (7 days each).
            var roster = SortKeysAscending([owner, g1]);
            byte[][] rosterHashes = roster.Select(k => k.KeyHash).ToArray();
            byte[] propPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(100, 2, rosterHashes);
            byte[] propDigest = SmartAccountProtocol.ComputeAdminDigest(settings3s.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, propPayload);
            using (ApplicationEngine p = InvokeNative(snapshot, settings3s, "proposeThreshold", persistingBlock: MakeBlock(3),
                args: [owner.AccountId.ToArray(), (BigInteger)100, (BigInteger)2, MembersParam(rosterHashes),
                    BuildSingleProofBlob(owner.Sign(propDigest))]))
            {
                Assert.AreEqual(VMState.HALT, p.State, p.FaultException?.ToString());
                p.SnapshotCache.Commit();
            }
            Array acct = (Array)InvokeReadOnly(snapshot, settings3s, "getAccount", owner.AccountId.ToArray());
            Array pendingThresh = (Array)acct[8];
            Assert.AreEqual((BigInteger)(3u + 201600u), pendingThresh[1].GetInteger());
            Assert.AreEqual((BigInteger)(3u + 403200u), pendingThresh[2].GetInteger());

            // Set guardians -> guardianGen 0 -> 1; initiateRecovery -> ready/end scale 201,600 & guardianGen 1 -> 2.
            var guardians = SortKeysAscending([g1, g2]);
            byte[][] guardianHashes = guardians.Select(k => k.KeyHash).ToArray();
            byte[] set1Payload = SmartAccountProtocol.ComputeSetGuardiansPayloadHash(100, 0UL, 1, guardianHashes);
            byte[] set1Digest = SmartAccountProtocol.ComputeAdminDigest(settings3s.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionSetGuardians, set1Payload);
            using (ApplicationEngine sg1 = InvokeNative(snapshot, settings3s, "setGuardians", persistingBlock: MakeBlock(4),
                args: [owner.AccountId.ToArray(), (BigInteger)100, (BigInteger)1, MembersParam(guardianHashes),
                    BuildSingleProofBlob(owner.Sign(set1Digest))]))
            {
                Assert.AreEqual(VMState.HALT, sg1.State, sg1.FaultException?.ToString());
                sg1.SnapshotCache.Commit();
            }
            Array rec1 = (Array)InvokeReadOnly(snapshot, settings3s, "getRecovery", owner.AccountId.ToArray());
            Assert.AreEqual((BigInteger)1, rec1[1].GetInteger());

            byte[] initPayload = SmartAccountProtocol.ComputeInitiateRecoveryPayloadHash(recoveredKey.SchemeId, recoveredKey.KeyHash, 100);
            byte[] initDigest = SmartAccountProtocol.ComputeGuardianDigest(settings3s.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 1UL, 1UL, SmartAccountProtocol.GuardianActionInitiateRecovery, initPayload);
            using (ApplicationEngine init = InvokeNative(snapshot, settings3s, "initiateRecovery", persistingBlock: MakeBlock(5),
                args: [owner.AccountId.ToArray(), (BigInteger)recoveredKey.SchemeId, recoveredKey.KeyHash, (BigInteger)100,
                    BuildThresholdProofBlob(guardians, [(g1, g1.Sign(initDigest))])]))
            {
                Assert.AreEqual(VMState.HALT, init.State, init.FaultException?.ToString());
                init.SnapshotCache.Commit();
            }
            Array rec2 = (Array)InvokeReadOnly(snapshot, settings3s, "getRecovery", owner.AccountId.ToArray());
            Assert.AreEqual((BigInteger)2, rec2[1].GetInteger());
            Array pendingRec = (Array)rec2[3];
            Assert.AreEqual((BigInteger)(5u + 201600u), pendingRec[3].GetInteger());
            Assert.AreEqual((BigInteger)(5u + 403200u), pendingRec[4].GetInteger());
            Assert.AreEqual((BigInteger)2, pendingRec[6].GetInteger());

            // Clear guardians -> getRecovery stays non-null [0, 3, [], Null], enabling client recovery of guardianGen=3.
            byte[] clrPayload = SmartAccountProtocol.ComputeSetGuardiansPayloadHash(100, 2UL, 0, []);
            byte[] clrDigest = SmartAccountProtocol.ComputeAdminDigest(settings3s.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionSetGuardians, clrPayload);
            using (ApplicationEngine clr = InvokeNative(snapshot, settings3s, "setGuardians", persistingBlock: MakeBlock(6),
                args: [owner.AccountId.ToArray(), (BigInteger)100, (BigInteger)0, MembersParam([]),
                    BuildSingleProofBlob(owner.Sign(clrDigest))]))
            {
                Assert.AreEqual(VMState.HALT, clr.State, clr.FaultException?.ToString());
                clr.SnapshotCache.Commit();
            }
            Array rec3 = (Array)InvokeReadOnly(snapshot, settings3s, "getRecovery", owner.AccountId.ToArray());
            Assert.AreEqual(BigInteger.Zero, rec3[0].GetInteger());
            Assert.AreEqual((BigInteger)3, rec3[1].GetInteger());
            Assert.AreEqual(0, ((Array)rec3[2]).Count);
            Assert.IsTrue(rec3[3].IsNull);
        }
    }
}
