# SmartAccount wallet experience (Witness-First, non-consensus)

[中文](SA-WALLET-EXPERIENCE.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

This document records wallet UX and client interoperability safety rules; it is not part of on-chain consensus validation.

## Three transactions from one address

**The user keeps the same account selected.** In the `combined` run on a [single-validator Neo Express chain](engineering/NEO-EXPRESS-GAS-PAYMENT.json), all three transactions used `NTNydoQToxkhMH9CrUHPhsfRGtnyh9mHLh`. This address belongs to a disposable local test.

```mermaid
sequenceDiagram
    actor U as User
    participant W as Wallet
    participant C as SmartAccount
    U->>W: Approve 1 GAS + opening fee
    W->>C: Block 18, open and pay together
    C-->>W: AccountCreated + Transfer<br/>Epoch 1
    U->>W: Rotate with new key acceptance
    W->>C: Block 19, authorize rotation
    C-->>W: CustodyRotated, epoch 2
    U->>W: Pay 1 GAS from the same account
    W->>C: Block 20, sign with the new key
    C-->>W: Transfer, still epoch 2
```

| User action | Wallet action | Account effect |
|---|---|---|
| Create and back up | Save network, `accountId` and `receivingAddress`. Back up signing keys separately. | The address can be computed before registration. |
| Make the first payment | Verify activation, absence of a live account and the local identity. Use `initialPublicKey` to prepare the opening. | Register scheme and key. Open separately or pay atomically. |
| Pay again | Resolve `getAccount` and `getKey` using the original `accountId` and select a matching signer. | A registered single-key proof carries only a tag and signature. |
| Change keys or schemes | Obtain current authorization and acceptance by the new key. Verify the new epoch before updating the signer. | The previous key loses its former custody role. Funds stay at the address. |
| Require several signatures | Propose a threshold, wait and apply it. | Collect the required quorum once the change takes effect. |
| Configure recovery or delegate to an AI agent | Set guardian rules or limit the session target, expiry and per-transaction fees. | Guardians can initiate delayed recovery. A session grants only the specified powers. |

The example moves from ML-DSA-65 to classical P-256 to test interoperability. Wallets should disclose the loss of post-quantum protection. Address continuity does not guarantee continued control. An identity backup alone grants no authority.

**Both payments can use post-quantum signatures.** In the [four-validator rotation run](engineering/NEO-EXPRESS-PQ-ROTATION.json), the sender paid 1 GAS, rotated to another ML-DSA-65 key and paid 1 GAS again. The keys changed while scheme `0x04`, the sender address and its 60-byte verification script stayed the same. The recipient used the same template with a different account ID and received 2 GAS before opening. All four nodes ran on one host.

### Confirming a sponsored action

For an ordinary v1 transaction the first signer authorizes each fee payment. On a network that enables the [Paymaster extension](engineering/PAYMASTER-SCOPES.md), the user can keep the same address and sign an eligible application call. The sponsor signs the plan. A service offering to cover a fee never acquires authority to spend the user's assets.

1. Check the network fork height, the native manifest in the committed parent block and the committed plan ID. The profile digest alone does not establish support.
2. Display the signer and sponsor, contract and revision, method, fixed arguments, expiry, requested fee and remaining budget. Show the limit per signing address. A positive usage lookup means at least one success. It does not prove the allowance is exhausted.
3. Ask the user to approve the exact transaction. Changing the payer, plan ID or parameters requires a fresh signature. An estimate reserves no funds. If sponsorship is rejected, explain the reason and ask before switching to self-payment.
4. Check the confirmed result. A sponsored application call must return Boolean `true` without forwarding or loading a script. For a sponsored migration verify the actual token, source, amount and recipient. An opening receipt alone cannot establish a transfer.

### Address derivation and verification

```mermaid
flowchart TD
    I["Original accountId"] --> P["60 B proxy script"]
    P --> A["Script hash fixes the receiving address across rotations"]
    P --> V["SmartAccount.verify checks the proof"]
    V --> B["Single-key opening 0x01"]
    B --> W["Application rechecks and registers scheme and key"]
    V --> S["Registered single signature 0x00"]
    S --> C["0x51 control record selects the current key hash and epoch"]
    C --> K["0x60 registry resolves the scheme and public key"]
    K --> T["Verify the current signature"]
```

A traditional account embeds a P-256 key in its 40 B single-signature script. A post-quantum account uses the 60 B SmartAccount script from its first payment. Its original account ID and receiving address stay fixed through key and algorithm changes. For self-funded payments the account occupies `Signers[0]`.

### Which address belongs to a restored post-quantum key?

Back up the network, original `accountId`, `receivingAddress` and current key material. After rotation, reconstruct the proxy from the original ID and compare the current key with `getAccount`. Confirm a recovery path before retiring the old backup.

For ML-DSA-65, each serialized witness includes both scripts and their length prefixes. It excludes the transaction body and the witness count.

| Action | Verification script | Invocation script | One witness |
| --- | ---: | ---: | ---: |
| Single-key SmartAccount opening | 60 B | 5,266 B | 5,330 B |
| Later single-key SmartAccount payment | 60 B | 3,313 B | 3,377 B |

ML-DSA-65 uses a 5,330 B opening witness and a 3,377 B later single-key witness. The 1,953 B saving is exactly the public key plus its scheme ID. Both totals include the script length prefixes. Price storage, execution and transaction bytes separately.

### When a threshold proposal and recovery request coexist

Read both records at the same confirmed height. Show each ID, target and execution window. Expired records can remain on chain. When both are eligible, the first successful operation in ledger order determines the result.

| User action | What to explain before confirmation |
| --- | --- |
| Rotate custody | Both requests clear and old sessions lapse. In threshold mode the new key replaces the fallback only. The active quorum still signs payments. |
| Apply threshold | Recovery is cancelled. M equal to zero restores the fallback key. |
| Finalize recovery | The proposal and active quorum clear. The target key takes sole custody. |
| Cancel one request | The other remains. Cancelling the proposal invalidates old sessions. Cancelling recovery alone leaves them intact. |

Application and finalization take only the account ID. The pending ID can change before inclusion. After confirmation, compare the receipt and event IDs with the preview and refresh the active mode and authority. If the state has changed, explain the difference and request fresh confirmation.

## Default wallet experience

### One account, one verification script

`HF_PostQuantum` enables the scheme registry. When `SmartAccountEnabled` is true, `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`. The explicit height must be at least the fork height. Omit it when the service is disabled. Before activation only the original transaction rules apply. At H_SA and later, eligible SmartAccount transactions may use the extended invocation limit. Use the next block height for mempool checks and the block's own height for replay.

1. Derive the single-key `accountId` from the initial tagged key. Fix `VerificationScript = proxyScript(accountId)`. Save the original ID and receiving address.
2. Use an opening proof (`0x01`) and call `bootstrapAccount` before the first transfer in the same transaction. Later single-key proofs use `0x00`. Nodes resolve the scheme and key on chain.
3. Keep the same ID and script through rotation, thresholds and sessions. Supply the proof in `InvocationScript`. Replacement keys and policies never change the receiving script.

Traditional accounts retain their original addresses. Moving their assets into SmartAccount requires an explicit transfer. Replacing a registered key never requires moving assets.

### Daily payments

Use the SmartAccount proxy address for new accounts with rotation. Open with a `0x01` proof. During Application the contract registers the scheme and public key under `0x60`. For payments use the original ID, verify current authority via `getAccount` and `getKey`, then push only `0x00 || rawSig`. A new ML-DSA-65 key row incurs storage fees for 1,990 B. Each later single-key invocation saves 1,953 B. Other state writes and transaction fees apply separately.

New SmartAccount onboarding SHOULD default to an `Active` **ML-DSA-65 (`0x04`)** custody key (`HF_PostQuantum` baseline Active schemes are `01/02/04`; `03` UOV-Is-pkc, `05` FN-DSA-512, `06` Falcon-padded-512, and `07` SLH-DSA-SHA2-128s remain Reserved at launch). When a network has not yet activated ML-DSA-65, wallets MUST explicitly disclose that ML-DSA-65 is unavailable on that network and MUST NEVER silently downgrade to classical ECDSA or a Reserved scheme.

For an existing account, read the first field of `getRecovery(accountId)`. A guardian roster is configured when `guardianThresholdM > 0`. An account without guardians returns `[0, guardianGen, [], Null]`, including after the roster has been cleared. Preserve the reported generation for the next update. A top-level `Null` means no account or recovery records exist.

In single-key mode without guardians, clients MUST guide users through key backup and explain the risk of permanently losing control. Require a separate acknowledgement with no preselected choice. Users can configure guardians using `setGuardians`. The delay applies to recovery requests.

Direct threshold genesis (`0x04`) starts in Mode 1 without a proposal. Later threshold changes and guardian recovery use separate Policy-scaled delays and execution windows. Each is 40,320 blocks at 15 s or 201,600 at 3 s. A roster tolerates at most N − M unavailable members. A 10-of-10 ML-DSA-65 roster needs all ten keys. SLH-DSA-SHA2-128s is reserved at launch.

Payment confirmations SHOULD display the stable `receivingAddress`, the `Signers[0]` fee payer, the additional `0x60` key storage fee (pass the actual public key to `quoteRegisterKeyFee`, which reports zero for an existing row) and the total fee estimate.

## Post-rotation backup, off-chain login, and PQ quorum completeness

1. **Spare-device address rebinding (`REQ-SA-WALLET-002`).** `rotateCustody` keeps the SmartAccount `receivingAddress` unchanged across rotations, while prefix `0x60` stores no reverse `keyHash -> accountId` index. After every confirmed `bootstrapAccount` or `rotateCustody`, wallets MUST prompt users to export a secret-free `(accountId, receivingAddress)` binding record (`createPostRotationBackupRecord`), support `"seed/mnemonic + known receivingAddress/accountId"` rebinding (`verifySpareDeviceRebinding`), and verify live `custodyKeyHash` fail-closed via read-only `getAccount(accountId)`.
2. **SmartAccount off-chain login verification (`REQ-SA-WALLET-003`).** When authenticating a SmartAccount receiving address, dApp backends MUST NOT pin static public keys from initial logins; verifiers MUST query live `getAccount(accountId)` (`verifyOffchainLogin` / `verifyMessage`) and bind challenges to `(networkMagic, accountId, epoch, rosterGen)` so prior-epoch sessions expire immediately on rotation or threshold change.
3. **Post-quantum completeness labeling (`REQ-SA-WALLET-004`).** Wallets MAY display a `"Post-Quantum Protected"` badge (`checkPqQuorumCompleteness`) only after SHA-256 verification of `getKey(keyHash)` confirms (`mode == 0` with an Active PQ custody scheme, **or** `mode == 1` where non-Active-PQ members satisfy $N_{\text{classic}} < M$) **and** (whenever `0x5A` guardians are configured, non-Active-PQ guardians satisfy $N_{\text{classic,guardian}} < M_{\text{guardian}}$); otherwise an explicit classical-bypass or guardian-downgrade warning is required.

## Separate registration and daily signing

The optional `neo-sa-origin/v1` profile assigns one ML-DSA-65 origin per account number. Show both key registration costs before signing. Confirm the opening and rotation transaction before displaying the receiving address. Locate the identity using the original mnemonic and passphrase, then read current signing schemes from the chain. If the daily signer is missing, show “Account found · View only” and offer to reconnect or restore the current key. Keep the identity backup.

## Confirming the first payment

This flow uses the opening key for the first payment. If the wallet must switch to an independent daily signer at opening, use the separate activation flow described above.

The wallet can keep the same `accountId` in a [single-key payment request](SDK.md#pay-gas-from-a-single-key-account). Only include `openIfMissing` for a locally new identity with no unresolved opening. Show “Open and pay” or “Pay” with the current fees. Reconcile a pending opening before retrying. An unavailable RPC, a switch to threshold mode or an unavailable current signer never makes the original public key a fallback authority.

## When to ask for confirmation again

A group returning to a single key needs to see the current quorum, the designated custody key and its algorithm, the execution window and the unchanged address. Confirm that the recipient still holds the key. The existing quorum signs the proposal and the custody key need not sign again. Until execution, the group retains control. Changing the recipient first requires a separate rotation. Cancelling the proposal leaves that rotation in effect.

Show the receiving address, assets and payment action by default. Show the one-time registration fee at first payment. For an existing account, select signing devices from current authority. Changing algorithms does not require switching SmartAccount addresses. Explain the effect of each confirmed change and keep counters in diagnostics.

| Confirmed change | Wallet message | What to refresh |
| --- | --- | --- |
| Revoke all delegations | “Previous app permissions have ended. You can still pay from this address.” | Refresh delegations. Require a new grant before reuse |
| Cancel threshold proposal | “Signers are unchanged. Sign pending transactions again and review app permissions.” | Refresh signing authority and delegations. An existing recovery keeps its window |
| Update guardians | “Recovery contacts changed. Check your recovery requests.” | Reload guardians and recovery progress. This update alone does not require signing an ordinary payment again |
| Rotate custody | “Your receiving address is unchanged. Use the new key for single-key payments.” | Confirm the account state and device. In threshold mode only the fallback key changes and payments still use the current roster |

Check live authority, deadlines and fees for each action before signing. A single delegation can be revoked without changing any of the other permissions. Refresh that record as well.

## Failure messaging

Upon mempool rejection or NeoVM `FAULT`, wallets MUST distinguish unmined pre-flight rejections from on-chain fee-charged reverts, and MUST NEVER label a `FAULT` receipt as a completed bootstrap or asset transfer.

## Multi-address and backup guidance

Back up the network, original `accountId`, `receivingAddress` and current key material. After rotation, reconstruct the proxy from the original ID and compare the current key with `getAccount`. Confirm a recovery path before retiring the old backup.
