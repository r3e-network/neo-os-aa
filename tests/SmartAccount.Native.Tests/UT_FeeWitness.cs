// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Ledger;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.UnitTests.Extensions;
using Neo.VM;
using Neo.Wallets;
using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native
{
    [TestClass]
    public partial class UT_FeeWitness
    {
        private const long Gas = 100_000_000;
        private static ProtocolSettings Enabled(uint height = 0) => SaSettings with
        {
            Hardforks = SaSettings.Hardforks.SetItem(Hardfork.HF_Iara, height)
        };

        private readonly TestSignerKey sponsor = TestSignerKey.CreateEcdsa(0x53);
        private readonly TestSignerKey user = TestSignerKey.CreateMlDsa65(0x24);
        private readonly KeyPair source = new(SHA256.HashData("migration signer"u8));

        private Transaction Open(byte[] plan, BigInteger? amount = null, long networkFee = 3 * Gas,
            TestSignerKey openingKey = null, uint expiry = 10)
        {
            var key = openingKey ?? user;
            using ScriptBuilder script = new();
            script.EmitDynamicCall(NativeContract.SmartAccount.Hash, "bootstrapAccount", key.AccountId.ToArray());
            script.EmitPush(plan).Emit(OpCode.DROP);
            Signer payer = new() { Account = sponsor.ProxyAddress, Scopes = WitnessScope.None };
            Signer opening = new() { Account = key.ProxyAddress, Scopes = WitnessScope.CalledByEntry };
            byte[] sourceScript = Contract.CreateSignatureRedeemScript(source.PublicKey);
            Signer from = new() { Account = sourceScript.ToScriptHash(), Scopes = WitnessScope.CalledByEntry };
            if (amount.HasValue)
                script.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", from.Account, key.ProxyAddress, amount.Value, null)
                    .Emit(OpCode.ASSERT);
            var tx = new Transaction
            {
                Script = script.ToArray(), Signers = amount.HasValue ? [payer, opening, from] : [payer, opening],
                Attributes = [], Witnesses = [], NetworkFee = networkFee, SystemFee = 5 * Gas, ValidUntilBlock = expiry
            };
            byte[] digest = SmartAccountProtocol.ComputeTxDigest(SaSettings.Network, NativeContract.SmartAccount.Hash,
                key.AccountId, 0, 0, tx.Hash.GetSpan());
            Witness fee = new() { VerificationScript = sponsor.ProxyScript, InvocationScript = PushMinimal([0x05]) };
            Witness firstUse = new()
            {
                VerificationScript = key.ProxyScript,
                InvocationScript = PushMinimal(BuildBootstrapProofBlob(key.SchemeId, key.PublicKey, key.Sign(digest)))
            };
            tx.Witnesses = amount.HasValue ? [fee, firstUse, new Witness
            {
                VerificationScript = sourceScript, InvocationScript = PushMinimal(tx.Sign(source, SaSettings.Network))
            }] : [fee, firstUse];
            return tx;
        }

        [TestMethod]
        public void WireEncodingsMatchThePublishedSponsorshipVectors()
        {
            var sponsorId = new UInt160(Convert.FromHexString("5353535353535353535353535353535353535353"));
            var accountId = new UInt160(Convert.FromHexString("5164dfb10849d7e275b05be7e4babec47c9f5cbb"));
            var sourceHash = new UInt160(Convert.FromHexString("11b7272a59582d7ef17124d67e55b6b6e9e4a01b"));
            var destination = SmartAccountProtocol.GetAccountAddress(accountId);
            var plan = Convert.FromHexString("9e25c3d7c26a8e6aa0ab73b967a43e45d7b0243e4b14b51caf102d836c06a593");
            var fee = new Witness
            {
                VerificationScript = SmartAccountProtocol.CreateProxyScript(sponsorId),
                InvocationScript = PushMinimal([0x05])
            };
            Assert.AreSequenceEqual(Convert.FromHexString("a1eb29cc28c15acb23059d126ff8e756dc764f2a24a79a519bf249e1d0bce1bf"),
                SHA256.HashData(fee.ToArray()));
            using ScriptBuilder script = new();
            script.EmitDynamicCall(NativeContract.SmartAccount.Hash, "bootstrapAccount", accountId).EmitPush(plan).Emit(OpCode.DROP);
            Assert.AreSequenceEqual(Convert.FromHexString("a549f6a04b221b0cdd4ed5e02a65b85f102bc127253d3a09ef5c4acfa6224d20"),
                SHA256.HashData(script.ToArray()));
            script.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", sourceHash, destination, BigInteger.One, null).Emit(OpCode.ASSERT);
            Assert.AreSequenceEqual(Convert.FromHexString("606294079a5158ff14f84eb66fa3c7a431918ed8fd0023f6d7812f8cc28836b7"),
                SHA256.HashData(script.ToArray()));
        }

        [TestMethod]
        public void StaticChecksAcceptOnlyTheTwoSponsoredTemplates()
        {
            var settings = Enabled(10);
            byte[] plan = SHA256.HashData("plan"u8);
            var tx = Open(plan);
            Assert.HasCount(105, tx.Script.ToArray());
            Assert.AreEqual(65, tx.Witnesses[0].Size);
            Assert.AreEqual(VerifyResult.Invalid, tx.VerifyStateIndependent(SaSettings with { Hardforks = SaSettings.Hardforks.Remove(Hardfork.HF_Iara) }));
            Assert.AreEqual(VerifyResult.Invalid, tx.VerifyStateIndependent(Enabled(11)));
            Assert.AreEqual(VerifyResult.Succeed, tx.VerifyStateIndependent(settings));
            var noFee = Open(plan, networkFee: 0);
            noFee.SystemFee = 0;
            Assert.AreEqual(VerifyResult.Invalid, noFee.VerifyStateIndependent(settings));
            var transfer = Open(plan, 1);
            Assert.HasCount(192, transfer.Script.ToArray());
            Assert.AreEqual(VerifyResult.Succeed, transfer.VerifyStateIndependent(settings));
            Assert.AreEqual(VerifyResult.Invalid, Open(plan, openingKey: TestSignerKey.CreateEcdsa(0x21)).VerifyStateIndependent(settings));
            tx.Witnesses[0].InvocationScript = PushMinimal([0x05, 0]);
            Assert.AreEqual(VerifyResult.Invalid, tx.VerifyStateIndependent(settings));
            transfer.Signers[2].Scopes = WitnessScope.None;
            Assert.AreEqual(VerifyResult.Invalid, transfer.VerifyStateIndependent(settings));
        }

        [TestMethod]
        [DataRow(3)]
        [DataRow(4)]
        [DataRow(8)]
        [DataRow(9)]
        public void SponsoredOpeningBindsTheActivePqScheme(int scheme)
        {
            var key = KeyPair.Create((byte)scheme);
            var signer = TestSignerKey.CreateCustomForTesting(key.SchemeId, key.PublicKeyBytes, d => key.Sign(d));
            var (parent, plan) = Install(false);
            var tx = Open(plan, openingKey: signer);
            Assert.IsTrue(SmartAccount.TryGetSponsorship(Enabled(), parent, 2, tx, out var claim));
            Assert.AreEqual(key.SchemeId, claim.OpeningScheme);
            Assert.AreSequenceEqual(key.KeyHash, claim.KeyHash);
            Assert.IsTrue(tx.VerifyWitnesses(Enabled(), parent, tx.NetworkFee));
            // A fresh UOV key alone exceeds this plan's 5 GAS system fee.
            Assert.AreEqual(scheme != SignatureScheme.UovIsPkc, Trial(parent, tx));
            Assert.IsFalse(SmartAccount.AccountExists(parent, signer.AccountId));
        }

        [TestMethod]
        public void MigrationUsesCanonicalVmIntegersAndExactlyOneTransfer()
        {
            byte[] plan = SHA256.HashData("plan"u8);
            foreach (var amount in new BigInteger[] { 1, 16, 17, 127, 128, 32767, 32768, int.MaxValue,
                1L << 31, long.MaxValue, BigInteger.One << 63, (BigInteger.One << 127) - 1,
                BigInteger.One << 127, (BigInteger.One << 255) - 1 })
            {
                Assert.IsTrue(SmartAccount.TryReadSponsorshipTemplate(Open(plan, amount), out var claim));
                Assert.AreEqual(amount, claim.Amount);
            }
            Assert.IsFalse(SmartAccount.TryReadSponsorshipTemplate(Open(plan, 0), out _));
            Assert.IsFalse(SmartAccount.TryReadSponsorshipTemplate(Open(plan, -1), out _));
            var tx = Open(plan, 1);
            byte[] canonical = tx.Script.ToArray();
            Assert.AreEqual((byte)OpCode.PUSH1, canonical[106]);
            for (int length = 0; length < canonical.Length; ++length)
            {
                tx.Script = canonical.AsMemory(0, length);
                Assert.IsFalse(SmartAccount.TryReadSponsorshipTemplate(tx, out _), $"length {length}");
            }
            for (int i = 0; i < canonical.Length; ++i)
            {
                // Plan ID, positive amount and token are variable data resolved against the plan.
                if (i is >= 72 and < 104 or 106 or >= 166 and < 186) continue;
                byte[] changed = [.. canonical];
                changed[i] ^= 1;
                tx.Script = changed;
                Assert.IsFalse(SmartAccount.TryReadSponsorshipTemplate(tx, out _), $"byte {i}");
            }
            foreach (byte field in new byte[] { 0, 1, 2, 3, 4, 5 })
            {
                byte[] integer = new byte[1 << field];
                integer[0] = field == 0 ? (byte)16 : (byte)17;
                byte[] padded = [.. canonical[..106], field, .. integer, .. canonical[107..]];
                tx.Script = padded;
                Assert.IsFalse(SmartAccount.TryReadSponsorshipTemplate(tx, out _));
                padded[107 + integer.Length - 1] = 0x80;
                Assert.IsFalse(SmartAccount.TryReadSponsorshipTemplate(tx, out _));
            }
            byte[] trailing = [.. canonical, (byte)OpCode.NOP];
            tx.Script = trailing;
            Assert.IsFalse(SmartAccount.TryReadSponsorshipTemplate(tx, out _));
            tx.Script = canonical;
            tx.Signers[2].Account = tx.Signers[0].Account;
            Assert.IsFalse(SmartAccount.TryReadSponsorshipTemplate(tx, out _));
        }

        private (DataCache Parent, byte[] Plan) Install(bool migration, uint count = 1, long budget = 8 * Gas,
            Func<byte[], byte[]> configure = null, ContractState target = null, bool invalid = false)
        {
            var settings = Enabled();
            var parent = CreateSnapshot(settings);
            BootstrapAccountOnChain(parent, settings, sponsor);
            MintGas(parent, settings, sponsor.ProxyAddress, 12 * Gas);
            if (target != null) parent.AddContract(target.Hash, target);
            byte[] terms = new byte[migration ? 113 : 29];
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(1), 2);
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(5), 10);
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(9), 8 * Gas);
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(17), budget);
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(25), count);
            if (migration)
            {
                terms[0] = 1;
                NativeContract.GAS.Hash.GetSpan().CopyTo(terms.AsSpan(29));
                terms[49] = 1;
                terms[81] = 128;
            }
            if (configure != null) terms = configure(terms);
            using ScriptBuilder script = new();
            script.EmitDynamicCall(NativeContract.SmartAccount.Hash, "setFeePlan", sponsor.AccountId, Array.Empty<byte>(), terms);
            var admin = new Transaction
            {
                Script = script.ToArray(), Signers = [new Signer { Account = sponsor.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Attributes = [], Witnesses = [], NetworkFee = Gas, SystemFee = 5 * Gas, ValidUntilBlock = 10
            };
            admin.Witnesses = [PaymentWitness(sponsor, settings, admin)];
            var block = MakeBlock(1);
            using var app = ApplicationEngine.Create(TriggerType.Application, admin, parent, block, settings, 5 * Gas);
            app.LoadScript(admin.Script);
            if (invalid)
            {
                Assert.AreEqual(VMState.FAULT, app.Execute());
                Assert.IsNull(SmartAccount.ReadFeePlan(parent, sponsor.AccountId, 1));
                return (parent, null);
            }
            Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
            var id = app.ResultStack.Pop().GetSpan().ToArray();
            app.SnapshotCache.Commit();
            using var post = ApplicationEngine.Create(TriggerType.PostPersist, null, parent, block, settings, 5 * Gas);
            using ScriptBuilder finish = new();
            post.LoadScript(finish.EmitSysCall(ApplicationEngine.System_Contract_NativePostPersist).ToArray());
            Assert.AreEqual(VMState.HALT, post.Execute(), post.FaultException?.ToString());
            post.SnapshotCache.Commit();
            Assert.AreEqual(1u, NativeContract.Ledger.CurrentIndex(parent));
            return (parent, id);
        }

        [TestMethod]
        [DataRow(false, false)]
        [DataRow(false, true)]
        [DataRow(true, false)]
        [DataRow(true, true)]
        public void MatchingDoesNotSwallowStoreFailuresWithTheSameDiagnostic(bool quote, bool usage)
        {
            var (parent, plan) = Install(migration: false);
            var tx = Open(plan);
            var store = parent.CloneCache();
            var contract = NativeContract.SmartAccount.Id;
            byte[] subject = [.. sponsor.AccountId.ToArray(), .. user.AccountId.ToArray()];
            var key = usage ? StorageKey.Create(contract, 0x5D, subject)
                : StorageKey.Create(contract, 0x5C, sponsor.AccountId);
            if (usage) parent.GetAndChange(key, () => new StorageItem()).Value = plan;
            Exception failure = usage ? new InvalidOperationException("SA_FEE_PLAN_INVALID")
                : new FormatException("SA_FEE_PLAN_INVALID");
            store.OnRead += (_, current, _) =>
            {
                if (current.Equals(key)) throw failure;
            };
            var thrown = Assert.Throws<Exception>(() =>
                SmartAccount.TryMatchFeePlan(Enabled(), store, 2, tx, out _, out _, quote));
            Assert.AreSame(failure, thrown);
        }

        [TestMethod]
        public void MalformedFeeStateRejectsProofAndQuoteWithoutWritingOrFaulting()
        {
            var (parent, plan) = Install(migration: false);
            var tx = Open(plan);
            var settings = Enabled();
            var contract = NativeContract.SmartAccount.Id;
            var planKey = StorageKey.Create(contract, 0x5C, sponsor.AccountId);
            byte[] subject = [.. sponsor.AccountId.ToArray(), .. user.AccountId.ToArray()];
            var usageKey = StorageKey.Create(contract, 0x5D, subject);
            byte[] badScope = SmartAccount.ReadFeePlan(parent, sponsor.AccountId, 2).Encode();
            badScope[60] = 3; // Application scope with no target or method.
            void Reject(StorageKey key, byte[] malformed)
            {
                var snapshot = parent.CloneCache();
                snapshot.GetAndChange(key, () => new StorageItem()).Value = malformed;
                using var engine = ApplicationEngine.Create(TriggerType.Verification, tx, snapshot, null, settings, Gas);
                engine.LoadScript(tx.Witnesses[0].VerificationScript, configureState: s => s.CallFlags = CallFlags.ReadOnly);
                engine.LoadScript(tx.Witnesses[0].InvocationScript, configureState: s => s.CallFlags = CallFlags.None);
                Assert.AreEqual(VMState.HALT, engine.Execute(), engine.FaultException?.ToString());
                Assert.IsFalse(engine.ResultStack.Pop().GetBoolean());
                Assert.IsFalse(SmartAccount.TryMatchFeePlan(settings, snapshot, 2, tx, out var claim, out var limit, quote: true));
                Assert.IsNull(claim);
                Assert.AreEqual(0UL, limit);
                Assert.IsFalse(Trial(snapshot, tx));
                Assert.AreSequenceEqual(malformed, snapshot.GetAndChange(key).Value.ToArray());
                Assert.AreEqual((BigInteger)(12 * Gas), NativeContract.GAS.BalanceOf(snapshot, sponsor.ProxyAddress));
                Assert.IsFalse(SmartAccount.AccountExists(snapshot, user.AccountId));
            }
            Assert.IsTrue(tx.VerifyWitnesses(settings, parent, tx.NetworkFee));
            Reject(planKey, new byte[59]);
            Reject(planKey, badScope);
            Reject(usageKey, new byte[31]);
            Reject(usageKey, [.. plan, 0, 0, 0, 0]);
            Assert.IsTrue(tx.VerifyWitnesses(settings, parent, tx.NetworkFee));
        }

        [TestMethod]
        public void NativeVerificationUsesCommittedPlanAndDoesNotSpendIt()
        {
            var settings = Enabled();
            var (parent, plan) = Install(migration: true);
            VerifyResult Check(Transaction tx) => tx.Verify(settings, parent, new TransactionVerificationContext(), []);
            foreach (BigInteger? amount in new BigInteger?[] { null, 1, 16, 17, 127, 128 })
            {
                var tx = Open(plan, amount);
                Assert.AreEqual(VerifyResult.Succeed, Check(tx));
                Assert.IsTrue(tx.VerifyWitnesses(settings, parent, tx.NetworkFee));
                var quote = tx.CalculateNetworkFee(parent, settings);
                Assert.AreEqual(VerifyResult.Succeed, Check(Open(plan, amount, quote)));
                Assert.AreEqual(VerifyResult.InsufficientFunds, Check(Open(plan, amount, quote - 1)));
                Assert.IsTrue(SmartAccount.TryGetSponsorship(settings, parent, 10, tx, out var claim));
                Assert.AreEqual(sponsor.AccountId, claim.SponsorId);
                Assert.AreSequenceEqual(plan, claim.PlanId);
                Assert.AreEqual(user.AccountId, claim.AccountId);
                Assert.AreSequenceEqual(user.KeyHash, claim.KeyHash);
                Assert.AreEqual(amount.HasValue ? NativeContract.GAS.Hash : null, claim.Token);
                Assert.AreEqual(amount.HasValue ? tx.Signers[2].Account : null, claim.Source);
                Assert.AreEqual(amount ?? BigInteger.Zero, claim.Amount);
                Assert.IsFalse(SmartAccount.TryGetSponsorship(settings, parent, 1, tx, out _));
                Assert.IsFalse(SmartAccount.TryGetSponsorship(settings, parent, 11, tx, out _));
            }
            Assert.AreEqual(VerifyResult.Invalid, Check(Open(plan, 129)));
            Assert.AreEqual(VerifyResult.Invalid, Check(Open(plan, expiry: 11)));
            Assert.AreEqual(VerifyResult.Invalid, Check(Open(plan, networkFee: 3 * Gas + 1)));
            Assert.AreEqual(VerifyResult.Invalid, Check(Open(SHA256.HashData(plan))));
            Assert.AreEqual((BigInteger)(12 * Gas), NativeContract.GAS.BalanceOf(parent, sponsor.ProxyAddress));
            Assert.IsFalse(SmartAccount.AccountExists(parent, user.AccountId));
            Assert.IsFalse(SmartAccount.IsFeePlanUsed(parent, sponsor.AccountId, plan, user.AccountId));
            Assert.AreEqual(1u, SmartAccount.ReadFeePlan(parent, sponsor.AccountId, 2).RemainingCount);
        }

        [TestMethod]
        public void ParentManifestAndOpeningOnlyTermsRemainBinding()
        {
            var settings = Enabled();
            var (parent, plan) = Install(migration: false);
            var tx = Open(plan);
            Assert.IsTrue(SmartAccount.IsFeeWitness(tx));
            Assert.AreEqual(VerifyResult.Succeed, tx.Verify(settings, parent, new TransactionVerificationContext(), []));
            Assert.IsFalse(SmartAccount.TryGetSponsorship(settings, parent, 2, Open(plan, 1), out _));
            Assert.IsFalse(SmartAccount.TryGetSponsorship(Enabled(3), parent, 2, tx, out _));
            var before = parent.CloneCache();
            Persist(before, NativeContract.SmartAccount, Enabled(3));
            Assert.IsFalse(SmartAccount.TryGetSponsorship(Enabled(2), before, 2, tx, out _));
            Assert.IsFalse(SmartAccount.TryGetSponsorship(settings, before, 2, tx, out _));
            BootstrapAccountOnChain(parent, settings, user, blockIndex: 2);
            Assert.IsFalse(SmartAccount.TryGetSponsorship(settings, parent, 3, tx, out _));
        }

        [TestMethod]
        public void CommittedUsageAndRemainingBudgetBindTheNextQuote()
        {
            var settings = Enabled();
            var (parent, plan) = Install(migration: false, count: 2, budget: 12 * Gas);
            var tx = Open(plan);
            SmartAccount.DebitFeePlan(parent, sponsor.AccountId, plan, user.AccountId, 6 * Gas, 2);
            Assert.IsFalse(SmartAccount.TryGetSponsorship(settings, parent, 3, tx, out _));
            Assert.ThrowsExactly<ArgumentException>(() => tx.CalculateNetworkFee(parent, settings));
            var otherKey = TestSignerKey.CreateMlDsa65(0x37);
            var other = Open(plan, openingKey: otherKey, networkFee: Gas);
            Assert.IsTrue(SmartAccount.TryGetSponsorship(settings, parent, 3, other, out _));
            SmartAccount.DebitFeePlan(parent, sponsor.AccountId, plan, otherKey.AccountId, 6 * Gas, 3);
            Assert.IsFalse(SmartAccount.TryGetSponsorship(settings, parent, 4, other, out _));

            (parent, plan) = Install(migration: false, budget: 5 * Gas);
            tx = Open(plan);
            Assert.IsFalse(SmartAccount.TryGetSponsorship(settings, parent, 2, tx, out _));
            Assert.ThrowsExactly<ArgumentException>(() => tx.CalculateNetworkFee(parent, settings));
        }

        [TestMethod]
        public void SponsorProofIsFeeOnlyAndOtherSignersRemainRequired()
        {
            var settings = Enabled();
            var (parent, plan) = Install(migration: true);
            var tx = Open(plan, 1);
            Assert.IsTrue(tx.VerifyWitnesses(settings, parent, tx.NetworkFee));
            using var app = ApplicationEngine.Create(TriggerType.Application, tx, parent, MakeBlock(2), settings, tx.SystemFee);
            app.LoadScript(tx.Script);
            Assert.IsFalse(app.CheckWitnessInternal(sponsor.ProxyAddress));
            Assert.IsFalse(InvokeReadOnly(parent, settings, "verifyMessage", sponsor.AccountId, "app"u8.ToArray(),
                SHA256.HashData("message"u8), new byte[] { 0x05 }).GetBoolean());
            tx.Witnesses[2].InvocationScript = ReadOnlyMemory<byte>.Empty;
            Assert.IsFalse(tx.VerifyWitnesses(settings, parent, tx.NetworkFee));
            tx = Open(plan);
            tx.Witnesses[1].InvocationScript = PushMinimal([0x05]);
            Assert.AreEqual(VerifyResult.Invalid, tx.VerifyStateIndependent(settings));
            Assert.IsFalse(tx.VerifyWitnesses(settings, parent, tx.NetworkFee));
            tx = Open(plan);
            tx.Witnesses[0] = PaymentWitness(sponsor, settings, tx);
            Assert.IsFalse(SmartAccount.IsFeeWitness(tx));
            Assert.AreEqual(VerifyResult.Succeed, tx.Verify(settings, parent, new TransactionVerificationContext(), []));
        }
    }
}
