# SmartAccount storage & Layer-2 extension boundary

[中文](SA-MODULE-PROTOCOL.zh-CN.md) · [Index](INDEX.md) · [Normative protocol §5 & §8](../protocol/NEO_SmartAccount_Protocol.md)

## Storage and data flow

SmartAccount Record Schema 1 maintains **eight logical storage prefixes** using deterministic binary codecs (fixed control/session/recovery records plus length-linear rosters, avoiding `BinarySerializer`) under the native `SmartAccount` contract ID (`core20 = 0x398dc3f0227d7efac5533ed5ce9937390c158084`; zero on-chain nonce cursor prefix and zero on-chain module/hook slots):
- `0x11 ‖ proxyAddress20` -> `accountId20` (permanent reverse lookup).
- `0x51 ‖ accountId20` -> Fixed **67 B** `AccountControlRecord` (`U8(1) ‖ U8(custodySchemeId) ‖ custodyKeyHash32 ‖ U8(mode) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ BE64(sessionEpoch) ‖ BE64(guardianGen)`).
- `0x57 ‖ accountId20` -> **`3 + 32*N` B** `ThresholdRosterRecord` (`U8(1) ‖ U8(thresholdM) ‖ U8(N) ‖ members[]`).
- `0x58 ‖ accountId20` -> **`61 + 32*N` B** `PendingThresholdRecord` (`U8(1) ‖ rid ‖ BE32(readyHeight) ‖ BE32(endHeight) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ thresholdM ‖ N ‖ U16(0) ‖ members[]`).
- `0x59 ‖ accountId20 ‖ sessionKeyHash32` -> Full **58 B** `SessionKeyRecord` (`U8(1) ‖ U8(scopeMode) ‖ BE32(validUntilBlock) ‖ allowedContract20 ‖ BE64(maxFeePerTx) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ BE64(sessionEpoch)`, followed for `scopeMode = 3` by a call constraint of at most 99 B), or **25 B** revoked tombstone (`U8(0) ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ BE64(sessionEpoch)`).
- `0x5A ‖ accountId20` -> **`3 + 32*N` B** guardian roster (`ThresholdRosterRecord` layout; `1 <= M <= N <= 10`).
- `0x5B ‖ accountId20` -> Fixed **90 B** `PendingRecoveryRecord` (`U8(1) ‖ rid ‖ U8(targetSchemeId) ‖ targetKeyHash32 ‖ BE32(readyHeight) ‖ BE32(endHeight) ‖ BE64(epoch) ‖ BE64(guardianGen)`).
- `0x60 ‖ keyHash32` -> `U8(schemeId) ‖ publicKey` (shared registry billed on true 37 B database key: `(37 + 1 + len(pk)) * StoragePrice`).

Read the current authority and pending threshold through `getAccount`. The native account service resolves the authorized scheme and public key from `0x60`.

### Is an expired session still visible?

Yes. For a grant through block 150, show the record and the usable window separately.

| State | `getSessionKey` | Can the same key be granted again? |
| --- | --- | --- |
| Block 150, unrevoked | Seven fields | No, the current slot is occupied |
| Block 151, expired | Still seven fields | No, expiry keeps the slot occupied |
| Individually revoked | `Null` | No, the tombstone occupies the slot |
| All revoked, no replacement yet | `Null` | A new generation permits a fresh grant subject to registration and scheme rules |

Use another key to replace a single delegation. Revoking all sessions also affects the other delegates. The receiving address stays the same. Check target, scope, transaction expiry and total fees before signing. With several sessions on one transaction, the lowest fee cap applies.

## Module chooser guide

