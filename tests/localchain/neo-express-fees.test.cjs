const assert = require('node:assert/strict');
const test = require('node:test');
const { calibrate, totals } = require('./neo-express-fees.cjs');

function receipts() {
  return ['opening', 'payment', 'rotation', 'rotatedPayment'].map((stage, i) => ({
    stage, vmState: 'HALT', gasConsumed: ['101', '19', '100', '199'][i],
    systemFee: '200', networkFee: '10', txBytes: 300 + i,
  }));
}

test('rounds up in datoshi, caps headroom and rounds the combined cost once', () => {
  assert.deepEqual(calibrate(receipts()), {
    opening: 107n, payment: 20n, rotation: 105n, rotatedPayment: 200n, openingPayment: 126n,
  });
});

test('requires exactly one successful measurement for each control stage in order', () => {
  for (const rows of [receipts().slice(1), receipts().reverse(), [...receipts(), ...receipts()]])
    assert.throws(() => calibrate(rows), /stages/);
  for (const patch of [{ vmState: 'FAULT' }, { gasConsumed: '201' }, { gasConsumed: '0' },
    { gasConsumed: '-1' }, { gasConsumed: '1.1' }, { systemFee: '02' }, { gasConsumed: null }]) {
    const rows = receipts();
    Object.assign(rows[1], patch);
    assert.throws(() => calibrate(rows), /payment/);
  }
});

test('sums declared fees independently of consumption with integer precision', () => {
  const rows = receipts();
  rows[0].systemFee = '9007199254740993';
  assert.deepEqual(totals(rows), { systemFee: '9007199254741593', networkFee: '40',
    fees: '9007199254741633', gasConsumed: '419', txBytes: 1206 });
});
