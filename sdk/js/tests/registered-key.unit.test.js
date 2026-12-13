const test = require('node:test');
const assert = require('node:assert/strict');
const { tx } = require('@cityofzion/neon-js');
const { p256 } = require('@noble/curves/nist.js');
const sdk = require('../src');
const manifest = require('../../../tests/fixtures/native-smartaccount.manifest.json');
const { buildVector, testP256Secret } = require('./registered-key-vector.cjs');

test('four SDK transactions and native execution records preserve one proxy across rotation', async () => {
  const expected = require('../../../tests/fixtures/sa-registered-key.json');
  const vector = await buildVector();
  assert.deepEqual(vector, expected);
  assert.ok(vector.opening.includes(vector.publicKey));
  assert.ok(!vector.payment.includes(vector.publicKey));
  assert.ok(vector.rotation.includes(vector.newPublicKey));
  assert.ok(!vector.rotatedPayment.includes(vector.newPublicKey));
  const accountId = sdk.fromHex(vector.accountId, 20);
  const receivingAddress = sdk.fromHex(vector.receivingAddress, 20);
  const script = sdk.toHex(sdk.proxyScript(accountId));
  for (const [name, size] of [['opening', 5266], ['payment', 3313], ['rotation', 3313], ['rotatedPayment', 67]]) {
    const transaction = tx.Transaction.deserialize(vector[name]);
    assert.equal(transaction.hash(), sdk.toDisplayHash256(sdk.fromHex(vector[name + 'Hash'], 32)).slice(2));
    assert.equal(transaction.witnesses.length, 1);
    assert.equal(transaction.witnesses[0].verificationScript.toString(), script);
    assert.equal(transaction.witnesses[0].invocationScript.byteLength, size);
  }

  // Replay only data emitted by the native test. The transport emulates the
  // JSON-RPC envelope, not the ledger values, notification fields or VM status.
  const evidence = require('../../../tests/fixtures/sa-registered-execution.json');
  const trust = { networkMagic: vector.networkMagic, genesisHash: evidence.genesisHash, activationHeight: 0 };
  const txid = sdk.toDisplayHash256(sdk.fromHex(vector.openingHash, 32));
  assert.equal(evidence.openingLog.txid, txid);
  let rotated = false;
  const transport = async (method, params) => {
    if (method === 'getversion') return { protocol: { network: vector.networkMagic } };
    if (method === 'getblockhash') { assert.deepEqual(params, [0]); return trust.genesisHash; }
    if (method === 'getblockcount') return rotated ? 4 : 2;
    if (method === 'getcontractstate') return { hash: sdk.CORE_HASH, manifest };
    if (method === 'getapplicationlog') {
      assert.deepEqual(params, [txid, 'Application']);
      return evidence.openingLog;
    }
    assert.equal(method, 'invokefunction');
    const [core, op, args] = params;
    assert.equal(core, sdk.CORE_HASH);
    const result = item => ({ state: 'HALT', stack: [item] });
    if (op === 'getProtocolInfo') return result(evidence.protocol);
    if (op === 'getKey') {
      const kh = Buffer.from(args[0].value, 'base64').toString('hex');
      assert.ok(kh === vector.keyHash || (rotated && kh === vector.newKeyHash));
      return result(kh === vector.keyHash ? evidence.originalKey : evidence.rotatedKey);
    }
    assert.deepEqual(args, [{ type: 'Hash160', value: sdk.toDisplayHash160(accountId) }]);
    if (op === 'getAccountAddress') return result(evidence.proxy);
    assert.equal(op, 'getAccount');
    return result(rotated ? evidence.rotatedAccount : evidence.originalAccount);
  };
  const chain = await sdk.discoverAccount(transport, trust);
  assert.equal(chain.getSigningSnapshot, undefined);
  const initial = sdk.encodeTaggedPublicKey(4, sdk.fromHex(vector.publicKey, 1952));
  const confirm = () => chain.confirmSingleKeyOpening(sdk.fromHex(vector.openingHash, 32), initial);
  assert.deepEqual(await confirm(), { accountId, receivingAddress, epoch: 1n, rosterGen: 0n,
    schemeId: 4, keyHash: sdk.fromHex(vector.keyHash, 32) });
  // Replay the same native outputs under one invokescript envelope. Once
  // discovery is complete no invokefunction fallback is permitted.
  let calls = [], override, connected = false;
  const fast = await sdk.discoverAccount(async (method, params) => {
    if (!connected) return transport(method, params);
    calls.push(method);
    if (method === 'getapplicationlog') return transport(method, params);
    assert.equal(method, 'invokescript');
    assert.equal(params.length, 1);
    const script = Buffer.from(params[0], 'base64');
    assert.ok(script.includes(accountId));
    assert.ok(!script.includes(initial.subarray(1)));
    return override ?? { state: 'HALT', stack: [
      { type: 'Integer', value: rotated ? '3' : '1' }, evidence.protocol, evidence.proxy,
      rotated ? evidence.rotatedAccount : evidence.originalAccount,
      rotated ? evidence.rotatedKey : evidence.originalKey,
    ] };
  }, trust, { batchSigningReads: true });
  connected = true;
  assert.equal(typeof fast.getSigningSnapshot, 'function');
  const fastReceipt = await fast.confirmSingleKeyOpening(sdk.fromHex(vector.openingHash, 32), initial);
  assert.deepEqual(fastReceipt, await confirm());
  assert.deepEqual(calls, ['getapplicationlog', 'invokescript']);
  calls = [];
  const pqPlan = await sdk.prepareSingleKeyTransaction(fast, { accountId, script: Uint8Array.of(0x40) });
  assert.equal(pqPlan.height, 1);
  assert.deepEqual(pqPlan.taggedPublicKey, initial);
  assert.deepEqual(calls, ['invokescript']);
  calls = [];
  await assert.rejects(fast.confirmGasPayment(sdk.fromHex(vector.openingHash, 32), {
    accountId, openIfMissing: initial, recipient: new Uint8Array(20).fill(2), amount: 1n,
  }), /resolved payment/);
  assert.deepEqual(calls, []);
  const read = () => fast.getSigningSnapshot(accountId);
  const prefix = [{ type: 'Integer', value: '1' }, evidence.protocol, evidence.proxy];
  const single = [...prefix, evidence.originalAccount];
  const none = { type: 'Any' };
  const invalid = [
    [{ state: 'FAULT', stack: single }, /HALT/],
    [{ state: 'HALT', stack: prefix }, /stack/],
    [{ state: 'HALT', stack: single }, /stack/],
    [{ state: 'HALT', stack: [...single, none, none] }, /stack/],
    [{ state: 'HALT', stack: [...single, none] }, /registered key/],
    [{ state: 'HALT', stack: [...single, evidence.rotatedKey] }, /keyHash/],
    [{ state: 'HALT', stack: [...single, evidence.originalKey].with(0, { type: 'Integer', value: '-1' }) }, /height/],
    [{ state: 'HALT', stack: [...single, evidence.originalKey].with(2, { type: 'ByteString', value: Buffer.alloc(20, 1).toString('base64') }) }, /proxyScript/],
  ];
  for (const [response, message] of invalid) {
    override = response;
    calls = [];
    await assert.rejects(read(), message);
    assert.deepEqual(calls, ['invokescript']);
  }
  const empty = structuredClone(evidence.originalAccount);
  empty.value[0].value = false;
  empty.value[2].value = '';
  for (const index of [1, 4, 5, 9]) empty.value[index].value = '0';
  override = { state: 'HALT', stack: [...prefix, empty] };
  const opening = await sdk.prepareSingleKeyTransaction(fast, { initialPublicKey: initial });
  assert.equal(opening.height, 1);
  assert.deepEqual(opening.receivingAddress, receivingAddress);
  override.stack.push(evidence.originalKey);
  await assert.rejects(read(), /stack/);
  const threshold = structuredClone(evidence.originalAccount);
  threshold.value[3].value = '1';
  threshold.value[6].value = '1';
  threshold.value[7].value = [threshold.value[2]];
  override = { state: 'HALT', stack: [...prefix, threshold] };
  assert.equal((await read()).key, null);
  await assert.rejects(sdk.prepareSingleKeyTransaction(fast, { accountId, script: Uint8Array.of(0x40) }), /single-key/);
  override = undefined;
  rotated = true;
  await assert.rejects(confirm(), /no longer matches live custody/);
  const payment = tx.Transaction.deserialize(vector.rotatedPayment);
  const before = tx.Transaction.deserialize(vector.payment);
  assert.equal(before.script.toString(), payment.script.toString());
  assert.ok(payment.script.toString().includes(Buffer.from('transfer').toString('hex')));
  assert.ok(payment.script.toString().includes(sdk.toHex(sdk.nativeUnifiedAddress(4, sdk.fromHex(vector.publicKey, 1952)))));
  const plan = await sdk.prepareSingleKeyTransaction(chain, { accountId,
    script: Uint8Array.from(Buffer.from(payment.script.toString(), 'hex')) });
  assert.deepEqual(plan.receivingAddress, receivingAddress);
  assert.equal(plan.schemeId, 1);
  const hash = sdk.fromHex(vector.rotatedPaymentHash, 32);
  const digest = sdk.txDigest(vector.networkMagic, accountId, 2n, 0n, hash);
  assert.deepEqual(plan.signingDigest(hash), digest);
  calls = [];
  const fresh = await sdk.prepareSingleKeyTransaction(fast, { accountId, script: plan.script });
  assert.deepEqual(calls, ['invokescript']);
  assert.equal(fresh.height, 3);
  assert.equal(plan.height, 3);
  assert.deepEqual(fresh.signingDigest(hash), digest);
  assert.deepEqual(fresh.taggedPublicKey, plan.taggedPublicKey);
  assert.deepEqual(fresh.verificationScript, plan.verificationScript);
  assert.deepEqual(fresh.buildNetworkFeeInvocation(), plan.buildNetworkFeeInvocation());
  await assert.rejects(fast.confirmSingleKeyOpening(sdk.fromHex(vector.openingHash, 32), initial), /live custody/);
  const secret = testP256Secret();
  try {
    const signature = p256.sign(digest, secret, { prehash: false, lowS: true });
    assert.equal(sdk.toHex(plan.buildInvocation(hash, signature)), payment.witnesses[0].invocationScript.toString());
  } finally {
    secret.fill(0);
  }
});

