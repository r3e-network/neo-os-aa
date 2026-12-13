const assert = require('node:assert/strict');
const { asBytes, policy, stack } = require('./temporary-probe.cjs');
const { deployMarkerProbe } = require('./marker-host.cjs');

const owner = id => Buffer.alloc(20, id);
const digest = id => Buffer.concat([Buffer.of(id === 6 ? 8 : 7), Buffer.alloc(30), Buffer.of(id)]);
const header = generation => {
  const bytes = Buffer.alloc(10);
  bytes[0] = 1;
  bytes.writeUInt16BE(generation, 8);
  return bytes;
};

async function checkRows(host, relay, rows) {
  await Promise.all(host.nodes.map(async ({ rpc }) => {
    for (const [key, value] of rows) {
      const lookup = rpc('getstorage', [relay, key]);
      if (value === null) await assert.rejects(lookup, { code: -104 });
      else assert.equal(await lookup, value.toString('base64'));
    }
  }));
}

async function runPackProbe(host) {
  const { info, invoke, measure } = await deployMarkerProbe(host, 'PackedMarkerProbe');
  const storagePrice = Number((await stack(host.rpc, policy, 'getStoragePrice')).value);
  const invalid = [[19,32], [21,32], [20,31], [20,33]];
  for (const [a,b] of invalid)
    assert.equal((await invoke('group', [asBytes(Buffer.alloc(a)), asBytes(Buffer.alloc(b))])).state, 'FAULT');

  // Expected primary contents after each pair, independent of the VM's return value.
  const cases = [
    [1,1,[1]], [1,2,[1,2]], [1,3,[1,2,3]], [1,4,[1,2,3,4]], [1,5,null],
    [1,3,[1,2,3,4]], [1,5,null], [1,6,[6]], [2,1,[1]],
    [1,5,null], [1,1,[1]], [1,7,[1,7]], [1,5,null],
  ];
  const steps = [];
  const rows = new Map();
  let advance;
  for (const [id, n, primary] of cases) {
    if (steps.length === 9) {
      advance = await measure('advance', []);
      assert.equal((await invoke('advance', [])).state, 'FAULT');
    }
    const generation = advance ? 256 : 255;
    const account = owner(id);
    const hash = digest(n);
    const args = [asBytes(account), asBytes(hash)];
    const plain = await measure('plain', args);
    const group = await measure('group', args);
    const key = (tag, part) => Buffer.concat([Buffer.of(tag), account, part]).toString('base64');
    const stamp = header(generation);
    rows.set(key(1, hash), stamp);
    rows.set(key(2, hash), primary ? null : stamp);
    if (primary) rows.set(key(3, hash.subarray(0,1)),
      Buffer.concat([stamp, ...primary.map(i => digest(i).subarray(1))]));
    await checkRows(host, info.relay, rows);
    let retained = 0;
    for (const [k,v] of rows) {
      const raw = Buffer.from(k, 'base64');
      if (v && raw[0] !== 1) retained += 4 + raw.length + v.length;
    }
    steps.push({ owner: id, digest: hash.toString('hex'), generation, accepted: plain.result, retained, plain, group });
  }
  return { ...info, storagePrice, rejectedShapes: invalid.length, advance, steps };
}

module.exports = { runPackProbe };
