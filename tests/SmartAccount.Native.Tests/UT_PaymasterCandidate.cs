// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Akka.Actor;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Cryptography;
using Neo.Extensions;
using Neo.Ledger;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using Neo.Wallets;
using System;
using System.Buffers.Binary;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Threading.Tasks;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public partial class UT_PaymasterCandidate
{
    private const long Gas = 100_000_000;
    private const long Fee = 4 * Gas;
    private const long Funding = 100 * Gas;

    private sealed partial class Chain : IDisposable
    {
        private readonly KeyPair validator = new(SHA256.HashData("candidate validator"u8));
        private readonly KeyPair source = new(SHA256.HashData("candidate source"u8));
        private readonly TestBlockchain.TestNeoSystem system;
        private readonly byte[] consensusScript;
        private readonly byte[] sourceScript;
        private Block tip;
        private uint nonce;

        internal TestSignerKey Sponsor { get; } = TestSignerKey.CreateEcdsa(0x6a);
        internal TestSignerKey First { get; } = TestSignerKey.CreateMlDsa65(0x6b);
        internal TestSignerKey Second { get; } = TestSignerKey.CreateMlDsa65(0x6c);
        internal DataCache Parent => system.StoreView;
        internal MemoryPool Pool => system.MemPool;
        internal UInt160 Source => sourceScript.ToScriptHash();
        internal byte[] Plan { get; private set; }
        internal SmartAccount.FeePlan Current => SmartAccount.ReadFeePlan(Parent, Sponsor.AccountId, tip.Index);
        internal BigInteger Balance(UInt160 account) => NativeContract.GAS.BalanceOf(Parent, account);
        internal bool Used(TestSignerKey user) => SmartAccount.IsFeePlanUsed(Parent, Sponsor.AccountId, Plan, user.AccountId);
        internal VMState? State(Transaction tx) => NativeContract.Ledger.GetTransactionState(Parent, tx.Hash)?.State;

        internal Chain(uint? iaraActivation = 1)
        {
            var forks = TestProtocolSettings.SoleNode.Hardforks;
            var settings = TestProtocolSettings.SoleNode with
            {
                StandbyCommittee = [validator.PublicKey], SeedList = [],
                Hardforks = iaraActivation.HasValue ? forks.SetItem(Hardfork.HF_Iara, iaraActivation.Value)
                    : forks.Remove(Hardfork.HF_Iara)
            };
            system = new TestBlockchain.TestNeoSystem(settings);
            consensusScript = Contract.CreateMultiSigRedeemScript(1, [validator.PublicKey]);
            sourceScript = Contract.CreateSignatureRedeemScript(source.PublicKey);
            tip = system.GenesisBlock;
        }

        public void Dispose() => system.Dispose();

        private Transaction Tx(byte[] script, params Signer[] signers) => new()
        {
            Script = script, Signers = signers, Attributes = [], Witnesses = [], Nonce = ++nonce,
            SystemFee = Fee - Gas, NetworkFee = Gas, ValidUntilBlock = 20
        };

        private static Signer Direct(UInt160 account) => new() { Account = account, Scopes = WitnessScope.CalledByEntry };

        private Witness Sign(IVerifiable item, KeyPair key, byte[] script) => new()
        {
            InvocationScript = PushMinimal(item.Sign(key, system.Settings.Network)), VerificationScript = script
        };

        private Witness Open(TestSignerKey key, Transaction tx)
        {
            var digest = SmartAccountProtocol.ComputeTxDigest(system.Settings.Network, NativeContract.SmartAccount.Hash,
                key.AccountId, 0, 0, tx.Hash.GetSpan());
            var proof = BuildBootstrapProofBlob(key.SchemeId, key.PublicKey, key.Sign(digest));
            return new Witness { VerificationScript = key.ProxyScript, InvocationScript = PushMinimal(proof) };
        }

        internal async Task FundAndOpen(bool open = true)
        {
            using ScriptBuilder funding = new();
            var from = consensusScript.ToScriptHash();
            foreach (var (to, amount) in new[] { (Sponsor.ProxyAddress, Funding), (Source, 2 * Gas) })
                funding.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", from, to, amount, null).Emit(OpCode.ASSERT);
            var deposit = Tx(funding.ToArray(), Direct(from));
            deposit.Witnesses = [Sign(deposit, validator, consensusScript)];
            await Include(deposit);
            if (!open) return;

            var self = Tx(SmartAccountProtocol.BuildBootstrapPrefixScript(Sponsor.AccountId), Direct(Sponsor.ProxyAddress));
            self.Witnesses = [Open(Sponsor, self)];
            await Include(self);
        }

        internal async Task Install(long budget = 600 * Gas, uint count = 100)
        {
            await FundAndOpen();
            byte[] terms = new byte[113];
            terms[0] = 1;
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(1), 4);
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(5), 20);
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(9), 6 * Gas);
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(17), budget);
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(25), count);
            NativeContract.GAS.Hash.GetSpan().CopyTo(terms.AsSpan(29));
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(49), Gas);
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(81), 2 * Gas);
            using ScriptBuilder management = new();
            management.EmitDynamicCall(NativeContract.SmartAccount.Hash, "setFeePlan", Sponsor.AccountId, Array.Empty<byte>(), terms);
            var create = Tx(management.ToArray(), Direct(Sponsor.ProxyAddress));
            create.Witnesses = [PaymentWitness(Sponsor, system.Settings, create)];
            await Include(create);
            Plan = Current.Id;
            Assert.AreEqual(budget, Current.RemainingFee);
            Assert.AreEqual(count, Current.RemainingCount);
            Assert.AreEqual((BigInteger)(Funding - 2 * Fee), Balance(Sponsor.ProxyAddress));
        }

        internal Transaction Opening(TestSignerKey user, long amount = 0, long systemFee = Fee - Gas)
        {
            using ScriptBuilder script = new();
            script.EmitDynamicCall(NativeContract.SmartAccount.Hash, "bootstrapAccount", user.AccountId)
                .EmitPush(Plan).Emit(OpCode.DROP);
            Signer payer = new() { Account = Sponsor.ProxyAddress, Scopes = WitnessScope.None };
            if (amount != 0)
                script.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", Source, user.ProxyAddress, amount, null)
                    .Emit(OpCode.ASSERT);
            var tx = amount == 0 ? Tx(script.ToArray(), payer, Direct(user.ProxyAddress))
                : Tx(script.ToArray(), payer, Direct(user.ProxyAddress), Direct(Source));
            tx.SystemFee = systemFee;
            Witness fee = new() { VerificationScript = Sponsor.ProxyScript, InvocationScript = PushMinimal([0x05]) };
            tx.Witnesses = amount == 0 ? [fee, Open(user, tx)] : [fee, Open(user, tx), Sign(tx, source, sourceScript)];
            return tx;
        }

        internal Transaction OrdinaryTransfer(UInt160 recipient, bool abort, bool traditionalPayer = false)
        {
            using ScriptBuilder script = new();
            script.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", Source, recipient, Gas, null)
                .Emit(OpCode.ASSERT);
            if (abort) script.Emit(OpCode.ABORT);
            if (traditionalPayer)
            {
                var ordinary = Tx(script.ToArray(), Direct(consensusScript.ToScriptHash()), Direct(Source));
                ordinary.Witnesses = [Sign(ordinary, validator, consensusScript), Sign(ordinary, source, sourceScript)];
                return ordinary;
            }
            var tx = Tx(script.ToArray(), Direct(Sponsor.ProxyAddress), Direct(Source));
            tx.Witnesses = [PaymentWitness(Sponsor, system.Settings, tx), Sign(tx, source, sourceScript)];
            return tx;
        }

        internal Transaction Revoke()
        {
            using ScriptBuilder script = new();
            script.EmitDynamicCall(NativeContract.SmartAccount.Hash, "revokeFeePlan", Sponsor.AccountId, Plan);
            var tx = Tx(script.ToArray(), Direct(Sponsor.ProxyAddress));
            tx.Witnesses = [PaymentWitness(Sponsor, system.Settings, tx)];
            return tx;
        }

        internal bool Admits(Transaction tx) => ApplicationEngine.CanAdmitSponsorship(system.Settings, Parent, tx);
        internal VerifyResult Verify(Transaction tx) => tx.Verify(system.Settings, Parent, new TransactionVerificationContext(), []);

        private Header Next() => new()
        {
            Index = tip.Index + 1, PrevHash = tip.Hash, Timestamp = tip.Timestamp + 15_000,
            NextConsensus = tip.NextConsensus, MerkleRoot = UInt256.Zero, Witness = Witness.Empty
        };

        internal bool Propose(params Transaction[] transactions)
        {
            var header = Next();
            var hash = header.Hash;
            bool valid = PaymasterCandidate.ValidateProposal(system.Settings, Parent, header, transactions);
            Assert.AreEqual(UInt256.Zero, header.MerkleRoot);
            Assert.AreEqual(hash, header.Hash);
            Assert.AreEqual(tip.Hash, NativeContract.Ledger.CurrentHash(Parent));
            return valid;
        }

        internal Task Include(params Transaction[] transactions) => Relay(transactions, VerifyResult.Succeed);

        internal Block SignedBlock(params Transaction[] transactions)
        {
            var header = Next();
            header.MerkleRoot = MerkleTree.ComputeRoot(transactions.Select(tx => tx.Hash).ToArray());
            header.Witness = Sign(header, validator, consensusScript);
            return new Block { Header = header, Transactions = transactions };
        }

        internal async Task Relay(Transaction[] transactions, VerifyResult expected, Transaction fault = null)
        {
            var block = SignedBlock(transactions);
            var result = await system.Blockchain.Ask<Blockchain.RelayResult>(block, TimeSpan.FromSeconds(10));
            Assert.AreEqual(expected, result.Result, $"Block {block.Index}");
            if (expected != VerifyResult.Succeed)
            {
                Assert.AreEqual(tip.Hash, NativeContract.Ledger.CurrentHash(Parent));
                foreach (var tx in transactions) Assert.IsNull(State(tx));
                return;
            }
            Assert.AreEqual(block.Hash, NativeContract.Ledger.CurrentHash(Parent));
            tip = block;
            foreach (var tx in transactions)
                Assert.AreEqual(tx == fault ? VMState.FAULT : VMState.HALT, State(tx), $"Block {block.Index} transaction {tx.Hash}");
        }

        internal Block At(uint height) => NativeContract.Ledger.GetBlock(Parent, height);
        internal bool ValidHeaderAndLimits(Block block) => block.Verify(system.Settings, Parent);

        internal async Task Import(bool verify, params Block[] blocks)
        {
            // Exercise the wire decoder instead of sharing cached hashes or witnesses with the source.
            var decoded = blocks.Select(block => block.ToArray().AsSerializable<Block>()).ToArray();
            await system.Blockchain.Ask<Blockchain.ImportCompleted>(new Blockchain.Import(decoded, verify),
                TimeSpan.FromSeconds(10));
            tip = At(NativeContract.Ledger.CurrentIndex(Parent));
            Plan = Current?.Id;
        }

        internal (string Key, string Value)[] Rows() => Parent.Find(SeekDirection.Forward)
            .Select(row => (Convert.ToHexString(row.Key.ToArray()), Convert.ToHexString(row.Value.Value.Span))).ToArray();

        internal bool HasPlanApi => NativeContract.ContractManagement.GetContract(Parent, NativeContract.SmartAccount.Hash)
            ?.Manifest.Abi.GetMethod("setFeePlan", 3) is not null;

        internal void AssertUnopened(TestSignerKey key)
        {
            Assert.IsFalse(SmartAccount.AccountExists(Parent, key.AccountId));
            Assert.IsFalse(SmartAccount.TryResolveRegisteredKey(Parent, key.KeyHash, out _, out _));
            Assert.IsFalse(Used(key));
            Assert.AreEqual(BigInteger.Zero, Balance(key.ProxyAddress));
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task ImportRejectsTheEntireConflictThenReplaysTheRebuiltBlockExactlyOnce(bool verify)
    {
        using Chain source = new();
        using Chain replay = new();
        await source.Install();
        await replay.Import(verify, source.At(1), source.At(2), source.At(3));
        var parentRows = source.Rows();
        Assert.AreSequenceEqual(parentRows, replay.Rows());
        var first = source.Opening(source.First, Gas);
        var second = source.Opening(source.Second, 2 * Gas);
        var conflict = source.SignedBlock(first, second);
        Assert.IsTrue(replay.ValidHeaderAndLimits(conflict));
        Assert.AreEqual(VerifyResult.Succeed, replay.Verify(first));
        Assert.AreEqual(VerifyResult.Succeed, replay.Verify(second));
        Assert.IsFalse(source.Propose(first, second));
        var rejected = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() => replay.Import(verify, conflict));
        Assert.AreEqual($"Cannot verify block {conflict.Index}.", rejected.Message);
        Assert.AreSequenceEqual(parentRows, replay.Rows());
        Assert.AreEqual(3u, NativeContract.Ledger.CurrentIndex(replay.Parent));
        Assert.AreEqual(source.At(3).Hash, NativeContract.Ledger.CurrentHash(replay.Parent));
        Assert.IsNull(replay.At(4));
        Assert.IsNull(replay.State(first));
        Assert.IsNull(replay.State(second));
        replay.AssertUnopened(replay.First);
        replay.AssertUnopened(replay.Second);

        await source.Include(first);
        await replay.Import(verify, source.At(4));
        Assert.AreSequenceEqual(source.Rows(), replay.Rows());
        Assert.AreEqual(596 * Gas, replay.Current.RemainingFee);
        Assert.AreEqual(99u, replay.Current.RemainingCount);
        Assert.IsTrue(replay.Used(replay.First));
        Assert.AreEqual((BigInteger)Gas, replay.Balance(replay.First.ProxyAddress));
        replay.AssertUnopened(replay.Second);

        var ordinary = source.OrdinaryTransfer(TestSignerKey.CreateEcdsa(0x5a).ProxyAddress, abort: true);
        var retry = source.Opening(source.Second, Gas);
        await source.Relay([ordinary, retry], VerifyResult.Succeed, ordinary);
        await replay.Import(verify, source.At(4), source.At(5));
        Assert.AreSequenceEqual(source.Rows(), replay.Rows());
        Assert.AreEqual(VMState.FAULT, replay.State(ordinary));
        Assert.AreEqual(VMState.HALT, replay.State(retry));
        Assert.IsNull(replay.State(second));
        Assert.AreEqual(592 * Gas, replay.Current.RemainingFee);
        Assert.AreEqual(98u, replay.Current.RemainingCount);
        Assert.AreEqual(BigInteger.Zero, replay.Balance(replay.Source));
        Assert.AreEqual((BigInteger)(Funding - 5 * Fee), replay.Balance(replay.Sponsor.ProxyAddress));
        await replay.Import(verify, source.At(4), source.At(5));
        Assert.AreSequenceEqual(source.Rows(), replay.Rows());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task HistoricalTransfersReplayAcrossIaraActivation(bool verify)
    {
        using Chain legacy = new(iaraActivation: null);
        using Chain replay = new(iaraActivation: 4);
        await legacy.FundAndOpen(open: false);
        await legacy.Include();
        var recipient = TestSignerKey.CreateEcdsa(0x57).ProxyAddress;
        var initial = legacy.OrdinaryTransfer(recipient, abort: false, traditionalPayer: true);
        await legacy.Include(initial);
        await replay.Import(verify, legacy.At(1), legacy.At(2), legacy.At(3));
        Assert.IsFalse(legacy.HasPlanApi);
        Assert.IsFalse(replay.HasPlanApi);
        Assert.AreSequenceEqual(legacy.Rows(), replay.Rows());
        Assert.AreEqual(VMState.HALT, replay.State(initial));

        var fault = legacy.OrdinaryTransfer(recipient, abort: true, traditionalPayer: true);
        await legacy.Relay([fault], VerifyResult.Succeed, fault);
        await replay.Import(verify, legacy.At(4));
        Assert.IsFalse(legacy.HasPlanApi);
        Assert.IsTrue(replay.HasPlanApi);
        Assert.AreEqual(VMState.FAULT, replay.State(fault));
        Assert.AreEqual((BigInteger)Gas, replay.Balance(recipient));
        Assert.AreEqual(legacy.Balance(legacy.Sponsor.ProxyAddress), replay.Balance(replay.Sponsor.ProxyAddress));

        var later = legacy.OrdinaryTransfer(recipient, abort: false, traditionalPayer: true);
        await legacy.Include(later);
        await replay.Import(verify, legacy.At(5));
        Assert.AreEqual(VMState.HALT, replay.State(later));
        Assert.AreEqual((BigInteger)(2 * Gas), replay.Balance(recipient));
        Assert.AreEqual(legacy.Balance(legacy.Source), replay.Balance(replay.Source));
        Assert.AreEqual(legacy.Balance(legacy.Sponsor.ProxyAddress), replay.Balance(replay.Sponsor.ProxyAddress));
        Assert.AreEqual(legacy.At(5).Hash, NativeContract.Ledger.CurrentHash(replay.Parent));
        Assert.IsNull(replay.Current);
    }

    [TestMethod]
    public async Task SponsoredRequestsShareTheProxyPoolLimitWithoutChangingBlockValidity()
    {
        const int quota = MemoryPool.MaxPooledPqTransactionsPerSigner;
        using Chain chain = new();
        await chain.Install();
        // Every opening has its own key. Only the sponsor is shared across the requests.
        Transaction[] claims = new Transaction[quota + 1];
        for (int i = 0; i < claims.Length; i++)
        {
            claims[i] = chain.Opening(TestSignerKey.CreateMlDsa65(checked((byte)(i + 1))));
            Assert.AreEqual(i < quota ? VerifyResult.Succeed : VerifyResult.PolicyFail,
                chain.Pool.TryAdd(claims[i], chain.Parent), $"Claim {i + 1}");
        }
        Assert.AreEqual(quota, chain.Pool.VerifiedCount);
        Assert.IsTrue(chain.Propose(claims));
        chain.Pool.InvalidateAllTransactions();
        Assert.AreEqual(VerifyResult.Succeed, chain.Pool.TryAdd(claims[quota], chain.Parent));
        Assert.AreEqual(100u, chain.Current.RemainingCount);
        Assert.AreEqual((BigInteger)(Funding - 2 * Fee), chain.Balance(chain.Sponsor.ProxyAddress));
    }

    [TestMethod]
    public async Task PersistedSpendRemovesAStaleMigrationThatStillVerifies()
    {
        using Chain chain = new();
        await chain.Install();
        var stale = chain.Opening(chain.First, 2 * Gas);
        Assert.AreEqual(VerifyResult.Succeed, chain.Pool.TryAdd(stale, chain.Parent));
        await chain.Include(chain.OrdinaryTransfer(chain.Second.ProxyAddress, abort: false));

        Assert.AreEqual((BigInteger)Gas, chain.Balance(chain.Source));
        Assert.AreEqual(VerifyResult.Succeed, chain.Verify(stale));
        Assert.IsFalse(chain.Admits(stale));
        Assert.IsFalse(chain.Pool.ContainsKey(stale.Hash));
        var retry = chain.Opening(chain.First, Gas);
        Assert.AreEqual(VerifyResult.Succeed, chain.Pool.TryAdd(retry, chain.Parent));
        Assert.AreEqual(1, chain.Pool.VerifiedCount);
        Assert.AreEqual(600 * Gas, chain.Current.RemainingFee);
        Assert.AreEqual(100u, chain.Current.RemainingCount);
        Assert.AreEqual((BigInteger)(Funding - 3 * Fee), chain.Balance(chain.Sponsor.ProxyAddress));
        chain.AssertUnopened(chain.First);
    }

    [TestMethod]
    public async Task SharedSourceConflictDiscardsEveryTrialThenRebuildChargesOnce()
    {
        using Chain chain = new();
        await chain.Install();
        var a = chain.Opening(chain.First, Gas);
        var b = chain.Opening(chain.Second, 2 * Gas);
        Assert.IsTrue(chain.Admits(a));
        Assert.IsTrue(chain.Admits(b));
        Assert.IsTrue(chain.Propose(a));
        Assert.IsTrue(chain.Propose(b));
        Assert.IsFalse(chain.Propose(a, b));
        Assert.IsFalse(chain.Propose(b, a));
        await chain.Relay([a, b], VerifyResult.Invalid);
        Assert.IsTrue(chain.Propose(a));
        Assert.AreEqual((BigInteger)(Funding - 2 * Fee), chain.Balance(chain.Sponsor.ProxyAddress));
        Assert.AreEqual((BigInteger)(2 * Gas), chain.Balance(chain.Source));
        Assert.AreEqual(600 * Gas, chain.Current.RemainingFee);
        Assert.AreEqual(100u, chain.Current.RemainingCount);
        Assert.IsNull(chain.State(a));
        Assert.IsNull(chain.State(b));
        chain.AssertUnopened(chain.First);
        chain.AssertUnopened(chain.Second);

        await chain.Include(a);
        Assert.AreEqual((BigInteger)(Funding - 3 * Fee), chain.Balance(chain.Sponsor.ProxyAddress));
        Assert.AreEqual((BigInteger)Gas, chain.Balance(chain.Source));
        Assert.AreEqual((BigInteger)Gas, chain.Balance(chain.First.ProxyAddress));
        Assert.IsTrue(chain.Used(chain.First));
        Assert.AreEqual(596 * Gas, chain.Current.RemainingFee);
        Assert.AreEqual(99u, chain.Current.RemainingCount);
        Assert.IsFalse(chain.Propose(a));
        Assert.IsFalse(chain.Propose(b));
        Assert.IsFalse(chain.Admits(b));
        chain.AssertUnopened(chain.Second);
        var retry = chain.Opening(chain.Second, Gas);
        Assert.IsTrue(chain.Propose(retry));
        await chain.Include(retry);
        Assert.IsNull(chain.State(b));
        Assert.AreEqual(BigInteger.Zero, chain.Balance(chain.Source));
        Assert.AreEqual((BigInteger)Gas, chain.Balance(chain.Second.ProxyAddress));
        Assert.AreEqual(592 * Gas, chain.Current.RemainingFee);
        Assert.AreEqual(98u, chain.Current.RemainingCount);
    }

    [TestMethod]
    public async Task UnderfundedApplicationRejectsBothSponsoredFormsBeforeAnyCommit()
    {
        using Chain chain = new();
        await chain.Install();
        var good = chain.Opening(chain.First);
        foreach (long amount in new[] { 0L, Gas })
        {
            var low = chain.Opening(chain.Second, amount, systemFee: 1);
            Assert.AreEqual(VerifyResult.Succeed, chain.Verify(low));
            Assert.IsFalse(chain.Admits(low));
            Assert.IsFalse(chain.Propose(good, low));
            await chain.Relay([good, low], VerifyResult.Invalid);
            chain.AssertUnopened(chain.First);
            chain.AssertUnopened(chain.Second);
            Assert.AreEqual((BigInteger)(Funding - 2 * Fee), chain.Balance(chain.Sponsor.ProxyAddress));
            Assert.AreEqual((BigInteger)(2 * Gas), chain.Balance(chain.Source));
            Assert.AreEqual(600 * Gas, chain.Current.RemainingFee);
            Assert.AreEqual(100u, chain.Current.RemainingCount);
        }
        var funded = chain.Opening(chain.Second, Gas);
        Assert.IsTrue(chain.Propose(good, funded));
        await chain.Include(good, funded);
        Assert.AreEqual(592 * Gas, chain.Current.RemainingFee);
        Assert.AreEqual(98u, chain.Current.RemainingCount);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task OrdinaryFaultRollsBackOnlyItsWritesButStillPaysBothFees(bool faultFirst)
    {
        using Chain chain = new();
        await chain.Install();
        var recipient = TestSignerKey.CreateEcdsa(0x5a).ProxyAddress;
        var ordinary = chain.OrdinaryTransfer(recipient, abort: false);
        var abort = chain.OrdinaryTransfer(recipient, abort: true);
        var sponsored = chain.Opening(chain.First, 2 * Gas);
        Assert.IsFalse(PaymasterCandidate.NeedsTrial(ordinary));
        Assert.IsTrue(PaymasterCandidate.NeedsTrial(sponsored));
        Assert.IsTrue(chain.Admits(ordinary));
        Assert.IsTrue(chain.Propose(ordinary));
        // A completed first transfer consumes the source's balance. An aborted one does not.
        Assert.IsFalse(chain.Propose(ordinary, sponsored));
        Assert.IsTrue(chain.Propose(abort, sponsored));
        Assert.IsTrue(chain.Propose(sponsored, ordinary));
        Assert.AreEqual((BigInteger)(2 * Gas), chain.Balance(chain.Source));
        chain.AssertUnopened(chain.First);
        if (faultFirst)
            await chain.Relay([abort, sponsored], VerifyResult.Succeed, abort);
        else
            await chain.Relay([sponsored, ordinary], VerifyResult.Succeed, ordinary);
        Assert.AreEqual(BigInteger.Zero, chain.Balance(recipient));
        Assert.AreEqual(BigInteger.Zero, chain.Balance(chain.Source));
        Assert.AreEqual((BigInteger)(2 * Gas), chain.Balance(chain.First.ProxyAddress));
        Assert.AreEqual((BigInteger)(Funding - 4 * Fee), chain.Balance(chain.Sponsor.ProxyAddress));
        Assert.AreEqual(596 * Gas, chain.Current.RemainingFee);
        Assert.AreEqual(99u, chain.Current.RemainingCount);
        Assert.IsTrue(chain.Used(chain.First));
    }

    [TestMethod]
    [DataRow(7, 2, false)]
    [DataRow(8, 1, false)]
    [DataRow(8, 2, true)]
    public async Task UniqueOpeningsShareOnePlanBudgetAndCount(int budget, int count, bool fits)
    {
        using Chain chain = new();
        await chain.Install(budget * Gas, (uint)count);
        var a = chain.Opening(chain.First);
        var anotherA = chain.Opening(chain.First);
        var b = chain.Opening(chain.Second);
        Assert.AreNotEqual(a.Hash, anotherA.Hash);
        Assert.IsTrue(chain.Propose(a));
        Assert.IsTrue(chain.Propose(anotherA));
        Assert.IsTrue(chain.Propose(b));
        Assert.IsFalse(chain.Propose(a, anotherA));
        Assert.AreEqual(fits, chain.Propose(a, b));
        Assert.AreEqual(fits, chain.Propose(b, a));
        Assert.AreEqual(budget * Gas, chain.Current.RemainingFee);
        Assert.AreEqual((uint)count, chain.Current.RemainingCount);
        chain.AssertUnopened(chain.First);
        chain.AssertUnopened(chain.Second);
        if (fits)
        {
            await chain.Include(a, b);
            Assert.IsTrue(chain.Used(chain.Second));
        }
        else
        {
            await chain.Relay([a, b], VerifyResult.Invalid);
            await chain.Include(a);
            Assert.IsFalse(chain.Propose(b));
            chain.AssertUnopened(chain.Second);
        }
        int paid = fits ? 2 : 1;
        Assert.IsTrue(chain.Used(chain.First));
        Assert.AreEqual(budget * Gas - paid * Fee, chain.Current.RemainingFee);
        Assert.AreEqual((uint)(count - paid), chain.Current.RemainingCount);
        Assert.AreEqual((BigInteger)(Funding - (2 + paid) * Fee), chain.Balance(chain.Sponsor.ProxyAddress));
        Assert.IsFalse(chain.Propose(anotherA));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RevocationInEitherPositionOnlyChangesEligibilityForTheNextBlock(bool revokeFirst)
    {
        using Chain chain = new();
        await chain.Install();
        var revoke = chain.Revoke();
        var a = chain.Opening(chain.First, Gas);
        var b = chain.Opening(chain.Second, Gas);
        Transaction[] order = revokeFirst ? [revoke, a] : [a, revoke];
        Assert.IsTrue(chain.Propose(order));
        Assert.IsTrue(chain.Propose(b));
        chain.AssertUnopened(chain.First);
        Assert.AreEqual(600 * Gas, chain.Current.RemainingFee);
        await chain.Include(order);
        Assert.IsNull(chain.Current);
        Assert.AreEqual((BigInteger)Gas, chain.Balance(chain.First.ProxyAddress));
        Assert.AreEqual((BigInteger)Gas, chain.Balance(chain.Source));
        Assert.AreEqual((BigInteger)(Funding - 4 * Fee), chain.Balance(chain.Sponsor.ProxyAddress));
        Assert.IsFalse(chain.Propose(b));
        chain.AssertUnopened(chain.Second);
    }
}
