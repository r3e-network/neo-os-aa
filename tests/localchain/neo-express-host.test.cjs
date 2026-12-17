const assert = require('node:assert/strict');
const test = require('node:test');
const { startExpress, waitForFirstBlock, expressSettings } = require('./neo-express-host.cjs');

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

test('one Iara height configures the complete release including genesis', () => {
  for (const height of [0, 1, 12, 0xffffffff]) {
    const settings = expressSettings(height);
    assert.deepEqual(Object.entries(settings).filter(([key]) => key.startsWith('protocol.')),
      [['protocol.Hardforks.HF_Iara', String(height)]]);
  }
});

test('an obsolete split schedule fails before building the runtime', async () => {
  await assert.rejects(startExpress(4, { activationHeight: 1, paymasterHeight: 1 }), /Only activationHeight/);
});

test('the reduced storage price is explicit and isolated to the UOV test network', () => {
  assert.equal(expressSettings(0)['policy.StorageFeeFactor'], undefined);
  assert.equal(expressSettings(0, 10_000)['policy.StorageFeeFactor'], '10000');
  assert.equal(expressSettings(0, 10_000_000)['policy.StorageFeeFactor'], '10000000');
  for (const price of [0, -1, 0.5, '10000', 10_000_001, 2 ** 32])
    assert.throws(() => expressSettings(0, price), /storage price/);
});
