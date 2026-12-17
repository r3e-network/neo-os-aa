import assert from 'node:assert/strict';
import { test } from 'node:test';
import { readFileSync } from 'node:fs';
import { footprint, dailyWitness, leaseFootprint, sweepPlan } from './session-economics.mjs';
import { estimateProxyWitnessFee } from '../shared/nativeSmartAccount.mjs';
import { sessionLeaseKey, markerSweep, leaseClock } from './session-epochs.mjs';

const price = 100_000n;

test('four-node marker receipts anchor the quote curve and the single-generation estimate', () => {
  const report = JSON.parse(readFileSync(new URL('../docs/engineering/NEO-EXPRESS-MARKER-SWEEP.json', import.meta.url)));
  const cost = row => BigInt(row.networkFee) + BigInt(row.gasConsumed);
  const prices = key => report.quotes.map((row, i) => {
    assert.equal(row[key].removed, i + 1);
    return cost(row[key]);
  });
  const named = prices('named');
  const range = prices('range');
  assert.equal(report.feePerByte, 1000);
  assert.deepEqual(report.states.map(s => s.oldPerLayout), [54, 53, 45, 32, 0, 0]);
  for (const state of report.states) {
    assert.deepEqual(state.validators, [0, 1, 2, 3]);
    assert.equal(state.currentPerLayout, 1);
    assert.equal(state.otherOwnerPerLayout, 1);
  }
  for (const { named: a, range: b } of report.quotes) {
    assert.equal(cost(a) < cost(b), a.removed < 30);
    assert.equal(BigInt(a.networkFee) - BigInt(b.networkFee), BigInt(a.txBytes - b.txBytes) * 1000n);
  }
  assert.deepEqual(report.batches.map(b => b.removed), [1, 8, 13, 32, 0]);
  for (const batch of report.batches) {
    for (const key of ['named', 'range']) {
      const { validators, vmState, txBytes, systemFee, networkFee, gasConsumed, removed } = batch[key];
      assert.deepEqual(validators, [0, 1, 2, 3]);
      assert.equal(vmState, 'HALT');
      assert.equal(removed, batch.removed);
      assert.equal(systemFee, gasConsumed);
      if (removed) assert.deepEqual(report.quotes[removed - 1][key], { removed, txBytes, networkFee, gasConsumed });
    }
  }
  const fixed = prices => 11n * prices[31] + prices[12];
  assert.equal(fixed(named), 756417498n);
  assert.equal(fixed(range), 756196697n);
  for (const [table, saving] of [[named, 10n], [range, 1n]]) {
    const plan = sweepPlan(365, table);
    assert.equal(plan.fee, fixed(table) - saving);
    assert.equal(plan.sizes.reduce((n, s) => n + s, 0), 365);
    assert.equal(plan.sizes.reduce((fee, s) => fee + table[s-1], 0n), plan.fee);
  }
  const empty = cost(report.batches.at(-1).range);
  assert.equal(empty, 4154455n);
  assert.ok(empty > fixed(named) - fixed(range) + 365n * 10000n);
});

test('exact cleanup partitions price the tail, reject incomplete data and allow no work', () => {
  const costs = Array.from({ length: 32 }, (_, i) => 3n + BigInt(i));
  assert.deepEqual(sweepPlan(0, costs), { fee: 0n, sizes: [] });
  assert.deepEqual(sweepPlan(32, costs), { fee: 34n, sizes: [32] });
  assert.equal(sweepPlan(365, costs).fee, 389n);
  costs[2] = 1n;
  assert.deepEqual(sweepPlan(6, costs), { fee: 2n, sizes: [3, 3] });
  for (const count of [-1, 1.5, 366, NaN]) assert.throws(() => sweepPlan(count, costs), RangeError);
  for (const invalid of [null, [], new Array(32), costs.slice(1), [...costs, 1n],
    ...[0n, -1n, 2, '1'].map(price => costs.with(1, price))])
    assert.throws(() => sweepPlan(1, invalid), RangeError);
});

