import test from 'node:test';
import assert from 'node:assert/strict';
import { createNativeAccountInspector, isLoopbackHost, previewAccountIdentity } from '../src/features/native/nativeWorkspace.js';
import { createPostRotationBackupRecord, fromDisplayHash160 } from '../src/shared/nativeSmartAccount.mjs';
import { getAddressFromScriptHash, reverseHex, sha256Hex } from '../src/utils/neo.js';
import {
  A,
  B,
  H,
  I,
  N,
  accountId,
  createNativeFixture,
  custodyKeyHash,
  memberClassicKeyHash,
  memberPqKeyHash,
  trust,
} from './fixtures/nativeRpcFixture.js';

test('session batch preserves single results and validates all hashes before one discovery and one data read', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  const hashes = [memberClassicKeyHash, memberPqKeyHash, custodyKeyHash,
    ...Array.from({ length: 7 }, (_, n) => String(n).repeat(64))];
  for (const invalid of [[], null, 'ab', [memberPqKeyHash, 'ab'], [undefined]]) {
    await assert.rejects(reader.inspectSessionKeys(accountId, invalid), { inputKey: 'invalidSessionHash' });
  }
  await assert.rejects(reader.inspectSessionKeys(accountId, [...hashes, 'ff'.repeat(32)]), { inputKey: 'sessionBatchTooLarge' });
  assert.equal(rpc.calls.length, 0);
  const contract = H('d2a4cff31913016155e38e474a2c06d08be276cf');
  const row = (height, mode, generation) => A([I(height), contract, I('9007199254740993'), I(2), I(mode), I(1), I(generation), B('')]);
  rpc.state.sessions.set(hashes[0], row(110, 1, 0));
  rpc.state.sessions.set(hashes[1], row(109, 2, 0));
  rpc.state.sessions.set(hashes[2], row(120, 1, 1));
  const single = [];
  for (const kh of hashes) single.push(await reader.inspectSessionKey(accountId, kh));
  assert.equal(rpc.calls.length, 60);
  const batch = await reader.inspectSessionKeys(accountId, [` 0X${hashes[0].toUpperCase()} `, ...hashes]);
  assert.deepEqual(batch, single);
  assert.deepEqual(batch.map(item => item.sessionKeyHash), hashes);
  assert.equal(batch[0].network.sessionBatchLimit, 10);
  assert.ok(batch[0].active && batch[1].expired && batch[2].generationMismatch && !batch[3].exists);
  assert.equal(rpc.calls.length, 66);
  assert.deepEqual(rpc.calls.slice(60).map(([method]) => method),
    ['getversion', 'getblockhash', 'getblockcount', 'getcontractstate', 'invokescript', 'invokescript']);
  rpc.state.account.value[9] = I(1);
  const refreshed = await reader.inspectSessionKeys(accountId, hashes.slice(0, 3));
  assert.ok(refreshed[0].generationMismatch && refreshed[2].active);
  rpc.state.sessions.set(hashes[3], row(120, 1, 1));
  const [unregistered] = await reader.inspectSessionKeys(accountId, [hashes[3]]);
  assert.ok(unregistered.exists && unregistered.schemeInactive && !unregistered.active);
  rpc.state.sessions.set(hashes[3], row(120, 0, 1));
  await assert.rejects(reader.inspectSessionKeys(accountId, hashes), /Invalid session scopeMode/);
  rpc.state.sessions.get(hashes[3]).value[4] = I(1);
  rpc.state.sessions.get(hashes[3]).value[5] = I(0);
  await assert.rejects(reader.inspectSessionKeys(accountId, hashes), /Invalid session maxFeePerTx/);
  rpc.state.sessions.delete(hashes[3]);
  const truncated = createNativeAccountInspector(trust, (method, params) => {
    const result = rpc.send(method, params);
    if (result.stack?.length === 22) result.stack.pop();
    return result;
  });
  await assert.rejects(truncated.inspectSessionKeys(accountId, hashes), /Invalid native RPC result stack/);
  rpc.state.keys.set(hashes[1], rpc.state.keys.get(hashes[0]));
  await assert.rejects(reader.inspectSessionKeys(accountId, hashes), /does not match session keyHash/);
});

test('session batch reduces its limit for large registered scheme descriptors before reading session data', async () => {
  const rpc = createNativeFixture();
  rpc.state.protocol.value[6].value.push(A([I(128), I(1)]));
  let dataReads = 0;
  const reader = createNativeAccountInspector(trust, (method, params) => {
    if (method === 'invokescript') {
      const script = Buffer.from(params[0], 'base64');
      if (script.includes('getSchemeInfo')) return { state: 'HALT', stack: [A([I(128), B('5051'), I(300000), I(64), I(1), I(1)])] };
      if (script.includes('getSessionKey')) dataReads++;
    }
    return rpc.send(method, params);
  });
  assert.equal((await reader.verify()).sessionBatchLimit, 2);
  const keys = [memberClassicKeyHash, custodyKeyHash, memberPqKeyHash];
  await assert.rejects(reader.inspectSessionKeys(accountId, keys), { inputKey: 'sessionBatchTooLarge' });
  assert.equal(dataReads, 0);
  assert.equal((await reader.inspectSessionKeys(accountId, keys.slice(0, 2))).length, 2);
  assert.equal(dataReads, 1);
});

