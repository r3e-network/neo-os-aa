const test = require('node:test');
const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
const sdk = require('../src');
const manifest = require('../../../tests/fixtures/native-smartaccount.manifest.json');
const evidence = require('../../../tests/fixtures/sa-registered-execution.json');

const integer = n => ({ type: 'Integer', value: String(n) });
const array = (...value) => ({ type: 'Array', value });
const bytes = buf => ({ type: 'ByteString', value: Buffer.from(buf).toString('base64') });
const halt = item => ({ state: 'HALT', stack: [item] });

async function connection(options) {
  const networkMagic = Number(evidence.protocol.value[1].value);
  const { genesisHash } = evidence;
  const calls = { ids: [], keys: 0, infos: 0, batches: 0, status: 1, failure: null };
  const keys = new Map(Array.from({ length: 10 }, (_, i) => {
    const pk = Buffer.alloc(64, i);
    const digest = createHash('sha256').update(Buffer.of(18)).update(pk).digest();
    return [digest.toString('base64'), pk];
  }));
  const liveInfo = () => {
    const info = structuredClone(evidence.protocol);
    info.value[6].value.push(array(integer(18), integer(calls.status)));
    return info;
  };
  const rpc = async (method, params) => {
    if (method === 'getversion') return { protocol: { network: networkMagic } };
    if (method === 'getblockhash') return genesisHash;
    if (method === 'getblockcount') return 10;
    if (method === 'getcontractstate') return { hash: sdk.CORE_HASH, manifest };
    if (method === 'invokescript') {
      calls.batches++;
      const [digest, key] = keys.entries().next().value;
      assert.ok(Buffer.from(params[0], 'base64').includes(Buffer.from(digest, 'base64')));
      return { state: 'HALT', stack: [liveInfo(), array(integer(18), bytes(key))] };
    }
    assert.equal(method, 'invokefunction');
    const [, op, args] = params;
    if (op === 'getProtocolInfo') {
      calls.infos++;
      return halt(liveInfo());
    }
    if (op === 'getKey') {
      calls.keys++;
      return halt(array(integer(18), bytes(keys.get(args[0].value))));
    }
    assert.equal(op, 'getSchemeInfo');
    const id = Number(args[0].value);
    calls.ids.push(id);
    if (calls.failure === 'timeout') throw new Error('descriptor timeout');
    if (calls.failure === 'absent') return halt({ type: 'Any' });
    return halt(array(integer(id), bytes('test-' + id), integer(64), integer(96), integer(12345), integer(calls.status)));
  };
  const chain = await sdk.discoverAccount(rpc, { networkMagic, genesisHash }, options);
  return { calls, chain, hashes: [...keys.keys()].map(key => Buffer.from(key, 'base64')) };
}

test('ten distinct key preimages share one cold descriptor lookup, not their key reads', async () => {
  const { calls, chain, hashes } = await connection();
  const records = await Promise.all(hashes.map(k => chain.getKey(k)));
  assert.deepEqual(calls.ids, [18]);
  assert.equal(calls.keys, 10);
  for (const [i, key] of records.entries()) assert.deepEqual(Buffer.from(key.publicKey), Buffer.alloc(64, i));
  assert.equal(chain.schemes()[18].isPostQuantum, false);
  assert.equal(chain.schemes()[18].family, 'Unknown');
  calls.status = 2;
  await assert.rejects(chain.quoteRegisterKeyFee(18), /not Active/);
  assert.equal(calls.infos, 2);
  assert.equal((await chain.getSchemeInfo(18)).status, 2);
  assert.deepEqual(calls.ids, [18,18]);
});

test('descriptor sharing is scoped to a connection and an ID, including hydration', async () => {
  const { chain, calls } = await connection();
  const peer = await connection();
  await Promise.all([chain.hydrateActiveSchemes(await chain.getProtocolInfo()), chain.discoverScheme(18),
    chain.discoverScheme(128), chain.discoverScheme(128), peer.chain.discoverScheme(18)]);
  assert.deepEqual(calls.ids, [18,128]);
  assert.deepEqual(peer.calls.ids, [18]);
  assert.equal(chain.schemes()[128].name, 'test-128');
  assert.equal(peer.chain.schemes()[128], undefined);
  await chain.discoverScheme(18);
  assert.equal(calls.ids.length, 2);
});

test('an absent or failed descriptor can be retried and never populates the registry', async () => {
  const { chain, calls } = await connection();
  for (const failure of ['timeout', 'absent']) {
    calls.failure = failure;
    const requests = [chain.discoverScheme(18), chain.discoverScheme(18)];
    await Promise.all(requests.map(p => assert.rejects(p, failure === 'timeout' ? /timeout/ : /returned null/)));
    assert.equal(chain.schemes()[18], undefined);
  }
  calls.failure = null;
  assert.equal((await chain.discoverScheme(18))[18].name, 'test-18');
  assert.deepEqual(calls.ids, [18,18,18]);
});

test('batched extension quotes share the descriptor and refresh live status on every call', async () => {
  const { calls, chain, hashes } = await connection({ batchSigningReads: true });
  const quote = () => chain.quoteRegisterKeyFee(18, Buffer.alloc(64));
  const first = await quote();
  assert.equal(first.alreadyRegistered, true);
  assert.deepEqual(Buffer.from(first.keyHash), hashes[0]);
  assert.deepEqual(calls.ids, [18]);
  assert.equal(calls.batches, 1);
  assert.deepEqual(await quote(), first);
  calls.status = 2;
  await assert.rejects(quote(), /not Active/);
  assert.deepEqual(calls.ids, [18]);
  assert.equal(calls.batches, 3);
  assert.equal(calls.keys, 0);
  assert.equal(calls.infos, 1);
});
