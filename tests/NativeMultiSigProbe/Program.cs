using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Neo;
using Neo.Cryptography;
using Neo.Extensions;
using Neo.IO;
using Neo.Network.P2P.Payloads;
using Neo.Persistence;
using Neo.Persistence.Providers;
using Neo.SmartContract;
using Neo.SmartContract.Manifest;
using Neo.SmartContract.Native;
using Neo.VM;
using Neo.VM.Types;
using Neo.Wallets;
using A = Neo.VM.Types.Array;
using Ctx = Neo.VM.ExecutionContext;
using Json = System.Text.Json.JsonSerializer;

if (args.Length < 1) throw new ArgumentException("Pass the exact native module artifact directory.");
var artifacts = Path.GetFullPath(args[0]);
bool diagnose = false, benchmark = false, benchmarkCountsSpecified = false;
int warmupCount = 5, samplesPerCase = 30;
for (int i = 1; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--diagnose": diagnose = true; break;
        case "--benchmark": benchmark = true; break;
        case "--warmup":
        case "--samples":
            bool warmup = args[i] == "--warmup";
            if (++i >= args.Length || !int.TryParse(args[i], out int count) || count < (warmup ? 0 : 1) || count > 10_000)
                throw new ArgumentException("Warmup count must be 0..10000 and sample count must be 1..10000.");
            if (warmup) warmupCount = count; else samplesPerCase = count;
            benchmarkCountsSpecified = true;
            break;
        default: throw new ArgumentException("Unknown probe option: " + args[i]);
    }
}
if (diagnose && benchmark) throw new ArgumentException("Benchmark receipts require the strict acceptance checks; --diagnose cannot be combined with --benchmark.");
if (benchmarkCountsSpecified && !benchmark) throw new ArgumentException("--warmup and --samples require --benchmark.");
bool allPassed = true;
var rows = new List<object>();
var benchmarkRows = new List<object>();
object? pricing = null;
// Execute wrong result shapes in the actual VM before trusting HALT as approval.
using (var control = new Harness())
{
    Require(control.VerifyResultControl([(byte)OpCode.PUSHT]), "Boolean true verification control failed.");
    foreach (byte[] script in new byte[][] { [], [(byte)OpCode.PUSHF], [(byte)OpCode.PUSHT, (byte)OpCode.PUSHT], [(byte)OpCode.PUSH1], [(byte)OpCode.PUSHNULL] })
        Require(!control.VerifyResultControl(script), "Verification result guard accepted false, empty, multiple or non-Boolean results.");
}
// Registration allocates module ids in action order: Session, Witness, Member.
const int SessionId = 1, WitnessId = 2, MemberId = 3;
// Reviewed v4 matrix. This probe is the independent producer: it registers an account with the three native
// profile validators, builds the 13-field operation and its §4.3 digest itself, and routes one operation through
// the real SessionKeyValidator (S), NeoWitnessValidator (N) or MultiSigValidator (M) NEF. M is a threshold
// member only: a direct route to it must be refused.
var scenarios = new (string Route, string Name, bool Maximum)[]
{
    ("S", "ok", false), ("S", "ok", true), ("S", "badSignature", false), ("S", "malformed", false),
    ("S", "wrongMethod", false), ("S", "expired", false), ("S", "overCap", false), ("S", "expiredDeadline", false),
    ("S", "staleGeneration", false),
    ("N", "ok", false), ("N", "ok", true), ("N", "quorumMissing", false), ("N", "unconfigured", false),
    ("M", "directRoute", false)
};
foreach (var scenario in scenarios)
{
    using var h = new Harness();
    pricing ??= h.Pricing;
    bool session = scenario.Route == "S", member = scenario.Route == "M";
    UInt160 sessionContract = h.Deploy(artifacts, "SessionKeyValidator"), witnessContract = h.Deploy(artifacts, "NeoWitnessValidator"), memberContract = h.Deploy(artifacts, "MultiSigValidator");
    UInt160 token = h.Token();
    string method = scenario.Name == "wrongMethod" ? "approve" : "transfer";
    var sessionKey = Key(1);
    var memberKey = Key(2);
    // Largest positive VM Integer: 32 bytes with a clear sign bit, the SDK's PUSHINT256 ceiling.
    BigInteger maximumInteger = (BigInteger.One << 255) - 1;
    BigInteger amount = scenario.Maximum ? maximumInteger : 1_000_000;
    BigInteger cap = scenario.Maximum ? maximumInteger : scenario.Name == "overCap" ? amount - 1 : amount * 2 - 1;
    string description = new string('x', scenario.Maximum ? 128 : 16);
    // An expired grant is configured inside its lifetime; the chain then moves past it.
    bool expiredGrant = scenario.Name == "expired";
    BigInteger validUntil = new BigInteger(h.Time) + (expiredGrant ? Harness.Delay : 20 * Harness.Delay);
    byte[] salt = new byte[32];
    UInt160 account = h.AccountId(Harness.Owner, salt);
    object[] sessionInit = ["setSessionKey", sessionKey.PublicKey.EncodePoint(true), token, "transfer", validUntil, cap, description];
    object[] witnessInit = scenario.Name == "unconfigured" ? [] : ["setSigners", new object[] { Harness.Owner, Harness.Other }, 2];
    object[] memberInit = ["setMemberKey", memberKey.PublicKey.EncodePoint(true)];
    object[][] actions =
    [
        [1, 1, sessionContract, h.ProfileDigest(sessionContract), sessionInit],
        [1, 1, witnessContract, h.ProfileDigest(witnessContract), witnessInit],
        [1, 1, memberContract, h.ProfileDigest(memberContract), memberInit]
    ];
    h.Call(Harness.Core, "createAccount", [account, Harness.Owner, salt, actions]);
    var state = (A)h.Call(Harness.Core, "getAccount", [account]);
    Require(state[0].GetBoolean() && state[3].GetInteger() == 1 && state[4].GetInteger() == 1, "Registration must land an active account at authority epoch 1 and configuration nonce 1.");
    var modules = (A)h.Call(Harness.Core, "getModules", [account, "validator", BigInteger.Zero, 32]);
    Require(modules[0] is A ids && ids.Count == 3 && ids[0].GetInteger() == SessionId && ids[1].GetInteger() == WitnessId && ids[2].GetInteger() == MemberId && modules[2].GetInteger() == 1, "Module ids must follow registration order.");
    UInt160 routed = session ? sessionContract : member ? memberContract : witnessContract;
    UInt160 proxy = new(h.Call(Harness.Core, "getAccountAddress", [account]).GetSpan());
    if (expiredGrant) h.Time += 2 * Harness.Delay;
    byte[] subkey = new byte[32];
    BigInteger validatorId = session ? SessionId : member ? MemberId : WitnessId;
    BigInteger generation = scenario.Name == "staleGeneration" ? 2 : 1;
    // §6: the channel is derived, never chosen: bytes 8..31 of the namespace digest, top bit clear.
    byte[] namespaceDigest = SHA256.HashData([4, .. Harness.Core.ToArray(), .. account.ToArray(), .. U64BE(1), .. U64BE(validatorId), .. U64BE(generation), .. subkey]);
    BigInteger channel = new BigInteger([(byte)(namespaceDigest[8] & 0x7F), .. namespaceDigest[9..]], isUnsigned: true, isBigEndian: true);
    BigInteger nonce = channel << 64;
    BigInteger deadline = new BigInteger(h.Time) + (scenario.Name == "expiredDeadline" ? BigInteger.MinusOne : new BigInteger(Harness.Delay));
    object?[] targetArgs = [proxy, Harness.Other, amount, null];
    object?[] unsignedOp = [4, token, method, targetArgs, nonce, subkey, deadline, validatorId, generation, 1, 1, new byte[0], new object[0]];
    byte[] preimage = [.. Encoding.UTF8.GetBytes("NeoSmartAccount/UserOperation"), 4, .. U32LE(Harness.Network), .. Harness.Core.ToArray(), .. account.ToArray(), .. U64BE(validatorId), .. U64BE(generation), .. U64BE(1), .. U64BE(1), .. BinarySerializer.Serialize(Literal.Stack(unsignedOp), 16384, 16384)];
    // The core blanks field 11 before hashing but requires the field to be nonempty on input, so the digest
    // query carries a one-byte placeholder; the real signature is produced after the digest.
    object?[] digestOp = (object?[])unsignedOp.Clone();
    digestOp[11] = new byte[1];
    byte[] digest = h.Call(Harness.Core, "getOperationDigest", [account, digestOp]).GetSpan().ToArray();
    Require(SHA256.HashData(preimage).SequenceEqual(digest), "Independent §4.3 preimage differs from the core digest.");
    byte[] grantDigest = GrantDigest(account, sessionKey.PublicKey.EncodePoint(true), token, validUntil, cap);
    if (session) Require(grantDigest.SequenceEqual(h.Call(sessionContract, "getGrantDigest", [account, SessionId]).GetSpan()), "Independent grant digest differs from the configured instance.");
    byte[] signature;
    if (session) signature = [.. grantDigest, .. Crypto.Sign(preimage, scenario.Name == "badSignature" ? Key(9) : sessionKey)];
    else if (member) signature = Crypto.Sign(MemberPreimage(digest, MemberId, 1), memberKey);
    else signature = [1];
    // A bare 64-byte signature is not the 96-byte grant DTO the session validator requires.
    if (scenario.Name == "malformed") signature = Crypto.Sign(preimage, sessionKey);
    object?[] operation = (object?[])unsignedOp.Clone();
    operation[11] = signature;
    bool approved = scenario.Name == "ok";
    string? rejection = approved ? null : scenario.Name switch
    {
        "expiredDeadline" => "SA_DEADLINE_EXPIRED",
        "staleGeneration" => "SA_CREDENTIAL_STALE",
        _ => "SA_VALIDATION_REJECTED",
    };
    string[] expectedPhases = approved ? ["validateUserOp", "onUserOpComplete"] : rejection == "SA_VALIDATION_REJECTED" ? ["validateUserOp"] : [];
    UInt160[] signers = scenario.Name == "quorumMissing" ? [Harness.Owner, proxy] : [Harness.Owner, Harness.Other, proxy];
    var measured = benchmark ? h.Benchmark(Harness.Core, "executeUserOp", [account, operation], signers, approved ? VMState.HALT : VMState.FAULT, warmupCount, samplesPerCase) : null;
    // Under the Verification trigger the core answers admissibility only: an in-deadline operation of an active
    // account is accepted and no credential is verified there. That happens once, in executeUserOp.
    var verification = h.Verify(account, operation, signers);
    bool admissible = scenario.Name != "expiredDeadline";
    Require(verification.state == (admissible ? "HALT" : "FAULT") && verification.authorized == admissible, "Verification did not answer admissibility for the operation.");
    var beforeExecution = Harness.Storage(h.Snapshot);
    var trace = new GasTrace(routed); h.Trace = trace;
    h.Call(Harness.Core, "executeUserOp", [account, operation], expectSuccess: false, signers: signers);
    h.Trace = null;
    var execution = h.Execution;
    Console.Error.WriteLine(Json.Serialize(new { scenario.Route, scenario.Name, scenario.Maximum, result = execution, verification, phases = trace.Rows }));
    var scenarioRow = new
    {
        route = scenario.Route, name = scenario.Name, maximum = scenario.Maximum,
        validatorId = validatorId.ToString(), credentialGeneration = generation.ToString(),
        descriptionBytes = description.Length, amount = amount.ToString(), dataLength = 0,
        methodBytes = Encoding.UTF8.GetByteCount(method), timestamp = h.Time.ToString(), priorSpent = "0",
        signatureBytes = signature.Length, argumentDepth = 1
    };
    if (diagnose && execution.state != (approved ? "HALT" : "FAULT")) { allPassed = false; rows.Add(new { scenario = scenarioRow, accountId = account.ToString(), result = execution, verification, phases = trace.Rows }); continue; }
    Require(execution.state == (approved ? "HALT" : "FAULT"), $"Unexpected {scenario.Route}/{scenario.Name}: {Json.Serialize(execution)}");
    Require(approved ? execution.error is null : execution.error is not null && execution.error.Contains(rejection!), "Rejection carried an unexpected error code.");
    Require(execution.notifications == (approved ? 2 : 0), "Execution must emit NonceChannelOpened + UserOpExecuted on success and nothing on rejection.");
    Require(trace.Names().SequenceEqual(expectedPhases), "Callback phases differ from the v4 route: " + Json.Serialize(trace.Rows));
    Require(approved || beforeExecution.OrderBy(x => x.Key).SequenceEqual(Harness.Storage(h.Snapshot).OrderBy(x => x.Key)), "Rejected operation changed persisted storage.");
    // getNonce derives the channel from the account's current generation; the probe reads the exact derived
    // channel instead so a stale-generation operation is checked against the channel it named.
    BigInteger afterSequence = h.Call(Harness.Core, "getNonceSequence", [account, channel]).GetInteger();
    BigInteger afterNonce = (channel << 64) | afterSequence;
    Require(afterSequence == (approved ? 1 : 0), "Wrong nonce cursor after execution.");
    if (session)
    {
        BigInteger spent = h.Call(sessionContract, "getSpentAmount", [account, SessionId]).GetInteger();
        Require(spent == (approved ? amount : 0), "Spending must be booked exactly once by the completed operation.");
        var metadata = (A)h.Call(sessionContract, "getSessionKeyMetadata", [account, SessionId]);
        Require(metadata.Count == 3 && metadata[1].GetInteger() == (approved ? new BigInteger(h.Time) : 0), "Last-use timestamp must follow completion only.");
    }
    rows.Add(new { scenario = scenarioRow, accountId = account.ToString(), result = execution, verification, phases = trace.Rows });
    if (measured is not null) benchmarkRows.Add(new
    {
        scenario = scenarioRow,
        expectedState = approved ? "HALT" : "FAULT",
        measured.startingStorage, measured.samples, measured.p50Ticks, measured.p95Ticks,
        executionResult = execution, verification, phaseGas = trace.Rows,
        postExecutionState = new { nonceChannel = channel.ToString(), nonce = afterNonce.ToString() }
    });
}
// One P-256 key, compressed or not, commits to the same canonical domain across a session and a member
// instance. The core never consults domains: the commitment is a tooling contract of the two validators.
foreach (bool uncompressed in new[] { false, true })
{
    using var h = new Harness();
    var key = Key(1);
    UInt160 sessionContract = h.Deploy(artifacts, "SessionKeyValidator"), memberContract = h.Deploy(artifacts, "MultiSigValidator");
    UInt160 token = h.Token();
    byte[] salt = new byte[32];
    UInt160 account = h.AccountId(Harness.Owner, salt);
    const int member = 2;
    object[] sessionInit = ["setSessionKey", key.PublicKey.EncodePoint(true), token, "transfer", new BigInteger(h.Time) + 20 * Harness.Delay, 1000, "domain vector"];
    object[] memberInit = ["setMemberKey", key.PublicKey.EncodePoint(!uncompressed)];
    object[][] actions =
    [
        [1, 1, sessionContract, h.ProfileDigest(sessionContract), sessionInit],
        [1, 1, memberContract, h.ProfileDigest(memberContract), memberInit]
    ];
    h.Call(Harness.Core, "createAccount", [account, Harness.Owner, salt, actions]);
    var sessionDomain = (A)h.Call(sessionContract, "getSignerDomains", [account, SessionId]);
    var memberDomain = (A)h.Call(memberContract, "getSignerDomains", [account, member]);
    byte[] independent = SHA256.HashData([.. "NeoSmartAccount/SignerDomain"u8, 1, 2, .. key.PublicKey.EncodePoint(true)]);
    Require(sessionDomain.Count == 1 && memberDomain.Count == 1 && sessionDomain[0].GetSpan().SequenceEqual(memberDomain[0].GetSpan()) && independent.SequenceEqual(sessionDomain[0].GetSpan()), "Same P-256 key must commit to one canonical domain across session and member instances.");
    string domain = Convert.ToHexString(independent).ToLowerInvariant();
    // Independent vector: P-256 generator (private scalar 1), SHA-256 over the 26-byte prefix ‖ 0x02 ‖ compressed point.
    Require(domain == "63eb71f76d80b691777492f0c001c6609b7b14759885981d2ff81c358e8989e8", "Canonical domain differs from the reviewed generator-key vector.");
    byte[] digest = SHA256.HashData("operation digest vector"u8);
    byte[] memberDigest = SHA256.HashData([.. "NeoSmartAccount/ThresholdMember"u8, 4, .. digest, .. U64BE(member), .. U64BE(1)]);
    Require(h.Call(memberContract, "getMemberDigest", [account, member, digest]).GetSpan().SequenceEqual(memberDigest), "Member digest differs from the independent §5 preimage.");
    rows.Add(new { label = "same-key-domain-commitment", uncompressed, sessionModuleId = SessionId, memberModuleId = member, domain, memberDigest = Convert.ToHexString(memberDigest).ToLowerInvariant() });
}
// NeoWitnessValidator declares instanceIsolation false: a second instance of the same contract must be refused.
{
    using var h = new Harness();
    UInt160 witnessContract = h.Deploy(artifacts, "NeoWitnessValidator");
    byte[] salt = new byte[32];
    UInt160 account = h.AccountId(Harness.Owner, salt);
    object[] init = ["setSigners", new object[] { Harness.Owner, Harness.Other }, 2];
    object[] install = [1, 1, witnessContract, h.ProfileDigest(witnessContract), init];
    object[][] actions = [install, install];
    var before = Harness.Storage(h.Snapshot);
    h.Call(Harness.Core, "createAccount", [account, Harness.Owner, salt, actions], expectSuccess: false);
    var result = h.Execution;
    Require(h.LastState == VMState.FAULT && result.error is not null && result.error.Contains("SA_MODULE_INSTANCE_ISOLATION_REQUIRED"), "A non-isolated validator must not be installed twice.");
    Require(before.OrderBy(x => x.Key).SequenceEqual(Harness.Storage(h.Snapshot).OrderBy(x => x.Key)), "Rejected registration changed persisted storage.");
    rows.Add(new { label = "instance-isolation-required", result, accountPersisted = false });
}
var artifactHashes = new[] { "SessionKeyValidator", "NeoWitnessValidator", "MultiSigValidator" }.SelectMany(n => new[] { n + ".nef", n + ".manifest.json" }).ToDictionary(n => n, n => Hash(Path.Combine(artifacts, n)));
var runtimeAssemblyHashes = AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && a.GetName().Name!.StartsWith("Neo", StringComparison.Ordinal) && a.Location.Length > 0).ToDictionary(a => Path.GetFileName(a.Location), a => Hash(a.Location));
var probeSourceHashes = new[] { "Program.cs", "NativeMultiSigProbe.csproj", "packages.lock.json" }.ToDictionary(n => n, n => Hash(Path.Combine(Directory.GetCurrentDirectory(), "tests", "NativeMultiSigProbe", n)));
object receipt = benchmark ? new
{
    schema = "smartaccount-native-validator-benchmark/v2", status = allPassed ? "PASS" : "FAIL", publicNetworksTouched = false,
    mode = "fixed-snapshot-discard", immutableOperationPerCase = true, diagnosticsDuringTiming = false,
    timingBoundary = "ApplicationEngine.Execute", quantileMethod = "nearest-rank", warmupCount, samplesPerCase,
    environment = new
    {
        frameworkDescription = RuntimeInformation.FrameworkDescription, osDescription = RuntimeInformation.OSDescription,
        osArchitecture = RuntimeInformation.OSArchitecture.ToString(), processArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
        machineName = Environment.MachineName, runtimeVersion = Environment.Version.ToString(), processorCount = Environment.ProcessorCount,
        stopwatchFrequency = Stopwatch.Frequency, stopwatchIsHighResolution = Stopwatch.IsHighResolution,
        serverGC = System.Runtime.GCSettings.IsServerGC, gcLatencyMode = System.Runtime.GCSettings.LatencyMode.ToString()
    },
    pricing, coreHash = Harness.Core.ToString(), artifactHashes, runtimeAssemblyHashes, probeSourceHashes, cases = benchmarkRows,
    // These controls ran outside all timed intervals, including the domain
    // commitment and instance isolation checks. Preserve their results for comparison.
    semanticControls = rows
} : new
{
    schema = "smartaccount-native-validator-probe/v2", status = allPassed ? "PASS" : "FAIL", publicNetworksTouched = false,
    execution = "ApplicationEngine host probe; synthetic transaction signers, real v4 validator NEFs, P256 session and member signatures",
    pricing, coreHash = Harness.Core.ToString(), artifactHashes, runtimeAssemblyHashes, probeSourceHashes, cases = rows
};
Console.WriteLine(Json.Serialize(receipt, new JsonSerializerOptions { WriteIndented = true }));

