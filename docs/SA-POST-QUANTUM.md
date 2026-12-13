# Post-quantum signing in SmartAccount

[中文](SA-POST-QUANTUM.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

## Algorithms and user choice

SmartAccount allocates cross-family scheme IDs `01`–`07` within an extensible `0x01..0xFF` (`1..255`) O(1) `CryptoLib` descriptor-table architecture supporting declarative `Retiring` hardforks and an extensible `schemeStatuses` list inside `getProtocolInfo()` so future post-quantum algorithms plug in without protocol rewrites:
- **Active at `HF_PostQuantum`:** `01` (`secp256r1`, ECDSA, 33 B pk / 64 B sig / 32,768 CPU), `02` (`secp256k1`, ECDSA, 33 B / 64 B / 32,768 CPU), and `04` (`ML-DSA-65-pure` FIPS 204, Lattice, 1,952 B / 3,309 B / 262,144 CPU).
- **Reserved (`status = 0`):** `03` (`UOV-Is-pkc`, MQ, 66,576 B / 96 B / 524,288 CPU), `05` (`FN-DSA-512-reserved`), `06` (`Falcon-padded-512`, Lattice, 897 B / 666 B / 524,288 CPU), and `07` (`SLH-DSA-SHA2-128s-pure` FIPS 205, Hash-only security relying solely on SHA-256, 32 B / 7,856 B / 524,288 CPU).

ID `05` is permanently reserved. IDs `03`, `06` and `07` cannot authorize registrations or transactions at launch. Their activation requires a coordinated hardfork after the four-part review in [SA-NATIVE-OPEN-BOUNDARIES.json](SA-NATIVE-OPEN-BOUNDARIES.json). Wallets must never silently downgrade when a PQ algorithm is unavailable.

## Post-quantum signatures on Neo N3

This upgrade modernizes digital signatures and authorization without encrypting transaction payloads:
- **SmartAccount Proxy** 60-byte `proxyScript(accountId)` calling `SmartAccount.verify(accountId, proof)`, supporting both `0x01` single-key and `0x04` direct threshold genesis (zero initial delay), atomic `rotateCustody` (address invariant), heterogeneous ECDSA+PQ M-of-N threshold authorization (compact bitmask `0x02`, up to **10-of-10 ML-DSA-65** at `33,096 B` / `0.806 GAS` and a capacity estimate for the reserved **8-of-10 SLH-DSA-SHA2-128s** at `62,854 B` / `1.278 GAS`, `hybridCoAuth` 5-level PQ taxonomy), scoped delegation / `PolicyGuard` (`0x03`), and read-only ERC-1271 `verifyMessage` (`DsaMsg`).

## Activation heights and consensus boundaries

At a given height, first determine whether a scheme has been introduced. Earlier lookups return Null and lists omit the ID. A visible scheme moves from reserved (0) to active (1), retiring (2) and retired (0). A retiring scheme can still verify existing roles. An existing member can stay, but a registered nonmember cannot join. Retirement retains the identifier for historical queries. Evaluate the primary quorum, recovery, delegations, pending changes and validator signatures separately.

`HF_PostQuantum` enables the scheme registry. When `SmartAccountEnabled` is true, `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`. The explicit height must be at least the fork height. Omit it when the service is disabled. Before activation only the original transaction rules apply. At H_SA and later, eligible SmartAccount transactions may use the extended invocation limit. Use the next block height for mempool checks and the block's own height for replay.

When first deployed in block H_SA, the service is missing from its parent state. An eligible witness can already use the higher limit in H_SA, but the first opening normally verifies in H_SA + 1. For genesis deployment check the actual parent state.

## Fee and size measurements

ML-DSA-65 uses a 5,330 B opening witness and a 3,377 B later single-key witness. The 1,953 B saving is exactly the public key plus its scheme ID. Both totals include the script length prefixes. Price storage, execution and transaction bytes separately.

Registry insertion (`registerKey`) bills on the true 37-byte database key (`4 B contractId + 1 B prefix + 32 B keyHash`): `(37 + 1 + len(pk)) * StoragePrice`. At `100,000 datoshi/B`: `01/02` = **0.071 GAS**, `04` ML-DSA-65 = **1.990 GAS**, `07` SLH-DSA-SHA2-128s = **0.070 GAS**, `03` UOV = **66.614 GAS**, and `06` Falcon = **0.935 GAS**. SmartAccount imposes `0` outer operation decode surcharge.

## Keystore and mnemonic backup

[Key derivation](../protocol/neps/nep-pq-key-derivation.md) and [encrypted storage](../protocol/neps/nep-pq-keystore.md) serve separate purposes. The wallet derives a 32 B seed from a BIP39 root with SHAKE256 and the scheme, account and key indices. The backup must match the scheme.

| Scheme | Material needed for recovery |
| --- | --- |
| `04` | The 32 B ML-DSA-65 seed. |
| `03` | A 32 B seed or a reference to cached expanded key material. |
| `06` | An expanded secret key in `sk` mode or a `ref` to that encrypted record. A seed alone is insufficient. |
| `07` | A 32 B seed or an expanded secret in `sk` mode of 48 or 64 B. |

Only `04` is active at launch among these four. Identifier `05` is permanently reserved. Future schemes must specify their own recovery formats. The keystore uses Argon2id and AES-256-GCM. Keep PQ seeds out of NEP-2. See the [hardware signer draft](../protocol/neps/nep-pq-hardware-signer.md) for device capabilities and firmware signatures.

## Verification coverage

The implementation uses Bouncy Castle `MLDsaSigner` and `SlhDsaSigner`. ML-DSA-65 is Active at launch. SLH-DSA-SHA2-128s remains Reserved. A provider implementation alone never activates a scheme.
