const test = require('node:test');
const assert = require('node:assert/strict');
const { readFile } = require('node:fs/promises');
const { join } = require('node:path');
const { p256 } = require('@noble/curves/nist.js');
const { ml_dsa65 } = require('@noble/post-quantum/ml-dsa.js');
const sdk = require('../src');
const root = sdk.mnemonicToRootSeed('zoo '.repeat(23) + 'vote', '');
const fromSeed = (seed) => {
  const pair = ml_dsa65.keygen(seed);
  pair.secretKey.fill(0);
  return pair.publicKey;
};
const secret = Uint8Array.from({ length: 32 }, (_, i) => i + 1);
const daily = p256.getPublicKey(secret);
const expected = '6193e53011a1f0b911316ce808012fe29941de846c2bb7e8c4b5984d08a00b81';
const id = sdk.fromHex(expected.slice(0, 40), 20);
const address = sdk.proxyAddress(id);
const hash = sdk.keyHash(1, daily);
const info = { networkMagic: 860833102, genesisHash: 'test-network', activationHeight: 8, schemeStatuses: { 1: 1, 2: 1, 4: 1 } };
function network(overrides = {}) {
  return {
    ...info, schemes: () => sdk.SCHEMES, getHeight: async () => 9, getProtocolInfo: async () => info,
    getAccount: async () => ({ exists: false }), getAccountAddress: async (account) => sdk.proxyAddress(account),
    ...overrides,
  };
}

test('one offline identity gives the exact opening, restored and payment script', async () => {
  for (const sid of [1, 2, 4]) {
    const key = sid === 4 ? fromSeed(new Uint8Array(32)) : daily;
    const initialPublicKey = sdk.encodeTaggedPublicKey(sid, key);
    const accountId = sdk.accountIdFromKeyHash(sdk.keyHash(sid, key));
    const resolved = sdk.resolveAccountIdentity({ initialPublicKey });
    const saved = sdk.resolveAccountIdentity({ accountId });
    assert.deepEqual(resolved, saved);
    assert.equal(resolved.verificationScript.length, 60);
    assert.equal(sdk.proxyScript(resolved.accountId).length, 60);
    const plan = await sdk.prepareSingleKeyTransaction(network(), { initialPublicKey });
    for (const field of ['accountId', 'receivingAddress', 'verificationScript']) {
      assert.deepEqual(resolved[field], plan[field]);
    }
    accountId.fill(0);
    initialPublicKey.fill(0);
    assert.deepEqual(saved, resolved);
    assert.deepEqual(saved.verificationScript, sdk.proxyScript(saved.accountId));
    assert.deepEqual(saved.receivingAddress, sdk.proxyAddress(saved.accountId));
  }
  const threshold = sdk.thresholdGenesisAccountId(2, [hash, sdk.keyHash(4, fromSeed(new Uint8Array(32)))]);
  assert.deepEqual(sdk.resolveAccountIdentity({ accountId: threshold }).verificationScript, sdk.proxyScript(threshold));
});

test('offline identity requires an unambiguous nonzero ID or one tagged key', () => {
  const initialPublicKey = sdk.encodeTaggedPublicKey(1, daily);
  for (const input of [null, undefined, {}, { initialPublicKey, accountId: id }, { accountId: new Uint8Array(20) },
    { accountId: address.subarray(1) }, { initialPublicKey: initialPublicKey.subarray(0, -1) },
    { initialPublicKey: Uint8Array.of(5) }, { initialPublicKey: Uint8Array.of(255) }]) {
    assert.throws(() => sdk.resolveAccountIdentity(input), /SmartAccount:/);
  }
});

test('tagged key is the existing commitment input and carries an explicit algorithm', () => {
  for (const sid of [1, 2, 4]) {
    const pk = sid === 4 ? fromSeed(new Uint8Array(32)) : daily;
    const tagged = sdk.encodeTaggedPublicKey(sid, pk);
    assert.deepEqual(tagged, Uint8Array.of(sid, ...pk));
    const parsed = sdk.decodeTaggedPublicKey(tagged);
    tagged.fill(0);
    assert.deepEqual(parsed, { schemeId: sid, publicKey: pk });
  }
  for (const malformed of [null, daily, new Uint8Array(), Uint8Array.of(0), Uint8Array.of(5), Uint8Array.of(255), new Uint8Array(35).fill(1)]) {
    assert.throws(() => sdk.decodeTaggedPublicKey(malformed));
  }
  assert.throws(() => sdk.encodeTaggedPublicKey(5, daily));
  assert.throws(() => sdk.encodeTaggedPublicKey(4, daily));
  const baseline = { ...sdk.SCHEMES[4] };
  assert.equal(sdk.createSchemeRegistry([baseline])[4].keyBytes, 1952);
  assert.throws(() => sdk.createSchemeRegistry([{ ...baseline, keyBytes: 33 }]), /baseline/);
  assert.throws(() => sdk.encodeTaggedPublicKey(257, daily), /integer/);
  for (const invalid of [
    null, { ...baseline, name: '' }, { ...baseline, keyBytes: null },
    { ...baseline, keyBytes: 0 }, { ...baseline, id: 8, launchStatus: 'Active', verificationCpuUnits: null },
  ]) assert.throws(() => sdk.createSchemeRegistry([invalid]));
});