Environment.ExitCode = allPassed ? 0 : 1;

static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
static KeyPair Key(byte marker) { var raw = new byte[32]; raw[^1] = marker; return new KeyPair(raw); }
static byte[] U64BE(BigInteger value) => U64Word(checked((ulong)value));
static byte[] U64Word(ulong value) { byte[] word = new byte[8]; BinaryPrimitives.WriteUInt64BigEndian(word, value); return word; }
static byte[] U32LE(uint value) { byte[] word = new byte[4]; BinaryPrimitives.WriteUInt32LittleEndian(word, value); return word; }
// 32-byte big-endian word of a non-negative integer, as the session grant digest spells its spending limit.
static byte[] U256(BigInteger value)
{
    byte[] word = new byte[32], little = value.ToByteArray();
    for (int i = 0; i < little.Length && i < word.Length; i++) word[word.Length - 1 - i] = little[i];
    return word;
}
// SHA256("NeoSmartAccount/SessionGrant" ‖ U1(4) ‖ accountId ‖ U64BE(moduleId) ‖ U64BE(generation) ‖ pubKey(33) ‖ target(20) ‖ U8(methodLength) ‖ method ‖ U64BE(validUntil) ‖ U256(limit)).
static byte[] GrantDigest(UInt160 account, byte[] sessionKey, UInt160 token, BigInteger validUntil, BigInteger cap) =>
    SHA256.HashData([.. "NeoSmartAccount/SessionGrant"u8, 4, .. account.ToArray(), .. U64BE(SessionId), .. U64BE(1), .. sessionKey, .. token.ToArray(), 8, .. "transfer"u8, .. U64BE(validUntil), .. U256(cap)]);
