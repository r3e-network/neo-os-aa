const assert = require('node:assert/strict');
const test = require('node:test');
const { p256 } = require('@noble/curves/nist.js');
const sdk = require('../src');

test('package root and ./native expose the same immutable API', () => {
  const explicit = require('../src/native/smartAccount.js');
  assert.equal(sdk, explicit);
  assert.equal(Object.isFrozen(sdk), true);
  assert.equal(sdk.PROTOCOL_VERSION, 1);
  assert.equal(sdk.ABI_VERSION, 1);
  assert.equal(sdk.RECORD_SCHEMA_VERSION, 1);
  assert.equal(sdk.THRESHOLD_DELAY_BLOCKS, 40320);
  assert.equal(sdk.THRESHOLD_WINDOW_BLOCKS, 40320);
  assert.equal(sdk.THRESHOLD_ROSTER_MAX, 10);
  assert.equal(sdk.NativeSmartAccountClient, undefined);
  assert.equal(sdk.encodeOperation, undefined);
});

test('bootstrapPrefixScript accepts empty or arbitrary Neo N3 trailing calls', () => {
  const accountId = new Uint8Array(20).fill(0x31);
  const bare = sdk.bootstrapPrefixScript(accountId);
  assert.equal(bare.length, 70);
  const transferCall = Uint8Array.of(0x41, 0x62, 0x7d, 0x5b, 0x52);
  const composite = sdk.bootstrapPrefixScript(accountId, transferCall);
  assert.equal(composite.length, 75);
  assert.deepEqual(composite.subarray(0, 70), bare);
  assert.deepEqual(composite.subarray(70), transferCall);
});

test('buildThresholdProof encodes compact bitmask sorted by roster and rejects duplicates or out-of-roster signers', () => {
  const sigA = new Uint8Array(64).fill(0xaa);
  const sigB = new Uint8Array(64).fill(0xbb);
  const khA = new Uint8Array(32).fill(0x10);
  const khB = new Uint8Array(32).fill(0x20);
  const khOther = new Uint8Array(32).fill(0x30);
  const roster = [khA, khB];
  assert.throws(() => sdk.buildThresholdProof([], roster), /1\.\.2/);
  assert.throws(() => sdk.buildThresholdProof([
    { keyHash: khA, schemeId: 1, signature: sigA },
    { keyHash: khA, schemeId: 1, signature: sigA },
  ], roster), /duplicate signer keyHash/);
  assert.throws(() => sdk.buildThresholdProof([
    { keyHash: khOther, schemeId: 1, signature: sigA },
  ], roster), /not in committed roster/);

  const blob = sdk.buildThresholdProof([
    { keyHash: khB, schemeId: 1, signature: sigB },
    { keyHash: khA, schemeId: 1, signature: sigA },
  ], roster);
  assert.equal(blob.length, 3 + 64 + 64);
  const map = new Map([
    [sdk.toHex(khA), 1],
    [sdk.toHex(khB), 1],
  ]);
  const parsed = sdk.parseThresholdProof(blob, roster, map);
  assert.equal(parsed.signerMask, 0b11);
  assert.deepEqual(parsed.entries.map((e) => e.bitIndex), [0, 1]);
  assert.deepEqual(parsed.entries[0].signature, sigA);
  assert.deepEqual(parsed.entries[1].signature, sigB);
});

test('checkPqQuorumCompleteness catches classical quorum bypass and supports single-key PQ vs ECDSA', () => {
  const pqKh = new Uint8Array(32).fill(0x44);
  const ecKh1 = new Uint8Array(32).fill(0x11);
  const ecKh2 = new Uint8Array(32).fill(0x22);
  const schemes = new Map([
    [sdk.toHex(pqKh), 4],
    [sdk.toHex(ecKh1), 1],
    [sdk.toHex(ecKh2), 2],
  ]);

  assert.equal(sdk.checkPqQuorumCompleteness({
    exists: true, custodySchemeId: 1, custodyKeyHash: ecKh1, mode: 0, epoch: 1n, rosterGen: 0n, thresholdM: 0, members: [],
  }, schemes).pqProtected, false);

  assert.equal(sdk.checkPqQuorumCompleteness({
    exists: true, custodySchemeId: 4, custodyKeyHash: pqKh, mode: 0, epoch: 1n, rosterGen: 0n, thresholdM: 0, members: [],
  }, schemes).pqProtected, true);

  // 2-of-3 with 2 classical ECDSA keys: NOT PQ-protected because ECDSA+ECDSA satisfies M=2
  const vulnerable = sdk.checkPqQuorumCompleteness({
    exists: true, custodySchemeId: 4, custodyKeyHash: pqKh, mode: 1, epoch: 2n, rosterGen: 1n,
    thresholdM: 2, members: [ecKh1, ecKh2, pqKh],
  }, schemes);
  assert.equal(vulnerable.pqProtected, false);
  assert.equal(vulnerable.classicCount, 2);

  // 3-of-3 with 2 classical ECDSA keys + 1 ML-DSA: PQ-protected because all 3 must sign
  const enforced = sdk.checkPqQuorumCompleteness({
    ...vulnerable,
    exists: true, custodySchemeId: 4, custodyKeyHash: pqKh, mode: 1, epoch: 2n, rosterGen: 1n,
    thresholdM: 3, members: [ecKh1, ecKh2, pqKh],
  }, schemes);
  assert.equal(enforced.pqProtected, true);
});

test('post-rotation backup record and off-chain login challenge exclude secret material and bind full epoch context', () => {
  const pk = p256.getPublicKey(new Uint8Array(32).fill(0x05));
  const kh = sdk.keyHash(1, pk);
  const accountId = sdk.accountIdFromKeyHash(kh);
  const addr = sdk.proxyAddress(accountId);
  const backup = sdk.createPostRotationBackupRecord({
    accountId,
    receivingAddress: addr,
    schemeId: 1,
    keyHash: kh,
    networkMagic: 894710606,
    epoch: 3n,
  });
  assert.equal(backup.schema, 'neo-sa-backup/v1');
  assert.equal(backup.receivingAddress, sdk.toDisplayHash160(addr));
  assert.equal(backup.epoch, '3');

  const c1 = sdk.buildOffchainLoginChallenge({
    networkMagic: 894710606, accountId, epoch: 3n, rosterGen: 1n, domain: 'app.neo.org', nonce: 'n-1',
  });
  const c2 = sdk.buildOffchainLoginChallenge({
    networkMagic: 894710606, accountId, epoch: 4n, rosterGen: 1n, domain: 'app.neo.org', nonce: 'n-1',
  });
  assert.notDeepEqual(c1.challengeHash, c2.challengeHash);
});
