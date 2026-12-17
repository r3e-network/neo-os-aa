# Native SmartAccount Implementation (Witness-First)

This directory holds the Neo N3 native C# consensus implementation of the unpublished [SmartAccount Witness-First Specification](../../protocol/NEO_SmartAccount_Protocol.md) (`Record Schema 1`, `27` ABI methods / `13` events, `profileDigest = 7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e`). [`profile.json`](profile.json) records the canonical source roots, entrypoints, open gates, and verification commands.

## Architecture Summary

The native contract singleton (`SmartAccount`) and Layer-0 scheme infrastructure run strictly inside the node (`contracts/native/`):

- Configure one height H in `Hardforks.HF_Iara` for the signature registry, SmartAccount and Paymaster. Omission keeps the historical rules. An explicit zero deploys at genesis. Mempool admission uses the next candidate height and replay uses the block height. Account witnesses require deployment in the committed parent. First deployment at H normally permits opening from H + 1. At `HF_Iara` the registry activates `01` and `02` (ECDSA), `03` (UOV-Is-pkc), `04` (ML-DSA-65), `08` (SQIsign-I p324_3) and `09` (Falcon-padded-1024). IDs `05`, `06` and `07` remain reserved.
- **Application script.** Block and transaction checks limit `tx.Script` to 65,535 bytes while the service is disabled or before `H`. Starting at `H`, a 65,536-byte application script fits if the complete serialized transaction stays within 102,400 bytes. This size rule also applies to ordinary transactions.
- **Witness scripts.** An invocation over 1,024 bytes requires an eligible 60-byte proxy transaction witness with a single minimal push, a candidate height at or above `H` and the deployed service in committed parent state. The invocation limit is 67,072 bytes. First deployment during OnPersist at `H` therefore permits these witnesses from `H + 1`. A service deployed at genesis can be used in the first eligible transaction block. Header and `ExtensiblePayload` invocations retain their 1,024-byte limit.
- **(`SmartAccount` Native Singleton, `HF_Iara`)**: Zero-prerequisite `60 B` proxy script supporting both `0x01` single-key and `0x04` direct threshold genesis (`tag = 0x04`, zero initial delay), built-in custody key rotation (`epoch` monotonic + immediate old-key invalidation), built-in `M-of-N` threshold enforcement with 4 separated `40,320`-block (`201,600` at 3 s MainNet) ready/expiry delays/windows (`proposeThreshold` / `applyThreshold` / `cancelThreshold`), three-mode scoped delegation / `PolicyGuard` (`DirectContract` / `CalledByGuard` / `BoundCall` call constraint + `maxFeePerTx` + `getTxSessionKey` + `revokeAllSessions`), and native non-reentrant social recovery (`setGuardians` / `initiateRecovery` / `cancelRecovery` / `finalizeRecovery` / `getRecovery`), delegating per-transaction replay and caller authorization natively to Neo N3 `Transaction.Nonce` and `WitnessScope`.

See the [verification matrix](../../docs/engineering/VERIFICATION-AND-GATES.md) and [open acceptance ledger](../../docs/SA-NATIVE-OPEN-BOUNDARIES.json) for what local unit/VM suites cover and which protocol/network gates remain `OPEN` (`implementationVerified: false`).

## Reproducible build

For a clean checkout of the pinned public Neo sources, first use the
[isolated Iara export](core-compat/README.md). Both workflows build this
export. Building the untouched historical core directly omits the Iara
overlay. Check [provider requirements](../../docs/engineering/IARA.md),
including the [SQIsign toolchain](../../docs/engineering/SQISIGN.md).
Record the deployment hashes separately for each build environment.

## Neo Core Checkout Location

The overlay core project ([`Neo.csproj`](Neo.csproj)) and native test project ([`tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj`](../../tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj)) compile against the sibling Neo core checkout (`../neo-native-core` by default). To point at another checkout, set **one absolute path**:

```bash
export NEOOS_NATIVE_CORE_SOURCE="$(cd ../native-core && pwd -P)"
dotnet build SmartAccount.sln -c Release -p:CandidateCoreRoot="$NEOOS_NATIVE_CORE_SOURCE" -p:WarningsNotAsErrors=NU1903 --nologo
dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release -p:CandidateCoreRoot="$NEOOS_NATIVE_CORE_SOURCE" -p:WarningsNotAsErrors=NU1903 --no-build --nologo
```

Direct MSBuild overrides `-p:CandidateCoreRoot=...` take precedence over `NEOOS_NATIVE_CORE_SOURCE`. Passing local suites does not imply public hardfork activation, Coq-to-NeoVM refinement completeness, or external Neo N3 maintainer acceptance; see [`profile.json`](profile.json) for the full open-gate ledger.