test('rejects obsolete discovery tuples and disabled activation', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  rpc.state.protocol.value.splice(6, 0, I(100));
  await assert.rejects(reader.verify(), /protocol info/i);
  rpc.state.protocol.value.splice(6, 1);
  rpc.state.protocol.value[5] = I(-1);
  await assert.rejects(reader.verify(), /SmartAccount.*disabled/i);
});

test('lookup batches recovery and distinct keys in three invokescripts including discovery', async () => {
  const rpc = createNativeFixture();
  const guard = '03' + '77'.repeat(32);
  const guardHash = sha256Hex('01' + guard);
  rpc.state.keys.set(guardHash, A([I(1), B(guard)]));
  rpc.state.recovery = A([I(2), I(8), A([memberPqKeyHash, guardHash].sort().map(B)), N]);
  const view = await createNativeAccountInspector(trust, rpc.send).lookup(accountId);
  assert.equal(view.recovery.guardianDetails.length, 2);
  const scripts = rpc.calls.filter(([method]) => method === 'invokescript')
    .map(([, [data]]) => Buffer.from(data, 'base64').toString('latin1'));
  assert.equal(scripts.length, 3);
  assert.equal(scripts.join('').match(/getProtocolInfo/g).length, 1);
  assert.match(scripts[1], /getAccount.*getRecovery.*currentIndex/s);
  assert.equal(scripts[2].match(/getKey/g).length, 4);
  rpc.state.keys.delete(guardHash);
  await assert.rejects(createNativeAccountInspector(trust, rpc.send).lookup(accountId), /guardian key/);
});

test('keeps full 10-member and 10-guardian results within the response budget', async () => {
  const rpc = createNativeFixture();
  const keys = Array.from({ length: 20 }, (_, i) => {
    const pk = '02' + (40 + i).toString(16).repeat(32);
    const kh = sha256Hex('01' + pk);
    rpc.state.keys.set(kh, A([I(1), B(pk)]));
    return kh;
  }).sort();
  rpc.state.account.value[7] = A(keys.slice(0, 10).map(B));
  rpc.state.recovery = A([I(3), I(1), A(keys.slice(10).map(B)), N]);
  const reader = createNativeAccountInspector(trust, rpc.send);
  const view = await reader.lookup(accountId);
  assert.equal(view.recovery.guardianDetails.length, 10);
  assert.equal(view.account.members.length, 10);
  const chunks = rpc.calls.filter(([method]) => method === 'invokescript')
    .map(([, [data]]) => Buffer.from(data, 'base64').toString('latin1').match(/getKey/g)?.length ?? 0).filter(Boolean);
  assert.equal(chunks.reduce((a, b) => a + b, 0), 21);
  assert.ok(chunks.every((count) => count <= 11));
});

test('receiving address resolves a registered ID and validates the reverse mapping before querying keys', async () => {
  const rpc = createNativeFixture();
  const address = rpc.address;
  const reader = createNativeAccountInspector(trust, rpc.send);
  await assert.rejects(reader.lookup(address.slice(0, -1) + (address.endsWith('1') ? '2' : '1')), /receiving address/i);
  await assert.rejects(reader.lookup(getAddressFromScriptHash('aa'.repeat(20), 0x17)), /receiving address/i);
  assert.equal(rpc.calls.length, 0);
  const result = await reader.lookup(address);
  assert.equal(result.accountId, accountId);
  assert.equal(result.address, address);
  assert.equal(result.account.mode, 1);
  assert.equal(rpc.calls.filter(([m]) => m === 'getstorage').length, 1);
  rpc.state.index = B(reverseHex('ab'.repeat(20))).value;
  await assert.rejects(reader.lookup(address), /does not match/);
  rpc.state.index = null;
  await assert.rejects(reader.lookup(address), /account ID/i);
  rpc.state.index = B('ff').value;
  await assert.rejects(reader.lookup(address), /index/i);
  rpc.state.index = B(reverseHex(accountId)).value;
  rpc.unregister();
  await assert.rejects(reader.lookup(address), /not registered/i);
});

