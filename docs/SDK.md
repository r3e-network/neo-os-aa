# SmartAccount SDK

[中文](SDK.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

## SDK usage

### One account, one verification script

Configure one height H in `Hardforks.HF_Iara` for the signature registry, SmartAccount and Paymaster. Omission keeps the historical rules. An explicit zero deploys at genesis. Mempool admission uses the next candidate height and replay uses the block height. Account witnesses require deployment in the committed parent. First deployment at H normally permits opening from H + 1.

1. Derive the single-key `accountId` from the initial tagged key. Fix `VerificationScript = proxyScript(accountId)`. Save the original ID and receiving address.
2. Use an opening proof (`0x01`) and call `bootstrapAccount` before the first transfer in the same transaction. Later single-key proofs use `0x00`. Nodes resolve the scheme and key on chain.
3. Keep the same ID and script through rotation, thresholds and sessions. Supply the proof in `InvocationScript`. Replacement keys and policies never change the receiving script.

Traditional accounts retain their original addresses. Moving their assets into SmartAccount requires an explicit transfer. Replacing a registered key never requires moving assets.

### Deriving the receiving QR code

`resolveAccountIdentity` computes the ID, receiving script hash and verification script locally. Supply exactly one input. Use the original tagged key for a new single-key account or the saved original ID for an existing account.

```js
const first = sdk.resolveAccountIdentity({ initialPublicKey: taggedKey });
const saved = sdk.resolveAccountIdentity({ accountId: first.accountId });
const address = sdk.toNeoAddress(saved.receivingAddress);
```

Both calls return identical 60 B `verificationScript` values. The 20 B `receivingAddress` is a wire-order script hash. Back up the original ID and address together and compare them on restore. Never derive a replacement ID from the current signer. For direct threshold creation, pass the ID from `thresholdGenesisAccountId` to the same resolver.

Offline computation makes no RPCs and cannot establish activation, registration or current authority. Use `prepareSingleKeyGasPayment` to check live state before signing. Conflicting inputs, a zero ID, invalid lengths and unrecognized key formats raise errors. The resolver never falls back to another address template.

### SDK entry points and checks

Use `@r3e-network/neo-smart-account` or `@r3e-network/neo-smart-account/native` (CommonJS, ESM, and 1:1 verified TypeScript declarations). All wire hashes (`UInt160` / `UInt256`) use raw little-endian `Uint8Array`; convert at display boundaries via `fromDisplayHash160` / `toDisplayHash160` or `toNeoAddress` / `fromNeoAddress`. Counters (`epoch`, `rosterGen`, `sessionEpoch`, `guardianGen`) use `bigint`, while UInt32 parameters (`networkMagic`, `expiryBlock`, `validUntilBlock`) use `number`.

Verify offline protocol vectors, real FIPS 204 ML-DSA-65 & FIPS 205 SLH-DSA-SHA2-128s signatures, `nep-pq-keystore` v1 KATs, and TypeScript declarations from the repository root:

```sh
python protocol/verify_protocol.py
cd sdk/js && npm run build && npm test && npm run types:check && npm run test:package
```

Core helpers exported by `sdk/js`:
- **Registry and sizing** `createSchemeRegistry`, `keyHash`, `measureSingleKeyWitnesses`.
- **SmartAccount Digests, Proofs & NeoVM Script Builders** `accountIdFromKeyHash`, `thresholdGenesisHash`, `thresholdGenesisAccountId`, `proxyScript`, `proxyAddress`, `bootstrapPrefixScript`, `contractCallScript`, `batchContractCallsScript`, `registerKeyScript`, `rotateCustodyScript`, `proposeThresholdScript`, `applyThresholdScript`, `cancelThresholdScript`, `grantSessionKeyScript`, `revokeSessionKeyScript`, `revokeAllSessionsScript`, `setGuardiansScript`, `initiateRecoveryScript`, `cancelRecoveryScript`, `finalizeRecoveryScript` (all 8 `DsaAdmin` builders default `authProof` / `oldAuth` to empty `Uint8Array(0)` for Witness-First direct entry-frame self-auth and accept master tags `0x00`/`0x02`/`0x04`), `txDigest`, `messageDigest`, `rotateDigest`, `proposeThresholdDigest`, `cancelThresholdDigest`, `grantSessionDigest`, `revokeSessionDigest`, `revokeAllSessionsDigest`, `setGuardiansDigest`, `initiateRecoveryDigest`, `cancelRecoveryDigest`, `buildSessionSigner`, `validateSessionSignerScope`, `buildSponsoredSigners`, `buildSingleProof`, `buildBootstrapProof`, `buildThresholdProof`, `buildSessionProof`, `buildThresholdBootstrapProof`, `smartAccountInvocation`, `parseSmartAccountInvocation`, `normalizeLowSEcdsa`, `pushInt`, `estimateRegisterKeyFee`, `estimateProxyWitnessFee`, `estimateTimelockWindow`, `checkRosterExpressibility`, and proof parsers including `parseThresholdBootstrapProof`. `verifySignature` probes `node:crypto` for ML-DSA-65 and SLH-DSA-SHA2-128s support. Supply a verifier adapter for any unsupported algorithm.
- **Post-Quantum Keystore, Interop Drills & Hardware Signer (`nep-pq-keystore` / `nep-smartaccount-client-interop` / `nep-pq-hardware-signer`):** `mnemonicToRootSeed` (strict 2,048-word BIP-39 & SHA-256 checksum validation), `entropyToMnemonic`, `assessMnemonicEntropy`, `derivePqSeedXi`, `expandSlhDsa128sSeed`, `encryptPqKeystore`, `decryptPqKeystore`, `createRefPqKeystore`, `createWatchOnlyPqKeystore`, `validateKeystoreHeader`, `verifyKeystoreAddressBinding`, `validateNep6PqAccountEntry`, `assertNotNep2ForPq`, `canonicalizeJcs`, `checkPqQuorumCompleteness`, `createPostRotationBackupRecord`, `verifySpareDeviceRebinding` (Drill 3), `buildOffchainLoginChallenge`, `verifyOffchainLogin` (Drill 1), `validateHardwareSignerCapability`, `assertHardwareSigningPreflight`, `buildClearSigningPacket`, `encodeHardwareFrames`, `decodeHardwareFrames`, `createHardwareFrameReassembler`, and `verifyHardwareFirmwareManifest`.

Remember: SDK offline verification and isolated RPC checks do not authorize public-network broadcasts without external hardfork activation and fee simulation. See [operations](OPERATIONS.md) and [SA-NATIVE-OPEN-BOUNDARIES.json](SA-NATIVE-OPEN-BOUNDARIES.json).

### Display a message domain

For `DsaMsg`, pass `appDomain` to `buildClearSigningPacket` as a string or its UTF-8 bytes. The 1–256 byte limit counts UTF-8 bytes. For example, `neo.𠀀` (ending in U+20000) takes 8 bytes. Both forms display the same text and produce the same digest as `messageDigest`. The builder rejects unpaired UTF-16 surrogates, malformed UTF-8, control characters and prohibited bidirectional formatting marks.

### Estimate first grants and revocation

Use the verified network's active scheme and current `storagePrice` in datoshi per byte. The example uses a test price for two distinct ML-DSA-65 keys on one account.

```js
const { estimateSessionStorage } = require('@r3e-network/neo-smart-account');
const costs = estimateSessionStorage(4, 100000n, { count: 2 });
costs.grant.feeDatoshi       // 421000000n
costs.revokeEach.feeDatoshi  // 1400000n extra for both
costs.revokeAll.feeDatoshi   // 1700000n extra for one account-wide update
costs.revokeEach.retainedBytes // 4144n
costs.revokeAll.retainedBytes  // 4210n
```

The default is one unregistered key. Use `registered: true` if all keys already exist in the global registry. Pass `schemes` for an extended registry. Each account slot must be new. A null session lookup does not establish this. Compare the two revocation paths separately. Revoking all affects every session on the account. Bytes are logical growth since before the grants. Fees omit execution and network charges.

### Estimate a grant after a generation change

For registered keys with confirmed older records, `estimateSessionStorage(4, 100000n, { registered: true, priorSlot: 'staleRevocation' })` estimates 4000000n datoshi and 33 B of growth. Set `priorSlot: 'staleSession'` for an older full record. The grant then costs 1500000n datoshi with zero growth. Individual revocation afterwards gives `retainedBytes: -33n` relative to the starting size. Shrinking the record gives no refund.

The default `'empty'` models first grants. Unknown values and prior records with unregistered keys are rejected. All keys in a batch must have the same starting state. Expiration, individual revocation or a null lookup alone cannot establish eligibility for a new grant.

### Key storage and opening fees

Call `chain.quoteRegisterKeyFee(4, publicKey)` with the raw ML-DSA-65 public key, excluding the scheme tag. With `batchSigningReads`, one read-only invocation obtains the live price and status from `getProtocolInfo` and looks up the 32 B commitment with `getKey`. Only the commitment goes into the request. This takes one RPC for a known descriptor. An unknown extension scheme needs an extra `getSchemeInfo` call the first time on this connection. Each quote still reads the live status and price. Gateways without batching still use two calls. A failed or inconsistent batch stops the quote without a fallback read.

At 100,000 datoshi per byte, a new 1,990 B row costs 199,000,000 datoshi. An existing matching row returns `alreadyRegistered: true` and zero additional key storage. Omit the public key for a new-row estimate without checking registration. Opening control and index writes, execution and network fees are separate. Do not add storage again if the transaction estimate already includes it.

### Fetch signing state in one read

Enable `batchSigningReads` once when connecting to a trusted node that exposes `invokescript`. The same account supports opening, later payments and key rotation. The option defaults to false for gateways restricted to individual calls.

```js
const chain = await sdk.discoverAccount(rpc, trust, { batchSigningReads: true })
const plan = await sdk.prepareSingleKeyGasPayment(chain, { accountId, recipient, amount })
```

For either transport, `plan.height` is the ledger index observed during single-key planning. A wallet can use it as the base for `ValidUntilBlock` within the network limit. Refresh a stale plan before signing. For an existing single-key account the plan returns the original address, current signing scheme and transaction script. One read-only execution reads `Ledger.currentIndex`, `getProtocolInfo`, `getAccountAddress` and `getAccount`. For an existing Mode 0 account it takes the custody hash from that result and calls `getKey`. Witnesses and signing domains stay unchanged.

Opening preparation uses one RPC instead of four and subsequent single-key plans use one instead of five. Opening confirmation still needs the transaction log separately. Counts assume baseline schemes after discovery, excluding quotes, broadcast and additional descriptor lookups. A failed read stops planning. Each plan refreshes state, which can still change before inclusion. Check the receipt. See [reproduction](../tests/localchain/README.md).

### Read account authority in batches

For gateways supporting `invokescript`, enable `batchAccountReads` independently of signing reads. It defaults to false. Use the `identityBackup` exported below and the raw `candidatePublicKey` rederived on the spare device. This example requires a network ID in the backup.

```js
const chain = await sdk.discoverAccount(rpc, trust, { batchAccountReads: true })
if (identityBackup.networkMagic !== chain.networkMagic) throw new Error('Network mismatch')
const accountId = sdk.fromDisplayHash160(identityBackup.accountId)
const { account, recovery, pqStatus } = await chain.getAccountWithPqStatus(accountId)
const binding = await sdk.verifySpareDeviceRebinding(chain, {
  accountId,
  expectedReceivingAddress: identityBackup.receivingAddress,
  candidatePublicKey,
})
```

Each operation reads fresh account, recovery and protocol state. Rebinding also checks the receiving address. A baseline single-key account without guardians takes one RPC per operation after discovery. Additional member and guardian keys are deduplicated by commitment, fetched in batches and checked individually. Address-only rebinding adds a reverse lookup. New scheme descriptors can require extra calls. Separate batches can span heights. Any failed batch stops the operation.

On success, `binding.bound === true`. Both `binding.accountId` and `binding.receivingAddress` are 20-byte wire values. The live `binding.epoch` and `binding.rosterGen` are `bigint`. A raw key must match exactly one current scheme. For a tagged key, use `taggedPublicKey` and omit `candidatePublicKey`. A mismatch throws. Check `binding.role` for `single-custody` or `threshold-member`. Matching a public key establishes membership only. It proves neither possession of a private key nor a full quorum.

### Single-key opening and later payments

New accounts use `proxyScript(accountId)`. The first `0x01` witness supplies a scheme ID, public key and signature. Verification is read-only. During Application the `bootstrapAccount` prefix registers the key and account. Confirm both execution and payment before reusing the account. Later single-key payments push `0x00 || rawSig`. The node resolves the scheme and key from current state. For ML-DSA-65 the invocation falls from 5,266 B to 3,313 B.

The two calls represent separate transactions, before and after confirmation. Use `encodeTaggedPublicKey` for `initialPublicKey`. Save the opening plan’s `accountId` and `receivingAddress`. Select the signer using the returned `schemeId` and `taggedPublicKey`. Finalize the transaction with the planned `script`, proxy signer, scopes and fees before passing its raw 32-byte hash. Inconsistent state, invalid signatures and threshold mode stop this flow. The API does not broadcast.

```js
const opening = await sdk.prepareSingleKeyTransaction(chain, { initialPublicKey })
const payment = await sdk.prepareSingleKeyTransaction(chain, { accountId, script })
const feeInvocation = payment.buildNetworkFeeInvocation()
const digest = payment.signingDigest(rawTxHash)
const invocation = payment.buildInvocation(rawTxHash, await signer.sign(digest))
```

To open and pay together, pass the first payment script as `script` in the opening plan. For GAS transfers append `ASSERT` to require a successful transfer. Check both the opening receipt and the GAS `Transfer` event before marking the payment complete. Omit `script` to open separately. Do not resubmit the same payment after a combined opening.

Use `plan.buildNetworkFeeInvocation()` with `plan.verificationScript` on a disposable draft for `calculatenetworkfee`. It creates a fresh invocation with an all-zero signature of the correct size, including the tagged key only at opening. An ML-DSA-65 opening exposes the public key to that RPC. Use a trusted endpoint. Never broadcast the draft. Set the system fee independently, apply the network quote, then sign the final transaction and call `buildInvocation`. The local Neo Express calibration is specific to its test workflows.

After inclusion, use `await chain.confirmSingleKeyOpening(rawOpeningHash, initialPublicKey)` for the default opening without a subsequent authority change. Pass the 32-byte transaction hash in wire order and the original tagged public key. The result contains `accountId`, `receivingAddress`, `keyHash`, `schemeId`, `epoch: 1n` and `rosterGen: 0n`. Save the network, ID and address together.

This optional read requires a trusted RPC endpoint supporting [getapplicationlog](https://docs.neo.org/docs/n3/reference/rpc/getapplicationlog.html). Check the transaction ID, Application HALT and a unique matching SmartAccount `AccountCreated` event before reading the current proxy, registered key and authority. Unavailable logs, inconsistent state or changed custody stop confirmation. Refresh state before retrying. Do not reopen. This checks account creation only. Check the result of any trailing calls separately. The optional same-transaction rotation has its own epoch 2 checks.

### Compare single-key witnesses

Use `measureSingleKeyWitnesses(schemeId, { schemes })` to size one signer before requesting a signature. The registry is optional. This is local arithmetic on a descriptor with known lengths. It uses constant space even for large keys. It accepts no keys and makes no RPC calls.

```js
const sizes = sdk.measureSingleKeyWitnesses(4)
sizes.opening      // { invocationBytes: 5266, verificationBytes: 60, witnessBytes: 5330 }
sizes.payment      // { invocationBytes: 3313, verificationBytes: 60, witnessBytes: 3377 }
sizes.registrationBytes // 1990
```

ML-DSA-65 uses a 5,330 B opening witness and a 3,377 B later single-key witness. The 1,953 B saving is exactly the public key plus its scheme ID. Both totals include the script length prefixes. Price storage, execution and transaction bytes separately.

Unknown or unsized schemes throw. A path exceeding the invocation limit returns `null` for that row only. A size does not imply that the scheme or either account type is enabled. Check the respective activation heights and live scheme status separately. The API is additive and requires no state or wire migration.

### Who selects the opening parameters?

The user keeps the original SmartAccount selected. The wallet saves the network, original `accountId` and receiving address. Check the address and state with a trusted node. Use `initialPublicKey` only for a known new identity with confirmed absence and no pending opening. Use the original `accountId` for registered single-key custody. These inputs select transaction stages within one account. Use the threshold flow for a roster. Stop on lookup failure, inconsistent identity or an unresolved prior opening.

The SDK prepares plans and checks results. The wallet decides whether to permit opening, displays fees, obtains consent, signs and broadcasts.

### Pay GAS from a single-key account

The wallet can always supply `accountId`. For a locally new identity with no unresolved opening, explicitly permit opening with the payment by passing the original tagged public key as `openIfMissing`. The SDK checks that it derives the supplied ID and selects the path from the same signing-state read. Only `exists === false` permits opening. Once registered, only live single-key custody selects the signer, including after an algorithm change. Stop on threshold mode, mismatched identity, unknown state or RPC failure. Omit this permission for confirmed accounts or unresolved prior openings.

Both explicit inputs still work. Use only `accountId` to require an existing account or only `initialPublicKey` to require a new one. Never combine `initialPublicKey` with either other field. Supply the recipient's nonzero 20-byte script hash in wire order and a positive bigint amount in datoshi. The helper derives the sender from the proxy, rejects self-payment and custom scripts, and builds a GAS `transfer` with null data and `ASSERT`. Use `prepareSingleKeyTransaction` for other scripts.

```js
const request = { accountId, recipient, amount: 100_000_000n }
if (mayOpenNewAccount) request.openIfMissing = initialPublicKey
const plan = await sdk.prepareSingleKeyGasPayment(chain, request)
const payment = plan.getPaymentIntent()
const budget = plan.checkBudget({ balance, systemFee, networkFee, maxFee })
```

The plan reports `opensAccount`. Display any registration fee and total fees and obtain consent before signing. Save the copy from `getPaymentIntent` with the signed transaction hash. It contains `initialPublicKey` for a combined opening or `accountId` for a later payment, along with the transfer fields. Receipt confirmation accepts only these resolved inputs. A request still containing `openIfMissing` is rejected. No new wire field, RPC or backup migration is required.

After querying the network fee and before signing, call `checkBudget` for a payment funded by the proxy itself. All four inputs are bigint datoshi. Supply the current balance, positive system and network fees and an explicit ceiling on their sum. The helper checks signed 64-bit fee bounds and rejects excess fees or insufficient funds. For 200,000,000 available, 10,000,000 system fee, 12,000,000 network fee and a 25,000,000 ceiling, the example returns `{ totalFee: 22000000n, totalDebit: 122000000n, remaining: 78000000n }`. These are arithmetic examples. Use live values and sign exactly the reviewed transaction. The helper neither reserves funds nor broadcasts.

After inclusion call `await chain.confirmGasPayment(rawTxHash, payment)` on the trusted RPC. It reads one application log and returns `{ sender, recipient, amount, opening }`. It requires HALT and one outgoing native GAS transfer from this proxy to the expected recipient for the exact amount. For a combined opening it also checks the creation event and current opening authority as above. For a later payment `opening` is null and confirmation only reports the historical transfer. A missing log, unexpected event or later change of opening authority requires reconciliation before any retry. This helper does not establish finality or account for other balance changes.

### Use a registration result when rotating or granting a session

`keyFromRegistration(schemeId, publicKey, options?)` snapshots a registration call as a script argument. Pass it as argument three of `rotateCustodyScript` or argument two of `grantSessionKeyScript`. Use the shorter 32-byte hash directly for an existing registration. To register and consume a key in one transaction, use the result of `registerKey` as the packed argument. This saves 35 bytes per call over dropping the result and pushing the same hash. Scope, signature requirements and storage stay unchanged.

```js
const key = sdk.keyFromRegistration(4, publicKey)
const script = sdk.grantSessionKeyScript(accountId, key,
  sdk.SESSION_SCOPE_DIRECT_CONTRACT, target, validUntilBlock, maxFeePerTx, expiryBlock)
```

Construction performs no write. A wrong key length or mismatched rotation scheme throws. Check the target, fees, deadlines and active scheme before signing. Keep using `sdk.keyHash(4, publicKey)` in acceptance or detached administrative digests and sign the final transaction script. Review each grant in a batch and the overall budget. All changes commit or roll back together. Failed transactions can still incur fees. Existing byte arguments retain their encoding. Upgrade the SDK without a node migration. If a signing device cannot display this composition, use the original encoding and sign again.

### Bound session calls

`SESSION_SCOPE_BOUND_CALL` (`scopeMode = 3`) narrows a session to one exact call of `allowedContract`. Pass `{ callConstraint }` as the last argument of `grantSessionKeyScript`. The constraint is signed with the grant and stored with the session, so the session is never live without it.

| Kind | Constraint | The one authorized call |
| --- | --- | --- |
| `CALL_KIND_FIXED_DATA` (1) | `{ kind: 1, method, data? }` | `method(proxyAddress)` or `method(proxyAddress, data)` with up to 64 bytes |
| `CALL_KIND_AMOUNT_CAP` (2) | `{ kind: 2, method, maxAmount }` | `method(proxyAddress, amount)` with `0 < amount <= maxAmount` |
| `CALL_KIND_TRANSFER_CAP` (3) | `{ kind: 3, maxAmount, recipient }` | `transfer(proxyAddress, recipient, amount)` of a NEP-17 token, or the same call with a trailing `null` data argument |

```js
const constraint = { kind: sdk.CALL_KIND_AMOUNT_CAP, method: 'spend', maxAmount: 1_000_000_000n }
const grant = sdk.grantSessionKeyScript(accountId, key,
  sdk.SESSION_SCOPE_BOUND_CALL, target, validUntilBlock, maxFeePerTx, expiryBlock,
  new Uint8Array(), new Uint8Array(), { callConstraint: constraint })
const call = sdk.buildSessionCallScript(sdk.proxyAddress(accountId), target,
  sdk.encodeCallConstraint(constraint), { amount: 500_000_000n })
```

The agent signs a transaction whose script is exactly that `call`, with the session signer built by `buildSessionSigner(proxyAddress, 3, target)`. `buildSessionCallScript` pushes the arguments in reverse call order, uses `CallFlags.All` and passes `{ amount }` for kinds 2 and 3. The native GAS and NEO tokens declare `transfer(from, to, amount, data)`, so pass `{ amount, transferArguments: 4 }` for them; the script then passes `null` as `data` and the token makes no `onNEP17Payment` callback. The native contract accepts only this script and checks the method ABI against the deployed contract at grant and at every use. The signer scope, both deadlines and `maxFeePerTx` still apply. `getSessionKey` returns the constraint as its eighth field. The constraint binds the contract hash, not a deployment revision, so keep `validUntilBlock` short and show the method and terms to the owner before signing.

A randomized native suite, a 283-case differential corpus and a research Coq model check that this template admits exactly one encoding per call. See the [formal verification report](SA-FORMAL-VERIFICATION.zh-CN.md#boundcall-调用脚本scopemode--3).

### Threshold and recovery windows

Pass the confirmed height and the two inclusive heights from the pending record to `timelockStatus(height, { readyHeight, endHeight, stale })`. Do not recompute an old deadline from today's block interval. Check the epoch and roster generation for a threshold proposal. Check the epoch, guardian generation and configured guardians for recovery. The boolean `stale` defaults to false. Without a generation check, interpret the result only as timing.

`ready` and `expired` refer to the confirmed block. `nextBlockInWindow` describes the next block. For a window from 100 through 120, a confirmed height of 99 gives `ready=false` and `nextBlockInWindow=true`. At 120 the reverse holds. Stale records have all three flags false. `blocksUntilReady` and `blocksRemaining` are nonnegative distances from the confirmed height. Invalid UInt32 heights, reversed windows and invalid flags throw. This local calculation makes no RPC calls, cannot establish full eligibility and requires no migration.

Use `remainingWindowBlocks` to count future **candidate blocks**. For a current record it is the smaller of `blocksRemaining` and the inclusive width `endHeight - readyHeight + 1`. For a stale record the count is zero. At height 98 the window [100, 120] ends in 22 blocks but only 21 future blocks fall inside it. At 119 only one candidate remains. At 120 the last block has already been confirmed. Use the original endpoints and the height from the same read. This additive SDK field changes neither consensus nor the three status flags. Clients that compare complete objects should update their expected shape.

## Locate an account from its original mnemonic

The optional `neo-sa-origin/v1` profile separates registration from daily signing. Supply a local synchronous ML-DSA-65 public key derivation function. The daily public key carries its own scheme tag. Finding an identity permits display only. Confirm the current authority before signing.

```js
const identity = sdk.deriveAccountIdentity(rootSeed, publicKeyFromSeed, 0)
const dailyKey = sdk.encodeTaggedPublicKey(schemeId, dailyPublicKey)
const plan = await sdk.prepareIdentityActivation(chain, identity.taggedPublicKey, dailyKey, expiryBlock)
const script = plan.buildScript(await dailySigner.sign(plan.rotationDigest))
```

The daily key signs the rotation digest first. The origin key signs the final transaction after the script, signers and fees are fixed. After confirmation, select the discovered identity by derivation account number. This example uses number 0. After later rotations, supply the current tagged key recovered on the device.

```js
const accounts = await sdk.findAccountIdentities(chain, rootSeed, publicKeyFromSeed)
const selected = accounts.find(item => item.account === 0)
if (!selected) throw new Error('Origin account 0 was not found')
const binding = await sdk.verifySpareDeviceRebinding(chain, {
  accountId: selected.accountId,
  expectedReceivingAddress: selected.receivingAddress,
  taggedPublicKey: dailyKey,
})
```

## Rotation and discovery flow

When returning to one key, read the current custody key hash and control generations from the same snapshot. Pass `thresholdM=0` and `members=[custodyKeyHash]` to both the proposal digest and script builders. The target is the full 32 B hash, never a 20 B account ID. Verify it in the pending record. A new custody key requires a completed rotation and a fresh read before collecting signatures.

Read [PACKAGING.md](../sdk/js/PACKAGING.md) before integrating.

- `discoverAccount` checks `getversion`, `getblockhash(0)` and `getcontractstate` before reading `getProtocolInfo()`. The native v1 tuple has nine items. Indices 6–8 hold statuses, storage price and base CPU units. The SDK returns a named object. Read `schemeStatuses`, `storagePrice` and `baseCpuUnits` on the result of `await chain.getProtocolInfo()`. Use `chain.quoteRegisterKeyFee` for live quotes. Discovery throws if a gateway reports `activationHeight = -1`. Stop account operations on discovery failure.
- **Account lookup**. Use `chain.resolveAccountIdFromReceivingAddress` for the `0x11` reverse index. The SDK maps the native ten-item tuple to the object returned by `chain.getAccount(accountId)`. Its fields include `exists`, `custodyKeyHash`, `mode`, `pendingChange` and `sessionEpoch`. The SDK rechecks the SHA-256 commitment of each key returned by `chain.getKey(keyHash)`. Use `getSessionKey`, `getTxSessionKey` and `getRecovery` for session and recovery state. Use `verifyMessage` or `verifyByKeyHash` for verification.
- **Schemes and authority**. `chain.getSchemeInfo(schemeId)` returns a named descriptor or `null` when the scheme is not visible. For IDs above 7 without a trusted classification, the local registry in `chain.schemes()` defaults to family `Unknown` and `isPostQuantum = false`. Each call to `chain.getAccountWithPqStatus(accountId)` refreshes protocol state. The returned `pqStatus` includes `hybridCoAuth` and the five-level `pqSecurityLevel`.
- **Custody Rotation (`rotateDigest` + `rotateCustodyScript`):** Derive the 32-byte `rotateDigest(...)` (`DsaAdmin` tag `0x01`), either submit empty `oldAuth` (`Uint8Array(0)`) for Witness-First direct entry-frame self-auth (`Transaction` entry signature already checked live) or supply an incumbent signature (`0x00` in Mode 0 or `0x02` quorum in Mode 1, canonicalizing ECDSA signatures via `normalizeLowSEcdsa` if needed), have the newly registered Active key sign it, verify proofs locally via `verifySignature`, and build the NeoVM `Transaction.Script` via `rotateCustodyScript(...)`. Receiving address (`proxyAddress`) remains unchanged.
- **Off-Chain Login Pinning (`verifyOffchainLogin`):** Enforces `expectedEpoch` and `expectedRosterGen` (and optional `expectedNetworkMagic`) fail-closed unless `allowUnpinnedAuthority: true` is explicitly set.
- **Built-in M-of-N Threshold & Multi-Witness Fee Estimation (`proposeThresholdDigest` / `proposeThresholdScript` / `applyThresholdScript` / `effectiveTimelockBlocks` / `estimateTransactionVerificationFee`):** `proposeThresholdScript` and `setGuardiansScript` automatically sort member `keyHash` arrays into strict ascending wire order. Use `effectiveTimelockBlocks(THRESHOLD_DELAY_BLOCKS, msPerBlock)` (`40,320` 15 s floor -> `201,600` on 3 s MainNet) and `estimateTransactionVerificationFee(...)` against the shared `3,000,000,000` datoshi (30 GAS) ceiling before invoking permissionless `applyThresholdScript(accountId)` inside `[readyHeight, endHeight]`.

### First use of an unfamiliar scheme

Within one `discoverAccount` instance, `discoverScheme`, `hydrateActiveSchemes` and automatic key decoding share an outstanding descriptor lookup for the same ID. Ten concurrent keys of one unfamiliar scheme still need ten individual `getKey` checks, but share one in-flight `getSchemeInfo` request. Other connections and IDs remain independent. Errors and empty results can be retried. Direct `getSchemeInfo` and `getProtocolInfo` calls always read live data. A descriptor only describes the encoding. Check the scheme status at the target height and the local verifier separately. No node or backup migration is required.

## Post-quantum keystore and post-rotation backup

Keep the [encrypted key](../protocol/neps/nep-pq-keystore.md) separate from the [public identity backup](../protocol/neps/nep-smartaccount-client-interop.md). Encryption and backup formatting run locally. Rebinding reads the current authority from a trusted node.

| Field | Input format |
| --- | --- |
| Keystore `addressHint` | N3 Base58Check address for the original proxy |
| Keystore `meta.accountId` | Original ID as `0x` plus 40 lowercase display hex digits |
| Backup `accountId` and `receivingAddress` | Each a 20-byte wire-order `Uint8Array` or a `0x` display hash. Convert an N3 address with `fromNeoAddress` first. |
| Rebinding `expectedReceivingAddress` | N3 address, wire bytes or display hash. Pass the saved address to check it against the live proxy. |

This example uses a single ML-DSA-65 daily key at account 0, index 0, with the original account ID and receiving address. Supply `derive` as a synchronous wallet function that takes a 32-byte seed and returns the 1,952-byte raw ML-DSA-65 public key. Keep the seed out of NEP-2.

```js
import * as sdk from '@r3e-network/neo-smart-account'

const rootSeed = sdk.mnemonicToRootSeed(mnemonic24Words)
let xi04, record
try {
  xi04 = sdk.derivePqSeedXi(rootSeed, 4, 0, 0)
  const publicKey = derive(xi04)
  record = await sdk.encryptPqKeystore({
    schemeId: 4,
    mode: 'seed',
    secretBytes: xi04,
    password: userPassphrase,
    params: sdk.ARGON2ID_PROFILES.mobile,
    addressHint: receivingN3Address,
    meta: {
      publicKey: sdk.toHex(publicKey),
      keyHash: sdk.toHex(sdk.keyHash(4, publicKey)),
      accountId: accountIdDisplayHex,
    },
  })
} finally {
  xi04?.fill(0)
  rootSeed.fill(0)
}
```

Decryption returns an object with `mode`, `schemeId` and `secretBytes`. Rederive the public key from the unlocked seed, then check current authority. Use the live epoch and key commitment for this single-key backup. A threshold member cannot substitute for single-key custody.

```js
const unlocked = await sdk.decryptPqKeystore(record, userPassphrase)
let candidatePublicKey
try {
  if (unlocked.mode !== 'seed' || unlocked.schemeId !== 4) throw new Error('Expected ML-DSA-65 seed')
  candidatePublicKey = derive(unlocked.secretBytes)
} finally {
  unlocked.secretBytes?.fill(0)
}

const current = await sdk.verifySpareDeviceRebinding(chain, {
  accountId: accountIdDisplayHex,
  expectedReceivingAddress: receivingN3Address,
  candidateSchemeId: 4,
  candidatePublicKey,
})
if (current.role !== 'single-custody') throw new Error('Expected single-key custody')
const identityBackup = sdk.createPostRotationBackupRecord({
  accountId: accountIdDisplayHex,
  receivingAddress: sdk.fromNeoAddress(receivingN3Address),
  schemeId: current.candidateSchemeId,
  keyHash: current.candidateKeyHash,
  networkMagic: chain.networkMagic,
  epoch: current.epoch,
})
```

Retain the encrypted `record` and the public `identityBackup`. The backup contains `accountId` and `receivingAddress` as `0x` display hashes, `accountIdWireHex` and `custodyKeyHash` as unprefixed wire hex, and `epoch` as a decimal string. On restore, use the batch read example above to refresh authority. The saved epoch can be stale.
