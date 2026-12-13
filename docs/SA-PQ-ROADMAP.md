# Post-quantum roadmap for SmartAccount

[中文](SA-PQ-ROADMAP.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

## Goals and scope

Neo N3 is upgrading signatures and authorization with two clean, non-conflicting tracks under `HF_PostQuantum`:
1. **Track B — SmartAccount (`SmartAccount` Native Singleton):** Requires `SmartAccountEnabled` and `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum` with `H_SA >= HF_PostQuantum`. Enables `bootstrapAccount`, address-preserving `rotateCustody`, shared `0x60` key registry, and built-in M-of-N key threshold (`proposeThreshold` / `applyThreshold` / `cancelThreshold`, Policy-scaled delay of 40,320 blocks at 15 s or 201,600 at 3 s).
2. **Track A — Native Unified PQ Witness (`System.Crypto.CheckSigGeneric`):** Gated by `PostQuantumWitnessHeight >= HF_PostQuantum`, letting ordinary Neo N3 accounts spend directly using 39-byte stateless scripts without opening a SmartAccount.

## Signature and spending checks

| Track | Verification checks | Application authority |
|---|---|---|
| Track A (`CheckSigGeneric`) | Reads `schemeId`, `publicKey`, `signature` from 3-item `InvocationScript`, checks `SHA256(U8(schemeId) ‖ pk) == commitment`, charges `VerificationCpuUnits(id)` BEFORE verify, verifies `Dnative` (37 B) | Normal N3 `WitnessScope` authorization |
| Track B (`SmartAccount.verify`) | Enforces `EntryScriptHash == proxyAddress`, parses `0x00`/`0x01`/`0x02`/`0x03`/`0x04` `proofBlob` (dual-mode `DirectContract`/`CalledByGuard` + `maxFeePerTx`), charges scheme CPU units BEFORE verify, verifies `DsaTx` (101 B); `getTxSessionKey` introspects authenticated sessions; `verifyMessage` checks `DsaMsg` (134 B) | `bootstrapAccount` re-verifies `0x01` or `0x04`; admin methods (`rotateCustody`/`proposeThreshold`/`cancelThreshold`/`grantSessionKey`/`revokeSessionKey`/`revokeAllSessions`/`setGuardians`/`cancelRecovery`) enforce unified Mode 0/1 authority over `DsaAdmin` (105 B); `initiateRecovery` verifies guardians over `DsaGuardian` (108 B) |

## Rollout phases and cross-family diversity

- **Launch Active (`01`, `02`, `04`):** ECDSA + NIST FIPS 204 ML-DSA-65 active in the `HF_PostQuantum` baseline. Supports up to 10-of-10 ML-DSA-65 (`33,096 B` / `0.806 GAS`) natively via compact bitmask `0x02`.
- **Cross-family Hash Reserve (`07` SLH-DSA-SHA2-128s):** NIST FIPS 205 stateless hash-based signature (32 B pk, 7,856 B sig) implemented in `CryptoLib.PostQuantum.cs` and reserved at launch to eliminate single-family lattice concentration once hardfork-activated; supports up to 8-of-10 (`62,854 B` / `1.278 GAS`).
- **SDK & Wallet Safety Contract:** Use `discoverAccount`, `rotateDigest`, `proposeThresholdDigest`, `cancelThresholdDigest`, `grantSessionDigest`, `revokeSessionDigest`, `messageDigest`, `createPostRotationBackupRecord`, `buildOffchainLoginChallenge`, and `checkPqQuorumCompleteness` in `@r3e-network/neo-smart-account/native`.

## Undecided items & current status

All eight open gates in [SA-NATIVE-OPEN-BOUNDARIES.json](SA-NATIVE-OPEN-BOUNDARIES.json) (maintainer acceptance, public hardfork scheduling, live RPC readback, C#/NeoVM compiler refinement, worst-case P2P mempool stress proofs, 3 multi-validator operational drills, hardware-signer integration, and Reserved scheme activation review) remain OPEN. See [Verification and gates](engineering/VERIFICATION-AND-GATES.md).
