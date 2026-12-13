import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { markerTrace } from './session-markers.mjs';
import { encodeStamp, decodeStamp, stampTrace } from './session-stamps.mjs';

const max = 3n * (2n ** 64n - 1n);
const digest = i => createHash('sha256').update('session-marker-' + i).digest();
const step = (generation, i = 0) => ({ generation, digest: digest(i) });

test('unsigned widths round trip at every byte boundary, including the 66-bit maximum', () => {
  for (let width = 1; width <= 9; width++) {
    const first = width === 1 ? 0n : 1n << BigInt(8 * (width - 1));
    const last = width === 9 ? max : (1n << BigInt(8 * width)) - 1n;
    for (const n of [first, first + 1n, last - 1n, last]) {
      const encoded = encodeStamp(n);
      assert.equal(encoded.length, width);
      assert.equal(encoded.toString('hex'), n.toString(16).padStart(width * 2, '0'));
      assert.equal(decodeStamp(Uint8Array.from(encoded)), n);
    }
  }
  for (const n of [null, 1, -1n, max + 1n]) assert.throws(() => encodeStamp(n), RangeError);
  for (const row of [null, [], Buffer.alloc(0), Buffer.of(0, 1), Buffer.alloc(10, 1),
    Buffer.from((max + 1n).toString(16).padStart(18, '0'), 'hex')])
    assert.throws(() => decodeStamp(row), RangeError);
});

test('the growth surcharge can exceed the fixed fee even though cumulative bytes cannot', () => {
  assert.deepEqual(stampTrace([]), { accepted: 0, retained: 0n, billed: 0n, peakReuse: 0n });
  for (let i = 1; i <= 9; i++) {
    for (let j = i; j <= 9; j++) {
      const from = 1n << BigInt(8 * (i - 1));
      const to = (1n << BigInt(8 * (j - 1))) + 1n;
      const trace = [step(from), step(from), step(to), step(to)];
      const result = stampTrace(trace);
      const reuse = BigInt(Math.ceil((1 + i) / 4) + j - i);
      assert.deepEqual(result, { accepted: 2, retained: BigInt(58 + j), billed: BigInt(58 + i) + reuse, peakReuse: reuse });
      assert.ok(result.billed <= markerTrace(trace).plain.billed);
    }
  }
  assert.equal(stampTrace([step(0n), step(max)]).peakReuse, 9n);
  for (const trace of [null, [null], [step(1n), step(0n)], [step(max + 1n)],
    ...[0, 31, 33].map(n => [{ generation: 0n, digest: Buffer.alloc(n) }])])
    assert.throws(() => stampTrace(trace), RangeError);
});

test('replay each recorded allocation decision with a separate map per account', () => {
  const archive = JSON.parse(readFileSync(new URL('../docs/engineering/NEO-EXPRESS-MARKER-PACK.json', import.meta.url)));
  const accounts = new Map();
  for (const row of archive.steps) {
    const trace = accounts.get(row.owner) ?? [];
    const before = stampTrace(trace);
    trace.push({ generation: BigInt(row.generation), digest: Buffer.from(row.digest, 'hex') });
    const after = stampTrace(trace);
    assert.equal(after.accepted - before.accepted, row.accepted);
    if (!row.accepted) assert.deepEqual(after, before);
    assert.ok(after.billed <= markerTrace(trace).plain.billed);
    accounts.set(row.owner, trace);
  }
  assert.equal(accounts.size, 2);
  assert.equal(archive.steps.length, 13);
  assert.equal([...accounts.values()].reduce((count, trace) => count + stampTrace(trace).accepted, 0), 10);
});

test('the six published comparisons match both layouts across the 255 to 256 transition', () => {
  const paper = readFileSync(new URL('../docs/engineering/SESSION-STORAGE-RESEARCH.zh-CN.md', import.meta.url), 'utf8');
  const amounts = record => [record.retained, record.billed].map(n => n.toLocaleString('en-US')).join(' / ');
  for (const [name, generations, count, repeat, retained, billed] of [
    ['第一代均为新键', 1, 365, false, 21535n, 21535n],
    ['两代重复同一批', 2, 365, true, 21535n, 21900n],
    ['五代重复同一批', 5, 365, true, 21535n, 22995n],
    ['五代均为新键', 5, 365, false, 107675n, 107675n],
    ['365 代仅复用一把', 365, 1, true, 60n, 424n],
    ['365 代每次用新键', 365, 1, false, 21645n, 21645n],
  ]) {
    const trace = Array.from({ length: count * generations }, (_, i) =>
      step(BigInt(Math.floor(i / count) + (count === 1 ? 1 : 0)), repeat ? i % count : i));
    const result = stampTrace(trace);
    const { plain, group } = markerTrace(trace);
    assert.equal(result.accepted, trace.length);
    assert.equal(result.retained, retained);
    assert.equal(result.billed, billed);
    assert.ok(billed < plain.billed);
    assert.ok(paper.includes(`| ${name} | ${amounts(plain)} | ${amounts(result)} | ${amounts(group)} |`), name);
  }
});
