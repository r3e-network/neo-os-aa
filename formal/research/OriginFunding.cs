// Isolated Neo N3 funding experiment. Compile only through OriginFunding.targets.
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Ledger;
using Neo.Network.P2P;
using Neo.Network.P2P.Payloads;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using VmArray = Neo.VM.Types.Array;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class OriginFunding
{
    [TestMethod]
    public void OpeningWithZeroBalanceNeedsFundedSender()
    {
        var settings = SaSettings with { Network = 860833102 };
        using var vector = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "sa-origin-v1.json")));
        byte[] Field(string name) => Convert.FromHexString(vector.RootElement.GetProperty(name).GetString()!);
        var origin = TestSignerKey.CreateMlDsa65(Field("testOriginSeed"));
        Assert.AreSequenceEqual(Field("proxyWireHex"), origin.ProxyAddress.ToArray());
        var payer = TestSignerKey.CreateEcdsa(0x23);
        var rows = new List<object>();
        foreach (bool rotate in new[] { false, true })
        foreach (bool sponsored in new[] { false, true })
        {
            var snapshot = CreateSnapshot(settings);
            if (sponsored) BootstrapAccountOnChain(snapshot, settings, payer);
            var script = rotate ? Field("scriptHex") : SmartAccountProtocol.BuildBootstrapPrefixScript(origin.AccountId);
            Transaction Signed(long network, long system)
            {
                var opening = new Signer { Account = origin.ProxyAddress, Scopes = WitnessScope.CalledByEntry };
                var tx = new Transaction
                {
                    Nonce = 1, ValidUntilBlock = 12, SystemFee = system, NetworkFee = network,
                    Attributes = [], Witnesses = [], Script = script,
                    Signers = sponsored ? [new Signer { Account = payer.ProxyAddress, Scopes = WitnessScope.None }, opening] : [opening]
                };
                var digest = SmartAccountProtocol.ComputeTxDigest(settings.Network, NativeContract.SmartAccount.Hash,
                    origin.AccountId, 0UL, 0UL, tx.Hash.GetSpan());
                var proof = BuildBootstrapProofBlob(origin.SchemeId, origin.PublicKey, origin.Sign(digest));
                var witness = new Witness { InvocationScript = PushMinimal(proof), VerificationScript = origin.ProxyScript };
                tx.Witnesses = sponsored ? [PaymentWitness(payer, settings, tx), witness] : [witness];
                return tx;
            }

            long Execute(Transaction candidate, bool commit)
            {
                var child = snapshot.CloneCache();
                using var app = ApplicationEngine.Create(TriggerType.Application, candidate, child, MakeBlock(2), settings, candidate.SystemFee);
                app.LoadScript(candidate.Script);
                Assert.AreEqual(VMState.HALT, app.Execute(), app.FaultException?.ToString());
                if (commit) child.Commit();
                return app.FeeConsumed;
            }

            var draft = Signed(0, 1_000_000_000);
            long network = Neo.Wallets.Helper.CalculateNetworkFee(draft, snapshot, settings);
            long system = Execute(draft, false);
            var final = Signed(network, system);
            Assert.AreEqual(network, Neo.Wallets.Helper.CalculateNetworkFee(final, snapshot, settings));
            Assert.AreEqual(sponsored ? payer.ProxyAddress : origin.ProxyAddress, final.Sender);
            Assert.IsTrue(final.VerifyWitnesses(settings, snapshot, network));
            VerifyResult Check() => final.Verify(settings, snapshot, new TransactionVerificationContext(), []);
            long total = checked(network + system);
            Assert.AreEqual(BigInteger.Zero, NativeContract.GAS.BalanceOf(snapshot, final.Sender));
            var empty = Check();
            Assert.AreEqual(VerifyResult.InsufficientFunds, empty);
            MintGas(snapshot, settings, final.Sender, total - 1);
            var shortByOne = Check();
            Assert.AreEqual(VerifyResult.InsufficientFunds, shortByOne);
            MintGas(snapshot, settings, final.Sender, 1);
            var openingBalance = NativeContract.GAS.BalanceOf(snapshot, origin.ProxyAddress);
            Assert.AreEqual((BigInteger)(sponsored ? 0 : total), openingBalance);
            Assert.AreEqual((BigInteger)total, NativeContract.GAS.BalanceOf(snapshot, final.Sender));
            var exact = Check();
            Assert.AreEqual(VerifyResult.Succeed, exact);
            Assert.AreEqual(system, Execute(final, true));

            var state = (VmArray)InvokeReadOnly(snapshot, settings, "getAccount", origin.AccountId.ToArray());
            Assert.IsTrue(state[0].GetBoolean());
            int scheme = (int)state[1].GetInteger();
            Assert.AreEqual(rotate ? (int)SignatureScheme.Secp256r1Sha256 : (int)origin.SchemeId, scheme);
            Assert.AreEqual(0, (int)state[3].GetInteger());
            int epoch = (int)state[4].GetInteger();
            Assert.AreEqual(rotate ? 2 : 1, epoch);
            Assert.AreSequenceEqual(rotate ? Field("dailyKeyHash") : origin.KeyHash, state[2].GetSpan().ToArray());
            var address = InvokeReadOnly(snapshot, settings, "getAccountAddress", origin.AccountId.ToArray()).GetSpan().ToArray();
            Assert.AreSequenceEqual(Field("proxyWireHex"), address);
            rows.Add(new
            {
                opening = rotate ? "neo-sa-origin/v1" : "bootstrap", sponsored,
                bytes = final.ToArray().Length, network, system, total, openingBalance = (long)openingBalance,
                empty = empty.ToString(), shortByOne = shortByOne.ToString(), exact = exact.ToString(),
                proxyWireHex = Convert.ToHexStringLower(address), epoch, scheme
            });
        }
        var path = Environment.GetEnvironmentVariable("SA_ORIGIN_FUNDING");
        if (!string.IsNullOrWhiteSpace(path))
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(rows, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}