test('identity vector, account isolation, local provider lifetime and non-secret output', () => {
  let temporary;
  const before = root.slice();
  const identity = sdk.deriveAccountIdentity(root, (seed) => { temporary = seed; return fromSeed(seed); });
  assert.equal(sdk.toHex(identity.keyHash), expected);
  assert.deepEqual(identity.accountId, id);
  assert.equal(sdk.toHex(identity.receivingAddress), '76796aae2fa2987775ba13dec45c6bea838f605a');
  assert.equal(identity.taggedPublicKey[0], 4);
  assert.deepEqual(Object.keys(identity).sort(), ['account', 'accountId', 'keyHash', 'profile', 'receivingAddress', 'taggedPublicKey']);
  assert.equal(identity.profile, 'neo-sa-origin/v1');
  assert.equal(identity.account, 0);
  assert.notDeepEqual(sdk.deriveAccountIdentity(root, fromSeed, 1).accountId, id);
  assert.notDeepEqual(sdk.deriveAccountIdentity(new Uint8Array(64), fromSeed).accountId, id);
  assert.throws(() => sdk.deriveAccountIdentity(root, () => daily));
  assert.throws(() => sdk.deriveAccountIdentity(root, fromSeed, -1));
  assert.throws(() => sdk.deriveAccountIdentity(root, (seed) => { temporary = seed; throw Error('provider'); }), /provider/);
  assert.ok(temporary.every(byte => byte === 0));
  assert.deepEqual(root, before);
  const kp = ml_dsa65.keygen(sdk.derivePqSeedXi(root, 4, 0, 0xffffffff));
  const digest = sdk.txDigest(info.networkMagic, id, 0n, 0n, hash);
  const proof = sdk.buildBootstrapProof(4, kp.publicKey, ml_dsa65.sign(digest, kp.secretKey));
  kp.secretKey.fill(0);
  const parsed = sdk.parseBootstrapProof(proof);
  assert.ok(ml_dsa65.verify(parsed.signature, digest, parsed.publicKey));
  assert.deepEqual(sdk.encodeTaggedPublicKey(parsed.schemeId, parsed.publicKey), identity.taggedPublicKey);
  assert.throws(() => sdk.buildBootstrapProof(5, daily, new Uint8Array(64)));
  for (const bad of [proof.subarray(1), proof.subarray(0, -1), Uint8Array.of(1, 5, 0)]) {
    assert.throws(() => sdk.parseBootstrapProof(bad));
  }
  const dailySig = p256.sign(sdk.txDigest(info.networkMagic, id, 2n, 0n, hash), secret, { prehash: false });
  const ownerProof = sdk.buildSingleProof(dailySig);
  assert.deepEqual(sdk.parseSingleProof(ownerProof, 64).signature, dailySig);
  assert.throws(() => sdk.parseSingleProof(proof));
  assert.throws(() => sdk.parseSingleProof(ownerProof, 3309));
});