test('new ML-DSA keys, explicit release and quarter-price rewrite are distinct costs', () => {
  const before = footprint(4, price, 1, 1);
  assert.equal(before.globalBytes, 2105n);
  assert.equal(before.localBytes, 2068n);
  assert.equal(before.alreadyRegisteredBytes, 115n);
  assert.equal(before.globalWriteFee, 210500000n);
  assert.equal(before.localWriteFee, 206800000n);
  const after = footprint(4, price, 1, 0);
  assert.equal(after.globalBytes, 2072n);
  assert.equal(after.localBytes, 82n);
  assert.equal(after.globalWriteFee, 211200000n);
  assert.equal(after.localWriteFee, 207500000n);
  assert.equal(after.localBytes * 365n, 29930n);
  // Each day has its own new key. Sharing one across 365 accounts is a different model.
  for (let releases = 0n; releases <= 365n; releases++) {
    const combined = field => before[field] * (365n - releases) + after[field] * releases;
    assert.equal(combined('localBytes') * 10n <= combined('globalBytes'), releases >= 342n);
  }
  assert.equal((after.globalBytes - after.localBytes) * 365n, 726350n);
  assert.equal(after.globalBytes - after.compactGlobalBytes, 15n);
  assert.equal(before.globalBytes - before.compactGlobalBytes, 15n);
});

test('one shared global row, two independent accounts, zero to two remaining values', () => {
  for (const scheme of [1, 2, 4]) {
    const both = footprint(scheme, price, 2, 2);
    assert.equal(both.globalBytes - both.localBytes, scheme === 4 ? -1916n : 3n);
    assert.equal(footprint(scheme, price, 2, 1).globalBytes - footprint(scheme, price, 2, 1).localBytes, 37n);
    assert.equal(footprint(scheme, price, 2, 0).localBytes, 164n);
  }
  assert.equal(footprint(4, price, 0xffffffff, 0).localBytes, 82n * 0xffffffffn);
  for (const [total, full] of [[0,0],[-1,0],[1,-1],[1,2],[1,0.5],[2**32,0]])
    assert.throws(() => footprint(4, price, total, full), /slot/);
  assert.throws(() => footprint(4, 0n, 1, 1), /storagePrice/);
  assert.throws(() => footprint(5, price, 1, 1), /scheme/);
});

test('witness cost comparison uses both length prefixes, integer rounding and actual network fees', () => {
  const pq = dailyWitness(4, 300000n);
  assert.deepEqual(pq, { openingBytes: 5330n, proxyBytes: 3377n, proxyFee: 33423882n });
  assert.equal(pq.openingBytes - pq.proxyBytes, 1953n);
  assert.equal(dailyWitness(4, 300001n).proxyFee, 33423993n);
  const evidence = JSON.parse(readFileSync(new URL('../docs/engineering/NEO-EXPRESS-VALIDATORS.json', import.meta.url)));
  // The archived four-validator run predates the post-quantum CPU recalibration:
  // it records profile 66d442ce… and the earlier ML-DSA-65 price (262,144 CPU).
  assert.equal(evidence.payments.profileDigest, '66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6');
  for (const [index, scheme, archivedCpu] of [[1, 4, 262144n], [3, 1, null]]) {
    const result = evidence.payments.results[index];
    const costs = dailyWitness(scheme, 300000n);
    const fee = archivedCpu === null ? costs.proxyFee : estimateProxyWitnessFee(archivedCpu, 300000n);
    assert.equal(BigInt(result.networkFee), fee + BigInt(result.txBytes) * 1000n);
    assert.equal(costs.proxyBytes, BigInt(result.invocationBytes + 60 + (scheme === 4 ? 4 : 2)));
  }
  assert.equal(dailyWitness(2, 300000n).openingBytes, 163n);
  assert.throws(() => dailyWitness(5, 300000n), /scheme/);
  assert.throws(() => dailyWitness(4, 0n), /execFeeFactor/);
});

const day = 86_400_000;
const policy = { storagePrice: 100000, maxTTL: 7 * day };

