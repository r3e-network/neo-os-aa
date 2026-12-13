# Native SmartAccount Implementation (Witness-First)

This directory holds the Neo N3 native C# consensus implementation of the unpublished [SmartAccount Witness-First Specification](../../protocol/NEO_SmartAccount_Protocol.md) (`Record Schema 1`, `23` ABI methods / `13` events, `profileDigest = 66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6`). [`profile.json`](profile.json) records the canonical source roots, entrypoints, open gates, and verification commands.

## Architecture Summary

The native contract singleton (`SmartAccount`) and Layer-0 scheme infrastructure run strictly inside the node (`contracts/native/`):

- **Layer 0 & Track A (`System.Crypto.CheckSigGeneric`)**: Decoupled Layer-0 scheme registry (`HF_PostQuantum`) plus stateless native post-quantum unified witness (`39 B` `VerificationScript` with unified 32-byte `keyHash = SHA256(U8(schemeId) || publicKey)` commitment, `Dnative` 37-byte preimage, Launch Active schemes `01` secp256r1, `02` secp256k1, `04` FIPS 204 ML-DSA-65; `03`/`05`/`06`/`07` Reserved at launch, gated independently by `PostQuantumWitnessHeight >= HF_PostQuantum`).
- **Track B (`SmartAccount` Native Singleton, `SmartAccountEnabled` / `SmartAccountActivationHeight`)**: Zero-prerequisite `60 B` proxy script supporting both `0x01` single-key and `0x04` direct threshold genesis (`tag = 0x04`, zero initial delay), built-in custody key rotation (`epoch` monotonic + immediate old-key invalidation), built-in `M-of-N` threshold enforcement with 4 separated `40,320`-block (`201,600` at 3 s MainNet) ready/expiry delays/windows (`proposeThreshold` / `applyThreshold` / `cancelThreshold`), dual-mode scoped delegation / `PolicyGuard` (`DirectContract` / `CalledByGuard` + `maxFeePerTx` + `getTxSessionKey` + `revokeAllSessions`), and native non-reentrant social recovery (`setGuardians` / `initiateRecovery` / `cancelRecovery` / `finalizeRecovery` / `getRecovery`), delegating per-transaction replay and caller authorization natively to Neo N3 `Transaction.Nonce` and `WitnessScope`.

See the [verification matrix](../../docs/engineering/VERIFICATION-AND-GATES.md) and [open acceptance ledger](../../docs/SA-NATIVE-OPEN-BOUNDARIES.json) for what local unit/VM suites cover and which protocol/network gates remain `OPEN` (`implementationVerified: false`).

## Neo Core Checkout Location

The overlay core project ([`Neo.csproj`](Neo.csproj)) and native test project ([`tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj`](../../tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj)) compile against the sibling Neo core checkout (`../neo-native-core` by default). To point at another checkout, set **one absolute path**:

```bash
export NEOOS_NATIVE_CORE_SOURCE="$(cd ../native-core && pwd -P)"
dotnet build SmartAccount.sln -c Release -p:CandidateCoreRoot="$NEOOS_NATIVE_CORE_SOURCE" -p:WarningsNotAsErrors=NU1903 --nologo
dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release -p:CandidateCoreRoot="$NEOOS_NATIVE_CORE_SOURCE" -p:WarningsNotAsErrors=NU1903 --no-build --nologo
```

Direct MSBuild overrides `-p:CandidateCoreRoot=...` take precedence over `NEOOS_NATIVE_CORE_SOURCE`. Passing local suites does not imply public hardfork activation, Coq-to-NeoVM refinement completeness, or external Neo N3 maintainer acceptance; see [`profile.json`](profile.json) for the full open-gate ledger.
