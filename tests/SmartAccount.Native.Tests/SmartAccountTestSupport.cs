// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Cryptography;
using Neo.Extensions;
using Neo.Network.P2P;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.UnitTests.Extensions;
using Neo.VM;
using Neo.VM.Types;
using Neo.Wallets;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using ECCurve = Neo.Cryptography.ECC.ECCurve;

namespace Neo.UnitTests.SmartContract.Native
{
    internal static class SmartAccountTestSupport
    {
        internal static ProtocolSettings SaSettings => TestProtocolSettings.Default with
        {
            Hardforks = TestProtocolSettings.Default.Hardforks
                .SetItem(Hardfork.HF_PostQuantum, 0)
        };

        internal static ProtocolSettings SaAndNativeWitnessSettings => SaSettings with
        {
            PostQuantumWitnessHeight = 0
        };

        internal static DataCache CreateSnapshot(ProtocolSettings settings = null)
        {
            var snapshot = TestBlockchain.GetTestSnapshotCache();
            var effective = settings ?? SaAndNativeWitnessSettings;
            foreach (NativeContract contract in NativeContract.Contracts)
                Persist(snapshot, contract, effective);
            return snapshot;
        }

        internal static void MintGas(DataCache snapshot, ProtocolSettings settings, UInt160 account, BigInteger amount)
        {
            using ApplicationEngine engine = ApplicationEngine.Create(
                TriggerType.All, null, snapshot, persistingBlock: MakeBlock(1), settings: settings, gas: 10_000_000_000);
            engine.LoadScript(System.Array.Empty<byte>());
            NativeContract.GAS.Mint(engine, account, amount, false).GetAwaiter().GetResult();
            engine.SnapshotCache.Commit();
        }

        internal static void Persist(DataCache snapshot, NativeContract contract, ProtocolSettings settings, uint height = 1)
        {
            snapshot.DeleteContract(contract.Hash);
            snapshot.AddContract(contract.Hash, contract.GetContractState(settings, height));
        }

        internal static Block MakeBlock(uint index, ulong timestamp = 1_765_000_000_000) => new()
        {
            Header = new Header
            {
                Index = index,
                Timestamp = timestamp,
                PrevHash = UInt256.Zero,
                MerkleRoot = UInt256.Zero,
                NextConsensus = UInt160.Zero,
                Witness = new Witness
                {
                    InvocationScript = ReadOnlyMemory<byte>.Empty,
                    VerificationScript = ReadOnlyMemory<byte>.Empty
                }
            },
            Transactions = []
        };

        internal sealed class TestSignerKey
        {
            internal byte SchemeId { get; }
            internal byte[] PublicKey { get; }
            internal byte[] KeyHash { get; }
            internal UInt160 AccountId { get; }
            internal byte[] ProxyScript { get; }
            internal UInt160 ProxyAddress { get; }
            internal byte[] NativeCommitment { get; }
            internal byte[] NativeVerifScript { get; }
            internal UInt160 NativeAddress { get; }
            private readonly Func<byte[], byte[]> _signDigest;

            private TestSignerKey(byte schemeId, byte[] publicKey, Func<byte[], byte[]> signDigest)
            {
                SchemeId = schemeId;
                PublicKey = publicKey;
                KeyHash = CryptoLib.ComputeKeyHash(schemeId, publicKey);
                AccountId = SmartAccountProtocol.GetAccountIdFromKeyHash(KeyHash);
                ProxyScript = SmartAccountProtocol.CreateProxyScript(AccountId);
                ProxyAddress = ProxyScript.ToScriptHash();
                NativeCommitment = KeyHash;
                NativeVerifScript = Contract.CreateUnifiedSignatureRedeemScript(NativeCommitment);
                NativeAddress = NativeVerifScript.ToScriptHash();
                _signDigest = signDigest;
            }

            internal byte[] Sign(byte[] digest32)
            {
                if (digest32.Length != 32) throw new ArgumentException("Digest must be 32 bytes.");
                return _signDigest(digest32);
            }

            internal static TestSignerKey CreateMlDsa65(byte seedFill)
            {
                byte[] seed = Enumerable.Repeat(seedFill, 32).ToArray();
                return CreateMlDsa65(seed);
            }

            internal static TestSignerKey CreateMlDsa65(byte[] seed)
            {
                MLDsaPrivateKeyParameters priv = MLDsaPrivateKeyParameters.FromSeed(MLDsaParameters.ml_dsa_65, seed);
                byte[] pk = priv.GetPublicKeyEncoded();
                return new TestSignerKey(SignatureScheme.MlDsa65, pk, digest =>
                {
                    var signer = new MLDsaSigner(MLDsaParameters.ml_dsa_65, true);
                    signer.Init(true, priv);
                    signer.BlockUpdate(digest, 0, digest.Length);
                    return signer.GenerateSignature();
                });
            }

