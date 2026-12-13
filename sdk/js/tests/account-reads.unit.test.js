const test = require('node:test');
const assert = require('node:assert/strict');
const { writeFile } = require('node:fs/promises');
const { ml_dsa65 } = require('@noble/post-quantum/ml-dsa.js');
const sdk = require('../src');
const manifest = require('../../../tests/fixtures/native-smartaccount.manifest.json');
const evidence = require('../../../tests/fixtures/sa-registered-execution.json');

const A = (...value) => ({ type: 'Array', value });
const I = n => ({ type: 'Integer', value: String(n) });
const B = b => ({ type: 'ByteString', value: Buffer.from(b).toString('base64') });
const nil = { type: 'Any' };
const trust = { networkMagic: Number(evidence.protocol.value[1].value), genesisHash: evidence.genesisHash };
// Public deterministic fixtures, matched by the isolated NeoVM replay.
const keys = Array.from({ length: 21 }, (_, i) => {
  const pair = ml_dsa65.keygen(new Uint8Array(32).fill(0x71 + i));
  pair.secretKey.fill(0);
  return { hash: sdk.keyHash(4, pair.publicKey), pk: pair.publicKey };
});
const accountId = sdk.accountIdFromKeyHash(keys[0].hash);
const address = sdk.proxyAddress(accountId);
const byHash = new Map(keys.map(k => [B(k.hash).value, A(I(4), B(k.pk))]));
const hashes = list => A(...list.map(k => Buffer.from(k.hash)).sort(Buffer.compare).map(B));

async function setup(batched, members = [], guardians = [], exists = true) {
  const account = exists ? structuredClone(evidence.originalAccount)
    : A({ type: 'Boolean', value: false }, I(0), B([]), I(0), I(0), I(0), I(0), A(), nil, I(0));
  if (members.length) account.value.splice(3, 5, I(1), I(2), I(1), I(2), hashes(members));
  const recovery = exists ? A(I(guardians.length ? 1 : 0), I(guardians.length ? 1 : 0), hashes(guardians), nil) : nil;
  const state = { account, recovery, info: structuredClone(evidence.protocol), calls: [], batches: [], rounds: 0 };
  const keyCall = kh => Buffer.from(sdk.contractCallScript(sdk.CORE_HASH, 'getKey', [kh], 5));
  const rowBytes = keyCall(keys[0].hash).length;
  let wave;
  const rpc = async (method, params) => {
    if (method === 'getversion') return { protocol: { network: trust.networkMagic } };
    if (method === 'getblockhash') return trust.genesisHash;
    if (method === 'getblockcount') return 10;
    if (method === 'getcontractstate') return { hash: sdk.CORE_HASH, manifest };
    if (!wave) {
      state.rounds++;
      wave = new Promise(resolve => setImmediate(() => { wave = null; resolve(); }));
    }
    const request = { method, params };
    state.calls.push(request);
    await wave;
    if (method === 'getstorage') {
      assert.deepEqual(params, [sdk.CORE_HASH, B([0x11, ...address]).value]);
      request.result = state.unindexed ? null : B(accountId).value;
      return request.result;
    }
    let stack;
    if (method === 'invokefunction') {
      const [, name, args] = params;
      const rows = { getProtocolInfo: state.info, getAccount: account, getRecovery: recovery, getAccountAddress: B(address) };
      stack = [name === 'getKey' ? byHash.get(args[0].value) : rows[name]];
    } else {
      assert.equal(method, 'invokescript');
      const script = Buffer.from(params[0], 'base64');
      if (script.includes('getRecovery')) {
        assert.ok(script.includes(accountId));
        stack = [state.recovery, state.info];
        if (script.includes('getAccountAddress')) stack.push(B(address));
        stack.push(account);
        if (exists && !members.length) stack.push(evidence.originalKey);
      } else {
        stack = [];
        assert.equal(script.length % rowBytes, 0);
        for (let i = 0; i < script.length; i += rowBytes) {
          const hash = script.subarray(i + 2, i + 34);
          assert.deepEqual(script.subarray(i, i + rowBytes), keyCall(hash));
          stack.push(byHash.get(B(hash).value));
        }
        state.batches.push(stack.length);
      }
      if (state.change) return state.change(stack, script.includes('getRecovery'));
    }
    request.stack = stack;
    return { state: 'HALT', stack };
  };
  const chain = await sdk.discoverAccount(rpc, trust, { batchAccountReads: batched });
  state.calls.length = state.rounds = 0;
  return { state, chain };
}