test('gives local input and address retries stable translation keys without reclassifying RPC mismatches', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  await assert.rejects(reader.lookup('xyz'), { inputKey: 'invalidAccountId' });
  await assert.rejects(reader.lookup('0'.repeat(40)), { inputKey: 'zeroAccountId' });
  await assert.rejects(reader.lookup('X'.repeat(34)), { inputKey: 'invalidAddress' });
  await assert.rejects(reader.inspectSessionKey(accountId, 'a1'), { inputKey: 'invalidSessionHash' });
  assert.equal(rpc.calls.length, 0);
  rpc.state.index = null;
  await assert.rejects(reader.lookup(rpc.address), { inputKey: 'missingIndex' });
  rpc.state.magic++;
  await assert.rejects(reader.lookup(accountId), (err) => !err.inputKey && /network magic/.test(err.message));
});

test('matches network, closed native ABI and activation; inspects threshold roster, pending change, and PQ status', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  const verified = await reader.verify();
  assert.equal(verified.magic, 123);
  assert.equal(verified.activation, 100);
  assert.equal(verified.height, 110);
  assert.equal(verified.storagePrice, '100000');
  assert.equal(verified.schemeStatuses.length, 9);

  const view = await reader.lookup(`0x${accountId}`);
  assert.equal(view.account.status, 'Threshold 2-of-2');
  assert.equal(view.account.epoch, '9007199254740993');
  assert.equal(view.account.rosterGen, '2');
  assert.equal(view.account.custody.schemeId, 4);
  assert.equal(view.account.custody.keyHash, custodyKeyHash);
  assert.equal(view.account.members.length, 2);
  assert.equal(view.pqStatus.pqProtected, true);
  assert.equal(view.pqStatus.classicCount, 1);
  assert.equal(view.account.pendingChange.readyHeight, 40430);
  assert.equal(view.account.pendingChange.blocksUntilReady, 40320);
  assert.match(view.address, /^N[1-9A-HJ-NP-Za-km-z]{33}$/);
  assert.deepEqual(view.balances, { neo: '17', gas: '2.00000001' });
});

test('flags classical quorum bypass when threshold M can be met without any PQ key', async () => {
  const rpc = createNativeFixture();
  const pk1 = '02' + '11'.repeat(32);
  const pk2 = '03' + '22'.repeat(32);
  const c1 = sha256Hex(`01${pk1}`);
  const c2 = sha256Hex(`02${pk2}`);
  rpc.state.keys.set(c1, A([I(1), B(pk1)]));
  rpc.state.keys.set(c2, A([I(2), B(pk2)]));
  rpc.state.account.value[6] = I(2); // M=2
  rpc.state.account.value[7] = A([c1, c2, memberPqKeyHash].sort().map(B)); // N=3 with 2 classic keys
  const view = await createNativeAccountInspector(trust, rpc.send).lookup(accountId);
  assert.equal(view.pqStatus.pqProtected, false);
  assert.equal(view.pqStatus.classicCount, 2);
});

test('fails closed when RPC getKey returns a public key mismatched with the member keyHash', async () => {
  const rpc = createNativeFixture();
  rpc.state.keys.set(memberPqKeyHash, A([I(4), B('ff'.repeat(1952))]));
  await assert.rejects(
    createNativeAccountInspector(trust, rpc.send).lookup(accountId),
    /does not match member keyHash/i,
  );
});

test('rejects untrusted input and rejects stale/tampered manifests, wrong genesis, or pre-activation nodes', async () => {
  for (const input of [
    { endpoint: 'http://outside.test' },
    { endpoint: 'https://me:secret@outside.test' },
    { genesis: '' },
    { magic: '4294967296' },
    { activation: '1.2' },
  ]) {
    assert.throws(() => createNativeAccountInspector({ ...trust, ...input }));
  }

  for (const [mutate, error] of [
    [(s) => { s.magic = 124; }, /network magic/i],
    [(s) => { s.genesis = '2a'.repeat(32); }, /genesis/i],
    [(s) => { s.height = 99; }, /not active/i],
    [(s) => { s.contract.id = 13; }, /service/i],
    [(s) => { s.contract.manifest.extra.smartAccount.abiVersion = 0; }, /manifest/i],
    [(s) => { s.contract.manifest.abi.methods.find((m) => m.name === 'getAccount').safe = false; }, /manifest/i],
    [(s) => { s.contract.manifest.abi.events.pop(); }, /manifest/i],
    [(s) => { s.protocol.value[6].value.pop(); }, /schemeStatuses/i],
    [(s) => { s.protocol.value[5] = I(101); }, /protocol info/i],
    [(s) => { s.protocol.value[0] = I(0); }, /protocol info/i],
  ]) {
    const rpc = createNativeFixture();
    mutate(rpc.state);
    await assert.rejects(createNativeAccountInspector(trust, rpc.send).lookup(accountId), error);
    assert.ok(rpc.calls.filter(([method]) => method === 'invokescript').length < 2);
  }
});

