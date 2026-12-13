const test = require('node:test');
const assert = require('node:assert/strict');
const { mkdir, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const { startExpress } = require('./neo-express-host.cjs');
const { runThresholds } = require('./neo-express-threshold.cjs');
const { observeTransaction } = require('./validator-agreement.cjs');
const { unit } = require('./neo-express-workload.cjs');

test('one prior registration suffices for 10-of-10 at the local 20 GAS limit', { timeout: 600_000 }, async t => {
  const host = await startExpress(4);
  t.after(() => host.close());
  const observations = [];
  async function measure(count) {
    const thresholds = await runThresholds(host, async input => {
      observations.push(await observeTransaction(host, input));
    }, count);
    const registration = thresholds[0].results.at(-1);
    const [opening, payment] = thresholds[1].results;
    assert.equal(registration.registrations, count);
    assert.equal(opening.registrations, 10 - count);
    assert.ok(registration.height < opening.height);
    assert.equal(opening.mask, 1023);
    assert.equal(opening.invocationBytes, 52628);
    assert.equal(payment.invocationBytes, 33096);
    assert.equal(payment.recipientBalance, String(unit));
    for (const row of [registration, opening])
      assert.ok(BigInt(row.systemFee) <= 20n * unit);
    return { thresholds, registration, opening, payment };
  }
  const control = await measure(5);
  const minimal = await measure(1);
  assert.notEqual(control.thresholds[1].accountId, minimal.thresholds[1].accountId);
  assert.equal(observations.length, 18);
  const keyStorage = 1990n * 100_000n;
  const accountStorage = (45n + 92n + 348n) * 100_000n;
  assert.ok(10n * keyStorage + accountStorage > 20n * unit);
  assert.equal(BigInt(minimal.opening.gasConsumed) - BigInt(control.opening.gasConsumed), 4n * keyStorage);
  for (const field of ['txBytes', 'networkFee', 'gasConsumed'])
    assert.equal(control.payment[field], minimal.payment[field]);
  const sum = (trial, field) => BigInt(trial.registration[field]) + BigInt(trial.opening[field]);
  for (const field of ['txBytes', 'networkFee', 'gasConsumed', 'systemFee']) {
    const saving = sum(control, field) - sum(minimal, field);
    assert.ok(saving > 0n, field);
    t.diagnostic(field + ' saved across registration and opening = ' + saving);
  }
  const report = { ...host.identity, networkMagic: host.networkMagic, genesisHash: host.genesisHash,
    validators: host.validators, control: control.thresholds, minimal: minimal.thresholds, observations };
  const dir = join(__dirname, 'out');
  await mkdir(dir, { recursive: true });
  await writeFile(join(dir, 'neo-express-threshold-cost.json'), JSON.stringify(report, null, 2) + '\n');
});
