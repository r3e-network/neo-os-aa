# SmartAccount security boundaries

[中文](SECURITY.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

## Authorization and fees

Verify network magic, genesis hash, `profileDigest`, and active height via `getProtocolInfo()` before signing. All signatures bind `networkMagic`; fee payers (`Signers[0]` in Neo N3 `Transaction`) cannot authorize spending from `proxyAddress(accountId)`. In `SmartAccount.verify`, pre-verification anti-DoS bounds (`Helper.cs`) enforce witness sizing (`<= 67,072 B`) and budget checks (`NetworkFee - byte/attr fees >= ceil(cpu * execFactor / 10000)`, capped by `3,000,000,000` datoshi (30 GAS) `MaxVerificationGas`) BEFORE invoking FIPS 204 ML-DSA-65 or FIPS 205 SLH-DSA-SHA2-128s verifiers. `bootstrapAccount` independently re-verifies the `0x01` or `0x04` witness in `Application` before any write. Normal denial, `FAULT`, and application Boolean `false` remain distinct.

## Origin keys and loss of trust in a scheme

For `neo-sa-origin/v1` distinguish locating an identity, authorizing the opening transaction and exercising live authority. Wait for successful execution and verify the proxy, daily key and `epoch = 2` before displaying a funding address. If the origin becomes untrusted before confirmation, suspend use of that identity and check live state. For an unused identity start again with trusted credentials.

| Scenario | Consequence and response |
|---|---|
| Only the origin child key is disclosed after rotation | An existing account cannot be opened again. Check custody, threshold, guardian and live session roles. An origin with no remaining role can locate the identity but has no authority over it. |
| The mnemonic or root seed is disclosed | Include other credentials derived from that root in the response. Move to a trusted independent root or device and check every role and backup. |
| ML-DSA-65 as a whole loses trust | Suspend new openings and grants relying on it. Inventory current custody, quorums, guardians and sessions. A different key using the same scheme retains that dependency. A purely historical origin and a current sole signer have different exposure. |

`Retiring` supports planned migration and still accepts eligible existing signatures. It cannot provide an emergency freeze. If existing authority can no longer distinguish legitimate signatures, neither a late rotation nor recovery is guaranteed. Full deactivation, historical replay and treatment of affected accounts require coordinated network decisions. Schemes `05`, `06` and `07` are reserved at baseline and are not live post-quantum substitutes.

## Threshold delay and current authority

In SmartAccount, there is zero module-callback attack surface in Layer 1. Custody rotation (`rotateCustody`) advances `epoch += 1` atomically with zero dual-active window. During `TriggerType.Application`, `Runtime.CheckWitness` enforces live O(1) snapshot liveness for `0x03` session keys, immediately revoking spending authority if the session was revoked or invalidated earlier in the same transaction or block. Built-in M-of-N threshold changes (`proposeThreshold` -> `applyThreshold`) and native social recovery (`initiateRecovery` -> `finalizeRecovery`) use `readyHeight = h + delay` and `endHeight = readyHeight + window`. Policy scales each of the four parameters independently, from a floor of 40,320 blocks at 15 s to 201,600 blocks at 3 s. Direct threshold genesis (`0x04`) starts without a proposal. Pending threshold proposals can be cancelled by active unified mode authority (`cancelThreshold`, `0x00` in Mode 0 or `0x02` quorum in Mode 1, incrementing `rosterGen += 1`), and pending recoveries can be cancelled by active custody/quorum (`cancelRecovery`, incrementing `guardianGen += 1`).

## Bound call sessions (`scopeMode = 3`)

A bound session narrows the delegation to one exact call: a fixed argument, one method with a capped amount, or a capped `transfer` to one listed recipient. The owner signs the constraint with the session and the native layer stores it, so authorization is checked by comparing the transaction script and never depends on an external contract. The constraint binds the contract hash rather than a deployment revision, so a contract update does not invalidate the session; a wallet SHOULD pair a bound session with a short `validUntilBlock` and show the method and terms before signing.

Three independent lanes check that the template admits exactly one encoding per call: a randomized native suite compared against a forward model, a 283-case differential corpus that the JavaScript builder, the native matcher and an independent recognizer must agree on, and a research Coq model with 42 closed proofs and 12 rejected mutations. None of them establishes C#/NeoVM refinement. See the [formal verification report](SA-FORMAL-VERIFICATION.zh-CN.md#boundcall-调用脚本scopemode--3).

## Dependencies in the browser and SDK

The release gate requires 0 high/critical production vulnerabilities in both the frontend and JavaScript SDK. The frontend retains the Web3Auth/Torus dependency chain; its audit guard permits only the reviewed advisories `GHSA-848j-6mx2-7j84` and `GHSA-gcqx-w48m-w2h4`, each at most low severity. The SDK runs a separate production-only audit. These are gate requirements, not a claim that an online advisory audit was run today; see [check_frontend_audit_allowlist.mjs](../scripts/check_frontend_audit_allowlist.mjs).

## Local encryption threat surface

Per [nep-pq-keystore.md](../protocol/neps/nep-pq-keystore.md) and [nep-smartaccount-client-interop.md](../protocol/neps/nep-smartaccount-client-interop.md):
- **Keystore & KDF:** `neo-pq-keystore` uses Argon2id (`desktop m=2 GiB,t=1,p=4`, `mobile m=64 MiB,t=3,p=4`, `min m=19 MiB,t=2,p=1`) + AES-256-GCM; PQ seeds MUST NOT be stored inside NEP-2 payloads and MUST NOT be derived directly from passwords. Nodes maintain zero PQ key storage.
- SmartAccount wallets MUST back up `(accountId, receivingAddress)` on `bootstrapAccount` and `rotateCustody` (verified via `getAccount`), MUST query live `getAccount` bound to `(networkMagic, accountId, epoch, rosterGen)` for off-chain login, and MUST warn whenever a classic or guardian quorum bypass exists (`N_classic >= M`, `N_classic,guardian >= M_guardian`, or classical `custody`). Transaction system fee caps the transaction, not each callback, and `SystemFee` + `NetworkFee` caps total per-transaction session spending via `session.MaxFeePerTx`.

## Acceptance boundaries

See [SA-NATIVE-OPEN-BOUNDARIES.json](SA-NATIVE-OPEN-BOUNDARIES.json) and [Verification and gates](engineering/VERIFICATION-AND-GATES.md). Local conformance does not establish public hardfork activation, external maintainer acceptance, or hardware-wallet integration.
