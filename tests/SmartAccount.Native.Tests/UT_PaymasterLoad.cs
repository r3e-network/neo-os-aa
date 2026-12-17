// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Ledger;
using Neo.Network.P2P.Payloads;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.UnitTests.Extensions;
using Neo.VM;
using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

public partial class UT_PaymasterCandidate
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    [DataRow(0)]
    [DataRow(50)]
    [DataRow(100)]
    public async Task PaymasterBlockLoad(int sponsoredPercent)
    {
        using Chain chain = new();
        int size = Environment.GetEnvironmentVariable("SA_PAYMASTER_LOAD") == "full"
            ? checked((int)TestProtocolSettings.SoleNode.MaxTransactionsPerBlock)
            : 2 * MemoryPool.MaxPooledPqTransactionsPerSigner;
        await chain.MeasureBlock(size, size * sponsoredPercent / 100, TestContext);
    }

    private sealed partial class Chain
    {
        // DBFTPlugin.json from the pinned Neo Express build.
        private const int BlockBytes = 2 * 1024 * 1024;
        private const long BlockSystemFee = 20 * Gas;
        private const int Quota = MemoryPool.MaxPooledPqTransactionsPerSigner;

        private Transaction PlanFor(TestSignerKey payer, ContractState target)
        {
            byte[] terms = new byte[66];
            terms[0] = 3;
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(1), 3);
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(5), 20);
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(9), Fee);
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(17), Quota * Fee);
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(25), Quota);
            target.Hash.GetSpan().CopyTo(terms.AsSpan(29));
            BinaryPrimitives.WriteInt32LittleEndian(terms.AsSpan(49), target.Id);
            BinaryPrimitives.WriteUInt16LittleEndian(terms.AsSpan(53), target.UpdateCounter);
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(55), Quota);
            "\u0005claim\0"u8.CopyTo(terms.AsSpan(59));
            using ScriptBuilder script = new();
            script.EmitDynamicCall(NativeContract.SmartAccount.Hash, "setFeePlan", payer.AccountId, Array.Empty<byte>(), terms);
            var tx = Tx(script.ToArray(), Direct(payer.ProxyAddress));
            tx.Witnesses = [PaymentWitness(payer, system.Settings, tx)];
            return tx;
        }

        private Transaction Claim(UInt160 target, TestSignerKey payer, byte[] plan, long systemFee)
        {
            using ScriptBuilder script = new();
            if (payer != null) script.EmitPush(plan).Emit(OpCode.DROP);
            script.EmitDynamicCall(target, "claim", CallFlags.States | CallFlags.AllowNotify, Source).Emit(OpCode.ASSERT);
            var tx = payer is null ? Tx(script.ToArray(), Direct(Source))
                : Tx(script.ToArray(), new Signer { Account = payer.ProxyAddress, Scopes = WitnessScope.None }, Direct(Source));
            tx.SystemFee = systemFee;
            var signature = Sign(tx, source, sourceScript);
            tx.Witnesses = payer is null ? [signature]
                : [new Witness { VerificationScript = payer.ProxyScript, InvocationScript = PushMinimal([5]) }, signature];
            return tx;
        }

        internal async Task MeasureBlock(int size, int sponsored, TestContext log)
        {
            long systemFee = BlockSystemFee / system.Settings.MaxTransactionsPerBlock;
            long price = systemFee + Gas;
            var payers = Enumerable.Range(1, size / Quota).Select(i => TestSignerKey.CreateEcdsa(checked((byte)i))).ToArray();
            using ScriptBuilder body = new();
            body.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness).Emit(OpCode.RET);
            var target = TestUtils.GetContract(body.ToArray(),
                TestUtils.CreateManifest("claim", ContractParameterType.Boolean, [ContractParameterType.Hash160]));
            await Include();
            using (var setup = system.GetSnapshotCache())
            {
                setup.AddContract(target.Hash, target);
                MintGas(setup, system.Settings, Source, size * price);
                foreach (var payer in payers)
                {
                    BootstrapAccountOnChain(setup, system.Settings, payer, 2);
                    MintGas(setup, system.Settings, payer.ProxyAddress, Funding);
                }
                setup.Commit();
            }
            foreach (var group in payers.Select(p => PlanFor(p, target)).Chunk((int)(BlockSystemFee / (Fee - Gas))))
                await Include(group);
            var plans = payers.Select(p => SmartAccount.ReadFeePlan(Parent, p.AccountId, tip.Index + 1).Id).ToArray();
            var batch = Enumerable.Range(0, size).Select(i => i < sponsored
                ? Claim(target.Hash, payers[i / Quota], plans[i / Quota], systemFee)
                : Claim(target.Hash, null, null, systemFee)).ToArray();
            var block = SignedBlock(batch);
            Assert.IsTrue(ValidHeaderAndLimits(block));
            Assert.IsLessThanOrEqualTo(BlockBytes, block.Size);
            Assert.IsLessThanOrEqualTo(BlockSystemFee, batch.Sum(tx => tx.SystemFee));
            Assert.AreEqual(sponsored, batch.Count(PaymasterCandidate.NeedsTrial));

            // Keep the pool under a single caller so the actor's idle pump cannot race the observations.
            var pool = new MemoryPool(system);
            var parent = Parent;
            var watch = Stopwatch.StartNew();
            foreach (var tx in batch)
            {
                Assert.AreEqual(VerifyResult.Succeed, tx.VerifyStateIndependent(system.Settings));
                Assert.AreEqual(VerifyResult.Succeed, pool.TryAdd(tx, parent));
            }
            double admission = watch.Elapsed.TotalMilliseconds;
            Assert.AreEqual(size, pool.VerifiedCount);
            await Include();
            parent = Parent;
            watch.Restart();
            pool.UpdatePoolForBlockPersisted(tip, parent);
            double firstPass = watch.Elapsed.TotalMilliseconds;
            int pending = pool.UnVerifiedCount;
            while (pool.UnVerifiedCount > 0)
            {
                int previous = pool.UnVerifiedCount;
                pool.ReVerifyTopUnverifiedTransactionsIfNeeded(10, parent);
                Assert.IsLessThan(previous, pool.UnVerifiedCount);
            }
            double totalRecheck = watch.Elapsed.TotalMilliseconds;
            Assert.AreEqual(size, pool.VerifiedCount);
            watch.Restart();
            Assert.IsTrue(Propose(batch));
            double proposal = watch.Elapsed.TotalMilliseconds;
            if (sponsored == size)
            {
                Transaction[] late = [.. batch[..^1], Claim(target.Hash, payers[^1], plans[^1], 1)];
                Assert.AreEqual(VerifyResult.Succeed, Verify(late[^1]));
                watch.Restart();
                Assert.IsFalse(Propose(late));
                log.WriteLine($"Final action underfunded, rejectionMs={watch.Elapsed.TotalMilliseconds:F2}");
            }
            CheckSettlement(0, 0);
            watch.Restart();
            await Include(batch);
            double relay = watch.Elapsed.TotalMilliseconds;
            CheckSettlement(sponsored, size - sponsored);
            log.WriteLine($"Load tx={size} sponsored={sponsored} sponsors={sponsored / Quota} bytes={block.Size} " +
                $"admitMs={admission:F2} firstPassMs={firstPass:F2} pending={pending} recheckMs={totalRecheck:F2} " +
                $"proposalMs={proposal:F2} relayMs={relay:F2}");

            void CheckSettlement(int paid, int selfPaid)
            {
                Assert.AreEqual((BigInteger)((size - selfPaid) * price), Balance(Source));
                for (int i = 0; i < payers.Length; i++)
                {
                    int uses = i * Quota < paid ? Quota : 0;
                    var payer = payers[i];
                    var plan = SmartAccount.ReadFeePlan(Parent, payer.AccountId, tip.Index);
                    Assert.AreEqual((BigInteger)(Funding - Fee - uses * price), Balance(payer.ProxyAddress));
                    Assert.AreEqual(Quota * Fee - uses * price, plan.RemainingFee);
                    Assert.AreEqual((uint)(Quota - uses), plan.RemainingCount);
                    Assert.AreEqual(uses > 0, SmartAccount.IsFeePlanUsed(Parent, payer.AccountId, plans[i], Source));
                }
            }
        }
    }
}
