# SDK package contract (SmartAccount Witness-First)

The default entry point `@r3e-network/neo-smart-account` and the explicit path
`@r3e-network/neo-smart-account/native` resolve to the same SmartAccount
Witness-First API and implementation. Both support CommonJS `require`, ESM named
and default imports, and TypeScript declarations. Internal source paths are not
public exports.

## Iara wallet profile

Verify the configured `HF_Iara` height, the 27 methods and 13 events in the
native manifest, and the live algorithm statuses before requesting a signature.
SmartAccount, the signature registry and Paymaster activate together. Existing
account IDs and 60-byte scripts remain valid. Rebuild consumers against the
updated profile and reject a peer advertising an older manifest or digest.

For a new daily key, offer `PREFERRED_PQC_SCHEME_ID` (9, Falcon-padded-1024)
first. A 24-word mnemonic supplies 256 bits of entropy. Pass the 32-byte result
of `derivePqSeedXi(rootSeed, 9, account, index)` to `expandFalcon1024Seed`
inside the signer. It returns the 48-byte key generation input. Keep the
32-byte value in an encrypted seed backup. The expanded private key is 2,305
bytes. A wallet restoring an existing account must use the recorded scheme.
The optional `neo-sa-origin/v1` identity continues to derive its ML-DSA-65 key.

An external provider must support the selected scheme and verify the exact
32-byte digest. For example, a wallet using a compatible Falcon provider can
submit a detached signature for local verification as follows.

```js
const digest = plan.signingDigest(rawTxHash);
const signature = await signer.sign(plan.schemeId, digest);
const invocation = plan.buildInvocation(rawTxHash, signature, {
  verifiers: { 9: (sig, msg, pk) => falcon1024padded.verify(sig, msg, pk) },
});
```

Verification adapters must return the synchronous Boolean `true` for valid
signatures. A Promise or any other return value fails verification. Missing
providers and invalid signatures stop signing. Never substitute another scheme. UOV
(`03`) uses a 32-byte seed. SQIsign (`08`) requires an external provider and
an encrypted 270-byte secret key or a verified reference to that record.
Mnemonic derivation and mnemonic entropy estimates are unavailable for
SQIsign. Restore from its protected key and omit its derivation coordinates
from identity backups. Mnemonic recovery scans skip this scheme.

## Install a local candidate

From `sdk/js`, using Node.js 22.12 or later, run:

```sh
npm ci
npm pack
```

In a separate project, run `npm install /absolute/path/to/<filename>.tgz`. This does
not publish the package; an offline installation requires declared dependencies
(`@noble/curves`, `@noble/hashes`) to already be cached.

```js
import { fromDisplayHash160, toDisplayHash160, proxyAddress } from '@r3e-network/neo-smart-account';

const accountId = fromDisplayHash160('0x145b575ee3c439abd3a7a7a3366d2d3b3b30b867'); // 20-byte accountId
console.log(toDisplayHash160(proxyAddress(accountId)));
```

## One verification script for new accounts

### Deriving the receiving QR code

`resolveAccountIdentity` computes the ID, receiving script hash and verification script locally. Supply exactly one input. Use the original tagged key for a new single-key account or the saved original ID for an existing account.

```js
const first = sdk.resolveAccountIdentity({ initialPublicKey: taggedKey });
const saved = sdk.resolveAccountIdentity({ accountId: first.accountId });
const address = sdk.toNeoAddress(saved.receivingAddress);
```

Both calls return identical 60 B `verificationScript` values. The 20 B `receivingAddress` is a wire-order script hash. Back up the original ID and address together and compare them on restore. Never derive a replacement ID from the current signer. For direct threshold creation, pass the ID from `thresholdGenesisAccountId` to the same resolver.

### Returning a threshold account to single-key custody

Read the current account and confirm the full fallback key hash and scheme with the signers.
The fallback can differ from every member of the active roster. A different recipient
requires `rotateCustody` first, followed by a fresh account read and a new proposal.

```js
const account = await chain.getAccount(accountId);
if (account.mode !== 1) throw new Error('A threshold account is required');
const target = [account.custodyKeyHash];
const script = sdk.proposeThresholdScript(accountId, expiryBlock, 0, target);
const rid = sdk.proposeThresholdDigest(
  networkMagic, accountId, account.epoch, account.rosterGen, expiryBlock, 0, target,
);
```

The script uses the account's threshold transaction witness. A relayer can instead
attach a quorum proof over `rid`. Both paths commit to the same 32-byte target.
Rebuild old empty-list proposals before signing. The pending record contains
`thresholdM = 0` and exactly one entry in `members`, equal to the current custody hash.
The SDK rejects inconsistent records. The target must be Active or Retiring at
proposal and execution. Only `applyThreshold` in the execution window changes control.
The address stays fixed and the active single-key roster is empty. Clearing guardians
still uses `setGuardiansScript(accountId, expiryBlock, 0, [])`.