test('lease model separates physical payload from the price and permanent residue', () => {
  const result = leaseFootprint(4, policy, day, 1, 1);
  assert.deepEqual(result.keyOnly, { retainedBytes: 2206n, storageFee: 31600000n, temporaryFee: 20100000n });
  assert.deepEqual(result.combined, { retainedBytes: 2206n, storageFee: 28630000n, temporaryFee: 20430000n });
  assert.equal(leaseFootprint(4, policy, 1, 365, 0).combined.retainedBytes, 29930n);
  assert.equal(leaseFootprint(4, policy, day, 365, 1).combined.retainedBytes, 32054n);
  assert.equal(leaseFootprint(4, policy, policy.maxTTL, 365, 7).combined.retainedBytes, 44798n);
  for (let pending = 0; pending <= 365; pending++) {
    const { combined, keyOnly } = leaseFootprint(4, policy, day, 365, pending);
    assert.equal(combined.retainedBytes * 10n <= 768325n, pending <= 22);
    assert.equal(combined.retainedBytes * 20n <= 768325n, pending <= 3);
    assert.equal(keyOnly.retainedBytes - combined.retainedBytes, BigInt(365 - pending) * 33n);
  }
  const annual = { ...policy, maxTTL: 365 * day };
  assert.equal(leaseFootprint(4, annual, annual.maxTTL, 1, 0).combined.storageFee, 212500000n);
  assert.equal(leaseFootprint(4, annual, annual.maxTTL / 2, 1, 0).combined.temporaryFee, 102150000n);
  assert.equal(leaseFootprint(1, { ...policy, storagePrice: 1 }, 1, 1, 1).combined.temporaryFee, 12n);
  for (const n of [-1, 0, 1.5, policy.maxTTL + 1])
    assert.throws(() => leaseFootprint(4, policy, n, 1, 1), /duration/);
  for (const invalid of [0, -1, 366 * day, 1.5])
    assert.throws(() => leaseFootprint(4, { ...policy, maxTTL: invalid }, 1, 1, 1), /maxTTL/);
  assert.throws(() => leaseFootprint(4, policy, 1, 1, 2), /slot/);
  assert.throws(() => leaseFootprint(4, { ...policy, storagePrice: 0 }, 1, 1, 1), /storagePrice/);
  assert.throws(() => leaseFootprint(7, policy, 1, 1, 1), /scheme/);
});

test('archived lease costs agree across lifetimes and track both physical rows', () => {
  const report = JSON.parse(readFileSync(new URL('../docs/engineering/NEO-EXPRESS-TEMPORARY.json', import.meta.url)));
  const { control, short, long, combined } = report.rows;
  const baseline = BigInt(control.gasConsumed) - BigInt(57 + control.valueBytes) * BigInt(report.storagePrice) / 10n;
  for (const row of [short, long, combined]) {
    const model = leaseFootprint(4, report, row.validTill - row.blockTime, 1, 1);
    const scenario = row === combined ? model.combined : model.keyOnly;
    assert.equal(row.vmState, 'HALT');
    assert.equal(BigInt(row.gasConsumed), baseline + scenario.temporaryFee);
    assert.equal(BigInt(row.recordBytes + row.indexBytes), scenario.retainedBytes - (row === combined ? 82n : 115n));
    assert.ok(row.before.readable && row.before.record && row.before.index);
    const keep = row.validTill >= report.after.time;
    assert.deepEqual(row.after, { readable: keep, record: keep, index: keep });
  }
  assert.ok(short.validTill < report.after.time && report.after.time < long.validTill);
});

const owner = Buffer.alloc(20, 7);
const digest = Buffer.alloc(32, 9);
const u64 = (1n << 64n) - 1n;

test('fixed-width lease keys fit the native input and order generations across carries', () => {
  const create = (a, b = 0n, c = 0n) => sessionLeaseKey(owner, digest, a, b, c);
  const result = create(u64, u64, u64);
  assert.equal(result.length, 61);
  assert.equal(result.subarray(20, 29).toString('hex'), '02fffffffffffffffd');
  assert.equal(create(1n, 2n, 3n).readBigUInt64BE(21), 6n);
  assert.deepEqual(result.subarray(0, 20), owner);
  assert.deepEqual(result.subarray(29), digest);
  for (const [a,b] of [[255n, 0n], [u64, 0n], [u64, u64]])
    assert.ok(Buffer.compare(create(a, b), create(a, b, 1n)) < 0);
  for (const value of [-1n, u64 + 1n, 1, 1.1]) assert.throws(() => create(value), /counter/);
  assert.throws(() => sessionLeaseKey(owner.slice(1), digest, 1n, 0n, 0n), /account/);
  assert.throws(() => sessionLeaseKey(owner, digest.slice(1), 1n, 0n, 0n), /digest/);
});

test('bounded scan stops at the first current marker or its budget', () => {
  const rows = Array.from({ length: 365 }, (_, i) => {
    const key = Buffer.alloc(32);
    key.writeUInt32BE(i, 28);
    return sessionLeaseKey(owner, key, 1n, 0n, 0n);
  });
  const current = sessionLeaseKey(owner, digest, 1n, 0n, 1n);
  assert.equal(markerSweep(rows, rows[0], 32), 0);
  let calls = 0;
  for (const remaining = [...rows, current]; remaining.length > 1;) {
    const removed = markerSweep(remaining, current, 32);
    assert.equal(removed, Math.min(remaining.length - 1, 32));
    remaining.splice(0, removed);
    calls++;
  }
  assert.equal(calls, 12);
  function* bounded() { yield rows[0]; throw Error('read beyond budget'); }
  assert.equal(markerSweep(bounded(), current, 1), 1);
  assert.equal(markerSweep(bounded(), rows[0], 1), 0);
  assert.equal(markerSweep([], current, 2), 0);
  assert.throws(() => markerSweep(rows, current, 0), /budget/);
  assert.throws(() => markerSweep([rows[1], rows[0]], current, 2), /order/);
  assert.throws(() => markerSweep([Buffer.alloc(61)], current, 2), /account/);
  assert.throws(() => markerSweep([Buffer.alloc(60)], current, 2), /key/);
  assert.throws(() => markerSweep(rows, Buffer.alloc(60), 2), /key/);
});