test('an explicitly permitted first GAS payment and a post-rotation payment share one ID and one signing read', async () => {
  const { taggedPublicKey: origin } = sdk.deriveAccountIdentity(root, fromSeed);
  const recipient = new Uint8Array(20).fill(2);
  const amount = 100_000_000n;
  const request = { accountId: id.slice(), recipient: recipient.slice(), amount, openIfMissing: origin.slice() };
  let reads = 0;
  const snapshot = { info, height: 7, address, state: { exists: false }, key: null };
  const chain = network({ getSigningSnapshot: async account => {
    reads++;
    assert.deepEqual(account, id);
    return snapshot;
  } });
  const pending = sdk.prepareSingleKeyGasPayment(chain, request);
  request.accountId.fill(0);
  request.openIfMissing.fill(0);
  request.recipient.fill(0);
  const first = await pending;
  assert.equal(first.opensAccount, true);
  assert.equal(reads, 1);
  const explicit = { initialPublicKey: origin, recipient, amount };
  const old = await sdk.prepareSingleKeyGasPayment(network(), explicit);
  assert.deepEqual(first.script, old.script);
  assert.deepEqual(first.buildNetworkFeeInvocation(), old.buildNetworkFeeInvocation());
  assert.deepEqual(first.signingDigest(hash), old.signingDigest(hash));
  first.taggedPublicKey.fill(0);
  first.getPaymentIntent().initialPublicKey.fill(0);
  first.getPaymentIntent().recipient.fill(0);
  assert.deepEqual(first.getPaymentIntent(), explicit);
  assert.deepEqual(old.getPaymentIntent(), explicit);

  snapshot.state = { exists: true, mode: 0, custodySchemeId: 1, custodyKeyHash: hash, epoch: 2n, rosterGen: 0n };
  snapshot.key = { schemeId: 1, publicKey: daily, keyHash: hash };
  snapshot.info = { ...info, schemeStatuses: { 1: 1, 4: 0 } };
  const current = { accountId: id, recipient, amount };
  const later = await sdk.prepareSingleKeyGasPayment(chain, { ...current, openIfMissing: origin });
  assert.equal(reads, 2);
  assert.equal(later.opensAccount, false);
  assert.equal(later.schemeId, 1);
  assert.deepEqual(later.receivingAddress, first.receivingAddress);
  const registered = await sdk.prepareSingleKeyGasPayment(chain, current);
  assert.deepEqual(later.script, registered.script);
  assert.deepEqual(later.buildNetworkFeeInvocation(), registered.buildNetworkFeeInvocation());
  assert.deepEqual(later.signingDigest(hash), sdk.txDigest(info.networkMagic, id, 2n, 0n, hash));
  later.accountId.fill(0);
  later.getPaymentIntent().accountId.fill(0);
  assert.deepEqual(later.getPaymentIntent(), current);
});

test('conditional GAS opening requires a matching ID, a definite absence and an active scheme', async () => {
  const origin = sdk.deriveAccountIdentity(root, fromSeed).taggedPublicKey;
  const payment = { accountId: id, recipient: new Uint8Array(20).fill(3), amount: 1n, openIfMissing: origin };
  const plan = (client, changes = {}) => sdk.prepareSingleKeyGasPayment(client, { ...payment, ...changes });
  let reads = 0;
  const chain = network({ getAccount: async () => { reads++; return { exists: false }; } });
  for (const changes of [
    { accountId: undefined }, { initialPublicKey: origin }, { initialPublicKey: origin, accountId: undefined },
    { accountId: hash.slice(0,20) }, { openIfMissing: null }, { openIfMissing: true },
    { openIfMissing: origin.slice(0,-1) }, { script: Uint8Array.of(1) },
  ]) await assert.rejects(plan(chain, changes));
  assert.equal(reads, 0);
  await assert.rejects(plan(chain, { openIfMissing: undefined }), /existing single-key/);
  assert.equal((await plan(chain)).opensAccount, true);
  for (const state of [{}, { exists: null }, { exists: true, mode: 1 }])
    await assert.rejects(plan(network({ getAccount: async () => state })), /existing single-key/);
  await assert.rejects(plan(network({ getAccount: async () => { throw Error('lookup unavailable'); } })), /lookup unavailable/);
  await assert.rejects(plan(network({ getHeight: async () => 6 })), /not active/);
  await assert.rejects(plan(network({ getProtocolInfo: async () => ({ ...info, schemeStatuses: { 4: 2 } }) })), /Active/);
});

