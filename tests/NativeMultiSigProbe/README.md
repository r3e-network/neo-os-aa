# Native validator gas consumption and policy probe

Run from the repository root against an explicitly built native core runtime and
its matching packaged module artifacts:

```sh
dotnet run --project tests/NativeMultiSigProbe/NativeMultiSigProbe.csproj \
  -p:NativeRuntimeDirectory=/absolute/path/to/source-built/runtime \
  -p:UseArtifactsOutput=true -p:ArtifactsPath=/absolute/path/to/isolated/artifacts \
  -- /absolute/path/to/native-module-artifacts
```

The host has no Neo NuGet dependency. Its committed restore lock is intentionally
empty; the supplied runtime DLLs determine execution. Never substitute a public
Neo package or use a different profile digest. The JSON receipt binds both NEF
and manifest bytes, loaded Neo assembly hashes, probe sources, the lock and the
native SmartAccount core hash. The surrounding source-runtime build receipt
supplies core commit provenance.

This is an in-memory ApplicationEngine probe using the real v4 validator NEFs
(`SessionKeyValidator`, `NeoWitnessValidator`, `MultiSigValidator`), real P-256
session and member signatures and synthetic transaction signers. Each scenario
registers one account through `createAccount` with the three install actions, so
module ids follow registration order (Session 1, Witness 2, Member 3) and the
configuration nonce is 1. The probe builds the 13-field operation, its §4.3
digest preimage, the grant digest and the member preimage itself and checks each
against the core and module getters before routing the operation. It checks the
actual proxy Verification script under the platform's witness-trigger ceiling
(`Helper.MaxVerificationGas`, 1.5 GAS). Application runs under the transaction's
declared system fee, with no per-callback limit. It does not relay transactions,
validate external payer signatures, use a public network or prove private-chain
persistence. The separate SDK/NeoExpress runner covers those boundaries.

The 14 execution scenarios route one operation through each validator: the
SessionKeyValidator (S: approved, bad signature, malformed 64-byte signature
instead of the 96-byte grant DTO, method outside the grant scope, expired grant,
over the spending cap, expired deadline, stale credential generation; Maximum
uses a 128-byte description and a 2^255-1 amount), the NeoWitnessValidator
(N: quorum met, quorum missing, unconfigured instance; Maximum as above) and the
MultiSigValidator (M: a direct route, which the member-only module must refuse).
Admission rejections (`SA_DEADLINE_EXPIRED`, `SA_CREDENTIAL_STALE`) never reach
a callback; every other rejection fails inside `validateUserOp`; an approved
operation runs `validateUserOp` then `onUserOpComplete`, consumes the nonce and
emits `NonceChannelOpened` and `UserOpExecuted`. Storage, the derived nonce
channel and cursor, Session spending and last-use metadata and rollback
assertions accompany the gas checks. Two semantic controls complete the matrix:
one P-256 key, compressed or not, commits to the same canonical signer domain
across a Session and a Member instance, and a second non-isolated
NeoWitnessValidator instance is refused with `SA_MODULE_INSTANCE_ISOLATION_REQUIRED`.

Pricing is recorded explicitly. These measurements concern the tested official
modules at that pricing, not arbitrary third-party bytecode or all future
consensus/governance fee schedules. Clients must still simulate their exact
transaction and enforce independent fee limits.

The optional `--diagnose` argument records failed positive cases for cost triage;
a diagnostic receipt reports `FAIL` and must never be used as an acceptance gate.

## Repeatable local execution measurements

See [the recorded performance comparison](../../docs/OPERATIONS.md)
for measured results, build provenance and remaining limits.

Use a Release build and add `--benchmark` to emit a separate
`smartaccount-native-validator-benchmark/v2` receipt. The default without this
option remains the acceptance receipt (`smartaccount-native-validator-probe/v2`).
`--diagnose` cannot be combined with benchmark mode because every acceptance
assertion must pass.