test('threshold exit names exactly the current fallback without changing the active roster', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  const { account } = await reader.lookup(accountId);
  assert.deepEqual(account.pendingChange.members, [account.custody.keyHash]);
  assert.equal(account.pendingChange.thresholdM, 0);
  assert.equal(account.thresholdM, 2);
  const proposal = rpc.state.account.value[8];
  for (const keys of [[], [memberPqKeyHash], [custodyKeyHash, memberPqKeyHash]]) {
    proposal.value[6] = A(keys.map(B));
    await assert.rejects(reader.lookup(accountId), /custody/i);
  }
  proposal.value[6] = A([B(custodyKeyHash)]);
  rpc.setSingleKey();
  rpc.state.account.value[8] = proposal;
  await assert.rejects(reader.lookup(accountId), /custody/i);
  proposal.value[5] = I(1);
  assert.equal((await reader.lookup(accountId)).account.pendingChange.thresholdM, 1);
});

test('custody rotation preserves receiving address and epoch', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  const first = await reader.lookup(accountId);
  const nextPk = '77'.repeat(32);
  const nextKeyHash = sha256Hex(`07${nextPk}`);
  rpc.state.keys.set(nextKeyHash, A([I(7), B(nextPk)]));
  rpc.state.account.value[1] = I(7); // SLH-DSA
  rpc.state.account.value[2] = B(nextKeyHash);
  rpc.state.account.value[4] = I('9007199254740994');
  rpc.state.account.value[8] = N;
  const rotated = await reader.lookup(accountId);
  assert.equal(rotated.account.pendingChange, null);
  assert.equal(rotated.address, first.address);
  assert.equal(rotated.account.custody.schemeId, 7);
  assert.equal(rotated.account.custody.keyHash, nextKeyHash);
  assert.equal(rotated.account.epoch, '9007199254740994');
  assert.equal(rotated.account.sessionEpoch, '0');
});

test('verifies custody getKey preimage, flags classical guardian takeover, and round-trips backupRecord.accountId', async () => {
  // 1. Missing or spoofed custody getKey fails closed even in Mode 0 single-key custody
  const rpcMissing = createNativeFixture();
  rpcMissing.setSingleKey();
  rpcMissing.state.keys.delete(custodyKeyHash);
  await assert.rejects(
    createNativeAccountInspector(trust, rpcMissing.send).lookup(`0x${accountId}`),
    /missing registered custody key/i,
  );

  // 2. Active PQ single-key custody with 1-of-1 classical ECDSA guardian is flagged Not Fully PQ-Protected
  const rpcGuard = createNativeFixture();
  rpcGuard.setSingleKey();
  rpcGuard.state.recovery = A([I(1), I(1), A([B(memberClassicKeyHash)]), N]);
  const guardView = await createNativeAccountInspector(trust, rpcGuard.send).lookup(`0x${accountId}`);
  assert.equal(guardView.pqStatus.pqProtected, false);
  assert.match(guardView.pqStatus.reason, /guardian recovery bypass/i);
  assert.equal(guardView.recovery.guardianThresholdM, 1);
  assert.equal(guardView.recovery.guardianDetails[0].schemeId, 1);

  // 3. createPostRotationBackupRecord.accountId is 0x-prefixed display hex that feeds directly into lookup()
  const rpcOk = createNativeFixture();
  const backup = createPostRotationBackupRecord({
    accountId: fromDisplayHash160(`0x${accountId}`),
    receivingAddress: `0x${'ab'.repeat(20)}`,
    schemeId: 4,
    keyHash: custodyKeyHash,
    networkMagic: 123,
    epoch: 2n,
  });
  assert.equal(backup.accountId, `0x${accountId}`);
  const restoredView = await createNativeAccountInspector(trust, rpcOk.send).lookup(backup.accountId);
  assert.equal(restoredView.accountId, accountId);
});

test('unregistered and malformed responses fail closed without degrading to zero', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  await assert.rejects(reader.lookup('0'.repeat(40)), /account id/i);
  assert.equal(rpc.calls.length, 0);

  rpc.unregister();
  const unregistered = await reader.lookup(accountId);
  assert.equal(unregistered.account.exists, false);
  assert.equal(unregistered.account.status, 'Not registered');
  assert.equal(unregistered.account.sessionEpoch, '0');
  assert.equal(unregistered.pqStatus.pqProtected, false);

  for (const [mutate, error] of [
    [(s) => { s.account.value.push(I(0)); }, /account/i],
    [(s) => { s.proxy = H('ab'.repeat(20)); }, /receiving/i],
    [(s) => { s.gas = I(-1); }, /balance/i],
    [(s) => { s.account.value[8] = I(1); }, /pending/i],
    [(s) => { s.keys.set(memberPqKeyHash, A([I(4), B('11'.repeat(10))])); }, /member public key/i],
  ]) {
    const fixture = createNativeFixture();
    mutate(fixture.state);
    await assert.rejects(createNativeAccountInspector(trust, fixture.send).lookup(accountId), error);
  }
});