test('one read-only quote matches separate reads for new and reused keys at live prices', async () => {
  const vector = require('../../../tests/fixtures/sa-registered-key.json');
  const evidence = require('../../../tests/fixtures/sa-registered-execution.json');
  const trust = { networkMagic: vector.networkMagic, genesisHash: evidence.genesisHash, activationHeight: 0 };
  const info = structuredClone(evidence.protocol);
  const missing = { type: 'Any' };
  const calls = [];
  let row = missing, override, payload;
  const rpc = async (method, params) => {
    calls.push(method);
    if (method === 'getversion') return { protocol: { network: vector.networkMagic } };
    if (method === 'getblockhash') return trust.genesisHash;
    if (method === 'getblockcount') return 2;
    if (method === 'getcontractstate') return { hash: sdk.CORE_HASH, manifest };
    if (method === 'invokescript') {
      assert.equal(params.length, 1);
      payload = Buffer.from(params[0], 'base64');
      return override ?? { state: 'HALT', stack: [info, row] };
    }
    assert.equal(method, 'invokefunction');
    assert.ok(['getProtocolInfo', 'getKey'].includes(params[1]));
    return { state: 'HALT', stack: [params[1] === 'getKey' ? row : info] };
  };
  const separate = await sdk.discoverAccount(rpc, trust);
  const batched = await sdk.discoverAccount(rpc, trust, { batchSigningReads: true });
  const pk = sdk.fromHex(vector.publicKey, 1952);
  const keyHash = sdk.keyHash(4, pk);
  const quote = () => batched.quoteRegisterKeyFee(4, pk);
  for (const [key, price] of [[missing, 100000n], [evidence.originalKey, 79999n], [missing, 1n]]) {
    row = key;
    info.value[8].value = String(price);
    calls.length = 0;
    const reference = await separate.quoteRegisterKeyFee(4, pk);
    assert.deepEqual(calls, ['invokefunction', 'invokefunction']);
    calls.length = 0;
    const result = await quote();
    assert.deepEqual(calls, ['invokescript']);
    assert.deepEqual(result, reference);
    assert.equal(result.storageFeeDatoshi, row === missing ? 1990n * price : 0n);
    assert.equal(result.storageBytes, row === missing ? 1990 : 0);
    assert.deepEqual(result.keyHash, keyHash);
    assert.ok(payload.includes(keyHash) && !payload.includes(pk));
    assert.deepEqual(payload, Buffer.concat([
      sdk.contractCallScript(sdk.CORE_HASH, 'getProtocolInfo', [], 5),
      sdk.contractCallScript(sdk.CORE_HASH, 'getKey', [keyHash], 5),
    ]));
  }
  calls.length = 0;
  const estimate = await batched.quoteRegisterKeyFee(4);
  assert.equal(estimate.keyHash, null);
  assert.equal(estimate.storageFeeDatoshi, 1990n);
  assert.deepEqual(calls, ['invokefunction']);
  const retiring = structuredClone(info);
  retiring.value[7].value[3].value[1].value = '2';
  for (const [reply, reason] of [
    [{ state: 'FAULT', stack: [info, row] }, /HALT/],
    [{ state: 'HALT', stack: [info] }, /stack/],
    [{ state: 'HALT', stack: [info, row, row] }, /stack/],
    [{ state: 'HALT', stack: [info, evidence.rotatedKey] }, /keyHash/],
    [{ state: 'HALT', stack: [retiring, missing] }, /not Active/],
  ]) {
    override = reply;
    calls.length = 0;
    await assert.rejects(quote(), reason);
    assert.deepEqual(calls, ['invokescript']);
  }
});