Offline computation makes no RPCs and cannot establish activation, registration or current authority. Use `prepareSingleKeyGasPayment` to check live state before signing. Conflicting inputs, a zero ID, invalid lengths and unrecognized key formats raise errors. The resolver never falls back to another address template.

### Quote public key storage

When a trusted gateway supports `invokescript`, enable `batchSigningReads` at discovery. For known schemes, `chain.quoteRegisterKeyFee(schemeId, publicKey)` reads the live price and registry entry in one request. Pass the raw public key without a tag. With no key this estimates a new row. A matching registered key has no extra key storage charge. Account creation and other fees still apply.

### Account reads

Set `batchAccountReads: true` in the discovery options for a trusted gateway with `invokescript`. This opt-in applies to `getAccountWithPqStatus` and `verifySpareDeviceRebinding`. Both refresh account and recovery state on every call. Additional registered keys are checked in separate batches. A failed batch stops the operation. Keep the default for gateways that only support individual reads.

### Protocol primitives

New accounts use `proxyScript(accountId)`. The first `0x01` witness supplies a scheme ID, public key and signature. Verification is read-only. During Application the `bootstrapAccount` prefix registers the key and account. Confirm both execution and payment before reusing the account. Later single-key payments push `0x00 || rawSig`. The node resolves the scheme and key from current state. For ML-DSA-65 the invocation falls from 5,266 B to 3,313 B.
- **(SmartAccount Proxy & NeoVM Builders)**: Fixed 60 B `proxyScript(accountId)` calling `SmartAccount.verify(accountId, proofBlob)` (`0x00` single, `0x01` bootstrap, `0x02` bitmask M-of-N threshold, `0x03` three-mode scoped delegation, `0x04` direct M-of-N threshold genesis) in `TriggerType.Verification`, 70 B `bootstrapPrefixScript(accountId, trailingScript?)`, `contractCallScript`, `buildLegacyAccountMigrationScript`, all 12 state-changing invocation builders (`registerKeyScript` .. `finalizeRecoveryScript`), `thresholdGenesisAccountId` / `buildThresholdBootstrapProof` / `parseThresholdBootstrapProof`, `encodeCallConstraint`, `buildSessionCallScript`, `estimateTimelockWindow`, `normalizeLowSEcdsa`, `txDigest` (101 B `NeoSA/Tx`), `adminDigest` (`NeoSA/Admin`: `rotateDigest`, `proposeThresholdDigest`, `cancelThresholdDigest`, `grantSessionDigest`, `revokeSessionDigest`, `revokeAllSessionsDigest`, `setGuardiansDigest`, `cancelRecoveryDigest`), `guardianDigest` (108 B `NeoSA/Guardian`: `initiateRecoveryDigest`), `buildSessionSigner`, and `messageDigest` (134 B `NeoSA/Msg` for `verifyMessage`).
- **Post-Quantum Keystore (`nep-pq-keystore` v1)**: `mnemonicToRootSeed` (2,048-word BIP-39 & SHA-256 checksum verified), `derivePqSeedXi`, `expandSlhDsa128sSeed`, `encryptPqKeystore`, `decryptPqKeystore`, `createRefPqKeystore`, `createWatchOnlyPqKeystore`, `validateKeystoreHeader`, `verifyKeystoreAddressBinding`, `validateNep6PqAccountEntry`, `assertNotNep2ForPq`, and `toNeoAddress` / `fromNeoAddress`.
Check `getversion`, `getblockhash(0)` and `getcontractstate` before calling `getProtocolInfo()`. The v1 result has nine fields. Read `schemeStatuses` (9 to 255 pairs) at index 6, `storagePrice` at index 7 and `baseCpuUnits` at index 8. Refresh the price for every quote. If discovery fails or a gateway reports `activationHeight = -1`, stop account operations.
- **Live account state** supports single-call `getAccount(accountId)`, SHA-256-verified `getKey(keyHash)`, `getSchemeInfo(schemeId)`, `getSessionKey(accountId, sessionKeyHash)`, `getTxSessionKey(accountId)`, `getRecovery(accountId)`, `verifyMessage(accountId, appDomain, payloadHash, proof)`, and `checkPqQuorumCompleteness(...)` (with `hybridCoAuth` & 5-level `pqSecurityLevel`).

## Verify the package

From `sdk/js`:

```sh
npm run build
npm test
npm run types:check
npm run test:package
npm run audit:prod
```
