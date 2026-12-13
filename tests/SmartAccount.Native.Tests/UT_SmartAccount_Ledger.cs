// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Akka.Actor;
using Akka.TestKit;
using Akka.TestKit.MsTest;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Cryptography;
using Neo.Extensions;
using Neo.Ledger;
using Neo.Network.P2P;
using Neo.Network.P2P.Payloads;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using Neo.Wallets;
using System;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.Ledger
{
    [TestClass]
    public class UT_SmartAccount_Ledger : TestKit
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
        private const long Funding = 50_00000000L;
        private const long Payment = 1_00000000L;
        private static readonly KeyPair Validator = new(SHA256.HashData("SA ledger test validator"u8));
        private static readonly byte[] Consensus = Contract.CreateMultiSigRedeemScript(1, [Validator.PublicKey]);
        private static readonly ProtocolSettings Settings = TestProtocolSettings.SoleNode with
        {
            StandbyCommittee = [Validator.PublicKey],
            SeedList = [],
            Hardforks = TestProtocolSettings.SoleNode.Hardforks.SetItem(Hardfork.HF_PostQuantum, 1),
            SmartAccountActivationHeight = 2
        };

        private static Witness Sign(IVerifiable item) => new()
        {
            InvocationScript = PushMinimal(item.Sign(Validator, Settings.Network)),
            VerificationScript = Consensus
        };

        private static Block Next(Block parent, params Transaction[] transactions)
        {
            Header header = new()
            {
                Index = parent.Index + 1,
                PrevHash = parent.Hash,
                Timestamp = parent.Timestamp + 15_000,
                NextConsensus = parent.NextConsensus,
                MerkleRoot = MerkleTree.ComputeRoot(transactions.Select(tx => tx.Hash).ToArray()),
                Witness = Witness.Empty
            };
            header.Witness = Sign(header);
            return new Block { Header = header, Transactions = transactions };
        }

        private static Transaction Call(UInt160 payer, byte[] script) => new()
        {
            Signers = [new Signer { Account = payer, Scopes = WitnessScope.CalledByEntry }],
            Attributes = [],
            Script = script,
            SystemFee = 5_00000000,
            NetworkFee = 1_00000000,
            ValidUntilBlock = 10,
            Witnesses = []
        };

        private static Transaction Open(TestSignerKey key)
        {
            var tx = Call(key.ProxyAddress, SmartAccountProtocol.BuildBootstrapPrefixScript(key.AccountId));
            byte[] digest = SmartAccountProtocol.ComputeTxDigest(Settings.Network,
                NativeContract.SmartAccount.Hash, key.AccountId, 0, 0, tx.Hash.GetSpan());
            tx.Witnesses = [new Witness
            {
                InvocationScript = PushMinimal(BuildBootstrapProofBlob(key.SchemeId, key.PublicKey, key.Sign(digest))),
                VerificationScript = key.ProxyScript
            }];
            return tx;
        }

        private static void Submit(NeoSystem system, TestProbe probe, Block block, VerifyResult expected)
        {
            probe.Send(system.Blockchain, block);
            var result = probe.ExpectMsg<Blockchain.RelayResult>(Timeout, cancellationToken: CancellationToken.None);
            Assert.AreEqual(block.Hash, result.Inventory.Hash);
            Assert.AreEqual(expected, result.Result);
        }

        private static Block Fund(NeoSystem system, TestProbe probe, TestSignerKey key)
        {
            UInt160 funder = Consensus.ToScriptHash();
            using ScriptBuilder script = new();
            script.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", funder, key.ProxyAddress, Funding, null);
            var tx = Call(funder, script.ToArray());
            tx.Witnesses = [Sign(tx)];
            var first = Next(system.GenesisBlock, tx);
            Submit(system, probe, first, VerifyResult.Succeed);
            Assert.AreEqual(Funding, NativeContract.GAS.BalanceOf(system.StoreView, key.ProxyAddress));
            return first;
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void DeploymentBlockCannotUseUncommittedService(bool import)
        {
            using TestBlockchain.TestNeoSystem system = new(Settings);
            var probe = CreateTestProbe();
            var key = TestSignerKey.CreateMlDsa65(0x63);
            var first = Fund(system, probe, key);
            var early = Next(first, Open(key));
            Assert.IsTrue(early.VerifyPayloadCeilings(Settings));
            Assert.IsFalse(early.VerifyTransactionsAgainstParent(Settings, system.StoreView));
            if (import)
            {
                probe.Send(system.Blockchain, new Blockchain.Import([early], Verify: false));
                probe.ExpectMsg<Status.Failure>(Timeout, cancellationToken: CancellationToken.None);
            }
            else
            {
                Assert.IsTrue(system.HeaderCache.Add(early.Header));
                Submit(system, probe, early, VerifyResult.Invalid);
            }
            Assert.AreEqual(first.Index, NativeContract.Ledger.CurrentIndex(system.StoreView));
            Assert.AreEqual(first.Hash, NativeContract.Ledger.CurrentHash(system.StoreView));
            Assert.IsFalse(SmartAccount.TryResolveRegisteredKey(system.StoreView, key.KeyHash, out _, out _));
            Assert.AreEqual(Funding, NativeContract.GAS.BalanceOf(system.StoreView, key.ProxyAddress));
        }

        [TestMethod]
        public void CachedOpeningWaitsForDeploymentAndPaymentReadsCommittedKey()
        {
            using TestBlockchain.TestNeoSystem system = new(Settings);
            var probe = CreateTestProbe();
            var key = TestSignerKey.CreateMlDsa65(0x65);
            var first = Fund(system, probe, key);
            var deployment = Next(first);
            var opening = Next(deployment, Open(key));
            Assert.IsTrue(system.HeaderCache.Add(deployment.Header));
            Assert.IsTrue(system.HeaderCache.Add(opening.Header));
            Submit(system, probe, opening, VerifyResult.UnableToVerify);
            Assert.AreEqual(first.Hash, NativeContract.Ledger.CurrentHash(system.StoreView));
            Submit(system, probe, deployment, VerifyResult.Succeed);
            AwaitAssert(() => Assert.AreEqual(opening.Hash, NativeContract.Ledger.CurrentHash(system.StoreView)),
                Timeout, cancellationToken: CancellationToken.None);
            Assert.IsTrue(SmartAccount.TryResolveRegisteredKey(system.StoreView, key.KeyHash, out var scheme, out var pk));
            Assert.AreEqual(key.SchemeId, scheme.Id);
            Assert.IsTrue(pk.Span.SequenceEqual(key.PublicKey));
            Assert.AreEqual(VMState.HALT, NativeContract.Ledger.GetTransactionState(system.StoreView, opening.Transactions[0].Hash)?.State);

            var recipient = TestSignerKey.CreateEcdsa(0x5a).ProxyAddress;
            var parent = opening;
            foreach (var (op, state) in new[] { (OpCode.RET, VMState.HALT), (OpCode.ABORT, VMState.FAULT) })
            {
                using ScriptBuilder script = new();
                script.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", key.ProxyAddress, recipient, Payment, null);
                script.Emit(OpCode.ASSERT).Emit(op);
                var tx = Call(key.ProxyAddress, script.ToArray());
                tx.Witnesses = [PaymentWitness(key, Settings, tx)];
                parent = Next(parent, tx);
                Submit(system, probe, parent, VerifyResult.Succeed);
                Assert.AreEqual(state, NativeContract.Ledger.GetTransactionState(system.StoreView, tx.Hash)?.State);
                // Only the first transfer commits. The second application rolls its writes back.
                Assert.AreEqual(Payment, NativeContract.GAS.BalanceOf(system.StoreView, recipient));
            }
        }
    }
}