// The 80-byte threshold member preimage whose SHA-256 is the member digest D_i.
static byte[] MemberPreimage(byte[] digest, BigInteger memberId, BigInteger generation) =>
    [.. "NeoSmartAccount/ThresholdMember"u8, 4, .. digest, .. U64BE(memberId), .. U64BE(generation)];
// The SDK's literal grammar (shared/nativeSmartAccount.mjs): data always PUSHDATA at its minimal width,
// integers in the smallest 8/16/32/64/128/256-bit slot, containers PACK with NEWARRAY0 for the empty one.
// The native entry script decoder accepts exactly this grammar, so nothing else is emitted.
internal static class Literal
{
    internal static StackItem Stack(object? value) => value switch
    {
        null => StackItem.Null,
        UInt160 hash => new ByteString(hash.ToArray()),
        object?[] values => new A(values.Select(Stack)),
        byte[] bytes => new ByteString(bytes),
        string text => new ByteString(Encoding.UTF8.GetBytes(text)),
        BigInteger integer => new Integer(integer),
        int number => new Integer(number),
        _ => throw new ArgumentException("Unsupported probe value.")
    };

    internal static void Emit(ScriptBuilder builder, StackItem item)
    {
        switch (item)
        {
            case Null:
                builder.Emit(OpCode.PUSHNULL);
                break;
            case Neo.VM.Types.Boolean value:
                builder.Emit(value.GetBoolean() ? OpCode.PUSHT : OpCode.PUSHF);
                break;
            case Integer value:
                EmitInteger(builder, value.GetInteger());
                break;
            case ByteString bytes:
                EmitData(builder, bytes.GetSpan());
                break;
            case A array:
                if (array.Count == 0) { builder.Emit(OpCode.NEWARRAY0); break; }
                for (int i = array.Count - 1; i >= 0; i--) Emit(builder, array[i]);
                EmitInteger(builder, array.Count);
                builder.Emit(OpCode.PACK);
                break;
            default:
                throw new ArgumentException("Unsupported probe literal.");
        }
    }

