// Replay the JS SDK call traces locally without an RPC server or a blockchain deployment.
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Neo.Extensions;
using Neo.Persistence;
using Neo.SmartContract;
using Neo.SmartContract.Native;
using Neo.VM;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using JsonSerializer = System.Text.Json.JsonSerializer;
using static Neo.UnitTests.SmartContract.Native.SmartAccountTestSupport;

namespace Neo.UnitTests.SmartContract.Native;

[TestClass]
public class AccountReads
{
    private static readonly JsonSerializerOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static int Size(object value) => JsonSerializer.SerializeToUtf8Bytes(value, Compact).Length;

    [TestMethod]
    public void ReplayReadBatches()
    {
        var input = Environment.GetEnvironmentVariable("SA_ACCOUNT_REQUESTS");
        var output = Environment.GetEnvironmentVariable("SA_ACCOUNT_REPORT");
        Assert.IsFalse(string.IsNullOrWhiteSpace(input), "Export SDK traces with SA_ACCOUNT_REQUESTS first.");
        Assert.IsFalse(string.IsNullOrWhiteSpace(output), "Set SA_ACCOUNT_REPORT for the local measurements.");
        using var traces = JsonDocument.Parse(File.ReadAllBytes(input));
        Assert.AreEqual(14, traces.RootElement.GetArrayLength());
        var owner = TestSignerKey.CreateMlDsa65(0x71);
        var absent = CreateSnapshot(SaSettings);
        var single = absent.CloneCache();
        // The setup helpers commit the supplied cache into its parent.
        BootstrapAccountOnChain(single.CloneCache(), SaSettings, owner);
        var threshold = single.CloneCache();
        ConfigureRosters(threshold.CloneCache(), owner);
        var states = new Dictionary<string, DataCache>
        {
            ["absent"] = absent, ["single"] = single, ["threshold"] = threshold
        };
        var rows = new List<object>();
        foreach (var trace in traces.RootElement.EnumerateArray())
            rows.Add(Measure(trace, states[trace.GetProperty("mode").GetString()]));
        File.WriteAllText(output, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));
    }

    [TestMethod]
    public void RejectUnsupportedTraceArgument()
    {
        var args = JsonSerializer.SerializeToElement(new object[] {
            NativeContract.SmartAccount.Hash.ToString(), "getAccount", new[] { new { type = "String" } }
        });
        Assert.ThrowsExactly<InvalidDataException>(() => Script("invokefunction", args));
    }

    [TestMethod]
    public void RejectDifferentResultAtTheSameStackDepth()
    {
        var call = new
        {
            method = "invokefunction",
            @params = new object[] { NativeContract.SmartAccount.Hash.ToString(), "getProtocolInfo", Array.Empty<object>() },
            stack = new[] { new { type = "Any" } }
        };
        var trace = JsonSerializer.SerializeToElement(new { mode = "absent", calls = new[] { call } });
        var snapshot = CreateSnapshot(SaSettings);
        var error = Assert.ThrowsExactly<AssertFailedException>(() => Measure(trace, snapshot));
        Assert.Contains("stack item 0 differs", error.Message);
    }

    private static void ConfigureRosters(DataCache snapshot, TestSignerKey owner)
    {
        const uint expiry = 100;
        byte[][] Roster(int offset)
        {
            var hashes = Enumerable.Range(offset, 10).Select(i =>
            {
                var key = TestSignerKey.CreateMlDsa65((byte)(0x71 + i));
                RegisterKeyOnChain(snapshot, SaSettings, key, 2);
                return key.KeyHash;
            }).ToArray();
            SortMembersAscending(hashes);
            return hashes;
        }
        byte[] Proof(byte action, byte[] payload) => BuildSingleProofBlob(owner.Sign(
            SmartAccountProtocol.ComputeAdminDigest(SaSettings.Network, NativeContract.SmartAccount.Hash,
                owner.AccountId, 1UL, 0UL, action, payload)));
        void Apply(string name, uint height, params object[] args)
        {
            using var vm = InvokeNative(snapshot, SaSettings, name, persistingBlock: MakeBlock(height), args: args);
            Assert.AreEqual(VMState.HALT, vm.State, vm.FaultException?.ToString());
            vm.SnapshotCache.Commit();
        }
        var members = Roster(1);
        var guardians = Roster(11);
        var id = owner.AccountId.ToArray();
        Apply("setGuardians", 3, id, (BigInteger)expiry, BigInteger.One, MembersParam(guardians),
            Proof(SmartAccountProtocol.AdminActionSetGuardians,
                SmartAccountProtocol.ComputeSetGuardiansPayloadHash(expiry, 0UL, 1, guardians)));
        Apply("proposeThreshold", 4, id, (BigInteger)expiry, (BigInteger)2, MembersParam(members),
            Proof(SmartAccountProtocol.AdminActionProposeThreshold,
                SmartAccountProtocol.ComputeProposeThresholdPayloadHash(expiry, 2, members)));
        Apply("applyThreshold", 4 + SmartAccountProtocol.ThresholdDelayBlocks, id);
    }

    private static byte[] Script(string method, JsonElement args)
    {
        if (method == "invokescript") return args[0].GetBytesFromBase64();
        Assert.AreEqual("invokefunction", method);
        Assert.AreEqual(NativeContract.SmartAccount.Hash.ToString(), args[0].GetString());
        var inputs = args[2].EnumerateArray().Select(x => x.GetProperty("type").GetString() switch
        {
            "Hash160" => (object)UInt160.Parse(x.GetProperty("value").GetString()),
            "ByteArray" => x.GetProperty("value").GetBytesFromBase64(),
            _ => throw new InvalidDataException(x.ToString())
        }).ToArray();
        using var builder = new ScriptBuilder();
        builder.EmitDynamicCall(NativeContract.SmartAccount.Hash, args[1].GetString(), CallFlags.All, inputs);
        return builder.ToArray();
    }

    private static object Measure(JsonElement trace, DataCache snapshot)
    {
        const string jsonrpc = "2.0";
        int calls = 0, requestBytes = 0, responseBytes = 0, scriptBytes = 0;
        long vmFee = 0, peakVmFee = 0;
        foreach (var call in trace.GetProperty("calls").EnumerateArray())
        {
            var id = ++calls;
            var method = call.GetProperty("method").GetString();
            var args = call.GetProperty("params");
            requestBytes += Size(new { jsonrpc, id, method, @params = args });
            if (method == "getstorage")
            {
                var raw = args[1].GetBytesFromBase64();
                Assert.AreEqual(SmartAccountProtocol.PrefixProxyIndex, raw[0]);
                var slot = StorageKey.Create(NativeContract.SmartAccount.Id, raw[0], raw[1..]);
                var value = snapshot.TryGet(slot)!.Value.ToArray();
                Assert.AreSequenceEqual(call.GetProperty("result").GetBytesFromBase64(), value);
                responseBytes += Size(new { jsonrpc, id, result = value });
                continue;
            }
            var script = Script(method, args);
            using var vm = ApplicationEngine.Create(TriggerType.Application, null, snapshot.CloneCache(),
                MakeBlock(5 + SmartAccountProtocol.ThresholdDelayBlocks), SaSettings, 100_000_000);
            vm.LoadScript(script);
            Assert.AreEqual(VMState.HALT, vm.Execute(), vm.FaultException?.ToString());
            Assert.IsEmpty(vm.Notifications);
            var expected = call.GetProperty("stack");
            var count = vm.ResultStack.Count;
            Assert.AreEqual(expected.GetArrayLength(), count);
            var stack = new JsonNode[count];
            for (int i = 0; i < count; i++)
            {
                stack[i] = JsonNode.Parse(vm.ResultStack.Peek(count - 1 - i).ToJson().ToString());
                var wire = JsonNode.Parse(expected[i].GetRawText());
                Assert.IsTrue(JsonNode.DeepEquals(wire, stack[i]),
                    $"{trace.GetProperty("mode")} {method} call {id}, stack item {i} differs from the SDK input");
            }
            scriptBytes += script.Length;
            vmFee += vm.FeeConsumed;
            peakVmFee = Math.Max(peakVmFee, vm.FeeConsumed);
            responseBytes += Size(new { jsonrpc, id, result = new {
                script, state = "HALT", gasconsumed = vm.FeeConsumed.ToString(), stack
            } });
        }
        return new
        {
            mode = trace.GetProperty("mode").GetString(), operation = trace.GetProperty("operation").GetString(),
            batched = trace.GetProperty("batched").GetBoolean(), calls, rounds = trace.GetProperty("rounds").GetInt32(),
            requestBytes, responseBytes, scriptBytes, vmFee, peakVmFee
        };
    }
}