test('distinguishes a missing address index from unavailable storage and still accepts an ID', async (t) => {
  const rpc = createNativeFixture();
  let code = -104;
  t.mock.method(globalThis, 'fetch', async (_url, options) => {
    const { id, method, params } = JSON.parse(options.body);
    const payload = method === 'getstorage' ? { error: { code } } : { result: rpc.send(method, params) };
    return Response.json({ jsonrpc: '2.0', id, ...payload });
  });
  const reader = createNativeAccountInspector(trust);
  await assert.rejects(reader.lookup(rpc.address), /No address index found.*account ID/);
  code = -32601;
  await assert.rejects(reader.lookup(rpc.address), /Address lookup unavailable.*account ID/);
  assert.equal((await reader.lookup(accountId)).address, rpc.address);
});

test('RPC transport never forwards credentials or follows redirects, binds JSON-RPC IDs and rejects FAULT', async () => {
  const rpc = createNativeFixture();
  const saved = globalThis.fetch;
  let mode = 'ok';
  globalThis.fetch = async (url, options) => {
    assert.equal(url, trust.endpoint);
    assert.equal(options.credentials, 'omit');
    assert.equal(options.redirect, 'error');
    const { id, method, params } = JSON.parse(options.body);
    if (mode === 'http') return { ok: false, status: 403 };
    if (mode === 'fault' && method === 'invokescript') {
      return { ok: true, json: async () => ({ jsonrpc: '2.0', id, result: { state: 'FAULT', exception: 'Fault' } }) };
    }
    const result = rpc.send(method, params);
    return { ok: true, json: async () => ({ jsonrpc: '2.0', id: mode === 'wrong id' ? 0 : id, result }) };
  };
  try {
    const reader = createNativeAccountInspector(trust);
    await reader.verify();
    for (const [failure, label] of [['http', /403/], ['wrong id', /invalid response/], ['fault', /VM did not halt/]]) {
      mode = failure;
      await assert.rejects(reader.verify(), label);
    }
  } finally {
    globalThis.fetch = saved;
  }
});

test('use the ledger height of the data read even when the tip advances after discovery', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  rpc.state.height = 40428;
  rpc.state.ledgerIndex = I(40429);
  rpc.state.recovery = A([I(1), I(1), A([B(memberPqKeyHash)]), A([
    B('55'.repeat(32)), I(4), B(custodyKeyHash), I(40400), I(40429), I('9007199254740993'), I(1),
  ])]);
  const view = await reader.lookup(accountId);
  assert.equal(view.network.height, 40428);
  assert.equal(view.ledgerHeight, 40429);
  assert.equal(view.account.pendingChange.nextBlockInWindow, true);
  assert.equal(view.recovery.pendingRecovery.nextBlockInWindow, false);
  rpc.state.sessions.set(memberPqKeyHash, A([
    I(40428), H('d2a4cff31913016155e38e474a2c06d08be276cf'), I('9007199254740993'), I(2), I(1), I(1), I(0), B(''),
  ]));
  const [row, empty] = await reader.inspectSessionKeys(accountId, [memberPqKeyHash, 'aa'.repeat(32)]);
  assert.equal(row.ledgerHeight, 40429);
  assert.equal(empty.ledgerHeight, row.ledgerHeight);
  assert.equal(row.expired, true);
  assert.equal(row.active, false);
  for (const raw of [I(40427), I(-1), I(2 ** 32), N]) {
    rpc.state.ledgerIndex = raw;
    await assert.rejects(reader.lookup(accountId), /ledger height/i);
    await assert.rejects(reader.inspectSessionKey(accountId, memberPqKeyHash), /ledger height/i);
  }
  rpc.state.ledgerIndex = I(0xffffffff);
  assert.equal((await reader.lookup(accountId)).ledgerHeight, 0xffffffff);
});

test('optional node block interval is a fresh hint and never changes stored eligibility', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  rpc.state.ledgerIndex = I(40428);
  for (const candidate of [3000, 15000, undefined, 0, -1, 0.1, '3000', 2 ** 32, 0xffffffff]) {
    rpc.state.msperblock = candidate;
    const { account, network } = await reader.lookup(accountId);
    assert.equal(network.reportedBlockMs, [3000, 15000, 0xffffffff].includes(candidate) ? candidate : null);
    assert.equal(account.pendingChange.blocksRemaining, 40322);
    assert.equal(account.pendingChange.remainingWindowBlocks, 40321);
    assert.equal(account.pendingChange.nextBlockInWindow, false);
  }
});