```sh
dotnet run --project tests/NativeMultiSigProbe/NativeMultiSigProbe.csproj \
  --configuration Release \
  -p:NativeRuntimeDirectory=/absolute/path/to/source-built/runtime \
  -p:UseArtifactsOutput=true -p:ArtifactsPath=/absolute/path/to/isolated/probe \
  -p:UseSharedCompilation=false \
  -- /absolute/path/to/native-module-artifacts \
  --benchmark --warmup 5 --samples 30 > /absolute/path/to/benchmark.json
python3 scripts/native_budget_benchmark.py validate /absolute/path/to/benchmark.json
```

Each of the 14 operation scenarios is configured once. Its warmups and samples
reuse the same transaction script, signature, signers, block time and initial
nonce. Every invocation runs against a new clone of that starting snapshot;
successful and failed clones are both discarded. The probe checks that the
original committed snapshot stays unchanged after every warmup and sample.
Baseline and candidate runs generate signatures separately. The fixed-byte claim
applies within each scenario run; receipts compare scenario parameters and key
semantics, and do not prove identical signature or transaction-script bytes across
different runs.
The original acceptance execution then runs once with diagnostics to check
callback gas consumption, the committed nonce cursor, Session spending and
rollback. The domain-commitment and instance-isolation controls also run as
before; all of them are retained under `semanticControls`.

Only `ApplicationEngine.Execute()` is inside the monotonic `Stopwatch` interval.
Module compilation and deployment, account registration, argument construction,
signing, transaction/engine creation, script loading, snapshot enumeration,
assertions and engine disposal are outside it. Timed execution has no diagnostic
listener. The independent acceptance execution supplies `phaseGas` and
`executionResult`; its per-instruction tracing is never used for latency samples.
Warmups default to 5 and measured samples to 30; counts are explicit in the
receipt and may be changed with `--warmup` (0..10000) and `--samples` (1..10000).
A zero-warmup run includes possible cold JIT work and should be labeled accordingly.

Each sample records raw elapsed ticks, actual fee consumed, VM state, logical
storage metrics and the committed-storage-unchanged check. Convert ticks to seconds
using `environment.stopwatchFrequency`. `p50Ticks` and `p95Ticks` use the
nearest-rank order statistic: sorted sample at index `ceil(percentile * n) - 1`.
Small samples have coarse percentiles; raw samples remain available for analysis.

Storage metrics count all logical keys and serialized key/value bytes visible
through the snapshot. Key bytes include the serialized contract ID. The starting
snapshot, resulting effective storage and signed deltas are recorded. For a
FAULT, effective storage is the unchanged starting snapshot after discarding
the failed clone, so its deltas are zero. These are logical state sizes, not
physical database allocation, compaction, cache memory or disk writes.

Compare two receipts produced by the same probe source and runtime on the same
host, with identical pricing, scenarios, warmup/sample counts and timing settings:

```sh
python3 scripts/native_budget_benchmark.py compare \
  /absolute/path/to/baseline.json /absolute/path/to/candidate.json \
  --allow-artifact-change SessionKeyValidator.nef \
  --allow-artifact-change SessionKeyValidator.manifest.json \
  --require-improvement --output /absolute/path/to/comparison.json
```

Artifact changes are rejected unless explicitly allowed; an exception names one
of the six validator NEF or manifest files. The comparison preserves raw samples
and checks fee-independent verification results, VM states, logical storage
deltas, post-execution nonce channel and cursor and the original semantic
controls. Absolute storage bytes are reported but may change with the allowed
deployed NEF and manifest sizes. `--require-improvement` requires strictly lower
`onUserOpComplete` GAS for the Maximum `S` / `ok` boundary case; comparing a
receipt with itself must fail that gate. Timing changes alone do not satisfy the
deterministic GAS gate.

These measurements describe one in-memory execution environment. They exclude
mempool admission, external payer witness verification, relay, block production,
network fees, disk persistence and end-to-end confirmation latency. Host load,
thermal conditions, JIT and garbage collection can affect timing even when the
runtime and machine identity match. Keep these conditions controlled, retain the
runtime/module build provenance and raw receipts, and repeat complete runs when
assessing timing variation. Do not extrapolate the results to network throughput.
