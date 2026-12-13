const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
const { createRequire } = require('node:module');
const { sc } = createRequire(require.resolve('../../sdk/js/package.json'))('@cityofzion/neon-js');
const { asBytes, call, prepare } = require('./temporary-probe.cjs');
const { deployMarkerProbe } = require('./marker-host.cjs');

const owner = Buffer.alloc(20, 1);
const neighbor = Buffer.alloc(20, 2);
const old = Buffer.from('0000000000000000ff', 'hex');
const current = Buffer.from('000000000000000100', 'hex');
const digest = i => createHash('sha256').update('session-marker-' + i).digest();
const active = digest(0);
const limits = [1, 8, 13, 32];
const hashes = Array.from({ length: limits.reduce((a,b) => a+b) }, (_, i) => digest(i+1)).sort(Buffer.compare);

async function checkRows(host, relay, start) {
  const validators = await Promise.all(host.nodes.map(async ({ node, rpc }) => {
    async function check(account, stamp, hash, present) {
      const compact = Buffer.concat([Buffer.of(1), account, hash]);
      const indexed = Buffer.concat([Buffer.of(2), account, stamp, hash]);
      const verify = async (key, expected) => {
        const lookup = rpc('getstorage', [relay, key.toString('base64')]);
        if (present) assert.equal(await lookup, expected.toString('base64'));
        else await assert.rejects(lookup, { code: -104 });
      };
      await Promise.all([verify(compact, Buffer.concat([Buffer.of(1), stamp])), verify(indexed, Buffer.alloc(0))]);
    }
    await check(owner, current, active, true);
    await check(neighbor, old, hashes[0], true);
    for (let i = 0; i < hashes.length; i += 8)
      await Promise.all(hashes.slice(i, i+8).map((hash, j) => check(owner, old, hash, i+j >= start)));
    return node;
  }));
  return { validators, oldPerLayout: hashes.length - start, currentPerLayout: 1, otherOwnerPerLayout: 1 };
}

async function runSweepProbe(host) {
  const { info, account, invoke, measure, nextNonce } = await deployMarkerProbe(host, 'MarkerProbe');
  const { relay } = info;
  async function sweep(method, args) {
    const { result: removed, ...receipt } = await measure(method, args);
    return { ...receipt, removed };
  }
  const key = asBytes(owner);
  const integer = n => sc.ContractParam.integer(n);
  const invalid = [
    ['range', [key, integer(0)]], ['range', [key, integer(33)]],
    ['range', [asBytes(owner.subarray(1)), integer(1)]],
    ...[0, 31, 33*32].map(size => ['named', [key, asBytes(Buffer.alloc(size))]]),
  ];
  for (const [method, args] of invalid) assert.equal((await invoke(method, args)).state, 'FAULT');
  const seed = (id, list, isCurrent) =>
    measure('seed', [asBytes(id), asBytes(Buffer.concat(list)), sc.ContractParam.boolean(isCurrent)]);
  const setup = [await seed(owner, [active], true), await seed(neighbor, [hashes[0]], false)];
  for (let i = 0; i < hashes.length; i += 32) setup.push(await seed(owner, hashes.slice(i, i+32), false));

  const states = [await checkRows(host, relay, 0)];
  // Simulations leave the same 54 old records in each layout throughout.
  async function estimate(method, arg) {
    const args = [key, arg];
    const result = await invoke(method, args);
    assert.equal(result.state, 'HALT', method + ' ' + result.exception);
    const gasConsumed = result.gasconsumed;
    const { txBytes, networkFee } = await prepare(host, account, call(relay, method, args), BigInt(gasConsumed), nextNonce());
    return { removed: Number(result.stack[0].value), txBytes, networkFee: String(networkFee), gasConsumed };
  }
  const quotes = [];
  for (let n = 1; n <= 32; n++) {
    quotes.push({ named: await estimate('named', asBytes(Buffer.concat(hashes.slice(0, n)))),
      range: await estimate('range', integer(n)) });
  }
  const batches = [];
  let start = 0;
  for (const removed of [...limits, 0]) {
    // After exhaustion, try one spent hash and one current hash.
    const list = removed ? hashes.slice(start, start+removed) : [hashes[0], active];
    const named = await sweep('named', [key, asBytes(Buffer.concat(list))]);
    const range = await sweep('range', [key, integer(list.length)]);
    start += removed;
    batches.push({ removed, named, range });
    states.push(await checkRows(host, relay, start));
  }
  return { ...info, rejectedShapes: invalid.length, setup, quotes, batches, states };
}

module.exports = { runSweepProbe };
