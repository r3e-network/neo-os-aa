const assert = require('node:assert/strict');

// Only for the fixed workflows on this disposable chain. Never load saved receipts.
function calibrate(rows) {
  assert.deepEqual(rows.map(row => row.stage), ['opening', 'payment', 'rotation', 'rotatedPayment'],
    'expected four control stages');
  const budgets = {};
  function quote(stage, measurements) {
    const sum = key => measurements.reduce((total, row) => total + BigInt(row[key]), 0n);
    const cap = sum('systemFee');
    const padded = (sum('gasConsumed') * 105n + 99n) / 100n;
    budgets[stage] = padded < cap ? padded : cap;
  }
  for (const row of rows) {
    const { stage, vmState, gasConsumed, systemFee } = row;
    assert.equal(vmState, 'HALT', stage);
    assert.match(gasConsumed, /^[1-9][0-9]*$/, stage);
    assert.match(systemFee, /^[1-9][0-9]*$/, stage);
    assert.ok(BigInt(gasConsumed) <= BigInt(systemFee), stage);
    quote(stage, [row]);
  }
  quote('openingPayment', rows.slice(0, 2));
  return Object.freeze(budgets);
}

function totals(rows) {
  const sum = key => rows.reduce((total, row) => total + BigInt(row[key]), 0n);
  const system = sum('systemFee');
  const network = sum('networkFee');
  return { systemFee: String(system), networkFee: String(network), fees: String(system + network),
    gasConsumed: String(sum('gasConsumed')), txBytes: rows.reduce((total, row) => total + row.txBytes, 0) };
}

module.exports = { calibrate, totals };
