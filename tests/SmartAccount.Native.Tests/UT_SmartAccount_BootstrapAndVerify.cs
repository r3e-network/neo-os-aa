// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Akka.Actor;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Ledger;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using Neo.VM.Types;
using Neo.Wallets;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Array = Neo.VM.Types.Array;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native
{
    [TestClass]
    public class UT_SmartAccount_BootstrapAndVerify
    {
        [TestMethod]
        public async Task FundingAndWitnessCountKeepTheirNativeValidationOrder()
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            var payer = TestSignerKey.CreateEcdsa(0x41);
            var tx = new Transaction
            {
                Signers = [new Signer { Account = payer.ProxyAddress, Scopes = WitnessScope.None }],
                NetworkFee = 1_000_000, ValidUntilBlock = 12,
                Attributes = [], Script = new byte[] { (byte)OpCode.RET }, Witnesses = []
            };
            VerifyResult CheckState() => tx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []);
            Assert.AreEqual(VerifyResult.Invalid, tx.Verify(settings, snapshot, new TransactionVerificationContext(), []));
            Assert.AreEqual(VerifyResult.InsufficientFunds, CheckState());
            MintGas(snapshot, settings, payer.ProxyAddress, tx.NetworkFee);
            Assert.AreEqual(VerifyResult.Invalid, CheckState());
            tx.Signers = [];
            Assert.AreEqual(VerifyResult.Invalid, CheckState());

            await SponsoredPqOpeningsCommitTransfersAndChargeIncludedFaults();
        }

        private static async Task SponsoredPqOpeningsCommitTransfersAndChargeIncludedFaults()
        {
            const long gas = 100_000_000;
            KeyPair validator = new(SHA256.HashData("opening validator"u8));
            KeyPair sponsor = new(SHA256.HashData("opening sponsor"u8));
            KeyPair source = new(SHA256.HashData("token source"u8));
            var settings = TestProtocolSettings.SoleNode with
            {
                StandbyCommittee = [validator.PublicKey], SeedList = [],
                Hardforks = TestProtocolSettings.SoleNode.Hardforks.SetItem(Hardfork.HF_PostQuantum, 1)
            };
            using TestBlockchain.TestNeoSystem system = new(settings);
            var timeout = TimeSpan.FromSeconds(10);
            var parent = system.GenesisBlock;
            byte[] consensus = Contract.CreateMultiSigRedeemScript(1, [validator.PublicKey]);
            byte[] payerScript = Contract.CreateSignatureRedeemScript(sponsor.PublicKey);
            byte[] sourceScript = Contract.CreateSignatureRedeemScript(source.PublicKey);
            var payer = payerScript.ToScriptHash();
            var from = sourceScript.ToScriptHash();
            BigInteger Balance(UInt160 address) => NativeContract.GAS.BalanceOf(system.StoreView, address);
            Witness Sign(IVerifiable item, KeyPair key, byte[] script) => new()
            {
                InvocationScript = PushMinimal(item.Sign(key, settings.Network)), VerificationScript = script
            };
            Transaction Call(byte[] script, params Signer[] signers) => new()
            {
                Script = script, Signers = signers, Attributes = [], Witnesses = [],
                SystemFee = 5 * gas, NetworkFee = gas, ValidUntilBlock = 10
            };
            Block Candidate(Transaction tx)
            {
                var header = new Header
                {
                    Index = parent.Index + 1, PrevHash = parent.Hash, Timestamp = parent.Timestamp + 15_000,
                    NextConsensus = parent.NextConsensus, MerkleRoot = tx.Hash, Witness = Witness.Empty
                };
                header.Witness = Sign(header, validator, consensus);
                return new Block { Header = header, Transactions = [tx] };
            }
            async Task Include(Transaction tx, VMState expected)
            {
                Assert.AreEqual(VerifyResult.Succeed, tx.Verify(settings, system.StoreView, new TransactionVerificationContext(), []));
                var block = Candidate(tx);
                var relay = await system.Blockchain.Ask<Blockchain.RelayResult>(block, timeout);
                Assert.AreEqual(VerifyResult.Succeed, relay.Result);
                Assert.AreEqual(block.Hash, NativeContract.Ledger.CurrentHash(system.StoreView));
                Assert.AreEqual(expected, NativeContract.Ledger.GetTransactionState(system.StoreView, tx.Hash)?.State);
                parent = block;
            }

            using ScriptBuilder fund = new();
            foreach (var (to, amount) in new[] { (payer, 18 * gas), (from, 2 * gas) })
                fund.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", consensus.ToScriptHash(), to, amount, null).Emit(OpCode.ASSERT);
            var funding = Call(fund.ToArray(), new Signer { Account = consensus.ToScriptHash(), Scopes = WitnessScope.CalledByEntry });
            funding.Witnesses = [Sign(funding, validator, consensus)];
            Assert.IsFalse(settings.IsSmartAccountEnabled(0));
            Assert.IsTrue(settings.IsSmartAccountEnabled(1));
            Assert.IsNull(NativeContract.ContractManagement.GetContract(system.StoreView, NativeContract.SmartAccount.Hash));
            await Include(funding, VMState.HALT);
            Assert.IsNotNull(NativeContract.ContractManagement.GetContract(system.StoreView, NativeContract.SmartAccount.Hash));
            Assert.AreEqual((BigInteger)(18 * gas), Balance(payer));
            Assert.AreEqual((BigInteger)(2 * gas), Balance(from));

            var userA = TestSignerKey.CreateMlDsa65(0xa1);
            var userB = TestSignerKey.CreateMlDsa65(0xb2);
            // B's first transfer requests more than the source has left. Retry the same identity with the available amount.
            foreach (var (user, amount, expected) in new[]
                { (userA, gas, VMState.HALT), (userB, 2 * gas, VMState.FAULT), (userB, gas, VMState.HALT) })
            {
                Assert.AreEqual(BigInteger.Zero, Balance(user.ProxyAddress));
                Assert.IsFalse(SmartAccount.AccountExists(system.StoreView, user.AccountId));
                var feesBefore = Balance(payer);
                var sourceBefore = Balance(from);
                Assert.AreEqual(expected == VMState.HALT, sourceBefore >= amount);
                using ScriptBuilder script = new();
                script.EmitDynamicCall(NativeContract.SmartAccount.Hash, "bootstrapAccount", CallFlags.All, user.AccountId.ToArray());
                script.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", from, user.ProxyAddress, amount, null).Emit(OpCode.ASSERT);
                var tx = Call(script.ToArray(),
                    new Signer { Account = payer, Scopes = WitnessScope.None },
                    new Signer { Account = user.ProxyAddress, Scopes = WitnessScope.CalledByEntry },
                    new Signer { Account = from, Scopes = WitnessScope.CalledByEntry });
                var digest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, user.AccountId, 0, 0, tx.Hash.GetSpan());
                var proof = BuildBootstrapProofBlob(user.SchemeId, user.PublicKey, user.Sign(digest));
                var opening = new Witness { InvocationScript = PushMinimal(proof), VerificationScript = user.ProxyScript };
                var transfer = Sign(tx, source, sourceScript);

                // Scope None restricts application authority. It does not waive the ordinary sender's signature.
                var unsignedPayer = Call(script.ToArray(), tx.Signers);
                unsignedPayer.Witnesses = [new Witness { VerificationScript = payerScript }, opening, transfer];
                Assert.AreEqual(tx.Hash, unsignedPayer.Hash);
                Assert.AreEqual(VerifyResult.Invalid, unsignedPayer.Verify(settings, system.StoreView, new TransactionVerificationContext(), []));
                var rejected = await system.Blockchain.Ask<Blockchain.RelayResult>(unsignedPayer, timeout);
                Assert.AreEqual(VerifyResult.Invalid, rejected.Result);
                Assert.IsFalse(system.MemPool.ContainsKey(unsignedPayer.Hash));
                Assert.AreEqual(feesBefore, Balance(payer));
                Assert.IsFalse(NativeContract.Ledger.ContainsTransaction(system.StoreView, unsignedPayer.Hash));

                tx.Witnesses = [Sign(tx, sponsor, payerScript), opening, transfer];
                await Include(tx, expected);
                bool committed = expected == VMState.HALT;
                Assert.AreEqual(feesBefore - tx.SystemFee - tx.NetworkFee, Balance(payer));
                Assert.AreEqual(sourceBefore - (committed ? amount : 0), Balance(from));
                Assert.AreEqual((BigInteger)(committed ? amount : 0), Balance(user.ProxyAddress));
                Assert.AreEqual(committed, SmartAccount.AccountExists(system.StoreView, user.AccountId));
                var account = (Array)InvokeReadOnly(system.StoreView, settings, "getAccount", user.AccountId.ToArray());
                Assert.AreEqual(committed, account[0].GetBoolean());
                Assert.AreEqual(committed, SmartAccount.TryResolveRegisteredKey(system.StoreView, user.KeyHash, out var scheme, out var key));
                if (committed)
                {
                    Assert.AreSequenceEqual(user.KeyHash, account[2].GetSpan().ToArray());
                    Assert.AreEqual(BigInteger.One, account[4].GetInteger());
                    Assert.AreEqual(SignatureScheme.MlDsa65, scheme.Id);
                    Assert.IsTrue(key.Span.SequenceEqual(user.PublicKey));
                }
            }
            Assert.AreEqual(BigInteger.Zero, Balance(payer));
            Assert.AreEqual(BigInteger.Zero, Balance(from));
            Assert.AreEqual((BigInteger)gas, Balance(userA.ProxyAddress));

            await InactivePaymasterWitnessDoesNotChargeEitherOpeningTemplate();

            async Task InactivePaymasterWitnessDoesNotChargeEitherOpeningTemplate()
            {
                var proxyPayer = TestSignerKey.CreateEcdsa(0x73);
                var core = NativeContract.SmartAccount.Hash;
                var manifest = NativeContract.ContractManagement.GetContract(system.StoreView, core).Manifest;
                foreach (string method in new[] { "setFeePlan", "revokeFeePlan", "getFeePlan", "hasUsedFeePlan" })
                    Assert.IsNull(manifest.Abi.GetMethod(method, -1));

                using ScriptBuilder deposit = new();
                foreach (var (to, amount) in new[] { (proxyPayer.ProxyAddress, 18 * gas), (from, gas) })
                    deposit.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", consensus.ToScriptHash(), to, amount, null).Emit(OpCode.ASSERT);
                var funds = Call(deposit.ToArray(), new Signer { Account = consensus.ToScriptHash(), Scopes = WitnessScope.CalledByEntry });
                funds.Witnesses = [Sign(funds, validator, consensus)];
                await Include(funds, VMState.HALT);

                Witness Opening(TestSignerKey key, Transaction tx)
                {
                    var digest = SmartAccountProtocol.ComputeTxDigest(settings.Network, core, key.AccountId, 0, 0, tx.Hash.GetSpan());
                    var proof = BuildBootstrapProofBlob(key.SchemeId, key.PublicKey, key.Sign(digest));
                    return new Witness { InvocationScript = PushMinimal(proof), VerificationScript = key.ProxyScript };
                }

                var self = Call(SmartAccountProtocol.BuildBootstrapPrefixScript(proxyPayer.AccountId),
                    new Signer { Account = proxyPayer.ProxyAddress, Scopes = WitnessScope.CalledByEntry });
                self.Witnesses = [Opening(proxyPayer, self)];
                await Include(self, VMState.HALT);
                Assert.AreEqual((BigInteger)(12 * gas), Balance(proxyPayer.ProxyAddress));
                Assert.AreEqual((BigInteger)gas, Balance(from));
                var planId = DraftMigrationPlanId(settings.Network, proxyPayer, gas);

                foreach (bool migrate in new[] { false, true })
                {
                    var user = TestSignerKey.CreateMlDsa65(migrate ? (byte)0xd4 : (byte)0xc3);
                    using ScriptBuilder script = new();
                    script.EmitDynamicCall(core, "bootstrapAccount", CallFlags.All, user.AccountId.ToArray());
                    script.EmitPush(planId).Emit(OpCode.DROP);
                    Assert.HasCount(105, script.ToArray());
                    List<Signer> signers =
                    [
                        new() { Account = proxyPayer.ProxyAddress, Scopes = WitnessScope.None },
                        new() { Account = user.ProxyAddress, Scopes = WitnessScope.CalledByEntry }
                    ];
                    if (migrate)
                    {
                        script.EmitDynamicCall(NativeContract.GAS.Hash, "transfer", from, user.ProxyAddress, gas, null).Emit(OpCode.ASSERT);
                        signers.Add(new Signer { Account = from, Scopes = WitnessScope.CalledByEntry });
                    }

                    var signed = Call(script.ToArray(), signers.ToArray());
                    var opening = Opening(user, signed);
                    var payment = PaymentWitness(proxyPayer, settings, signed);
                    signed.Witnesses = migrate ? [payment, opening, Sign(signed, source, sourceScript)] : [payment, opening];
                    Assert.AreEqual(VerifyResult.Succeed, signed.Verify(settings, system.StoreView, new TransactionVerificationContext(), []));

                    // Reuse every other witness so only the payer's invocation differs.
                    var draft = Call(signed.Script.ToArray(), signed.Signers);
                    var feeWitness = new Witness { InvocationScript = PushMinimal([0x05]), VerificationScript = proxyPayer.ProxyScript };
                    Assert.AreSequenceEqual(new byte[] { 0x0c, 0x01, 0x05 }, feeWitness.InvocationScript.ToArray());
                    Assert.AreEqual(65, feeWitness.Size);
                    Assert.IsTrue(SmartAccountProtocol.IsProxyVerificationScript(feeWitness.VerificationScript.Span, out var id));
                    Assert.AreEqual(proxyPayer.AccountId, id);
                    Assert.IsTrue(Neo.SmartContract.Helper.TryReadActiveProxyProof(settings, system.StoreView, parent.Index + 1, feeWitness, out var tag));
                    Assert.AreSequenceEqual(new byte[] { 0x05 }, tag.ToArray());
                    draft.Witnesses = [feeWitness, .. signed.Witnesses.Skip(1)];
                    Assert.AreEqual(signed.Hash, draft.Hash);
                    Assert.IsTrue(payment.VerificationScript.Span.SequenceEqual(feeWitness.VerificationScript.Span));
                    Assert.AreEqual(VerifyResult.Invalid, draft.VerifyStateIndependent(settings));
                    Assert.AreEqual(VerifyResult.Invalid, draft.VerifyStateDependent(settings, system.StoreView, new TransactionVerificationContext(), []));
                    Assert.IsFalse(Candidate(draft).VerifyTransactionsAgainstParent(settings, system.StoreView));
                    var feesBefore = Balance(proxyPayer.ProxyAddress);
                    var rejected = await system.Blockchain.Ask<Blockchain.RelayResult>(draft, timeout);
                    Assert.AreEqual(VerifyResult.Invalid, rejected.Result);
                    Assert.IsFalse(system.MemPool.ContainsKey(draft.Hash));
                    Assert.IsFalse(NativeContract.Ledger.ContainsTransaction(system.StoreView, draft.Hash));
                    Assert.AreEqual(parent.Hash, NativeContract.Ledger.CurrentHash(system.StoreView));
                    Assert.AreEqual(parent.Index, NativeContract.Ledger.CurrentIndex(system.StoreView));
                    Assert.AreEqual(feesBefore, Balance(proxyPayer.ProxyAddress));
                    Assert.AreEqual((BigInteger)gas, Balance(from));
                    Assert.AreEqual(BigInteger.Zero, Balance(user.ProxyAddress));
                    Assert.IsFalse(SmartAccount.AccountExists(system.StoreView, user.AccountId));
                    Assert.IsFalse(SmartAccount.TryResolveRegisteredKey(system.StoreView, user.KeyHash, out _, out _));

                    await Include(signed, VMState.HALT);
                    Assert.AreEqual(feesBefore - signed.SystemFee - signed.NetworkFee, Balance(proxyPayer.ProxyAddress));
                    Assert.AreEqual((BigInteger)(migrate ? 0 : gas), Balance(from));
                    Assert.AreEqual((BigInteger)(migrate ? gas : 0), Balance(user.ProxyAddress));
                    Assert.IsTrue(SmartAccount.AccountExists(system.StoreView, user.AccountId));
                }
            }
        }

        private static byte[] DraftMigrationPlanId(uint network, TestSignerKey sponsor, long gas)
        {
            // Mode 1, heights 7–10, two openings, 6 GAS per opening, optional transfer of exactly 1 GAS.
            byte[] terms = new byte[113];
            terms[0] = 1;
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(1), 7);
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(5), 10);
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(9), 6 * gas);
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(17), 12 * gas);
            BinaryPrimitives.WriteUInt32LittleEndian(terms.AsSpan(25), 2);
            NativeContract.GAS.Hash.GetSpan().CopyTo(terms.AsSpan(29));
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(49), gas);
            BinaryPrimitives.WriteInt64LittleEndian(terms.AsSpan(81), gas);
            using ScriptBuilder sb = new();
            var core = NativeContract.SmartAccount.Hash;
            sb.EmitDynamicCall(core, "setFeePlan", CallFlags.All, sponsor.AccountId.ToArray(), System.Array.Empty<byte>(), terms);
            // A serialization input only. The v1 chain has no plan methods and this transaction is never submitted.
            var admin = new Transaction
            {
                Signers = [new Signer { Account = sponsor.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = sb.ToArray(), Attributes = [], Witnesses = [], SystemFee = 5 * gas, NetworkFee = gas, ValidUntilBlock = 10
            };
            Span<byte> input = stackalloc byte[106];
            "NeoSA/FeePlan\x01"u8.CopyTo(input);
            BinaryPrimitives.WriteUInt32LittleEndian(input[14..], network);
            core.GetSpan().CopyTo(input[18..]);
            sponsor.AccountId.GetSpan().CopyTo(input[38..]);
            BinaryPrimitives.WriteUInt64BigEndian(input[58..], 1);
            BinaryPrimitives.WriteUInt64BigEndian(input[66..], 0);
            admin.Hash.GetSpan().CopyTo(input[74..]);
            return SHA256.HashData(input);
        }

        [TestMethod]
        public void KeyRegistrationLeavesUninitializedAccountTupleUnchanged()
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x64);
            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "getKey", key.KeyHash).IsNull);
            RegisterKeyOnChain(snapshot, settings, key);
            var registered = (Array)InvokeReadOnly(snapshot, settings, "getKey", key.KeyHash);
            Assert.HasCount(2, registered);
            Assert.AreEqual((BigInteger)key.SchemeId, registered[0].GetInteger());
            Assert.IsTrue(registered[1].GetSpan().SequenceEqual(key.PublicKey));

            var account = (Array)InvokeReadOnly(snapshot, settings, "getAccount", key.AccountId.ToArray());
            Assert.HasCount(10, account);
            Assert.IsFalse(account[0].GetBoolean());
            foreach (int index in new[] { 1, 3, 4, 5, 6, 9 })
                Assert.AreEqual(BigInteger.Zero, account[index].GetInteger());
            Assert.IsTrue(account[2].GetSpan().IsEmpty);
            Assert.IsEmpty((Array)account[7]);
            Assert.IsTrue(account[8].IsNull);
            Assert.IsFalse(NativeContract.SmartAccount.IsRegisteredProxyAddress(snapshot, key.ProxyAddress));
            BootstrapAccountOnChain(snapshot, settings, key);
            Assert.IsTrue(NativeContract.SmartAccount.IsRegisteredProxyAddress(snapshot, key.ProxyAddress));
        }

        [TestMethod]
        public void SchemeDiscoveryDistinguishesUnsupportedAndKnownIdentifiers()
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            Assert.AreEqual(SignatureScheme.MlDsa65, CryptoLib.RequireSchemeId(SignatureScheme.MlDsa65));
            foreach (int id in new[] { 0, 256 })
            {
                Assert.IsTrue(InvokeReadOnly(snapshot, settings, "getSchemeInfo", (BigInteger)id).IsNull);
                Assert.ThrowsExactly<ArgumentException>(() => CryptoLib.RequireSchemeId(id));
            }
            Assert.AreEqual(SignatureSchemeStatus.ReservedOrInactive, CryptoLib.GetSchemeStatus(settings, 1, 0));
        }

        [TestMethod]
        public void WitnessPricingUsesTheParentHeightSchedule()
        {
            var defaults = SaSettings;
            var settings = defaults with
            {
                Hardforks = defaults.Hardforks.SetItem(Hardfork.HF_Huyao, 10).SetItem(Hardfork.HF_Faun, 20)
            };
            var snapshot = CreateSnapshot(settings);
            const uint before = 9, atHuyao = 10;
            long cpu = CryptoLib.VerificationCpuUnits(SignatureScheme.MlDsa65);
            var prices = ApplicationEngine.OpCodePriceTable;
            long proxy = cpu + prices[(byte)OpCode.PUSHDATA2] + SmartAccountProtocol.PreHuyaoProxyOpcodeCpuUnits
                + ApplicationEngine.System_Contract_Call.FixedPrice + SmartAccountProtocol.BaseCpuUnits;
            Assert.AreEqual(NativeContract.Policy.GetWitnessFee(settings, snapshot, before, proxy),
                SmartAccountProtocol.ComputeProxyWitnessFee(settings, snapshot, before, 3310, cpu));
            long factor = NativeContract.Policy.GetExecFeeFactor(settings, snapshot, atHuyao);
            long multiplier = ApplicationEngine.OpcodePriceMultiplier;
            long scaled = (cpu + ApplicationEngine.System_Contract_Call.FixedPrice + SmartAccountProtocol.BaseCpuUnits) * multiplier + SmartAccountProtocol.HuyaoProxyOpcodeFemtoUnits;
            Assert.AreEqual((scaled * factor + multiplier - 1) / multiplier,
                SmartAccountProtocol.ComputeProxyWitnessFee(settings, snapshot, atHuyao, 3310, cpu));
        }

        [TestMethod]
        public void RegisterKeyIdempotenceAnd37ByteKeyBilling()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x11);

            long firstFee;
            using (ApplicationEngine e1 = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(1),
                args: [(BigInteger)SignatureScheme.MlDsa65, key.PublicKey]))
            {
                Assert.AreEqual(VMState.HALT, e1.State, e1.FaultException?.ToString());
                Assert.AreSequenceEqual(key.KeyHash, e1.ResultStack.Pop().GetSpan().ToArray());
                // Exact 37+1+1952 = 1990 B * 100,000 datoshi/B = 199,000,000 datoshi = 1.990 GAS storage + base CPU (not 198,600,000)
                firstFee = e1.FeeConsumed;
                Assert.IsGreaterThanOrEqualTo(199_000_000L, firstFee);
                Assert.HasCount(1, e1.Notifications);
                Assert.AreEqual(SmartAccountProtocol.EventKeyRegistered, e1.Notifications[0].EventName);
                e1.SnapshotCache.Commit();
            }

            // Second registration is idempotent (zero storage write fee, zero event); delta >= 199,000,000 datoshi (37 B DB key)
            using (ApplicationEngine e2 = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                args: [(BigInteger)SignatureScheme.MlDsa65, key.PublicKey]))
            {
                Assert.AreEqual(VMState.HALT, e2.State, e2.FaultException?.ToString());
                Assert.AreSequenceEqual(key.KeyHash, e2.ResultStack.Pop().GetSpan().ToArray());
                Assert.HasCount(0, e2.Notifications);
                Assert.IsLessThan(50_000_000L, e2.FeeConsumed);
                Assert.IsGreaterThanOrEqualTo(199_000_000L, firstFee - e2.FeeConsumed);
            }

            // Reserved schemes (03, 05, 06, 07) fault
            foreach (int reserved in new[] { 3, 5, 6, 7 })
            {
                using ApplicationEngine bad = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(2),
                    args: [(BigInteger)reserved, new byte[32]]);
                Assert.AreEqual(VMState.FAULT, bad.State);
            }
        }

        [TestMethod]
        public void ProxyContractAndWalletUseOneProofParameter()
        {
            foreach (var scheme in new[] { SignatureScheme.MlDsa65, SignatureScheme.Secp256k1Sha256 })
            {
                var key = new Neo.Wallets.KeyPair(Enumerable.Repeat((byte)0x62, 32).ToArray(), scheme);
                var contract = Neo.Wallets.Helper.CreateWalletContract(scheme, key.PublicKeyBytes);
                var expected = SmartAccountProtocol.CreateProxyScript(SmartAccountProtocol.GetAccountIdFromKeyHash(key.KeyHash));
                Assert.AreSequenceEqual(expected, key.VerificationScript);
                Assert.AreSequenceEqual(expected, contract.Script);
                Assert.AreSequenceEqual(new[] { ContractParameterType.ByteArray }, contract.ParameterList);
            }
        }

        [TestMethod]
        public void DiscoveryQueriesGetProtocolInfoAndGetAccountMatchContractState()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            Array proto = (Array)InvokeReadOnly(snapshot, settings, "getProtocolInfo");
            Assert.AreEqual(9, proto.Count);
            Assert.AreEqual((BigInteger)1, proto[0].GetInteger());
            Assert.AreEqual((BigInteger)settings.Network, proto[1].GetInteger());
            Assert.AreSequenceEqual(NativeContract.SmartAccount.Hash.ToArray(), proto[3].GetSpan().ToArray());
            Assert.AreSequenceEqual(SmartAccountProtocol.ProfileDigestBytes, proto[4].GetSpan().ToArray());
            Assert.AreEqual((BigInteger)0, proto[5].GetInteger());
            Array statuses = (Array)proto[6];
            Assert.AreEqual(7, statuses.Count);
            Assert.AreEqual((BigInteger)1, ((Array)statuses[3])[1].GetInteger()); // scheme 04 = Active
            Assert.AreEqual((BigInteger)0, ((Array)statuses[6])[1].GetInteger()); // scheme 07 = Reserved
            Assert.AreEqual((BigInteger)100_000, proto[7].GetInteger());
            Assert.AreEqual((BigInteger)32768, proto[8].GetInteger());
        }

        [TestMethod]
        public void RegisteredSingleKeyTransactionsFromSdkExecuteWithoutResendingTheKey()
        {
            using var vector = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllBytes(
                System.IO.Path.Combine(AppContext.BaseDirectory, "sa-registered-key.json")));
            var root = vector.RootElement;
            byte[] Field(string name) => Convert.FromHexString(root.GetProperty(name).GetString()!);
            var settings = SaSettings with { Network = root.GetProperty("networkMagic").GetUInt32() };
            var snapshot = CreateSnapshot(settings);
            var id = Field("accountId");
            var kh = Field("keyHash");
            var proxy = Field("receivingAddress");
            var script = SmartAccountProtocol.CreateProxyScript(new UInt160(id));
            var execution = new Neo.Json.JObject();
            var payer = new UInt160(proxy);
            var recipient = new UInt160(Field("recipient"));
            Assert.AreNotEqual(payer, recipient);
            const long initialBalance = 50_00000000, paymentAmount = 1_00000000;
            MintGas(snapshot, settings, payer, initialBalance);
            var paid = BigInteger.Zero;
            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "getKey", kh).IsNull);
            var cases = new[] { ("opening", 1u, 5266), ("payment", 2u, 3313),
                ("rotation", 3u, 3313), ("rotatedPayment", 4u, 67) };
            foreach (var (name, height, length) in cases)
            {
                var tx = Field(name).AsSerializable<Transaction>();
                Assert.AreSequenceEqual(Field(name + "Hash"), tx.Hash.ToArray());
                var witness = tx.Witnesses.Single();
                Assert.AreSequenceEqual(script, witness.VerificationScript.ToArray());
                Assert.AreSequenceEqual(proxy, tx.Signers.Single().Account.ToArray());
                Assert.AreEqual(WitnessScope.CalledByEntry, tx.Signers.Single().Scopes);
                Assert.HasCount(length, witness.InvocationScript.ToArray());
                Assert.IsTrue(SmartAccountProtocol.TryReadSingleDataPush(witness.InvocationScript, Witness.MaxInvocationScript, out var proof));
                Assert.AreEqual(height == 1 ? SmartAccountProtocol.ProofTagBootstrap : SmartAccountProtocol.ProofTagSingle, proof.Span[0]);
                Assert.AreEqual(VerifyResult.Succeed, tx.Verify(settings, snapshot, new TransactionVerificationContext(), []), name);
                if (height == 1 || height == 3)
                    Assert.IsTrue(InvokeReadOnly(snapshot, settings, "getKey", height == 1 ? kh : Field("newKeyHash")).IsNull);
                using var app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(height), settings, tx.SystemFee);
                app.LoadScript(tx.Script);
                Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
                Assert.AreEqual(height is 1 or 3 ? 1 : 0, app.Notifications.Count(n => n.EventName == SmartAccountProtocol.EventKeyRegistered));
                Assert.AreEqual(height == 1 ? 1 : 0, app.Notifications.Count(n => n.EventName == SmartAccountProtocol.EventAccountCreated));
                Assert.AreEqual(height == 3 ? 1 : 0, app.Notifications.Count(n => n.EventName == SmartAccountProtocol.EventCustodyRotated));
                app.SnapshotCache.Commit();
                var transfers = app.Notifications.Where(n => n.ScriptHash == NativeContract.GAS.Hash && n.EventName == "Transfer").ToArray();
                if (height is 2 or 4)
                {
                    Assert.HasCount(1, transfers);
                    Assert.AreSequenceEqual(proxy, transfers[0].State[0].GetSpan().ToArray());
                    Assert.AreSequenceEqual(recipient.ToArray(), transfers[0].State[1].GetSpan().ToArray());
                    Assert.AreEqual((BigInteger)paymentAmount, transfers[0].State[2].GetInteger());
                    paid += paymentAmount;
                }
                else Assert.IsEmpty(transfers);
                Assert.AreEqual(paid, NativeContract.GAS.BalanceOf(snapshot, recipient));
                Assert.AreEqual(initialBalance - paid, NativeContract.GAS.BalanceOf(snapshot, payer));
                var rotated = height >= 3;
                var currentHash = rotated ? Field("newKeyHash") : kh;
                var scheme = rotated ? SignatureScheme.Secp256r1Sha256 : SignatureScheme.MlDsa65;
                var key = (Array)InvokeReadOnly(snapshot, settings, "getKey", currentHash);
                Assert.AreEqual((BigInteger)scheme, key[0].GetInteger());
                Assert.AreSequenceEqual(Field(rotated ? "newPublicKey" : "publicKey"), key[1].GetSpan().ToArray());
                var state = (Array)InvokeReadOnly(snapshot, settings, "getAccount", id);
                Assert.IsTrue(state[0].GetBoolean());
                Assert.AreEqual((BigInteger)scheme, state[1].GetInteger());
                Assert.AreSequenceEqual(currentHash, state[2].GetSpan().ToArray());
                Assert.AreEqual(BigInteger.Zero, state[3].GetInteger());
                Assert.AreEqual((BigInteger)(rotated ? 2 : 1), state[4].GetInteger());
                Assert.AreEqual(BigInteger.Zero, state[5].GetInteger());
                var address = InvokeReadOnly(snapshot, settings, "getAccountAddress", id);
                Assert.AreSequenceEqual(proxy, address.GetSpan().ToArray());
                if (height == 1 || height == 3)
                {
                    execution[rotated ? "rotatedAccount" : "originalAccount"] = state.ToJson();
                    execution[rotated ? "rotatedKey" : "originalKey"] = key.ToJson();
                }
                if (height == 1)
                {
                    var protocol = (Array)InvokeReadOnly(snapshot, settings, "getProtocolInfo");
                    execution["protocol"] = protocol.ToJson();
                    execution["genesisHash"] = new UInt256(protocol[2].GetSpan()).ToString();
                    execution["proxy"] = address.ToJson();
                    execution["openingLog"] = OpeningLog(tx, app);
                }
                if (height == 3)
                {
                    var original = (Array)InvokeReadOnly(snapshot, settings, "getKey", kh);
                    Assert.AreSequenceEqual(Field("publicKey"), original[1].GetSpan().ToArray());
                    var previous = Field("payment").AsSerializable<Transaction>();
                    Assert.IsFalse(previous.VerifyWitnesses(settings, snapshot, previous.NetworkFee));
                }
            }
            var exportPath = Environment.GetEnvironmentVariable("EXPORT_SMARTACCOUNT_EXECUTION_PATH");
            if (!string.IsNullOrEmpty(exportPath))
                System.IO.File.WriteAllText(exportPath, execution.ToString(true) + "\n");
            else
            {
                var path = System.IO.Path.Combine(AppContext.BaseDirectory, "sa-registered-execution.json");
                Assert.IsTrue(System.Text.Json.Nodes.JsonNode.DeepEquals(
                    System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllBytes(path)),
                    System.Text.Json.Nodes.JsonNode.Parse(execution.ToString())), "Native execution fixture changed");
            }
        }

        // Preserve native stack-item encoding. Only the application-log envelope is constructed here.
        private static Neo.Json.JObject OpeningLog(Transaction tx, ApplicationEngine app)
        {
            Neo.Json.JArray notifications = [];
            foreach (var notification in app.Notifications)
            {
                notifications.Add(new Neo.Json.JObject
                {
                    ["contract"] = notification.ScriptHash.ToString(),
                    ["eventname"] = notification.EventName,
                    ["state"] = notification.State.ToJson()
                });
            }
            Neo.Json.JArray executions = [new Neo.Json.JObject
            {
                ["trigger"] = app.Trigger.ToString(),
                ["vmstate"] = app.State.ToString(),
                ["notifications"] = notifications
            }];
            return new Neo.Json.JObject { ["txid"] = tx.Hash.ToString(), ["executions"] = executions };
        }

        [TestMethod]
        public void WalletOriginScriptActivatesDailyKeyInOneTransaction()
        {
            var settings = SaSettings with { Network = 860833102 };
            var snapshot = CreateSnapshot(settings);
            using var vector = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllBytes(
                System.IO.Path.Combine(AppContext.BaseDirectory, "sa-origin-v1.json")));
            byte[] Field(string name) => Convert.FromHexString(vector.RootElement.GetProperty(name).GetString()!);
            var origin = TestSignerKey.CreateMlDsa65(Field("testOriginSeed"));
            Assert.AreSequenceEqual(Field("originKeyHash"), origin.KeyHash);
            Assert.AreSequenceEqual(Field("proxyWireHex"), origin.ProxyAddress.ToArray());
            var tx = new Transaction
            {
                Version = 0, Nonce = 1, ValidUntilBlock = 12,
                SystemFee = 1_000_000_000, NetworkFee = 60_000_000, Attributes = [],
                Signers = [new Signer { Account = origin.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = Field("scriptHex"), Witnesses = []
            };
            var digest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                origin.AccountId, 0UL, 0UL, tx.Hash.GetSpan());
            var proof = BuildBootstrapProofBlob(origin.SchemeId, origin.PublicKey, origin.Sign(digest));
            tx.Witnesses = [new Witness { InvocationScript = PushMinimal(proof), VerificationScript = origin.ProxyScript }];
            Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, tx.NetworkFee));
            using var app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(1), settings, tx.SystemFee);
            app.LoadScript(tx.Script);
            Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
            app.SnapshotCache.Commit();
            var state = (Array)InvokeReadOnly(snapshot, settings, "getAccount", origin.AccountId.ToArray());
            Assert.IsTrue(state[0].GetBoolean());
            Assert.AreEqual((BigInteger)SignatureScheme.Secp256r1Sha256, state[1].GetInteger());
            Assert.AreSequenceEqual(Field("dailyKeyHash"), state[2].GetSpan().ToArray());
            Assert.AreEqual((BigInteger)2, state[4].GetInteger());
            Assert.AreSequenceEqual(Field("proxyWireHex"),
                InvokeReadOnly(snapshot, settings, "getAccountAddress", origin.AccountId.ToArray()).GetSpan().ToArray());
        }

        private static void AssertOpeningLiveness(ProtocolSettings settings, DataCache snapshot, Transaction tx,
            UInt160 accountId, int slot, byte tag, bool registered)
        {
            using var app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot.CloneCache(), MakeBlock(1), settings, 1_000_000_000);
            bool IsLive(bool oracle) => NativeContract.SmartAccount.IsProxyWitnessLiveInSnapshot(app, tx, oracle, slot, accountId);
            long before = app.FeeConsumed;
            Assert.IsFalse(app.TryGetProxyWitnessCache(slot, accountId, 0, 0, tag, out _));
            Assert.IsTrue(IsLive(oracle: false));
            Assert.IsTrue(app.TryGetProxyWitnessCache(slot, accountId, 0, 0, tag, out bool valid));
            Assert.IsTrue(valid);
            // An earlier successful check cannot substitute for the Oracle's control record.
            Assert.AreEqual(registered, IsLive(oracle: true));
            Assert.IsTrue(IsLive(oracle: false));
            if (registered)
            {
                var key = StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixAccountControl, accountId);
                var item = app.SnapshotCache.GetAndChange(key);
                var control = SmartAccountRecordCodec.DecodeControl(item.Value);
                control.AuthorityEpoch++;
                item.Value = SmartAccountRecordCodec.EncodeControl(control);
                Assert.IsFalse(IsLive(oracle: false));
                // Keep the reverse index in the isolated copy. The identity is still occupied.
                app.SnapshotCache.Delete(key);
                Assert.IsTrue(SmartAccount.AccountExists(app.SnapshotCache, accountId));
                Assert.IsFalse(IsLive(oracle: false));
            }
            Assert.AreEqual(before, app.FeeConsumed);
        }

        [TestMethod]
        public void BootstrapAccountPlusTrailingCompoundCallExecutesAtomicallyAndPreservesWitnessScope()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x21);
            var sponsor = TestSignerKey.CreateEcdsa(0x99);

            // Compound script: bootstrapAccount(accountId) FOLLOWED BY arbitrary System.Runtime.CheckWitness(proxyAddress)
            byte[] compoundScript;
            using (ScriptBuilder sb = new())
            {
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "bootstrapAccount", CallFlags.All, key.AccountId.ToArray());
                sb.EmitPush(key.ProxyAddress.ToArray());
                sb.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness);
                sb.Emit(OpCode.ASSERT);
                compoundScript = sb.ToArray();
            }

            BootstrapAccountOnChain(snapshot, settings, sponsor);
            var tx = new Transaction
            {
                Version = 0,
                Nonce = 7,
                SystemFee = 0,
                NetworkFee = 60_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers =
                [
                    new Signer { Account = sponsor.ProxyAddress, Scopes = WitnessScope.None },
                    new Signer { Account = key.ProxyAddress, Scopes = WitnessScope.CalledByEntry }
                ],
                Script = compoundScript,
                Witnesses = []
            };
            byte[] dsatx0 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, key.AccountId, 0UL, 0UL, tx.Hash.GetSpan());
            byte[] bootstrapProof = BuildBootstrapProofBlob(key.SchemeId, key.PublicKey, key.Sign(dsatx0));
            tx.Witnesses =
            [
                PaymentWitness(sponsor, settings, tx),
                new Witness { InvocationScript = PushMinimal(bootstrapProof), VerificationScript = key.ProxyScript }
            ];

            // Verify TriggerType.Verification passes!
            Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 60_000_000));
            AssertOpeningLiveness(settings, snapshot, tx, key.AccountId, 1, SmartAccountProtocol.ProofTagBootstrap, registered: false);

            // Execute TriggerType.Application with the compound script!
            using (ApplicationEngine app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(1), settings, 1_000_000_000))
            {
                app.LoadScript(compoundScript);
                Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
                app.SnapshotCache.Commit();
            }

            // Read account state in one single getAccount call
            AssertOpeningLiveness(settings, snapshot, tx, key.AccountId, 1, SmartAccountProtocol.ProofTagBootstrap, registered: true);
            Array state = (Array)InvokeReadOnly(snapshot, settings, "getAccount", key.AccountId.ToArray());
            Assert.AreEqual(10, state.Count);
            Assert.IsTrue(state[0].GetBoolean());
            Assert.AreEqual((BigInteger)SignatureScheme.MlDsa65, state[1].GetInteger());
            Assert.AreSequenceEqual(key.KeyHash, state[2].GetSpan().ToArray());
            Assert.AreEqual((BigInteger)0, state[3].GetInteger()); // ModeSingleKey
            Assert.AreEqual((BigInteger)1, state[4].GetInteger()); // Epoch 1
            Assert.AreEqual((BigInteger)0, state[5].GetInteger()); // RosterGen 0

            // Subsequent daily single-key transaction using compact tag 0x00 (3,313 B invocation)
            byte[] dailyScript;
            using (ScriptBuilder sb = new())
            {
                sb.EmitPush(key.ProxyAddress.ToArray());
                sb.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness);
                sb.Emit(OpCode.ASSERT);
                dailyScript = sb.ToArray();
            }
            var txDaily = new Transaction
            {
                Version = 0,
                Nonce = 8,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = key.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = dailyScript,
                Witnesses = []
            };
            byte[] dsatx1 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, key.AccountId, 1UL, 0UL, txDaily.Hash.GetSpan());
            byte[] singleProof = BuildSingleProofBlob(key.Sign(dsatx1));
            txDaily.Witnesses = [new Witness { InvocationScript = PushMinimal(singleProof), VerificationScript = key.ProxyScript }];
            Assert.HasCount(3313, txDaily.Witnesses[0].InvocationScript.ToArray());
            Assert.IsTrue(txDaily.VerifyWitnesses(settings, snapshot, 50_000_000));

            using (ApplicationEngine app2 = ApplicationEngine.Create(TriggerType.Application, txDaily, snapshot, MakeBlock(2), settings, 1_000_000_000))
            {
                app2.LoadScript(dailyScript);
                Assert.AreEqual(VMState.HALT, app2.Execute(), app2.FaultException?.ToString());
            }

            // Re-running bootstrap with same tx on an existing account fails Application & Verification
            Assert.IsFalse(tx.VerifyWitnesses(settings, snapshot, 60_000_000));
            using ApplicationEngine appDup = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(3), settings, 1_000_000_000);
            appDup.LoadScript(compoundScript);
            Assert.AreEqual(VMState.FAULT, appDup.Execute());
        }

        [TestMethod]
        public void BootstrapApplicationReverificationRejectsForgedBypass()
        {
            // Even if tx.Signers does not put proxy witness properly verified, Application bootstrapAccount refuses to write!
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x25);
            var attacker = TestSignerKey.CreateEcdsa(0x88);

            byte[] bootstrapPrefix = SmartAccountProtocol.BuildBootstrapPrefixScript(key.AccountId);
            var tx = new Transaction
            {
                Version = 0,
                Nonce = 99,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = key.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = bootstrapPrefix,
                Witnesses = []
            };
            // Invalid signature signed with wrong digest (epoch 1 instead of 0)
            byte[] badDigest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, key.AccountId, 1UL, 0UL, tx.Hash.GetSpan());
            byte[] badProof = BuildBootstrapProofBlob(key.SchemeId, key.PublicKey, key.Sign(badDigest));
            tx.Witnesses = [new Witness { InvocationScript = PushMinimal(badProof), VerificationScript = key.ProxyScript }];

            using ApplicationEngine app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(1), settings, 1_000_000_000);
            app.LoadScript(bootstrapPrefix);
            Assert.AreEqual(VMState.FAULT, app.Execute());
        }

        [TestMethod]
        public void NonZeroHardforkActivationBlockPersistAndDispatchSucceedsAtExactHsa()
        {
            ProtocolSettings settings = TestProtocolSettings.Default with
            {
                Hardforks = TestProtocolSettings.Default.Hardforks.SetItem(Hardfork.HF_PostQuantum, 1),
            };
            DataCache snapshot = TestBlockchain.GetTestSnapshotCache();
            Assert.AreEqual(0u, NativeContract.Ledger.CurrentIndex(snapshot));
            Assert.IsNull(NativeContract.ContractManagement.GetContract(snapshot, NativeContract.SmartAccount.Hash));

            // 1. Run real NativeOnPersist for activation block 1 (while Ledger.CurrentIndex is still 0!)
            Block block1 = MakeBlock(1);
            byte[] onPersistScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitSysCall(ApplicationEngine.System_Contract_NativeOnPersist);
                onPersistScript = sb.ToArray();
            }
            using (ApplicationEngine onPersist = ApplicationEngine.Create(TriggerType.OnPersist, null, snapshot, block1, settings, 10_000_000_000))
            {
                onPersist.LoadScript(onPersistScript);
                Assert.AreEqual(VMState.HALT, onPersist.Execute(), onPersist.FaultException?.ToString());
                onPersist.SnapshotCache.Commit();
            }
            Assert.IsNotNull(NativeContract.ContractManagement.GetContract(snapshot, NativeContract.SmartAccount.Hash));
            Assert.AreEqual(0u, NativeContract.Ledger.CurrentIndex(snapshot));

            // 2. Application calls to SmartAccount during block 1 (while CurrentIndex == 0, PersistingBlock.Index == 1) MUST HALT!
            var key = TestSignerKey.CreateMlDsa65(0x61);
            byte[] appCallScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "getProtocolInfo");
                sb.Emit(OpCode.DROP);
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "registerKey", (BigInteger)key.SchemeId, key.PublicKey);
                appCallScript = sb.ToArray();
            }
            using (ApplicationEngine appBlock1 = ApplicationEngine.Create(TriggerType.Application, null, snapshot, block1, settings, 10_000_000_000))
            {
                appBlock1.LoadScript(appCallScript);
                Assert.AreEqual(VMState.HALT, appBlock1.Execute(), appBlock1.FaultException?.ToString());
                Assert.AreSequenceEqual(key.KeyHash, appBlock1.ResultStack.Pop().GetSpan().ToArray());
                appBlock1.SnapshotCache.Commit();
            }

            // Read-only RPC simulation at tip 0 (PersistingBlock == null, NextBlockIndex == 1 == H_SA) MUST ALSO HALT!
            byte[] readInfoScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "getProtocolInfo");
                readInfoScript = sb.ToArray();
            }
            using (ApplicationEngine rpcAtTip0 = ApplicationEngine.Create(TriggerType.Application, null, snapshot, null, settings, 100_000_000))
            {
                rpcAtTip0.LoadScript(readInfoScript);
                Assert.AreEqual(VMState.HALT, rpcAtTip0.Execute(), rpcAtTip0.FaultException?.ToString());
                var infoTuple = (Neo.VM.Types.Array)rpcAtTip0.ResultStack.Pop();
                Assert.AreEqual(1, (int)infoTuple[5].GetInteger()); // activationHeight == 1
                Assert.HasCount(9, infoTuple);
            }

            // Advance beyond the activation block.
            byte[] postPersistScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitSysCall(ApplicationEngine.System_Contract_NativePostPersist);
                postPersistScript = sb.ToArray();
            }
            using (ApplicationEngine postPersist = ApplicationEngine.Create(TriggerType.PostPersist, null, snapshot, block1, settings, 10_000_000_000))
            {
                postPersist.LoadScript(postPersistScript);
                Assert.AreEqual(VMState.HALT, postPersist.Execute(), postPersist.FaultException?.ToString());
                postPersist.SnapshotCache.Commit();
            }
            Assert.AreEqual(1u, NativeContract.Ledger.CurrentIndex(snapshot));

            Assert.IsTrue(settings.IsSmartAccountEnabled(2));
        }

        [TestMethod]
        public void PreActivationRpcSimulationAtHsaMinusOnePreservesCryptoLibMethodOffsets()
        {
            ProtocolSettings settings = TestProtocolSettings.Default with
            {
                Hardforks = TestProtocolSettings.Default.Hardforks.SetItem(Hardfork.HF_PostQuantum, 5),
            };
            DataCache snapshot = TestBlockchain.GetTestSnapshotCache();

            byte[] onPersistScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitSysCall(ApplicationEngine.System_Contract_NativeOnPersist);
                onPersistScript = sb.ToArray();
            }
            byte[] postPersistScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitSysCall(ApplicationEngine.System_Contract_NativePostPersist);
                postPersistScript = sb.ToArray();
            }

            // Persist blocks 1..4 (pre-HF_PostQuantum) so Ledger.CurrentIndex == 4 and NextBlockIndex == 5 == H_SA,
            // while SnapshotCache still holds the pre-HF_PostQuantum CryptoLib NEF/Manifest (before block 5 OnPersist runs).
            for (uint h = 1; h <= 4; h++)
            {
                Block b = MakeBlock(h);
                using (ApplicationEngine onP = ApplicationEngine.Create(TriggerType.OnPersist, null, snapshot, b, settings, 10_000_000_000))
                {
                    onP.LoadScript(onPersistScript);
                    Assert.AreEqual(VMState.HALT, onP.Execute(), onP.FaultException?.ToString());
                    onP.SnapshotCache.Commit();
                }
                using (ApplicationEngine postP = ApplicationEngine.Create(TriggerType.PostPersist, null, snapshot, b, settings, 10_000_000_000))
                {
                    postP.LoadScript(postPersistScript);
                    Assert.AreEqual(VMState.HALT, postP.Execute(), postP.FaultException?.ToString());
                    postP.SnapshotCache.Commit();
                }
            }
            Assert.AreEqual(4u, NativeContract.Ledger.CurrentIndex(snapshot));

            var ecKey = TestSignerKey.CreateEcdsa(0x5A, SignatureScheme.Secp256r1Sha256);
            byte[] rawMsg = "pre-activation-rpc-offset-check"u8.ToArray();
            byte[] msgDigest = System.Security.Cryptography.SHA256.HashData(rawMsg);
            byte[] validSig = ecKey.Sign(msgDigest);
            byte[] badSig = (byte[])validSig.Clone();
            badSig[0] ^= 0x01;

            // Read-only RPC simulation at tip 4 (PersistingBlock == null, NextBlockIndex == 5 == H_SA):
            // CryptoLib.verifyWithECDsa sits alphabetically AFTER getSchemeStatus/verifyByKeyHash/verifyWithScheme
            // and MUST dispatch to its exact pre-HF_PostQuantum NEF offset without shifting!
            byte[] BuildVerifyEcdsaScript(byte[] sig)
            {
                using var sb = new ScriptBuilder();
                sb.EmitDynamicCall(
                    NativeContract.CryptoLib.Hash,
                    "verifyWithECDsa",
                    rawMsg,
                    ecKey.PublicKey,
                    sig,
                    (BigInteger)(byte)NamedCurveHash.secp256r1SHA256);
                return sb.ToArray();
            }

            using (ApplicationEngine rpcValid = ApplicationEngine.Create(TriggerType.Application, null, snapshot, null, settings, 100_000_000))
            {
                rpcValid.LoadScript(BuildVerifyEcdsaScript(validSig));
                Assert.AreEqual(VMState.HALT, rpcValid.Execute(), rpcValid.FaultException?.ToString());
                Assert.IsTrue(rpcValid.ResultStack.Pop().GetBoolean());
            }
            using (ApplicationEngine rpcInvalid = ApplicationEngine.Create(TriggerType.Application, null, snapshot, null, settings, 100_000_000))
            {
                rpcInvalid.LoadScript(BuildVerifyEcdsaScript(badSig));
                Assert.AreEqual(VMState.HALT, rpcInvalid.Execute(), rpcInvalid.FaultException?.ToString());
                Assert.IsFalse(rpcInvalid.ResultStack.Pop().GetBoolean());
            }

            // Persist block 5 OnPersist + PostPersist -> HF_PostQuantum activates CryptoLib PQ methods & SmartAccount
            Block block5 = MakeBlock(5);
            using (ApplicationEngine onP5 = ApplicationEngine.Create(TriggerType.OnPersist, null, snapshot, block5, settings, 10_000_000_000))
            {
                onP5.LoadScript(onPersistScript);
                Assert.AreEqual(VMState.HALT, onP5.Execute(), onP5.FaultException?.ToString());
                onP5.SnapshotCache.Commit();
            }
            using (ApplicationEngine postP5 = ApplicationEngine.Create(TriggerType.PostPersist, null, snapshot, block5, settings, 10_000_000_000))
            {
                postP5.LoadScript(postPersistScript);
                Assert.AreEqual(VMState.HALT, postP5.Execute(), postP5.FaultException?.ToString());
                postP5.SnapshotCache.Commit();
            }

            // Post-activation RPC simulation (PersistingBlock == null) dispatches both verifyWithECDsa and verifyByKeyHash cleanly
            RegisterKeyOnChain(snapshot, settings, ecKey, blockIndex: 5);
            using (ApplicationEngine rpcPost = ApplicationEngine.Create(TriggerType.Application, null, snapshot, null, settings, 100_000_000))
            {
                using var sb = new ScriptBuilder();
                sb.EmitDynamicCall(
                    NativeContract.CryptoLib.Hash,
                    "verifyWithECDsa",
                    rawMsg,
                    ecKey.PublicKey,
                    validSig,
                    (BigInteger)(byte)NamedCurveHash.secp256r1SHA256);
                sb.EmitDynamicCall(
                    NativeContract.CryptoLib.Hash,
                    "verifyByKeyHash",
                    msgDigest,
                    ecKey.KeyHash,
                    validSig);
                rpcPost.LoadScript(sb.ToArray());
                Assert.AreEqual(VMState.HALT, rpcPost.Execute(), rpcPost.FaultException?.ToString());
                Assert.IsTrue(rpcPost.ResultStack.Pop().GetBoolean());
                Assert.IsTrue(rpcPost.ResultStack.Pop().GetBoolean());
            }
        }

        [TestMethod]
        public void DirectThresholdGenesis0x04InitializesMode1AtomicallyAndEnforcesRules()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            var k1 = TestSignerKey.CreateMlDsa65(0x31);
            var k2 = TestSignerKey.CreateEcdsa(0x32);
            var k3 = TestSignerKey.CreateEcdsa(0x33, SignatureScheme.Secp256k1Sha256);
            var roster = new[] { k1, k2, k3 }.OrderBy(k => k.KeyHash, System.Collections.Generic.Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))).ToArray();
            byte[][] sortedHashes = roster.Select(k => k.KeyHash).ToArray();
            UInt160 accountId = SmartAccountProtocol.ComputeThresholdGenesisAccountId(2, sortedHashes, out byte[] genesisRid);
            byte[] proxyScript = SmartAccountProtocol.CreateProxyScript(accountId);
            UInt160 proxyAddress = proxyScript.ToScriptHash();
            MintGas(snapshot, settings, proxyAddress, 200_00000000);

            // Same-transaction compound script: bootstrapAccount(accountId) + setGuardians(authProof=[])
            byte[] compoundScript;
            using (ScriptBuilder sb = new())
            {
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "bootstrapAccount", CallFlags.All, accountId.ToArray());
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "setGuardians", CallFlags.All,
                    accountId.ToArray(), (BigInteger)100, (BigInteger)2, MembersParam(sortedHashes), System.Array.Empty<byte>());
                compoundScript = sb.ToArray();
            }

            var tx = new Transaction
            {
                Version = 0,
                Nonce = 301,
                SystemFee = 60_000_000,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer { Account = proxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = compoundScript,
                Witnesses = [],
            };
            byte[] dsatx0 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, accountId, 0UL, 0UL, tx.Hash.GetSpan());
            byte[] thGenesisProof = BuildThresholdBootstrapProofBlob(2, roster, [(roster[0], roster[0].Sign(dsatx0)), (roster[1], roster[1].Sign(dsatx0))]);
            tx.Witnesses = [new Witness { InvocationScript = PushMinimal(thGenesisProof), VerificationScript = proxyScript }];

            AssertOpeningLiveness(settings, snapshot, tx, accountId, 0, SmartAccountProtocol.ProofTagBootstrapThreshold, registered: false);
            Assert.AreEqual(VerifyResult.Succeed, tx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));
            Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 50_000_000));
            using (ApplicationEngine app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(1), settings, 1_000_000_000))
            {
                app.LoadScript(compoundScript);
                Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
                var events = app.Notifications.Where(n => n.ScriptHash == NativeContract.SmartAccount.Hash).ToArray();
                Assert.AreSequenceEqual(new[]
                {
                    SmartAccountProtocol.EventKeyRegistered, SmartAccountProtocol.EventKeyRegistered,
                    SmartAccountProtocol.EventKeyRegistered, SmartAccountProtocol.EventAccountCreated,
                    SmartAccountProtocol.EventThresholdApplied, SmartAccountProtocol.EventGuardiansUpdated
                }, events.Select(n => n.EventName).ToArray());
                for (int i = 0; i < roster.Length; i++)
                {
                    Assert.AreSequenceEqual(roster[i].KeyHash, events[i].State[0].GetSpan().ToArray());
                    Assert.AreEqual((BigInteger)roster[i].SchemeId, events[i].State[1].GetInteger());
                }
                var applied = events[roster.Length + 1].State;
                Assert.AreSequenceEqual(accountId.ToArray(), applied[0].GetSpan().ToArray());
                Assert.HasCount(32, genesisRid);
                Assert.AreSequenceEqual(genesisRid, applied[1].GetSpan().ToArray());
                Assert.AreEqual(BigInteger.One, applied[2].GetInteger());
                Assert.AreEqual(BigInteger.One, applied[3].GetInteger());
                Assert.AreEqual((BigInteger)2, applied[4].GetInteger());
                app.SnapshotCache.Commit();
            }

            // Starts immediately in ModeThreshold (epoch=1, rosterGen=1) with 0 waiting delay!
            AssertOpeningLiveness(settings, snapshot, tx, accountId, 0, SmartAccountProtocol.ProofTagBootstrapThreshold, registered: true);
            Array acct = (Array)InvokeReadOnly(snapshot, settings, "getAccount", accountId.ToArray());
            Assert.IsTrue(acct[0].GetBoolean());
            Assert.AreEqual((BigInteger)1, acct[3].GetInteger()); // ModeThreshold
            Assert.AreEqual((BigInteger)1, acct[4].GetInteger()); // Epoch 1
            Assert.AreEqual((BigInteger)1, acct[5].GetInteger()); // RosterGen 1
            Assert.AreEqual((BigInteger)2, acct[6].GetInteger()); // M=2

            // Next tx: ModeThreshold spend 0x02 succeeds; 0x00 single-key MUST fail; unsigned CalculateNetworkFee succeeds!
            byte[] checkScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitPush(proxyAddress.ToArray());
                sb.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness);
                sb.Emit(OpCode.ASSERT);
                checkScript = sb.ToArray();
            }
            var spendTx = new Transaction
            {
                Version = 0,
                Nonce = 302,
                SystemFee = 0,
                NetworkFee = 60_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer { Account = proxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = checkScript,
                Witnesses = [new Witness { InvocationScript = ReadOnlyMemory<byte>.Empty, VerificationScript = proxyScript }],
            };
            long Quote(DataCache state) => Neo.Wallets.Helper.CalculateNetworkFee(spendTx, state, settings);
            long estimatedFee = Quote(snapshot);
            byte[] dsatx11 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, accountId, 1UL, 1UL, spendTx.Hash.GetSpan());
            byte[] proof02 = BuildThresholdProofBlob(roster, [(roster[0], roster[0].Sign(dsatx11)), (roster[2], roster[2].Sign(dsatx11))]);
            spendTx.Witnesses[0].InvocationScript = PushMinimal(proof02);
            Assert.IsTrue(spendTx.VerifyWitnesses(settings, snapshot, 60_000_000));

            // Retiring keys remain usable for existing accounts. Once retired, only the two ECDSA members can sign.
            var mixed = PushMinimal(BuildThresholdProofBlob(roster, [(k1, k1.Sign(dsatx11)), (k2, k2.Sign(dsatx11))]));
            var classic = PushMinimal(BuildThresholdProofBlob(roster, [(k2, k2.Sign(dsatx11)), (k3, k3.Sign(dsatx11))]));
            try
            {
                CryptoLib.SchemeStatusOverride = sid => sid == k1.SchemeId ? SignatureSchemeStatus.Retiring : null;
                spendTx.Witnesses[0].InvocationScript = mixed;
                Assert.AreEqual(estimatedFee, Quote(snapshot));
                spendTx.Witnesses[0].InvocationScript = ReadOnlyMemory<byte>.Empty;
                Assert.AreEqual(estimatedFee, Quote(snapshot));

                CryptoLib.SchemeStatusOverride = sid => sid == k1.SchemeId ? SignatureSchemeStatus.ReservedOrInactive : null;
                spendTx.Witnesses[0].InvocationScript = mixed;
                Assert.ThrowsExactly<ArgumentException>(() => Quote(snapshot));
                spendTx.Witnesses[0].InvocationScript = classic;
                Assert.IsTrue(spendTx.VerifyWitnesses(settings, snapshot, spendTx.NetworkFee));
                long eligibleFee = Quote(snapshot);
                Assert.IsGreaterThan(eligibleFee, estimatedFee);
                spendTx.Witnesses[0].InvocationScript = ReadOnlyMemory<byte>.Empty;
                Assert.AreEqual(eligibleFee, Quote(snapshot));

                var keySlot = StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixKeyRegistry, k1.KeyHash);
                var missing = snapshot.CloneCache();
                missing.Delete(keySlot);
                Assert.ThrowsExactly<ArgumentException>(() => Quote(missing));
                var malformed = snapshot.CloneCache();
                malformed.GetAndChange(keySlot).Value = new byte[] { k1.SchemeId };
                Assert.ThrowsExactly<FormatException>(() => Quote(malformed));

                CryptoLib.SchemeStatusOverride = sid => sid == k1.SchemeId || sid == k2.SchemeId
                    ? SignatureSchemeStatus.ReservedOrInactive : null;
                Assert.ThrowsExactly<ArgumentException>(() => Quote(snapshot));
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = null;
            }

            // Single-key 0x00 proof MUST fail on threshold-genesis account
            spendTx.Witnesses[0].InvocationScript = PushMinimal(BuildSingleProofBlob(roster[0].Sign(dsatx11)));
            Assert.IsFalse(spendTx.VerifyWitnesses(settings, snapshot, 60_000_000));

            // 10-of-10 ML-DSA-65 direct Threshold Genesis fits inside 67,072 B witness & 1.5 GAS!
            var tenKeys = Enumerable.Range(1, 10)
                .Select(i => TestSignerKey.CreateMlDsa65((byte)(0xA0 + i)))
                .OrderBy(k => k.KeyHash, System.Collections.Generic.Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b)))
                .ToArray();
            UInt160 acc10 = SmartAccountProtocol.ComputeThresholdGenesisAccountId(10, tenKeys.Select(k => k.KeyHash).ToArray(), out _);
            byte[] proxy10Script = SmartAccountProtocol.CreateProxyScript(acc10);
            UInt160 proxy10Addr = proxy10Script.ToScriptHash();
            MintGas(snapshot, settings, proxy10Addr, 300_00000000);
            var tx10 = new Transaction
            {
                Version = 0,
                Nonce = 303,
                SystemFee = 50_000_000,
                NetworkFee = 150_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer { Account = proxy10Addr, Scopes = WitnessScope.CalledByEntry }],
                Script = SmartAccountProtocol.BuildBootstrapPrefixScript(acc10),
                Witnesses = [],
            };
            byte[] d10 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, acc10, 0UL, 0UL, tx10.Hash.GetSpan());
            byte[] p10 = BuildThresholdBootstrapProofBlob(10, tenKeys, tenKeys.Select(k => (k, k.Sign(d10))).ToArray());
            Assert.HasCount(52625, p10);
            tx10.Witnesses = [new Witness { InvocationScript = PushMinimal(p10), VerificationScript = proxy10Script }];
            Assert.IsGreaterThan(80_000_000L, Neo.Wallets.Helper.CalculateNetworkFee(tx10, snapshot, settings));
            Assert.IsTrue(tx10.VerifyWitnesses(settings, snapshot, 150_000_000));

            // Negative: Retiring scheme rejected at Threshold Genesis; wrong accountId, wrong PopCount, unsorted roster, 9-of-10 SLH-DSA rejected
            CryptoLib.SchemeStatusOverride = sid => sid == SignatureScheme.Secp256k1Sha256 ? SignatureSchemeStatus.Retiring : null;
            try
            {
                Assert.IsFalse(tx.VerifyWitnesses(settings, CreateSnapshot(settings), 60_000_000));
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = null;
            }
            Assert.ThrowsExactly<FormatException>(() => SmartAccountProtocol.ComputeThresholdGenesisAccountId(2, [sortedHashes[1], sortedHashes[0]], out _));
            byte[] badMaskProof = (byte[])thGenesisProof.Clone();
            badMaskProof[3 + 1 + roster[0].PublicKey.Length + 1 + roster[1].PublicKey.Length + 1 + roster[2].PublicKey.Length] ^= 0x04; // PopCount 3 != M=2
            var badMaskTx = new Transaction
            {
                Version = 0, Nonce = 304, SystemFee = 0, NetworkFee = 50_000_000, ValidUntilBlock = 50, Attributes = [],
                Signers = [new Signer { Account = proxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = SmartAccountProtocol.BuildBootstrapPrefixScript(accountId),
                Witnesses = [new Witness { InvocationScript = PushMinimal(badMaskProof), VerificationScript = proxyScript }],
            };
            Assert.IsFalse(badMaskTx.VerifyWitnesses(settings, CreateSnapshot(settings), 60_000_000));

            // Wrong derived accountId for Threshold Genesis fails both VerifyStateIndependent & VerifyWitnesses
            UInt160 wrongAcc = new(Enumerable.Repeat((byte)0x99, 20).ToArray());
            byte[] wrongProxy = SmartAccountProtocol.CreateProxyScript(wrongAcc);
            var wrongIdTx = new Transaction
            {
                Version = 0, Nonce = 305, SystemFee = 0, NetworkFee = 50_000_000, ValidUntilBlock = 50, Attributes = [],
                Signers = [new Signer { Account = wrongProxy.ToScriptHash(), Scopes = WitnessScope.CalledByEntry }],
                Script = SmartAccountProtocol.BuildBootstrapPrefixScript(wrongAcc),
                Witnesses = [new Witness { InvocationScript = PushMinimal(thGenesisProof), VerificationScript = wrongProxy }],
            };
            Assert.AreEqual(VerifyResult.Invalid, wrongIdTx.VerifyStateIndependent(settings));
            Assert.IsFalse(wrongIdTx.VerifyWitnesses(settings, CreateSnapshot(settings), 60_000_000));

            // 9-of-10 SLH-DSA-SHA2-128s Threshold Genesis violates 67,072 B witness expressibility -> rejected even with Active status override
            var slh10 = Enumerable.Range(1, 10)
                .Select(i => TestSignerKey.CreateSlhDsa128s((byte)(0xB0 + i)))
                .OrderBy(k => k.KeyHash, Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b)))
                .ToArray();
            UInt160 slhAcc9 = SmartAccountProtocol.ComputeThresholdGenesisAccountId(9, slh10.Select(k => k.KeyHash).ToArray(), out _);
            byte[] slhProxy9 = SmartAccountProtocol.CreateProxyScript(slhAcc9);
            CryptoLib.SchemeStatusOverride = sid => sid == SignatureScheme.SlhDsaSha2128s ? SignatureSchemeStatus.Active : null;
            try
            {
                var slhTx9 = new Transaction
                {
                    Version = 0, Nonce = 306, SystemFee = 0, NetworkFee = 50_000_000, ValidUntilBlock = 50, Attributes = [],
                    Signers = [new Signer { Account = slhProxy9.ToScriptHash(), Scopes = WitnessScope.CalledByEntry }],
                    Script = SmartAccountProtocol.BuildBootstrapPrefixScript(slhAcc9),
                    Witnesses = [new Witness { InvocationScript = PushMinimal(BuildThresholdBootstrapProofBlob(9, slh10, [])), VerificationScript = slhProxy9 }],
                };
                Assert.IsFalse(slhTx9.VerifyWitnesses(settings, CreateSnapshot(settings), 60_000_000));
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = null;
            }
        }

        [TestMethod]
        public void SponsoredWitnessFirstGovernanceAndNativeNeoInteropWorkEndToEnd()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var user = TestSignerKey.CreateMlDsa65(0x71);
            var sponsor = TestSignerKey.CreateEcdsa(0x72);
            var agent = TestSignerKey.CreateMlDsa65(0x73);
            var rotated = TestSignerKey.CreateMlDsa65(0x74);
            var validatorKey = TestSignerKey.CreateEcdsa(0x75).PublicKey;
            BootstrapAccountOnChain(snapshot, settings, user, blockIndex: 1);
            RegisterKeyOnChain(snapshot, settings, agent, blockIndex: 1);
            RegisterKeyOnChain(snapshot, settings, rotated, blockIndex: 1);
            BootstrapAccountOnChain(snapshot, settings, sponsor);
            MintGas(snapshot, settings, sponsor.ProxyAddress, 500_00000000);
            // Proxy holds ZERO GAS initially; sponsor funds GAS, and we also mint NEO (integer asset) to proxy to test NEO.Vote + passive GAS claim!
            using (ApplicationEngine neoMint = ApplicationEngine.Create(TriggerType.All, null, snapshot, persistingBlock: MakeBlock(1), settings: settings, gas: 10_000_000_000))
            {
                neoMint.LoadScript(System.Array.Empty<byte>());
                NativeContract.NEO.Mint(neoMint, user.ProxyAddress, 100, false).GetAwaiter().GetResult();
                neoMint.SnapshotCache.Commit();
            }

            // 1. Sponsored Witness-First governance (authProof = [] empty) across grantSessionKey + proposeThreshold + rotateCustody!
            byte[] govScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "grantSessionKey", CallFlags.All,
                    user.AccountId.ToArray(), agent.KeyHash, (BigInteger)SmartAccountProtocol.SessionScopeDirectContract,
                    NativeContract.GAS.Hash.ToArray(), (BigInteger)1000, (BigInteger)20_000_000, (BigInteger)200, System.Array.Empty<byte>());
                sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, "proposeThreshold", CallFlags.All,
                    user.AccountId.ToArray(), (BigInteger)200, (BigInteger)2, MembersParam(
                        new[] { user.KeyHash, agent.KeyHash }.OrderBy(h => h, System.Collections.Generic.Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))).ToArray()),
                    System.Array.Empty<byte>());
                govScript = sb.ToArray();
            }
            var govTx = new Transaction
            {
                Version = 0,
                Nonce = 401,
                SystemFee = 50_000_000,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers =
                [
                    new Signer { Account = sponsor.ProxyAddress, Scopes = WitnessScope.None },
                    new Signer { Account = user.ProxyAddress, Scopes = WitnessScope.CalledByEntry }
                ],
                Script = govScript,
                Witnesses = [],
            };
            govTx.Witnesses =
            [
                PaymentWitness(sponsor, settings, govTx),
                new Witness { InvocationScript = PushMinimal(BuildSingleProofBlob(user.Sign(SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, user.AccountId, 1UL, 0UL, govTx.Hash.GetSpan())))), VerificationScript = user.ProxyScript },
            ];
            Assert.IsTrue(govTx.VerifyWitnesses(settings, snapshot, 50_000_000));
            using (ApplicationEngine govApp = ApplicationEngine.Create(TriggerType.Application, govTx, snapshot, MakeBlock(2), settings, 1_000_000_000))
            {
                govApp.LoadScript(govScript);
                Assert.AreEqual(VMState.HALT, govApp.Execute(), govApp.FaultException?.ToString());
                govApp.SnapshotCache.Commit();
            }

            // 2. Native NEO governance registerCandidate + NEO.Vote + NEO.Transfer (passive GAS claim) & invokescript RPC live-witness check
            byte[] voteScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitDynamicCall(NativeContract.NEO.Hash, "vote", CallFlags.All, user.ProxyAddress.ToArray(), null);
                sb.Emit(OpCode.ASSERT);
                sb.EmitDynamicCall(NativeContract.NEO.Hash, "transfer", CallFlags.All, user.ProxyAddress.ToArray(), user.ProxyAddress.ToArray(), (BigInteger)10, null);
                sb.Emit(OpCode.ASSERT);
                voteScript = sb.ToArray();
            }
            var voteTx = new Transaction
            {
                Version = 0,
                Nonce = 402,
                SystemFee = 10_000_000,
                NetworkFee = 40_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = user.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = voteScript,
                Witnesses = [new Witness { InvocationScript = ReadOnlyMemory<byte>.Empty, VerificationScript = user.ProxyScript }],
            };
            // RPC invokescript unsigned dry-run works with empty InvocationScript; populated invalid witness fails live check!
            using (ApplicationEngine dryRun = ApplicationEngine.Create(TriggerType.Application, voteTx, snapshot.CloneCache(), persistingBlock: null, settings: settings, gas: 100_000_000))
            {
                dryRun.LoadScript(voteScript);
                Assert.AreEqual(VMState.HALT, dryRun.Execute(), dryRun.FaultException?.ToString());
            }
            voteTx.Witnesses[0].InvocationScript = PushMinimal(BuildSingleProofBlob(new byte[3309])); // corrupted signature
            using (ApplicationEngine badLive = ApplicationEngine.Create(TriggerType.Application, voteTx, snapshot.CloneCache(), persistingBlock: null, settings: settings, gas: 100_000_000))
            {
                badLive.LoadScript(voteScript);
                Assert.AreEqual(VMState.FAULT, badLive.Execute());
            }

            // Valid witness executes NEO.Vote + NEO.Transfer in block 3
            voteTx.Witnesses[0].InvocationScript = PushMinimal(BuildSingleProofBlob(user.Sign(
                SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, user.AccountId, 1UL, 0UL, voteTx.Hash.GetSpan()))));
            Assert.IsTrue(voteTx.VerifyWitnesses(settings, snapshot, 40_000_000));
            using (ApplicationEngine voteApp = ApplicationEngine.Create(TriggerType.Application, voteTx, snapshot, MakeBlock(3), settings, 1_000_000_000))
            {
                voteApp.LoadScript(voteScript);
                Assert.AreEqual(VMState.HALT, voteApp.Execute(), voteApp.FaultException?.ToString());
                Assert.IsGreaterThan(BigInteger.Zero, NativeContract.GAS.BalanceOf(voteApp.SnapshotCache, user.ProxyAddress));
                voteApp.SnapshotCache.Commit();
            }

            // 3. Recovery initiated via Guardians uses RecoveryWindowBlocks (explicitly decoupled from ThresholdWindowBlocks)
            byte[][] guards = new[] { user.KeyHash, agent.KeyHash }.OrderBy(h => h, System.Collections.Generic.Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))).ToArray();
            using (ApplicationEngine sg = InvokeNative(snapshot, settings, "setGuardians", persistingBlock: MakeBlock(3),
                args: [user.AccountId.ToArray(), (BigInteger)200, (BigInteger)1, MembersParam(guards),
                    BuildSingleProofBlob(user.Sign(SmartAccountProtocol.ComputeAdminDigest(
                        settings.Network, NativeContract.SmartAccount.Hash, user.AccountId, 1UL, 0UL,
                        SmartAccountProtocol.AdminActionSetGuardians,
                        SmartAccountProtocol.ComputeSetGuardiansPayloadHash(200, 0UL, 1, guards))))]))
            {
                Assert.AreEqual(VMState.HALT, sg.State, sg.FaultException?.ToString());
                sg.SnapshotCache.Commit();
            }
            byte[] irRid = SmartAccountProtocol.ComputeGuardianDigest(
                settings.Network, NativeContract.SmartAccount.Hash, user.AccountId, 1UL, 1UL,
                SmartAccountProtocol.GuardianActionInitiateRecovery,
                SmartAccountProtocol.ComputeInitiateRecoveryPayloadHash(rotated.SchemeId, rotated.KeyHash, 200));
            using (ApplicationEngine ir = InvokeNative(snapshot, settings, "initiateRecovery", persistingBlock: MakeBlock(3),
                args: [user.AccountId.ToArray(), (BigInteger)rotated.SchemeId, rotated.KeyHash, (BigInteger)200,
                    BuildThresholdProofBlob(guards.SequenceEqual(new[] { user.KeyHash, agent.KeyHash }) ? [user, agent] : [agent, user], [(user, user.Sign(irRid))])]))
            {
                Assert.AreEqual(VMState.HALT, ir.State, ir.FaultException?.ToString());
                Array rec = (Array)InvokeReadOnly(ir.SnapshotCache, settings, "getRecovery", user.AccountId.ToArray());
                Array pending = (Array)rec[3];
                BigInteger readyH = pending[3].GetInteger();
                BigInteger endH = pending[4].GetInteger();
                Assert.IsGreaterThanOrEqualTo((BigInteger)SmartAccountProtocol.RecoveryWindowBlocks, endH - readyH);
            }
        }
    }
}
