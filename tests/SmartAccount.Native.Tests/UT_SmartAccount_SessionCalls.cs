// Copyright (C) 2015-2026 The Neo Project.
// Distributed under the MIT license.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.UnitTests.Extensions;
using Neo.VM;
using System;
using System.Linq;
using System.Numerics;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class UT_SmartAccount_SessionCalls
{
    public TestContext TestContext { get; set; }

    private static byte[] Constraint(byte kind, string method, params byte[][] terms) =>
        [kind, (byte)method.Length, .. System.Text.Encoding.ASCII.GetBytes(method), .. terms.SelectMany(t => t)];

    private static byte[] Be64(ulong value)
    {
        byte[] bytes = new byte[8];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(bytes, value);
        return bytes;
    }
    // Kind 0x01 always carries U8(dataLength), 0 for a call without fixed data.
    private static byte[] Kind1(string method, byte[] data) =>
        Constraint(SmartAccount.CallKindFixedData, method, [(byte)data.Length], data);
    private static byte[] Kind2(string method, ulong cap) => Constraint(SmartAccount.CallKindAmountCap, method, Be64(cap));
    private static byte[] Kind3(ulong cap, UInt160 recipient) => Constraint(SmartAccount.CallKindTransferCap, "transfer",
        Be64(cap), recipient.ToArray());

    private static bool Parse(byte[] bytes, out SmartAccount.CallConstraint constraint) =>
        SmartAccount.TryParseCallConstraint(bytes, 0, out constraint);

    // The only script a bound session accepts: the arguments in reverse call order (PACK reads the stack top first), PACK, PUSH15 (CallFlags.All), method, target, call, ASSERT.
    private static byte[] Template(UInt160 target, string method, byte flags, params object[] arguments)
    {
        using ScriptBuilder sb = new();
        foreach (object argument in arguments) sb.EmitPush(argument);
        sb.EmitPush(arguments.Length);
        sb.Emit(OpCode.PACK);
        sb.EmitPush(flags);
        sb.EmitPush(method);
        sb.EmitPush(target.ToArray());
        sb.EmitSysCall(ApplicationEngine.System_Contract_Call);
        sb.Emit(OpCode.ASSERT);
        return sb.ToArray();
    }

    private static bool Matches(byte[] script, UInt160 proxy, UInt160 target, byte[] constraint, DataCache snapshot = null)
    {
        // Kinds 0x01/0x02 exercise the script matcher alone; kind 0x03 follows the target's transfer ABI.
        SmartAccount.CallConstraint parsed;
        Assert.IsTrue(constraint[0] == SmartAccount.CallKindTransferCap
                ? SmartAccount.TryReadCallConstraint(snapshot ?? CreateSnapshot(), target, constraint, out parsed)
                : Parse(constraint, out parsed), "fixture constraint must be well formed");
        return SmartAccount.MatchesCallConstraint(new Transaction { Script = script, Signers = [], Attributes = [], Witnesses = [] },
            proxy, target, in parsed);
    }

    [TestMethod]
    public void CallConstraintParsesOnlyWellFormedEncodings()
    {
        var recipient = new UInt160(TestSignerKey.CreateEcdsa(0x51).AccountId.ToArray());
        Assert.IsTrue(Parse(Kind1("spend", []), out var none));
        Assert.AreEqual(SmartAccount.CallKindFixedData, none.Kind);
        Assert.IsTrue(none.FixedData.IsEmpty);
        Assert.IsTrue(Parse(Kind1("spend", new byte[64]), out var withData));
        Assert.HasCount(64, withData.FixedData.ToArray());
        Assert.IsTrue(Parse(Kind2("spend", 1), out var capped));
        Assert.AreEqual(1UL, capped.MaxAmount);
        Assert.IsTrue(Parse(Kind3(5, recipient), out var transfer));
        Assert.AreEqual(recipient, transfer.Recipient);
        Assert.AreEqual(5UL, transfer.MaxAmount);

        byte[] tooLong = new byte[33];
        foreach (byte[] bad in new[]
        {
            [], [0x01], [0x01, 0], [0x01, 1, 0x5F],                      // empty, truncated, zero length, bad method
            [0x04, 1, 0x61], [0x00, 1, 0x61],                            // unknown kind
            // data length above the limit, shorter than the data, longer than the data
            Constraint(SmartAccount.CallKindFixedData, "spend", [65]),
            Constraint(SmartAccount.CallKindFixedData, "spend", [2, 1]),
            Constraint(SmartAccount.CallKindFixedData, "spend", [1, 1, 0, 9]),
            [.. Kind1("spend", [1, 0]), 0],                               // trailing byte
            Kind2("spend", 0), [.. Kind2("spend", 1), 0], Kind2("spend", 1)[..^1],
            Kind3(0, recipient), Kind3(1, UInt160.Zero), Kind3(1, recipient)[..^1],
            Constraint(SmartAccount.CallKindTransferCap, "transferTo", Be64(1), recipient.ToArray()),
            Constraint(SmartAccount.CallKindFixedData, new string('a', 33), [0]),       // method above the limit
        })
            Assert.IsFalse(Parse(bad, out _), $"accepted {Convert.ToHexString(bad)}");
        Assert.IsFalse(Parse([SmartAccount.CallKindFixedData, 32, .. tooLong, 0], out _));
    }

    [TestMethod]
    public void BoundScriptMustBeTheExactTemplate()
    {
        var owner = TestSignerKey.CreateEcdsa(0x52);
        UInt160 proxy = owner.ProxyAddress;
        UInt160 target = NativeContract.GAS.Hash;
        UInt160 other = NativeContract.NEO.Hash;
        UInt160 recipient = new(TestSignerKey.CreateEcdsa(0x53).AccountId.ToArray());
        const string spend = "spend";

        // Kind 0x01
        Assert.IsTrue(Matches(Template(target, spend, 15, proxy.ToArray()), proxy, target, Kind1(spend, [])));
        Assert.IsFalse(Matches(Template(target, spend, 11, proxy.ToArray()), proxy, target, Kind1(spend, [])));
        Assert.IsFalse(Matches(Template(target, spend, 7, proxy.ToArray()), proxy, target, Kind1(spend, [])));
        Assert.IsTrue(Matches(Template(target, spend, 15, new byte[] { 7, 1 }, proxy.ToArray()), proxy, target, Kind1(spend, [7, 1])));
        Assert.IsFalse(Matches(Template(target, spend, 15, proxy.ToArray()), proxy, target, Kind1(spend, [7, 1])));
        Assert.IsFalse(Matches(Template(target, spend, 15, new byte[] { 7, 2 }, proxy.ToArray()), proxy, target, Kind1(spend, [7, 1])));
        Assert.IsFalse(Matches(Template(target, spend, 15, new byte[] { 7 }, proxy.ToArray()), proxy, target, Kind1(spend, [7, 1])));
        Assert.IsFalse(Matches(Template(target, spend, 15, recipient.ToArray()), proxy, target, Kind1(spend, [])));
        Assert.IsFalse(Matches(Template(other, spend, 15, proxy.ToArray()), proxy, target, Kind1(spend, [])));
        Assert.IsFalse(Matches(Template(target, "Spend", 15, proxy.ToArray()), proxy, target, Kind1(spend, [])));
        Assert.IsFalse(Matches(Template(target, spend, 15, proxy.ToArray())[..^1], proxy, target, Kind1(spend, [])));
        Assert.IsFalse(Matches([.. Template(target, spend, 15, proxy.ToArray()), (byte)OpCode.RET], proxy, target, Kind1(spend, [])));
        Assert.IsFalse(Matches([.. Template(target, spend, 15, proxy.ToArray()), 0x39], proxy, target, Kind1(spend, [])));

        // Kind 0x02: the amount is a positive canonical integer no larger than the cap.
        const ulong cap = 1_000_000_000;
        foreach (object amount in new object[] { 1, (BigInteger)cap })
            Assert.IsTrue(Matches(Template(target, spend, 15, amount, proxy.ToArray()), proxy, target, Kind2(spend, cap)));
        foreach (object amount in new object[] { 0, -1, (BigInteger)cap + 1, BigInteger.One << 200 })
            Assert.IsFalse(Matches(Template(target, spend, 15, amount, proxy.ToArray()), proxy, target, Kind2(spend, cap)));
        // A longer encoding of the same value is not the template.
        byte[] minimal = Template(target, spend, 15, 5L, proxy.ToArray());
        Assert.IsTrue(Matches(minimal, proxy, target, Kind2(spend, cap)));
        Assert.AreEqual((byte)OpCode.PUSH5, minimal[0]);
        byte[] padded = [(byte)OpCode.PUSHINT16, 5, 0, .. minimal[1..]];
        Assert.IsFalse(Matches(padded, proxy, target, Kind2(spend, cap)));
        Assert.IsFalse(Matches(Template(target, spend, 15, proxy.ToArray()), proxy, target, Kind2(spend, cap)));

        // Kind 0x03 on a native token: transfer(from, to, amount, data) with data fixed to null (PUSH0).
        Assert.IsTrue(Matches(Template(target, "transfer", 15, 0, 3L, recipient.ToArray(), proxy.ToArray()), proxy, target, Kind3(cap, recipient)));
        Assert.IsFalse(Matches(Template(target, "transfer", 15, 3L, recipient.ToArray(), proxy.ToArray()), proxy, target, Kind3(cap, recipient)));
        Assert.IsFalse(Matches(Template(target, "transfer", 15, null, 3L, recipient.ToArray(), proxy.ToArray()), proxy, target, Kind3(cap, recipient)));
        Assert.IsFalse(Matches(Template(target, "transfer", 15, 0, 0, 3L, recipient.ToArray(), proxy.ToArray()), proxy, target, Kind3(cap, recipient)));
        Assert.IsFalse(Matches(Template(target, "transfer", 15, 0, 3L, proxy.ToArray(), recipient.ToArray()), proxy, target, Kind3(cap, recipient)));
        Assert.IsFalse(Matches(Template(target, "transfer", 15, 0, 3L, proxy.ToArray(), proxy.ToArray()), proxy, target, Kind3(cap, recipient)));
        Assert.IsFalse(Matches(Template(target, "transfer", 15, 0, (BigInteger)cap + 1, recipient.ToArray(), proxy.ToArray()), proxy, target, Kind3(cap, recipient)));
        Assert.IsFalse(Matches(Template(target, "transfer", 11, 0, 3L, recipient.ToArray(), proxy.ToArray()), proxy, target, Kind3(cap, recipient)));

        TestContext.WriteLine($"Bound script bytes: kind1={Template(target, spend, 15, proxy.ToArray()).Length}, " +
            $"kind1+data64={Template(target, spend, 15, new byte[64], proxy.ToArray()).Length}, " +
            $"kind2={Template(target, spend, 15, 1_000_000_000L, proxy.ToArray()).Length}, " +
            $"kind3={Template(target, "transfer", 15, 0, 3L, recipient.ToArray(), proxy.ToArray()).Length}.");
    }

    [TestMethod]
    public void BoundSessionRecordCarriesItsConstraintAndRejectsInconsistentTails()
    {
        var target = NativeContract.GAS.Hash;
        byte[] constraint = Kind1("spend", [1, 9]);
        var bound = new SessionKeyRecord(SmartAccountProtocol.SessionScopeBoundCall, 150, target, 100, 1, 0, 0, constraint);
        byte[] encoded = SmartAccountRecordCodec.EncodeSession(bound);
        Assert.HasCount(58 + constraint.Length, encoded);
        var decoded = SmartAccountRecordCodec.DecodeSession(encoded);
        Assert.AreEqual(SmartAccountProtocol.SessionScopeBoundCall, decoded.ScopeMode);
        Assert.IsTrue(decoded.CallConstraint.Span.SequenceEqual(constraint));
        var control = new AccountControlRecord(TestSignerKey.CreateEcdsa(0x54).SchemeId, new byte[32], SmartAccountProtocol.ModeSingleKey, 1, 0, 0, 0);
        Assert.IsTrue(SmartAccountRecordCodec.IsCurrentSessionSlot(encoded, control, out bool revoked));
        Assert.IsFalse(revoked);

        // A bound session without a tail, any tail on the two contract-only modes and a malformed tail are all rejected.
        var plain = new SessionKeyRecord(SmartAccountProtocol.SessionScopeDirectContract, 150, target, 100, 1, 0, 0);
        foreach (byte[] invalid in new[]
        {
            SmartAccountRecordCodec.EncodeSession(new(SmartAccountProtocol.SessionScopeBoundCall, 150, target, 100, 1, 0, 0)),
            SmartAccountRecordCodec.EncodeSession(new(SmartAccountProtocol.SessionScopeBoundCall, 150, target, 100, 1, 0, 0, new byte[] { 0x04, 1, 0x61 })),
            SmartAccountRecordCodec.EncodeSession(new(SmartAccountProtocol.SessionScopeDirectContract, 150, target, 100, 1, 0, 0, constraint)),
            [.. SmartAccountRecordCodec.EncodeSession(new(SmartAccountProtocol.SessionScopeBoundCall, 150, target, 100, 1, 0, 0)), 0x01, 1, 0x61],
        })
        {
            Assert.ThrowsExactly<FormatException>(() => SmartAccountRecordCodec.DecodeSession(invalid));
            Assert.ThrowsExactly<FormatException>(() => SmartAccountRecordCodec.IsCurrentSessionSlot(invalid, control, out _));
        }
        // Modes 1 and 2 keep their 58-byte record.
        Assert.HasCount(58, SmartAccountRecordCodec.EncodeSession(plain));
        Assert.AreEqual(150U, SmartAccountRecordCodec.DecodeSession(SmartAccountRecordCodec.EncodeSession(plain)).ValidUntilBlock);
    }

    [TestMethod]
    public void GrantDigestBindsTheConstraintOnlyForBoundSessions()
    {
        byte[] keyHash = new byte[32];
        keyHash[0] = 4;
        UInt160 target = NativeContract.GAS.Hash;
        byte[] constraint = Kind2("spend", 500);
        byte[] plain = SmartAccountProtocol.ComputeGrantSessionPayloadHash(keyHash,
            SmartAccountProtocol.SessionScopeBoundCall, target, 1_500_000, 100_000_000, 50, 0UL);
        byte[] extended = SmartAccountProtocol.ComputeGrantSessionPayloadHash(keyHash,
            SmartAccountProtocol.SessionScopeBoundCall, target, 1_500_000, 100_000_000, 50, 0UL, constraint);
        Assert.HasCount(plain.Length, extended);
        Assert.AreNotEqual(Convert.ToHexString(plain), Convert.ToHexString(extended));

        // Rebuild the 77-byte prefix independently to show where the constraint sits.
        Span<byte> preimage = stackalloc byte[77 + 32];
        keyHash.CopyTo(preimage);
        preimage[32] = SmartAccountProtocol.SessionScopeBoundCall;
        target.GetSpan().CopyTo(preimage[33..]);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(preimage[53..], 1_500_000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(preimage[57..], 100_000_000);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(preimage[65..], 50);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(preimage[69..], 0);
        Assert.AreEqual(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(preimage[..77])), Convert.ToHexString(plain));
        constraint.CopyTo(preimage[77..]);
        Assert.AreEqual(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(preimage[..(77 + constraint.Length)])), Convert.ToHexString(extended));
    }

    private const ulong SessionFeeCap = 500_000_000;

    private static (DataCache Snapshot, TestSignerKey Owner, TestSignerKey Agent, ContractState App) Setup(string appMethod,
        params ContractParameterType[] appParameters)
    {
        var settings = SaSettings;
        DataCache snapshot = CreateSnapshot(settings);
        var owner = TestSignerKey.CreateEcdsa(0x55);
        var agent = TestSignerKey.CreateEcdsa(0x56);
        int id = NativeContract.SmartAccount.Id;
        snapshot.Add(StorageKey.Create(id, SmartAccountProtocol.PrefixAccountControl, owner.AccountId),
            new StorageItem(SmartAccountRecordCodec.EncodeControl(
                new AccountControlRecord(owner.SchemeId, owner.KeyHash, SmartAccountProtocol.ModeSingleKey, 1, 0, 0, 0))));
        // The admin key is registered like BootstrapAccount does on chain; the agent key is registered like registerKey.
        foreach (TestSignerKey key in new[] { owner, agent })
            snapshot.Add(StorageKey.Create(id, SmartAccountProtocol.PrefixKeyRegistry, key.KeyHash),
                new StorageItem([key.SchemeId, .. key.PublicKey]));
        MintGas(snapshot, settings, owner.ProxyAddress, 100_00000000);
        var manifest = TestUtils.CreateManifest(appMethod, ContractParameterType.Boolean, appParameters);
        // The body returns Runtime.CheckWitness(args[0]), as a real application does before acting for the account.
        byte[] body =
        [
            (byte)OpCode.INITSLOT, 0, (byte)appParameters.Length,
            (byte)OpCode.LDARG0, (byte)OpCode.SYSCALL, .. BitConverter.GetBytes(ApplicationEngine.System_Runtime_CheckWitness),
            (byte)OpCode.RET,
        ];
        var app = TestUtils.GetContract(body, manifest);
        snapshot.AddContract(app.Hash, app);
        return (snapshot, owner, agent, app);
    }

    private static ApplicationEngine Grant(DataCache snapshot, ProtocolSettings settings, TestSignerKey owner, TestSignerKey agent,
        byte mode, UInt160 target, byte[] constraint, bool signConstraint = true)
    {
        byte[] payload = SmartAccountProtocol.ComputeGrantSessionPayloadHash(agent.KeyHash, mode, target, 200, SessionFeeCap, 60, 0UL,
            mode == SmartAccountProtocol.SessionScopeBoundCall && signConstraint ? constraint : default);
        byte[] digest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
            owner.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionGrantSession, payload);
        return InvokeNative(snapshot, settings, "grantSessionKey", persistingBlock: MakeBlock(3),
            args: [owner.AccountId.ToArray(), agent.KeyHash, (BigInteger)mode, target.ToArray(),
                (BigInteger)200, (BigInteger)SessionFeeCap, constraint, (BigInteger)60, BuildSingleProofBlob(owner.Sign(digest))]);
    }

    [TestMethod]
    public void GrantRequiresAConstraintThatMatchesTheModeAndTheDeployedAbi()
    {
        var (snapshot, owner, agent, app) = Setup("spend", ContractParameterType.Hash160);
        var settings = SaSettings;
        byte mode = SmartAccountProtocol.SessionScopeBoundCall;
        ApplicationEngine[] rejected =
        [
            Grant(snapshot, settings, owner, agent, mode, app.Hash, []),
            Grant(snapshot, settings, owner, agent, mode, app.Hash, [0x04, 1, 0x61]),
            Grant(snapshot, settings, owner, agent, mode, app.Hash, Kind1("missing", [])),
            Grant(snapshot, settings, owner, agent, mode, app.Hash, Kind1("spend", [1, 0])),   // data needs two parameters
            Grant(snapshot, settings, owner, agent, mode, app.Hash, Kind2("spend", 5)),       // the second parameter is ByteArray
            Grant(snapshot, settings, owner, agent, mode, new UInt160([.. new byte[19], 9]), Kind1("spend", [])),
            Grant(snapshot, settings, owner, agent, SmartAccountProtocol.SessionScopeDirectContract, app.Hash, Kind1("spend", [])),
            Grant(snapshot, settings, owner, agent, mode, app.Hash, Kind1("spend", []), signConstraint: false),
        ];
        foreach (ApplicationEngine engine in rejected)
        {
            Assert.AreEqual(VMState.FAULT, engine.State);
            Assert.IsEmpty(engine.SnapshotCache.Find(StorageKey.Create(NativeContract.SmartAccount.Id,
                SmartAccountProtocol.PrefixSessionKey, owner.AccountId.ToArray().Concat(agent.KeyHash).ToArray())));
        }

        ApplicationEngine grant = Grant(snapshot, settings, owner, agent, mode, app.Hash, Kind1("spend", []));
        Assert.AreEqual(VMState.HALT, grant.State, grant.FaultException?.ToString());
        grant.SnapshotCache.Commit();
        TestContext.WriteLine($"Bound grant gas={grant.FeeConsumed}.");
        var row = (VM.Types.Array)InvokeReadOnly(snapshot, settings, "getSessionKey", owner.AccountId.ToArray(), agent.KeyHash);
        Assert.HasCount(8, row);
        Assert.AreEqual(mode, row[4].GetInteger());
        Assert.IsTrue(row[7].GetSpan().SequenceEqual(Kind1("spend", [])));
        var slot = snapshot.Find(StorageKey.Create(NativeContract.SmartAccount.Id,
            SmartAccountProtocol.PrefixSessionKey, owner.AccountId.ToArray().Concat(agent.KeyHash).ToArray())).First();
        Assert.HasCount(58 + Kind1("spend", []).Length, slot.Value.Value.ToArray());

        // The fixed-data form needs a two-parameter method.
        var (two, twoOwner, twoAgent, twoApp) = Setup("spend", ContractParameterType.Hash160, ContractParameterType.ByteArray);
        Assert.AreEqual(VMState.HALT, Grant(two, settings, twoOwner, twoAgent, mode, twoApp.Hash, Kind1("spend", [7, 1])).State);
        var (integer, integerOwner, integerAgent, integerApp) = Setup("spend", ContractParameterType.Hash160, ContractParameterType.Integer);
        Assert.AreEqual(VMState.HALT, Grant(integer, settings, integerOwner, integerAgent, mode, integerApp.Hash, Kind2("spend", 5)).State);
        Assert.AreEqual(VMState.FAULT, Grant(integer, settings, integerOwner, integerAgent, mode, integerApp.Hash, Kind1("spend", [7, 1])).State);
        Assert.AreEqual(VMState.FAULT, Grant(two, settings, twoOwner, twoAgent, mode, NativeContract.SmartAccount.Hash, Kind3(5, owner.AccountId)).State);
    }

    [TestMethod]
    public void TransferCapNeedsATokenWithTheNep17TransferAbi()
    {
        var (snapshot, owner, agent, app) = Setup("spend", ContractParameterType.Hash160, ContractParameterType.ByteArray);
        var settings = SaSettings;
        UInt160 recipient = new(TestSignerKey.CreateEcdsa(0x57).AccountId.ToArray());
        Assert.AreEqual(VMState.FAULT, Grant(snapshot, settings, owner, agent, SmartAccountProtocol.SessionScopeBoundCall, app.Hash, Kind3(5, recipient)).State);
        ApplicationEngine grant = Grant(snapshot, settings, owner, agent, SmartAccountProtocol.SessionScopeBoundCall, NativeContract.GAS.Hash, Kind3(5_00000000, recipient));
        Assert.AreEqual(VMState.HALT, grant.State, grant.FaultException?.ToString());

        // A deployed NEP-17 token takes transfer(from, to, amount) and no data argument.
        var (nep17, nep17Owner, nep17Agent, token) = Setup("transfer", ContractParameterType.Hash160,
            ContractParameterType.Hash160, ContractParameterType.Integer);
        ApplicationEngine deployed = Grant(nep17, settings, nep17Owner, nep17Agent, SmartAccountProtocol.SessionScopeBoundCall, token.Hash, Kind3(5, recipient));
        Assert.AreEqual(VMState.HALT, deployed.State, deployed.FaultException?.ToString());
        Assert.IsTrue(Matches(Template(token.Hash, "transfer", 15, 3L, recipient.ToArray(), nep17Owner.ProxyAddress.ToArray()),
            nep17Owner.ProxyAddress, token.Hash, Kind3(5, recipient), nep17));
        Assert.IsFalse(Matches(Template(token.Hash, "transfer", 15, 0, 3L, recipient.ToArray(), nep17Owner.ProxyAddress.ToArray()),
            nep17Owner.ProxyAddress, token.Hash, Kind3(5, recipient), nep17));
        // A method named transfer with other parameter types is not a token transfer.
        var (other, otherOwner, otherAgent, notToken) = Setup("transfer", ContractParameterType.Hash160,
            ContractParameterType.Hash160, ContractParameterType.ByteArray);
        Assert.AreEqual(VMState.FAULT, Grant(other, settings, otherOwner, otherAgent, SmartAccountProtocol.SessionScopeBoundCall, notToken.Hash, Kind3(5, recipient)).State);
    }

    private static Transaction SessionTransaction(ProtocolSettings settings, TestSignerKey owner, TestSignerKey agent, UInt160 target,
        byte[] script, long systemFee = 1_000_000)
    {
        var tx = new Transaction
        {
            Nonce = (uint)(script.Length + 700),
            SystemFee = systemFee, NetworkFee = 100_000_000, ValidUntilBlock = 200, Attributes = [],
            Signers = [new Signer { Account = owner.ProxyAddress, Scopes = WitnessScope.CustomContracts, AllowedContracts = [target] }],
            Script = script, Witnesses = []
        };
        tx.Witnesses = [new Witness { InvocationScript = PushMinimal(SessionProof(settings, owner, agent, tx)), VerificationScript = owner.ProxyScript }];
        return tx;
    }

    // The agent signs the SmartAccount digest of the transaction, which does not cover the witnesses.
    private static byte[] SessionProof(ProtocolSettings settings, TestSignerKey owner, TestSignerKey agent, Transaction tx)
    {
        byte[] digest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
            owner.AccountId, 1UL, 0UL, tx.Hash.GetSpan());
        return BuildSessionProofBlob(agent.KeyHash, agent.Sign(digest));
    }

    [TestMethod]
    public void BoundSessionAuthorizesOnlyItsCallAndFailsClosedEverywhereElse()
    {
        const string spend = "spend";
        foreach (bool cap in new[] { false, true })
        {
            byte[] constraint = cap ? Kind2(spend, 1_000) : Kind1(spend, [7, 1]);
            var (snapshot, owner, agent, app) = Setup(spend,
                ContractParameterType.Hash160, cap ? ContractParameterType.Integer : ContractParameterType.ByteArray);
            var settings = SaSettings;
            ApplicationEngine grant = Grant(snapshot, settings, owner, agent, SmartAccountProtocol.SessionScopeBoundCall, app.Hash, constraint);
            Assert.AreEqual(VMState.HALT, grant.State, grant.FaultException?.ToString());
            grant.SnapshotCache.Commit();

            byte[] allowed = cap ? Template(app.Hash, spend, 15, 1000L, owner.ProxyAddress.ToArray())
                : Template(app.Hash, spend, 15, new byte[] { 7, 1 }, owner.ProxyAddress.ToArray());
            Transaction tx = SessionTransaction(settings, owner, agent, app.Hash, allowed);
            Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 100_000_000), "the exact call is authorized");
            long verificationGas;
            using (ApplicationEngine verify = ApplicationEngine.Create(TriggerType.Verification, tx, snapshot, MakeBlock(4), settings, 100_000_000))
            {
                verify.LoadScript(tx.Witnesses[0].VerificationScript);
                verify.LoadScript(tx.Witnesses[0].InvocationScript);
                Assert.AreEqual(VMState.HALT, verify.Execute(), verify.FaultException?.ToString());
                verificationGas = verify.FeeConsumed;
            }
            using (ApplicationEngine run = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(4), settings, 10_000_000_000))
            {
                run.LoadScript(allowed);
                // ASSERT consumes the callee's result, so HALT alone means the call returned true.
                Assert.AreEqual(VMState.HALT, run.Execute(), run.FaultException?.ToString());
                Assert.IsEmpty(run.ResultStack);
            }

            byte[][] denied = cap
                ?
                [
                    Template(app.Hash, spend, 15, 1001L, owner.ProxyAddress.ToArray()),
                    Template(app.Hash, spend, 15, 0, owner.ProxyAddress.ToArray()),
                    Template(app.Hash, spend, 15, owner.ProxyAddress.ToArray()),
                    Template(app.Hash, spend, 15, 0, 1000L, owner.ProxyAddress.ToArray()),
                    Template(app.Hash, "other", 15, owner.ProxyAddress.ToArray(), 1000L),
                ]
                :
                [
                    Template(app.Hash, spend, 15, new byte[] { 7, 2 }, owner.ProxyAddress.ToArray()),
                    Template(app.Hash, spend, 15, owner.ProxyAddress.ToArray()),
                    Template(app.Hash, spend, 15, new byte[] { 7 }, owner.ProxyAddress.ToArray()),
                    Template(NativeContract.GAS.Hash, spend, 15, new byte[] { 7, 1 }, owner.ProxyAddress.ToArray()),
                    Template(app.Hash, spend, 11, new byte[] { 7, 1 }, owner.ProxyAddress.ToArray()),
                    [.. Template(app.Hash, spend, 15, new byte[] { 7, 1 }, owner.ProxyAddress.ToArray()), (byte)OpCode.PUSH1, (byte)OpCode.DROP, 0x39],
                ];
            foreach (byte[] script in denied)
            {
                Transaction wrong = SessionTransaction(settings, owner, agent, app.Hash, script);
                Assert.IsFalse(wrong.VerifyWitnesses(settings, snapshot, 100_000_000), $"accepted {Convert.ToHexString(script)}");
                // Without a valid witness the application's witness check returns false and the template's ASSERT faults.
                using ApplicationEngine run = ApplicationEngine.Create(TriggerType.Application, wrong, snapshot, MakeBlock(4), settings, 10_000_000_000);
                run.LoadScript(script);
                Assert.AreEqual(VMState.FAULT, run.Execute(), $"accepted {Convert.ToHexString(script)}");
            }
            // The fee cap keeps applying on top of the call constraint.
            Assert.IsFalse(SessionTransaction(settings, owner, agent, app.Hash, allowed, (long)SessionFeeCap).VerifyWitnesses(settings, snapshot, 100_000_000));
            Transaction quoted = SessionTransaction(settings, owner, agent, app.Hash, allowed);
            long estimate = Neo.SmartContract.Helper.EstimateProxyWitnessMinimumFee(snapshot, settings, 3, 4, quoted, owner.AccountId,
                SessionProof(settings, owner, agent, quoted), true);
            Assert.IsGreaterThan(0L, estimate);
            quoted.Script = denied[0];
            Assert.AreEqual(-1L, Neo.SmartContract.Helper.EstimateProxyWitnessMinimumFee(snapshot, settings, 3, 4, quoted, owner.AccountId,
                SessionProof(settings, owner, agent, quoted), true));

            // revocation still applies: the tombstone replaces the longer record
            byte[] revokeDigest = SmartAccountProtocol.ComputeAdminDigest(settings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 1UL, 0UL, SmartAccountProtocol.AdminActionRevokeSession,
                SmartAccountProtocol.ComputeRevokeSessionPayloadHash(agent.KeyHash, 60));
            using (ApplicationEngine revoke = InvokeNative(snapshot, settings, "revokeSessionKey", persistingBlock: MakeBlock(4),
                args: [owner.AccountId.ToArray(), agent.KeyHash, (BigInteger)60, BuildSingleProofBlob(owner.Sign(revokeDigest))]))
            {
                Assert.AreEqual(VMState.HALT, revoke.State, revoke.FaultException?.ToString());
                revoke.SnapshotCache.Commit();
            }
            Assert.IsFalse(SessionTransaction(settings, owner, agent, app.Hash, allowed).VerifyWitnesses(settings, snapshot, 100_000_000));
            TestContext.WriteLine($"Bound session verification gas (kind {(cap ? 2 : 1)})={verificationGas}, estimate={estimate}.");
        }
    }

    [TestMethod]
    public void TransferCapSessionMovesNoMoreThanTheCapToTheListedRecipient()
    {
        var (snapshot, owner, agent, _) = Setup("spend", ContractParameterType.Hash160, ContractParameterType.ByteArray);
        var settings = SaSettings;
        UInt160 recipient = new(TestSignerKey.CreateEcdsa(0x58).AccountId.ToArray());
        const ulong cap = 3_00000000;
        ApplicationEngine grant = Grant(snapshot, settings, owner, agent, SmartAccountProtocol.SessionScopeBoundCall, NativeContract.GAS.Hash, Kind3(cap, recipient));
        Assert.AreEqual(VMState.HALT, grant.State, grant.FaultException?.ToString());
        grant.SnapshotCache.Commit();

        Transaction tx = SessionTransaction(settings, owner, agent, NativeContract.GAS.Hash,
            Template(NativeContract.GAS.Hash, "transfer", 15, 0, 2_00000000L, recipient.ToArray(), owner.ProxyAddress.ToArray()));
        Assert.IsTrue(tx.VerifyWitnesses(settings, snapshot, 100_000_000));
        using (ApplicationEngine run = ApplicationEngine.Create(TriggerType.Application, tx, snapshot, MakeBlock(4), settings, 10_000_000_000))
        {
            run.LoadScript(tx.Script);
            Assert.AreEqual(VMState.HALT, run.Execute(), run.FaultException?.ToString());
            run.SnapshotCache.Commit();
        }
        Assert.AreEqual(2_00000000L, NativeContract.GAS.BalanceOf(snapshot, recipient));

        Transaction over = SessionTransaction(settings, owner, agent, NativeContract.GAS.Hash,
            Template(NativeContract.GAS.Hash, "transfer", 15, 0, 3_00000001L, recipient.ToArray(), owner.ProxyAddress.ToArray()));
        Assert.IsFalse(over.VerifyWitnesses(settings, snapshot, 100_000_000));
        Transaction elsewhere = SessionTransaction(settings, owner, agent, NativeContract.GAS.Hash,
            Template(NativeContract.GAS.Hash, "transfer", 15, 0, 1L, owner.ProxyAddress.ToArray(), owner.ProxyAddress.ToArray()));
        // The three-argument form is not the template for a token whose transfer takes data.
        Transaction noData = SessionTransaction(settings, owner, agent, NativeContract.GAS.Hash,
            Template(NativeContract.GAS.Hash, "transfer", 15, owner.ProxyAddress.ToArray(), recipient.ToArray(), 1L));
        Assert.IsFalse(noData.VerifyWitnesses(settings, snapshot, 100_000_000));
        Assert.IsFalse(elsewhere.VerifyWitnesses(settings, snapshot, 100_000_000));
        Assert.AreEqual(2_00000000L, NativeContract.GAS.BalanceOf(snapshot, recipient));
    }
}
