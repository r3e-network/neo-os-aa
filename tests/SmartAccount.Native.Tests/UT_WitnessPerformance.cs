// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using System;
using System.Diagnostics;
using System.Linq;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native
{
    public partial class UT_AccountWitness
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public void WitnessPerformanceRegistryReadDoesNotCopyPqPayload()
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            var pq = TestSignerKey.CreateMlDsa65(0x61);
            var ec = TestSignerKey.CreateEcdsa(0x62);
            Assert.IsFalse(SmartAccount.TryResolveRegisteredKey(snapshot, pq.KeyHash, out _, out var absent));
            ReadOnlyMemory<byte> missing = absent;
            Assert.IsTrue(missing.IsEmpty);

            long Measure(TestSignerKey key)
            {
                RegisterKeyOnChain(snapshot, settings, key);
                Assert.IsTrue(SmartAccount.TryResolveRegisteredKey(snapshot, key.KeyHash, out var scheme, out var bytes));
                Assert.AreEqual(key.SchemeId, scheme.Id);
                ReadOnlyMemory<byte> view = bytes;
                Assert.IsTrue(view.Span.SequenceEqual(key.PublicKey));
                const int iterations = 256;
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < iterations; i++)
                    if (!SmartAccount.TryResolveRegisteredKey(snapshot, key.KeyHash, out _, out _))
                        Assert.Fail("Registered key disappeared during the benchmark.");
                return (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
            }

            long ecBytes = Measure(ec);
            long pqBytes = Measure(pq);
            TestContext.WriteLine($"Registry read B/op: P-256={ecBytes}, ML-DSA-65={pqBytes}");
            Assert.IsLessThan(128L, Math.Abs(pqBytes - ecBytes), "Allocation must not scale with public-key size.");
        }

        [TestMethod]
        public void WitnessPerformanceSessionParserBorrowsProofSlices()
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x65);
            RegisterKeyOnChain(snapshot, settings, key);
            byte[] signature = key.Sign(new byte[CryptoLib.KeyHashSize]);
            byte[] proof = BuildSessionProofBlob(key.KeyHash, signature);
            Assert.IsTrue(SmartAccountProtocol.TryParseSessionProof(snapshot, proof,
                settings, 1,
                out var borrowedHash, out var entry));
            Assert.AreEqual(key.SchemeId, entry.SchemeId);
            Assert.AreEqual(CryptoLib.VerificationCpuUnits(entry.SchemeId), entry.CpuUnits);
            Assert.IsTrue(entry.PublicKey.Span.SequenceEqual(key.PublicKey));
            Assert.IsTrue(borrowedHash.Span.SequenceEqual(key.KeyHash));
            Assert.AreEqual<ReadOnlyMemory<byte>>(proof.AsMemory(1, CryptoLib.KeyHashSize), borrowedHash);
            Assert.AreEqual<ReadOnlyMemory<byte>>(proof.AsMemory(1 + CryptoLib.KeyHashSize), entry.Signature);
            Assert.IsFalse(SmartAccountProtocol.TryParseSessionProof(snapshot, proof.AsMemory(0, proof.Length - 1),
                settings, 1, out _, out _));
        }

        private static long BytesPerParse(Action parse)
        {
            const int iterations = 256;
            for (int i = 0; i < 16; i++) parse();
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < iterations; i++) parse();
            return (GC.GetAllocatedBytesForCurrentThread() - start) / iterations;
        }

        [TestMethod]
        public void WitnessPerformanceThresholdBuffersAndSelectedSignerCosts()
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            var keys = Enumerable.Range(1, 10).Select(i => i % 2 == 0
                ? TestSignerKey.CreateEcdsa((byte)i) : TestSignerKey.CreateMlDsa65((byte)i)).ToList();
            var (founder, roster) = SetupThresholdAccount(snapshot, settings, 2, keys);
            var first = roster[0];
            var last = roster.Last(k => k.SchemeId != first.SchemeId);
            byte[] digest = new byte[CryptoLib.KeyHashSize];
            var signatures = new[] { (last, last.Sign(digest)), (first, first.Sign(digest)) };
            var genesis = BuildThresholdBootstrapProofBlob(2, roster, signatures);
            var threshold = BuildThresholdProofBlob(roster, signatures);
            long cpu = CryptoLib.VerificationCpuUnits(first.SchemeId) + CryptoLib.VerificationCpuUnits(last.SchemeId);
            var delayed = settings with { Hardforks = settings.Hardforks.SetItem(Hardfork.HF_PostQuantum, 1) };
            // A structural check has no inclusion height. Height zero is a real pre-fork block here.
            Assert.IsTrue(SmartAccountProtocol.TryParseBootstrapThresholdProof(genesis, delayed, null, out _, out _, out _, out _));
            Assert.IsFalse(SmartAccountProtocol.TryParseBootstrapThresholdProof(genesis, delayed, 0, out _, out _, out _, out _));
            Assert.IsTrue(SmartAccountProtocol.TryParseBootstrapThresholdProof(genesis, delayed, 1,
                out var m, out var hashes, out var members, out var actualCpu));
            Assert.AreEqual((byte)2, m);
            Assert.AreEqual(cpu, actualCpu);
            Assert.HasCount(10, members);
            for (int i = 0; i < members.Length; i++)
            {
                var member = members[i];
                Assert.AreSequenceEqual(roster[i].KeyHash, hashes[i]);
                Assert.IsTrue(member.PublicKey.Span.SequenceEqual(roster[i].PublicKey));
                Assert.AreEqual(roster[i] == first || roster[i] == last, member.IsSigner);
                if (member.IsSigner)
                    Assert.IsTrue(member.Signature.Span.SequenceEqual(roster[i] == first ? signatures[1].Item2 : signatures[0].Item2));
                else
                    Assert.IsTrue(member.Signature.IsEmpty);
            }

            var tx = new Transaction
            {
                Attributes = [],
                Signers = [new Signer { Account = founder.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Witnesses = [new Witness { InvocationScript = PushMinimal(threshold), VerificationScript = founder.ProxyScript }],
                Script = new byte[] { (byte)OpCode.PUSH1 },
            };
            long Quote(ReadOnlyMemory<byte> proof) => Neo.SmartContract.Helper.EstimateProxyWitnessMinimumFee(
                snapshot, settings, 0, 1, tx, founder.AccountId, proof);
            Assert.AreEqual(0L, BytesPerParse(() =>
            {
                if (Quote(ReadOnlyMemory<byte>.Empty) != -1) Assert.Fail("Empty proofs cannot be priced.");
            }), "Rejecting an empty proof should not allocate a captured status callback.");
            long expected = SmartAccountProtocol.ComputeProxyWitnessFee(settings, snapshot, 0, threshold.Length, cpu);
            Assert.AreEqual(expected, Quote(threshold));
            long mixedFee = Neo.Wallets.Helper.CalculateNetworkFee(tx, snapshot, settings);
            Transaction Template(byte[] invocation) => new()
            {
                Attributes = [], Signers = tx.Signers, Script = tx.Script,
                Witnesses = [new Witness { InvocationScript = invocation, VerificationScript = founder.ProxyScript }],
            };
            var largest = roster.Where(k => k.SchemeId == SignatureScheme.MlDsa65).Take(2)
                .Select(k => (k, k.Sign(digest))).ToList();
            var largestTx = Template(PushMinimal(BuildThresholdProofBlob(roster, largest)));
            var unsigned = Template([]);
            long unsignedFee = Neo.Wallets.Helper.CalculateNetworkFee(unsigned, snapshot, settings);
            Assert.AreEqual(Neo.Wallets.Helper.CalculateNetworkFee(largestTx, snapshot, settings), unsignedFee);
            Assert.IsGreaterThan(mixedFee, unsignedFee);
            Assert.AreEqual(-1L, Quote(threshold.AsMemory(0, threshold.Length - 1)));
            Assert.IsFalse(SmartAccountProtocol.TryParseBootstrapThresholdProof(
                genesis.AsMemory(0, genesis.Length - 1), settings, 1, out _, out _, out _, out _));

            long creation = BytesPerParse(() =>
            {
                if (!SmartAccountProtocol.TryParseBootstrapThresholdProof(genesis, settings, 1, out _, out _, out _, out long sum)
                    || sum != cpu) Assert.Fail("Genesis parsing changed across iterations.");
            });
            long estimate = BytesPerParse(() =>
            {
                if (Quote(threshold) != expected) Assert.Fail("Fee changed across iterations.");
            });
            long wallet = BytesPerParse(() =>
            {
                if (Neo.Wallets.Helper.CalculateNetworkFee(unsigned, snapshot, settings) != unsignedFee)
                    Assert.Fail("Unsigned fee changed across iterations.");
            });
            TestContext.WriteLine($"Threshold B/op: genesis={creation}, fee={estimate}, unsigned={wallet}");
            Assert.IsLessThan(1500L, creation, "Do not allocate staging arrays per genesis roster.");
            Assert.IsLessThan(1500L, estimate, "Fee-only parsing should not allocate a signer array or a per-call status delegate.");
            Assert.IsLessThan(3440L, wallet, "Unsigned sizing should reuse bounded scratch space.");
        }

        [TestMethod]
        public void WitnessPerformanceThresholdBoundsAreIndependentAndKeepRosterOrder()
        {
            int[] sizes = [64, 3309, 128];
            long[] cpus = [500, 100, 200];
            Assert.IsTrue(SmartAccountProtocol.TryGetThresholdCost(2, sizes, cpus, out int length, out long cpu));
            Assert.AreEqual(3 + 3309 + 128, length);
            Assert.AreEqual(700L, cpu);
            Assert.AreSequenceEqual(new[] { 64, 3309, 128 }, sizes);
            Assert.AreSequenceEqual(new[] { 500L, 100L, 200L }, cpus);
            Assert.IsFalse(SmartAccountProtocol.TryGetThresholdCost(0, sizes, cpus, out _, out _));
            Assert.IsFalse(SmartAccountProtocol.TryGetThresholdCost(4, sizes, cpus, out _, out _));
            Assert.IsFalse(SmartAccountProtocol.TryGetThresholdCost(2, sizes, cpus[..2], out _, out _));
            Assert.IsFalse(SmartAccountProtocol.TryGetThresholdCost(1, new int[11], new long[11], out _, out _));
            foreach (int size in new[] { 1, 255, 256, 65535, 65536 })
            {
                byte[] pushed = PushMinimal(new byte[size]);
                Assert.AreEqual(pushed.Length, SmartAccountProtocol.DataPushSize(size));
                Assert.IsTrue(SmartAccountProtocol.TryReadSingleDataPush(pushed, size, out var data));
                Assert.HasCount(size, data.ToArray());
            }
        }

        [TestMethod]
        [DataRow(1, 3428, 13_258_922L)]
        [DataRow(2, 3494, 14_307_962L)]
        [DataRow(10, 33211, 113_820_802L)]
        public void WitnessPerformanceSignedBatch(int signers, int expectedBytes, long expectedFee)
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            var founder = TestSignerKey.CreateMlDsa65(0x41);
            var roster = Enumerable.Range(0, signers).Select(i => i == 0 ? founder
                : signers == 2 ? TestSignerKey.CreateEcdsa(0x42)
                : TestSignerKey.CreateMlDsa65((byte)(0x41 + i))).ToList();
            if (signers > 1)
                (_, roster) = SetupThresholdAccount(snapshot, settings, (byte)signers, roster);
            else
                BootstrapAccountOnChain(snapshot, settings, founder);

            Transaction Sign(uint nonce)
            {
                var tx = new Transaction
                {
                    Nonce = nonce,
                    NetworkFee = Neo.SmartContract.Helper.MaxVerificationGas,
                    ValidUntilBlock = 100,
                    Attributes = [],
                    Signers = [new Signer { Account = founder.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                    Script = new byte[] { (byte)OpCode.PUSH1 },
                    Witnesses = [],
                };
                byte[] digest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    founder.AccountId, signers == 1 ? 1UL : 2UL, signers == 1 ? 0UL : 1UL, tx.Hash.GetSpan());
                byte[] proof = signers == 1 ? BuildSingleProofBlob(founder.Sign(digest))
                    : BuildThresholdProofBlob(roster, roster.Select(k => (k, k.Sign(digest))).ToList());
                tx.Witnesses = [new Witness { InvocationScript = PushMinimal(proof), VerificationScript = founder.ProxyScript }];
                return tx;
            }

            const int batch = 8, samples = 9;
            Transaction[] transactions = Enumerable.Range(1, batch).Select(i => Sign((uint)i)).ToArray();
            long fee = Neo.Wallets.Helper.CalculateNetworkFee(transactions[0], snapshot, settings);
            Assert.AreEqual(expectedBytes, transactions[0].Size);
            Assert.AreEqual(expectedFee, fee);
            Assert.IsLessThanOrEqualTo(transactions[0].NetworkFee, fee);
            void VerifyBatch()
            {
                foreach (var tx in transactions)
                    if (!tx.VerifyWitnesses(settings, snapshot, tx.NetworkFee))
                        Assert.Fail($"Witness verification failed for nonce {tx.Nonce}.");
            }
            VerifyBatch();
            double[] times = new double[samples];
            long[] allocations = new long[samples];
            for (int i = 0; i < samples; i++)
            {
                long startBytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                VerifyBatch();
                times[i] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / batch;
                allocations[i] = (GC.GetAllocatedBytesForCurrentThread() - startBytes) / batch;
            }
            Array.Sort(times);
            Array.Sort(allocations);
            TestContext.WriteLine($"Witness signers={signers} txBytes={transactions[0].Size} " +
                $"networkFee={fee} datoshi medianUs={times[samples / 2]:F1} medianBytes={allocations[samples / 2]}");
        }
    }
}