    internal static void EmitInteger(ScriptBuilder builder, BigInteger value)
    {
        if (value >= -1 && value <= 16) { builder.Emit((OpCode)((byte)OpCode.PUSH0 + (int)value)); return; }
        byte[] minimal = value.ToByteArray();
        int slot = minimal.Length switch { 1 => 1, 2 => 2, <= 4 => 4, <= 8 => 8, <= 16 => 16, _ => 32 };
        byte[] operand = new byte[slot];
        minimal.CopyTo(operand, 0);
        builder.Emit(slot switch { 1 => OpCode.PUSHINT8, 2 => OpCode.PUSHINT16, 4 => OpCode.PUSHINT32, 8 => OpCode.PUSHINT64, 16 => OpCode.PUSHINT128, _ => OpCode.PUSHINT256 }, operand);
    }

    internal static void EmitData(ScriptBuilder builder, ReadOnlySpan<byte> data)
    {
        if (data.Length <= byte.MaxValue) builder.Emit(OpCode.PUSHDATA1, [(byte)data.Length, .. data]);
        else if (data.Length <= ushort.MaxValue) builder.Emit(OpCode.PUSHDATA2, [.. BitConverter.GetBytes((ushort)data.Length), .. data]);
        else builder.Emit(OpCode.PUSHDATA4, [.. BitConverter.GetBytes(data.Length), .. data]);
    }
}

