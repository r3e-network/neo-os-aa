# Post-quantum signing in SmartAccount

[中文](SA-POST-QUANTUM.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

## Algorithms and user choice

At `HF_Iara` the registry activates `01` and `02` (ECDSA), `03` (UOV-Is-pkc), `04` (ML-DSA-65), `08` (SQIsign-I p324_3) and `09` (Falcon-padded-1024). IDs `05`, `06` and `07` remain reserved.
Recommend Falcon-padded-1024 for new accounts when supported. Verify the network status, signer and backup before opening. Keep ML-DSA-65 available. Never silently change the algorithm. The [Iara guide](engineering/IARA.md) compares UOV registration costs and SQIsign verification time.


ID `05` is permanently reserved. IDs `06` and `07` cannot authorize registrations or transactions at launch. Their activation requires a coordinated hardfork after the four-part review in [SA-NATIVE-OPEN-BOUNDARIES.json](SA-NATIVE-OPEN-BOUNDARIES.json). Wallets must never silently downgrade when a PQ algorithm is unavailable.

## Post-quantum signatures on Neo N3

This upgrade modernizes digital signatures and authorization without encrypting transaction payloads:
- **SmartAccount Proxy** 60-byte `proxyScript(accountId)` calling `SmartAccount.verify(accountId, proof)`, supporting both `0x01` single-key and `0x04` direct threshold genesis (zero initial delay), atomic `rotateCustody` (address invariant), heterogeneous ECDSA+PQ M-of-N threshold authorization (compact bitmask `0x02`, up to **10-of-10 ML-DSA-65** at `33,096 B` / `0.806 GAS` and a capacity estimate for the reserved **8-of-10 SLH-DSA-SHA2-128s** at `62,854 B` / `1.278 GAS`, `hybridCoAuth` 5-level PQ taxonomy), scoped delegation / `PolicyGuard` (`0x03`), and read-only ERC-1271 `verifyMessage` (`DsaMsg`).

## Activation heights and consensus boundaries

At a given height, first determine whether a scheme has been introduced. Earlier lookups return Null and lists omit the ID. A visible scheme moves from reserved (0) to active (1), retiring (2) and retired (0). A retiring scheme can still verify existing roles. An existing member can stay, but a registered nonmember cannot join. Retirement retains the identifier for historical queries. Evaluate the primary quorum, recovery, delegations, pending changes and validator signatures separately.

Configure one height H in `Hardforks.HF_Iara` for the signature registry, SmartAccount and Paymaster. Omission keeps the historical rules. An explicit zero deploys at genesis. Mempool admission uses the next candidate height and replay uses the block height. Account witnesses require deployment in the committed parent. First deployment at H normally permits opening from H + 1.

An authorized sponsor may install a plan from H + 1 and use that plan from H + 2.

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
| `08` | The trusted 270 B secret key or its secure reference. A 32 B seed cannot recover it. |
| `09` | A 32 B seed expanded under `neo-pq-falcon1024/v1`. |

Identifier `05` is permanently reserved. Future schemes must specify their own recovery formats. The keystore uses Argon2id and AES-256-GCM. Keep PQ seeds out of NEP-2. See the [hardware signer draft](../protocol/neps/nep-pq-hardware-signer.md) for device capabilities and firmware signatures.

## Verification coverage

UOV uses the separate Rust library. SQIsign-I uses a pinned reference implementation. Falcon and ML-DSA use Bouncy Castle. Native startup checks known answers or round trips and rejects modified signatures.
