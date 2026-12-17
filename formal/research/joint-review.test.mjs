// Local design-review checks. No external RPC or signing data required.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import sdk from '../../sdk/js/src/index.js';
import { checkRosterExpressibility, createPostRotationBackupRecord, validateHardwareSignerCapability,
  revokeAllSessionsScript, grantSessionKeyScript } from '../../shared/nativeSmartAccount.mjs';

const file = path => JSON.parse(readFileSync(new URL('../../' + path, import.meta.url), 'utf8'));

test('TC-1 receiving address and the public identity backup use distinct representations', () => {
  const record = { accountId: '0x2cfefcd7afc35dca5d788f5b08ed36fbeef34f30', schemeId: 4,
    keyHash: '304ff3eefb36ed085b8f785dca5dc3afd7fcfe2cc80f7b1bbe2dfd4ccb7c5690' };
  const receivingAddress = 'NcPhtxey1bKhrn31BFPXd8xnpFFQhuavov';
  const scriptHash = '0xa6991f13ba7af9a3c7e9c13b589e79b178e5c0b4';
  assert.throws(() => createPostRotationBackupRecord({ ...record, receivingAddress }), /0x prefix/);
  const backup = createPostRotationBackupRecord({ ...record, receivingAddress: scriptHash });
  assert.equal(backup.receivingAddress, scriptHash);
  const wire = Buffer.from('b4c0e578b1799e583bc1e9c7a3f97aba131f99a6', 'hex');
  assert.deepEqual(sdk.fromNeoAddress(receivingAddress), new Uint8Array(wire));
  assert.equal(sdk.toNeoAddress(wire), receivingAddress);
  assert.deepEqual(createPostRotationBackupRecord({ ...record, receivingAddress: wire }), backup);
});

test('opening device capacity and routine payment capacity are different budgets', () => {
  const cap = { schemes: [4], maxWitnessBytes: 4096, maxInvocationBytes: 4096,
    maxPreimageBytes: 256, supportsStreamingHash: true, firmwarePqVerified: true };
  assert.throws(() => validateHardwareSignerCapability(cap), /5266/);
  assert.equal(validateHardwareSignerCapability({ ...cap, maxInvocationBytes: 5266 }).valid, true);
  const ids = Array(10).fill(4);
  const { maxInvocationBytes, maxGasDatoshi } = checkRosterExpressibility(10, ids, 300000n);
  assert.equal(maxInvocationBytes, 33096);
  assert.equal(maxGasDatoshi, 316539402n);
  assert.equal(checkRosterExpressibility(10, ids, 2843247n).maxGasDatoshi, 2999999012n);
  assert.equal(checkRosterExpressibility(10, ids, 2843248n).maxGasDatoshi, 3000000067n);
  assert.equal(checkRosterExpressibility(10, ids, 3000000n).expressible, false);
  assert.equal(checkRosterExpressibility(9, ids, 3000000n).expressible, true);
});

test('two planned changes share one witness without changing post-state or ordered events', () => {
  const results = file('docs/engineering/SA-PQ-JOINT-REVIEW.json');
  assert.deepEqual(results.discovery, { protocol: 9, accountBefore: 10, accountAfter: 10, storagePrice: 100000, baseCpu: 32768 });
  assert.deepEqual(results.rows.map(row => row.owner), [1, 4]);
  const id = new Uint8Array(20).fill(1);
  const grant = grantSessionKeyScript(id, new Uint8Array(32).fill(2), 1, new Uint8Array(20).fill(3), 150, 1000000000n, 90);
  const revoke = revokeAllSessionsScript(id, 90);
  const joined = revokeAllSessionsScript(id, 90, new Uint8Array(), grant);
  // The record predates the callConstraint parameter of grantSessionKey (scope mode 3). An empty constraint is one
  // two-byte push, so the grant script and the joined script are that much longer today; the fees stay as recorded.
  const constraintPush = 2;
  for (const { owner, first, second, combined, events, sessionEpoch } of results.rows) {
    assert.deepEqual([first.script, second.script, combined.script],
      [revoke.length, grant.length - constraintPush, joined.length - constraintPush]);
    assert.equal(first.network + second.network - combined.network, owner === 1 ? 3128642 : 36850882);
    assert.equal(first.bytes + second.bytes - combined.bytes, owner === 1 ? 179 : 3427);
    assert.equal(first.system + second.system - combined.system, 1);
    assert.deepEqual(events, ['AllSessionsRevoked', 'SessionKeyGranted']);
    assert.equal(sessionEpoch, 1);
  }
});
