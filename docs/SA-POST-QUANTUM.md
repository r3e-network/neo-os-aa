# Post-quantum signing in SmartAccount

[中文](SA-POST-QUANTUM.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

## Algorithms and user choice

SmartAccount allocates cross-family scheme IDs `01`–`07` within an extensible `0x01..0xFF` (`1..255`) O(1) `CryptoLib` descriptor-table architecture supporting declarative `Retiring` hardforks and an extensible `schemeStatuses` list inside `getProtocolInfo()` so future post-quantum algorithms plug in without protocol rewrites:
- **Active at `HF_PostQuantum`:** `01` (`secp256r1`, ECDSA, 33 B pk / 64 B sig / 32,768 CPU), `02` (`secp256k1`, ECDSA, 33 B / 64 B / 32,768 CPU), and `04` (`ML-DSA-65-pure` FIPS 204, Lattice, 1,952 B / 3,309 B / 262,144 CPU).
- **Reserved (`status = 0`):** `03` (`UOV-Is-pkc`, MQ, 66,576 B / 96 B / 524,288 CPU), `05` (`FN-DSA-512-reserved`), `06` (`Falcon-padded-512`, Lattice, 897 B / 666 B / 524,288 CPU), and `07` (`SLH-DSA-SHA2-128s-pure` FIPS 205, Hash-only security relying solely on SHA-256, 32 B / 7,856 B / 524,288 CPU).

ID `05` is permanently reserved. IDs `03`, `06` and `07` cannot authorize registrations or transactions at launch. Their activation requires a coordinated hardfork after the four-part review in [SA-NATIVE-OPEN-BOUNDARIES.json](SA-NATIVE-OPEN-BOUNDARIES.json). Wallets must never silently downgrade when a PQ algorithm is unavailable.

## Two-track migration for Neo N3

This upgrade modernizes digital signatures and authorization without encrypting transaction payloads:
- **Track A (Native Unified Witness):** 39-byte template `0C 20 ‖ keyHash(schemeId, pk) ‖ 41 ‖ 2D 9C 41 32` (`System.Crypto.CheckSigGeneric`) + 3-item `InvocationScript` (`PUSHn(schemeId) ‖ P(pk) ‖ P(sig)`), signing `Dnative` (37 B) statelessly with zero registry reads (`01/02`: 102 B, `04`: 5,268 B, `07`: 7,894 B).
- **Track B (SmartAccount Proxy):** 60-byte `proxyScript(accountId)` calling `SmartAccount.verify(accountId, proof)`, supporting both `0x01` single-key and `0x04` direct threshold genesis (zero initial delay), atomic `rotateCustody` (address invariant), heterogeneous ECDSA+PQ M-of-N threshold authorization (compact bitmask `0x02`, up to **10-of-10 ML-DSA-65** at `33,096 B` / `0.806 GAS` and **8-of-10 SLH-DSA-SHA2-128s** at `62,854 B` / `1.278 GAS`, `hybridCoAuth` 5-level PQ taxonomy), scoped delegation / `PolicyGuard` (`0x03`), and read-only ERC-1271 `verifyMessage` (`DsaMsg`).

## Activation heights and consensus boundaries

Three-layer decoupled activation: Layer 0 (`HF_PostQuantum`) enables the scheme registry, Track A (`PostQuantumWitnessHeight >= HF_PostQuantum`) independently activates stateless native PQ witnesses regardless of `SmartAccountEnabled`, and Track B (`SmartAccountEnabled` / `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum` with `H_SA >= HF_PostQuantum`) independently gates SmartAccount. Transaction v0 ceiling stays `102,400 B` (`MaxTransactionSize`), witness Invocation ceiling is `67,072 B`, and `MaxVerificationGas` is `1.5 GAS`. dBFT consensus validator payloads (`ExtensiblePayload`, `1,024 B`) remain on a separate track.

## Fee and size measurements

For ML-DSA-65 the native witness occupies 5,311 B. A proxy witness occupies 5,330 B at single-key opening and 3,377 B on later single-key payments. The 1,934 B difference between routine payment paths includes both length prefixes and the verification script. The 1,953 B difference within SmartAccount reflects the registered scheme and public key. The [wallet comparison](SA-WALLET-EXPERIENCE.md) separates these costs and shows what to confirm before rotating. The registration figures below for reserved algorithms are projections only.

Registry insertion (`registerKey`) bills on the true 37-byte database key (`4 B contractId + 1 B prefix + 32 B keyHash`): `(37 + 1 + len(pk)) * StoragePrice`. At `100,000 datoshi/B`: `01/02` = **0.071 GAS**, `04` ML-DSA-65 = **1.990 GAS**, `07` SLH-DSA-SHA2-128s = **0.070 GAS**, `03` UOV = **66.614 GAS**, and `06` Falcon = **0.935 GAS**. SmartAccount imposes `0` outer operation decode surcharge.

## Keystore and mnemonic backup

Per [nep-pq-keystore.md](../protocol/neps/nep-pq-keystore.md), BIP39 24-word mnemonic + `ξ(schemeId, account, index)` flat domain-separated SHAKE256 derivation backs keys cleanly across extensible `1..255` (`0x01..0xFF`) PQ schemes (`03/04/07` and future PQ schemes seed-only 32 B; `06` full expanded key). `neo-pq-keystore` uses Argon2id + AES-256-GCM; PQ seeds MUST NOT enter NEP-2. [nep-pq-hardware-signer.md](../protocol/neps/nep-pq-hardware-signer.md) also supports multi-scheme and hybrid `coSignatures` firmware manifest verification.

## Verification coverage

Bouncy Castle `MLDsaSigner` (FIPS 204) and `SlhDsaSigner` (FIPS 205) are integrated in `CryptoLib.PostQuantum.cs` (with `KeyValidator` Track A/B parity and `MemoryPool` 16-tx per-signer PQ quota) and verified inside full NeoVM C# tests (`1,576/1,576 PASS`, including decoupled Layer-0/Track-A/Track-B activation, unified `keyHash`, `0x04` threshold genesis, `0x12`/`0x80` future-PQ agility & `WitnessRules` scoped-delegation sub-scoping tests) as well as cross-verified in Node.js (`44/44 PASS`, including fail-closed `id > 7` `Unknown` classification and `Retiring` outbound migration preflight) with both `@noble/post-quantum` (`ml_dsa65` and `slh_dsa_sha2_128s`) and built-in Node 24+ `node:crypto` PQC support.
