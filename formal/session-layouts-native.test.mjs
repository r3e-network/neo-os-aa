import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readFileSync } from 'node:fs';
import { createHash } from 'node:crypto';
import { compareRegrants } from './session-regrants.mjs';

const fee = quote => quote.system + quote.network;
function checkBatch(batch, single) {
  assert.ok(fee(batch) < 8 * fee(single));
  // FeeConsumed rounds up once per transaction. Eight separate ceilings can add up to seven units.
  const rounding = 8 * single.system - batch.system;
  assert.ok(rounding >= 0 && rounding <= 7);
}
const read = file => readFileSync(new URL(file, import.meta.url));
const report = JSON.parse(read('../docs/engineering/NATIVE-SESSION-LAYOUTS.json'));

test('the second owner reproduces every billed transaction with only the witness price changed', () => {
  const count = report.series.length * (7 * 2 + 1) + report.baseline.length * (7 + 6 + 2);
  assert.equal(report.pqOwner?.compared, count);
  assert.equal(report.pqOwner.extraBytes, 3309 - 64 + 1 + 2);
  assert.ok(report.pqOwner.extraNetwork > report.pqOwner.extraBytes * report.feePerByte);
  assert.equal(report.pqOwner.extraSystem, 0);
});

test('each candidate has a full time series, identical read results and a single owner witness price', () => {
  assert.equal(report.series.length, 12);
  assert.equal(report.sourceHash, createHash('sha256').update(read('../tests/localchain/LeaseLayoutProbe.cs')
    .toString().replaceAll('\r\n', '\n')).digest('hex'));
  const rates = new Set();
  for (const scheme of [1, 4]) for (const gap of [0, 1]) {
    const runs = report.series.filter(s => s.scheme === scheme && s.gap === gap);
    assert.deepEqual(runs.map(s => s.layout), [1, 2, 3]);
    for (const run of runs) {
      const extra = scheme === 4 ? 1919 : 0;
      assert.equal(run.live, [0, 264, 272, 362][run.layout] + extra);
      assert.equal(run.clean, run.layout === 2 ? 100 : 59);
      assert.equal(run.interim, [0, 59, 272 + extra, 231 + extra][run.layout]);
      assert.equal(run.rows.length, 7);
      for (const [i, row] of run.rows.entries()) {
        assert.equal(row.atMs, i * (43_200_000 + gap));
        for (const receipt of [row.grant, row.read]) {
          assert.ok(receipt.system > 0 && receipt.network > 0 && receipt.bytes > 0);
          rates.add(receipt.network - report.feePerByte * receipt.bytes);
        }
        assert.equal(row.read.bytes, runs[0].rows[i].read.bytes);
        if (i && run.layout !== 1)
          // The larger script also moves the transaction's VarBytes prefix from one to three bytes.
          assert.equal(run.rows[0].grant.bytes - row.grant.bytes, scheme === 4 ? 1924 : 2);
      }
    }
    const total = (run, reads) => run.rows.reduce((sum, r) => sum + fee(r.grant) + reads * fee(r.read), 0);
    for (const run of runs) {
      assert.equal(run.grantTotal, total(run, 0));
      assert.equal(run.readTotal, total(run, 1) - total(run, 0));
      checkBatch(run.batch, run.rows[6].read);
    }
    const [combined, persistent, separate] = runs;
    assert.ok(separate.readTotal > persistent.readTotal);
    assert.ok(separate.readTotal > combined.readTotal);
    const switchAt = scheme === 4 ? (gap ? 4700 : 1498) : (gap ? 472 : 152);
    for (const reads of [0, 1, switchAt - 1, switchAt, 10_000]) {
      assert.equal(total(combined, reads) < total(persistent, reads), reads >= switchAt);
      assert.ok(total(persistent, reads) < total(separate, reads));
    }
    const cold = report.series.find(s => s.scheme === scheme && s.gap === 1 && s.layout === 1);
    const hot = report.series.find(s => s.scheme === scheme && s.gap === 0 && s.layout === 1);
    const price = g => compareRegrants(scheme, report, Array.from({ length: 7 }, (_, i) => ({
      atMs: i * (43_200_000 + g), durationMs: 43_200_000, generation: BigInt(i + 1),
    }))).candidateFee;
    assert.equal(cold.grantTotal - hot.grantTotal, Number(price(1) - price(0)));
  }
  assert.equal(rates.size, 1);
  assert.ok([...rates][0] > 0);
});

test('native v1 records real owner transactions and isolates the cost of advancing generations', () => {
  assert.deepEqual(report.baseline.map(s => [s.scheme, s.registered]), [[1, false], [1, true], [4, false], [4, true]]);
  for (const base of report.baseline) {
    assert.equal(base.rows.length, 7);
    assert.equal(base.advance.length, 6);
    assert.equal(base.rows[0].bytes > base.rows[1].bytes, !base.registered);
    assert.ok(base.rows[0].system > base.rows[1].system);
    for (const quote of [...base.rows, ...base.advance])
      assert.ok(quote.bytes > 0 && quote.network > 0 && quote.system > 0);
    assert.equal(base.grantTotal, base.rows.reduce((sum, v) => sum + fee(v), 0));
    checkBatch(base.batch, base.read);
    const peer = report.baseline.find(b => b.scheme === base.scheme && b.registered !== base.registered);
    assert.deepEqual(base.rows.slice(1), peer.rows.slice(1));
    assert.deepEqual(base.read, peer.read);
  }
});
