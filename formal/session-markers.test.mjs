import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { markerTrace } from './session-markers.mjs';

const step = (n, generation = 255n, prefix = 1) => {
  const digest = Buffer.alloc(32, prefix);
  digest.writeUInt32BE(n, 28);
  return { generation, digest };
};
const colliding = Array.from({ length: 6 }, (_, i) => step(i));

test('annual traces and per-write VM estimates use the same deterministic inputs', () => {
  const sample = (years, reuse) => Array.from({ length: 365 * years }, (_, i) => ({
    generation: BigInt(Math.floor(i / 365)),
    digest: createHash('sha256').update('session-marker-' + (reuse ? i % 365 : i)).digest(),
  }));
  const yearly = sample(1, false);
  const first = markerTrace(yearly);
  assert.deepEqual(first.plain, { retained: 24455n, billed: 24455n });
  assert.deepEqual(first.group, { retained: 18371n, billed: 20873n });
  assert.equal(first.spills, 5);
  assert.equal(first.primary, 191);
  assert.deepEqual(markerTrace(yearly, 5).group, { retained: 18227n, billed: 20865n });
  const second = markerTrace(sample(2, true));
  assert.deepEqual(second.plain, { retained: 24455n, billed: 25550n });
  assert.deepEqual(second.group, { retained: 18371n, billed: 30730n });
  const five = markerTrace(sample(5, false));
  assert.deepEqual(five.plain, { retained: 122275n, billed: 122275n });
  assert.deepEqual(five.group, { retained: 25074n, billed: 64245n });
  assert.equal(five.spills, 22);

  const buckets = new Uint32Array(256);
  const counts = [0, 0, 0, 0, 0];
  for (const { digest } of yearly) counts[Math.min(4, buckets[digest[0]]++)]++;
  assert.deepEqual(counts, [191,100,49,20,5]);
  const archive = JSON.parse(readFileSync(new URL('../docs/engineering/NEO-EXPRESS-MARKER-PACK.json', import.meta.url)));
  assert.equal(archive.storagePrice, 100000);
  assert.equal(archive.consensusNodes, 4);
  const byOwner = new Map();
  for (const { owner, digest, generation, accepted, retained, plain, group } of archive.steps) {
    const trace = byOwner.get(owner) ?? [];
    const before = markerTrace(trace).accepted;
    trace.push({ generation: BigInt(generation), digest: Buffer.from(digest, 'hex') });
    byOwner.set(owner, trace);
    assert.equal(markerTrace(trace).accepted - before, accepted);
    const total = [...byOwner.values()].reduce((n, history) => n + markerTrace(history).group.retained, 0n);
    assert.equal(total, BigInt(retained));
    assert.equal(plain.networkFee, group.networkFee);
    for (const receipt of [plain, group]) {
      assert.equal(receipt.vmState, 'HALT');
      assert.equal(receipt.result, accepted);
      assert.deepEqual(receipt.validators, [0,1,2,3]);
      assert.equal(receipt.systemFee, receipt.gasConsumed);
    }
  }
  const total = (method, weights) => weights.reduce((sum, weight, i) => {
    const receipt = archive.steps[i][method];
    return sum + BigInt(weight) * (BigInt(receipt.systemFee) + BigInt(receipt.networkFee));
  }, 0n);
  assert.equal(total('plain', counts), 4186758415n);
  assert.equal(total('group', counts), 4256244201n);
  assert.equal(total('plain', [1,1,1,1]), 45882284n);
  assert.equal(total('group', [1,1,1,1]), 45734204n);
  assert.equal(total('plain', [1,1,1,1,1]), 57352855n);
  assert.equal(total('group', [1,1,1,1,1]), 58196636n);
});

test('a common prefix shares the header, never the identity or same-generation history', () => {
  const result = markerTrace(colliding.slice(0, 4));
  assert.deepEqual(result.plain, { retained: 268n, billed: 268n });
  assert.deepEqual(result.group, { retained: 160n, billed: 67n+42n+49n+57n });
  assert.equal(result.primary, 1);
  assert.equal(result.spills, 0);
  assert.deepEqual(markerTrace([...colliding, ...colliding.map((_, i) => step(i))]), markerTrace(colliding));
  const full = markerTrace(colliding);
  assert.equal(full.accepted, 6);
  assert.equal(full.spills, 2);
  assert.equal(full.group.retained, 294n);
  assert.equal(markerTrace([step(0), step(0,255n,2)]).primary, 2);
});

test('rollover replaces a whole head on touch, keeps old overflow in place and bills rewrites', () => {
  const trace = [...colliding, step(0,255n,2), step(5,256n), step(5,256n), step(0,256n), step(7,256n)];
  const state = markerTrace(trace);
  assert.equal(state.primary, 2);
  assert.equal(state.spills, 2);
  assert.equal(state.accepted, 10);
  assert.deepEqual(state.group, { retained: 67n*3n+98n, billed: 215n+67n*3n+3n+11n+42n });
  assert.deepEqual(state.plain, { retained: 67n*8n, billed: 67n*8n+6n });
  const repeated = [0n,1n,2n].flatMap(g => colliding.map(({ digest }) => ({ generation:g, digest })));
  assert.equal(markerTrace(repeated).group.retained, 294n);
  assert.ok(markerTrace(repeated).group.billed > markerTrace(repeated).plain.billed);
});

test('count all distinct per-generation digests exactly, even with concentrated prefixes', () => {
  const trace = [];
  const all = new Set();
  const granted = new Set();
  for (let i = 0; i < 4096; i++) {
    const digest = createHash('sha256').update(String((i*13)%317)).digest();
    digest[0] %= 16;
    const generation = BigInt(i >> 9);
    trace.push({ digest, generation });
    all.add(digest.toString('hex'));
    granted.add(generation+'-'+digest.toString('hex'));
  }
  for (let cap = 1; cap <= 5; cap++) {
    const r = markerTrace(trace, cap);
    assert.equal(r.accepted, granted.size);
    assert.equal(r.plain.retained, BigInt(all.size)*67n);
    assert.ok(r.group.retained <= r.plain.retained);
    assert.ok(r.primary <= 16);
    assert.ok(r.group.retained <= BigInt(r.primary*(36+31*cap)+67*r.spills));
  }
});

test('input and generation bounds', () => {
  assert.equal(markerTrace([]).group.billed, 0n);
  const max = 3n * ((1n << 64n) - 1n);
  assert.equal(markerTrace([step(1,max)]).accepted, 1);
  for (const cap of [0, 6, 1.5]) assert.throws(() => markerTrace([], cap), RangeError);
  for (const bad of [null, [null], [step(0, -1n)], [step(0, 1)], [step(0, max+1n)],
    [step(1), step(2, 1n)], [{ generation:0n, digest:'a'.repeat(32) }],
    [31,33].map(size => ({ generation:0n, digest:Buffer.alloc(size) }))])
    assert.throws(() => markerTrace(bad), RangeError);
});