test('predictions are provisional and height and time bounds are independently inclusive', () => {
  const parent = { height: 90, time: 3000n };
  const limits = { height: 91, time: 3002n };
  assert.equal(leaseClock(parent, limits), 'pending');
  assert.equal(leaseClock(parent, limits, limits), 'within');
  assert.equal(leaseClock(parent, limits, { height: 91, time: 3003n }), 'expired');
  assert.equal(leaseClock(parent, { height: 90, time: 3003n }, limits), 'expired');
  assert.equal(leaseClock(parent, { height: 90, time: 3003n }), 'expired');
  assert.equal(leaseClock(parent, { height: 91, time: 3000n }), 'expired');
  assert.equal(leaseClock({ height: 1, time: u64 }, { height: 2, time: u64 }), 'expired');
  for (const block of [{height: 90,time: 3001n}, {height: 91,time: 3000n}])
    assert.throws(() => leaseClock(parent, limits, block), /child/);
  for (const invalid of [{height: -1,time: 1n}, {height: 2**32,time: 1n}, {height: 1,time: u64+1n}, {height: 1,time: 2}])
    assert.throws(() => leaseClock(invalid, limits), /clock/);
});

test('generation-indexed storage vs 52-byte control, from the four-node archive', () => {
  const { indexed: one, compact } = leaseFootprint(4, policy, day, 1, 1);
  assert.deepEqual(compact, { retainedBytes: 2191n, storageFee: 27130000n, temporaryFee: 20430000n });
  assert.equal(leaseFootprint(4, policy, day, 365, 0).compact.retainedBytes, 24455n);
  for (let pending = 0; pending <= 365; pending++) {
    const model = leaseFootprint(4, policy, day, 365, pending);
    assert.equal(model.indexed.retainedBytes < model.compact.retainedBytes, pending <= 20);
  }
  assert.deepEqual(one, { retainedBytes: 2208n, storageFee: 27120000n, temporaryFee: 20520000n });
  assert.equal(leaseFootprint(4, policy, day, 365, 0).indexed.retainedBytes, 24090n);
  assert.equal(leaseFootprint(4, policy, day, 365, 1).indexed.retainedBytes, 26232n);
  const report = JSON.parse(readFileSync(new URL('../docs/engineering/NEO-EXPRESS-LEASE-EPOCHS.json', import.meta.url)));
  const { control, earlier, later } = report.rows;
  const { parent, block } = report.crossing;
  assert.equal(parent.hash, block.previousblockhash);
  const before = { height: parent.index, time: BigInt(parent.time) };
  const after = { height: block.index, time: BigInt(block.time) };
  const raw = Buffer.from(control.keyHex, 'hex');
  for (const [row, nonce] of [[earlier, 254n], [later, 255n]]) {
    const expected = sessionLeaseKey(raw.subarray(0,20), raw.subarray(20), 1n, 0n, nonce);
    assert.equal(row.keyHex, expected.toString('hex'));
    const limits = { height: block.index, time: BigInt(row.validTill) };
    assert.equal(leaseClock(before, limits), 'pending');
    assert.equal(leaseClock(before, limits, after), row === earlier ? 'expired' : 'within');
    const model = leaseFootprint(4, report, row.validTill - row.blockTime, 1, 1);
    assert.equal(BigInt(row.gasConsumed) - BigInt(control.gasConsumed),
      model.indexed.temporaryFee - model.combined.temporaryFee);
    assert.equal(model.indexed.retainedBytes, BigInt(row.recordBytes + row.indexBytes + 66));
    assert.equal(BigInt(row.networkFee) - BigInt(control.networkFee), 9n * BigInt(report.feePerByte));
    assert.equal(row.txBytes - control.txBytes, 9);
    assert.deepEqual(row.observers.map(o => o.node), [0,1,2,3]);
    assert.equal(new Set(row.observers.map(o => o.blockHash)).size, 1);
    for (const { before, after } of row.observers) {
      const keep = row === later;
      assert.ok(before.record && before.index && before.readable);
      assert.deepEqual(after, { record: keep, index: keep, readable: keep });
    }
  }
});
