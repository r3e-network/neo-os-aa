const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
const test = require('node:test');
const { falcon1024padded } = require('@noble/post-quantum/falcon.js');
const sdk = require('../src');
const profile = require('../../../protocol/profile.json');

test('Iara exposes a single ABI and binds the nine baseline descriptors to the profile', () => {
  assert.equal(sdk.PREFERRED_PQC_SCHEME_ID, 9);
  assert.equal(sdk.PREFERRED_PQC_SCHEME_ID, profile.preferredPqcSchemeId);
  assert.deepEqual(Object.values(sdk.SCHEMES).map(row => ({
    ...row, verificationCpuUnits: row.verificationCpuUnits === null ? null : Number(row.verificationCpuUnits),
  })), profile.scheme);
  assert.deepEqual(Object.values(sdk.SCHEMES).filter(s => s.launchStatus === 'Active').map(s => s.id),
    [1, 2, 3, 4, 8, 9]);
  assert.deepEqual(sdk.METHODS.filter(([name]) => name.includes('FeePlan')).map(([name]) => name),
    ['getFeePlan', 'hasUsedFeePlan', 'revokeFeePlan', 'setFeePlan']);
  assert.equal(sdk.METHODS.length, 27);
  for (const [id, opening, payment] of [[3, 66745, 161], [8, 352, 265], [9, 3142, 1348]]) {
    assert.equal(sdk.isPostQuantumScheme(id), true);
    const sizes = sdk.measureSingleKeyWitnesses(id);
    assert.equal(sizes.opening.witnessBytes, opening);
    assert.equal(sizes.payment.witnessBytes, payment);
    assert.throws(() => sdk.createSchemeRegistry([{ ...sdk.SCHEMES[id], keyBytes: 33 }]), /baseline/);
    assert.throws(() => sdk.createSchemeRegistry([{ ...sdk.SCHEMES[id], name: 'other' }]), /baseline/);
  }
});