test('first use registers one tagged key, later payments follow live custody at the same proxy', async () => {
  const pair = ml_dsa65.keygen(sdk.derivePqSeedXi(root, 4, 0, 0));
  const initialPublicKey = sdk.encodeTaggedPublicKey(4, pair.publicKey);
  const accountId = sdk.accountIdFromKeyHash(sdk.keyHash(4, pair.publicKey));
  const script = Uint8Array.of(0x11);
  const verify = { verifyMlDsa65: (sig, msg, pk) => ml_dsa65.verify(sig, msg, pk) };
  const opening = await sdk.prepareSingleKeyTransaction(network(), { initialPublicKey, script });
  assert.deepEqual(opening.accountId, accountId);
  assert.deepEqual(opening.script, sdk.bootstrapPrefixScript(accountId, script));
  assert.deepEqual(opening.verificationScript, sdk.proxyScript(accountId));
  assert.deepEqual(opening.receivingAddress, sdk.proxyAddress(accountId));
  assert.equal(opening.schemeId, 4);
  const recipient = sdk.proxyAddress(new Uint8Array(20).fill(2));
  const intent = { initialPublicKey, recipient: recipient.slice(), amount: 100_000_000n };
  const pending = sdk.prepareSingleKeyGasPayment(network(), intent);
  intent.recipient.fill(0);
  const firstPayment = await pending;
  const gas = '0x' + require('@cityofzion/neon-js').CONST.NATIVE_CONTRACT_HASH.GasToken;
  const transfer = sdk.contractCallScript(gas, 'transfer', [opening.receivingAddress, recipient, intent.amount, null],
    15, Uint8Array.of(0x39));
  assert.deepEqual(firstPayment.script, sdk.bootstrapPrefixScript(accountId, transfer));
  const inputs = { balance: 200_000_000n, systemFee: 10_000_000n, networkFee: 12_000_000n, maxFee: 25_000_000n };
  assert.deepEqual(firstPayment.checkBudget(inputs), { totalFee: 22_000_000n, totalDebit: 122_000_000n, remaining: 78_000_000n });
  assert.equal(firstPayment.checkBudget({ ...inputs, balance: 122_000_000n, maxFee: 22_000_000n }).remaining, 0n);
  for (const patch of [{ balance: 121_999_999n }, { balance: -1n }, { maxFee: 21_999_999n },
    { systemFee: 0n }, { networkFee: -1n }, { networkFee: 1 }, { maxFee: undefined }, { maxFee: 1n << 63n },
    { systemFee: (1n << 63n) - 1n, maxFee: (1n << 63n) - 1n }]) {
    assert.throws(() => firstPayment.checkBudget({ ...inputs, ...patch }));
  }
  for (const patch of [{ amount: 0n }, { amount: -1n }, { amount: 1 }, { amount: 1n << 255n },
    { recipient: opening.receivingAddress }, { recipient: new Uint8Array(20) }, { recipient: hash },
    { accountId }, { initialPublicKey: undefined }, { script }]) {
    await assert.rejects(sdk.prepareSingleKeyGasPayment(network(), { ...intent, recipient, ...patch }));
  }
  const digest = sdk.txDigest(info.networkMagic, accountId, 0n, 0n, hash);
  assert.deepEqual(opening.signingDigest(hash), digest);
  const sig = ml_dsa65.sign(digest, pair.secretKey);
  const first = opening.buildInvocation(hash, sig, verify);
  assert.equal(first.length, 5266);
  const draft = opening.buildNetworkFeeInvocation();
  assert.deepEqual(draft, sdk.smartAccountInvocation(sdk.buildBootstrapProof(4, pair.publicKey, new Uint8Array(3309))));
  assert.equal(draft.length, first.length);
  draft.fill(0xff);
  assert.notDeepEqual(opening.buildNetworkFeeInvocation(), draft);
  assert.throws(() => opening.buildInvocation(hash, new Uint8Array(3309), verify), /invalid transaction signature/);
  assert.deepEqual(first, sdk.smartAccountInvocation(sdk.buildBootstrapProof(4, pair.publicKey, sig)));
  const empty = await sdk.prepareSingleKeyTransaction(network(), { initialPublicKey: sdk.encodeTaggedPublicKey(1, daily) });
  assert.deepEqual(empty.script, sdk.bootstrapPrefixScript(hash.slice(0, 20)));
  for (const [sid, pk, epoch, gen] of [[4, pair.publicKey, 1n, 0n], [1, daily, 3n, 2n]]) {
    const kh = sdk.keyHash(sid, pk);
    const chain = network({
      getAccount: async (value) => {
        assert.deepEqual(value, accountId);
        return { exists: true, mode: 0, custodySchemeId: sid, custodyKeyHash: kh, epoch, rosterGen: gen };
      },
      getKey: async (value) => {
        assert.deepEqual(value, kh);
        return { keyHash: kh, publicKey: pk, schemeId: sid };
      },
      getProtocolInfo: async () => ({ ...info, schemeStatuses: { 1: 1, 4: 2 } }),
    });
    const later = await sdk.prepareSingleKeyGasPayment(chain, { accountId, recipient, amount: intent.amount });
    assert.equal(later.schemeId, sid);
    assert.deepEqual(later.script, transfer);
    const plan = await sdk.prepareSingleKeyTransaction(chain, { accountId, script });
    assert.deepEqual(plan.taggedPublicKey, sdk.encodeTaggedPublicKey(sid, pk));
    assert.equal(plan.schemeId, sid);
    assert.deepEqual(plan.script, script);
    assert.deepEqual(plan.receivingAddress, opening.receivingAddress);
    assert.deepEqual(plan.verificationScript, opening.verificationScript);
    const message = sdk.txDigest(info.networkMagic, accountId, epoch, gen, hash);
    plan.accountId.fill(0);
    plan.taggedPublicKey.fill(0);
    assert.deepEqual(plan.signingDigest(hash), message);
    const signature = sid === 4 ? ml_dsa65.sign(message, pair.secretKey) : p256.sign(message, secret, { prehash: false });
    const invocation = plan.buildInvocation(hash, signature, verify);
    assert.equal(invocation.length, sid === 4 ? 3313 : 67);
    const quote = plan.buildNetworkFeeInvocation();
    assert.equal(quote.length, invocation.length);
    assert.deepEqual(quote, sdk.smartAccountInvocation(new Uint8Array(signature.length + 1)));
    assert.deepEqual(invocation, sdk.smartAccountInvocation(Uint8Array.of(0, ...signature)));
    assert.throws(() => plan.buildInvocation(new Uint8Array(32), signature, verify), /signature/);
  }
  pair.secretKey.fill(0);
});

