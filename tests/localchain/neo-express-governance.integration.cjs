const assert = require('node:assert/strict');
const { createRequire } = require('node:module');
const test = require('node:test');
const sdk = require('../../sdk/js/src');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { ml_dsa65 } = sdkRequire('@noble/post-quantum/ml-dsa.js');
const { sc } = sdkRequire('@cityofzion/neon-js');
const { startExpress } = require('./neo-express-host.cjs');
const { submitMlDsa, unit } = require('./neo-express-workload.cjs');

test('four validators agree on both pending requests and their cancellation by rotation', { timeout: 600_000 }, async t => {
  assert.equal(typeof submitMlDsa, 'function');
  const host = await startExpress(4);
  t.after(() => host.close());
  assert.equal(host.nodes.length, 4);
  const trust = { networkMagic: host.networkMagic, genesisHash: host.genesisHash, activationHeight: 0 };
  const clients = await Promise.all(host.nodes.map(node => sdk.discoverAccount(node.rpc, trust, { batchSigningReads: true })));
  const keys = [];
  t.after(() => { for (const key of keys) key.secretKey.fill(0); });
  function fresh() {
    const key = ml_dsa65.keygen();
    keys.push(key);
    return { ...key, hash: sdk.keyHash(4, key.publicKey) };
  }
  const owner = fresh(), guardian = fresh(), target = fresh(), next = fresh();
  const id = sdk.accountIdFromKeyHash(owner.hash);
  const address = sdk.proxyAddress(id);
  await host.fund(sdk.toNeoAddress(address), 60);
  const expiry = await clients[0].getHeight() + 500;
  const register = (key, script) => sdk.registerKeyScript(4, key.publicKey, Uint8Array.of(sc.OpCode.DROP, ...script));
  let nonce = 0;
  async function submit(script, expected) {
    const { txid, block, execution, wire } = await submitMlDsa(host, clients[0], owner, script, 4n * unit, ++nonce);
    await Promise.all(host.nodes.map(async node => {
      const included = await node.inclusion(txid);
      assert.equal(included.block.hash, block.hash);
      assert.deepEqual(included.execution, execution);
      assert.equal(await node.rpc('getrawtransaction', [txid, false]), wire);
    }));
    const events = execution.notifications.filter(e => e.contract === sdk.CORE_HASH);
    assert.deepEqual(events.map(e => e.eventname), expected);
    t.diagnostic(`height ${block.index}  ${expected.join(' → ')}`);
    return events;
  }

  await submit(null, ['KeyRegistered', 'AccountCreated']);
  await submit(register(guardian, sdk.setGuardiansScript(id, expiry, 1, [guardian.hash])),
    ['KeyRegistered', 'GuardiansUpdated']);
  const proposal = sdk.proposeThresholdDigest(host.networkMagic, id, 1n, 0n, expiry, 1, [owner.hash]);
  await submit(sdk.proposeThresholdScript(id, expiry, 1, [owner.hash]), ['ThresholdProposed']);
  const recovery = sdk.initiateRecoveryDigest(host.networkMagic, id, 1n, 1n, 4, target.hash, expiry);
  const proof = sdk.buildThresholdProof([{ keyHash: guardian.hash, schemeId: 4,
    signature: ml_dsa65.sign(recovery, guardian.secretKey) }], [guardian.hash]);
  await submit(register(target, sdk.initiateRecoveryScript(id, 4, target.hash, expiry, proof)),
    ['KeyRegistered', 'RecoveryInitiated']);

  async function checkState(rotated) {
    await Promise.all(clients.map(async chain => {
      const [account, guardians, live] = await Promise.all([chain.getAccount(id), chain.getRecovery(id), chain.getAccountAddress(id)]);
      assert.deepEqual(live, address);
      assert.equal(account.epoch, rotated ? 2n : 1n);
      assert.equal(account.mode, 0);
      assert.equal(account.rosterGen, 0n);
      assert.equal(account.sessionEpoch, 0n);
      assert.deepEqual(account.custodyKeyHash, rotated ? next.hash : owner.hash);
      assert.equal(guardians.guardianGen, 2n);
      assert.deepEqual(guardians.guardians, [guardian.hash]);
      if (rotated) {
        assert.equal(account.pendingChange, null);
        assert.equal(guardians.pendingRecovery, null);
      } else {
        assert.deepEqual(account.pendingChange.rid, proposal);
        assert.deepEqual(guardians.pendingRecovery.rid, recovery);
        assert.deepEqual(guardians.pendingRecovery.targetKeyHash, target.hash);
      }
    }));
  }
  await checkState(false);
  const acceptance = ml_dsa65.sign(sdk.rotateDigest(host.networkMagic, id, 1n, 0n, 4, next.hash, expiry), next.secretKey);
  const events = await submit(register(next, sdk.rotateCustodyScript(id, 4, next.hash, expiry, undefined, acceptance)),
    ['KeyRegistered', 'ThresholdCancelled', 'RecoveryCancelled', 'CustodyRotated']);
  for (const [event, rid] of [[events[1], proposal], [events[2], recovery]]) {
    const fields = event.state.value.map(item => Uint8Array.from(Buffer.from(item.value, 'base64')));
    assert.deepEqual(fields, [id, rid]);
  }
  await checkState(true);
});
