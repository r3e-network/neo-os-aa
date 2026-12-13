import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { leaseFootprint } from './session-economics.mjs';
import { compareRegrants } from './session-regrants.mjs';

const day = 86_400_000;
const policy = { storagePrice: 100_000, maxTTL: 7 * day };
const grant = (generation, atMs, durationMs = day) => ({ generation, atMs, durationMs });
const first = grant(1n, 0);
const compare = grants => compareRegrants(4, policy, grants);

test('only visible payloads receive the quarter-price rewrite, including the exact deadline', () => {
  for (const delta of [-1, 0, 1]) {
    const pair = compare([first, grant(2n, day + delta)]);
    assert.deepEqual(pair, {
      v1Fee: 212_000_000n, v1Bytes: 2105n,
      markerFee: 6_000_000n, payloadFee: delta > 0 ? 40_860_000n : 25_400_000n,
      candidateFee: delta > 0 ? 46_860_000n : 31_400_000n, overwrites: delta > 0 ? 0 : 1,
      beforeCleanupBytes: 2183n, afterCleanupBytes: 59n,
    });
  }
});

test('a shorter replacement supersedes the old deadline, even on a width transition', () => {
  const result = compare([grant(255n, 0, 100), grant(256n, 10, 1), grant(257n, 12)]);
  assert.equal(result.overwrites, 1);
  assert.equal(result.markerFee, 6_200_000n);
  assert.equal(result.payloadFee, 45_830_000n);
  assert.equal(result.afterCleanupBytes, 60n);
});

test('cold writes agree with study four including long leases, rounding and both EC descriptors', () => {
  for (const scheme of [1, 2, 4]) {
    for (const duration of [1, day * 36.5, day * 97 + 13, day * 365]) {
      const settings = { storagePrice: 99_997, maxTTL: day * 365 };
      const result = compareRegrants(scheme, settings, [grant(1n, 0, duration), grant(2n, duration, duration)]);
      const cold = leaseFootprint(scheme, settings, duration, 1, 1).combined;
      const base = BigInt(scheme === 4 ? 497 : 17) * 99_997n;
      const warm = base * BigInt(Math.max(day * 36.5, duration)) / BigInt(day * 365);
      assert.equal(result.payloadFee, cold.temporaryFee + warm);
      assert.equal(result.beforeCleanupBytes, cold.retainedBytes - 23n);
    }
  }
});

test('all 1024 histories of ten cross-generation updates have the predicted break-even', () => {
  for (let mask = 0; mask < 1024; mask++) {
    const steps = [first];
    let expired = 0;
    for (let bit = 0; bit < 10; bit++) {
      expired += (mask >> bit) & 1;
      steps.push(grant(BigInt(bit + 2), (bit + 1) * day + expired));
    }
    const row = compare(steps);
    assert.equal(row.candidateFee - row.v1Fee, -184_170_000n + 35_700_000n + 15_460_000n * BigInt(expired));
    assert.equal(row.v1Fee < row.candidateFee, expired === 10);
  }
});

test('reject invalid grants and policies instead of costing a forbidden replacement', () => {
  for (const steps of [null, [], [null], [first, grant(1n, day + 1)], [grant(2n, 1), first],
    [first, grant(0n, day)], [grant(1, 0)], [grant(1n << 67n, 0)], [grant(1n, -1)],
    [grant(1n, 1.5)], [grant(1n, Number.MAX_SAFE_INTEGER)], [grant(1n, 1, 0)],
    [grant(1n, 1, 7 * day + 1)]]) assert.throws(() => compare(steps), RangeError);
  for (const maxTTL of [0, 365 * day + 1, 1.5]) {
    assert.throws(() => compareRegrants(4, { ...policy, maxTTL }, [first]), RangeError);
  }
  assert.throws(() => compareRegrants(3, policy, [first]), RangeError);
  assert.throws(() => compareRegrants(4, { ...policy, storagePrice: 0 }, [first]), /storagePrice/);
});

test('reproduce archived results and bracket both ML-DSA-65 break-even points', () => {
  const report = JSON.parse(execFileSync(process.execPath, ['session-regrants.mjs'], {
    cwd: import.meta.dirname, encoding: 'utf8',
  }));
  for (const [name, limit] of [['atDeadline', 53], ['afterDeadline', 11]]) {
    const rows = report[name];
    assert.ok(BigInt(rows[limit - 1].candidateFee) < BigInt(rows[limit - 1].v1Fee));
    assert.ok(BigInt(rows[limit].candidateFee) > BigInt(rows[limit].v1Fee));
  }
  const file = new URL('../docs/engineering/SESSION-REGRANTS.json', import.meta.url);
  assert.deepEqual(report, JSON.parse(readFileSync(file, 'utf8')));
});
