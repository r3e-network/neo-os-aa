const test = require('node:test');
const assert = require('node:assert/strict');
const { mkdir, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const { startExpress } = require('./neo-express-host.cjs');
const { runPackProbe } = require('./marker-pack.cjs');

test('four validators agree on packed, overflow and renewed markers', { timeout: 480_000 }, async t => {
  const host = await startExpress(4);
  t.after(() => host.close());
  const report = await runPackProbe(host);
  assert.equal(report.consensusNodes, 4);
  assert.equal(report.rejectedShapes, 4);
  assert.deepEqual(report.steps.map(r => r.accepted), [1,1,1,1,1,0,0,1,1,1,1,1,0]);
  assert.equal(report.advance.result, 256);
  assert.deepEqual(report.steps.map(r => r.retained), [67,98,129,160,227,227,227,294,361,361,268,299,299]);
  for (const step of report.steps) {
    assert.equal(step.plain.txBytes, step.group.txBytes);
    assert.equal(step.plain.networkFee, step.group.networkFee);
    for (const row of [step.plain, step.group]) {
      assert.equal(row.result, step.accepted);
      assert.equal(row.vmState, 'HALT');
      assert.equal(row.systemFee, row.gasConsumed);
      assert.deepEqual(row.validators, [0, 1, 2, 3]);
    }
  }
  const dir = join(__dirname, 'out');
  await mkdir(dir, { recursive: true });
  await writeFile(join(dir, 'neo-express-marker-pack.json'), JSON.stringify(report, null, 2) + '\n');
});
