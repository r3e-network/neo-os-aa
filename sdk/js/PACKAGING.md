# SDK package contract (SmartAccount Witness-First)

The default entry point `@r3e-network/neo-smart-account` and the explicit path
`@r3e-network/neo-smart-account/native` resolve to the same SmartAccount
Witness-First API and implementation. Both support CommonJS `require`, ESM named
and default imports, and TypeScript declarations. Internal source paths are not
public exports.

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

Offline computation makes no RPCs and cannot establish activation, registration or current authority. Use `prepareSingleKeyGasPayment` to check live state before signing. Conflicting inputs, a zero ID, invalid lengths and unrecognized key formats raise errors. The resolver never falls back to another address template.

### Quote public key storage

When a trusted gateway supports `invokescript`, enable `batchSigningReads` at discovery. For known schemes, `chain.quoteRegisterKeyFee(schemeId, publicKey)` reads the live price and registry entry in one request. Pass the raw public key without a tag. With no key this estimates a new row. A matching registered key has no extra key storage charge. Account creation and other fees still apply.

### Protocol primitives

- **Optional Track A (registration-free witness)**: `nativeUnifiedScript(keyHash(schemeId, pk))` (39 B `CheckSigGeneric` script with unified `C = SHA256(U8(schemeId) || pk)`),
  `nativeUnifiedAddress(schemeId, pk)`, `nativeUnifiedInvocation(schemeId, pk, sig)`, and `nativeDigest(networkMagic, rawTxHash, schemeId)` (37 B preimage).
- **Track B (SmartAccount Proxy & NeoVM Builders)**: Fixed 60 B `proxyScript(accountId)` calling `SmartAccount.verify(accountId, proofBlob)` (`0x00` single, `0x01` bootstrap, `0x02` bitmask M-of-N threshold, `0x03` dual-mode scoped delegation, `0x04` direct M-of-N threshold genesis) in `TriggerType.Verification`, 70 B `bootstrapPrefixScript(accountId, trailingScript?)`, `contractCallScript`, `buildLegacyAccountMigrationScript`, all 12 state-changing invocation builders (`registerKeyScript` .. `finalizeRecoveryScript`), `thresholdGenesisAccountId` / `buildThresholdBootstrapProof` / `parseThresholdBootstrapProof`, `estimateTimelockWindow`, `normalizeLowSEcdsa`, `txDigest` (101 B `NeoSA/Tx`), `adminDigest` (`NeoSA/Admin`: `rotateDigest`, `proposeThresholdDigest`, `cancelThresholdDigest`, `grantSessionDigest`, `revokeSessionDigest`, `revokeAllSessionsDigest`, `setGuardiansDigest`, `cancelRecoveryDigest`), `guardianDigest` (108 B `NeoSA/Guardian`: `initiateRecoveryDigest`), `buildSessionSigner`, and `messageDigest` (134 B `NeoSA/Msg` for `verifyMessage`).
- **Post-Quantum Keystore (`nep-pq-keystore` v1)**: `mnemonicToRootSeed` (2,048-word BIP-39 & SHA-256 checksum verified), `derivePqSeedXi`, `expandSlhDsa128sSeed`, `encryptPqKeystore`, `decryptPqKeystore`, `createRefPqKeystore`, `createWatchOnlyPqKeystore`, `validateKeystoreHeader`, `verifyKeystoreAddressBinding`, `validateNep6PqAccountEntry`, `assertNotNep2ForPq`, and `toNeoAddress` / `fromNeoAddress`.
- **On-chain Discovery & PQ Completeness**: `discoverAccount(rpc, trust)` checks `assertManifest` (23 methods / 13 events, `abiVersion = 1`, `profileParameterDigest = 66d442ce...`), and `getProtocolInfo()` (10-element tuple with 7 to 255 entries in `schemeStatuses`). Refresh `storagePrice` for each quote. If the method is unavailable or a gateway reports `activationHeight = -1`, stop SmartAccount operations. Check Track A independently.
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
