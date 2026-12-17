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
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native
{
    [TestClass]
    public partial class UT_AccountWitness
    {
        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void WalletSignsOneProofWithTheOriginalScript(bool registered)
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            var signer = TestSignerKey.CreateEcdsa(0x41);
            var key = new Neo.Wallets.KeyPair(Enumerable.Repeat((byte)0x41, 32).ToArray());
            Neo.Wallets.NEP6.NEP6Wallet CreateWallet(ProtocolSettings network, Neo.Wallets.KeyPair signingKey)
            {
                var result = new Neo.Wallets.NEP6.NEP6Wallet(System.IO.Path.GetRandomFileName(), string.Empty, network);
                result.CreateAccount(Contract.Create([ContractParameterType.ByteArray], signer.ProxyScript), signingKey);
                return result;
            }
            var wallet = CreateWallet(settings, key);
            MintGas(snapshot, settings, signer.ProxyAddress, 10_00000000);
            if (registered)
                BootstrapAccountOnChain(snapshot, settings, signer);
            var tx = new Transaction
            {
                Version = 0, Nonce = 42, ValidUntilBlock = 100,
                SystemFee = 0, NetworkFee = 50_000_000, Attributes = [],
                Signers = [new Signer { Account = signer.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = registered ? new byte[] { (byte)OpCode.PUSH1 }
                    : SmartAccountProtocol.BuildBootstrapPrefixScript(signer.AccountId),
                Witnesses = []
            };
            var context = new ContractParametersContext(snapshot, tx, settings.Network);
            var disabled = CreateWallet(settings with { Hardforks = settings.Hardforks.Remove(Hardfork.HF_Iara) }, key);
            Assert.IsFalse(disabled.Sign(context));
            var otherKey = new Neo.Wallets.KeyPair(Enumerable.Repeat((byte)0x42, 32).ToArray());
            Assert.IsFalse(CreateWallet(settings, otherKey).Sign(context));
            Assert.IsFalse(context.Completed);
            var previousStatus = CryptoLib.SchemeStatusOverride;
            try
            {
                CryptoLib.SchemeStatusOverride = id => id == key.SchemeId ? SignatureSchemeStatus.ReservedOrInactive : null;
                Assert.IsFalse(wallet.Sign(context));
                Assert.IsFalse(context.Completed);
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = previousStatus;
            }
            Assert.IsTrue(wallet.Sign(context));
            Assert.IsTrue(context.Completed);
            tx.Witnesses = context.GetWitnesses();
            Assert.AreSequenceEqual(signer.ProxyScript, tx.Witnesses[0].VerificationScript.ToArray());
            Assert.HasCount(registered ? 67 : 101, tx.Witnesses[0].InvocationScript.ToArray());
            Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 50_000_000));
        }

        private static Transaction MakePaymentTx(TestSignerKey signerKey, ProtocolSettings settings, uint nonce = 42)
        {
            var tx = new Transaction
            {
                Version = 0,
                Nonce = nonce,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = signerKey.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.PUSH1 },
                Witnesses = []
            };
            tx.Witnesses = [PaymentWitness(signerKey, settings, tx)];
            return tx;
        }

        private static (TestSignerKey Founder, List<TestSignerKey> Roster) SetupThresholdAccount(
            DataCache snap, ProtocolSettings ps, byte m, List<TestSignerKey> members)
        {
            var founder = members[0];
            BootstrapAccountOnChain(snap, ps, founder, blockIndex: 2);
            for (int idx = 1; idx < members.Count; idx++)
                RegisterKeyOnChain(snap, ps, members[idx], blockIndex: 2);

            var sorted = members.OrderBy(k => k.KeyHash, Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b))).ToList();
            byte[][] hashes = sorted.Select(k => k.KeyHash).ToArray();
            byte[] propPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(500, m, hashes);
            byte[] propDigest = SmartAccountProtocol.ComputeAdminDigest(ps.Network, NativeContract.SmartAccount.Hash,
                founder.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionProposeThreshold, propPayload);
            using (ApplicationEngine prop = InvokeNative(snap, ps, "proposeThreshold", persistingBlock: MakeBlock(3),
                args: [founder.AccountId.ToArray(), (BigInteger)500, (BigInteger)m, MembersParam(hashes), BuildSingleProofBlob(founder.Sign(propDigest))]))
            {
                Assert.AreEqual(VMState.HALT, prop.State, prop.FaultException?.ToString());
                prop.SnapshotCache.Commit();
            }
            using (ApplicationEngine app = InvokeNative(snap, ps, "applyThreshold",
                persistingBlock: MakeBlock(3 + SmartAccountProtocol.ThresholdDelayBlocks),
                args: [founder.AccountId.ToArray()]))
            {
                Assert.AreEqual(VMState.HALT, app.State, app.FaultException?.ToString());
                app.SnapshotCache.Commit();
            }
            return (founder, sorted);
        }

        [TestMethod]
        public void BlockChecksRegisteredPaymentsAgainstCommittedParentAndCombinedFees()
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x47);
            BootstrapAccountOnChain(snapshot, settings, key);
            var first = MakePaymentTx(key, settings, 20);
            var second = MakePaymentTx(key, settings, 21);
            var height = NativeContract.Ledger.CurrentIndex(snapshot) + 1;
            var parent = NativeContract.Ledger.CurrentHash(snapshot);
            Block Candidate(params Transaction[] transactions)
            {
                var block = MakeBlock(height);
                block.Header.PrevHash = parent;
                block.Transactions = transactions;
                block.Header.MerkleRoot = Neo.Cryptography.MerkleTree.ComputeRoot(
                    transactions.Select(tx => tx.Hash).ToArray());
                return block;
            }

            var pair = Candidate(first, second);
            Assert.IsTrue(pair.RequiresTransactionChecks(settings));
            MintGas(snapshot, settings, key.ProxyAddress, first.NetworkFee + second.NetworkFee - 1);
            Assert.IsTrue(Candidate(first).VerifyTransactionsAgainstParent(settings, snapshot));
            Assert.IsFalse(pair.VerifyTransactionsAgainstParent(settings, snapshot));
            MintGas(snapshot, settings, key.ProxyAddress, 1);
            Assert.IsTrue(pair.VerifyTransactionsAgainstParent(settings, snapshot));
            var imported = pair.ToArray().AsSerializable<Block>();
            Assert.IsTrue(imported.VerifyTransactionsAgainstParent(settings, snapshot));
            Assert.AreEqual(pair.Hash, imported.Hash);
            Assert.AreEqual(InventoryType.Block, ((IInventory)imported).InventoryType);
            static byte[] UnsignedBytes(IVerifiable verifiable)
            {
                using var stream = new System.IO.MemoryStream();
                using var writer = new System.IO.BinaryWriter(stream);
                verifiable.SerializeUnsigned(writer);
                writer.Flush();
                return stream.ToArray();
            }
            Assert.AreSequenceEqual(UnsignedBytes(imported.Header), UnsignedBytes(imported));
            var wrongParent = Candidate(first);
            wrongParent.Header.PrevHash = new UInt256(Enumerable.Repeat((byte)0x55, 32).ToArray());
            Assert.IsFalse(wrongParent.VerifyTransactionsAgainstParent(settings, snapshot));
            var duplicate = Candidate(first, first);
            Assert.IsFalse(duplicate.VerifyTransactionsAgainstParent(settings, snapshot));
            Assert.ThrowsExactly<FormatException>(() => duplicate.ToArray().AsSerializable<Block>());
            var wrongRoot = Candidate(first);
            wrongRoot.Header.MerkleRoot = UInt256.Zero;
            Assert.IsFalse(wrongRoot.VerifyTransactionsAgainstParent(settings, snapshot));
            Assert.ThrowsExactly<FormatException>(() => wrongRoot.ToArray().AsSerializable<Block>());
            var later = Candidate(first);
            later.Header.Index++;
            Assert.IsFalse(later.VerifyTransactionsAgainstParent(settings, snapshot));
            Assert.IsFalse(pair.VerifyTransactionsAgainstParent(settings with { Hardforks = settings.Hardforks.Remove(Hardfork.HF_Iara) }, snapshot));
        }

        [TestMethod]
        public void MlDsa65RegisteredPaymentUsesOnlyOneProof()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x41);
            MintGas(snapshot, settings, key.ProxyAddress, 10_00000000);
            BootstrapAccountOnChain(snapshot, settings, key);
            Assert.HasCount(60, key.ProxyScript);

            Transaction tx = MakePaymentTx(key, settings);
            Assert.HasCount(3313, tx.Witnesses[0].InvocationScript.ToArray());
            Assert.AreEqual(VerifyResult.Succeed, tx.Verify(settings, snapshot, new TransactionVerificationContext(), []));
            Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 50_000_000));

            var parent = NativeContract.Ledger.CurrentIndex(snapshot);
            var factor = NativeContract.Policy.GetExecFeeFactor(settings, snapshot, parent);
            bool TryPrice(out long fee) => Neo.SmartContract.Helper.TrySumDeterministicWitnessMinimumFees(
                tx, settings, snapshot, parent, checked(parent + 1), factor, [key.ProxyAddress], out fee);
            Assert.IsTrue(TryPrice(out long minimum));
            Assert.IsGreaterThan(0L, minimum);
            tx.Witnesses[0].InvocationScript = ReadOnlyMemory<byte>.Empty;
            Assert.IsFalse(TryPrice(out long invalidFee));
            Assert.AreEqual(0L, invalidFee);
            Assert.AreEqual(VerifyResult.Invalid, tx.VerifyStateDependent(settings, snapshot, new(), []));
            Assert.IsFalse(tx.VerifyWitness(settings, snapshot, key.ProxyAddress, tx.Witnesses[0], tx.NetworkFee, out long charged));
            Assert.AreEqual(0L, charged);
        }

        [TestMethod]
        public void MinimumFeeDiscardsPartialSumForInvalidTraditionalTemplates()
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            var key = new Neo.Wallets.KeyPair(Enumerable.Repeat((byte)0x52, 32).ToArray());
            var single = new Witness { VerificationScript = Contract.CreateSignatureRedeemScript(key.PublicKey) };
            var multi = new Witness { VerificationScript = Contract.CreateMultiSigRedeemScript(1, [key.PublicKey]) };
            var tx = new Transaction
            {
                Signers = [new Signer { Account = single.ScriptHash }, new Signer { Account = multi.ScriptHash }],
                Script = new byte[] { (byte)OpCode.PUSH1 },
                Attributes = [],
                Witnesses = [single, multi],
                ValidUntilBlock = 100
            };
            var parent = NativeContract.Ledger.CurrentIndex(snapshot);
            var factor = NativeContract.Policy.GetExecFeeFactor(settings, snapshot, parent);
            bool TryPrice(out long fee) => Neo.SmartContract.Helper.TrySumDeterministicWitnessMinimumFees(
                tx, settings, snapshot, parent, checked(parent + 1), factor, [single.ScriptHash, multi.ScriptHash], out fee);
            Assert.IsFalse(TryPrice(out long empty));
            Assert.AreEqual(0L, empty);
            single.InvocationScript = PushMinimal(Neo.Wallets.Helper.Sign(tx, key, settings.Network));
            Assert.IsFalse(TryPrice(out long partial));
            Assert.AreEqual(0L, partial);
            multi.InvocationScript = single.InvocationScript;
            Assert.IsTrue(TryPrice(out long complete));
            Assert.IsGreaterThan(0L, complete);
        }

        [TestMethod]
        public void OpeningAndPaymentUseTheSameProxyAtTheActivationBoundary()
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x32);
            var tx = MakePaymentTx(key, settings);
            Assert.IsFalse(tx.VerifyWitnesses(settings, snapshot, 50_000_000));
            BootstrapAccountOnChain(snapshot, settings, key);
            Assert.IsFalse(tx.VerifyWitnesses(settings, snapshot, 33_423_881));
            Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 33_423_882));
            Assert.IsFalse(tx.VerifyWitnesses(settings with { Hardforks = settings.Hardforks.Remove(Hardfork.HF_Iara) }, snapshot, 50_000_000));
            Assert.IsFalse(tx.VerifyWitnesses(settings with { Hardforks = settings.Hardforks.SetItem(Hardfork.HF_Iara, 2) }, snapshot, 50_000_000));
            Assert.IsTrue(tx.VerifyWitnesses(settings with { Hardforks = settings.Hardforks.SetItem(Hardfork.HF_Iara, 1) }, snapshot, 50_000_000));
        }

        [TestMethod]
        public void ReservedSlhDsa07RejectedAtLaunchAndVerifiedWhenOverrideActive()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var slhKey = TestSignerKey.CreateSlhDsa128s(0x71);
            MintGas(snapshot, settings, slhKey.ProxyAddress, 10_00000000);

            // Launch default: scheme 07 is Reserved (0)
            Transaction tx = MakePaymentTx(slhKey, settings);
            Assert.HasCount(7860, tx.Witnesses[0].InvocationScript.ToArray());
            Assert.IsFalse(tx.VerifyWitnesses(settings, snapshot, 50_000_000));

            // Simulate post-hardfork activation via test override seam
            try
            {
                CryptoLib.SchemeStatusOverride = sid => sid == SignatureScheme.SlhDsaSha2128s ? SignatureSchemeStatus.Active : null;
                BootstrapAccountOnChain(snapshot, settings, slhKey);
                Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 50_000_000));
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = null;
            }
        }

        [TestMethod]
        public void RetiringSchemeStillVerifiesForMigration()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x72);
            MintGas(snapshot, settings, key.ProxyAddress, 10_00000000);
            BootstrapAccountOnChain(snapshot, settings, key);
            Transaction tx = MakePaymentTx(key, settings);

            try
            {
                CryptoLib.SchemeStatusOverride = sid => sid == SignatureScheme.MlDsa65 ? SignatureSchemeStatus.Retiring : null;
                Assert.AreEqual(VerifyResult.Succeed, tx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));
                Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 50_000_000));

                CryptoLib.SchemeStatusOverride = sid => sid == SignatureScheme.MlDsa65 ? SignatureSchemeStatus.ReservedOrInactive : null;
            Assert.AreNotEqual(VerifyResult.Succeed, tx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));
                Assert.IsFalse(tx.VerifyWitnesses(settings, snapshot, 50_000_000));
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = null;
            }
        }

        [TestMethod]
        public void CanonicalLowSEcdsaEnforcedForSecp256r1AndSecp256k1()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            var r1Order = Org.BouncyCastle.Asn1.Nist.NistNamedCurves.GetByName("P-256").N;
            var k1Order = Org.BouncyCastle.Asn1.Sec.SecNamedCurves.GetByName("secp256k1").N;

            foreach (var (sid, order) in new[] {
                (SignatureScheme.Secp256r1Sha256, r1Order),
                (SignatureScheme.Secp256k1Sha256, k1Order)
            })
            {
                var key = TestSignerKey.CreateEcdsa(0x49, sid);
                BootstrapAccountOnChain(snapshot, settings, key);
                Transaction tx = MakePaymentTx(key, settings);
                Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 10_000_000));

                byte[] digest = SingleDigest(key, settings, tx);
                byte[] lowSSig = key.Sign(digest);
                Assert.IsTrue(CryptoLib.VerifySchemeSignature(sid, digest, key.PublicKey, lowSSig));

                // Flip s -> n - s (malleable high-S signature) -> MUST reject!
                var sLow = new Org.BouncyCastle.Math.BigInteger(1, lowSSig, 32, 32);
                byte[] sHighBytes = order.Subtract(sLow).ToByteArrayUnsigned();
                byte[] highSSig = new byte[64];
                Buffer.BlockCopy(lowSSig, 0, highSSig, 0, 32);
                Buffer.BlockCopy(sHighBytes, 0, highSSig, 64 - sHighBytes.Length, sHighBytes.Length);

                Assert.IsFalse(CryptoLib.VerifySchemeSignature(sid, digest, key.PublicKey, highSSig));
                tx.Witnesses[0].InvocationScript = PushMinimal(BuildSingleProofBlob(highSSig));
                Assert.IsFalse(tx.VerifyWitnesses(settings, snapshot, 10_000_000));
            }
        }

        [TestMethod]
        public void NonTransactionContainersAndUndeployedSmartAccountEnforceCeilingsAndWalletFeeSizing()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            // 1. Non-Transaction IVerifiable (ExtensiblePayload) with > 1,024 B witness MUST fail even post-activation
            var mlKey = TestSignerKey.CreateMlDsa65(0x61);
            var payload = new ExtensiblePayload
            {
                Category = "dBFT",
                ValidBlockStart = 0,
                ValidBlockEnd = 100,
                Sender = mlKey.ProxyAddress,
                Data = new byte[] { 0x01 },
                Witness = new Witness
                {
                    InvocationScript = new byte[1025],
                    VerificationScript = mlKey.ProxyScript
                }
            };
            Assert.IsFalse(payload.VerifyWitnesses(settings, snapshot, 50_000_000));

            // 2. Block Header with > 1,024 B witness fails Block.Verify
            Block oversizedHeaderBlock = MakeBlock(1);
            oversizedHeaderBlock.Header.Witness = new Witness
            {
                InvocationScript = new byte[1025],
                VerificationScript = new byte[] { (byte)OpCode.PUSH1 }
            };
            Assert.IsFalse(oversizedHeaderBlock.Verify(settings, snapshot));

            // 3. Undeployed SmartAccount (simulating H_SA > 0 at height H_SA - 1) rejects proxy witness cleanly
            DataCache preSaSnapshot = CreateSnapshot(settings);
            preSaSnapshot.DeleteContract(NativeContract.SmartAccount.Hash);
            var txProxy = new Transaction
            {
                Version = 0,
                Nonce = 99,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = mlKey.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.PUSH1 },
                Witnesses = [new Witness
                {
                    InvocationScript = PushMinimal(BuildBootstrapProofBlob(mlKey.SchemeId, mlKey.PublicKey, new byte[3309])),
                    VerificationScript = mlKey.ProxyScript
                }]
            };
            Assert.AreEqual(VerifyResult.OverSize, txProxy.VerifyStateDependent(settings, preSaSnapshot, new TransactionVerificationContext(), []));
            Assert.IsFalse(txProxy.VerifyWitnesses(settings, preSaSnapshot, 50_000_000));

            // A new wallet supplies the full opening proof for its first fee quote.
            var walletKp = new Neo.Wallets.KeyPair(Enumerable.Repeat((byte)0x62, 32).ToArray(), SignatureScheme.MlDsa65);
            Contract walletContract = Neo.Wallets.Helper.CreateWalletContract(walletKp.SchemeId, walletKp.PublicKeyBytes);
            Assert.HasCount(1, walletContract.ParameterList);
            byte[] sizedInv = PushMinimal(BuildBootstrapProofBlob(walletKp.SchemeId, walletKp.PublicKeyBytes, new byte[3309]));
            var txSized = new Transaction
            {
                Version = 0,
                Nonce = 101,
                SystemFee = 0,
                NetworkFee = 0,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = walletContract.ScriptHash, Scopes = WitnessScope.CalledByEntry }],
                Script = SmartAccountProtocol.BuildBootstrapPrefixScript(SmartAccountProtocol.GetAccountIdFromKeyHash(walletKp.KeyHash)),
                Witnesses = [new Witness { InvocationScript = sizedInv, VerificationScript = walletContract.Script }]
            };
            long calcFee = Neo.Wallets.Helper.CalculateNetworkFee(txSized, snapshot, settings);
            Assert.IsGreaterThan(33_423_882L + 5_266L * 1000L, calcFee);

            // 5. Wallet.CalculateNetworkFee caps witness execution strictly at MaxVerificationGas (30 GAS) without subtracting byte fee:
            //    a witness burning exactly (MaxVerificationGas - opcodeFee) succeeds on-chain at quoted NetworkFee = MaxVerificationGas + byteFee,
            //    while 1 datoshi more throws ArgumentException and fails VerifyStateDependent even with NetworkFee above the cap.
            static byte[] MakeBurnScript(long datoshi)
            {
                using var sb = new ScriptBuilder();
                sb.EmitPush(datoshi).EmitSysCall(ApplicationEngine.System_Runtime_BurnGas).Emit(OpCode.PUSHT);
                return sb.ToArray();
            }
            static Transaction MakeCustomWitnessTx(byte[] verif) => new()
            {
                Version = 0,
                Nonce = 202,
                SystemFee = 0,
                NetworkFee = 0,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = verif.ToScriptHash(), Scopes = WitnessScope.None }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [new Witness { InvocationScript = ReadOnlyMemory<byte>.Empty, VerificationScript = verif }]
            };
            long cap = Helper.MaxVerificationGas;
            // Use a PUSHINT64-sized probe so its opcode encoding matches the boundary script.
            const long probeBurn = 2_500_000_000L;
            Transaction probe = MakeCustomWitnessTx(MakeBurnScript(probeBurn));
            Assert.IsTrue(probe.VerifyWitness(settings, snapshot, probe.Sender, probe.Witnesses[0], cap, out long probeTotal));
            long opcodeFee = probeTotal - probeBurn;

            Transaction boundary = MakeCustomWitnessTx(MakeBurnScript(cap - opcodeFee));
            long byteFee = boundary.Size * NativeContract.Policy.GetFeePerByte(snapshot);
            MintGas(snapshot, settings, boundary.Sender, 100_00000000);
            long quotedBoundary = Neo.Wallets.Helper.CalculateNetworkFee(boundary, snapshot, settings);
            Assert.AreEqual(cap + byteFee, quotedBoundary);
            boundary.NetworkFee = quotedBoundary;
            Assert.AreEqual(VerifyResult.Succeed, boundary.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));

            Transaction overCap = MakeCustomWitnessTx(MakeBurnScript(cap - opcodeFee + 1));
            MintGas(snapshot, settings, overCap.Sender, 100_00000000);
            Assert.ThrowsExactly<ArgumentException>(() => Neo.Wallets.Helper.CalculateNetworkFee(overCap, snapshot, settings));
            overCap.NetworkFee = cap + 1_000_000;
            Assert.AreEqual(VerifyResult.Invalid, overCap.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));
        }

        [TestMethod]
        public void EcdsaScalarSignatureBoundsAndBlockVerificationFlagsStayFailClosed()
        {
            // 1. Out-of-range ECDSA scalars (0, n, n + 1) are rejected across both KeyPair constructors for 01 and 02
            foreach ((byte sid, Neo.Cryptography.ECC.ECCurve curve) in new[]
            {
                (SignatureScheme.Secp256r1Sha256, Neo.Cryptography.ECC.ECCurve.Secp256r1),
                (SignatureScheme.Secp256k1Sha256, Neo.Cryptography.ECC.ECCurve.Secp256k1),
            })
            {
                byte[] zero32 = new byte[32];
                byte[] nBytes = curve.BouncyCastleDomainParams.N.ToByteArrayUnsigned();
                byte[] n32 = new byte[32];
                Buffer.BlockCopy(nBytes, 0, n32, 32 - nBytes.Length, nBytes.Length);
                byte[] nPlusOneBytes = curve.BouncyCastleDomainParams.N.Add(Org.BouncyCastle.Math.BigInteger.One).ToByteArrayUnsigned();
                byte[] nPlusOne32 = new byte[32];
                Buffer.BlockCopy(nPlusOneBytes, 0, nPlusOne32, 32 - nPlusOneBytes.Length, nPlusOneBytes.Length);

                foreach (byte[] badScalar in new[] { zero32, n32, nPlusOne32 })
                {
                    Assert.ThrowsExactly<ArgumentException>(() => new Neo.Wallets.KeyPair(badScalar, sid));
                    var legacyDummy = new Neo.Wallets.KeyPair(badScalar, curve);
                    Assert.ThrowsExactly<ArgumentException>(() => legacyDummy.Sign(new byte[32]));
                }

                // NormalizeLowSEcdsa rejects r/s == 0 or >= n and invalid scheme IDs, and normalizes s = n - 1 -> 1
                byte[] badZeroSig = new byte[64];
                Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => CryptoLib.NormalizeLowSEcdsa(sid, badZeroSig));

                byte[] overOrderSig = new byte[64];
                overOrderSig[31] = 1;
                Buffer.BlockCopy(n32, 0, overOrderSig, 32, 32);
                Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => CryptoLib.NormalizeLowSEcdsa(sid, overOrderSig));

                byte[] highSSig = new byte[64];
                highSSig[31] = 1;
                byte[] nMinusOne = curve.BouncyCastleDomainParams.N.Subtract(Org.BouncyCastle.Math.BigInteger.One).ToByteArrayUnsigned();
                Buffer.BlockCopy(nMinusOne, 0, highSSig, 64 - nMinusOne.Length, nMinusOne.Length);
                byte[] normalized = CryptoLib.NormalizeLowSEcdsa(sid, highSSig);
                Assert.AreEqual((byte)1, normalized[63]);
                for (int i = 32; i < 63; i++) Assert.AreEqual((byte)0, normalized[i]);
            }

            Assert.ThrowsExactly<ArgumentException>(() => CryptoLib.NormalizeLowSEcdsa(SignatureScheme.MlDsa65, new byte[64]));

            // 2. CryptoLib.verifyByKeyHash rejects wrong-length signature BEFORE charging 262,144 ML-DSA CPU units
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var mlKey = TestSignerKey.CreateMlDsa65(0x71);
            RegisterKeyOnChain(snapshot, settings, mlKey);

            byte[] checkWrongSigLenScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitPush(new byte[10]);
                sb.EmitPush(mlKey.KeyHash);
                sb.EmitPush(new byte[32]);
                sb.EmitPush(3);
                sb.Emit(OpCode.PACK);
                sb.EmitPush((int)CallFlags.ReadOnly);
                sb.EmitPush("verifyByKeyHash");
                sb.EmitPush(NativeContract.CryptoLib.Hash.GetSpan().ToArray());
                sb.EmitSysCall(ApplicationEngine.System_Contract_Call);
                checkWrongSigLenScript = sb.ToArray();
            }
            using (ApplicationEngine eng = ApplicationEngine.Create(TriggerType.Application, null, snapshot, MakeBlock(2), settings, 100_000_000))
            {
                eng.LoadScript(checkWrongSigLenScript);
                Assert.AreEqual(VMState.HALT, eng.Execute());
                Assert.IsFalse(eng.ResultStack.Pop().GetBoolean());
                // Must NOT charge 262,144 * 30 = 7,864,320 datoshi for ML-DSA-65 on malformed signature length!
                Assert.IsLessThan(3_000_000L, eng.FeeConsumed);
            }

            // Short proxy proofs also require transaction checks.
            var ecK1 = TestSignerKey.CreateEcdsa(0x72, SignatureScheme.Secp256k1Sha256);
            var txK1 = new Transaction
            {
                Version = 0,
                Nonce = 1,
                SystemFee = 0,
                NetworkFee = 10_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer { Account = ecK1.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [new Witness
                {
                    InvocationScript = PushMinimal(BuildSingleProofBlob(new byte[64])),
                    VerificationScript = ecK1.ProxyScript,
                }],
            };
            Assert.IsLessThanOrEqualTo(Witness.LegacyMaxInvocationScript, txK1.Witnesses[0].InvocationScript.Length);
            Block blockA = MakeBlock(2);
            blockA.Transactions = [txK1];
            Assert.IsTrue(blockA.RequiresTransactionChecks(settings));

            var ecTrackB = TestSignerKey.CreateEcdsa(0x73);
            var txTrackB = new Transaction
            {
                Version = 0,
                Nonce = 2,
                SystemFee = 0,
                NetworkFee = 10_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer { Account = ecTrackB.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [new Witness
                {
                    InvocationScript = PushMinimal(BuildSingleProofBlob(new byte[64])),
                    VerificationScript = ecTrackB.ProxyScript,
                }],
            };
            Assert.IsLessThanOrEqualTo(Witness.LegacyMaxInvocationScript, txTrackB.Witnesses[0].InvocationScript.Length);
            Block blockB = MakeBlock(2);
            blockB.Transactions = [txTrackB];
            Assert.IsTrue(blockB.RequiresTransactionChecks(settings));
        }

        [TestMethod]
        public void OversizedDeserializationMultiWitnessGasCeilingAndVerifierFailStopRegression()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            // 1. [P0-3] Wire deserialization bounds total Transaction bytes <= 102,400 B BEFORE allocating 16x60 KB witnesses
            var dummySigner = TestSignerKey.CreateEcdsa(0x81);
            var oversizedTx = new Transaction
            {
                Version = 0,
                Nonce = 8801,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers =
                [
                    new Signer { Account = TestSignerKey.CreateEcdsa(0x82).ProxyAddress, Scopes = WitnessScope.None },
                    new Signer { Account = dummySigner.ProxyAddress, Scopes = WitnessScope.None },
                ],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses =
                [
                    new Witness { InvocationScript = PushMinimal(new byte[55_000]), VerificationScript = dummySigner.ProxyScript },
                    new Witness { InvocationScript = PushMinimal(new byte[55_000]), VerificationScript = dummySigner.ProxyScript },
                ],
            };
            Assert.IsGreaterThan(Transaction.MaxTransactionSize, oversizedTx.Size);
            byte[] oversizedWire = oversizedTx.ToArray();
            Assert.ThrowsExactly<FormatException>(() => oversizedWire.AsSerializable<Transaction>());
            Assert.ThrowsExactly<ArgumentException>(() => Neo.Wallets.Helper.CalculateNetworkFee(oversizedTx, snapshot, settings));

            // Block payload ceiling check also rejects in-memory oversized transactions (> 102,400 B)
            Block oversizedBlock = MakeBlock(2);
            oversizedBlock.Transactions = [oversizedTx];
            Assert.IsFalse(oversizedBlock.Verify(settings, snapshot));

            // Signed 64-bit SystemFee + NetworkFee overflow fails VerifyStateIndependent cleanly without wrapping negative
            var overflowFeeTx = new Transaction
            {
                Version = 0,
                Nonce = 8802,
                SystemFee = long.MaxValue,
                NetworkFee = 100,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = dummySigner.ProxyAddress, Scopes = WitnessScope.None }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [new Witness
                {
                    InvocationScript = PushMinimal(BuildSingleProofBlob(new byte[64])),
                    VerificationScript = dummySigner.ProxyScript,
                }],
            };
            Assert.AreEqual(VerifyResult.Invalid, overflowFeeTx.VerifyStateIndependent(settings));

            // 2. [P1-5] Multi-witness MaxVerificationGas (30 GAS = 3,000,000,000 datoshi) upfront sum enforcement
            // Advance Ledger tip past ThresholdDelayBlocks so transaction ValidUntilBlock stays within MaxValidUntilBlockIncrement
            var (sa1, roster1) = SetupThresholdAccount(snapshot, settings, 10,
                Enumerable.Range(0, 10).Select(i => TestSignerKey.CreateMlDsa65((byte)(0x10 + i))).ToList());
            var (sa2, roster2) = SetupThresholdAccount(snapshot, settings, 10,
                Enumerable.Range(0, 10).Select(i => TestSignerKey.CreateMlDsa65((byte)(0x30 + i))).ToList());
            var (sa3, roster3) = SetupThresholdAccount(snapshot, settings, 10,
                Enumerable.Range(0, 10).Select(_ => TestSignerKey.CreateSqiSignI()).ToList());
            MintGas(snapshot, settings, sa1.ProxyAddress, 100_00000000);

            // 10-of-10 SQIsign-I (2,518,549,002) + two 10-of-10 ML-DSA-65 (2 * 316,539,402) = 3,151,627,806 > 3,000,000,000 MUST fail closed!
            var overCapSaTx = new Transaction
            {
                Version = 0,
                Nonce = 8803,
                SystemFee = 0,
                NetworkFee = 4_000_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers =
                [
                    new Signer { Account = sa1.ProxyAddress, Scopes = WitnessScope.None },
                    new Signer { Account = sa2.ProxyAddress, Scopes = WitnessScope.None },
                    new Signer { Account = sa3.ProxyAddress, Scopes = WitnessScope.None },
                ],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [],
            };
            byte[] d1 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, sa1.AccountId, 2UL, 1UL, overCapSaTx.Hash.GetSpan());
            byte[] d2 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, sa2.AccountId, 2UL, 1UL, overCapSaTx.Hash.GetSpan());
            byte[] d3 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, sa3.AccountId, 2UL, 1UL, overCapSaTx.Hash.GetSpan());
            overCapSaTx.Witnesses =
            [
                new Witness
                {
                    InvocationScript = PushMinimal(BuildThresholdProofBlob(roster1, roster1.Select(k => (k, k.Sign(d1))).ToList())),
                    VerificationScript = sa1.ProxyScript,
                },
                new Witness
                {
                    InvocationScript = PushMinimal(BuildThresholdProofBlob(roster2, roster2.Select(k => (k, k.Sign(d2))).ToList())),
                    VerificationScript = sa2.ProxyScript,
                },
                new Witness
                {
                    InvocationScript = PushMinimal(BuildThresholdProofBlob(roster3, roster3.Select(k => (k, k.Sign(d3))).ToList())),
                    VerificationScript = sa3.ProxyScript,
                },
            ];
            Assert.IsFalse(overCapSaTx.VerifyWitnesses(settings, snapshot, 4_000_000_000));
            Assert.AreEqual(VerifyResult.InsufficientFunds, overCapSaTx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));

            // ML-DSA-65 sponsor (33,423,882) + 10-of-10 ML-DSA-65 SmartAccount (316,539,402) = 349,963,284 <= 3,000,000,000 succeeds!
            var sponsorPq = TestSignerKey.CreateMlDsa65(0x55);
            BootstrapAccountOnChain(snapshot, settings, sponsorPq);
            MintGas(snapshot, settings, sponsorPq.ProxyAddress, 100_00000000);
            var sponsoredHeavyTx = new Transaction
            {
                Version = 0,
                Nonce = 8804,
                SystemFee = 0,
                NetworkFee = 500_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers =
                [
                    new Signer { Account = sponsorPq.ProxyAddress, Scopes = WitnessScope.None },
                    new Signer { Account = sa1.ProxyAddress, Scopes = WitnessScope.None },
                ],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [],
            };
            byte[] dSa1 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, sa1.AccountId, 2UL, 1UL, sponsoredHeavyTx.Hash.GetSpan());
            sponsoredHeavyTx.Witnesses =
            [
                new Witness
                {
                    InvocationScript = PaymentWitness(sponsorPq, settings, sponsoredHeavyTx).InvocationScript,
                    VerificationScript = sponsorPq.ProxyScript,
                },
                new Witness
                {
                    InvocationScript = PushMinimal(BuildThresholdProofBlob(roster1, roster1.Select(k => (k, k.Sign(dSa1))).ToList())),
                    VerificationScript = sa1.ProxyScript,
                },
            ];
            Assert.IsTrue(sponsoredHeavyTx.VerifyWitnesses(settings, snapshot, 500_000_000));
            Assert.AreEqual(VerifyResult.Succeed, sponsoredHeavyTx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));

            // 3. [P1-4] Startup positive/negative KATs & REQ-SA-SCHEME-004 fail-stop exception propagation
            CryptoLib.ValidateStartupCryptoModules();
            Neo.SmartContract.Helper.RethrowIfFatalVerifierUnavailable(new InvalidOperationException("benign script fault"));
            foreach (Exception inner in new Exception[]
            {
                new DllNotFoundException("uov_ffi"),
                new EntryPointNotFoundException("uov_verify"),
                new BadImageFormatException("uov_ffi arch mismatch"),
            })
            {
                var wrapped = new System.Reflection.TargetInvocationException(
                    new NotSupportedException("Active verifier module unavailable", inner));
                var rethrown = Assert.ThrowsExactly<NotSupportedException>(() =>
                    Neo.SmartContract.Helper.RethrowIfFatalVerifierUnavailable(wrapped));
                Assert.AreSame(inner, rethrown.InnerException);
            }
        }

        // Test-only schedule. These are not network fork assignments.
        private const Hardfork IntroduceScheme = (Hardfork)0xf0;
        private const Hardfork ActivateScheme = (Hardfork)0xf1;
        private const Hardfork RetireScheme = (Hardfork)0xf2;
        private const Hardfork DisableScheme = (Hardfork)0xf3;

        private static CryptoLib.SignatureSchemeInfo ScheduledScheme(byte id, Hardfork? activation,
            Hardfork? retiring = null, Hardfork? introduced = null, Hardfork? retired = null)
        {
            Assert.IsTrue(CryptoLib.TryGetScheme(SignatureScheme.Secp256r1Sha256, out var source));
            return new CryptoLib.SignatureSchemeInfo(id, "Schedule-Test", source.Family, source.IsPostQuantum,
                source.PublicKeySize, source.SignatureSize, activation, retiring, source.VerificationCpuUnits,
                source.KeyValidator, source.SignatureVerifier, introduced: introduced, retired: retired);
        }

        private static void AssertSchemeView(DataCache snapshot, ProtocolSettings settings, uint height,
            byte schemeId, SignatureSchemeStatus? expected)
        {
            using var list = InvokeNative(snapshot, settings, "getProtocolInfo", persistingBlock: MakeBlock(height));
            Assert.AreEqual(VMState.HALT, list.State, list.FaultException?.ToString());
            var protocol = (Neo.VM.Types.Array)list.ResultStack.Pop();
            var rows = ((Neo.VM.Types.Array)protocol[6]).Cast<Neo.VM.Types.Array>().ToArray();
            Assert.HasCount(expected.HasValue ? 10 : 9, rows);
            byte[] launch = [1, 1, 1, 1, 0, 0, 0, 1, 1];
            for (int index = 0; index < launch.Length; index++)
            {
                Assert.AreEqual(index + 1, (int)rows[index][0].GetInteger());
                Assert.AreEqual(launch[index], (byte)rows[index][1].GetInteger());
            }

            using var single = InvokeNative(snapshot, settings, "getSchemeInfo", persistingBlock: MakeBlock(height),
                args: [(BigInteger)schemeId]);
            Assert.AreEqual(VMState.HALT, single.State, single.FaultException?.ToString());
            var result = single.ResultStack.Pop();
            Assert.AreEqual(expected ?? SignatureSchemeStatus.ReservedOrInactive,
                CryptoLib.GetSchemeStatus(settings, height, schemeId));
            if (expected is { } status)
            {
                var info = (Neo.VM.Types.Array)result;
                Assert.HasCount(6, info);
                Assert.AreEqual(schemeId, (byte)info[0].GetInteger());
                Assert.AreEqual((byte)status, (byte)info[5].GetInteger());
                Assert.AreEqual(schemeId, (byte)rows[^1][0].GetInteger());
                Assert.AreEqual((byte)status, (byte)rows[^1][1].GetInteger());
            }
            else
            {
                Assert.IsTrue(result.IsNull);
            }
        }

        [TestMethod]
        public void SchemeDiscoveryDefaultsToActivationWithoutChangingHistoricalViews()
        {
            const byte id = 0xff;
            var settings = SaSettings with { Hardforks = SaSettings.Hardforks.SetItem(ActivateScheme, 20) };
            var snapshot = CreateSnapshot(settings);
            AssertSchemeView(snapshot, settings, 19, id, null);
            using var registration = CryptoLib.RegisterSchemeForTesting(ScheduledScheme(id, ActivateScheme));
            AssertSchemeView(snapshot, settings, 19, id, null);
            AssertSchemeView(snapshot, settings, 20, id, SignatureSchemeStatus.Active);
            AssertSchemeView(snapshot, settings, 21, id, SignatureSchemeStatus.Active);
            AssertSchemeView(snapshot, settings, 19, id, null);
            AssertSchemeView(snapshot, SaSettings, 21, id, null);
        }

        [TestMethod]
        public void SchemeDiscoveryProjectsAllFourBoundariesAndPreservesPastViews()
        {
            const byte id = 0x80;
            var settings = SaSettings with
            {
                Hardforks = SaSettings.Hardforks.SetItem(IntroduceScheme, 10).SetItem(ActivateScheme, 20)
                    .SetItem(RetireScheme, 30).SetItem(DisableScheme, 40)
            };
            var snapshot = CreateSnapshot(settings);
            using var registration = CryptoLib.RegisterSchemeForTesting(
                ScheduledScheme(id, ActivateScheme, RetireScheme, IntroduceScheme, DisableScheme));
            foreach (uint height in new uint[] { 9, 10, 11, 19, 20, 21, 29, 30, 31, 39, 40, 41, 30, 20, 9 })
            {
                SignatureSchemeStatus? expected = height switch
                {
                    < 10 => null,
                    < 20 => SignatureSchemeStatus.ReservedOrInactive,
                    < 30 => SignatureSchemeStatus.Active,
                    < 40 => SignatureSchemeStatus.Retiring,
                    _ => SignatureSchemeStatus.ReservedOrInactive
                };
                AssertSchemeView(snapshot, settings, height, id, expected);
            }
            var partial = SaSettings with { Hardforks = SaSettings.Hardforks.SetItem(IntroduceScheme, 10) };
            AssertSchemeView(snapshot, partial, 41, id, SignatureSchemeStatus.ReservedOrInactive);
            var together = partial with { Hardforks = partial.Hardforks.SetItem(ActivateScheme, 10) };
            AssertSchemeView(snapshot, together, 10, id, SignatureSchemeStatus.Active);
            partial = partial with { Hardforks = partial.Hardforks.SetItem(ActivateScheme, 20) };
            AssertSchemeView(snapshot, partial, 41, id, SignatureSchemeStatus.Active);
            partial = partial with { Hardforks = partial.Hardforks.SetItem(RetireScheme, 30) };
            AssertSchemeView(snapshot, partial, 41, id, SignatureSchemeStatus.Retiring);

            var previous = CryptoLib.SchemeStatusOverride;
            try
            {
                CryptoLib.SchemeStatusOverride = sid => sid is id or SignatureScheme.FnDsa512
                    ? SignatureSchemeStatus.Active : null;
                AssertSchemeView(snapshot, settings, 9, id, null);
                AssertSchemeView(snapshot, settings, 10, id, SignatureSchemeStatus.Active);
                AssertSchemeView(snapshot, settings, 40, id, SignatureSchemeStatus.ReservedOrInactive);
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = previous;
            }
        }

        [TestMethod]
        public void SchemeDiscoveryPreservesBaselineUnderGlobalTestOverrides()
        {
            var settings = SaSettings;
            var snapshot = CreateSnapshot(settings);
            var reserved = (Neo.VM.Types.Array)InvokeReadOnly(snapshot, settings, "getSchemeInfo",
                (BigInteger)SignatureScheme.FnDsa512);
            Assert.HasCount(6, reserved);
            Assert.IsTrue(reserved[2].IsNull && reserved[3].IsNull && reserved[4].IsNull);
            Assert.AreEqual(BigInteger.Zero, reserved[5].GetInteger());
            var previous = CryptoLib.StatusOverride;
            try
            {
                CryptoLib.StatusOverride = SignatureSchemeStatus.Active;
                Assert.AreEqual(SignatureSchemeStatus.Active,
                    CryptoLib.GetSchemeStatus(settings, 1, SignatureScheme.MlDsa65));
                Assert.AreEqual(SignatureSchemeStatus.ReservedOrInactive,
                    CryptoLib.GetSchemeStatus(settings, 1, SignatureScheme.SlhDsaSha2128s));
                CryptoLib.StatusOverride = SignatureSchemeStatus.Retiring;
                Assert.AreEqual(SignatureSchemeStatus.Retiring,
                    CryptoLib.GetSchemeStatus(settings, 1, SignatureScheme.SlhDsaSha2128s));
                Assert.AreEqual(SignatureSchemeStatus.ReservedOrInactive,
                    CryptoLib.GetSchemeStatus(settings, 1, SignatureScheme.FnDsa512));
            }
            finally
            {
                CryptoLib.StatusOverride = previous;
            }
        }

        [TestMethod]
        public void SchemeDiscoveryRejectsIncompleteAndMisorderedSchedules()
        {
            const byte id = 0x80;
            Assert.ThrowsExactly<ArgumentException>(() => ScheduledScheme(id, null));
            Assert.ThrowsExactly<ArgumentException>(() => ScheduledScheme(id, null, RetireScheme, IntroduceScheme));
            Assert.ThrowsExactly<ArgumentException>(() => ScheduledScheme(id, ActivateScheme, retired: DisableScheme));
            var snapshot = CreateSnapshot();
            using (CryptoLib.RegisterSchemeForTesting(ScheduledScheme(id, null, introduced: IntroduceScheme)))
            {
                var reserved = SaSettings with { Hardforks = SaSettings.Hardforks.SetItem(IntroduceScheme, 10) };
                AssertSchemeView(snapshot, reserved, 10, id, SignatureSchemeStatus.ReservedOrInactive);
            }
            using var registration = CryptoLib.RegisterSchemeForTesting(
                ScheduledScheme(id, ActivateScheme, RetireScheme, IntroduceScheme, DisableScheme));
            var schedule = SaSettings.Hardforks.SetItem(IntroduceScheme, 10).SetItem(ActivateScheme, 20)
                .SetItem(RetireScheme, 30).SetItem(DisableScheme, 40);
            foreach (var invalid in new[]
            {
                schedule.Remove(IntroduceScheme), schedule.Remove(ActivateScheme), schedule.Remove(RetireScheme),
                schedule.SetItem(IntroduceScheme, 21), schedule.SetItem(RetireScheme, 20),
                schedule.SetItem(DisableScheme, 30), schedule.SetItem(DisableScheme, 29)
            })
            {
                var settings = SaSettings with { Hardforks = invalid };
                Assert.ThrowsExactly<InvalidOperationException>(() => CryptoLib.GetSchemeStatus(settings, 41, id));
                using var list = InvokeNative(snapshot, settings, "getProtocolInfo", persistingBlock: MakeBlock(41));
                using var single = InvokeNative(snapshot, settings, "getSchemeInfo", persistingBlock: MakeBlock(41),
                    args: [(BigInteger)id]);
                Assert.AreEqual(VMState.FAULT, list.State);
                Assert.AreEqual(VMState.FAULT, single.State);
            }
        }

        [TestMethod]
        public void FuturePostQuantumScheme0x12And0x80AgilityAndDeclarativeRetirementWorkWithoutCoreOrGuardChanges()
        {
            const byte scheme18 = 0x12; // 18 -> PUSHINT8 (2 B scheme push, Huyao 7,853 femto-units)
            const byte scheme128 = 0x80; // 128 -> PUSHINT16 (3 B scheme push, Huyao 7,900 femto-units)
            const byte schemeRetiringSim = 0x13;
            const int pk18Len = 2592;
            const int sig18Len = 4627;
            const long cpu18 = 393_216L;
            const int pk128Len = 48;
            const int sig128Len = 128;
            const long cpu128 = 131_072L;

            byte[] MakeSyntheticSecret(byte seed) => Enumerable.Range(0, 32).Select(i => (byte)(seed ^ (i * 17))).ToArray();
            byte[] MakeSyntheticPk(byte[] secret, int len)
            {
                byte[] pk = new byte[len];
                for (int offset = 0; offset < len; offset += 32)
                {
                    byte[] h = System.Security.Cryptography.SHA256.HashData([.. secret, (byte)(offset >> 8), (byte)offset]);
                    Buffer.BlockCopy(h, 0, pk, offset, Math.Min(32, len - offset));
                }
                pk[0] = 0xA8; // schema tag verified by synthetic KeyValidator
                return pk;
            }
            byte[] MakeSyntheticSig(byte[] secret, byte[] digest32, byte[] pk, int len)
            {
                byte[] sig = new byte[len];
                for (int offset = 0; offset < len; offset += 32)
                {
                    byte[] h = System.Security.Cryptography.SHA256.HashData([.. pk[..32], .. digest32, (byte)(offset >> 8), (byte)offset]);
                    Buffer.BlockCopy(h, 0, sig, offset, Math.Min(32, len - offset));
                }
                return sig;
            }
            bool VerifySynthetic(ReadOnlySpan<byte> msg, ReadOnlySpan<byte> pk, ReadOnlySpan<byte> sig, int expectedPkLen, int expectedSigLen)
            {
                if (msg.Length != 32 || pk.Length != expectedPkLen || sig.Length != expectedSigLen || pk[0] != 0xA8)
                    return false;
                byte[] expectedFirst = System.Security.Cryptography.SHA256.HashData([.. pk[..32], .. msg, 0, 0]);
                return sig[..32].SequenceEqual(expectedFirst);
            }

            using var reg18 = CryptoLib.RegisterSchemeForTesting(new CryptoLib.SignatureSchemeInfo(
                scheme18, "ML-DSA-87-pure-sim", "Lattice", true, pk18Len, sig18Len,
                Hardfork.HF_Iara, null, cpu18,
                static pk => pk.Length == pk18Len && pk[0] == 0xA8,
                (msg, pk, sig) => VerifySynthetic(msg, pk, sig, pk18Len, sig18Len)));
            using var reg128 = CryptoLib.RegisterSchemeForTesting(new CryptoLib.SignatureSchemeInfo(
                scheme128, "SLH-DSA-256s-sim", "Hash", true, pk128Len, sig128Len,
                Hardfork.HF_Iara, null, cpu128,
                static pk => pk.Length == pk128Len && pk[0] == 0xA8,
                (msg, pk, sig) => VerifySynthetic(msg, pk, sig, pk128Len, sig128Len)));
            using var regRetiring = CryptoLib.RegisterSchemeForTesting(new CryptoLib.SignatureSchemeInfo(
                schemeRetiringSim, "Legacy-PQ-Retiring-Sim", "Lattice", true, pk128Len, sig128Len,
                Hardfork.HF_Iara, RetireScheme, cpu128,
                static pk => pk.Length == pk128Len && pk[0] == 0xA8,
                (msg, pk, sig) => VerifySynthetic(msg, pk, sig, pk128Len, sig128Len)));

            ProtocolSettings settings = SaSettings with { Hardforks = SaSettings.Hardforks.SetItem(RetireScheme, 1) };
            DataCache snapshot = CreateSnapshot(settings);

            byte[] sec18 = MakeSyntheticSecret(0x5A);
            byte[] pk18 = MakeSyntheticPk(sec18, pk18Len);
            var key18 = TestSignerKey.CreateCustomForTesting(scheme18, pk18, d => MakeSyntheticSig(sec18, d, pk18, sig18Len));

            byte[] sec128 = MakeSyntheticSecret(0x9C);
            byte[] pk128 = MakeSyntheticPk(sec128, pk128Len);
            var key128 = TestSignerKey.CreateCustomForTesting(scheme128, pk128, d => MakeSyntheticSig(sec128, d, pk128, sig128Len));

            MintGas(snapshot, settings, key18.ProxyAddress, 20_00000000);
            MintGas(snapshot, settings, key128.ProxyAddress, 20_00000000);

            // 1. Dynamic getProtocolInfo & getSchemeInfo discover 0x12 and 0x80 without hardcoded 7-element limit
            var proto = (Neo.VM.Types.Array)InvokeReadOnly(snapshot, settings, "getProtocolInfo");
            var statuses = (Neo.VM.Types.Array)proto[6];
            var statusRows = statuses.Cast<Neo.VM.Types.Array>().ToList();
            Assert.Contains(row => row[0].GetInteger() == scheme18 && row[1].GetInteger() == 1, statusRows);
            Assert.Contains(row => row[0].GetInteger() == scheme128 && row[1].GetInteger() == 1, statusRows);
            Assert.Contains(row => row[0].GetInteger() == schemeRetiringSim && row[1].GetInteger() == 2, statusRows);

            var info18 = (Neo.VM.Types.Array)InvokeReadOnly(snapshot, settings, "getSchemeInfo", (BigInteger)scheme18);
            Assert.AreEqual((BigInteger)scheme18, info18[0].GetInteger());
            Assert.AreEqual("ML-DSA-87-pure-sim", info18[1].GetString());
            Assert.AreEqual((BigInteger)pk18Len, info18[2].GetInteger());
            Assert.AreEqual((BigInteger)sig18Len, info18[3].GetInteger());
            Assert.AreEqual((BigInteger)cpu18, info18[4].GetInteger());
            Assert.AreEqual((BigInteger)1, info18[5].GetInteger());

            foreach (var signer in new[] { key18, key128 })
            {
                BootstrapAccountOnChain(snapshot, settings, signer);
                var payment = MakePaymentTx(signer, settings);
                long fee = SmartAccountProtocol.ComputeProxyWitnessFee(settings, snapshot, 0, 1 + signer.Sign(new byte[32]).Length,
                    CryptoLib.VerificationCpuUnits(signer.SchemeId));
                Assert.IsFalse(payment.VerifyWitnesses(settings, snapshot, fee - 1));
                Assert.IsTrue(payment.VerifyWitnesses(settings, snapshot, fee));
            }

            // 3. full SmartAccount lifecycle: ML-DSA-65 -> rotateCustody(0x12) -> verifyMessage -> CryptoLib.verifyByKeyHash
            var custody04 = TestSignerKey.CreateMlDsa65(0x5B);
            BootstrapAccountOnChain(snapshot, settings, custody04, blockIndex: 2);
            RegisterKeyOnChain(snapshot, settings, key18, blockIndex: 2);
            byte[] rotPayload = SmartAccountProtocol.ComputeRotatePayloadHash(scheme18, key18.KeyHash, 50);
            byte[] rotDigest = SmartAccountProtocol.ComputeAdminDigest(
                settings.Network, NativeContract.SmartAccount.Hash, custody04.AccountId, 1UL, 0UL,
                SmartAccountProtocol.AdminActionRotate, rotPayload);
            using (ApplicationEngine rot = InvokeNative(snapshot, settings, "rotateCustody", persistingBlock: MakeBlock(3),
                args: [custody04.AccountId.ToArray(), (BigInteger)scheme18, key18.KeyHash, (BigInteger)50,
                    BuildSingleProofBlob(custody04.Sign(rotDigest)), key18.Sign(rotDigest)]))
            {
                Assert.AreEqual(VMState.HALT, rot.State, rot.FaultException?.ToString());
                rot.SnapshotCache.Commit();
            }

            byte[] msgHash = System.Security.Cryptography.SHA256.HashData("agility-verify-message"u8);
            byte[] dsaMsg = SmartAccountProtocol.ComputeMessageDigest(
                settings.Network, NativeContract.SmartAccount.Hash, custody04.AccountId, 2UL, 0UL,
                "app.agility.neo"u8, msgHash);
            Assert.IsTrue(InvokeReadOnly(snapshot, settings, "verifyMessage",
                custody04.AccountId.ToArray(), "app.agility.neo"u8.ToArray(), msgHash, BuildSingleProofBlob(key18.Sign(dsaMsg))).GetBoolean());

            using (var vkhSb = new ScriptBuilder())
            {
                vkhSb.EmitDynamicCall(NativeContract.CryptoLib.Hash, "verifyByKeyHash", CallFlags.ReadOnly,
                    msgHash, key18.KeyHash, key18.Sign(msgHash));
                using ApplicationEngine vkh = ApplicationEngine.Create(
                    TriggerType.Application, null, snapshot, persistingBlock: MakeBlock(4), settings: settings, gas: 100_000_000);
                vkh.LoadScript(vkhSb.ToArray());
                Assert.AreEqual(VMState.HALT, vkh.Execute(), vkh.FaultException?.ToString());
                Assert.IsTrue(vkh.ResultStack.Peek().GetBoolean());
            }

            // 4. Declarative Retiring hardfork (schemeRetiringSim = 0x13) blocks new registerKey adoption without code switches
            byte[] secRet = MakeSyntheticSecret(0x7D);
            byte[] pkRet = MakeSyntheticPk(secRet, pk128Len);
            using (ApplicationEngine regFail = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(4),
                args: [(BigInteger)schemeRetiringSim, pkRet]))
            {
                Assert.AreEqual(VMState.FAULT, regFail.State);
                Assert.Contains(SmartAccountProtocol.ErrorSchemeUnavailable, regFail.FaultException?.ToString() ?? string.Empty);
            }
        }

        [TestMethod]
        public void KeyValidatorHeaderExtensibleCeilingsPreFilterAndMemoryPoolQuota()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);

            const byte schemeValidated = 0x14;
            const int pkLen = 64;
            const int sigLen = 64;
            const long cpu = 4096;
            using var regScope = CryptoLib.RegisterSchemeForTesting(
                new CryptoLib.SignatureSchemeInfo(
                    schemeValidated,
                    "Validated-Test",
                    "Test",
                    true,
                    pkLen,
                    sigLen,
                    Hardfork.HF_Iara,
                    null,
                    cpu,
                    pk => pk.Length == pkLen && pk[0] == 0xA5,
                    (digest, pk, sig) => digest.Length == 32 && pk.Length == pkLen && sig.Length == sigLen));
            byte[] validPk = Enumerable.Repeat((byte)0x5A, pkLen).ToArray();
            validPk[0] = 0xA5;
            byte[] badPk = Enumerable.Repeat((byte)0x5A, pkLen).ToArray();
            badPk[0] = 0x00; // Fails custom KeyValidator
            var goodKey = TestSignerKey.CreateCustomForTesting(schemeValidated, validPk, _ => new byte[sigLen]);
            var badKey = TestSignerKey.CreateCustomForTesting(schemeValidated, badPk, _ => new byte[sigLen]);
            BootstrapAccountOnChain(snapshot, settings, goodKey);
            Assert.IsTrue(MakePaymentTx(goodKey, settings).VerifyWitnesses(settings, snapshot, 50_000_000));
            Assert.IsFalse(MakePaymentTx(badKey, settings).VerifyWitnesses(settings, snapshot, 50_000_000));

            // 2. Non-Transaction wire deserialization ceiling (Header & ExtensiblePayload > 1,024 B witness throws pre-allocation FormatException)
            Header oversizedHdr = new()
            {
                Version = 0,
                PrevHash = UInt256.Zero,
                MerkleRoot = UInt256.Zero,
                Timestamp = 1,
                Nonce = 0,
                Index = 1,
                PrimaryIndex = 0,
                NextConsensus = UInt160.Zero,
                Witness = new Witness
                {
                    InvocationScript = new byte[1025],
                    VerificationScript = new byte[] { (byte)OpCode.PUSH1 },
                },
            };
            byte[] hdrBytes = oversizedHdr.ToArray();
            bool hdrRejected = false;
            try
            {
                _ = hdrBytes.AsSerializable<Header>();
            }
            catch (FormatException)
            {
                hdrRejected = true;
            }
            Assert.IsTrue(hdrRejected, "Header.Deserialize must reject >1024 B witness before full allocation.");
            Block headerBlock = new() { Header = oversizedHdr, Transactions = [] };
            Assert.IsFalse(headerBlock.VerifyPayloadCeilings(settings));
            oversizedHdr.Witness = new Witness
            {
                InvocationScript = ReadOnlyMemory<byte>.Empty,
                VerificationScript = new byte[Witness.MaxVerificationScript + 1],
            };
            Assert.IsFalse(headerBlock.VerifyPayloadCeilings(settings));

            byte[] customVerif = new byte[] { (byte)OpCode.PUSH1 };
            ExtensiblePayload oversizedExt = new()
            {
                Category = "dBFT",
                ValidBlockStart = 0,
                ValidBlockEnd = 10,
                Sender = customVerif.ToScriptHash(),
                Data = new byte[] { 0x01 },
                Witness = new Witness
                {
                    InvocationScript = new byte[1025],
                    VerificationScript = customVerif,
                },
            };
            byte[] extBytes = oversizedExt.ToArray();
            bool extRejected = false;
            try
            {
                _ = extBytes.AsSerializable<ExtensiblePayload>();
            }
            catch (FormatException)
            {
                extRejected = true;
            }
            Assert.IsTrue(extRejected, "ExtensiblePayload.Deserialize must reject >1024 B witness.");

            // 3. Block.VerifyPayloadCeilings rejects non-template custom contract witness > 1,024 B post-HF_Iara
            Transaction customLongTx = new()
            {
                Version = 0,
                Nonce = 9001,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = customVerif.ToScriptHash(), Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [new Witness { InvocationScript = new byte[1025], VerificationScript = customVerif }],
            };
            Block badTemplateBlock = MakeBlock(5);
            badTemplateBlock.Transactions = [customLongTx];
            Assert.IsFalse(badTemplateBlock.VerifyPayloadCeilings(settings));

            // Bootstrap structure is checked before executing the proxy.
            var mlKey = TestSignerKey.CreateMlDsa65(0x63);
            Transaction badBootstrapTx = new()
            {
                Version = 0,
                Nonce = 9002,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = mlKey.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.RET }, // missing bootstrapAccount prefix
                Witnesses = [new Witness
                {
                    InvocationScript = PushMinimal(BuildBootstrapProofBlob(mlKey.SchemeId, mlKey.PublicKey, new byte[3309])),
                    VerificationScript = mlKey.ProxyScript,
                }],
            };
            Assert.AreEqual(VerifyResult.Invalid, badBootstrapTx.VerifyStateIndependent(settings));

            // 5. MemoryPool per-signer PQ concurrency quota (16) + Conflicts replacement
            var mempoolSettings = settings with { MemoryPoolMaxTransactions = 100 };
            using var system = new NeoSystem(mempoolSettings, storageProvider: (string)null);
            DataCache poolSnap = system.StoreView.CloneCache();
            var ecSigner = TestSignerKey.CreateEcdsa(0x74);
            BootstrapAccountOnChain(poolSnap, mempoolSettings, ecSigner);
            MintGas(poolSnap, mempoolSettings, ecSigner.ProxyAddress, 500_00000000);
            var pool = system.MemPool;

            Transaction MakePooledTx(uint nonce, TransactionAttribute[] attrs = null, long netFee = 5_000_000)
            {
                var tx = new Transaction
                {
                    Version = 0,
                    Nonce = nonce,
                    SystemFee = 0,
                    NetworkFee = netFee,
                    ValidUntilBlock = 50,
                    Attributes = attrs ?? [],
                    Signers = [new Signer { Account = ecSigner.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                    Script = new byte[] { (byte)OpCode.RET },
                    Witnesses = [],
                };
                tx.Witnesses = [PaymentWitness(ecSigner, mempoolSettings, tx)];
                return tx;
            }

            Transaction lastAccepted = null;
            for (uint i = 0; i < MemoryPool.MaxPooledPqTransactionsPerSigner; i++)
            {
                lastAccepted = MakePooledTx(1000 + i);
                Assert.AreEqual(VerifyResult.Succeed, pool.TryAdd(lastAccepted, poolSnap));
            }
            Transaction tx17 = MakePooledTx(2000);
            Assert.AreEqual(VerifyResult.PolicyFail, pool.TryAdd(tx17, poolSnap));

            // Replacing one conflicting tx with higher NetworkFee is still allowed at 16/16!
            Transaction replacement = MakePooledTx(2001, attrs: [new Conflicts { Hash = lastAccepted!.Hash }], netFee: 6_000_000);
            Assert.AreEqual(VerifyResult.Succeed, pool.TryAdd(replacement, poolSnap));
            Assert.AreEqual(MemoryPool.MaxPooledPqTransactionsPerSigner, pool.VerifiedCount);

            pool.InvalidateAllTransactions();
            Assert.AreEqual(VerifyResult.Succeed, pool.TryAdd(MakePooledTx(2002), poolSnap));
        }

        [TestMethod]
        public void PreIaraSnapshotsRejectPaymentsBeforeAccountDeployment()
        {
            // An ordinary witness isolates the application script ceiling from proxy deployment.
            static void AssertScriptLimits(ProtocolSettings settings, DataCache parent, uint candidate, bool extended)
            {
                Assert.AreEqual(candidate, ContractManagement.NextBlockIndex(parent));
                byte[] verification = [(byte)OpCode.PUSH1];
                var snapshot = parent.CloneCache();
                MintGas(snapshot, settings, verification.ToScriptHash(), 2_00000000);
                foreach (int length in new[] { ushort.MaxValue - 1, ushort.MaxValue, ushort.MaxValue + 1 })
                {
                    using var script = new ScriptBuilder();
                    script.EmitPush(new byte[length - 3]); // PUSHDATA2 and two length bytes.
                    byte[] application = script.ToArray();
                    Assert.HasCount(length, application);
                    Transaction tx = new()
                    {
                        Version = 0,
                        NetworkFee = 1_00000000,
                        ValidUntilBlock = candidate + 10,
                        Attributes = [],
                        Signers = [new Signer { Account = verification.ToScriptHash(), Scopes = WitnessScope.None }],
                        Script = application,
                        Witnesses = [new Witness { InvocationScript = ReadOnlyMemory<byte>.Empty, VerificationScript = verification }],
                    };
                    Block block = MakeBlock(candidate);
                    block.Transactions = [tx];
                    bool allowed = extended || length <= ushort.MaxValue;
                    Assert.AreEqual(allowed ? VerifyResult.Succeed : VerifyResult.OverSize,
                        tx.Verify(settings, snapshot, new TransactionVerificationContext(), []));
                    Assert.AreEqual(allowed, block.VerifyPayloadCeilings(settings),
                        $"Block {candidate}, Script {length} B, SmartAccountEnabled={settings.IsSmartAccountEnabled(candidate)}");
                }
            }

            ProtocolSettings beforeIara = TestProtocolSettings.Default with
            {
                Hardforks = TestProtocolSettings.Default.Hardforks.Remove(Hardfork.HF_Iara),
            };
            DataCache snapOnly = TestBlockchain.GetTestSnapshotCache();
            AssertScriptLimits(beforeIara, snapOnly, 1, false);
            byte[] onPersistScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitSysCall(ApplicationEngine.System_Contract_NativeOnPersist);
                onPersistScript = sb.ToArray();
            }
            using (ApplicationEngine onP1 = ApplicationEngine.Create(TriggerType.OnPersist, null, snapOnly, MakeBlock(1), beforeIara, 10_000_000_000))
            {
                onP1.LoadScript(onPersistScript);
                Assert.AreEqual(VMState.HALT, onP1.Execute(), onP1.FaultException?.ToString());
                onP1.SnapshotCache.Commit();
            }
            Assert.IsNull(NativeContract.ContractManagement.GetContract(snapOnly, NativeContract.SmartAccount.Hash));
            var mlKey = TestSignerKey.CreateMlDsa65(0x41);
            Transaction rejectedProxy = new()
            {
                Version = 0,
                Nonce = 909,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer { Account = mlKey.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = SmartAccountProtocol.BuildBootstrapPrefixScript(mlKey.AccountId),
                Witnesses = [new Witness { InvocationScript = PushMinimal(BuildBootstrapProofBlob(mlKey.SchemeId, mlKey.PublicKey, new byte[3309])), VerificationScript = mlKey.ProxyScript }],
            };
            Assert.AreNotEqual(VerifyResult.Succeed, rejectedProxy.VerifyStateDependent(beforeIara, snapOnly, new TransactionVerificationContext(), []));
            Block registryBlock = MakeBlock(1);
            registryBlock.Transactions = [rejectedProxy];
            Assert.IsFalse(registryBlock.VerifyPayloadCeilings(beforeIara));

            ProtocolSettings staggered = TestProtocolSettings.Default with
            {
                Hardforks = TestProtocolSettings.Default.Hardforks.SetItem(Hardfork.HF_Iara, 3),
            };
            byte[] postPersistScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitSysCall(ApplicationEngine.System_Contract_NativePostPersist);
                postPersistScript = sb.ToArray();
            }
            DataCache snapStagger = TestBlockchain.GetTestSnapshotCache();
            for (uint h = 1; h <= 2; h++)
            {
                AssertScriptLimits(staggered, snapStagger, h, false);
                Block blk = MakeBlock(h);
                using (ApplicationEngine onP = ApplicationEngine.Create(TriggerType.OnPersist, null, snapStagger, blk, staggered, 10_000_000_000))
                {
                    onP.LoadScript(onPersistScript);
                    Assert.AreEqual(VMState.HALT, onP.Execute(), onP.FaultException?.ToString());
                    onP.SnapshotCache.Commit();
                }
                using (ApplicationEngine postP = ApplicationEngine.Create(TriggerType.PostPersist, null, snapStagger, blk, staggered, 10_000_000_000))
                {
                    postP.LoadScript(postPersistScript);
                    Assert.AreEqual(VMState.HALT, postP.Execute(), postP.FaultException?.ToString());
                    postP.SnapshotCache.Commit();
                }
                Assert.IsNull(NativeContract.ContractManagement.GetContract(snapStagger, NativeContract.SmartAccount.Hash));
            }
            Assert.IsFalse(MakePaymentTx(mlKey, staggered).VerifyWitnesses(staggered, snapStagger, 50_000_000));
            using (ApplicationEngine callEarly = InvokeNative(snapStagger, staggered, "getProtocolInfo", persistingBlock: MakeBlock(2)))
            {
                Assert.AreEqual(VMState.FAULT, callEarly.State);
            }
            AssertScriptLimits(staggered, snapStagger, 3, true);
            // The same long proxy fits at H_SA, before OnPersist has deployed the service.
            Block candidate3 = MakeBlock(3);
            candidate3.Transactions = [rejectedProxy];
            Assert.IsTrue(candidate3.VerifyPayloadCeilings(staggered));
            Assert.AreEqual(VerifyResult.OverSize,
                rejectedProxy.VerifyStateDependent(staggered, snapStagger, new TransactionVerificationContext(), []));
            Block blk3 = MakeBlock(3);
            using (ApplicationEngine onP3 = ApplicationEngine.Create(TriggerType.OnPersist, null, snapStagger, blk3, staggered, 10_000_000_000))
            {
                onP3.LoadScript(onPersistScript);
                Assert.AreEqual(VMState.HALT, onP3.Execute(), onP3.FaultException?.ToString());
                onP3.SnapshotCache.Commit();
            }
            using (ApplicationEngine postP3 = ApplicationEngine.Create(TriggerType.PostPersist, null, snapStagger, blk3, staggered, 10_000_000_000))
            {
                postP3.LoadScript(postPersistScript);
                Assert.AreEqual(VMState.HALT, postP3.Execute(), postP3.FaultException?.ToString());
                postP3.SnapshotCache.Commit();
            }
            Assert.IsNotNull(NativeContract.ContractManagement.GetContract(snapStagger, NativeContract.SmartAccount.Hash));
            AssertScriptLimits(staggered, snapStagger, 4, true);
            var proto = (Neo.VM.Types.Array)InvokeReadOnly(snapStagger, staggered, "getProtocolInfo");
            Assert.AreEqual((BigInteger)3, proto[5].GetInteger()); // activationHeight = 3
            Assert.HasCount(9, proto);
        }

        [TestMethod]
        public void KeyHashesAndProxyIdsBindTheScheme()
        {
            ProtocolSettings settings = SaSettings;
            DataCache snapshot = CreateSnapshot(settings);
            // Identical 32-byte raw public keys under two distinct schemes produce distinct addresses and cannot cross-verify
            const byte schemeA = 0x15;
            const byte schemeB = 0x16;
            byte[] sharedPk = Enumerable.Repeat((byte)0x5C, 32).ToArray();
            using var scopeA = CryptoLib.RegisterSchemeForTesting(new CryptoLib.SignatureSchemeInfo(
                schemeA, "Synth-A", "Test", true, 32, 64, Hardfork.HF_Iara, null, 4096, _ => true, (d, p, s) => d.Length == 32 && p.SequenceEqual(sharedPk) && s.Length == 64));
            using var scopeB = CryptoLib.RegisterSchemeForTesting(new CryptoLib.SignatureSchemeInfo(
                schemeB, "Synth-B", "Test", true, 32, 64, Hardfork.HF_Iara, null, 4096, _ => true, (d, p, s) => d.Length == 32 && p.SequenceEqual(sharedPk) && s.Length == 64));
            var keyA = TestSignerKey.CreateCustomForTesting(schemeA, sharedPk, _ => new byte[64]);
            var keyB = TestSignerKey.CreateCustomForTesting(schemeB, sharedPk, _ => new byte[64]);
            Assert.AreNotEqual(keyA.ProxyAddress, keyB.ProxyAddress);

            BootstrapAccountOnChain(snapshot, settings, keyA);
            BootstrapAccountOnChain(snapshot, settings, keyB);
            Assert.IsTrue(MakePaymentTx(keyA, settings).VerifyWitnesses(settings, snapshot, 50_000_000));
            Assert.IsTrue(MakePaymentTx(keyB, settings).VerifyWitnesses(settings, snapshot, 50_000_000));
        }
    }
}
