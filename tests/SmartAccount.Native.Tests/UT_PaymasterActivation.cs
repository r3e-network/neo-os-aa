using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Network.P2P.Payloads;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests;

[TestClass]
public class UT_PaymasterActivation
{
    [TestMethod]
    public void InstallationDoesNotEnableFeeReadsInTheSameBlock()
    {
        var settings = SaSettings with { Hardforks = SaSettings.Hardforks.SetItem(Hardfork.HF_Iara, 7) };
        var snapshot = CreateSnapshot(settings);
        Persist(snapshot, NativeContract.SmartAccount, settings, 7);
        var sponsor = TestSignerKey.CreateEcdsa(0x6c).AccountId;
        using var plan = InvokeNative(snapshot, settings, "getFeePlan", persistingBlock: MakeBlock(7), args: [sponsor]);
        using var used = InvokeNative(snapshot, settings, "hasUsedFeePlan", persistingBlock: MakeBlock(7),
            args: [sponsor, new byte[32], sponsor]);
        Assert.AreEqual(VMState.FAULT, plan.State);
        Assert.AreEqual(VMState.FAULT, used.State);
    }

    [TestMethod]
    public void TransferAssertionRequiresAnActualBoolean()
    {
        foreach (var opcode in new[] { OpCode.PUSHT, OpCode.PUSH1, OpCode.PUSHF })
        {
            using var engine = ApplicationEngine.Create(TriggerType.Application, null,
                TestBlockchain.GetTestSnapshotCache(), settings: ProtocolSettings.Default);
            engine.LoadScript(new byte[] { (byte)opcode, (byte)OpCode.ASSERT });
            Assert.AreEqual(opcode == OpCode.PUSHT, engine.ReturnedTrueBeforeAssertion(1));
        }
    }
}
