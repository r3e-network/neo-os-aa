# Native SmartAccount Implementation (Witness-First)

This directory holds the Neo N3 native C# consensus implementation of the unpublished [SmartAccount Witness-First Specification](../../protocol/NEO_SmartAccount_Protocol.md) (`Record Schema 1`, `23` ABI methods / `13` events, `profileDigest = 66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6`). [`profile.json`](profile.json) records the canonical source roots, entrypoints, open gates, and verification commands.

## Architecture Summary

The native contract singleton (`SmartAccount`) and Layer-0 scheme infrastructure run strictly inside the node (`contracts/native/`):

- `HF_PostQuantum` enables the scheme registry. When `SmartAccountEnabled` is true, `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`. The explicit height must be at least the fork height. Omit it when the service is disabled. Use the next block height for mempool checks and the block's own height for replay.
- **Application script.** Block and transaction checks limit `tx.Script` to 65,535 bytes while the service is disabled or before `H_SA`. Starting at `H_SA`, a 65,536-byte application script fits if the complete serialized transaction stays within 102,400 bytes. This size rule also applies to ordinary transactions.
- **Witness scripts.** An invocation over 1,024 bytes requires an eligible 60-byte proxy transaction witness with a single minimal push, a candidate height at or above `H_SA` and the deployed service in committed parent state. The invocation limit is 67,072 bytes. First deployment during OnPersist at `H_SA` therefore permits these witnesses from `H_SA + 1`. A service deployed at genesis can be used in the first eligible transaction block. Header and `ExtensiblePayload` invocations retain their 1,024-byte limit.
- **(`SmartAccount` Native Singleton, `SmartAccountEnabled` / `SmartAccountActivationHeight`)**: Zero-prerequisite `60 B` proxy script supporting both `0x01` single-key and `0x04` direct threshold genesis (`tag = 0x04`, zero initial delay), built-in custody key rotation (`epoch` monotonic + immediate old-key invalidation), built-in `M-of-N` threshold enforcement with 4 separated `40,320`-block (`201,600` at 3 s MainNet) ready/expiry delays/windows (`proposeThreshold` / `applyThreshold` / `cancelThreshold`), dual-mode scoped delegation / `PolicyGuard` (`DirectContract` / `CalledByGuard` + `maxFeePerTx` + `getTxSessionKey` + `revokeAllSessions`), and native non-reentrant social recovery (`setGuardians` / `initiateRecovery` / `cancelRecovery` / `finalizeRecovery` / `getRecovery`), delegating per-transaction replay and caller authorization natively to Neo N3 `Transaction.Nonce` and `WitnessScope`.

See the [verification matrix](../../docs/engineering/VERIFICATION-AND-GATES.md) and [open acceptance ledger](../../docs/SA-NATIVE-OPEN-BOUNDARIES.json) for what local unit/VM suites cover and which protocol/network gates remain `OPEN` (`implementationVerified: false`).

## Neo Core Checkout Location

The overlay core project ([`Neo.csproj`](Neo.csproj)) and native test project ([`tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj`](../../tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj)) compile against the sibling Neo core checkout (`../neo-native-core` by default). To point at another checkout, set **one absolute path**:

```bash
export NEOOS_NATIVE_CORE_SOURCE="$(cd ../native-core && pwd -P)"
dotnet build SmartAccount.sln -c Release -p:CandidateCoreRoot="$NEOOS_NATIVE_CORE_SOURCE" -p:WarningsNotAsErrors=NU1903 --nologo
dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release -p:CandidateCoreRoot="$NEOOS_NATIVE_CORE_SOURCE" -p:WarningsNotAsErrors=NU1903 --no-build --nologo
```

Direct MSBuild overrides `-p:CandidateCoreRoot=...` take precedence over `NEOOS_NATIVE_CORE_SOURCE`. Passing local suites does not imply public hardfork activation, Coq-to-NeoVM refinement completeness, or external Neo N3 maintainer acceptance; see [`profile.json`](profile.json) for the full open-gate ledger.
