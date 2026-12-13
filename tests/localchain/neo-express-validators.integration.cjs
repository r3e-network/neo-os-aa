const test = require('node:test');
const assert = require('node:assert/strict');
const { existsSync } = require('node:fs');
const { mkdir, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const { startExpress } = require('./neo-express-host.cjs');
const { runPayments, runPqRotation } = require('./neo-express-workload.cjs');
const { runThresholds } = require('./neo-express-threshold.cjs');
const { observeTransaction } = require('./validator-agreement.cjs');

test('four dBFT nodes finalize the same SmartAccount history', { timeout: 600_000 }, async t => {
  const host = await startExpress(4);
  t.after(async () => {
    await host.close();
    assert.equal(existsSync(host.scratch), false);
  });
  assert.equal(host.nodes.length, 4);
  const observations = [];
  const payments = await runPayments(host, undefined, false, async input => {
    observations.push(await observeTransaction(host, input));
  });
  assert.deepEqual(observations.map(r => r.receipt.txid), payments.results.map(r => r.txid));
  assert.deepEqual(payments.results.map(r => r.epoch), [1, 1, 2, 2]);
  assert.deepEqual(payments.results.map(r => r.custodyScheme), [4, 4, 1, 1]);
  assert.equal(payments.results.at(-1).recipientBalance, '200000000');
  const thresholds = await runThresholds(host, async input => {
    observations.push(await observeTransaction(host, input));
  });
  assert.deepEqual(thresholds.map(r => [r.m, r.n]), [[4, 5], [10, 10]]);
  assert.equal(thresholds[0].results.at(-1).stage, 'register-next-five');
  assert.equal(thresholds[0].results.at(-1).registrations, 5);
  for (const report of thresholds) {
    const { m, n } = report;
    const paid = report.results.filter(r => r.stage.includes('-payment-'));
    assert.equal(report.results.length, m === n ? 2 : 7);
    assert.equal(paid.length, m === n ? 1 : 5);
    assert.equal(new Set(paid.map(r => r.mask)).size, paid.length);
    assert.equal(report.results[0].registrations, 5);
    assert.ok(report.results.every(r => BigInt(r.systemFee) <= 2_000_000_000n));
    assert.equal(report.results[0].invocationBytes, 3 + 5 + n * 1953 + m * 3309);
    for (const row of report.results.slice(1)) {
      assert.equal(row.invocationBytes, 6 + m * 3309);
      assert.equal(row.mask.toString(2).replaceAll('0', '').length, m);
    }
  }
  const all = [payments, ...thresholds].flatMap(r => r.results);
  assert.deepEqual(observations.map(r => r.receipt.txid), all.map(r => r.txid));
  assert.equal(new Set(all.map(r => r.txid)).size, 13);
  assert.equal(new Set(observations.flatMap(r => r.observers.flatMap(o => o.signers))).size, 4);
  const evidence = { ...host.identity, payments, thresholds, validators: host.validators, observations };
  const dir = join(__dirname, 'out');
  await mkdir(dir, { recursive: true });
  await writeFile(join(dir, 'neo-express-validators.json'), JSON.stringify(evidence, null, 2) + '\n');
  const pqObservations = [];
  const rotation = await runPqRotation(host, async input => {
    pqObservations.push(await observeTransaction(host, input));
  });
  assert.deepEqual(pqObservations.map(r => r.receipt.txid), rotation.results.map(r => r.txid));
  assert.deepEqual(rotation.results.map(r => r.epoch), [1, 2, 2]);
  assert.deepEqual(rotation.results.map(r => r.custodyScheme), [4, 4, 4]);
  const rotationEvidence = { ...host.identity, ...rotation, validators: host.validators, observations: pqObservations };
  await writeFile(join(dir, 'neo-express-pq-rotation.json'), JSON.stringify(rotationEvidence, null, 2) + '\n');
  t.diagnostic('Verified ' + (observations.length + pqObservations.length) + ' blocks on all four validators');
});
