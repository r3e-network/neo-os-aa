# Post-quantum roadmap for SmartAccount

[中文](SA-PQ-ROADMAP.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

## Goals and scope

A traditional account embeds a P-256 key in its 40 B single-signature script. A post-quantum account uses the 60 B SmartAccount script from its first payment. Its original account ID and receiving address stay fixed through key and algorithm changes.
1. **SmartAccount**. Configure one height H in `Hardforks.HF_Iara` for the signature registry, SmartAccount and Paymaster. Omission keeps the historical rules. An explicit zero deploys at genesis. Mempool admission uses the next candidate height and replay uses the block height. Account witnesses require deployment in the committed parent. First deployment at H normally permits opening from H + 1. Enables `bootstrapAccount`, address-preserving `rotateCustody`, shared `0x60` key registry, and built-in M-of-N key threshold (`proposeThreshold` / `applyThreshold` / `cancelThreshold`, Policy-scaled delay of 40,320 blocks at 15 s or 201,600 at 3 s).

## Signature and spending checks

| Account service | Verification checks | Application authority |
|---|---|---|
| `SmartAccount.verify` | Enforces `EntryScriptHash == proxyAddress`, parses `0x00`/`0x01`/`0x02`/`0x03`/`0x04` `proofBlob` (three-mode `DirectContract`/`CalledByGuard`/`BoundCall` + `maxFeePerTx`), charges scheme CPU units BEFORE verify, verifies `DsaTx` (101 B); `getTxSessionKey` introspects authenticated sessions; `verifyMessage` checks `DsaMsg` (134 B) | `bootstrapAccount` re-verifies `0x01` or `0x04`; admin methods (`rotateCustody`/`proposeThreshold`/`cancelThreshold`/`grantSessionKey`/`revokeSessionKey`/`revokeAllSessions`/`setGuardians`/`cancelRecovery`) enforce unified Mode 0/1 authority over `DsaAdmin` (105 B); `initiateRecovery` verifies guardians over `DsaGuardian` (108 B) Proof `0x05` only authorizes fee settlement. |

## Rollout phases and cross-family diversity

- At `HF_Iara` the registry activates `01` and `02` (ECDSA), `03` (UOV-Is-pkc), `04` (ML-DSA-65), `08` (SQIsign-I p324_3) and `09` (Falcon-padded-1024). IDs `05`, `06` and `07` remain reserved.
- **Cross-family Hash Reserve (`07` SLH-DSA-SHA2-128s):** NIST FIPS 205 stateless hash-based signature (32 B pk, 7,856 B sig) implemented in `CryptoLib.PostQuantum.cs` and reserved at launch to eliminate single-family lattice concentration once hardfork-activated; supports up to 8-of-10 (`62,854 B` / `1.278 GAS`).
- **SDK & Wallet Safety Contract:** Use `discoverAccount`, `rotateDigest`, `proposeThresholdDigest`, `cancelThresholdDigest`, `grantSessionDigest`, `revokeSessionDigest`, `messageDigest`, `createPostRotationBackupRecord`, `buildOffchainLoginChallenge`, and `checkPqQuorumCompleteness` in `@r3e-network/neo-smart-account/native`.

## Undecided items & current status

All eight open gates in [SA-NATIVE-OPEN-BOUNDARIES.json](SA-NATIVE-OPEN-BOUNDARIES.json) (maintainer acceptance, public hardfork scheduling, live RPC readback, C#/NeoVM compiler refinement, worst-case P2P mempool stress proofs, 3 multi-validator operational drills, hardware-signer integration, and Reserved scheme activation review) remain OPEN. See [Verification and gates](engineering/VERIFICATION-AND-GATES.md).