sealed record Execution(string state, long gas, string? error, int notifications);
sealed record Verification(string state, bool authorized, int resultCount, string? resultType, bool? booleanResult,
    long gasConsumedDatoshi, long gasLimitDatoshi, string? exception);
sealed record StorageMetrics(long keyCount, long keyBytes, long valueBytes, long totalBytes)
{
    internal static StorageMetrics Of(Dictionary<string, string> storage)
    {
        long keys = storage.Sum(pair => (long)pair.Key.Length / 2);
        long values = storage.Sum(pair => (long)pair.Value.Length / 2);
        return new(storage.Count, keys, values, checked(keys + values));
    }
    internal StorageMetrics Subtract(StorageMetrics before) => new(keyCount - before.keyCount,
        keyBytes - before.keyBytes, valueBytes - before.valueBytes, totalBytes - before.totalBytes);
}
sealed record BenchmarkSample(long elapsedTicks, string state, long feeConsumedDatoshi,
    StorageMetrics logicalStorage, StorageMetrics storageDelta, bool committedStorageUnchanged);
sealed record BenchmarkRun(StorageMetrics startingStorage, BenchmarkSample[] samples, long p50Ticks, long p95Ticks);

// A phase's consumption is the delta of the engine's own fee counter: the
// declared system fee of the transaction is the only bound a callback has.
sealed class GasTrace(UInt160 routed) : IDiagnostic
{
    private ApplicationEngine engine = null!;
    private string? phase;
    private BigInteger phaseStart;
    private readonly List<(string Phase, BigInteger Consumed)> phases = [];