            internal static TestSignerKey CreateSlhDsa128s(byte seedFill)
            {
                byte[] skSeed = Enumerable.Repeat(seedFill, 16).ToArray();
                byte[] skPrf = Enumerable.Repeat((byte)(seedFill ^ 0x55), 16).ToArray();
                byte[] pkSeed = Enumerable.Repeat((byte)(seedFill ^ 0xAA), 16).ToArray();
                var gen = new Org.BouncyCastle.Crypto.Generators.SlhDsaKeyPairGenerator();
                var rng = new FixedSecureRandom([.. skSeed, .. skPrf, .. pkSeed]);
                gen.Init(new SlhDsaKeyGenerationParameters(rng, SlhDsaParameters.slh_dsa_sha2_128s));
                var kp = gen.GenerateKeyPair();
                var priv = (SlhDsaPrivateKeyParameters)kp.Private;
                byte[] pk = ((SlhDsaPublicKeyParameters)kp.Public).GetEncoded();
                return new TestSignerKey(SignatureScheme.SlhDsaSha2128s, pk, digest =>
                {
                    var signer = new SlhDsaSigner(SlhDsaParameters.slh_dsa_sha2_128s, true);
                    signer.Init(true, priv);
                    signer.BlockUpdate(digest, 0, digest.Length);
                    return signer.GenerateSignature();
                });
            }

            internal static TestSignerKey CreateEcdsa(byte seedFill, byte schemeId = SignatureScheme.Secp256r1Sha256)
            {
                byte[] priv = Enumerable.Repeat(seedFill, 32).ToArray();
                var kp = new KeyPair(priv, schemeId);
                return new TestSignerKey(schemeId, kp.PublicKeyBytes, digest => kp.Sign(digest));
            }

            internal static TestSignerKey CreateCustomForTesting(byte schemeId, byte[] publicKey, Func<byte[], byte[]> signDigest)
                => new(schemeId, publicKey, signDigest);
        }

        private sealed class FixedSecureRandom : Org.BouncyCastle.Security.SecureRandom
        {
            private readonly byte[] _seed;
            private int _pos;

            internal FixedSecureRandom(byte[] seed)
            {
                _seed = seed;
            }

            public override void NextBytes(byte[] buf) => NextBytes(buf.AsSpan());

            public override void NextBytes(Span<byte> buf)
            {
                for (int i = 0; i < buf.Length; i++)
                    buf[i] = _seed[_pos++ % _seed.Length];
            }
        }

        internal static byte[] PushMinimal(ReadOnlySpan<byte> data)
        {
            using ScriptBuilder sb = new();
            sb.EmitPush(data.ToArray());
            return sb.ToArray();
        }

        internal static byte[] BuildNativeUnifiedInvocation(byte schemeId, ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature)
        {
            using ScriptBuilder sb = new();
            sb.EmitPush((int)schemeId);
            sb.EmitPush(publicKey.ToArray());
            sb.EmitPush(signature.ToArray());
            return sb.ToArray();
        }

        internal static byte[] BuildSingleProofBlob(ReadOnlySpan<byte> signature)
        {
            byte[] blob = new byte[1 + signature.Length];
            blob[0] = SmartAccountProtocol.ProofTagSingle;
            signature.CopyTo(blob.AsSpan(1));
            return blob;
        }

        internal static byte[] BuildBootstrapProofBlob(byte schemeId, ReadOnlySpan<byte> publicKey, ReadOnlySpan<byte> signature)
        {
            byte[] blob = new byte[2 + publicKey.Length + signature.Length];
            blob[0] = SmartAccountProtocol.ProofTagBootstrap;
            blob[1] = schemeId;
            publicKey.CopyTo(blob.AsSpan(2));
            signature.CopyTo(blob.AsSpan(2 + publicKey.Length));
            return blob;
        }

        internal static byte[] BuildThresholdProofBlob(IReadOnlyList<TestSignerKey> fullSortedRoster,
            IReadOnlyList<(TestSignerKey Key, byte[] Signature)> pairs)
        {
            var sigByKeyHex = new Dictionary<string, byte[]>(pairs.Count);
            foreach (var (key, sig) in pairs)
                sigByKeyHex.Add(Convert.ToHexString(key.KeyHash), sig);

            ushort mask = 0;
            var orderedSigs = new List<byte[]>(pairs.Count);
            for (int i = 0; i < fullSortedRoster.Count; i++)
            {
                string hex = Convert.ToHexString(fullSortedRoster[i].KeyHash);
                if (sigByKeyHex.TryGetValue(hex, out byte[] sig))
                {
                    mask |= (ushort)(1 << i);
                    orderedSigs.Add(sig);
                }
            }
            if (orderedSigs.Count != pairs.Count)
                throw new ArgumentException("All threshold signers must belong to fullSortedRoster.");

            int len = 3 + orderedSigs.Sum(s => s.Length);
            byte[] blob = new byte[len];
            blob[0] = SmartAccountProtocol.ProofTagThreshold;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(1, 2), mask);
            int offset = 3;
            foreach (byte[] sig in orderedSigs)
            {
                sig.CopyTo(blob, offset);
                offset += sig.Length;
            }
            return blob;
        }

