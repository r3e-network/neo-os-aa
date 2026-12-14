#if SMARTACCOUNT_PAYMASTER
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
    public void NextBlockSimulationCanStillCallTheCommittedBaseScript()
    {
        var settings = SaSettings with { Hardforks = SaSettings.Hardforks.SetItem(Hardfork.HF_Paymaster, 7) };
        var snapshot = CreateSnapshot(settings);
        using var discovery = InvokeNative(snapshot, settings, "getProtocolInfo", persistingBlock: MakeBlock(7));
        Assert.AreEqual(VMState.HALT, discovery.State, discovery.FaultException?.Message);
        Assert.AreEqual(9, ((VM.Types.Array)discovery.ResultStack.Pop()).Count);
        var old = NativeContract.SmartAccount.GetContractState(settings, 6).Manifest.Abi;
        var next = NativeContract.SmartAccount.GetContractState(settings, 7).Manifest.Abi;
        foreach (var method in old.Methods)
            Assert.AreEqual(method.Offset, next.GetMethod(method.Name, method.Parameters.Length).Offset, method.Name);
    }

    [TestMethod]
    public void InstallationDoesNotEnableFeeReadsInTheSameBlock()
    {
        var settings = SaSettings with { Hardforks = SaSettings.Hardforks.SetItem(Hardfork.HF_Paymaster, 7) };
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

    [TestMethod]
    public void ManifestRequiresASeparateFork()
    {
        var settings = ProtocolSettings.Default;
        settings = settings with { Hardforks = settings.Hardforks.SetItem(Hardfork.HF_PostQuantum, 1) };
        var service = NativeContract.SmartAccount;
        Assert.IsNull(service.GetContractState(settings, 99).Manifest.Abi.GetMethod("setFeePlan", 3));
        settings = settings with { Hardforks = settings.Hardforks.SetItem(Hardfork.HF_Paymaster, 7) };
        Assert.IsNull(service.GetContractState(settings, 6).Manifest.Abi.GetMethod("setFeePlan", 3));
        Assert.IsTrue(service.IsInitializeBlock(settings, 7, out _));
        Assert.IsFalse(service.IsInitializeBlock(settings, 8, out _));
        foreach (uint index in new uint[] { 7, 8 })
        {
            var abi = service.GetContractState(settings, index).Manifest.Abi;
            Assert.IsNotNull(abi.GetMethod("setFeePlan", 3));
            Assert.IsNotNull(abi.GetMethod("revokeFeePlan", 2));
            Assert.IsNotNull(abi.GetMethod("getFeePlan", 1));
            Assert.IsNotNull(abi.GetMethod("hasUsedFeePlan", 3));
        }
    }
}
#endif