    public object[] Rows { get { Close(null); return phases.Select(pair => (object)new { phase = pair.Phase, consumedDatoshi = pair.Consumed.ToString() }).ToArray(); } }
    public string[] Names() { Close(null); return phases.Select(pair => pair.Phase).ToArray(); }

    public void Initialized(ApplicationEngine value) => engine = value;
    public void Disposed() { }
    public void CallFromNative(UInt160 target, string method, StackItem[] arguments)
    {
        if (target == routed && method is "validateUserOp" or "onUserOpComplete") Close(method);
    }
    private void Close(string? next)
    {
        if (phase is not null) phases.Add((phase, engine.FeeConsumed - phaseStart));
        phase = next;
        phaseStart = engine.FeeConsumed;
    }
    public void ContextLoaded(Ctx context) { }
    public void ContextUnloaded(Ctx context) { }
    public void PreExecuteInstruction(Instruction instruction) { }
    public void PostExecuteInstruction(Instruction instruction) { }
}

sealed class Harness : IDisposable
{
    internal static readonly UInt160 Owner = UInt160.Parse("0x0101010101010101010101010101010101010101");
    internal static readonly UInt160 Other = UInt160.Parse("0x0202020202020202020202020202020202020202");
    internal static UInt160 Core => NativeContract.SmartAccount.Hash;
    internal const uint Network = 0x4E50524F;
    internal const ulong Delay = 86_400_000;
    internal ulong Time;
    internal IDiagnostic? Trace;
    internal Execution Execution = new("NONE", 0, null, 0);
    internal VMState LastState;
    private readonly NeoSystem system;
    internal StoreCache Snapshot;
    private readonly ProtocolSettings settings = ProtocolSettings.Default with
    {
        Network = Network,
        SeedList = [],
        StandbyCommittee = [Neo.Cryptography.ECC.ECPoint.Parse("036b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296", Neo.Cryptography.ECC.ECCurve.Secp256r1)],
        ValidatorsCount = 1,
        Hardforks = Enum.GetValues<Hardfork>().ToImmutableDictionary(value => value, _ => 0u)
    };

    internal Harness()
    {
        system = new(settings, new MemoryStoreProvider());
        Snapshot = system.GetSnapshotCache();
        Time = NativeContract.Ledger.GetBlock(Snapshot, NativeContract.Ledger.CurrentHash(Snapshot))!.Timestamp + 1000;
    }

    // Deterministic v4 identity: RIPEMD160(SHA256(domain ‖ custody ‖ salt)) reversed.
    internal UInt160 AccountId(UInt160 custody, byte[] salt)
    {
        byte[] digest = Crypto.Hash160([0xAA, 0x52, 0x47, 0x04, .. custody.ToArray(), .. salt]);
        System.Array.Reverse(digest);
        return new UInt160(digest);
    }

    // The profile digest the installer declares: SHA-256 of the module's own canonical getModuleProfile().
    internal byte[] ProfileDigest(UInt160 contract) => SHA256.HashData(Call(contract, "getModuleProfile", []).GetSpan());

