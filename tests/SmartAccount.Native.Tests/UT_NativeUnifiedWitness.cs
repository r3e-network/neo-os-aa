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
    public partial class UT_NativeUnifiedWitness
    {
        private static Transaction MakeUnifiedTx(TestSignerKey signerKey, ProtocolSettings settings, uint nonce = 42)
        {
            var tx = new Transaction
            {
                Version = 0,
                Nonce = nonce,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = signerKey.NativeAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.PUSH1 },
                Witnesses = []
            };
            byte[] dnative = SmartAccountProtocol.ComputeNativeDigest(settings.Network, tx.Hash.GetSpan(), signerKey.SchemeId);
            byte[] sig = signerKey.Sign(dnative);
            byte[] inv = BuildNativeUnifiedInvocation(signerKey.SchemeId, signerKey.PublicKey, sig);
            tx.Witnesses = [new Witness { InvocationScript = inv, VerificationScript = signerKey.NativeVerifScript }];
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
        public void MlDsa65UnifiedWitnessVerifiesStatelessly()
        {
            ProtocolSettings settings = SaAndNativeWitnessSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x41);
            MintGas(snapshot, settings, key.NativeAddress, 10_00000000);
            Assert.HasCount(39, key.NativeVerifScript);

            Transaction tx = MakeUnifiedTx(key, settings);
            Assert.HasCount(5268, tx.Witnesses[0].InvocationScript.ToArray());
            Assert.AreEqual(VerifyResult.Succeed, tx.Verify(settings, snapshot, new TransactionVerificationContext(), []));
            Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 50_000_000));
        }

        [TestMethod]
        public void EcdsaUnifiedWitnessVerifiesOverDnativeAndRejectsClassicDomain()
        {
            ProtocolSettings settings = SaAndNativeWitnessSettings;
            DataCache snapshot = CreateSnapshot(settings);
            foreach (byte sid in new[] { SignatureScheme.Secp256r1Sha256, SignatureScheme.Secp256k1Sha256 })
            {
                var key = TestSignerKey.CreateEcdsa(0x22, sid);
                Transaction tx = MakeUnifiedTx(key, settings);
                Assert.HasCount(102, tx.Witnesses[0].InvocationScript.ToArray());
                Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 10_000_000));

                // Mutate scheme byte from 01<->02 with same key bytes -> fails commitment or digest
                byte wrongScheme = sid == SignatureScheme.Secp256r1Sha256 ? SignatureScheme.Secp256k1Sha256 : SignatureScheme.Secp256r1Sha256;
                byte[] wrongSig = key.Sign(SmartAccountProtocol.ComputeNativeDigest(settings.Network, tx.Hash.GetSpan(), wrongScheme));
                tx.Witnesses[0].InvocationScript = BuildNativeUnifiedInvocation(wrongScheme, key.PublicKey, wrongSig);
                Assert.IsFalse(tx.VerifyWitnesses(settings, snapshot, 10_000_000));
            }
        }

        [TestMethod]
        public void UnifiedWitnessRespectsPostQuantumWitnessHeightGate()
        {
            // When PostQuantumWitnessHeight is omitted (null), even short 102B unified witnesses must fail
            ProtocolSettings noTrackA = SaSettings;
            DataCache snapshot = CreateSnapshot(noTrackA);
            var ecKey = TestSignerKey.CreateEcdsa(0x31);
            Transaction txShort = MakeUnifiedTx(ecKey, noTrackA);
            Assert.IsFalse(txShort.VerifyWitnesses(noTrackA, snapshot, 10_000_000));

            // Future PostQuantumWitnessHeight > NextBlockIndex(1) rejects ML-DSA-65 at VerifyStateDependent
            ProtocolSettings futureTrackA = SaSettings with { PostQuantumWitnessHeight = 10 };
            Transaction txPq = MakeUnifiedTx(TestSignerKey.CreateMlDsa65(0x32), futureTrackA);
            Assert.AreEqual(VerifyResult.OverSize, txPq.VerifyStateDependent(futureTrackA, snapshot, new TransactionVerificationContext(), []));
        }

        [TestMethod]
        public void RejectsCommitmentMismatchAndInsufficientBudget()
        {
            ProtocolSettings settings = SaAndNativeWitnessSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x55);
            Transaction tx = MakeUnifiedTx(key, settings);

            // Mutate commitment C byte
            byte[] badScript = key.NativeVerifScript.ToArray();
            badScript[5] ^= 0xff;
            tx.Signers[0].Account = badScript.ToScriptHash();
            tx.Witnesses[0].VerificationScript = badScript;
            // Re-sign under updated tx.Hash so only commitment mismatch causes failure
            byte[] dnative = SmartAccountProtocol.ComputeNativeDigest(settings.Network, tx.Hash.GetSpan(), key.SchemeId);
            tx.Witnesses[0].InvocationScript = BuildNativeUnifiedInvocation(key.SchemeId, key.PublicKey, key.Sign(dnative));
            Assert.IsFalse(tx.VerifyWitnesses(settings, snapshot, 50_000_000));

            // Exact opcode-inclusive Track A fee boundary at F=300,000:
            // ceil((262144 * 1000 + 7242) * 300000 / 10000000) = 7,864,538 datoshi
            Transaction txLowBudget = MakeUnifiedTx(key, settings);
            Assert.IsFalse(txLowBudget.VerifyWitnesses(settings, snapshot, 7_864_537));
            Assert.IsTrue(txLowBudget.VerifyWitnesses(settings, snapshot, 7_864_538));
        }

        [TestMethod]
        public void ReservedSlhDsa07RejectedAtLaunchAndVerifiedWhenOverrideActive()
        {
            ProtocolSettings settings = SaAndNativeWitnessSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var slhKey = TestSignerKey.CreateSlhDsa128s(0x71);
            MintGas(snapshot, settings, slhKey.NativeAddress, 10_00000000);

            // Launch default: scheme 07 is Reserved (0)
            Transaction tx = MakeUnifiedTx(slhKey, settings);
            Assert.HasCount(7894, tx.Witnesses[0].InvocationScript.ToArray());
            Assert.AreEqual(VerifyResult.OverSize, tx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));

            // Simulate post-hardfork activation via test override seam
            try
            {
                CryptoLib.SchemeStatusOverride = sid => sid == SignatureScheme.SlhDsaSha2128s ? SignatureSchemeStatus.Active : null;
                Assert.AreEqual(VerifyResult.Succeed, tx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));
            }
            finally
            {
                CryptoLib.SchemeStatusOverride = null;
            }
        }

        [TestMethod]
        public void RetiringSchemeUnifiedWitnessStillVerifiesForMigration()
        {
            ProtocolSettings settings = SaAndNativeWitnessSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var key = TestSignerKey.CreateMlDsa65(0x72);
            MintGas(snapshot, settings, key.NativeAddress, 10_00000000);
            Transaction tx = MakeUnifiedTx(key, settings);

            try
            {
                CryptoLib.SchemeStatusOverride = sid => sid == SignatureScheme.MlDsa65 ? SignatureSchemeStatus.Retiring : null;
                Assert.AreEqual(VerifyResult.Succeed, tx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));
                Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 50_000_000));

                CryptoLib.SchemeStatusOverride = sid => sid == SignatureScheme.MlDsa65 ? SignatureSchemeStatus.ReservedOrInactive : null;
                Assert.AreEqual(VerifyResult.OverSize, tx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));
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
            ProtocolSettings settings = SaAndNativeWitnessSettings;
            DataCache snapshot = CreateSnapshot(settings);

            var r1Order = Org.BouncyCastle.Asn1.Nist.NistNamedCurves.GetByName("P-256").N;
            var k1Order = Org.BouncyCastle.Asn1.Sec.SecNamedCurves.GetByName("secp256k1").N;

            foreach (var (sid, order) in new[] {
                (SignatureScheme.Secp256r1Sha256, r1Order),
                (SignatureScheme.Secp256k1Sha256, k1Order)
            })
            {
                var key = TestSignerKey.CreateEcdsa(0x49, sid);
                Transaction tx = MakeUnifiedTx(key, settings);
                Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 10_000_000));

                byte[] dnative = SmartAccountProtocol.ComputeNativeDigest(settings.Network, tx.Hash.GetSpan(), sid);
                byte[] lowSSig = key.Sign(dnative);
                Assert.IsTrue(CryptoLib.VerifySchemeSignature(sid, dnative, key.PublicKey, lowSSig));

                // Flip s -> n - s (malleable high-S signature) -> MUST reject!
                var sLow = new Org.BouncyCastle.Math.BigInteger(1, lowSSig, 32, 32);
                byte[] sHighBytes = order.Subtract(sLow).ToByteArrayUnsigned();
                byte[] highSSig = new byte[64];
                Buffer.BlockCopy(lowSSig, 0, highSSig, 0, 32);
                Buffer.BlockCopy(sHighBytes, 0, highSSig, 64 - sHighBytes.Length, sHighBytes.Length);

                Assert.IsFalse(CryptoLib.VerifySchemeSignature(sid, dnative, key.PublicKey, highSSig));
                tx.Witnesses[0].InvocationScript = BuildNativeUnifiedInvocation(sid, key.PublicKey, highSSig);
                Assert.IsFalse(tx.VerifyWitnesses(settings, snapshot, 10_000_000));
            }
        }

        [TestMethod]
        public void NonTransactionContainersAndUndeployedSmartAccountEnforceCeilingsAndWalletFeeSizing()
        {
            ProtocolSettings settings = SaAndNativeWitnessSettings;
            DataCache snapshot = CreateSnapshot(settings);

            // 1. Non-Transaction IVerifiable (ExtensiblePayload) with > 1,024 B witness MUST fail even post-activation
            var mlKey = TestSignerKey.CreateMlDsa65(0x61);
            var payload = new ExtensiblePayload
            {
                Category = "dBFT",
                ValidBlockStart = 0,
                ValidBlockEnd = 100,
                Sender = mlKey.NativeAddress,
                Data = new byte[] { 0x01 },
                Witness = new Witness
                {
                    InvocationScript = new byte[1025],
                    VerificationScript = mlKey.NativeVerifScript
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

            // 4. Wallet.CalculateNetworkFee sizes Track A ML-DSA-65 unified witness without throwing and covers full verification + size fee
            var walletKp = new Neo.Wallets.KeyPair(Enumerable.Repeat((byte)0x62, 32).ToArray(), SignatureScheme.MlDsa65);
            Contract walletContract = Neo.Wallets.Helper.CreateWalletContract(walletKp.SchemeId, walletKp.PublicKeyBytes);
            Assert.HasCount(3, walletContract.ParameterList);
            byte[] sizedInv = BuildNativeUnifiedInvocation(walletKp.SchemeId, walletKp.PublicKeyBytes, new byte[3309]);
            var txSized = new Transaction
            {
                Version = 0,
                Nonce = 101,
                SystemFee = 0,
                NetworkFee = 0,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers = [new Signer { Account = walletContract.ScriptHash, Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.PUSH1 },
                Witnesses = [new Witness { InvocationScript = sizedInv, VerificationScript = walletContract.Script }]
            };
            long calcFee = Neo.Wallets.Helper.CalculateNetworkFee(txSized, snapshot, settings);
            Assert.IsGreaterThan(7_864_538L + 5_268L * 1000L, calcFee);

            // 5. Wallet.CalculateNetworkFee caps witness execution strictly at MaxVerificationGas (1.5 GAS) without subtracting byte fee:
            //    a witness burning exactly (MaxVerificationGas - opcodeFee) succeeds on-chain at quoted NetworkFee = MaxVerificationGas + byteFee,
            //    while 1 datoshi more throws ArgumentException and fails VerifyStateDependent even with 5 GAS NetworkFee.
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
            Transaction probe = MakeCustomWitnessTx(MakeBurnScript(100_000_000));
            Assert.IsTrue(probe.VerifyWitness(settings, snapshot, probe.Sender, probe.Witnesses[0], cap, out long probeTotal));
            long opcodeFee = probeTotal - 100_000_000;

            Transaction boundary = MakeCustomWitnessTx(MakeBurnScript(cap - opcodeFee));
            long byteFee = boundary.Size * NativeContract.Policy.GetFeePerByte(snapshot);
            MintGas(snapshot, settings, boundary.Sender, 10_00000000);
            long quotedBoundary = Neo.Wallets.Helper.CalculateNetworkFee(boundary, snapshot, settings);
            Assert.AreEqual(cap + byteFee, quotedBoundary);
            boundary.NetworkFee = quotedBoundary;
            Assert.AreEqual(VerifyResult.Succeed, boundary.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));

            Transaction overCap = MakeCustomWitnessTx(MakeBurnScript(cap - opcodeFee + 1));
            MintGas(snapshot, settings, overCap.Sender, 10_00000000);
            Assert.ThrowsExactly<ArgumentException>(() => Neo.Wallets.Helper.CalculateNetworkFee(overCap, snapshot, settings));
            overCap.NetworkFee = 500_000_000;
            Assert.AreNotEqual(VerifyResult.Succeed, overCap.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));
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
            ProtocolSettings settings = SaAndNativeWitnessSettings;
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

            // 3. Block.RequiresTransactionChecks flags <= 1,024 B Track A (102 B) and Track B (67 B) witnesses
            var ecTrackA = TestSignerKey.CreateEcdsa(0x72, SignatureScheme.Secp256k1Sha256);
            var txTrackA = new Transaction
            {
                Version = 0,
                Nonce = 1,
                SystemFee = 0,
                NetworkFee = 10_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer { Account = ecTrackA.NativeAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [new Witness
                {
                    InvocationScript = BuildNativeUnifiedInvocation(ecTrackA.SchemeId, ecTrackA.PublicKey, new byte[64]),
                    VerificationScript = ecTrackA.NativeVerifScript,
                }],
            };
            Assert.IsLessThanOrEqualTo(Witness.LegacyMaxInvocationScript, txTrackA.Witnesses[0].InvocationScript.Length);
            Block blockA = MakeBlock(2);
            blockA.Transactions = [txTrackA];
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
            ProtocolSettings settings = SaAndNativeWitnessSettings;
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
                    new Signer { Account = dummySigner.NativeAddress, Scopes = WitnessScope.None },
                    new Signer { Account = dummySigner.ProxyAddress, Scopes = WitnessScope.None },
                ],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses =
                [
                    new Witness { InvocationScript = PushMinimal(new byte[55_000]), VerificationScript = dummySigner.NativeVerifScript },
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
                Signers = [new Signer { Account = dummySigner.NativeAddress, Scopes = WitnessScope.None }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [new Witness
                {
                    InvocationScript = BuildNativeUnifiedInvocation(dummySigner.SchemeId, dummySigner.PublicKey, new byte[64]),
                    VerificationScript = dummySigner.NativeVerifScript,
                }],
            };
            Assert.AreEqual(VerifyResult.Invalid, overflowFeeTx.VerifyStateIndependent(settings));

            // 2. [P1-5] Multi-witness MaxVerificationGas (1.5 GAS = 150,000,000 datoshi) upfront sum enforcement
            // Advance Ledger tip past ThresholdDelayBlocks so transaction ValidUntilBlock stays within MaxValidUntilBlockIncrement
            var (sa1, roster1) = SetupThresholdAccount(snapshot, settings, 10,
                Enumerable.Range(0, 10).Select(i => TestSignerKey.CreateMlDsa65((byte)(0x10 + i))).ToList());
            var (sa2, roster2) = SetupThresholdAccount(snapshot, settings, 10,
                Enumerable.Range(0, 10).Select(i => TestSignerKey.CreateMlDsa65((byte)(0x30 + i))).ToList());
            MintGas(snapshot, settings, sa1.ProxyAddress, 50_00000000);

            // Two 10-of-10 ML-DSA-65 SmartAccount witnesses (~80.61M * 2 = ~161.22M > 150M MaxVerificationGas) MUST fail closed!
            var twoHeavySaTx = new Transaction
            {
                Version = 0,
                Nonce = 8803,
                SystemFee = 0,
                NetworkFee = 300_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers =
                [
                    new Signer { Account = sa1.ProxyAddress, Scopes = WitnessScope.None },
                    new Signer { Account = sa2.ProxyAddress, Scopes = WitnessScope.None },
                ],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [],
            };
            byte[] d1 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, sa1.AccountId, 2UL, 1UL, twoHeavySaTx.Hash.GetSpan());
            byte[] d2 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, sa2.AccountId, 2UL, 1UL, twoHeavySaTx.Hash.GetSpan());
            twoHeavySaTx.Witnesses =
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
            ];
            Assert.IsFalse(twoHeavySaTx.VerifyWitnesses(settings, snapshot, 300_000_000));
            Assert.AreEqual(VerifyResult.InsufficientFunds, twoHeavySaTx.VerifyStateDependent(settings, snapshot, new TransactionVerificationContext(), []));

            // Track A ML-DSA-65 sponsor (~7.87M) + 10-of-10 ML-DSA-65 SmartAccount (~80.61M) = ~88.48M <= 150M succeeds!
            var sponsorPq = TestSignerKey.CreateMlDsa65(0x55);
            MintGas(snapshot, settings, sponsorPq.NativeAddress, 50_00000000);
            var sponsoredHeavyTx = new Transaction
            {
                Version = 0,
                Nonce = 8804,
                SystemFee = 0,
                NetworkFee = 200_000_000,
                ValidUntilBlock = 100,
                Attributes = [],
                Signers =
                [
                    new Signer { Account = sponsorPq.NativeAddress, Scopes = WitnessScope.None },
                    new Signer { Account = sa1.ProxyAddress, Scopes = WitnessScope.None },
                ],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [],
            };
            byte[] dSponsor = SmartAccountProtocol.ComputeNativeDigest(settings.Network, sponsoredHeavyTx.Hash.GetSpan(), sponsorPq.SchemeId);
            byte[] dSa1 = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, sa1.AccountId, 2UL, 1UL, sponsoredHeavyTx.Hash.GetSpan());
            sponsoredHeavyTx.Witnesses =
            [
                new Witness
                {
                    InvocationScript = BuildNativeUnifiedInvocation(sponsorPq.SchemeId, sponsorPq.PublicKey, sponsorPq.Sign(dSponsor)),
                    VerificationScript = sponsorPq.NativeVerifScript,
                },
                new Witness
                {
                    InvocationScript = PushMinimal(BuildThresholdProofBlob(roster1, roster1.Select(k => (k, k.Sign(dSa1))).ToList())),
                    VerificationScript = sa1.ProxyScript,
                },
            ];
            Assert.IsTrue(sponsoredHeavyTx.VerifyWitnesses(settings, snapshot, 200_000_000));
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
                Hardfork.HF_PostQuantum, null, cpu18,
                static pk => pk.Length == pk18Len && pk[0] == 0xA8,
                (msg, pk, sig) => VerifySynthetic(msg, pk, sig, pk18Len, sig18Len)));
            using var reg128 = CryptoLib.RegisterSchemeForTesting(new CryptoLib.SignatureSchemeInfo(
                scheme128, "SLH-DSA-256s-sim", "Hash", true, pk128Len, sig128Len,
                Hardfork.HF_PostQuantum, null, cpu128,
                static pk => pk.Length == pk128Len && pk[0] == 0xA8,
                (msg, pk, sig) => VerifySynthetic(msg, pk, sig, pk128Len, sig128Len)));
            using var regRetiring = CryptoLib.RegisterSchemeForTesting(new CryptoLib.SignatureSchemeInfo(
                schemeRetiringSim, "Legacy-PQ-Retiring-Sim", "Lattice", true, pk128Len, sig128Len,
                Hardfork.HF_PostQuantum, Hardfork.HF_PostQuantum, cpu128,
                static pk => pk.Length == pk128Len && pk[0] == 0xA8,
                (msg, pk, sig) => VerifySynthetic(msg, pk, sig, pk128Len, sig128Len)));

            ProtocolSettings settings = SaAndNativeWitnessSettings;
            DataCache snapshot = CreateSnapshot(settings);

            byte[] sec18 = MakeSyntheticSecret(0x5A);
            byte[] pk18 = MakeSyntheticPk(sec18, pk18Len);
            var key18 = TestSignerKey.CreateCustomForTesting(scheme18, pk18, d => MakeSyntheticSig(sec18, d, pk18, sig18Len));

            byte[] sec128 = MakeSyntheticSecret(0x9C);
            byte[] pk128 = MakeSyntheticPk(sec128, pk128Len);
            var key128 = TestSignerKey.CreateCustomForTesting(scheme128, pk128, d => MakeSyntheticSig(sec128, d, pk128, sig128Len));

            MintGas(snapshot, settings, key18.NativeAddress, 20_00000000);
            MintGas(snapshot, settings, key128.NativeAddress, 20_00000000);

            // 1. Dynamic getProtocolInfo & getSchemeInfo discover 0x12 and 0x80 without hardcoded 7-element limit
            var proto = (Neo.VM.Types.Array)InvokeReadOnly(snapshot, settings, "getProtocolInfo");
            var statuses = (Neo.VM.Types.Array)proto[7];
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

            // 2. Track A 39B unified witness with PUSHINT8 (0x12) & PUSHINT16 (0x80), including exact fee estimation
            Transaction tx18 = MakeUnifiedTx(key18, settings);
            Assert.AreEqual((byte)OpCode.PUSHINT8, tx18.Witnesses[0].InvocationScript.Span[0]);
            Assert.AreEqual(scheme18, tx18.Witnesses[0].InvocationScript.Span[1]);
            Assert.AreEqual(VerifyResult.Succeed, tx18.Verify(settings, snapshot, new TransactionVerificationContext(), []));
            long exactFee18 = SmartAccountProtocol.ComputeUnifiedWitnessFee(settings, snapshot, 0, pk18Len, sig18Len, cpu18, scheme18);
            Assert.IsFalse(tx18.VerifyWitnesses(settings, snapshot, exactFee18 - 1));
            Assert.IsTrue(tx18.VerifyWitnesses(settings, snapshot, exactFee18));
            // Verify wallet fee calculator handles both populated invocation AND empty invocation via accountScheme callback
            long calcPopulated18 = Neo.Wallets.Helper.CalculateNetworkFee(tx18, snapshot, settings);
            var tx18Unsigned = new Transaction
            {
                Version = tx18.Version,
                Nonce = tx18.Nonce,
                SystemFee = tx18.SystemFee,
                NetworkFee = tx18.NetworkFee,
                ValidUntilBlock = tx18.ValidUntilBlock,
                Attributes = [],
                Signers = tx18.Signers,
                Script = tx18.Script,
                Witnesses = [new Witness { InvocationScript = ReadOnlyMemory<byte>.Empty, VerificationScript = key18.NativeVerifScript }],
            };
            long calcWallet18 = Neo.Wallets.Helper.CalculateNetworkFeeCore(
                tx18Unsigned, snapshot, settings, accountScript: null,
                accountScheme: acc => acc == key18.NativeAddress ? scheme18 : (byte)0);
            Assert.AreEqual(calcPopulated18, calcWallet18);

            Transaction tx128 = MakeUnifiedTx(key128, settings);
            Assert.AreEqual((byte)OpCode.PUSHINT16, tx128.Witnesses[0].InvocationScript.Span[0]);
            Assert.AreEqual(scheme128, tx128.Witnesses[0].InvocationScript.Span[1]);
            Assert.AreEqual(0x00, tx128.Witnesses[0].InvocationScript.Span[2]);
            long exactFee128 = SmartAccountProtocol.ComputeUnifiedWitnessFee(settings, snapshot, 0, pk128Len, sig128Len, cpu128, scheme128);
            Assert.IsFalse(tx128.VerifyWitnesses(settings, snapshot, exactFee128 - 1));
            Assert.IsTrue(tx128.VerifyWitnesses(settings, snapshot, exactFee128));

            // Non-minimal scheme push (PUSHINT16 for scheme 2) MUST be rejected fail-closed!
            var ecKey = TestSignerKey.CreateEcdsa(0x39, SignatureScheme.Secp256k1Sha256);
            Transaction badMinTx = MakeUnifiedTx(ecKey, settings);
            byte[] ecSig = ecKey.Sign(SmartAccountProtocol.ComputeNativeDigest(settings.Network, badMinTx.Hash.GetSpan(), ecKey.SchemeId));
            badMinTx.Witnesses[0].InvocationScript = new byte[] { 0x01, 0x02, 0x00 }
                .Concat(PushMinimal(ecKey.PublicKey))
                .Concat(PushMinimal(ecSig))
                .ToArray();
            Assert.IsFalse(badMinTx.VerifyWitnesses(settings, snapshot, 10_000_000));

            // 3. Track B full SmartAccount lifecycle: ML-DSA-65 -> rotateCustody(0x12) -> verifyMessage -> CryptoLib.verifyByKeyHash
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
        public void TrackAKeyValidatorHeaderExtensibleCeilingsPreFilterAndMemoryPoolQuota()
        {
            ProtocolSettings settings = SaAndNativeWitnessSettings;
            DataCache snapshot = CreateSnapshot(settings);

            // 1. Track A KeyValidator parity on pluggable scheme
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
                    Hardfork.HF_PostQuantum,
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
            Assert.IsTrue(MakeUnifiedTx(goodKey, settings).VerifyWitnesses(settings, snapshot, 50_000_000));
            Assert.IsFalse(MakeUnifiedTx(badKey, settings).VerifyWitnesses(settings, snapshot, 50_000_000));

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

            // 3. Block.VerifyPayloadCeilings rejects non-template custom contract witness > 1,024 B post-HF_PostQuantum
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

            // 4. VerifyStateIndependent O(1) Track A/B structural pre-filter rejects commitment & bootstrap mismatches
            var mlKey = TestSignerKey.CreateMlDsa65(0x63);
            Transaction badCommitTx = MakeUnifiedTx(mlKey, settings);
            byte[] badNativeScript = mlKey.NativeVerifScript.ToArray();
            badNativeScript[4] ^= 0xFF;
            badCommitTx.Signers[0].Account = badNativeScript.ToScriptHash();
            badCommitTx.Witnesses[0].VerificationScript = badNativeScript;
            Assert.AreEqual(VerifyResult.Invalid, badCommitTx.VerifyStateIndependent(settings));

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
            MintGas(poolSnap, mempoolSettings, ecSigner.NativeAddress, 500_00000000);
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
                    Signers = [new Signer { Account = ecSigner.NativeAddress, Scopes = WitnessScope.CalledByEntry }],
                    Script = new byte[] { (byte)OpCode.RET },
                    Witnesses = [],
                };
                byte[] dn = SmartAccountProtocol.ComputeNativeDigest(mempoolSettings.Network, tx.Hash.GetSpan(), ecSigner.SchemeId);
                tx.Witnesses = [new Witness { InvocationScript = BuildNativeUnifiedInvocation(ecSigner.SchemeId, ecSigner.PublicKey, ecSigner.Sign(dn)), VerificationScript = ecSigner.NativeVerifScript }];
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
        public void Layer0TrackADecouplingSupportsStandaloneTrackAAndStaggeredSmartAccount()
        {
            // Case A: Track A only (SmartAccountEnabled = false) deploys NO SmartAccount native contract,
            // yet verifies stateless ML-DSA-65 Track A witnesses and rejects Track B proxy witnesses.
            ProtocolSettings trackAOnly = TestProtocolSettings.Default with
            {
                Hardforks = TestProtocolSettings.Default.Hardforks.SetItem(Hardfork.HF_PostQuantum, 1),
                PostQuantumWitnessHeight = 1,
                SmartAccountEnabled = false,
            };
            DataCache snapOnly = TestBlockchain.GetTestSnapshotCache();
            byte[] onPersistScript;
            using (var sb = new ScriptBuilder())
            {
                sb.EmitSysCall(ApplicationEngine.System_Contract_NativeOnPersist);
                onPersistScript = sb.ToArray();
            }
            using (ApplicationEngine onP1 = ApplicationEngine.Create(TriggerType.OnPersist, null, snapOnly, MakeBlock(1), trackAOnly, 10_000_000_000))
            {
                onP1.LoadScript(onPersistScript);
                Assert.AreEqual(VMState.HALT, onP1.Execute(), onP1.FaultException?.ToString());
                onP1.SnapshotCache.Commit();
            }
            Assert.IsNull(NativeContract.ContractManagement.GetContract(snapOnly, NativeContract.SmartAccount.Hash));
            var mlKey = TestSignerKey.CreateMlDsa65(0x41);
            MintGas(snapOnly, trackAOnly, mlKey.NativeAddress, 500_00000000);
            Transaction trackATx = MakeUnifiedTx(mlKey, trackAOnly);
            Assert.AreEqual(VerifyResult.Succeed, trackATx.VerifyStateDependent(trackAOnly, snapOnly, new TransactionVerificationContext(), []));
            Assert.IsTrue(trackATx.VerifyWitnesses(trackAOnly, snapOnly, 50_000_000));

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
            Assert.AreNotEqual(VerifyResult.Succeed, rejectedProxy.VerifyStateDependent(trackAOnly, snapOnly, new TransactionVerificationContext(), []));

            // Case B: Track A at height 1, SmartAccountActivationHeight at height 3
            ProtocolSettings staggered = TestProtocolSettings.Default with
            {
                Hardforks = TestProtocolSettings.Default.Hardforks.SetItem(Hardfork.HF_PostQuantum, 1),
                PostQuantumWitnessHeight = 1,
                SmartAccountActivationHeight = 3,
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
            // At Ledger.CurrentIndex == 2 (NextBlockIndex == 3 == SmartAccountActivationHeight), Track A succeeds; prior block 2 Application call faults
            Assert.IsTrue(MakeUnifiedTx(mlKey, staggered).VerifyWitnesses(staggered, snapStagger, 50_000_000));
            using (ApplicationEngine callEarly = InvokeNative(snapStagger, staggered, "getProtocolInfo", persistingBlock: MakeBlock(2)))
            {
                Assert.AreEqual(VMState.FAULT, callEarly.State);
            }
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
            var proto = (Neo.VM.Types.Array)InvokeReadOnly(snapStagger, staggered, "getProtocolInfo");
            Assert.AreEqual((BigInteger)3, proto[5].GetInteger()); // activationHeight = 3
            Assert.AreEqual((BigInteger)1, proto[6].GetInteger()); // pqWitnessHeight = 1 (< SmartAccountActivationHeight!)
        }

        [TestMethod]
        public void TrackAUnifiedCommitmentEnforcesSchemeTaggedKeyHashAndRejectsRawPkSha256()
        {
            ProtocolSettings settings = SaAndNativeWitnessSettings;
            DataCache snapshot = CreateSnapshot(settings);
            var mlKey = TestSignerKey.CreateMlDsa65(0x42);

            // Legacy unprefixed SHA256(pk) commitment script MUST be rejected
            byte[] legacyCommit = System.Security.Cryptography.SHA256.HashData(mlKey.PublicKey);
            byte[] legacyScript = Contract.CreateUnifiedSignatureRedeemScript(legacyCommit);
            Transaction legacyTx = new()
            {
                Version = 0,
                Nonce = 801,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer { Account = legacyScript.ToScriptHash(), Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [],
            };
            byte[] dnative = SmartAccountProtocol.ComputeNativeDigest(settings.Network, legacyTx.Hash.GetSpan(), mlKey.SchemeId);
            legacyTx.Witnesses = [new Witness { InvocationScript = BuildNativeUnifiedInvocation(mlKey.SchemeId, mlKey.PublicKey, mlKey.Sign(dnative)), VerificationScript = legacyScript }];
            Assert.AreEqual(VerifyResult.Invalid, legacyTx.VerifyStateIndependent(settings));
            Assert.IsFalse(legacyTx.VerifyWitnesses(settings, snapshot, 50_000_000));

            // Identical 32-byte raw public keys under two distinct schemes produce distinct addresses and cannot cross-verify
            const byte schemeA = 0x15;
            const byte schemeB = 0x16;
            byte[] sharedPk = Enumerable.Repeat((byte)0x5C, 32).ToArray();
            using var scopeA = CryptoLib.RegisterSchemeForTesting(new CryptoLib.SignatureSchemeInfo(
                schemeA, "Synth-A", "Test", true, 32, 64, Hardfork.HF_PostQuantum, null, 4096, _ => true, (d, p, s) => d.Length == 32 && p.SequenceEqual(sharedPk) && s.Length == 64));
            using var scopeB = CryptoLib.RegisterSchemeForTesting(new CryptoLib.SignatureSchemeInfo(
                schemeB, "Synth-B", "Test", true, 32, 64, Hardfork.HF_PostQuantum, null, 4096, _ => true, (d, p, s) => d.Length == 32 && p.SequenceEqual(sharedPk) && s.Length == 64));
            var keyA = TestSignerKey.CreateCustomForTesting(schemeA, sharedPk, _ => new byte[64]);
            var keyB = TestSignerKey.CreateCustomForTesting(schemeB, sharedPk, _ => new byte[64]);
            Assert.AreNotEqual(keyA.NativeAddress, keyB.NativeAddress);

            Transaction crossTx = new()
            {
                Version = 0,
                Nonce = 802,
                SystemFee = 0,
                NetworkFee = 50_000_000,
                ValidUntilBlock = 50,
                Attributes = [],
                Signers = [new Signer { Account = keyA.NativeAddress, Scopes = WitnessScope.CalledByEntry }],
                Script = new byte[] { (byte)OpCode.RET },
                Witnesses = [new Witness { InvocationScript = BuildNativeUnifiedInvocation(schemeB, sharedPk, new byte[64]), VerificationScript = keyA.NativeVerifScript }],
            };
            Assert.AreEqual(VerifyResult.Invalid, crossTx.VerifyStateIndependent(settings));
            Assert.IsFalse(crossTx.VerifyWitnesses(settings, snapshot, 50_000_000));
            Assert.IsTrue(MakeUnifiedTx(keyA, settings).VerifyWitnesses(settings, snapshot, 50_000_000));
            Assert.IsTrue(MakeUnifiedTx(keyB, settings).VerifyWitnesses(settings, snapshot, 50_000_000));
        }
    }
}