        internal static byte[] BuildSessionProofBlob(byte[] sessionKeyHash, ReadOnlySpan<byte> signature)
        {
            if (sessionKeyHash.Length != 32) throw new ArgumentException("Session keyHash must be 32 bytes.");
            byte[] blob = new byte[1 + 32 + signature.Length];
            blob[0] = SmartAccountProtocol.ProofTagSession;
            sessionKeyHash.CopyTo(blob.AsSpan(1));
            signature.CopyTo(blob.AsSpan(33));
            return blob;
        }

        internal static byte[] BuildThresholdBootstrapProofBlob(byte thresholdM, IReadOnlyList<TestSignerKey> sortedRoster,
            IReadOnlyList<(TestSignerKey Key, byte[] Signature)> pairs)
        {
            var sigByKeyHex = new Dictionary<string, byte[]>(pairs.Count);
            foreach (var (key, sig) in pairs)
                sigByKeyHex.Add(Convert.ToHexString(key.KeyHash), sig);

            ushort mask = 0;
            var orderedSigs = new List<byte[]>(pairs.Count);
            int totalBytes = 3 + 2;
            for (int i = 0; i < sortedRoster.Count; i++)
            {
                TestSignerKey member = sortedRoster[i];
                totalBytes += 1 + member.PublicKey.Length;
                string hex = Convert.ToHexString(member.KeyHash);
                if (sigByKeyHex.TryGetValue(hex, out byte[] sig))
                {
                    mask |= (ushort)(1 << i);
                    orderedSigs.Add(sig);
                    totalBytes += sig.Length;
                }
            }
            if (orderedSigs.Count != pairs.Count)
                throw new ArgumentException("All threshold genesis signers must belong to sortedRoster.");

            byte[] blob = new byte[totalBytes];
            blob[0] = SmartAccountProtocol.ProofTagBootstrapThreshold;
            blob[1] = thresholdM;
            blob[2] = (byte)sortedRoster.Count;
            int offset = 3;
            foreach (TestSignerKey member in sortedRoster)
            {
                blob[offset++] = member.SchemeId;
                member.PublicKey.CopyTo(blob, offset);
                offset += member.PublicKey.Length;
            }
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(blob.AsSpan(offset, 2), mask);
            offset += 2;
            foreach (byte[] sig in orderedSigs)
            {
                sig.CopyTo(blob, offset);
                offset += sig.Length;
            }
            return blob;
        }

        internal static ContractParameter MembersParam(byte[][] hashes) => new(ContractParameterType.Array)
        {
            Value = hashes.Select(h => new ContractParameter(ContractParameterType.ByteArray) { Value = h }).ToList()
        };

        internal static void SortMembersAscending(byte[][] members) =>
            System.Array.Sort(members, Comparer<byte[]>.Create((a, b) => a.AsSpan().SequenceCompareTo(b)));

        internal static ApplicationEngine InvokeNative(DataCache snapshot, ProtocolSettings settings, string method,
            Transaction container = null, Block persistingBlock = null, long gas = 10_000_000_000, params object[] args)
        {
            using ScriptBuilder sb = new();
            sb.EmitDynamicCall(NativeContract.SmartAccount.Hash, method, CallFlags.All, args);
            ApplicationEngine engine = ApplicationEngine.Create(
                TriggerType.Application,
                container,
                snapshot,
                persistingBlock: persistingBlock,
                settings: settings,
                gas: gas);
            engine.LoadScript(sb.ToArray());
            engine.Execute();
            return engine;
        }

        internal static StackItem InvokeReadOnly(DataCache snapshot, ProtocolSettings settings, string method, params object[] args)
        {
            using ApplicationEngine engine = InvokeNative(snapshot, settings, method, args: args);
            Assert.AreEqual(VMState.HALT, engine.State, engine.FaultException?.ToString());
            return engine.ResultStack.Pop();
        }

        internal static void RegisterKeyOnChain(DataCache snapshot, ProtocolSettings settings, TestSignerKey key, uint blockIndex = 1)
        {
            using ApplicationEngine reg = InvokeNative(snapshot, settings, "registerKey", persistingBlock: MakeBlock(blockIndex),
                args: [(BigInteger)key.SchemeId, key.PublicKey]);
            Assert.AreEqual(VMState.HALT, reg.State, reg.FaultException?.ToString());
            reg.SnapshotCache.Commit();
        }

        internal static void BootstrapAccountOnChain(DataCache snapshot, ProtocolSettings settings, TestSignerKey key, uint blockIndex = 1)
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
                Witnesses = [],
            };
            byte[] dsatx = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash, key.AccountId, 0UL, 0UL, tx.Hash.GetSpan());
            byte[] proof = BuildBootstrapProofBlob(key.SchemeId, key.PublicKey, key.Sign(dsatx));
            tx.Witnesses = [new Witness { InvocationScript = PushMinimal(proof), VerificationScript = key.ProxyScript }];

            using ApplicationEngine app = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(blockIndex), settings, 1_000_000_000);
            app.LoadScript(script);
            Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
            app.SnapshotCache.Commit();
        }
    }
}