    // The SDK entry script of one dynamic call: arguments literal, CallFlags, method, target, Contract.Call.
    private static Transaction Transaction(UInt160 target, string method, object?[] arguments, UInt160[] signers)
    {
        using var builder = new ScriptBuilder();
        Literal.Emit(builder, Literal.Stack(arguments));
        Literal.EmitInteger(builder, (int)CallFlags.All);
        Literal.EmitData(builder, Encoding.UTF8.GetBytes(method));
        Literal.EmitData(builder, target.ToArray());
        builder.EmitSysCall(ApplicationEngine.System_Contract_Call);
        return new Transaction
        {
            Script = builder.ToArray(),
            Signers = signers.Select(account => new Signer { Account = account, Scopes = WitnessScope.Global }).ToArray(),
            Attributes = [],
            Witnesses = []
        };
    }

    private Block ApplicationBlock() => new()
    {
        Header = new Header
        {
            Index = 1,
            Timestamp = Time,
            PrevHash = UInt256.Zero,
            MerkleRoot = UInt256.Zero,
            NextConsensus = UInt160.Zero,
            Witness = new Witness { InvocationScript = ReadOnlyMemory<byte>.Empty, VerificationScript = ReadOnlyMemory<byte>.Empty }
        },
        Transactions = []
    };

    private static bool IsVerificationAuthorized(ApplicationEngine engine) => engine.State == VMState.HALT
        && engine.ResultStack.Count == 1 && engine.ResultStack.Peek() is Neo.VM.Types.Boolean value && value.GetBoolean();

    internal StackItem Call(UInt160 target, string method, object?[] arguments, bool expectSuccess = true, UInt160[]? signers = null)
    {
        var transaction = Transaction(target, method, arguments, signers ?? [Owner]);
        var working = Snapshot.CloneCache();
        using var engine = ApplicationEngine.Create(TriggerType.Application, transaction, working, ApplicationBlock(), settings,
            gas: 10_000_000_000, diagnostic: Trace);
        engine.LoadScript(transaction.Script);
        LastState = engine.Execute();
        Execution = new Execution(LastState.ToString(), engine.FeeConsumed, engine.FaultException?.Message, engine.Notifications.Count);
        if (expectSuccess && LastState != VMState.HALT) throw new Exception(method + ": " + engine.FaultException);
        // Match persistence: a FAULT discards the entire transaction's clone.
        if (LastState == VMState.HALT) working.Commit();
        return LastState == VMState.HALT && engine.ResultStack.Count > 0 ? engine.ResultStack.Peek() : StackItem.Null;
    }

    internal BenchmarkRun Benchmark(UInt160 target, string method, object?[] arguments, UInt160[] signers,
        VMState expectedState, int warmupCount, int samplesPerCase)
    {
        if (Trace is not null) throw new InvalidOperationException("Timing requires diagnostics to be disabled.");
        // Construct the signed operation's enclosing script once. Every repeat
        // sees the same operation, signers, time, nonce and initial storage.
        var transaction = Transaction(target, method, arguments, signers);
        var block = ApplicationBlock();
        var before = Storage(Snapshot);
        var startingStorage = StorageMetrics.Of(before);
        var samples = new List<BenchmarkSample>(samplesPerCase);
        for (int i = 0; i < warmupCount + samplesPerCase; i++)
        {
            var working = Snapshot.CloneCache();
            using var engine = ApplicationEngine.Create(TriggerType.Application, transaction, working, block, settings,
                gas: 10_000_000_000, diagnostic: null);
            engine.LoadScript(transaction.Script);
            long start = Stopwatch.GetTimestamp();
            var state = engine.Execute();
            long elapsed = Stopwatch.GetTimestamp() - start;
            // Snapshot enumeration, assertions, engine creation/disposal and
            // result conversion are deliberately outside the timed interval.
            if (state != expectedState) throw new InvalidOperationException("Benchmark state differs from the approval predicate: " + engine.FaultException);
            if (!before.OrderBy(pair => pair.Key).SequenceEqual(Storage(Snapshot).OrderBy(pair => pair.Key)))
                throw new InvalidOperationException("A discarded benchmark invocation changed committed storage.");
            // A FAULT discards all writes. Report its effective storage after
            // rollback, not the transient dirty clone that is never committed.
            var logicalStorage = state == VMState.HALT ? StorageMetrics.Of(Storage(working)) : startingStorage;
            if (i >= warmupCount) samples.Add(new(elapsed, state.ToString(), checked((long)engine.FeeConsumed),
                logicalStorage, logicalStorage.Subtract(startingStorage), true));
            // Never Commit(), including successful warmups and samples.
        }
        long[] ordered = samples.Select(sample => sample.elapsedTicks).Order().ToArray();
        long Quantile(int percentile) => ordered[(int)(((long)ordered.Length * percentile + 99) / 100) - 1];
        return new(startingStorage, samples.ToArray(), Quantile(50), Quantile(95));
    }

