// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Cryptography;
using Neo.Extensions;
using Neo.Json;
using Neo.Network.P2P;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Manifest;
using Neo.SmartContract.Native;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Neo.UnitTests.SmartContract.Native
{
    [TestClass]
    public class UT_SmartAccount_VectorsAndAbi
    {
        public TestContext TestContext { get; set; }

        [TestMethod]
        public void SchemaOneRecordConstructorsPreserveCountersAndWireBoundaries()
        {
            byte[] hash = Enumerable.Repeat((byte)1, SmartAccountProtocol.KeyHashSize).ToArray();
            var target = SmartAccountProtocol.GetAccountIdFromKeyHash(hash);
            var control = new AccountControlRecord(SignatureScheme.MlDsa65, hash, SmartAccountProtocol.ModeThreshold, 7, 8, 9, 10);
            var roster = new ThresholdRosterRecord(1, [hash]);
            var proposal = new PendingThresholdRecord(hash, 10, 20, 7, 8, 1, [hash]);
            var session = new SessionKeyRecord(SmartAccountProtocol.SessionScopeDirectContract, 30, target, 23, 7, 8, 9);
            var recovery = new PendingRecoveryRecord(hash, SignatureScheme.MlDsa65, hash, 10, 20, 7, 10);

            static void Check<T>(T record, Func<T, byte[]> encode, Func<ReadOnlyMemory<byte>, T> decode,
                int expectedSize, int field, byte invalid)
            {
                byte[] raw = encode(record);
                Assert.HasCount(expectedSize, raw);
                Assert.AreSequenceEqual(raw, encode(decode(raw)));
                Assert.ThrowsExactly<FormatException>(() => decode(raw.AsMemory(0, raw.Length - 1)));
                byte original = raw[field];
                raw[field] = invalid;
                Assert.ThrowsExactly<FormatException>(() => decode(raw));
                raw[field] = original;
                raw[0] = 0;
                Assert.ThrowsExactly<FormatException>(() => decode(raw));
            }

            Check(control, SmartAccountRecordCodec.EncodeControl, SmartAccountRecordCodec.DecodeControl, 67, 34, 2);
            Check(roster, SmartAccountRecordCodec.EncodeRoster, SmartAccountRecordCodec.DecodeRoster, 35, 1, 2);
            Check(proposal, SmartAccountRecordCodec.EncodeProposal, SmartAccountRecordCodec.DecodeProposal, 93, 57, 2);
            Check(session, SmartAccountRecordCodec.EncodeSession, SmartAccountRecordCodec.DecodeSession, 58, 1, 0);
            Check(recovery, SmartAccountRecordCodec.EncodePendingRecovery, SmartAccountRecordCodec.DecodePendingRecovery, 90, 33, 0);
            var decoded = SmartAccountRecordCodec.DecodeControl(SmartAccountRecordCodec.EncodeControl(control));
            Assert.AreEqual((7UL, 8UL, 9UL, 10UL),
                (decoded.AuthorityEpoch, decoded.RosterGen, decoded.SessionEpoch, decoded.GuardianGen));

            var granted = SmartAccountRecordCodec.EncodeSession(session);
            var revoked = SmartAccountRecordCodec.EncodeRevokedSessionTombstone(7, 8, 9);
            Assert.IsTrue(SmartAccountRecordCodec.IsCurrentSessionSlot(granted, control, out bool wasRevoked));
            Assert.IsFalse(wasRevoked);
            Assert.IsTrue(SmartAccountRecordCodec.IsCurrentSessionSlot(revoked, control, out wasRevoked));
            Assert.IsTrue(wasRevoked);
            foreach (var (ep, gen, se) in new[] { (8UL, 8UL, 9UL), (7UL, 9UL, 9UL), (7UL, 8UL, 10UL) })
            {
                var newer = new AccountControlRecord(control.CustodySchemeId, hash, control.Mode, ep, gen, se, 10);
                Assert.IsFalse(SmartAccountRecordCodec.IsCurrentSessionSlot(granted, newer, out _));
                Assert.IsFalse(SmartAccountRecordCodec.IsCurrentSessionSlot(revoked, newer, out _));
            }
            foreach (var (offset, length) in new[] { (0, 1), (1, 1), (6, 20), (26, 8), (34, 8) })
            {
                byte[] invalid = granted.ToArray();
                invalid.AsSpan(offset, length).Clear();
                Assert.ThrowsExactly<FormatException>(() => SmartAccountRecordCodec.IsCurrentSessionSlot(invalid, control, out _));
                Assert.ThrowsExactly<FormatException>(() => SmartAccountRecordCodec.DecodeSession(invalid));
            }
            Assert.ThrowsExactly<FormatException>(() => SmartAccountRecordCodec.IsCurrentSessionSlot(revoked.AsMemory(1), control, out _));

            const int iterations = 1024;
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < iterations; i++)
                GC.KeepAlive(SmartAccountRecordCodec.DecodeSession(granted));
            long decodedBytes = GC.GetAllocatedBytesForCurrentThread() - start;
            start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < iterations; i++)
                if (!SmartAccountRecordCodec.IsCurrentSessionSlot(granted, control, out _))
                    Assert.Fail("The session generation changed during measurement.");
            long slotBytes = GC.GetAllocatedBytesForCurrentThread() - start;
            TestContext.WriteLine($"Session check B/op: decode={decodedBytes / iterations}, slot={slotBytes / iterations}");
            Assert.AreEqual(0L, slotBytes);
        }

        [TestMethod]
        public void RosterHashBuffersStayBoundedAndPreserveWireBytes()
        {
            var keys = Enumerable.Range(1, 10).Select(i => Enumerable.Repeat((byte)i, 32).ToArray()).ToArray();
            foreach (int count in new[] { 0, 1, 10 })
            {
                var roster = keys[..count];
                byte m = (byte)count;
                var body = new byte[] { m, m }.Concat(roster.SelectMany(k => k)).ToArray();
                byte[] Digest(string prefix) => System.Security.Cryptography.SHA256.HashData(
                    Convert.FromHexString(prefix).Concat(body).ToArray());
                Assert.AreSequenceEqual(Digest("04030201"),
                    SmartAccountProtocol.ComputeProposeThresholdPayloadHash(0x01020304, m, roster));
                Assert.AreSequenceEqual(Digest("040302010000000000000000"),
                    SmartAccountProtocol.ComputeSetGuardiansPayloadHash(0x01020304, 0, m, roster));
                Assert.AreSequenceEqual(Digest("040302010102030405060708"),
                    SmartAccountProtocol.ComputeSetGuardiansPayloadHash(0x01020304, 0x0102030405060708, m, roster));
                if (count == 0) continue;
                SmartAccountProtocol.ComputeThresholdGenesisAccountId(m, roster, out byte[] genesis);
                Assert.AreSequenceEqual(Digest("02"), genesis);
            }

            var tooMany = keys.Append(keys[0]).ToArray();
            Assert.ThrowsExactly<FormatException>(() => SmartAccountProtocol.ComputeSetGuardiansPayloadHash(1, 0, 1, tooMany));
            Assert.ThrowsExactly<FormatException>(() => SmartAccountProtocol.ComputeProposeThresholdPayloadHash(1, 1, tooMany));
            Assert.ThrowsExactly<FormatException>(() => SmartAccountProtocol.ComputeProposeThresholdPayloadHash(1, 1, [new byte[31]]));
            Assert.ThrowsExactly<FormatException>(() => SmartAccountProtocol.ComputeThresholdGenesisAccountId(1, [keys[1], keys[0]], out _));
            Assert.ThrowsExactly<FormatException>(() => SmartAccountProtocol.ComputeThresholdGenesisAccountId(1, [new byte[31]], out _));

            void HashRoster()
            {
                SmartAccountProtocol.ComputeProposeThresholdPayloadHash(1, 7, keys);
                SmartAccountProtocol.ComputeSetGuardiansPayloadHash(1, 3, 7, keys);
                SmartAccountProtocol.ComputeThresholdGenesisAccountId(7, keys, out _);
            }
            for (int i = 0; i < 64; i++) HashRoster();
            const int iterations = 512;
            long start = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < iterations; i++) HashRoster();
            long allocated = (GC.GetAllocatedBytesForCurrentThread() - start) / iterations;
            TestContext.WriteLine($"Managed bytes per set of three roster hashes: {allocated}");
            // Allow the three result hashes, UInt160 and runtime overhead, but no 320+ byte staging arrays.
            Assert.IsLessThan(512L, allocated, $"Roster hash allocation per three operations: {allocated} B");
        }

        [TestMethod]
        public void SessionWireRefinementMatchesSharedVectors()
        {
            using var fixture = JsonDocument.Parse(File.ReadAllBytes(
                Path.Combine(AppContext.BaseDirectory, "session-slot-refinement.json")));
            var rows = fixture.RootElement;
            Assert.AreEqual(3, rows.GetArrayLength());
            int checks = 0;
            foreach (var row in rows.EnumerateArray())
            {
                byte[] Hex(string field) => Convert.FromHexString(row.GetProperty(field).GetString()!);
                ulong Number(string field) => row.GetProperty(field).GetUInt64();
                ulong ep = Number("epoch"), gen = Number("rosterGen"), se = Number("sessionEpoch");
                var record = new SessionKeyRecord(row.GetProperty("scope").GetByte(), row.GetProperty("validUntil").GetUInt32(),
                    new UInt160(Hex("contractWireHex")), Number("maxFee"), ep, gen, se);
                byte[] active = Hex("sessionHex"), revoked = Hex("revokedHex");
                Assert.AreSequenceEqual(active, SmartAccountRecordCodec.EncodeSession(record));
                Assert.AreSequenceEqual(revoked, SmartAccountRecordCodec.EncodeRevokedSessionTombstone(ep, gen, se));
                var decoded = SmartAccountRecordCodec.DecodeSession(active);
                Assert.AreEqual((record.ScopeMode, record.ValidUntilBlock, record.AllowedContract, record.MaxFeePerTx, ep, gen, se),
                    (decoded.ScopeMode, decoded.ValidUntilBlock, decoded.AllowedContract, decoded.MaxFeePerTx,
                        decoded.Epoch, decoded.RosterGen, decoded.SessionEpoch));
                Assert.IsTrue(SmartAccountRecordCodec.IsRevokedSessionTombstone(revoked, out var a, out var b, out var c));
                Assert.AreEqual((ep, gen, se), (a, b, c));

                var control = new AccountControlRecord(SignatureScheme.MlDsa65, new byte[SmartAccountProtocol.KeyHashSize],
                    SmartAccountProtocol.ModeSingleKey, ep, gen, se, 0);
                // One exact match, then every nonempty subset of the three counters at each bit.
                for (int subset = 0; subset < 8; subset++)
                for (int bit = 0; bit < (subset == 0 ? 1 : 64); bit++)
                {
                    ulong delta = 1UL << bit;
                    control.AuthorityEpoch = ep ^ ((subset & 1) != 0 ? delta : 0UL);
                    control.RosterGen = gen ^ ((subset & 2) != 0 ? delta : 0UL);
                    control.SessionEpoch = se ^ ((subset & 4) != 0 ? delta : 0UL);
                    Assert.AreEqual(subset == 0, SmartAccountRecordCodec.IsCurrentSessionSlot(active, control, out bool flag));
                    Assert.IsFalse(flag);
                    Assert.AreEqual(subset == 0, SmartAccountRecordCodec.IsCurrentSessionSlot(revoked, control, out flag));
                    Assert.IsTrue(flag);
                    checks += 2;
                }
            }
            TestContext.WriteLine($"Native session slot comparisons: {checks}");
        }

        private static JsonDocument LoadVectors() => JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "vectors.json")));

        private static JsonDocument LoadAbi() => JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "smartaccount-native.abi.json")));

        [TestMethod]
        public void CoreContractHashAndInteropHashesMatchGoldenVectors()
        {
            using JsonDocument doc = LoadVectors();
            JsonElement root = doc.RootElement;

            Assert.AreEqual(SmartAccountProtocol.ProfileDigestHex, root.GetProperty("profileDigest").GetString());
            Assert.AreEqual(
                root.GetProperty("interop4").GetProperty("ContractCall").GetString(),
                BitConverter.ToString(BitConverter.GetBytes(ApplicationEngine.System_Contract_Call)).Replace("-", "").ToLowerInvariant());

            JsonElement core = root.GetProperty("core");
            Assert.AreEqual(core.GetProperty("wireHex").GetString(),
                Convert.ToHexString(NativeContract.SmartAccount.Hash.ToArray()).ToLowerInvariant());
            Assert.AreEqual(core.GetProperty("displayHex").GetString(),
                NativeContract.SmartAccount.Hash.ToString());
        }

        [TestMethod]
        public void ScriptsAndSigningDomainsMatchGoldenVectorsByteForByte()
        {
            using JsonDocument doc = LoadVectors();
            JsonElement fixtures = doc.RootElement.GetProperty("fixtures");
            JsonElement domains = doc.RootElement.GetProperty("signingDomains");

            uint magic = fixtures.GetProperty("networkMagicMainnet").GetUInt32();
            byte[] txHash = Convert.FromHexString(fixtures.GetProperty("txHashWireHex").GetString()!);

            byte[] samplePk04 = new byte[1952];
            samplePk04[0] = 0x04;
            for (int i = 1; i < 32; i++) samplePk04[i] = (byte)i;
            Array.Fill(samplePk04, (byte)0xaa, 32, 1952 - 32);

            byte[] keyHash = CryptoLib.ComputeKeyHash(SignatureScheme.MlDsa65, samplePk04);
            Assert.AreEqual(fixtures.GetProperty("sampleKeyHash04Hex").GetString(),
                Convert.ToHexString(keyHash).ToLowerInvariant());

            UInt160 accountId = SmartAccountProtocol.GetAccountIdFromKeyHash(keyHash);
            Assert.AreEqual(fixtures.GetProperty("sampleAccountIdWireHex").GetString(),
                Convert.ToHexString(accountId.ToArray()).ToLowerInvariant());

            byte[] commit = CryptoLib.ComputeKeyHash(SignatureScheme.MlDsa65, samplePk04);
            Assert.AreSequenceEqual(keyHash, commit);

            byte[] proxyScript = SmartAccountProtocol.CreateProxyScript(accountId);
            Assert.AreEqual(fixtures.GetProperty("smartAccountProxyScriptHex").GetString(),
                Convert.ToHexString(proxyScript).ToLowerInvariant());
            Assert.AreEqual(fixtures.GetProperty("smartAccountProxyAddressWireHex").GetString(),
                Convert.ToHexString(proxyScript.ToScriptHash().ToArray()).ToLowerInvariant());
            Assert.AreEqual(fixtures.GetProperty("smartAccountProxyAddressBase58").GetString(),
                Neo.Wallets.Helper.ToAddress(proxyScript.ToScriptHash(), 0x35));

            JsonElement tgJson = fixtures.GetProperty("thresholdGenesis2of3");
            byte[][] tgMembers = tgJson.GetProperty("membersHex").EnumerateArray()
                .Select(x => Convert.FromHexString(x.GetString()!))
                .ToArray();
            UInt160 tgAccountId = SmartAccountProtocol.ComputeThresholdGenesisAccountId(
                (byte)tgJson.GetProperty("thresholdM").GetInt32(), tgMembers, out byte[] tgHash);
            Assert.AreEqual(tgJson.GetProperty("genesisHashHex").GetString(),
                Convert.ToHexString(tgHash).ToLowerInvariant());
            Assert.AreEqual(tgJson.GetProperty("accountIdWireHex").GetString(),
                Convert.ToHexString(tgAccountId.ToArray()).ToLowerInvariant());
            byte[] tgProxyScript = SmartAccountProtocol.CreateProxyScript(tgAccountId);
            Assert.AreEqual(tgJson.GetProperty("proxyScriptHex").GetString(),
                Convert.ToHexString(tgProxyScript).ToLowerInvariant());
            Assert.AreEqual(tgJson.GetProperty("proxyAddressWireHex").GetString(),
                Convert.ToHexString(tgProxyScript.ToScriptHash().ToArray()).ToLowerInvariant());
            Assert.AreEqual(tgJson.GetProperty("proxyAddressBase58").GetString(),
                Neo.Wallets.Helper.ToAddress(tgProxyScript.ToScriptHash(), 0x35));

            // 2. DsaTx
            byte[] dsatx = SmartAccountProtocol.ComputeTxDigest(magic, NativeContract.SmartAccount.Hash, accountId, 1UL, 0UL, txHash);
            Assert.AreEqual(domains.GetProperty("DsaTx").GetProperty("digestHex").GetString(),
                Convert.ToHexString(dsatx).ToLowerInvariant());
            CheckSigningDomainBoundaries(accountId);

            // 3. DsaAdmin Rotate
            byte[] newKeyHash7 = CryptoLib.ComputeKeyHash(SignatureScheme.SlhDsaSha2128s, Enumerable.Repeat((byte)0x77, 32).ToArray());
            uint expiry = 1_234_567;
            byte[] rotPayload = SmartAccountProtocol.ComputeRotatePayloadHash(SignatureScheme.SlhDsaSha2128s, newKeyHash7, expiry);
            byte[] rotDigest = SmartAccountProtocol.ComputeAdminDigest(magic, NativeContract.SmartAccount.Hash, accountId, 1UL, 0UL,
                SmartAccountProtocol.AdminActionRotate, rotPayload);
            Assert.AreEqual(domains.GetProperty("DsaAdminRotate").GetProperty("payloadHashHex").GetString(),
                Convert.ToHexString(rotPayload).ToLowerInvariant());
            Assert.AreEqual(domains.GetProperty("DsaAdminRotate").GetProperty("digestHex").GetString(),
                Convert.ToHexString(rotDigest).ToLowerInvariant());

            // 4. DsaAdmin ProposeThreshold
            byte[][] members = [keyHash, newKeyHash7, CryptoLib.ComputeKeyHash(SignatureScheme.Secp256r1Sha256, Enumerable.Repeat((byte)0x02, 33).ToArray())];
            SmartAccountTestSupport.SortMembersAscending(members);
            byte[] propPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(expiry, 2, members);
            byte[] rid32 = SmartAccountProtocol.ComputeAdminDigest(magic, NativeContract.SmartAccount.Hash, accountId, 1UL, 0UL,
                SmartAccountProtocol.AdminActionProposeThreshold, propPayload);
            Assert.AreEqual(domains.GetProperty("DsaAdminProposeThreshold").GetProperty("payloadHashHex").GetString(),
                Convert.ToHexString(propPayload).ToLowerInvariant());
            Assert.AreEqual(domains.GetProperty("DsaAdminProposeThreshold").GetProperty("ridHex").GetString(),
                Convert.ToHexString(rid32).ToLowerInvariant());

            var exit = domains.GetProperty("DsaAdminReturnToSingle");
            byte[] returnPayload = SmartAccountProtocol.ComputeProposeThresholdPayloadHash(expiry, 0, [keyHash]);
            byte[] returnRid = SmartAccountProtocol.ComputeAdminDigest(magic, NativeContract.SmartAccount.Hash, accountId, 2UL, 1UL,
                SmartAccountProtocol.AdminActionProposeThreshold, returnPayload);
            Assert.AreEqual(exit.GetProperty("payloadHashHex").GetString(), Convert.ToHexStringLower(returnPayload));
            Assert.AreEqual(exit.GetProperty("ridHex").GetString(), Convert.ToHexStringLower(returnRid));

            // 5. DsaAdmin CancelThreshold
            byte[] cancelDigest = SmartAccountProtocol.ComputeAdminDigest(magic, NativeContract.SmartAccount.Hash, accountId, 2UL, 1UL,
                SmartAccountProtocol.AdminActionCancelThreshold, rid32);
            Assert.AreEqual(domains.GetProperty("DsaAdminCancelThreshold").GetProperty("digestHex").GetString(),
                Convert.ToHexString(cancelDigest).ToLowerInvariant());

            // 6. DsaMsg + Session Grant / Revoke
            byte[] msgDigest = SmartAccountProtocol.ComputeMessageDigest(magic, NativeContract.SmartAccount.Hash, accountId, 1UL, 0UL,
                Encoding.UTF8.GetBytes("app.neo.org"), txHash);
            Assert.AreEqual(domains.GetProperty("DsaMsg").GetProperty("digestHex").GetString(),
                Convert.ToHexString(msgDigest).ToLowerInvariant());

            JsonElement grantJson = domains.GetProperty("DsaAdminGrantSession");
            byte[] sessKeyHash = Convert.FromHexString(grantJson.GetProperty("sessionKeyHashHex").GetString()!);
            var allowedContract = new UInt160(Convert.FromHexString(grantJson.GetProperty("allowedContractWireHex").GetString()!));
            byte[] grantPayload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(
                sessKeyHash, SmartAccountProtocol.SessionScopeCalledByGuard, allowedContract, 1_500_000, 100_000_000UL, expiry, 0UL);
            byte[] grantDigest = SmartAccountProtocol.ComputeAdminDigest(magic, NativeContract.SmartAccount.Hash, accountId, 1UL, 0UL,
                SmartAccountProtocol.AdminActionGrantSession, grantPayload);
            Assert.AreEqual(grantJson.GetProperty("payloadHashHex").GetString(),
                Convert.ToHexString(grantPayload).ToLowerInvariant());
            Assert.AreEqual(grantJson.GetProperty("digestHex").GetString(),
                Convert.ToHexString(grantDigest).ToLowerInvariant());

            byte[] revokePayload = SmartAccountProtocol.ComputeRevokeSessionPayloadHash(sessKeyHash, expiry);
            byte[] revokeDigest = SmartAccountProtocol.ComputeAdminDigest(magic, NativeContract.SmartAccount.Hash, accountId, 1UL, 0UL,
                SmartAccountProtocol.AdminActionRevokeSession, revokePayload);
            Assert.AreEqual(domains.GetProperty("DsaAdminRevokeSession").GetProperty("digestHex").GetString(),
                Convert.ToHexString(revokeDigest).ToLowerInvariant());

            // 7. Guardians, Recovery & RevokeAllSessions
            byte[][] guardians = [keyHash, newKeyHash7, CryptoLib.ComputeKeyHash(SignatureScheme.Secp256r1Sha256, Enumerable.Repeat((byte)0x03, 33).ToArray())];
            SmartAccountTestSupport.SortMembersAscending(guardians);
            ulong sgGen = domains.GetProperty("DsaAdminSetGuardians").GetProperty("guardianGen").GetUInt64();
            byte[] setGuardPayload = SmartAccountProtocol.ComputeSetGuardiansPayloadHash(expiry, sgGen, 2, guardians);
            byte[] setGuardDigest = SmartAccountProtocol.ComputeAdminDigest(magic, NativeContract.SmartAccount.Hash, accountId, 1UL, 0UL,
                SmartAccountProtocol.AdminActionSetGuardians, setGuardPayload);
            Assert.AreEqual(domains.GetProperty("DsaAdminSetGuardians").GetProperty("payloadHashHex").GetString(),
                Convert.ToHexString(setGuardPayload).ToLowerInvariant());
            Assert.AreEqual(domains.GetProperty("DsaAdminSetGuardians").GetProperty("digestHex").GetString(),
                Convert.ToHexString(setGuardDigest).ToLowerInvariant());

            byte[] initRecPayload = SmartAccountProtocol.ComputeInitiateRecoveryPayloadHash(SignatureScheme.SlhDsaSha2128s, newKeyHash7, expiry);
            byte[] recRid = SmartAccountProtocol.ComputeGuardianDigest(magic, NativeContract.SmartAccount.Hash, accountId, 1UL, 1UL,
                SmartAccountProtocol.GuardianActionInitiateRecovery, initRecPayload);
            Assert.AreEqual(domains.GetProperty("DsaGuardianInitiateRecovery").GetProperty("payloadHashHex").GetString(),
                Convert.ToHexString(initRecPayload).ToLowerInvariant());
            Assert.AreEqual(domains.GetProperty("DsaGuardianInitiateRecovery").GetProperty("ridHex").GetString(),
                Convert.ToHexString(recRid).ToLowerInvariant());

            byte[] cancelRecDigest = SmartAccountProtocol.ComputeAdminDigest(magic, NativeContract.SmartAccount.Hash, accountId, 1UL, 0UL,
                SmartAccountProtocol.AdminActionCancelRecovery, recRid);
            Assert.AreEqual(domains.GetProperty("DsaAdminCancelRecovery").GetProperty("digestHex").GetString(),
                Convert.ToHexString(cancelRecDigest).ToLowerInvariant());

            byte[] revokeAllPayload = SmartAccountProtocol.ComputeRevokeAllSessionsPayloadHash(expiry, 0UL);
            byte[] revokeAllDigest = SmartAccountProtocol.ComputeAdminDigest(magic, NativeContract.SmartAccount.Hash, accountId, 1UL, 0UL,
                SmartAccountProtocol.AdminActionRevokeAllSessions, revokeAllPayload);
            Assert.AreEqual(domains.GetProperty("DsaAdminRevokeAllSessions").GetProperty("payloadHashHex").GetString(),
                Convert.ToHexString(revokeAllPayload).ToLowerInvariant());
            Assert.AreEqual(domains.GetProperty("DsaAdminRevokeAllSessions").GetProperty("digestHex").GetString(),
                Convert.ToHexString(revokeAllDigest).ToLowerInvariant());
        }

        private static void CheckSigningDomainBoundaries(UInt160 accountId)
        {
            // Independent hashes computed from the protocol with Python struct.pack and the JS SDK.
            const uint network = 0x89abcdef;
            const ulong epoch = 0x0123456789abcdef, generation = 0xfedcba9876543210;
            var core = NativeContract.SmartAccount.Hash;
            byte[] domain = Enumerable.Range(0, 256).Select(i => (byte)i).ToArray();
            byte[] payload = domain[..32];
            byte[] Tx(byte[] hash) => SmartAccountProtocol.ComputeTxDigest(network, core, accountId, epoch, generation, hash);
            byte[] Admin(byte[] hash) => SmartAccountProtocol.ComputeAdminDigest(network, core, accountId, epoch, generation,
                SmartAccountProtocol.AdminActionRevokeAllSessions, hash);
            byte[] Guardian(byte[] hash) => SmartAccountProtocol.ComputeGuardianDigest(network, core, accountId, epoch, generation,
                SmartAccountProtocol.GuardianActionInitiateRecovery, hash);
            byte[] Message(byte[] app, byte[] hash) => SmartAccountProtocol.ComputeMessageDigest(
                network, core, accountId, epoch, generation, app, hash);

            Assert.AreEqual("b64cfcef5cb68bfa5bba5d7a0e29ca1253e76af6118914ac15de00b6626ce7fb", Convert.ToHexStringLower(Tx(payload)));
            Assert.AreEqual("73b4979668fcbc468e41442eca75e9bc71319dbedba4071eb5c19f5fd2d5dec6", Convert.ToHexStringLower(Admin(payload)));
            Assert.AreEqual("de942b33a651dafca877d0175a41679b4eceb06b9877785b8ef4dffe34939983", Convert.ToHexStringLower(Guardian(payload)));
            Assert.AreEqual("5063257404adec70b4a45964b9c7499cb7e650fc6cbdc267406c44857b4c286d", Convert.ToHexStringLower(Message(domain, payload)));
            Assert.HasCount(32, Message([0], payload));
            Assert.ThrowsExactly<FormatException>(() => Message([], payload));
            Assert.ThrowsExactly<FormatException>(() => Message(new byte[257], payload));
            foreach (var wrong in new[] { domain[..31], domain[..33] })
            {
                Assert.ThrowsExactly<FormatException>(() => Tx(wrong));
                Assert.ThrowsExactly<FormatException>(() => Admin(wrong));
                Assert.ThrowsExactly<FormatException>(() => Guardian(wrong));
                Assert.ThrowsExactly<FormatException>(() => Message(domain, wrong));
            }
        }

        [TestMethod]
        public void CompiledManifestMatchesClosedAbiExactly()
        {
            using JsonDocument abiDoc = LoadAbi();
            JsonElement expected = abiDoc.RootElement;

            ContractState state = NativeContract.SmartAccount.GetContractState(SmartAccountTestSupport.SaSettings, 1);
            ContractManifest manifest = state.Manifest;

            Assert.AreEqual("SmartAccount", manifest.Name);
            JObject extra = (JObject)manifest.Extra!["smartAccount"]!;
            Assert.AreEqual(1, (int)extra["abiVersion"]!.AsNumber());
            Assert.AreEqual(SmartAccountProtocol.ProfileDigestHex, extra["profileParameterDigest"]!.AsString());

            // The signature registry may activate before the account service or run without it.
            var settings = SmartAccountTestSupport.SaSettings;
            var delayed = settings with
            {
                Hardforks = settings.Hardforks.SetItem(Hardfork.HF_PostQuantum, 2),
                SmartAccountActivationHeight = 4
            };
            for (uint height = 1; height <= 5; height++)
                AssertKeyAbi(delayed, height, registryActive: height >= 2, serviceActive: height >= 4);
            AssertKeyAbi(delayed with { SmartAccountEnabled = false, SmartAccountActivationHeight = null },
                5, registryActive: true, serviceActive: false);

            static void AssertKeyAbi(ProtocolSettings network, uint height, bool registryActive, bool serviceActive)
            {
                var crypto = NativeContract.CryptoLib.GetContractState(network, height).Manifest.Abi;
                var account = NativeContract.SmartAccount.GetContractState(network, height).Manifest.Abi;
                string context = $"Height {height}, SmartAccountEnabled={network.SmartAccountEnabled}";
                Assert.DoesNotContain(e => e.Name == "KeyRegistered", crypto.Events, context);
                Assert.IsNull(crypto.GetMethod("registerKey", -1), context);
                Assert.IsNull(crypto.GetMethod("getKey", -1), context);
                Assert.AreEqual(serviceActive ? 1 : 0, account.Events.Count(e => e.Name == "KeyRegistered"), context);
                Assert.AreEqual(serviceActive, account.GetMethod("registerKey", 2) is not null, context);
                Assert.AreEqual(serviceActive, account.GetMethod("getKey", 1) is not null, context);
                var verifier = crypto.GetMethod("verifyByKeyHash", 3);
                Assert.AreEqual(registryActive, verifier is not null, context);
                if (registryActive)
                {
                    Assert.IsTrue(verifier.Safe, context);
                    Assert.AreEqual(ContractParameterType.Boolean, verifier.ReturnType, context);
                }
            }

            // Exact method parity
            JsonElement expectedMethods = expected.GetProperty("methods");
            Assert.HasCount(expectedMethods.GetArrayLength(), manifest.Abi.Methods);
            foreach (JsonElement em in expectedMethods.EnumerateArray())
            {
                string name = em.GetProperty("name").GetString()!;
                ContractMethodDescriptor actual = manifest.Abi.Methods.Single(m => m.Name == name);
                Assert.AreEqual(em.GetProperty("returntype").GetString(), actual.ReturnType.ToString(), name);
                Assert.AreEqual(em.GetProperty("safe").GetBoolean(), actual.Safe, name);
                JsonElement ep = em.GetProperty("parameters");
                Assert.HasCount(ep.GetArrayLength(), actual.Parameters, name);
                for (int i = 0; i < actual.Parameters.Length; i++)
                {
                    Assert.AreEqual(ep[i].GetProperty("name").GetString(), actual.Parameters[i].Name, name);
                    Assert.AreEqual(ep[i].GetProperty("type").GetString(), actual.Parameters[i].Type.ToString(), name);
                }
            }

            // Exact event parity
            JsonElement expectedEvents = expected.GetProperty("events");
            Assert.HasCount(expectedEvents.GetArrayLength(), manifest.Abi.Events);
            for (int i = 0; i < manifest.Abi.Events.Length; i++)
            {
                JsonElement ee = expectedEvents[i];
                ContractEventDescriptor actual = manifest.Abi.Events[i];
                Assert.AreEqual(ee.GetProperty("name").GetString(), actual.Name);
                JsonElement ep = ee.GetProperty("parameters");
                Assert.HasCount(ep.GetArrayLength(), actual.Parameters, actual.Name);
                for (int p = 0; p < actual.Parameters.Length; p++)
                {
                    Assert.AreEqual(ep[p].GetProperty("name").GetString(), actual.Parameters[p].Name, actual.Name);
                    Assert.AreEqual(ep[p].GetProperty("type").GetString(), actual.Parameters[p].Type.ToString(), actual.Name);
                }
            }

            // Export manifest JSON directly when EXPORT_SMARTACCOUNT_MANIFEST_PATH is specified
            string exportPath = Environment.GetEnvironmentVariable("EXPORT_SMARTACCOUNT_MANIFEST_PATH");
            if (!string.IsNullOrWhiteSpace(exportPath))
            {
                File.WriteAllText(exportPath, state.Manifest.ToJson().ToString(true) + "\n", new UTF8Encoding(false));
            }
        }

        [TestMethod]
        public void ProxyScriptAndAddress320BitPatternsStayCanonical()
        {
            var addresses = new System.Collections.Generic.HashSet<UInt160>();
            var cases = new JArray();
            for (int bit = 0; bit < 160; bit++)
            {
                foreach (bool inverted in new[] { false, true })
                {
                    byte[] raw = new byte[20];
                    if (inverted) System.Array.Fill(raw, (byte)0xff);
                    raw[bit / 8] ^= (byte)(1 << (bit % 8));
                    var accountId = new UInt160(raw);

                    byte[] script = SmartAccountProtocol.CreateProxyScript(accountId);
                    Assert.HasCount(60, script);
                    Assert.AreEqual((byte)Neo.VM.OpCode.PUSHDATA1, script[0]);
                    Assert.AreEqual((byte)20, script[1]);
                    Assert.AreSequenceEqual(raw, script.AsSpan(2, 20).ToArray());
                    UInt160 address = SmartAccountProtocol.GetAccountAddress(accountId);
                    Assert.IsTrue(addresses.Add(address));
                    cases.Add(new JObject
                    {
                        ["accountId"] = accountId.ToString(),
                        ["script"] = Convert.ToHexString(script).ToLowerInvariant(),
                        ["address"] = address.ToString(),
                    });
                }
            }
            Assert.HasCount(320, addresses);

            string exportPath = Environment.GetEnvironmentVariable("EXPORT_SMARTACCOUNT_ADDRESSES_PATH");
            if (!string.IsNullOrWhiteSpace(exportPath))
            {
                string dllPath = typeof(SmartAccount).Assembly.Location;
                byte[] dllHash = System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(dllPath));
                var root = new JObject
                {
                    ["core"] = NativeContract.SmartAccount.Hash.ToString(),
                    ["assemblySha256"] = Convert.ToHexString(dllHash).ToLowerInvariant(),
                    ["cases"] = cases,
                };
                File.WriteAllText(exportPath, root.ToString(true) + "\n", new UTF8Encoding(false));
            }
        }

        [TestMethod]
        public void PostQuantumKeysRejectedFromNep2ExportAndImport()
        {
            byte[] ecSecret = Enumerable.Repeat((byte)0x11, 32).ToArray();
            var ecKey = new Neo.Wallets.KeyPair(ecSecret, SignatureScheme.Secp256r1Sha256);
            string nep2 = ecKey.Export("unit-test-passphrase", 0x35, N: 256, r: 1, p: 1);

            byte[] pqSeed = Enumerable.Repeat((byte)0x22, 32).ToArray();
            var pqKey = new Neo.Wallets.KeyPair(pqSeed, SignatureScheme.MlDsa65);
            Assert.ThrowsExactly<InvalidOperationException>(() => pqKey.Export("unit-test-passphrase", 0x35, N: 256, r: 1, p: 1));
            Assert.ThrowsExactly<InvalidOperationException>(() =>
                Neo.Wallets.Wallet.GetPrivateKeyFromNEP2(nep2, "unit-test-passphrase", 0x35, N: 256, r: 1, p: 1, schemeId: SignatureScheme.MlDsa65));

            byte[] slhSeed = Enumerable.Repeat((byte)0x33, 48).ToArray();
            var slhKey = new Neo.Wallets.KeyPair(slhSeed, SignatureScheme.SlhDsaSha2128s);
            Assert.HasCount(32, slhKey.PublicKeyBytes);
            byte[] digest = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("slh-dsa-test"));
            byte[] slhSig = slhKey.Sign(digest);
            Assert.IsTrue(CryptoLib.VerifySchemeSignature(SignatureScheme.SlhDsaSha2128s, digest, slhKey.PublicKeyBytes, slhSig));
            Assert.ThrowsExactly<InvalidOperationException>(() => slhKey.Export("unit-test-passphrase", 0x35, N: 256, r: 1, p: 1));

            // 32-byte neo-pq-slh128s/v1 SHAKE256 seed derivation KAT for nep-pq-keystore TC-1 xi(07, 0, 0) (matches @noble/post-quantum byte-for-byte)
            byte[] xi07 = Convert.FromHexString("7d4004224400e22f0c97a82183f10f4a9a462c8fc2f6c482f59b1a2637c77ef2");
            var slhFromXi = new Neo.Wallets.KeyPair(xi07, SignatureScheme.SlhDsaSha2128s);
            Assert.AreEqual("7952912b20e28324a404e7b198652dad6ed020dc88c065e8191a3aa40131a7bd",
                Convert.ToHexString(slhFromXi.PublicKeyBytes).ToLowerInvariant());
            Assert.IsTrue(CryptoLib.VerifySchemeSignature(SignatureScheme.SlhDsaSha2128s, digest, slhFromXi.PublicKeyBytes, slhFromXi.Sign(digest)));
        }
    }
}
