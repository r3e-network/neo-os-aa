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
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

public partial class UT_FeeWitness
{
    private UInt160 Actor => Contract.CreateSignatureRedeemScript(source.PublicKey).ToScriptHash();

    private static bool Trial(DataCache parent, params Transaction[] transactions)
    {
        var block = MakeBlock(2);
        block.Transactions = transactions;
        return PaymasterCandidate.Validate(Enabled(), parent, block);
    }

    private static ContractState Target(byte[] body, bool hasData = true)
    {
        var manifest = TestUtils.CreateManifest("claim", ContractParameterType.Boolean, hasData
            ? [ContractParameterType.Hash160, ContractParameterType.ByteArray] : [ContractParameterType.Hash160]);
        return TestUtils.GetContract(body, manifest);
    }

    private static byte[] ActionTerms(byte[] common, ContractState target, byte[] data, uint limit = 1, UInt160 actor = null)
    {
        byte[] pin = new byte[10];
        BinaryPrimitives.WriteInt32LittleEndian(pin, target.Id);
        BinaryPrimitives.WriteUInt16LittleEndian(pin.AsSpan(4), target.UpdateCounter);
        BinaryPrimitives.WriteUInt32LittleEndian(pin.AsSpan(6), limit);
        return [actor is null ? (byte)3 : (byte)0x83, .. common[1..29], .. target.Hash.ToArray(), .. pin,
            5, .. "claim"u8, (byte)data.Length, .. data, .. actor?.ToArray() ?? []];
    }

    private Transaction Call(byte[] plan, ContractState target, byte[] data, uint nonce = 0,
        CallFlags flags = CallFlags.States | CallFlags.AllowNotify, TestSignerKey owner = null,
        string method = "claim", UInt160 subject = null)
    {
        var signer = owner?.ProxyAddress ?? Actor;
        using ScriptBuilder sb = new();
        sb.EmitPush(plan).Emit(OpCode.DROP);
        object[] args = data.Length == 0 ? [subject ?? signer] : [subject ?? signer, data];
        sb.EmitDynamicCall(target.Hash, method, flags, args).Emit(OpCode.ASSERT);
        var tx = new Transaction
        {
            Script = sb.ToArray(), Attributes = [], Witnesses = [], Nonce = nonce,
            Signers = [new Signer { Account = sponsor.ProxyAddress, Scopes = WitnessScope.None },
                new Signer { Account = signer, Scopes = WitnessScope.CalledByEntry }],
            NetworkFee = Gas, SystemFee = Gas, ValidUntilBlock = 10
        };
        tx.Witnesses = [new Witness { VerificationScript = sponsor.ProxyScript, InvocationScript = PushMinimal([5]) },
            owner is null ? new Witness { VerificationScript = Contract.CreateSignatureRedeemScript(source.PublicKey),
                InvocationScript = PushMinimal(tx.Sign(source, Enabled().Network)) } : PaymentWitness(owner, Enabled(), tx)];
        return tx;
    }

    [TestMethod]
    public void ScopedMigrationRequiresListedProxyAndExactSignedSource()
    {
        var (parent, plan) = Install(true, configure: terms =>
            [0xC2, .. terms[1..], .. Actor.ToArray(), .. user.ProxyAddress.ToArray()]);
        bool Check(Transaction tx) => SmartAccount.TryGetSponsorship(Enabled(), parent, 2, tx, out _);
        Assert.IsTrue(Check(Open(plan, 1)));
        Assert.IsTrue(Check(Open(plan, 128)));
        Assert.IsFalse(Check(Open(plan)));
        Assert.IsFalse(Check(Open(plan, 129)));
        Assert.IsFalse(Check(Open(plan, 1, openingKey: TestSignerKey.CreateMlDsa65(0x32))));
        var (other, id) = Install(true, configure: terms => [0x42, .. terms[1..], .. user.ProxyAddress.ToArray()]);
        Assert.IsFalse(SmartAccount.TryGetSponsorship(Enabled(), other, 2, Open(id, 1), out _));
        var (required, forced) = Install(true, configure: terms => [2, .. terms[1..]]);
        Assert.IsFalse(SmartAccount.TryGetSponsorship(Enabled(), required, 2, Open(forced), out _));
        Assert.IsTrue(SmartAccount.TryGetSponsorship(Enabled(), required, 2, Open(forced, 17), out _));
        Assert.AreEqual(1u, SmartAccount.ReadFeePlan(parent, sponsor.AccountId, 2).RemainingCount);
    }