test('Falcon-padded-1024 derives 48 bytes, signs and verifies through the selected provider', async () => {
  const mnemonic = 'zoo '.repeat(23) + 'vote';
  const xi = sdk.derivePqSeedXi(sdk.mnemonicToRootSeed(mnemonic, ''), 9);
  assert.equal(sdk.toHex(xi), 'e2c543e60bdeb45e57db19e053fc485527e42f4d8e546016d8fcb4eee235daf7');
  const seed = sdk.expandFalcon1024Seed(xi);
  assert.equal(sdk.toHex(seed),
    '2cb3536c1955d44b0d780d3a67f59d2fada02314173d0120aaa3dc7df09771afcaa963ee74a2bc6898450b029ce4f441');
  assert.throws(() => sdk.expandFalcon1024Seed(seed), /32/);
  assert.equal(sdk.assessMnemonicEntropy(mnemonic).targetSchemeId, 9);
  assert.equal(sdk.assessMnemonicEntropy(sdk.entropyToMnemonic(new Uint8Array(24))).meetsCategoryFloor, false);
  assert.equal(sdk.assessMnemonicEntropy(mnemonic).meetsCategoryFloor, true);
  const { publicKey, secretKey } = falcon1024padded.keygen(seed);
  assert.equal(createHash('sha256').update(publicKey).digest('hex'),
    'b0af4a859b9f6c6497340cf0c05cb669670f9867fa4a3f1f291eed3a7bc13511');
  assert.equal(secretKey.length, sdk.EXPANDED_SECRET_KEY_BYTES[9]);
  const rawTxHash = new Uint8Array(32).fill(9);
  const keyHash = sdk.keyHash(9, publicKey);
  const accountId = sdk.accountIdFromKeyHash(keyHash);
  const info = { networkMagic: 860833102, genesisHash: 'test-network', activationHeight: 8, schemeStatuses: { 9: 1 } };
  const chain = {
    ...info, schemes: () => sdk.SCHEMES, getHeight: async () => 9, getProtocolInfo: async () => info,
    getAccount: async () => ({ exists: false }), getAccountAddress: async () => sdk.proxyAddress(accountId),
  };
  const first = await sdk.prepareSingleKeyTransaction(chain, { initialPublicKey: sdk.encodeTaggedPublicKey(9, publicKey) });
  const digest = sdk.txDigest(chain.networkMagic, accountId, 0n, 0n, rawTxHash);
  assert.deepEqual(first.signingDigest(rawTxHash), digest);
  const sig = falcon1024padded.sign(digest, secretKey);
  const verify = provider => sdk.verifySignature(9, digest, sig, publicKey, { verifiers: { 9: provider } });
  assert.throws(() => verify(undefined), /no local verifier/);
  assert.equal(verify(async () => false), false);
  const provider = (signature, message, key) => falcon1024padded.verify(signature, message, key);
  assert.equal(verify(provider), true);
  const opening = sdk.parseBootstrapProof(sdk.buildBootstrapProof(9, publicKey, sig));
  assert.equal(opening.schemeId, 9);
  assert.deepEqual(opening.signature, sig);
  const adapters = { verifiers: { 9: provider } };
  assert.throws(() => first.buildInvocation(rawTxHash, sig), /no local verifier/);
  assert.deepEqual(first.buildInvocation(rawTxHash, sig, adapters),
    sdk.smartAccountInvocation(sdk.buildBootstrapProof(9, publicKey, sig)));
  const later = await sdk.prepareSingleKeyTransaction({
    ...chain,
    getAccount: async () => ({ exists: true, mode: 0, custodySchemeId: 9, custodyKeyHash: keyHash, epoch: 1n, rosterGen: 0n }),
    getKey: async () => ({ keyHash, publicKey, schemeId: 9 }),
  }, { accountId, script: Uint8Array.of(0x11) });
  assert.deepEqual(first.verificationScript, later.verificationScript);
  assert.throws(() => later.buildInvocation(rawTxHash, sig, adapters), /invalid transaction signature/);
  const paymentSig = falcon1024padded.sign(later.signingDigest(rawTxHash), secretKey);
  assert.deepEqual(later.buildInvocation(rawTxHash, paymentSig, adapters),
    sdk.smartAccountInvocation(sdk.buildSingleProof(paymentSig, 9)));
  secretKey.fill(0);
  digest[0] ^= 1;
  assert.equal(verify(provider), false);
  const backup = await sdk.encryptPqKeystore({
    schemeId: 9, mode: 'seed', secretBytes: xi, password: mnemonic, params: sdk.ARGON2ID_PROFILES.minimum,
  });
  assert.deepEqual((await sdk.decryptPqKeystore(backup, mnemonic)).secretBytes, xi);
});

test('SQIsign accepts expanded secrets and rejects mnemonic and seed records', async () => {
  assert.throws(() => sdk.derivePqSeedXi(new Uint8Array(64), 8), /SQIsign/);
  assert.throws(() => sdk.assessMnemonicEntropy('zoo '.repeat(23) + 'vote', 8), /SQIsign/);
  const params = { schemeId: 8, password: 'test vector', params: sdk.ARGON2ID_PROFILES.minimum };
  await assert.rejects(sdk.encryptPqKeystore({ ...params, mode: 'seed', secretBytes: new Uint8Array(32) }), /SQIsign/);
  await assert.rejects(sdk.encryptPqKeystore({ ...params, mode: 'sk', secretBytes: new Uint8Array(269) }), /270/);
  const sk = new Uint8Array(270).fill(8);
  const record = await sdk.encryptPqKeystore({ ...params, mode: 'sk', secretBytes: sk });
  assert.deepEqual((await sdk.decryptPqKeystore(record, params.password)).secretBytes, sk);
  record.payload.mode = 'seed';
  assert.throws(() => sdk.validateKeystoreHeader(record), /SQIsign/);
});

test('a pending or non-Boolean verifier result cannot authorize a signature', () => {
  for (const [id, adapter] of [[1, 'verifyEcdsa'], [4, 'verifyMlDsa65'], [7, 'verifySlhDsa128s']]) {
    const signature = new Uint8Array(sdk.SCHEMES[id].signatureBytes);
    const key = new Uint8Array(sdk.SCHEMES[id].keyBytes);
    for (const fn of [async () => false, () => 'false']) {
      assert.equal(sdk.verifySignature(id, new Uint8Array(32), signature, key, { [adapter]: fn }), false);
    }
  }
});
