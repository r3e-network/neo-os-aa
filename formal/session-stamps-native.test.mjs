import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { stampTrace } from './session-stamps.mjs';
import { markerTrace } from './session-markers.mjs';

const archive = new URL('../docs/engineering/NATIVE-SESSION-STAMPS.json', import.meta.url);
const max = 3n * (2n ** 64n - 1n);
const cases = [[null, 1n], [1n, 1n], [1n, 2n], [255n, 256n], [256n, 257n],
  [16777215n, 16777216n], [1n, max], [max - 1n, max]];

test('the target integer width is a tight reuse budget for all nine positive widths', () => {
  const digest = Buffer.alloc(32);
  for (let width = 1; width <= 9; width++) {
    const generation = 1n << BigInt((width - 1) * 8);
    const row = { generation, digest };
    assert.equal(stampTrace([row]).billed, 58n + BigInt(width));
    let peak = 0n;
    for (let priorWidth = 1; priorWidth <= width; priorWidth++) {
      const old = priorWidth === 1 ? 0n : 1n << BigInt((priorWidth - 1) * 8);
      const prior = { generation: old, digest };
      const end = old === generation ? { generation: generation + 1n, digest } : row;
      const delta = stampTrace([prior, end]).billed - stampTrace([prior]).billed;
      assert.ok(delta <= BigInt(width));
      if (delta > peak) peak = delta;
    }
    assert.equal(peak, BigInt(width));
    assert.equal(peak > 3n, generation >= 2n ** 24n);
  }
});

test('365 committed writes have the expected cumulative storage charge and width transition', () => {
  const data = JSON.parse(readFileSync(archive, 'utf8'));
  const digest = Buffer.alloc(32);
  const steps = Array.from({ length: 365 }, (_, i) => ({ generation: BigInt(i + 1), digest }));
  const price = BigInt(data.storagePrice);
  const fixed = markerTrace(steps).plain;
  const compact = stampTrace(steps);
  assert.equal(BigInt(data.committed.fixed.total), fixed.billed * price);
  assert.equal(BigInt(data.committed.compact.total), compact.billed * price);
  assert.equal(BigInt(data.committed.fixed.at256), 3n * price);
  assert.equal(BigInt(data.committed.compact.at256), 2n * price);
});

test('native marker observations match both independent byte models, including the maximum jump', () => {
  const data = JSON.parse(readFileSync(archive, 'utf8'));
  const paper = readFileSync(new URL('../docs/engineering/SESSION-STORAGE-RESEARCH.zh-CN.md', import.meta.url), 'utf8');
  const median = values => {
    const sorted = [...values].sort((a, b) => a - b);
    const middle = sorted.length / 2;
    return Math.round((sorted[middle - 1] + sorted[middle]) / 2);
  };
  assert.match(data.neoSha256, /^[0-9a-f]{64}$/);
  assert.equal(data.storagePrice, 100000);
  assert.equal(data.batch, 1024);
  assert.equal(data.samples, 24);
  assert.equal(data.warmup, 4);
  const table = paper.split('### 原生存储扣费与运行时间')[1].split('### 钱包如何')[0]
    .split(/\r?\n/).filter(line => line.startsWith('|')).slice(2);
  assert.equal(table.length, cases.length);
  assert.equal(data.cases.length, cases.length);
  const digest = Buffer.alloc(32);
  for (const [i, { before, after, fixed, compact }] of data.cases.entries()) {
    const [from, to] = cases[i];
    assert.deepEqual([before, after], [from?.toString() ?? null, String(to)]);
    const prior = from === null ? [] : [{ generation: from, digest }];
    const trace = [...prior, { generation: to, digest }];
    const expected = [
      markerTrace(trace).plain.billed - markerTrace(prior).plain.billed,
      stampTrace(trace).billed - stampTrace(prior).billed,
    ];
    for (const [index, run] of [fixed, compact].entries()) {
      assert.equal(BigInt(run.datoshi), expected[index] * BigInt(data.storagePrice));
      assert.equal(run.nsPerOp.length, data.samples);
      assert.equal(run.bytesPerOp.length, data.samples);
      assert.ok(run.nsPerOp.every(n => Number.isFinite(n) && n > 0));
      assert.ok(run.bytesPerOp.every(n => Number.isFinite(n) && n >= 0));
    }
    const times = [fixed, compact].map(run => median(run.nsPerOp));
    const bytes = [fixed, compact].map(run => median(run.bytesPerOp));
    assert.ok(table[i].endsWith(`| ${expected.join(' / ')} | ${times.join(' / ')} | ${bytes.join(' / ')} |`), table[i]);
  }
});
