# SmartAccount user guide

[中文](GUIDE.zh-CN.md) · [Documentation index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

## How It Works & Usage Guide

### One address from the first payment through rotation

On a network with SmartAccount and ML-DSA-65 enabled, a new account can use post-quantum signatures from the first payment. The wallet uses the same 60 B verification script from the first receiving QR code onward. The address stays the same through rotation, threshold changes, sessions and recovery.

| Stage | What the wallet shows | What the wallet does |
|---|---|---|
| First payment | Recipient, amount, registration cost and total fees | Use the tagged opening key. The same transaction can make the first payment. |
| User approves rotation | Original address, new scheme, protection level and result | Verify both authorizations and the new epoch. Keep the receiving QR code. |
| Next payment | Same sending account | Look up the current key by the original ID and sign with the replacement key. |

The wallet selects the step from the saved identity and trusted chain state. Users need no opening parameters. If the result is pending, state is unavailable or the signer does not match, reconcile before retrying.

[See the payment and rotation sequence](SA-WALLET-EXPERIENCE.md#three-transactions-from-one-address)

### Recognizing existing addresses

Both accounts can pay directly. Sponsorship is optional. The lengths below refer to verification scripts.

| Account | Verification script | After rotation |
|---|---|---|
| Traditional account (single key) | 40 B, embeds a P-256 public key | New address |
| SmartAccount | 60 B, binds an account ID. After registration the node reads current authority on chain. | Same address |

Traditional accounts retain their original addresses. Moving their assets into SmartAccount requires an explicit transfer. Replacing a registered key never requires moving assets.

### Why the address stays the same

Neo N3 SmartAccount is a **Witness-First** native protocol designed directly around Neo N3 consensus primitives. An account separates its invariant receiving address (`proxyAddress(accountId) = ScriptHash(proxyScript(accountId))`) from its current signing key (`keyHash = SHA256(U8(schemeId) ‖ publicKey)`). The custody key can rotate via `rotateCustody` or upgrade into a built-in M-of-N key threshold via `proposeThreshold` / `applyThreshold` without changing the receiving address or moving assets.

For a single-key account the first transaction registers the scheme and public key through `bootstrapAccount`. Later payments push only `0x00 || rawSig`. SmartAccount resolves current authority against `0x60`.

### Algorithm choice and fee sponsorship

At `HF_Iara` the registry activates `01` and `02` (ECDSA), `03` (UOV-Is-pkc), `04` (ML-DSA-65), `08` (SQIsign-I p324_3) and `09` (Falcon-padded-1024). IDs `05`, `06` and `07` remain reserved. Recommend Falcon-padded-1024 for new accounts when supported. Verify the network status, signer and backup before opening. Keep ML-DSA-65 available. Never silently downgrade when a signer lacks the selected algorithm. The [Iara guide](engineering/IARA.md) compares UOV registration costs and SQIsign verification time. Signers[0] pays GAS without acquiring control of the user’s assets.

**Who pays if the transfer fails?** In v1 the first signer needs enough GAS for the system fee and network fee. When someone else pays, your new address can start with zero GAS. The payer signs each transaction. If an included transfer faults, the payer still pays. Check the receipt and account state before retrying.

**Can I use my current address?** Yes. On a network that separately activates the [Paymaster draft](engineering/PAYMASTER-SCOPES.md), a sponsor can approve a plan once for a particular application version, method and parameters. You sign the action yourself. A campaign can be open to all addresses or restricted to a list. The limit counts successful calls by signing address. No new account or GAS advance is needed for an eligible call.

The application must return Boolean `true` without forwarding the call or loading another script. Opening and migration have their own plans. A failed action or a failed required transfer cannot be included under the plan. The sponsor pays nothing and the budget and quota stay unchanged. A wallet must ask before switching to self-payment. The extension is inactive in v1.

## Smart Account Workflow Lifecycle

For a personal account, choose a signing scheme and keep the original address backup. Fund the address with enough GAS or select a funded fee payer. The first payment can register the key. Wait for confirmation before sending another payment. You can add a quorum later and keep using the same receiving address.

1. Verify network identity, manifest (`abiVersion = 1`, `profileParameterDigest = 7c9cab47...`), `getProtocolInfo()`, and scheme availability at target height. Stop if identity or scheme status disagrees.
2. For a new SmartAccount, derive `accountId = keyHash[0:20]` (single-key `0x01`) or `thresholdGenesisAccountId(M, sortedMembers)` (`0x04` direct threshold genesis for DAOs/organizations with zero initial delay), construct the 70-byte `bootstrapPrefixScript(accountId)` (optionally followed by arbitrary Neo N3 contract calls in the same transaction), and attach the `0x01` or `0x04` bootstrap `proofBlob` signed over `DsaTx(0, 0, tx.Hash)`. Neo checks `SmartAccount.verify` in `TriggerType.Verification`, and `bootstrapAccount` independently re-verifies the `0x01`/`0x04` witness in `Application` before persisting state.
3. For an existing account, query `getAccount(accountId)` in a single RPC call to read custody scheme/keyHash, mode (`0` Single-Key or `1` M-of-N Threshold), `epoch`, `rosterGen`, active roster members, any pending threshold transition (`readyHeight` / `endHeight`), and `sessionEpoch` (plus `getRecovery(accountId)` for guardian roster and pending recovery state). Authorize transactions via `DsaTx` (`0x00`, `0x02` bitmask, or `0x03` three-mode scoped delegation `proofBlob` with `DirectContract` / `CalledByGuard` / `BoundCall` and the `maxFeePerTx` cap); native `Transaction.Nonce` + `ValidUntilBlock` prevent replay with zero on-chain nonce storage.
4. For administrative transitions (`rotateCustody`, `proposeThreshold`, `cancelThreshold`, `grantSessionKey`, `revokeSessionKey`, `revokeAllSessions`, `setGuardians`, `cancelRecovery`), use the recommended Witness-First `authProof = []` default path on self-paid entry calls or sign `DsaAdmin` under unified Mode 0/Mode 1 authority (`0x00` in Mode 0, `0x02` M-of-N bitmask in Mode 1). Threshold changes and guardian-initiated recovery (`initiateRecovery` over `DsaGuardian`) enforce 4 separated Policy-calibrated block-height delays/windows (`40,320` blocks at 15 s baseline -> `201,600` blocks on 3 s MainNet; `applyThreshold` / `finalizeRecovery` are permissionless once `readyHeight <= h <= endHeight`).

### Opening and signing

New accounts use a 60 B `proxyScript(accountId)`. The first `0x01` witness supplies a scheme ID, public key and signature. Verification is read-only. During Application the `bootstrapAccount` prefix registers the key and account. Confirm both execution and payment before reusing the account. Later single-key payments push `0x00 || rawSig`. The node resolves the scheme and key from current state. For ML-DSA-65 the invocation falls from 5,266 B to 3,313 B.
- **SmartAccount Proxy (`SmartAccount.verify`):** Users who want address-invariant key rotation (`rotateCustody`), direct `0x04` threshold genesis or built-in M-of-N threshold authorization (up to **10-of-10 ML-DSA-65** at `33,096 B` / `0.806 GAS` or **8-of-10 SLH-DSA-SHA2-128s** at `62,854 B` / `1.278 GAS`), scoped delegation (`0x59`/`0x03`, `PolicyGuard`), `verifyMessage` (`DsaMsg`), and arbitrary native N3 `WitnessScope` scripting use SmartAccount.

### When to share a receiving address

For `neo-sa-origin/v1`, review the costs of registering both keys. Wait for confirmation and check the address, current key and `epoch = 2` immediately after opening and rotation before sharing the address. If execution fails or the state is unclear, wait and refresh live records. Restore existing accounts against their latest generation, which may be higher than 2.

## Native account workspace

The bilingual read-only inspector (`/native`) supports trusted HTTPS RPC endpoints allowed by the deployment CSP. Loopback HTTP/HTTPS is available when served from loopback. Paste the original SmartAccount ID from your backup to compare the address and 60 B script locally. Use the ID in display order, never a script hash or a key hash. This preview cannot confirm ownership or registration. To look up an N3 address directly or inspect current permissions and balances, verify the node and run a lookup.

- **Receiving address and balances.** After `getProtocolInfo()` verification, the inspector derives the 60-byte `proxyScript(accountId)` and checks `getAccountAddress(accountId)`. Technical details include the `0x`-prefixed proxy script hash and `sessionEpoch`. Never fund an unregistered address from the inspector alone.
- **Signing rules.** The inspector resolves custody, roster and guardian schemes using `getKey`. The PQ Quorum Completeness badge checks the current signing policy and configured recovery quorum. A threshold requires post-quantum participation when `N_classic < M`. The fallback key has no extra vote.
- **Pending changes.** One invocation reads `getAccount(accountId)`, `getRecovery(accountId)`, NEO/GAS balances and `LedgerContract.currentIndex()`. The badge checks the next block against the stored window. For blocks 100 through 120, a tip of 99 means the next block is in the window. At 120 no eligible future block remains. Stale requests take precedence. Refresh before acting. Timing alone does not guarantee execution.

## Backing up and restoring wallet keys

Per [nep-pq-keystore.md](../protocol/neps/nep-pq-keystore.md) and [nep-smartaccount-client-interop.md](../protocol/neps/nep-smartaccount-client-interop.md), cryptographic seed backup protects keys while custody rotation, threshold policies, and guardians protect account control — orthogonal layers that do not substitute for each other.

### SmartAccount path: in-place rotation, built-in threshold, and recovery

keeps `receivingAddress` invariant across `rotateCustody` and threshold transitions. Because on-chain `0x60` storage does not index `keyHash -> accountId`, wallets MUST back up `(accountId, receivingAddress)` after every `bootstrapAccount` and `rotateCustody`, support manual known-address recovery verified via `getAccount`, enforce live `getAccount` lookups for off-chain dApp logins bound to `(networkMagic, accountId, epoch, rosterGen)`, and display "Post-Quantum Protected" only when Mode 0 has Active PQ custody or Mode 1 has `N_classic < M` (and configured guardians also satisfy `N_classic,guardian < M_guardian`). For accounts without independent recovery, wallets MUST collect explicit user confirmation separately from backup and fee prompts without pre-selection.