test('single-key plans require exclusive inputs, consistent live records and an eligible scheme', async () => {
  const initialPublicKey = sdk.encodeTaggedPublicKey(1, daily);
  const script = Uint8Array.of(0x11);
  const state = { exists: true, mode: 0, custodySchemeId: 1, custodyKeyHash: hash, epoch: 1n, rosterGen: 0n };
  const key = { keyHash: hash, schemeId: 1, publicKey: daily };
  const plan = (input, overrides = {}) => sdk.prepareSingleKeyTransaction(network({
    getAccount: async () => state, getKey: async () => key, ...overrides,
  }), input);
  const payment = { accountId: id, script };
  for (const bad of [{}, { ...payment, initialPublicKey }, { accountId: id }, { accountId: id, script: new Uint8Array() },
    { initialPublicKey, script: 'bad' }, { initialPublicKey: id }, { accountId: new Uint8Array(20), script }])
    await assert.rejects(plan(bad));
  await assert.rejects(plan({ initialPublicKey }), /exists/);
  await assert.rejects(plan({ initialPublicKey }, { getAccount: async () => ({ exists: false }),
    getProtocolInfo: async () => ({ ...info, schemeStatuses: { 1: 2 } }) }), /Active/);
  for (const bad of [{ exists: false }, { ...state, mode: 1 }, { ...state, epoch: 0n }, { ...state, custodySchemeId: 2 }])
    await assert.rejects(plan(payment, { getAccount: async () => bad }));
  for (const bad of [null, { ...key, keyHash: new Uint8Array(32) }, { ...key, publicKey: p256.getPublicKey(new Uint8Array(32).fill(2)) }])
    await assert.rejects(plan(payment, { getKey: async () => bad }));
  for (const change of [{ schemeStatuses: { 1: 0 } }, { genesisHash: 'wrong' }, { activationHeight: 11 }])
    await assert.rejects(plan(payment, { getProtocolInfo: async () => ({ ...info, ...change }) }));
  await assert.rejects(plan(payment, { getAccountAddress: async () => id }), /address/);
  await assert.rejects(plan(payment, { getKey: async () => { throw Error('offline'); } }), /offline/);
});

