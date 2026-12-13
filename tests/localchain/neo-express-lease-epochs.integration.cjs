const test = require('node:test');
const assert = require('node:assert/strict');
const { mkdir, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const { startExpress } = require('./neo-express-host.cjs');
const { runEpochProbe } = require('./temporary-probe.cjs');

test('all four nodes retain the later generation through expiry of the earlier one', { timeout: 480_000 }, async t => {
  assert.equal(typeof runEpochProbe, 'function');
  const host = await startExpress(4);
  t.after(() => host.close());
  const report = await runEpochProbe(host);
  assert.equal(report.consensusNodes, 4);
  const { control, earlier, later } = report.rows;
  assert.equal(control.keyBytes, 52);
  assert.equal(earlier.keyBytes, 61);
  assert.equal(later.keyBytes, 61);
  assert.equal(earlier.keyHex.slice(0, 40), later.keyHex.slice(0, 40));
  assert.equal(earlier.keyHex.slice(58), later.keyHex.slice(58));
  assert.equal(earlier.keyHex.slice(0, 40) + earlier.keyHex.slice(58), control.keyHex);
  assert.equal(BigInt('0x' + earlier.keyHex.slice(40,58)) + 1n, BigInt('0x' + later.keyHex.slice(40,58)));
  for (const [label, row] of Object.entries(report.rows)) {
    assert.equal(row.vmState, 'HALT');
    assert.equal(row.valueBytes, 1986);
    assert.equal(row.recordBytes + row.indexBytes, label === 'control' ? 2124 : 2142);
    assert.equal(row.txBytes - control.txBytes, row.keyBytes - control.keyBytes);
    const delta = BigInt(row.keyBytes - control.keyBytes);
    assert.equal(BigInt(row.gasConsumed) - BigInt(control.gasConsumed), delta * BigInt(report.storagePrice) / 10n);
    assert.equal(BigInt(row.networkFee) - BigInt(control.networkFee), delta * BigInt(report.feePerByte));
    assert.deepEqual(row.observers.map(o => o.node), [0, 1, 2, 3]);
    for (const { before, after } of row.observers) {
      const keep = label !== 'earlier';
      assert.deepEqual(before, { readable: true, record: true, index: true });
      assert.deepEqual(after, { readable: keep, record: keep, index: keep });
    }
  }
  assert.ok(report.crossing.parent.time <= earlier.validTill);
  assert.ok(report.crossing.block.time > earlier.validTill && report.crossing.block.time < later.validTill);
  assert.equal(report.crossing.parent.hash, report.crossing.block.previousblockhash);
  const dir = join(__dirname, 'out');
  await mkdir(dir, { recursive: true });
  await writeFile(join(dir, 'neo-express-lease-epochs.json'), JSON.stringify(report, null, 2) + '\n');
});
