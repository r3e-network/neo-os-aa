// Opt-in check of the activation block versus the committed deployment state.
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Ledger;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class ActivationTimeline
{
    private static Transaction SignedOpening(ProtocolSettings settings)
    {
        var key = TestSignerKey.CreateMlDsa65(0x41);
        var tx = new Transaction
        {
            Nonce = 909, SystemFee = 300_000_000, NetworkFee = 50_000_000,
            ValidUntilBlock = 12, Attributes = [], Witnesses = [],
            Signers = [new Signer { Account = key.ProxyAddress, Scopes = WitnessScope.CalledByEntry }],
            Script = SmartAccountProtocol.BuildBootstrapPrefixScript(key.AccountId)
        };
        var digest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
            key.AccountId, 0, 0, tx.Hash.GetSpan());
        var proof = BuildBootstrapProofBlob(key.SchemeId, key.PublicKey, key.Sign(digest));
        tx.Witnesses = [new Witness { InvocationScript = PushMinimal(proof), VerificationScript = key.ProxyScript }];
        return tx;
    }

    private static void CommitEmptyBlock(ProtocolSettings settings, DataCache parent, uint height)
    {
        var block = MakeBlock(height);
        block.Header.PrevHash = NativeContract.Ledger.CurrentHash(parent);
        foreach (var trigger in new[] { TriggerType.OnPersist, TriggerType.PostPersist })
        {
            using var sb = new ScriptBuilder();
            sb.EmitSysCall(trigger == TriggerType.OnPersist
                ? ApplicationEngine.System_Contract_NativeOnPersist : ApplicationEngine.System_Contract_NativePostPersist);
            using var engine = ApplicationEngine.Create(trigger, null, parent, block, settings, 10_000_000_000);
            engine.LoadScript(sb.ToArray());
            Assert.AreEqual(VMState.HALT, engine.Execute(), engine.FaultException?.ToString());
            engine.SnapshotCache.Commit();
        }
    }

    [TestMethod]
    [DataRow(2, true)]
    [DataRow(3, true)]
    [DataRow(2, false)]
    public void OpeningFollowsCommittedDeployment(int registryHeight, bool enabled)
    {
        const uint deployment = 3;
        var settings = TestProtocolSettings.Default with
        {
            Hardforks = TestProtocolSettings.Default.Hardforks.SetItem(Hardfork.HF_PostQuantum, (uint)registryHeight),
            SmartAccountEnabled = enabled,
            SmartAccountActivationHeight = enabled && registryHeight < deployment ? deployment : null
        };
        var parent = TestBlockchain.GetTestSnapshotCache();
        var opening = SignedOpening(settings);
        Assert.HasCount(5266, opening.Witnesses[0].InvocationScript.ToArray());
        MintGas(parent, settings, opening.Sender, opening.SystemFee + opening.NetworkFee);
        for (uint height = 1; height <= deployment + 1; height++)
        {
            var candidate = MakeBlock(height);
            candidate.Header.PrevHash = NativeContract.Ledger.CurrentHash(parent);
            candidate.Header.MerkleRoot = opening.Hash;
            candidate.Transactions = [opening];
            Assert.AreEqual(0u, candidate.Version);
            Assert.AreEqual((byte)0, opening.Version);
            Assert.AreEqual(height - 1, NativeContract.Ledger.CurrentIndex(parent));
            bool expected = enabled && height > deployment;
            string at = $"F={registryHeight}, enabled={enabled}, candidate={height}";
            Assert.AreEqual(expected, NativeContract.ContractManagement.GetContract(parent, NativeContract.SmartAccount.Hash) is not null, at);
            Assert.AreEqual(enabled && height >= deployment, candidate.VerifyPayloadCeilings(settings), at);
            Assert.AreEqual(expected, opening.VerifyWitnesses(settings, parent, opening.NetworkFee), at);
            var check = opening.Verify(settings, parent, new TransactionVerificationContext(), []);
            Assert.AreEqual(expected, check == VerifyResult.Succeed, $"{at} tx={check}");
            Assert.AreEqual(expected, candidate.VerifyTransactionsAgainstParent(settings, parent), at);
            CommitEmptyBlock(settings, parent, height);
        }
    }
}