test('activation binds the same address to distinct daily schemes and matches existing native calls', async () => {
  const origin = sdk.deriveAccountIdentity(root, fromSeed);
  const pq = ml_dsa65.keygen(sdk.derivePqSeedXi(root, 4, 0, 0));
  const adapters = { verifyMlDsa65: (sig, msg, pk) => ml_dsa65.verify(sig, msg, pk) };
  for (const [sid, pk] of [[1, daily], [4, pq.publicKey]]) {
    const target = sdk.encodeTaggedPublicKey(sid, pk);
    const plan = await sdk.prepareIdentityActivation(network(), origin.taggedPublicKey, target, 12);
    assert.deepEqual(plan.verificationScript, sdk.resolveAccountIdentity({ accountId: origin.accountId }).verificationScript);
    const kh = sdk.keyHash(sid, pk);
    const digest = sdk.rotateDigest(info.networkMagic, id, 1n, 0n, sid, kh, 12);
    assert.deepEqual(plan.rotationDigest, digest);
    assert.deepEqual(plan.accountId, id);
    assert.deepEqual(plan.receivingAddress, address);
    const packet = sdk.buildClearSigningPacket({
      domain: 'DsaAdmin', schemeId: sid, networkMagic: info.networkMagic, accountId: id,
      epoch: 1n, rosterGen: 0n, actionTag: sdk.ACTION_ROTATE, newSchemeId: sid, newKeyHash: kh, expiryBlock: 12,
    });
    assert.deepEqual(packet.signingDigest, digest);
    const sig = sid === 1 ? p256.sign(digest, secret, { prehash: false }) : ml_dsa65.sign(digest, pq.secretKey);
    if (sid === 1) {
      const vector = require('../../../tests/fixtures/sa-origin-v1.json');
      assert.equal(sdk.toHex(plan.buildScript(sig)), vector.scriptHex);
      assert.equal(sdk.toHex(kh), vector.dailyKeyHash);
      assert.equal(sdk.toHex(sdk.derivePqSeedXi(root, 4, 0, 0xffffffff)), vector.testOriginSeed);
      assert.equal(sdk.toHex(origin.keyHash), vector.originKeyHash);
      assert.equal(sdk.toHex(address), vector.proxyWireHex);
    }
    target.fill(0);
    plan.rotationDigest.fill(0);
    assert.deepEqual(plan.buildScript(sig, adapters), sdk.bootstrapPrefixScript(id,
      sdk.registerKeyScript(sid, pk, Uint8Array.of(0x45, ...sdk.rotateCustodyScript(id, sid, kh, 12, new Uint8Array(), sig)))));
    sig[0] ^= 1;
    assert.throws(() => plan.buildScript(sig, adapters), /signature/);
  }
  pq.secretKey.fill(0);
});

test('activation refuses existing identities, inactive schemes, stale height and inconsistent discovery', async () => {
  const origin = sdk.deriveAccountIdentity(root, fromSeed).taggedPublicKey;
  const tagged = sdk.encodeTaggedPublicKey(1, daily);
  const prepare = (overrides, expiry = 12, pk = origin, target = tagged) =>
    sdk.prepareIdentityActivation(network(overrides), pk, target, expiry);
  await assert.rejects(prepare({}, 9), /expiry/);
  await assert.rejects(prepare({}, 12, tagged), /origin/);
  await assert.rejects(prepare({}, 12, origin, origin), /distinct/);
  await assert.rejects(prepare({ getAccount: async () => ({ exists: true }) }), /exists/);
  await assert.rejects(prepare({ getAccountAddress: async () => new Uint8Array(20) }), /address/);
  for (const change of [{ networkMagic: 0 }, { genesisHash: 'other' }, { activationHeight: 11 }, { activationHeight: -1 },
    { schemeStatuses: { 4: 2, 1: 1 } }, { schemeStatuses: { 4: 1, 1: 0 } }]) {
    await assert.rejects(prepare({ getProtocolInfo: async () => ({ ...info, ...change }) }));
  }
});

test('bounded origin discovery returns identities after rotation, never claims spending authority', async () => {
  const seen = [];
  const chain = network({ getAccount: async (...args) => {
    assert.equal(args.length, 1);
    seen.push(sdk.toHex(args[0]));
    return { exists: sdk.toHex(args[0]) === sdk.toHex(id), custodySchemeId: 1 };
  } });
  const matches = await sdk.findAccountIdentities(chain, root, fromSeed);
  assert.equal(seen.length, 4);
  assert.deepEqual(matches, [sdk.deriveAccountIdentity(root, fromSeed, 0)]);
  assert.deepEqual(await sdk.findAccountIdentities(chain, root, fromSeed, { startAccount: 1, count: 1 }), []);
  for (const options of [{ count: 0 }, { count: 65 }, { startAccount: 0xffffffff, count: 2 }]) {
    await assert.rejects(sdk.findAccountIdentities(chain, root, fromSeed, options));
  }
  await assert.rejects(sdk.findAccountIdentities({ ...chain, getAccountAddress: async () => id }, root, fromSeed), /address/);
  await assert.rejects(sdk.findAccountIdentities(network({ getAccount: async () => { throw Error('offline'); } }), root, fromSeed), /offline/);
  await assert.rejects(sdk.findAccountIdentities(network({ getAccount: async () => ({}) }), root, fromSeed), /unavailable/);
});

