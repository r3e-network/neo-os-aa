import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { compareRegrants } from './session-regrants.mjs';

const source = new URL('../docs/engineering/NATIVE-SESSION-REGRANTS.json', import.meta.url);

test('native VM charges match both model prices and the measured change in execution fees', () => {
  const report = JSON.parse(readFileSync(source, 'utf8'));
  assert.equal(report.storagePrice, 100_000);
  assert.equal(report.maxTTL, 604_800_000);
  const day = 86_400_000;
  const cases = [
    ['before', day - 1, day], ['equal', day, day], ['expired', day + 1, day],
    ['cleaned', day + 2, day], ['shorter', 1, 1], ['unchanged', 1, day - 1],
  ];
  assert.equal(report.rows.length, 2 * cases.length);
  for (const scheme of [1, 4]) {
    const first = { generation: 1n, atMs: 0, durationMs: day };
    const initial = compareRegrants(scheme, report, [first]);
    for (const [name, atMs, durationMs] of cases) {
      const row = report.rows.find(r => r.scheme === scheme && r.name === name);
      assert.ok(row);
      assert.equal(row.atMs, atMs);
      assert.equal(row.durationMs, durationMs);
      assert.equal(row.payloadBytes, scheme === 4 ? 1986 : 67);
      const pair = compareRegrants(scheme, report, [first, { generation: 2n, atMs, durationMs }]);
      assert.equal(BigInt(row.firstStorage), initial.payloadFee);
      assert.equal(BigInt(row.nextStorage), pair.payloadFee - initial.payloadFee);
      assert.ok(row.firstTotal > row.firstStorage);
      assert.equal(row.firstTotal - row.nextTotal, row.firstStorage - row.nextStorage);
      assert.equal(row.oldPhysical, name !== 'cleaned');
      assert.equal(row.oldReadable, pair.overwrites === 1);
      assert.equal(row.atExpiryBytes, Number(pair.beforeCleanupBytes - pair.afterCleanupBytes));
      assert.equal(row.afterExpiryBytes, 0);
    }
  }
});

test('a single key lease and independent grants amortize only for the larger key in this window', () => {
  const report = JSON.parse(readFileSync(source, 'utf8'));
  assert.equal(report.windows.length, 4);
  for (const scheme of [1, 4]) {
    for (const gap of [0, 1]) {
      const window = report.windows.find(w => w.gap === gap && w.scheme === scheme);
      assert.equal(window.keyStorage, scheme === 4 ? 20_100_000 : 910_000);
      assert.equal(window.liveBytes, scheme === 4 ? 2191 : 272);
      assert.equal(window.retainedBytes, 100);
      assert.equal(window.grants.length, 7);
      const history = [];
      for (const [i, row] of window.grants.entries()) {
        const durationMs = 43_200_000;
        const atMs = i * (durationMs + gap);
        assert.equal(row.atMs, atMs);
        assert.equal(row.untilMs, atMs + durationMs);
        assert.equal(row.writeFee, i === 0 ? 10_000_000 : 1_100_000);
        history.push({ generation: BigInt(i + 1), atMs, durationMs });
        const combined = compareRegrants(scheme, report, history);
        const split = BigInt(window.keyStorage + 10_000_000 + i * 1_100_000);
        assert.equal(split < combined.candidateFee, scheme === 4 && i > 0);
        assert.equal(row.cumulativeStorage, Number(split));
        assert.ok(row.readTotal > 0);
        if (i === 6 && scheme === 4) {
          assert.equal(combined.candidateFee, gap ? 149_510_000n : 56_750_000n);
          assert.equal(split, 36_700_000n);
        }
      }
    }
  }
});
