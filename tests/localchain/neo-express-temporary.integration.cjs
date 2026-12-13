const test = require('node:test');
const assert = require('node:assert/strict');
const { mkdir, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const { startExpress } = require('./neo-express-host.cjs');
const { runProbe } = require('./temporary-probe.cjs');

test('Huyao temporary storage prices the payload and clears both records after expiration', { timeout: 420_000 }, async t => {
  const host = await startExpress();
  t.after(() => host.close());
  const report = await runProbe(host);
  const { control, long, short, combined } = report.rows;
  assert.equal(report.keyBytes, 52);
  assert.equal(long.valueBytes, 1953);
  assert.equal(short.valueBytes, long.valueBytes);
  assert.equal(combined.valueBytes, short.valueBytes + 33);
  assert.equal(short.gasConsumed, long.gasConsumed);
  assert.equal(long.txBytes, short.txBytes);
  const rate = BigInt(report.storagePrice);
  for (const row of Object.values(report.rows)) {
    assert.equal(row.vmState, 'HALT');
    assert.equal(row.recordBytes, 61 + 8 + row.valueBytes);
    assert.equal(row.indexBytes, 69);
    assert.equal(row.recordBytes + row.indexBytes, 138 + row.valueBytes);
    assert.ok(row.blockTime < row.validTill);
    assert.ok(row.validTill - row.blockTime <= report.maxTTL);
    assert.ok(row.validTill - row.blockTime <= 365 * 86400000 / 10);
    const difference = BigInt(row.valueBytes - control.valueBytes);
    assert.equal(BigInt(row.gasConsumed) - BigInt(control.gasConsumed), difference * rate / 10n);
    assert.equal(row.txBytes - control.txBytes, Number(difference));
    assert.equal(BigInt(row.networkFee) - BigInt(control.networkFee), difference * BigInt(report.feePerByte));
    assert.deepEqual(row.before, { readable: true, record: true, index: true });
  }
  assert.ok(report.after.time > short.validTill && report.after.time < long.validTill);
  assert.deepEqual(short.after, { readable: false, record: false, index: false });
  for (const retained of [control, long, combined]) assert.deepEqual(retained.after, retained.before);
  const dir = join(__dirname, 'out');
  await mkdir(dir, { recursive: true });
  await writeFile(join(dir, 'neo-express-temporary.json'), JSON.stringify(report, null, 2) + '\n');
});