test('rebind infers current algorithm from live authority or tagged key, never from length', async () => {
  const account = { exists: true, mode: 0, custodySchemeId: 1, custodyKeyHash: hash, epoch: 2n, rosterGen: 0n };
  const chain = network({
    getAccountWithPqStatus: async () => ({ account, keySchemeMap: new Map([[sdk.toHex(hash), 1]]) }),
    getKey: async () => ({ schemeId: 1, publicKey: daily }),
  });
  const rebind = (input) => sdk.verifySpareDeviceRebinding(chain, { accountId: id, ...input });
  const taggedPublicKey = sdk.encodeTaggedPublicKey(1, daily);
  assert.equal((await rebind({ taggedPublicKey })).candidateSchemeId, 1);
  assert.equal((await rebind({ candidatePublicKey: daily })).candidateSchemeId, 1);
  await assert.rejects(rebind({ taggedPublicKey, candidateSchemeId: 2 }), /conflict/);
  await assert.rejects(rebind({ taggedPublicKey, candidatePublicKey: daily }), /conflict/);
  await assert.rejects(rebind({ taggedPublicKey: sdk.encodeTaggedPublicKey(2, daily) }));
  await assert.rejects(rebind({ taggedPublicKey: sdk.deriveAccountIdentity(root, fromSeed).taggedPublicKey }));

  // The keystore hint, identity backup and live binding use different address formats.
  const receivingN3Address = sdk.toNeoAddress(address);
  const backupInput = {
    accountId: sdk.toDisplayHash160(id), receivingAddress: sdk.fromNeoAddress(receivingN3Address),
    schemeId: 1, keyHash: sdk.toHex(hash), networkMagic: chain.networkMagic, epoch: account.epoch,
  };
  assert.throws(() => sdk.createPostRotationBackupRecord({ ...backupInput, receivingAddress: receivingN3Address }), /0x prefix/);
  const identityBackup = sdk.createPostRotationBackupRecord(backupInput);
  assert.equal(identityBackup.accountId, sdk.toDisplayHash160(id));
  assert.equal(identityBackup.receivingAddress, sdk.toDisplayHash160(address));
  assert.equal(identityBackup.epoch, '2');
  const restored = await sdk.verifySpareDeviceRebinding(chain, {
    accountId: identityBackup.accountId, expectedReceivingAddress: identityBackup.receivingAddress,
    taggedPublicKey,
  });
  assert.equal(restored.role, 'single-custody');
  assert.deepEqual(restored.accountId, id);
  assert.deepEqual(restored.receivingAddress, address);
  assert.equal(sdk.toNeoAddress(restored.receivingAddress), receivingN3Address);
  assert.equal(restored.epoch, 2n);
  assert.equal(restored.candidateSchemeId, identityBackup.custodySchemeId);
  assert.equal(sdk.toHex(restored.candidateKeyHash), identityBackup.custodyKeyHash);
  await assert.rejects(rebind({ taggedPublicKey, expectedReceivingAddress: id }), /disagrees/);
  for (const file of ['SDK.md', 'SDK.zh-CN.md']) {
    const guide = await readFile(join(__dirname, '../../../docs', file), 'utf8');
    const sample = guide.match(/createPostRotationBackupRecord\(\{([^}]+)\}\)/)?.[1] ?? '';
    assert.match(sample, /receivingAddress:\s*(?:sdk\.)?fromNeoAddress\(receivingN3Address\)/, file);
    assert.match(guide, /expectedReceivingAddress:\s*identityBackup\.receivingAddress/, file);
  }

  account.mode = 1;
  account.members = [hash];
  assert.equal((await rebind({ candidatePublicKey: daily })).role, 'threshold-member');
  await assert.rejects(rebind({ candidatePublicKey: new Uint8Array(33) }), /match/);
  const seen = [];
  const result = await rebind({ deriveCandidate: (sid) => { seen.push(sid); return { publicKey: daily }; } });
  assert.deepEqual(seen, [1]);
  assert.equal(result.matchedDerivation.layer, 'BIP32/SLIP-10');
  const backup = {
    accountId: id, receivingAddress: address, schemeId: 1, keyHash: hash, derivation: result.matchedDerivation,
    memberDerivations: [{ ...result.matchedDerivation, keyHash: hash }],
  };
  const record = sdk.createPostRotationBackupRecord(backup);
  assert.equal(record.derivation.layer, 'BIP32/SLIP-10');
  assert.equal(record.memberDerivations[0].layer, 'BIP32/SLIP-10');
  assert.throws(() => sdk.createPostRotationBackupRecord({ ...backup, schemeId: 4 }), /layer/);
  assert.throws(() => sdk.createPostRotationBackupRecord({ ...backup, schemeId: 8 }), /SQIsign/);
  await assert.rejects(rebind({ deriveCandidate: () => null, schemesToScan: [] }), /scheme list/);
  await assert.rejects(rebind({ deriveCandidate: () => assert.fail('no seed recovery'), schemesToScan: [6, 8] }), /no key/);
  account.members = [hash, sdk.keyHash(2, daily)];
  chain.getAccountWithPqStatus = async () => ({
    account, keySchemeMap: new Map(account.members.map((kh, i) => [sdk.toHex(kh), i + 1])),
  });
  await assert.rejects(rebind({ candidatePublicKey: daily }), /unique match/);
});