const bind = (chain, key, id = true) => sdk.verifySpareDeviceRebinding(chain, {
  ...(id ? { accountId } : { receivingAddress: sdk.toNeoAddress(address) }),
  candidateSchemeId: 4, candidatePublicKey: key.pk,
});

test('threshold exit in direct and batched reads identifies only the incumbent fallback key', async () => {
  const proposal = list => A(B(new Uint8Array(32).fill(0x99)), I(100), I(400), I(2), I(1), I(0), hashes(list));
  for (const batched of [false, true]) {
    const { state, chain } = await setup(batched, keys.slice(1, 3));
    state.account.value[8] = proposal([keys[0]]);
    const { account } = await chain.getAccountWithPqStatus(accountId);
    assert.deepEqual(account.pendingChange.members, [account.custodyKeyHash]);
    assert.equal(account.pendingChange.thresholdM, 0);
    assert.equal(account.thresholdM, 2);
    for (const list of [[], keys.slice(0, 2), [keys[1]]]) {
      state.account.value[8] = proposal(list);
      await assert.rejects(chain.getAccountWithPqStatus(accountId), /custody/i);
    }
    const single = await setup(batched);
    single.state.account.value[8] = proposal([keys[0]]);
    await assert.rejects(single.chain.getAccountWithPqStatus(accountId), /custody/i);
  }
});

test('compare v1 account queries and rebinding, including the full roster and address-only path', async () => {
  const traces = [];
  for (const mode of ['absent', 'single', 'threshold']) {
    const many = mode === 'threshold';
    for (const operation of mode === 'absent' ? ['status'] : ['status', 'id', 'address']) {
      const results = [];
      for (const batched of [false, true]) {
        const { state, chain } = await setup(batched, many ? keys.slice(1, 11) : [], many ? keys.slice(11) : [], mode !== 'absent');
        assert.equal(chain.getSigningSnapshot, undefined);
        results.push(operation === 'status' ? await chain.getAccountWithPqStatus(accountId)
          : await bind(chain, keys[many ? 1 : 0], operation === 'id'));
        const baseline = (mode === 'absent' ? 3 : many ? 24 : 4) + ({ status: 0, id: 2, address: 4 })[operation];
        const grouped = (many ? 3 : 1) + Number(operation === 'address');
        assert.equal(state.calls.length, batched ? grouped : baseline);
        if (batched) {
          assert.deepEqual(state.batches, many ? [11, 10] : []);
          const first = state.calls.find(c => c.method === 'invokescript');
          assert.equal(Buffer.from(first.params[0], 'base64').includes('getAccountAddress'), operation !== 'status');
        }
        traces.push({ mode, operation, batched, rounds: state.rounds, calls: state.calls });
      }
      assert.deepEqual(results[1], results[0]);
    }
  }
  if (process.env.SA_ACCOUNT_REQUESTS) await writeFile(process.env.SA_ACCOUNT_REQUESTS, JSON.stringify(traces));
});

test('shared roles are read once per operation, then refreshed including live algorithm status', async () => {
  const { chain, state } = await setup(true, [], keys.slice(0, 3));
  const status = await chain.getAccountWithPqStatus(accountId);
  assert.equal(status.keySchemeMap.size, 3);
  assert.equal(status.pqStatus.pqProtected, true);
  assert.deepEqual(state.batches, [2]);
  state.info.value[6].value[3].value[1] = I(2);
  const again = await chain.getAccountWithPqStatus(accountId);
  assert.equal(again.pqStatus.pqProtected, false);
  assert.deepEqual(state.batches, [2, 2]);
  assert.equal(state.calls.length, 4);
});

test('key batches respect the response budget at 10, 11, 12 and 21 distinct rows', async () => {
  for (const n of [10, 11, 12, 21]) {
    const { chain, state } = await setup(true, keys.slice(1, Math.min(11, n)), keys.slice(11, n));
    const bundle = await chain.getAccountWithPqStatus(accountId);
    assert.equal(bundle.keySchemeMap.size, n);
    assert.deepEqual(state.batches, n <= 11 ? [n] : [11, n - 11]);
  }
  const { chain, state } = await setup(true, keys.slice(1, 11), keys.slice(11));
  state.info.value[6].value.push(A(I(18), I(1)));
  await chain.getAccountWithPqStatus(accountId);
  assert.deepEqual(state.batches, [7, 7, 7]);
});