test('threshold and recovery agree on inclusive deadlines, with separate stale generations', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  rpc.state.recovery = A([I(1), I(1), A([B(memberPqKeyHash)]), A([
    B('55'.repeat(32)), I(4), B(custodyKeyHash), I(40430), I(80750), I('9007199254740993'), I(1),
  ])]);
  for (const h of [40428,40429,40430,80749,80750,80751]) {
    rpc.state.height = h;
    const { account, recovery } = await reader.lookup(accountId);
    for (const row of [account.pendingChange, recovery.pendingRecovery]) {
      assert.equal(row.remainingWindowBlocks, Math.max(0, 80750 - Math.max(40429, h)));
      assert.equal(row.ready, h >= 40430 && h <= 80750);
      assert.equal(row.nextBlockInWindow, h+1 >= 40430 && h+1 <= 80750);
    }
  }
  rpc.state.height = 40429;
  rpc.state.account.value[5] = I(3);
  const rosterChange = await reader.lookup(accountId);
  assert.equal(rosterChange.account.pendingChange.nextBlockInWindow, false);
  assert.equal(rosterChange.recovery.pendingRecovery.nextBlockInWindow, true);
  rpc.state.account.value[5] = I(2);
  rpc.state.recovery.value[1] = I(2);
  const guardianChange = await reader.lookup(accountId);
  assert.equal(guardianChange.account.pendingChange.nextBlockInWindow, true);
  assert.equal(guardianChange.recovery.pendingRecovery.nextBlockInWindow, false);
});

test('exposes proxyScriptHash and detects ready, expired, and stale pending threshold & recovery transitions', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  const initial = await reader.lookup(`0x${accountId}`);
  assert.match(initial.proxyScriptHash, /^0x[0-9a-f]{40}$/);
  assert.equal(initial.account.pendingChange.stale, false);
  assert.equal(initial.account.pendingChange.ready, false);
  assert.equal(initial.account.pendingChange.expired, false);

  // Advance height into [readyHeight, endHeight] window -> ready = true
  rpc.state.height = 40500;
  const readyView = await reader.lookup(`0x${accountId}`);
  assert.equal(readyView.account.pendingChange.ready, true);
  assert.equal(readyView.account.pendingChange.expired, false);

  // Advance rosterGen without clearing pendingChange -> stale = true (ready/expired false)
  rpc.state.account.value[5] = I(3);
  const staleView = await reader.lookup(`0x${accountId}`);
  assert.equal(staleView.account.pendingChange.stale, true);
  assert.equal(staleView.account.pendingChange.ready, false);

  // Add a pending recovery inside and past its expiry window, then bump guardianGen -> stale
  const pendingRec = A([
    B('55'.repeat(32)),
    I(4),
    B(custodyKeyHash),
    I(40400),
    I(80720),
    I('9007199254740993'),
    I(1),
  ]);
  rpc.state.recovery = A([I(1), I(1), A([B(memberPqKeyHash)]), pendingRec]);
  const recReady = await reader.lookup(`0x${accountId}`);
  assert.equal(recReady.recovery.pendingRecovery.ready, true);
  assert.equal(recReady.recovery.pendingRecovery.stale, false);

  rpc.state.height = 90000;
  const recExpired = await reader.lookup(`0x${accountId}`);
  assert.equal(recExpired.recovery.pendingRecovery.expired, true);
  assert.equal(recExpired.recovery.pendingRecovery.ready, false);

  rpc.state.recovery = A([I(1), I(2), A([B(memberPqKeyHash)]), pendingRec]);
  const recStale = await reader.lookup(`0x${accountId}`);
  assert.equal(recStale.recovery.pendingRecovery.stale, true);
  assert.equal(recStale.recovery.pendingRecovery.expired, false);
});

test('new key fees follow SmartAccount activation and live registration eligibility', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  rpc.state.height = 99;
  await assert.rejects(reader.verify(), /not active/);
  rpc.state.height = 100;
  const initial = (await reader.verify()).schemeStatuses;
  assert.deepEqual(initial.map(s => s.registerKeyFeeGas), ['0.071', '0.071', '66.614', '1.99', null, null, null, '0.121', '1.831']);
  assert.deepEqual(initial.map(s => s.registrationBytes), [71, 71, 66614, 1990, null, null, null, 121, 1831]);
  rpc.state.height = 101;
  rpc.state.protocol.value[6].value[3] = A([I(4), I(2)]);
  rpc.state.protocol.value[6].value[5] = A([I(6), I(1)]);
  rpc.state.protocol.value[7] = I(200000);
  const updated = (await reader.verify()).schemeStatuses;
  assert.equal(updated[3].statusLabel, 'Retiring');
  assert.deepEqual(updated.map(s => s.registerKeyFeeGas), ['0.142', '0.142', '133.228', null, null, '1.87', null, '0.242', '3.662']);
  assert.deepEqual(updated.map(s => s.registrationBytes), [71, 71, 66614, null, null, 935, null, 121, 1831]);
  assert.equal(initial[3].registerKeyFeeGas, '1.99');
  for (const price of [0, -1, '18446744073709551616']) {
    rpc.state.protocol.value[7] = I(price);
    await assert.rejects(reader.verify(), /storagePrice/i);
  }
});