    [TestMethod]
    public void ScopedApplicationBindsSignedActionAndCountsEachAddressAcrossBlocks()
    {
        using ScriptBuilder body = new();
        body.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness).Emit(OpCode.NIP).Emit(OpCode.RET);
        var target = Target(body.ToArray());
        var (parent, plan) = Install(false, 4, 10 * Gas, t => ActionTerms(t, target, [7, 1], 2, Actor), target);
        var settings = Enabled();
        var tx = Call(plan, target, [7, 1]);
        bool Check(Transaction request) => SmartAccount.TryGetSponsorship(settings, parent, 2, request, out _);
        Assert.IsTrue(Check(tx));
        Assert.AreEqual(VerifyResult.Succeed, tx.Verify(settings, parent, new TransactionVerificationContext(), []));
        Assert.IsGreaterThan(0L, tx.CalculateNetworkFee(parent, settings));
        Assert.IsTrue(Trial(parent, tx));
        Assert.IsFalse(Check(Call(plan, target, [7, 2])));
        Assert.IsFalse(Check(Call(plan, target, [])));
        Assert.IsFalse(Check(Call(plan, target, [7, 1], flags: CallFlags.All)));
        Assert.IsFalse(Check(Call(plan, target, [7, 1], method: "other")));
        Assert.IsFalse(Check(Call(plan, target, [7, 1], subject: user.ProxyAddress)));
        Assert.IsFalse(Check(Call(plan, target, [7, 1], owner: user)));
        Assert.IsFalse(Check(Call(plan, Target([(byte)OpCode.RET]), [7, 1])));
        Assert.IsFalse(Check(Open(plan)));
        var script = tx.Script.ToArray();
        for (int i = 0; i < script.Length; i++)
        {
            tx.Script = script.AsMemory(0, i);
            Assert.IsFalse(Check(tx), $"truncated at {i}");
        }
        byte[] trailing = [.. script, (byte)OpCode.NOP];
        tx.Script = trailing;
        Assert.IsFalse(Check(tx));
        tx.Script = script;
        var second = Call(plan, target, [7, 1], nonce: 1);
        Assert.IsTrue(Trial(parent, tx, second));
        Assert.IsFalse(Trial(parent, tx, second, Call(plan, target, [7, 1], nonce: 2)));
        Assert.IsFalse(SmartAccount.IsFeePlanUsed(parent, sponsor.AccountId, plan, Actor));
        SmartAccount.DebitFeePlan(parent, sponsor.AccountId, plan, Actor, 2 * Gas, 2);
        Assert.IsTrue(SmartAccount.IsFeePlanUsed(parent, sponsor.AccountId, plan, Actor));
        Assert.IsTrue(Check(tx));
        SmartAccount.DebitFeePlan(parent, sponsor.AccountId, plan, Actor, 2 * Gas, 3);
        Assert.IsFalse(SmartAccount.TryGetSponsorship(settings, parent, 4, tx, out _));
        Assert.ThrowsExactly<InvalidOperationException>(() =>
            SmartAccount.DebitFeePlan(parent, sponsor.AccountId, plan, Actor, 2 * Gas, 4));
        Assert.AreEqual(2u, SmartAccount.ReadFeePlan(parent, sponsor.AccountId, 4).RemainingCount);
    }

    [TestMethod]
    public void ScopedApplicationRejectsStaleDeploymentAndAcceptsRegisteredOwners()
    {
        using ScriptBuilder body = new();
        body.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness).Emit(OpCode.RET);
        var target = Target(body.ToArray(), false);
        var (parent, plan) = Install(false, configure: t => ActionTerms(t, target, []), target: target);
        var owner = TestSignerKey.CreateEcdsa(0x62);
        BootstrapAccountOnChain(parent, Enabled(), owner);
        var tx = Call(plan, target, [], owner: owner);
        Assert.AreEqual(VerifyResult.Succeed, tx.Verify(Enabled(), parent, new TransactionVerificationContext(), []));
        Assert.IsTrue(Trial(parent, tx));
        parent.DeleteContract(target.Hash);
        Assert.IsFalse(SmartAccount.TryGetSponsorship(Enabled(), parent, 2, tx, out _));
        target.UpdateCounter++;
        parent.AddContract(target.Hash, target);
        Assert.IsFalse(SmartAccount.TryGetSponsorship(Enabled(), parent, 2, tx, out _));
        Assert.ThrowsExactly<ArgumentException>(() => tx.CalculateNetworkFee(parent, Enabled()));
    }

    [TestMethod]
    public void ScopedApplicationRejectsInvalidTermsBeforeInstallation()
    {
        var target = Target([(byte)OpCode.RET]);
        foreach (var (offset, value) in new (int, byte)[] { (0, 0x43), (49, 2), (53, 1), (55, 0), (55, 2),
            (59, 0), (59, 33), (60, (byte)'_'), (62, 0), (65, 65), (65, 0) })
            Install(false, configure: t =>
            {
                var bytes = ActionTerms(t, target, [7, 1]);
                bytes[offset] = value;
                return bytes;
            }, target: target, invalid: true);
        Install(false, configure: t => ActionTerms(t, target, []), target: target, invalid: true);
        Install(false, configure: t => ActionTerms(t, target, [7, 1]), invalid: true);
    }

    [TestMethod]
    [DataRow(OpCode.CALL)]
    [DataRow(OpCode.CALL_L)]
    public void ScopedTrialAcceptsSameScriptWitnessCheck(OpCode call)
    {
        using ScriptBuilder body = new();
        // The helper starts just after the call instruction and the caller's RET.
        body.Emit(call, call == OpCode.CALL ? [3] : [6, 0, 0, 0]).Emit(OpCode.RET);
        body.EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness).Emit(OpCode.RET);
        var target = Target(body.ToArray(), hasData: false);
        var (parent, plan) = Install(false, configure: t => ActionTerms(t, target, []), target: target);
        var tx = Call(plan, target, []);
        var before = SmartAccount.ReadFeePlan(parent, sponsor.AccountId, 2);
        Assert.AreEqual(VerifyResult.Succeed, tx.Verify(Enabled(), parent, new TransactionVerificationContext(), []));
        Assert.IsTrue(PaymasterCandidate.NeedsTrial(tx));
        Assert.IsTrue(Trial(parent, tx));
        Assert.IsFalse(SmartAccount.IsFeePlanUsed(parent, sponsor.AccountId, plan, Actor));
        var after = SmartAccount.ReadFeePlan(parent, sponsor.AccountId, 2);
        Assert.AreEqual(before.RemainingCount, after.RemainingCount);
        Assert.AreEqual(before.RemainingFee, after.RemainingFee);
    }

    [TestMethod]
    public void ScopedTrialRejectsSecondaryDispatchEvenWithAPositiveReturn()
    {
        foreach (bool dynamicScript in new[] { false, true })
        {
            var parent = CreateSnapshot(Enabled());
            using ScriptBuilder body = new();
            body.Emit(OpCode.DROP);
            if (dynamicScript)
                body.Emit(OpCode.NEWARRAY0).EmitPush(0).EmitPush(new byte[] { (byte)OpCode.PUSHT })
                    .EmitSysCall(ApplicationEngine.System_Runtime_LoadScript);
            else
                body.EmitDynamicCall(NativeContract.GAS.Hash, "symbol");
            body.Emit(OpCode.DROP).Emit(OpCode.PUSHT).Emit(OpCode.RET);
            var target = Target(body.ToArray(), false);
            parent.AddContract(target.Hash, target);
            using ScriptBuilder entry = new();
            entry.EmitDynamicCall(target.Hash, "claim", CallFlags.All, Actor).Emit(OpCode.ASSERT);
            byte[] script = entry.ToArray();
            using var control = ApplicationEngine.Create(TriggerType.Application, null, parent, MakeBlock(2), Enabled(), Gas);
            control.LoadScript(script);
            Assert.AreEqual(VMState.HALT, control.Execute(), control.FaultException?.ToString());
            using var trial = ApplicationEngine.Create(TriggerType.Application, null, parent, MakeBlock(2), Enabled(), Gas);
            trial.LoadScript(script);
            Assert.IsFalse(trial.ReturnedTrueBeforeAssertion(script.Length - 1));
        }
    }

    [TestMethod]
    public void SponsoredContractCannotUseNativeDispatchBeforeAssertion()
    {
        using ScriptBuilder body = new();
        body.Emit(OpCode.DROP).EmitPush(0).EmitSysCall(ApplicationEngine.System_Contract_CallNative)
            .Emit(OpCode.PUSHT).Emit(OpCode.RET);
        var target = Target(body.ToArray(), false);
        var (parent, plan) = Install(false, configure: terms => ActionTerms(terms, target, []), target: target);
        var tx = Call(plan, target, []);
        using var trial = ApplicationEngine.Create(TriggerType.Application, tx, parent.CloneCache(), MakeBlock(2), Enabled(), Gas);
        trial.LoadScript(tx.Script);
        Assert.IsFalse(trial.ReturnedTrueBeforeAssertion(tx.Script.Length - 1));
        // Reject before the native dispatcher is entered, independently of VM fault handling.
        Assert.IsNull(trial.FaultException);
        Assert.AreEqual(ApplicationEngine.System_Contract_CallNative.Hash, trial.CurrentContext.CurrentInstruction.TokenU32);
        Assert.IsFalse(Trial(parent, tx));
        Assert.IsFalse(SmartAccount.IsFeePlanUsed(parent, sponsor.AccountId, plan, Actor));
        Assert.AreEqual(1u, SmartAccount.ReadFeePlan(parent, sponsor.AccountId, 2).RemainingCount);
    }

    [TestMethod]
    public void ScopedApplicationRequiresBooleanSuccessAndIsolatedExecution()
    {
        foreach (var code in new[] { OpCode.PUSHT, OpCode.PUSHF, OpCode.PUSH1, OpCode.ABORT })
        {
            var target = Target([(byte)OpCode.DROP, (byte)code, (byte)OpCode.RET], false);
            var (parent, plan) = Install(false, configure: t => ActionTerms(t, target, []), target: target);
            var tx = Call(plan, target, []);
            Assert.AreEqual(code == OpCode.PUSHT, Trial(parent, tx));
            Assert.IsFalse(SmartAccount.IsFeePlanUsed(parent, sponsor.AccountId, plan, Actor));
        }
    }
}
