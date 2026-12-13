const test = require('node:test');
const assert = require('node:assert/strict');
const { mkdir, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const { startExpress } = require('./neo-express-host.cjs');
const { runSweepProbe } = require('./marker-probe.cjs');

test('four validators agree on bounded removal of only the previous generation', { timeout: 480_000 }, async t => {
  const host = await startExpress(4);
  t.after(() => host.close());
  const report = await runSweepProbe(host);
  assert.equal(report.consensusNodes, 4);
  assert.equal(report.rejectedShapes, 6);
  assert.equal(report.quotes.length, 32);
  for (const [index, quote] of report.quotes.entries()) {
    for (const method of ['named', 'range']) {
      assert.equal(quote[method].removed, index + 1);
      assert.ok(BigInt(quote[method].networkFee) > 0n);
      assert.ok(BigInt(quote[method].gasConsumed) > 0n);
    }
  }
  assert.deepEqual(report.batches.map(b => b.removed), [1, 8, 13, 32, 0]);
  for (const batch of report.batches) {
    if (batch.removed) {
      for (const method of ['named', 'range']) {
        const { txBytes, gasConsumed, networkFee, removed } = batch[method];
        assert.deepEqual(report.quotes[removed - 1][method], { txBytes, gasConsumed, networkFee, removed });
      }
    }
    for (const receipt of [batch.named, batch.range]) {
      assert.equal(receipt.vmState, 'HALT');
      assert.equal(receipt.removed, batch.removed);
      assert.equal(receipt.systemFee, receipt.gasConsumed);
      assert.ok(BigInt(receipt.networkFee) > 0n);
      assert.deepEqual(receipt.validators, [0, 1, 2, 3]);
    }
    assert.ok(batch.named.txBytes > batch.range.txBytes);
    assert.equal(BigInt(batch.named.networkFee) - BigInt(batch.range.networkFee),
      BigInt(batch.named.txBytes - batch.range.txBytes) * BigInt(report.feePerByte));
  }
  assert.deepEqual(report.states.map(s => s.oldPerLayout), [54, 53, 45, 32, 0, 0]);
  for (const state of report.states) {
    assert.deepEqual(state.validators, [0, 1, 2, 3]);
    assert.equal(state.currentPerLayout, 1);
    assert.equal(state.otherOwnerPerLayout, 1);
  }
  const dir = join(__dirname, 'out');
  await mkdir(dir, { recursive: true });
  await writeFile(join(dir, 'neo-express-marker-sweep.json'), JSON.stringify(report, null, 2) + '\n');
});
