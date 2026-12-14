const assert = require('node:assert/strict');
const test = require('node:test');
const { startExpress, waitForFirstBlock } = require('./neo-express-host.cjs');

function observer(counts, first = 'agreed') {
  return { rpc: async (method, args) => {
    if (method === 'getblockcount') return counts.length === 1 ? counts[0] : counts.shift();
    assert.equal(method, 'getblockhash');
    assert.deepEqual(args, [1]);
    assert.ok(counts[0] > 1);
    return first;
  } };
}

test('four-validator readiness waits for the last observer to leave genesis', async () => {
  const delayed = [1, 1, 2];
  await waitForFirstBlock([observer([3]), observer([2]), observer([4]), observer(delayed)]);
  assert.deepEqual(delayed, [2]);
});

test('startup fails on a different first block or a stalled validator', async () => {
  await assert.rejects(waitForFirstBlock([observer([2]), observer([2], 'other')]), /disagree/);
  await assert.rejects(waitForFirstBlock([observer([1])], 0), /height 1/);
});

test('invalid activation settings are rejected before any runtime is built', async () => {
  for (const paymasterHeight of [-1, 0, 1.5, 2 ** 32]) {
    await assert.rejects(startExpress(4, { activationHeight: 1, paymasterHeight }), /Paymaster requires/);
  }
});