    internal object Pricing => new
    {
        executionFeeFactor = NativeContract.Policy.GetExecFeeFactor(settings, Snapshot, 1),
        storagePriceDatoshi = NativeContract.Policy.GetStoragePrice(Snapshot),
        globalVerificationLimitDatoshi = Neo.SmartContract.Helper.MaxVerificationGas,
        internalFeeScale = (ApplicationEngine.FeeFactor * ApplicationEngine.OpcodePriceMultiplier).ToString()
    };

    // The proxy's witness check: the exact proxy script asks verify(accountId) for the entry script's
    // operation under the Verification trigger, at the same chain time the execution sees.
    internal Verification Verify(UInt160 account, object?[] operation, UInt160[] signers)
    {
        var transaction = Transaction(Core, "executeUserOp", [account, operation], signers);
        using var proxy = new ScriptBuilder();
        proxy.EmitDynamicCall(Core, "verify", CallFlags.ReadOnly, account);
        var before = Storage(Snapshot);
        using var engine = ApplicationEngine.Create(TriggerType.Verification, transaction, Snapshot.CloneCache(), ApplicationBlock(), settings,
            gas: Neo.SmartContract.Helper.MaxVerificationGas);
        engine.LoadScript(proxy.ToArray(), configureState: state => state.CallFlags = CallFlags.ReadOnly);
        LastState = engine.Execute();
        if (!before.OrderBy(pair => pair.Key).SequenceEqual(Storage(Snapshot).OrderBy(pair => pair.Key)))
            throw new InvalidOperationException("Verification changed committed state.");
        bool single = engine.ResultStack.Count == 1;
        return new Verification(LastState.ToString(), IsVerificationAuthorized(engine), engine.ResultStack.Count,
            single ? engine.ResultStack.Peek().Type.ToString() : null,
            single && engine.ResultStack.Peek() is Neo.VM.Types.Boolean value ? value.GetBoolean() : null,
            engine.FeeConsumed, Neo.SmartContract.Helper.MaxVerificationGas, engine.FaultException?.Message);
    }

    internal bool VerifyResultControl(byte[] script)
    {
        using var engine = ApplicationEngine.Create(TriggerType.Verification, null, Snapshot.CloneCache(), null, settings,
            gas: Neo.SmartContract.Helper.MaxVerificationGas);
        engine.LoadScript(script);
        engine.Execute();
        return IsVerificationAuthorized(engine);
    }

    internal static Dictionary<string, string> Storage(DataCache snapshot) => snapshot.Find((byte[]?)null)
        .ToDictionary(pair => Convert.ToHexString(pair.Key.ToArray()), pair => Convert.ToHexString(pair.Value.Value.Span));

    // Deploy the production artifact pair with the native core as deploy data, and verify the deployed bytes.
    internal UInt160 Deploy(string directory, string name)
    {
        byte[] nef = File.ReadAllBytes(Path.Combine(directory, name + ".nef"));
        string manifest = File.ReadAllText(Path.Combine(directory, name + ".manifest.json"));
        var deployed = (A)Call(NativeContract.ContractManagement.Hash, "deploy", [nef, manifest, Core]);
        UInt160 hash = new(deployed[2].GetSpan());
        var contract = NativeContract.ContractManagement.GetContract(Snapshot, hash)!;
        if (!contract.Nef.ToArray().SequenceEqual(nef) || contract.Manifest.ToJson().ToString() != ContractManifest.Parse(manifest).ToJson().ToString())
            throw new InvalidOperationException("Deployed artifact bytes differ from the supplied production artifacts.");
        return hash;
    }

    // Test-only target: it enforces the real proxy witness but has no token
    // supply. Both of its methods share one ABI, so a scope miss reaches the
    // validator rather than a missing-method fault.
    internal UInt160 Token()
    {
        using var builder = new ScriptBuilder();
        builder.Emit(OpCode.INITSLOT, new byte[] { 0, 4 }).Emit(OpCode.LDARG0)
            .EmitSysCall(ApplicationEngine.System_Runtime_CheckWitness).Emit(OpCode.RET);
        var nef = new NefFile { Compiler = "CostProbe", Source = "", Tokens = [], Script = builder.ToArray() };
        nef.CheckSum = NefFile.ComputeChecksum(nef);
        var manifest = new ContractManifest
        {
            Name = "CostProbeTransfer",
            Groups = [],
            SupportedStandards = [],
            Permissions = [],
            Trusts = WildcardContainer<ContractPermissionDescriptor>.Create(),
            Abi = new ContractAbi
            {
                Methods = new[] { "transfer", "approve" }.Select(name => new ContractMethodDescriptor
                {
                    Name = name, Offset = 0, Safe = false, ReturnType = ContractParameterType.Boolean,
                    Parameters = new[] { ContractParameterType.Hash160, ContractParameterType.Hash160, ContractParameterType.Integer, ContractParameterType.Any }
                        .Select((type, index) => new ContractParameterDefinition { Name = "a" + index, Type = type }).ToArray()
                }).ToArray(),
                Events = []
            }
        };
        var deployed = (A)Call(NativeContract.ContractManagement.Hash, "deploy", [nef.ToArray(), manifest.ToJson().ToString(), null]);
        return new UInt160(deployed[2].GetSpan());
    }
    public void Dispose() { Snapshot.Dispose(); system.Dispose(); }
}
