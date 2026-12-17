// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Cryptography.ECC;
using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.UnitTests.Extensions;
using Neo.VM;
using System;
using System.Linq;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class UT_SmartAccount_SessionPolicy
{
    public TestContext TestContext { get; set; }

    [TestMethod]
    public void FalconAndContractFeeQuoteIsIndependentOfSignerOrder()
    {
        var settings = SaSettings;
        var snapshot = CreateSnapshot(settings);
        var owner = new Neo.Wallets.KeyPair(new byte[32], SignatureScheme.FalconPadded1024);
        var accountId = SmartAccountProtocol.GetAccountIdFromKeyHash(owner.KeyHash);
        var control = new AccountControlRecord(owner.SchemeId, owner.KeyHash, SmartAccountProtocol.ModeSingleKey, 1, 0, 0, 0);
        snapshot.Add(StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixAccountControl, accountId),
            new StorageItem(SmartAccountRecordCodec.EncodeControl(control)));

        var manifest = TestUtils.CreateManifest("verify", ContractParameterType.Boolean,
            ContractParameterType.Boolean, ContractParameterType.Integer, ContractParameterType.Hash160,
            ContractParameterType.Hash256, ContractParameterType.PublicKey, ContractParameterType.Array);
        var contract = TestUtils.GetContract([(byte)OpCode.INITSLOT, 0, 6, (byte)OpCode.PUSHT, (byte)OpCode.RET], manifest);
        snapshot.AddContract(contract.Hash, contract);
        using var args = new ScriptBuilder();
        args.Emit(OpCode.NEWARRAY0).EmitPush(TestSignerKey.CreateEcdsa(0x42).PublicKey).EmitPush(owner.KeyHash)
            .EmitPush(contract.Hash.ToArray()).EmitPush(System.Numerics.BigInteger.One << 200).EmitPush(true);
        var deployed = new Witness { VerificationScript = Array.Empty<byte>(), InvocationScript = args.ToArray() };
        var proxy = new Witness { VerificationScript = owner.VerificationScript,
            InvocationScript = PushMinimal(BuildSingleProofBlob(new byte[Falcon1024.SignatureSize])) };

        long Quote(bool proxyFirst)
        {
            var actor = new Signer { Account = owner.ScriptHash, Scopes = WitnessScope.CalledByEntry };
            var payer = new Signer { Account = contract.Hash, Scopes = WitnessScope.None };
            var tx = new Transaction
            {
                Signers = proxyFirst ? [actor, payer] : [payer, actor],
                Script = new byte[] { (byte)OpCode.PUSH1 }, Attributes = [], Witnesses = [], ValidUntilBlock = 150
            };
            long draft = Neo.Wallets.Helper.CalculateNetworkFee(tx, snapshot, settings,
                hash => hash == owner.ScriptHash ? owner.VerificationScript : null);
            tx.Witnesses = [proxyFirst ? proxy : deployed];
            Assert.ThrowsExactly<ArgumentException>(() => Neo.Wallets.Helper.CalculateNetworkFee(tx, snapshot, settings));
            tx.Witnesses = proxyFirst ? [proxy, deployed] : [deployed, proxy];
            Assert.AreEqual(draft, Neo.Wallets.Helper.CalculateNetworkFee(tx, snapshot, settings));
            return draft;
        }

        Assert.AreEqual(Quote(false), Quote(true));
    }

    [TestMethod]
    public void DeployedSponsorAndPqOwnerQuoteMatchesTheirSizedWitnesses()
    {
        var settings = SaSettings;
        var snapshot = CreateSnapshot(settings);
        var owner = TestSignerKey.CreateMlDsa65(0x40);
        var sponsor = TestSignerKey.CreateEcdsa(0x41);
        var contract = TestUtils.GetContract(
            Contract.CreateSignatureRedeemScript(ECPoint.DecodePoint(sponsor.PublicKey, ECCurve.Secp256r1)),
            TestUtils.CreateManifest("verify", ContractParameterType.Boolean, ContractParameterType.Signature));
        snapshot.AddContract(contract.Hash, contract);
        var control = new AccountControlRecord(owner.SchemeId, owner.KeyHash, SmartAccountProtocol.ModeSingleKey, 1, 0, 0, 0);
        snapshot.Add(StorageKey.Create(NativeContract.SmartAccount.Id, SmartAccountProtocol.PrefixAccountControl, owner.AccountId),
            new StorageItem(SmartAccountRecordCodec.EncodeControl(control)));
        var tx = new Transaction
        {
            Signers = [new Signer { Account = contract.Hash, Scopes = WitnessScope.None },
                new Signer { Account = owner.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
            Script = new byte[] { (byte)OpCode.PUSH1 }, Attributes = [], Witnesses = [], ValidUntilBlock = 150
        };
        long draft = Neo.Wallets.Helper.CalculateNetworkFee(tx, snapshot, settings,
            hash => hash == owner.ProxyAddress ? owner.ProxyScript : null);
        tx.Witnesses = [
            new Witness { InvocationScript = PushMinimal(new byte[64]), VerificationScript = System.Array.Empty<byte>() },
            new Witness { InvocationScript = PushMinimal(BuildSingleProofBlob(new byte[3309])), VerificationScript = owner.ProxyScript }
        ];
        long sized = Neo.Wallets.Helper.CalculateNetworkFee(tx, snapshot, settings);
        Assert.AreEqual(draft, sized);
        Assert.IsGreaterThan(33_423_882L, sized);
    }

    [TestMethod]
    public void WalletUsesFinalQuoteAndTheLowerSessionLimitInEitherSignerOrder()
    {
        var settings = SaSettings;
        var snapshot = CreateSnapshot(settings);
        int id = NativeContract.SmartAccount.Id;
        var target = NativeContract.GAS.Hash;
        var agent = TestSignerKey.CreateEcdsa(0x30);
        var owners = new[] { TestSignerKey.CreateEcdsa(0x31), TestSignerKey.CreateEcdsa(0x32) };
        snapshot.Add(StorageKey.Create(id, SmartAccountProtocol.PrefixKeyRegistry, agent.KeyHash),
            new StorageItem(new byte[] { agent.SchemeId }.Concat(agent.PublicKey).ToArray()));
        const long cap = 50_000_000;
        foreach (var owner in owners)
        {
            var control = new AccountControlRecord(owner.SchemeId, owner.KeyHash, SmartAccountProtocol.ModeSingleKey, 1, 0, 0, 0);
            var session = new SessionKeyRecord(SmartAccountProtocol.SessionScopeDirectContract, 150, target,
                owner == owners[0] ? (ulong)cap : 2UL * cap, 1, 0, 0);
            snapshot.Add(StorageKey.Create(id, SmartAccountProtocol.PrefixAccountControl, owner.AccountId),
                new StorageItem(SmartAccountRecordCodec.EncodeControl(control)));
            snapshot.Add(StorageKey.Create(id, SmartAccountProtocol.PrefixSessionKey, owner.AccountId.ToArray().Concat(agent.KeyHash).ToArray()),
                new StorageItem(SmartAccountRecordCodec.EncodeSession(session)));
        }
        var invocation = PushMinimal(BuildSessionProofBlob(agent.KeyHash, new byte[64]));
        foreach (var order in new[] { owners, owners.Reverse().ToArray() })
        {
            var tx = new Transaction
            {
                Signers = order.Select(owner => new Signer { Account = owner.ProxyAddress,
                    Scopes = WitnessScope.CustomContracts, AllowedContracts = [target] }).ToArray(),
                NetworkFee = cap + 1, ValidUntilBlock = 150, Attributes = [], Script = new byte[] { (byte)OpCode.PUSH1 },
                Witnesses = order.Select(owner => new Witness { VerificationScript = owner.ProxyScript, InvocationScript = invocation }).ToArray()
            };
            long Quote() => Neo.Wallets.Helper.CalculateNetworkFee(tx, snapshot, settings);
            long fee = Quote();
            Assert.IsGreaterThan(0L, fee);
            Assert.IsLessThan(cap, fee);
            tx.SystemFee = cap - fee;
            Assert.AreEqual(fee, Quote());
            tx.NetworkFee = 0;
            tx.SystemFee++;
            var error = Assert.ThrowsExactly<ArgumentException>(() => Quote());
            Assert.Contains("MaxFeePerTx", error.Message);
        }
    }

    [TestMethod]
    public void SessionTransactionChecksDifferOnlyWhereTheInputsDiffer()
    {
        var proxy = TestSignerKey.CreateEcdsa(0x43).ProxyAddress;
        var target = NativeContract.GAS.Hash;
        var session = new SessionKeyRecord(SmartAccountProtocol.SessionScopeDirectContract, 150, target, 100, 7, 8, 9);
        var signer = new Signer { Account = proxy, Scopes = WitnessScope.CustomContracts, AllowedContracts = [target] };
        var tx = new Transaction { Signers = [signer], Attributes = [], Witnesses = [] };
        foreach (uint height in new uint[] { 149, 150, 151 })
        foreach (uint expiry in new uint[] { 149, 150, 151 })
        foreach (long network in new long[] { -1, 0, 60, 61, long.MaxValue })
        foreach (long system in new long[] { -1, 0, 40, long.MaxValue })
        foreach (bool targetMatches in new[] { true, false })
        {
            tx.ValidUntilBlock = expiry;
            tx.NetworkFee = network;
            tx.SystemFee = system;
            signer.AllowedContracts = [targetMatches ? target : NativeContract.NEO.Hash];
            bool within = targetMatches && height <= 150 && system >= 0;
            bool fits = network >= 0 && (decimal)system + network <= 100;
            bool Check(SmartAccount.SessionCheck check) =>
                SmartAccount.AllowsSessionTransaction(tx, proxy, session, height, check);
            Assert.AreEqual(within && expiry <= 150 && fits, Check(SmartAccount.SessionCheck.Transaction));
            Assert.AreEqual(within && expiry <= 150, Check(SmartAccount.SessionCheck.Quote));
            Assert.AreEqual(within && fits, Check(SmartAccount.SessionCheck.OracleCallback));
        }
    }

    [TestMethod]
    public void SessionQueryAndPricingUseTheSameGenerationButOnlyPricingChecksExpiry()
    {
        var settings = SaSettings;
        DataCache snapshot = CreateSnapshot(settings);
        var owner = TestSignerKey.CreateEcdsa(0x35);
        var agent = TestSignerKey.CreateMlDsa65(0x36);
        var target = NativeContract.GAS.Hash;
        int id = NativeContract.SmartAccount.Id;
        var controlKey = StorageKey.Create(id, SmartAccountProtocol.PrefixAccountControl, owner.AccountId);
        var slot = StorageKey.Create(id, SmartAccountProtocol.PrefixSessionKey,
            owner.AccountId.ToArray().Concat(agent.KeyHash).ToArray());
        var control = new AccountControlRecord(owner.SchemeId, owner.KeyHash, SmartAccountProtocol.ModeSingleKey, 7, 8, 9, 10);
        var session = new SessionKeyRecord(SmartAccountProtocol.SessionScopeDirectContract, 150, target, 100_000_000, 7, 8, 9);
        snapshot.Add(controlKey, new StorageItem(SmartAccountRecordCodec.EncodeControl(control)));
        snapshot.Add(slot, new StorageItem(SmartAccountRecordCodec.EncodeSession(session)));
        snapshot.Add(StorageKey.Create(id, SmartAccountProtocol.PrefixKeyRegistry, agent.KeyHash),
            new StorageItem(new byte[] { agent.SchemeId }.Concat(agent.PublicKey).ToArray()));
        var tx = new Transaction
        {
            Signers = [new Signer { Account = owner.ProxyAddress, Scopes = WitnessScope.CustomContracts, AllowedContracts = [target] }],
            SystemFee = 40_000_000, NetworkFee = 60_000_000, ValidUntilBlock = 150,
            Script = new byte[] { (byte)OpCode.PUSH1 }, Witnesses = [], Attributes = []
        };
        var proof = BuildSessionProofBlob(agent.KeyHash, agent.Sign(new byte[32]));
        long Price(uint h, bool checkDeclared = true) => Neo.SmartContract.Helper.EstimateProxyWitnessMinimumFee(
            snapshot, settings, h - 1, h, tx, owner.AccountId, proof, checkDeclared);
        bool Visible(uint height)
        {
            using var query = InvokeNative(snapshot, settings, "getSessionKey", persistingBlock: MakeBlock(height),
                args: [owner.AccountId.ToArray(), agent.KeyHash]);
            Assert.AreEqual(VMState.HALT, query.State, query.FaultException?.ToString());
            var row = query.ResultStack.Pop();
            if (row.IsNull) return false;
            var fields = (VM.Types.Array)row;
            Assert.HasCount(8, fields);
            Assert.AreEqual(150, (int)fields[0].GetInteger());
            Assert.AreEqual(9, (int)fields[6].GetInteger());
            return true;
        }

        long fee = Price(149);
        Assert.AreEqual(33_423_882L, fee);
        Assert.AreEqual(fee, Price(150));
        Assert.AreEqual(-1L, Price(151));
        Assert.IsTrue(Visible(151));
        tx.ValidUntilBlock = 151;
        Assert.AreEqual(-1L, Price(150, false));
        tx.ValidUntilBlock = 150;
        tx.NetworkFee++;
        Assert.AreEqual(-1L, Price(150));
        Assert.AreEqual(fee, Price(150, false));
        tx.NetworkFee--;
        const int iterations = 1024;
        for (int i = 0; i < 32; i++) _ = Price(150);
        long before = GC.GetAllocatedBytesForCurrentThread();
        long sum = 0;
        for (int i = 0; i < iterations; i++) sum += Price(150);
        long allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
        TestContext.WriteLine($"Session fee={fee}, allocation={allocated} bytes per estimate.");
        Assert.AreEqual(fee * iterations, sum);

        foreach (var field in new[] { 35, 43, 51, 59 })
        {
            var raw = SmartAccountRecordCodec.EncodeControl(control);
            raw[field + 7]++;
            snapshot.GetAndChange(controlKey).Value = raw;
            Assert.AreEqual(field == 59, Visible(150));
            Assert.AreEqual(field == 59 ? fee : -1L, Price(150));
        }
        snapshot.GetAndChange(controlKey).Value = SmartAccountRecordCodec.EncodeControl(control);
        snapshot.GetAndChange(slot).Value = SmartAccountRecordCodec.EncodeRevokedSessionTombstone(7, 8, 9);
        Assert.IsFalse(Visible(150));
        Assert.AreEqual(-1L, Price(150));
        // Baseline for this ML-DSA-65 fixture includes the full control object and custody hash.
        if (Environment.Is64BitProcess && Environment.Version.Major == 10)
            Assert.IsLessThan(1_216L, allocated);
    }
}