test('restored identity displays only the level supported by live custody, members and guardians', () => {
  const pq = sdk.keyHash(4, fromSeed(sdk.derivePqSeedXi(root, 4, 0, 0)));
  const known = new Map([[sdk.toHex(hash), 1], [sdk.toHex(pq), 4]]);
  const current = { exists: true, mode: 0, custodyKeyHash: pq, custodySchemeId: 4 };
  const status = (changes, recovery) => sdk.checkPqQuorumCompleteness({ ...current, ...changes }, known, { recovery });
  assert.equal(status({}).pqProtected, true);
  const roster = { mode: 1, members: [pq, hash], thresholdM: 2 };
  assert.equal(status(roster).pqProtected, true);
  for (const [state, reason] of [
    [{ exists: false }, /does not exist/],
    [{ custodySchemeId: 5 }, /Invalid custody/],
    [{ custodySchemeId: 1 }, /disagrees/],
    [{ mode: 2 }, /Invalid account mode/],
    [{ ...roster, thresholdM: 3 }, /dimensions/],
    [{ ...roster, members: [pq, new Uint8Array(32)] }, /unresolved/],
  ]) {
    const check = status(state);
    assert.equal(check.pqProtected, false);
    assert.match(check.reason, reason);
  }
  for (const guardians of [[], [new Uint8Array(32)], [hash]]) {
    assert.equal(status({}, { guardianThresholdM: 1, guardians }).pqProtected, false);
  }
  assert.equal(status({}, { guardianThresholdM: 1, guardians: [pq] }).pqProtected, true);
});

test('changing a daily key to a roster preserves identity in hardware packets and fee quotes', () => {
  const second = sdk.keyHash(4, fromSeed(sdk.derivePqSeedXi(root, 4, 0, 0)));
  const common = { domain: 'DsaAdmin', schemeId: 1, networkMagic: info.networkMagic, accountId: id,
    epoch: 2n, rosterGen: 0n, expiryBlock: 100 };
  for (const request of [
    { actionTag: sdk.ACTION_PROPOSE_THRESHOLD, thresholdM: 2, members: [hash, second] },
    { actionTag: sdk.ACTION_SET_GUARDIANS, guardianGen: 0n, guardianThresholdM: 1, guardians: [second] },
    { actionTag: sdk.ACTION_REVOKE_SESSION, sessionKeyHash: hash },
    { actionTag: sdk.ACTION_REVOKE_ALL_SESSIONS, sessionEpoch: 1n },
  ]) {
    const packet = sdk.buildClearSigningPacket({ ...common, ...request });
    assert.equal(packet.displayFields.accountId, sdk.toDisplayHash160(id));
    assert.deepEqual(packet.signingDigest, sdk.adminDigest(info.networkMagic, id, 2n, 0n, request.actionTag, packet.preimage.slice(-32)));
  }
  assert.throws(() => sdk.buildClearSigningPacket({ ...common, actionTag: sdk.ACTION_ROTATE, newSchemeId: 5 }));
  assert.equal(sdk.checkRosterExpressibility(0, []).maxGasDatoshi, 0n);
  assert.throws(() => sdk.checkRosterExpressibility(0, [1]));
  const quote = entry => sdk.estimateTransactionVerificationFee([{ kind: 'thresholdGenesis', ...entry }]);
  assert.equal(quote({ selectedSchemeIds: [1, 4] }).totalDatoshi,
    quote({ sigCpuUnits: sdk.SCHEMES[1].verificationCpuUnits + sdk.SCHEMES[4].verificationCpuUnits }).totalDatoshi);
  assert.throws(() => quote({ selectedSchemeIds: [] }));
  assert.throws(() => quote({ selectedSchemeIds: [5] }));
});