test('computes per-scheme registerKey fees and inspects active, expired, generation-mismatched, and forbidden session keys', async () => {
  const rpc = createNativeFixture();
  const reader = createNativeAccountInspector(trust, rpc.send);
  const verified = await reader.verify();
  const p256Scheme = verified.schemeStatuses.find((s) => s.id === 1);
  const mlScheme = verified.schemeStatuses.find((s) => s.id === 4);
  const fnReserved = verified.schemeStatuses.find((s) => s.id === 5);
  assert.equal(p256Scheme.registerKeyFeeGas, '0.071');
  assert.equal(mlScheme.registerKeyFeeGas, '1.99');
  assert.equal(fnReserved.registerKeyFeeGas, null);

  // Absent session returns exists: false
  const missing = await reader.inspectSessionKey(`0x${accountId}`, memberClassicKeyHash);
  assert.equal(missing.exists, false);
  assert.equal(missing.active, false);

  // Active Mode 2 CalledByGuard session key matching (epoch=9007199254740993, rosterGen=2, sessionEpoch=0)
  const guardContract = 'd2a4cff31913016155e38e474a2c06d08be276cf';
  rpc.state.sessions.set(memberClassicKeyHash, A([
    I(250),
    H(guardContract),
    I('9007199254740993'),
    I(2),
    I(2),
    I(150000000),
    I(0),
    B(''),
  ]));
  const active = await reader.inspectSessionKey(`0x${accountId}`, `0x${memberClassicKeyHash}`);
  assert.equal(active.exists, true);
  assert.equal(active.active, true);
  assert.equal(active.scopeMode, 2);
  assert.equal(active.allowedContract, `0x${guardContract}`);
  assert.equal(active.blocksRemaining, 140);
  assert.equal(active.maxFeePerTxGas, '1.5');
  assert.equal(active.keyScheme.schemeId, 1);

  // Advance height past validUntilBlock (250) -> expired = true, active = false
  rpc.state.height = 251;
  const expired = await reader.inspectSessionKey(accountId, memberClassicKeyHash);
  assert.equal(expired.expired, true);
  assert.equal(expired.active, false);

  // Bump account sessionEpoch (index 9) -> generationMismatch = true, active = false
  rpc.state.height = 110;
  rpc.state.account.value[9] = I(1);
  const stale = await reader.inspectSessionKey(accountId, memberClassicKeyHash);
  assert.equal(stale.generationMismatch, true);
  assert.equal(stale.active, false);

  // Forbidden allowedContract == SmartAccount core MUST fail closed
  rpc.state.sessions.set(memberClassicKeyHash, A([
    I(250),
    H('398dc3f0227d7efac5533ed5ce9937390c158084'),
    I('9007199254740993'),
    I(2),
    I(1),
    I(150000000),
    I(1),
    B(''),
  ]));
  await assert.rejects(
    reader.inspectSessionKey(accountId, memberClassicKeyHash),
    /forbidden allowedContract/i,
  );
});