test('a failed or inconsistent batch stops the operation without individual fallback', async () => {
  for (const [change, match] of [
    [() => ({ state: 'FAULT' }), /HALT/],
    [stack => ({ state: 'HALT', stack: stack.slice(0, 4) }), /stack/],
    [stack => ({ state: 'HALT', stack: [nil, ...stack.slice(1)] }), /recovery/i],
    [stack => ({ state: 'HALT', stack: [...stack.slice(0, 4), nil] }), /key/i],
    [stack => ({ state: 'HALT', stack: [stack[0], stack[1], B(accountId), ...stack.slice(3)] }), /proxyScript/],
  ]) {
    const { chain, state } = await setup(true);
    state.change = change;
    await assert.rejects(bind(chain, keys[0]), match);
    assert.deepEqual(state.calls.map(r => r.method), ['invokescript']);
  }
  for (const transform of [() => [], s => s.reverse(), s => [nil, ...s.slice(1)]]) {
    const { chain, state } = await setup(true, keys.slice(1, 3));
    state.change = (stack, first) => ({ state: 'HALT', stack: first ? stack : transform(stack) });
    await assert.rejects(bind(chain, keys[1]), /stack|key/i);
    assert.deepEqual(state.calls.map(r => r.method), ['invokescript', 'invokescript']);
  }
});

test('only a current controller can bind, independent snapshots stay local to each operation', async () => {
  const { chain, state } = await setup(true, keys.slice(1, 3), [keys[3]]);
  await assert.rejects(bind(chain, keys[3]), /does not control/);
  await assert.rejects(bind(chain, keys[0]), /does not control/);
  assert.equal((await bind(chain, keys[2])).role, 'threshold-member');
  assert.equal(state.calls.length, 6);
  assert.equal(state.calls.every(r => r.method === 'invokescript'), true);
  const { chain: absent } = await setup(true, [], [], false);
  await assert.rejects(bind(absent, keys[0]), /does not exist/);
});

test('an unrelated registered key never triggers a second read during batch rebinding', async () => {
  const { chain, state } = await setup(true);
  await assert.rejects(bind(chain, keys[4]), /does not control/);
  assert.deepEqual(state.calls.map(c => c.method), ['invokescript']);
  const original = await setup(false);
  await assert.rejects(bind(original.chain, keys[4]), /does not control/);
  assert.equal(original.state.calls.length, 6);
});

test('address-only lookup checks index, proxy and backup, and preserves the public reverse lookup', async () => {
  const { chain, state } = await setup(true);
  state.unindexed = true;
  await assert.rejects(bind(chain, keys[0], false), /not indexed/);
  assert.equal(await chain.resolveAccountIdFromReceivingAddress(address), null);
  state.unindexed = false;
  assert.deepEqual(await chain.resolveAccountIdFromReceivingAddress(address), accountId);
  await assert.rejects(sdk.verifySpareDeviceRebinding(chain, {
    accountId, expectedReceivingAddress: accountId, candidatePublicKey: keys[0].pk,
  }), /disagrees with backup/);
  assert.deepEqual(state.calls.map(c => c.method),
    ['getstorage', 'getstorage', 'getstorage', 'invokefunction', 'invokescript']);
});

test('custom chain adapters retain control of their own address and key reads', async () => {
  const { chain, state } = await setup(true);
  const adapter = { ...chain };
  assert.equal((await bind(adapter, keys[0])).role, 'single-custody');
  assert.deepEqual(state.calls.map(c => c.method), ['invokescript', 'invokefunction', 'invokefunction']);
});

test('the shared WebCrypto client checks a Base58 address without the Node SDK hash adapter', async () => {
  const { verifySpareDeviceRebinding } = await import('../../../shared/nativeDiscovery.mjs');
  const { chain, state } = await setup(true);
  const result = await verifySpareDeviceRebinding(chain, {
    receivingAddress: sdk.toNeoAddress(address), candidatePublicKey: keys[0].pk,
  });
  assert.deepEqual(result.accountId, accountId);
  assert.deepEqual(result.candidateKeyHash, keys[0].hash);
  assert.deepEqual(state.calls.map(c => c.method), ['getstorage', 'invokescript']);
});