In **SmartAccount Witness-First**, all reentrant EVM-era on-chain module/hook slots are replaced by composable native primitives plus Layer-2 `WitnessRules`:
- **Single-key custody (`mode = 0`):** Immediate single-signature spending (`0x00` proof over `DsaTx`) and atomic `rotateCustody`.
- **Built-in M-of-N key threshold (`mode = 1`):** Direct genesis (`0x04`) enters Mode 1 immediately. The timelock applies to subsequent roster changes. Native consensus multi-party spending (`1 <= M <= N <= 10`) across heterogeneous ECDSA + PQ keys (compact bitmask `0x02` proof over `DsaTx` and unified Mode 1 quorum administration), enforced with a Policy-calibrated height delay (`40,320`-block 15 s floor -> `201,600` blocks at 3 s MainNet `Policy` block time; `readyHeight` / `endHeight`). Supports up to **10-of-10 ML-DSA-65** (`33,096 B`) and **8-of-10 SLH-DSA-SHA2-128s** (`62,854 B`).
- **Three-Mode AI-Agent Session Keys (`0x59` / `0x03`):** Ephemeral keys locked by `validUntilBlock`, per-transaction GAS fee cap `maxFeePerTx`, triple-generation O(1) invalidation `(epoch, rosterGen, sessionEpoch)` plus one-call kill switch `revokeAllSessions`, and three scopes:
  - `scopeMode = 1` (`DirectContract`): `WitnessScope.CustomContracts == [allowedContract]` (`allowedContract != core20 && allowedContract != proxyAddress`).
  - `scopeMode = 2` (`CalledByGuard`): `WitnessScope.WitnessRules == [Allow(CalledByContract(guardHash))]`. An external Layer-2 `AgentPolicyGuard` enforces stateful daily GAS budgets, token/recipient allowlists, and slippage rules without hooks or reentrancy inside `SmartAccount`, identifying the active agent via `getTxSessionKey(accountId)` (restricted to `CallingScriptHash == allowedContract`) and authorizing asset transfers purely via 1-hop `CheckWitness(proxy)`.
  - `scopeMode = 3` (`BoundCall`): the mode 1 contract boundary plus a call constraint stored after the 58 B record (`U8(kind) ‖ U8(methodLength) ‖ method ‖ terms`, at most 99 B). Kind `0x01` fixes an optional argument of up to 64 B, kind `0x02` caps one integer argument, and kind `0x03` caps a token `transfer` to one listed recipient, with a trailing `null` data argument when the token's ABI declares one. The transaction script must be exactly that one call (arguments pushed in reverse call order, then `PACK PUSH15 PUSH method PUSH allowedContract SYSCALL Contract.Call ASSERT`, minimal pushes, `CallFlags.All`), and the method ABI is checked against the deployed contract at grant and at every use. The owner signs the constraint with the session, so a bound session is never live without it; signer scope, deadlines and `maxFeePerTx` keep applying. A randomized native suite, a 283-case differential corpus and 42 research Coq proofs check that the template admits exactly one encoding per call; see the [formal verification report](SA-FORMAL-VERIFICATION.zh-CN.md#boundcall-调用脚本scopemode--3).
- **Native Non-Reentrant Social Recovery (`0x5A` / `0x5B`):** The current mode authority configures guardians (`setGuardians`, binding `guardianGen`), guardian quorum initiates time-delayed recovery over dedicated domain `NeoSA/Guardian` + `0x01` (`initiateRecovery`, incrementing `guardianGen` + Policy-scaled delay (40,320 blocks at 15 s and 201,600 at 3 s); expired requests are cleanly replaceable with a fresh signature), custody can cancel and bump `guardianGen` (`cancelRecovery`, preventing replay across clears or cancels), and anyone can finalize after the delay (`finalizeRecovery`).

## Wallet & recovery separation

Per [nep-pq-keystore.md](../protocol/neps/nep-pq-keystore.md) and [nep-smartaccount-client-interop.md](../protocol/neps/nep-smartaccount-client-interop.md), cryptographic key backup (`neo-pq-keystore`) and on-chain authorization rules (`mode = 0`, `mode = 1`, guardians, and AI session keys / `AgentPolicyGuard`) remain orthogonal. Threshold changes and guardian recovery each use a Policy-scaled delay and window, each 40,320 blocks at 15 s or 201,600 at 3 s.
