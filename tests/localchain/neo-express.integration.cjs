const assert = require('node:assert/strict');
const test = require('node:test');
const { mkdir, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const { calibrate, totals } = require('./neo-express-fees.cjs');
const { startExpress } = require('./neo-express-host.cjs');

const { runPayments, runPqRotation, unit } = require('./neo-express-workload.cjs');

test('Neo Express compares standalone and combined SmartAccount payments with live fees', { timeout: 240_000 }, async t => {
  const host = await startExpress();
  t.after(async () => {
    await host.close();
    assert.equal(typeof host.scratch, 'string');
    assert.equal(require('node:fs').existsSync(host.scratch), false, 'temporary Neo Express runtime must be removed');
  });
  const run = (budgets, combine) => runPayments(host, budgets, combine);
  const control = await run();
  const budgets = calibrate(control.results);
  const optimized = await run(budgets, false);
  const combined = await run(budgets, true);
  const runs = { control, optimized, combined };
  assert.equal(new Set(Object.values(runs).flatMap(r => [r.proxy, r.recipient])).size, 6);
  assert.deepEqual(optimized.results.map(r => r.stage), control.results.map(r => r.stage));
  assert.deepEqual(combined.results.map(r => r.stage), ['openingPayment', 'rotation', 'rotatedPayment']);
  const comparison = {};
  for (const [name, report] of Object.entries(runs)) {
    const end = report.results.at(-1);
    assert.equal(end.recipientBalance, String(2n * unit));
    assert.equal(end.epoch, 2);
    assert.equal(end.custodyScheme, 1);
    comparison[name] = totals(report.results);
    assert.equal(BigInt(end.payerBalance) + BigInt(end.recipientBalance) + BigInt(comparison[name].fees),
      BigInt(report.funding.datoshi));
    if (name !== 'control') {
      for (const row of report.results) assert.equal(BigInt(row.systemFee), budgets[row.stage]);
    }
  }
  assert.equal(comparison.optimized.txBytes, comparison.control.txBytes);
  assert.equal(comparison.optimized.gasConsumed, comparison.control.gasConsumed);
  assert.equal(comparison.optimized.networkFee, comparison.control.networkFee);
  assert.ok(BigInt(comparison.optimized.fees) < BigInt(comparison.control.fees));
  assert.ok(BigInt(comparison.combined.fees) < BigInt(comparison.optimized.fees));
  assert.ok(comparison.combined.txBytes < comparison.optimized.txBytes);
  const pqRotation = await runPqRotation(host);
  assert.notEqual(pqRotation.initialPublicDigest, pqRotation.rotatedPublicDigest);
  assert.deepEqual(pqRotation.results.map(row => [row.signingPublicDigest, row.custodyPublicDigest]), [
    [pqRotation.initialPublicDigest, pqRotation.initialPublicDigest],
    [pqRotation.initialPublicDigest, pqRotation.rotatedPublicDigest],
    [pqRotation.rotatedPublicDigest, pqRotation.rotatedPublicDigest],
  ]);
  assert.equal(pqRotation.verificationScript.length, 120);
  assert.equal(pqRotation.recipientVerificationScript.length, 120);
  assert.notEqual(pqRotation.recipientVerificationScript, pqRotation.verificationScript);
  assert.deepEqual(pqRotation.results.map(r => [r.stage, r.signingScheme, r.custodyScheme, r.epoch, r.invocationBytes]), [
    ['openingPayment', 4, 4, 1, 5266],
    ['rotation', 4, 4, 2, 3313],
    ['rotatedPayment', 4, 4, 2, 3313],
  ]);
  const last = pqRotation.results.at(-1);
  assert.equal(last.recipientBalance, String(2n * unit));
  assert.equal(BigInt(last.payerBalance) + 2n * unit + BigInt(totals(pqRotation.results).fees),
    BigInt(pqRotation.funding.datoshi));
  const dir = join(__dirname, 'out');
  await mkdir(dir, { recursive: true });
  const output = join(dir, 'neo-express-verification.json');
  await writeFile(output, JSON.stringify({ ...host.identity, ...control, optimized, combined, comparison, pqRotation }, null, 2) + '\n');
  t.diagnostic(JSON.stringify(comparison));
  t.diagnostic(output);
});