test('supports generalized loopback hosts, negative native IDs, 1 MB RPC cap, >7 scheme discovery, and inactive-scheme sessions', async () => {
  assert.equal(isLoopbackHost('localhost'), true);
  assert.equal(isLoopbackHost('127.0.0.2'), true);
  assert.equal(isLoopbackHost('node.localhost'), true);
  assert.equal(isLoopbackHost('[::1]'), true);
  assert.equal(isLoopbackHost('outside.test'), false);

  const rpcNeg = createNativeFixture();
  rpcNeg.state.contract.id = -9;
  const rLoop = createNativeAccountInspector({ ...trust, endpoint: 'http://127.0.0.2:10332/rpc' }, rpcNeg.send);
  assert.equal((await rLoop.verify()).height, 110);
  const rLocalhost = createNativeAccountInspector({ ...trust, endpoint: 'http://node.localhost:10332/rpc' }, rpcNeg.send);
  assert.equal((await rLocalhost.verify()).height, 110);
  rpcNeg.state.contract.id = 0;
  await assert.rejects(rLoop.verify(), /service/i);

  // > 1 MB RPC JSON response rejected before JSON.parse
  const prevFetch = globalThis.fetch;
  try {
    globalThis.fetch = async () => ({
      ok: true,
      status: 200,
      headers: new Headers(),
      text: async () => 'x'.repeat(1_050_000),
    });
    const rBig = createNativeAccountInspector(trust);
    await assert.rejects(rBig.verify(), /invalid response/i);
  } finally {
    globalThis.fetch = prevFetch;
  }

  // Dynamic > 9 scheme (0x80 = 128) uses PUSHINT16 (018000) + getSchemeInfo hydration
  const rpcExt = createNativeFixture();
  rpcExt.state.protocol.value[6].value.push(A([I(128), I(1)]));
  const pk128 = '88'.repeat(64);
  const kh128 = sha256Hex(`80${pk128}`);
  rpcExt.state.keys.set(kh128, A([I(128), B(pk128)]));
  rpcExt.setSingleKey(128, kh128);
  let sawPushInt16 = false;
  const wrappedSend = (method, params) => {
    if (method === 'invokescript') {
      const hexScript = Buffer.from(params[0], 'base64').toString('hex');
      const getSchemeInfoMethod = Buffer.from('getSchemeInfo', 'utf8').toString('hex');
      if (hexScript.includes(getSchemeInfoMethod)) {
        assert.ok(hexScript.includes('018000'), 'expected PUSHINT16 0x018000 for schemeId 128');
        sawPushInt16 = true;
        return {
          state: 'HALT',
          stack: [A([
            I(128),
            B(Buffer.from('Future-PQ-128', 'utf8').toString('hex')),
            I(64),
            I(128),
            I(65536),
            I(1),
          ])],
        };
      }
    }
    return rpcExt.send(method, params);
  };
  const rExt = createNativeAccountInspector(trust, wrappedSend);
  const extVerified = await rExt.verify();
  assert.equal(sawPushInt16, true);
  const row128 = extVerified.schemeStatuses.find((s) => s.id === 128);
  assert.equal(row128.name, 'Future-PQ-128');
  assert.equal(row128.registerKeyFeeGas, '0.102');
  assert.equal(row128.registrationBytes, 102);
  const extLookup = await rExt.lookup(accountId);
  // Fail-closed: unknown dynamically discovered scheme > 9 is NOT trusted as PQ without an explicit validated descriptor.
  assert.equal(extLookup.account.custody.family, 'Unknown');
  assert.equal(extLookup.pqStatus.pqProtected, false);

  // Explicit descriptor unlocks verified PQ classification for > 9 schemes, and cleared guardians still expose guardianGen.
  rpcExt.state.recovery = A([I(0), I(5), A([]), N]);
  const rExtTrusted = createNativeAccountInspector({
    ...trust,
    schemeDescriptors: { 128: { family: 'PostQuantum', isPostQuantum: true } },
  }, wrappedSend);
  const trustedLookup = await rExtTrusted.lookup(accountId);
  assert.equal(trustedLookup.account.custody.family, 'PostQuantum');
  assert.equal(trustedLookup.pqStatus.pqProtected, true);
  assert.equal(trustedLookup.recovery.guardianThresholdM, 0);
  assert.equal(trustedLookup.recovery.guardianGen, '5');

  // inspectSessionKey marks session using inactive/Reserved scheme #07 as active: false, schemeInactive: true
  const rpcSess = createNativeFixture();
  const pk07 = '77'.repeat(32);
  const kh07 = sha256Hex(`07${pk07}`);
  rpcSess.state.keys.set(kh07, A([I(7), B(pk07)]));
  rpcSess.state.sessions.set(kh07, A([
    I(250),
    H('d2a4cff31913016155e38e474a2c06d08be276cf'),
    I('9007199254740993'),
    I(2),
    I(1),
    I(150000000),
    I(0),
    B(''),
  ]));
  const rSess = createNativeAccountInspector(trust, rpcSess.send);
  const sessView = await rSess.inspectSessionKey(accountId, kh07);
  assert.equal(sessView.exists, true);
  assert.equal(sessView.active, false);
  assert.equal(sessView.schemeInactive, true);
});

test('local preview matches the archived Neo Express opening and the connected inspector', async () => {
  const { combined } = (await import('../../docs/engineering/NEO-EXPRESS-GAS-PAYMENT.json', { with: { type: 'json' } })).default;
  for (const input of [combined.accountId, combined.accountId.slice(2), ' ' + combined.accountId.toUpperCase() + ' ']) {
    const preview = previewAccountIdentity(input);
    assert.equal(preview.address, combined.proxy);
    assert.equal(preview.verificationScript, combined.verificationScript);
    assert.equal(preview.verificationScript.length, 120);
  }
  for (const raw of ['', null, undefined, 5, '0'.repeat(40), 'g'.repeat(40), '0x' + accountId + '00',
    accountId.slice(1), accountId + '0', combined.proxy]) {
    assert.equal(previewAccountIdentity(raw), null);
  }
  const rpc = createNativeFixture();
  const preview = previewAccountIdentity(accountId);
  assert.equal(preview.address, rpc.address);
  assert.equal(rpc.calls.length, 0);
  const reader = createNativeAccountInspector(trust, rpc.send);
  for (const input of [accountId, rpc.address]) {
    const result = await reader.lookup(input);
    assert.equal(result.address, preview.address);
    assert.equal(result.verificationScript, preview.verificationScript);
  }
});
