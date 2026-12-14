# SmartAccount architecture

[中文](ARCHITECTURE.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

## Native system architecture

### One account, one verification script

New accounts use `proxyScript(accountId)`. The first `0x01` witness supplies a scheme ID, public key and signature. Verification is read-only. During Application the `bootstrapAccount` prefix registers the key and account. Confirm both execution and payment before reusing the account. Later single-key payments push `0x00 || rawSig`. The node resolves the scheme and key from current state. For ML-DSA-65 the invocation falls from 5,266 B to 3,313 B.

### How different signers share a transaction

A traditional account embeds a P-256 key in its 40 B single-signature script. A post-quantum account uses the 60 B SmartAccount script from its first payment. Its original account ID and receiving address stay fixed through key and algorithm changes.

For each `Signers[i]`, the node matches its witness to the signer. Traditional and SmartAccount witnesses can appear in the same transaction.

```mermaid
flowchart TD
  Tx["Signers[i] · Witnesses[i]<br/>Verification"] --> Legacy["Traditional · 40 B<br/>CheckSig"]
  Tx --> B["SmartAccount · 60 B<br/>SmartAccount.verify<br/>DsaTx<br/>0x01 · 0x04<br/>0x00 · 0x02 · 0x03"]
  B --> Shared["CryptoLib.VerifySchemeSignature"]
  Legacy --> Pass["All signers pass"]
  Shared --> Pass
  Pass --> App["Application · tx.Script"]
  App --> Open["bootstrapAccount<br/>Register and pay"]
  App --> Call["Transfer or call"]
  App --> Scoped["Session"]
  Scoped --> Direct["DirectContract"]
  Scoped --> Guard["CalledByGuard<br/>AgentPolicyGuard"]
  Direct --> Target["Target contract"]
  Guard --> Target
```

**Reading the diagram.** Each signer follows its own path. For example, a traditional sponsor can pay fees for a SmartAccount transfer. The lower branches illustrate operations a script can combine. SmartAccount proof tags identify single-key or threshold opening (`0x01` / `0x04`), registered single-key or threshold authorization (`0x00` / `0x02`), or a scoped session (`0x03`). Opening rechecks the proof before writing state. Witness scopes still apply during execution. A guard can use `getTxSessionKey` to check the session, quotas and allowlist.

### Who authorizes the fee?

The diagram above describes v1. A sponsor using `buildSponsoredSigners` signs each transaction. An included v1 transaction still incurs fees if execution faults.

The [Paymaster draft](engineering/PAYMASTER-SCOPES.md) requires separate activation. If `HF_Paymaster` first installs the extension at height `H`, transactions can manage plans from `H + 1` once the parent manifest includes the extension. A new plan must itself be committed before use. An absent fork or an earlier height keeps the v1 rules.

The extension gives `Signers[0]` a fee-only witness (`0x05`, scope `None`). Each sponsor can have one current plan. For an application, the user in slot 1 signs the plan ID and exact call as part of the transaction. The validator checks the signer, deployment ID, update counter, method, fixed arguments, limits and expiry. A listed address cannot use the plan to run other code.

Validators also execute the ordered candidate on an isolated snapshot. The approved method must return Boolean `true`. Calls to other contracts, callbacks and dynamic script loading invalidate the trial. Internal functions in the deployed script are allowed. A separate opening plan can omit, permit or require migration. A failed required action invalidates the candidate and discards trial fees and usage. The proposer must recheck the revised block against the parent.

### Protocol parameters

SmartAccount is a **Neo N3-native Witness-First** consensus upgrade implemented under `contracts/native/`: protocol/ABI version **1** (23 methods / 13 events), record schema **1**, signing domains **4** (`DsaTx`, `DsaAdmin`, `DsaGuardian`, `DsaMsg`), built-in M-of-N key threshold (`40,320`-block 15 s floor dynamically Policy-scaled to `201,600` blocks on `3 s` MainNet), dual-mode AI-agent session keys (`0x59`/`0x03` with `DirectContract`/`CalledByGuard`, `maxFeePerTx`, Layer-2 `getTxSessionKey`, `revokeAllSessions`), native non-reentrant social recovery (`0x5A`/`0x5B` with the same Policy-calibrated block delay and cleared-guardian `guardianGen` visibility in `getRecovery`), ERC-1271 `verifyMessage`, deterministic binary storage codecs, and zero EVM-style `UserOperation` or module-slot baggage. `SmartAccount` (`0x398dc3f0227d7efac5533ed5ce9937390c158084`) is the sole writable owner of the public-key registry (`0x60`) and account state.

- **SmartAccount Native Singleton** Single-key genesis uses `accountId = keyHash[0:20]`. Direct threshold genesis (`0x04`) uses `SHA256(0x02 || U8(M) || U8(N) || sortedKeyHashes)[0:20]`. This permanent ID is mapped deterministically to a 60-byte `proxyScript` calling `SmartAccount.verify(accountId, proof)` (`CallingScriptHash == EntryScriptHash == proxyAddress`). Accepts `0x00` (single custody key), `0x01` (atomic bootstrap + `Application` re-verification + unoccupied `ContractManagement` address check), `0x02` (compact bitmask M-of-N threshold proof over `DsaTx`), and `0x03` (dual-mode AI-agent session key bound to `validUntilBlock`, `maxFeePerTx`, single `CustomContracts` or sound Neo N3 boolean `WitnessRules` sub-scoping inside max nesting depth `3` across `Deny`/`And`/`Or`/`ScriptHash`/`CalledByContract`/`CalledByEntry`/`Group` — including `CalledByGuard` `CalledByContract` guard != `core20` and != `proxyAddress`, triple generation `(epoch, rosterGen, sessionEpoch)`, 25 B revocation tombstones, and **live `Runtime.CheckWitness` O(1) snapshot liveness across all five proof tags `0x00`–`0x04`** so mid-tx or intra-block custody/threshold/session changes immediately revoke witness checks), Witness-First `authProof == []` direct entry-frame master self-authentication (strictly rejecting `0x03` session keys and `OracleResponse` transactions), atomic multi-call batching (`batchContractCallsScript`), and native `Signers[0]` fee sponsorship (`buildSponsoredSigners`).
- `HF_PostQuantum` enables the scheme registry. When `SmartAccountEnabled` is true, `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`. The explicit height must be at least the fork height. Omit it when the service is disabled. Before activation only the original transaction rules apply. At H_SA and later, eligible SmartAccount transactions may use the extended invocation limit. Use the next block height for mempool checks and the block's own height for replay.

### Four signing domains & four O(1) invalidation counters

| Signing Domain | Preimage | Bound Counters & Context | Purpose |
| --- | ---: | --- | --- |
| `DsaTx` (`NeoSA/Tx`) | `101 B` | `networkMagic`, `core20`, `accountId`, `epoch`, `rosterGen`, `raw32(tx.Hash)` | `0x00` / `0x01` (`0,0`) / `0x02` / `0x03` / `0x04` (`0,0`) transaction witnesses |
| `DsaAdmin` (`NeoSA/Admin`) | `105 B` | `epoch`, `rosterGen`, `actionTag` (`0x01..0x08`), `payloadHash32` | Custody rotation, threshold proposals, sessions (`sessionEpoch`), guardians (`guardianGen`), cancellations |
| `DsaGuardian` (`NeoSA/Guardian`) | `108 B` | `epoch`, `guardianGen`, `actionTag = 0x01`, `payloadHash32` | Guardian quorum social recovery initiation (`initiateRecovery`) |
| `DsaMsg` (`NeoSA/Msg`) | `134 B` | `epoch`, `rosterGen`, `SHA256(appDomain)`, `payloadHash32` | Read-only ERC-1271 `verifyMessage` & off-chain dApp login |

| 64-Bit Counter in `0x51` (`67 B`) | Incremented By | What It Invalidates in O(1) |
| --- | --- | --- |
| `epoch` | `bootstrapAccount` (`-> 1`), `rotateCustody`, `applyThreshold`, `finalizeRecovery` | All retired custody/threshold `DsaTx` / `DsaAdmin` / `DsaMsg` signatures, active sessions, and stale proposals/recoveries |
| `rosterGen` | Threshold genesis (initial value 1), `proposeThreshold` (when overwriting `0x58`), `applyThreshold`, `cancelThreshold`, `finalizeRecovery` | Prior-generation proposals, transaction, admin and message signatures and session keys |
| `sessionEpoch` | `revokeAllSessions` | Every active `0x59` AI-agent session key and every unsubmitted `GrantSession` (`0x04`) authorization |
| `guardianGen` | `setGuardians`, `initiateRecovery`, `cancelRecovery` | Prior `setGuardians` (`0x06`) and `DsaGuardian` recovery signatures (blocking post-cancel / post-expiry replay) |

## Account identity and daily signing

The address commits to the 60 B script. Future nodes must preserve the native target, the `verify` method, the argument order, read-only call flags and Boolean result. The signing algorithm and public key belong to the registered authority. A change of authority updates the record without rewriting any script bytes. This promise covers accounts opened with this script. Existing CheckSig addresses keep their original rules.

Traditional accounts retain their original addresses. Moving their assets into SmartAccount requires an explicit transfer. Replacing a registered key never requires moving assets.

New accounts use `proxyScript(accountId)`. The first `0x01` witness supplies a scheme ID, public key and signature. Verification is read-only. During Application the `bootstrapAccount` prefix registers the key and account. Confirm both execution and payment before reusing the account. Later single-key payments push `0x00 || rawSig`. The node resolves the scheme and key from current state. For ML-DSA-65 the invocation falls from 5,266 B to 3,313 B.

New single-key accounts can opt into `neo-sa-origin/v1`. A dedicated ML-DSA-65 child opens the account. The same transaction rotates to a distinct daily key. Confirm execution and current authority before accepting funds. A mnemonic and passphrase can locate the identity but cannot replace an independent signer. Changing keys within one algorithm does not remove dependence on that algorithm.

### Address, authority and wallet responsibilities

| Layer | Input and action | Effect of rotation |
|---|---|---|
| Identity | The original `accountId` fixes the 60 B proxy script. Its hash determines the address. | The ID, script and address stay fixed. |
| Authority | The `0x51` control record selects mode, authority and epoch. Single-key custody resolves a key hash through `0x60`. | The active reference and epoch change. Previous registration confers no authority. |
| Wallet | Read live state by network and original ID, then select a signer. | Keep the same account selected and match the signer to current authority. |

[See the single-key verification diagram](SA-WALLET-EXPERIENCE.md#address-derivation-and-verification).

## Authorization policy

Key algorithm selection across the extensible `0x01..0xFF` (`1..255`) cryptographic agility space (`01`–`07` in the baseline profile), single-key vs built-in M-of-N threshold mode, and Neo N3 `Signers[0]` fee payment are strictly decoupled:
- **Custody rotation (`rotateCustody`):** Atomic swap (`oldAuth` + `newSig` over `DsaAdmin(Rotate)`) enforcing unified Mode 0/Mode 1 authority (`0x00` in Mode 0, `0x02` bitmask quorum in Mode 1), advancing `epoch += 1` (invalidating old signatures and session keys in O(1)) with zero dual-active window and zero address change.
- **Built-in M-of-N threshold (`proposeThreshold` / `applyThreshold` / `cancelThreshold`):** Supports up to `10` unique registered keys across heterogeneous ECDSA + PQ schemes with worst-case subquorum expressibility validation. Because SmartAccount uses compact bitmask `0x02` directly on the 67,072 B N3 witness ceiling without a 16 KiB `BinarySerializer` envelope, **10-of-10 ML-DSA-65** (`33,096 B`) and **8-of-10 SLH-DSA-SHA2-128s** (`62,854 B`) fit the invocation limit. SLH-DSA is reserved at launch and requires a separate activation. Changing the roster uses unified Mode 0/Mode 1 authority (defaulting to Witness-First `authProof = []` for self-paid entry-frame governance), scales `THRESHOLD_DELAY_BLOCKS = 40320` dynamically via Neo N3 Policy block interval (`201,600` blocks on `3 s` MainNet, minimum floor `40,320`), and is cancellable by active mode authority.
- **Wallet, Client & Hardware Safety:** Standardized across [nep-pq-keystore.md](../protocol/neps/nep-pq-keystore.md) (zero node-side PQ keystore, PQ seeds forbidden in NEP-2, BIP39 + flat SHAKE256), [nep-smartaccount-client-interop.md](../protocol/neps/nep-smartaccount-client-interop.md) (mandatory `(accountId, receivingAddress)` backup, live `getAccount` verification on off-chain logins, `AgentPolicyGuard` interop, PQ quorum completeness `N_classic < M` across both custody and guardians), and [nep-pq-hardware-signer.md](../protocol/neps/nep-pq-hardware-signer.md).

## Evidence and activation

See [Verification and gates](engineering/VERIFICATION-AND-GATES.md) and [SA-NATIVE-OPEN-BOUNDARIES.json](SA-NATIVE-OPEN-BOUNDARIES.json) for deterministic test and Rocq 9.0.1 formal coverage vs remaining external gates (maintainer acceptance, `HF_PostQuantum` hardfork scheduling, multi-validator drills, hardware signers).
