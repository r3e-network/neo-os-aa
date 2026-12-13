const assert = require('node:assert/strict');
const { createRequire } = require('node:module');
const test = require('node:test');
const sdk = require('../../sdk/js/src');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { tx } = sdkRequire('@cityofzion/neon-js');
const { ml_dsa65 } = sdkRequire('@noble/post-quantum/ml-dsa.js');
const { startExpress } = require('./neo-express-host.cjs');
const { unit } = require('./neo-express-workload.cjs');

test('four validators agree on an explicit return to the non-signing fallback key', { timeout: 600_000 }, async t => {
  const host = await startExpress(4);
  t.after(() => host.close());
  const { networkMagic, genesisHash, nodes } = host;
  const clients = await Promise.all(nodes.map(node =>
    sdk.discoverAccount(node.rpc, { networkMagic, genesisHash, activationHeight: 0 })));
  const keys = [];
  t.after(() => { for (const key of keys) key.secretKey.fill(0); });
  for (let slot = 0; slot < 3; slot++) {
    const pair = ml_dsa65.keygen();
    keys.push({ ...pair, keyHash: sdk.keyHash(4, pair.publicKey) });
  }
  keys.sort((a, b) => sdk.compareBytes(a.keyHash, b.keyHash));
  const roster = keys.map(key => key.keyHash);
  const id = sdk.thresholdGenesisAccountId(2, roster);
  const proxy = sdk.proxyAddress(id);
  const verificationScript = sdk.toHex(sdk.proxyScript(id));
  await host.fund(sdk.toNeoAddress(proxy), 30);

  async function submit(opening, script, expiry) {
    // Only slots 1 and 2 sign. Slot 0 is the fallback, even though it did not vote.
    function encode(fee, sign) {
      const transaction = new tx.Transaction({
        version: 0, nonce: opening ? 1 : 2, validUntilBlock: expiry,
        systemFee: String((opening ? 10n : 2n) * unit), networkFee: String(fee),
        script: sdk.toHex(script),
        signers: [{ account: sdk.toDisplayHash160(proxy).slice(2), scopes: tx.WitnessScope.CalledByEntry }],
      });
      const txid = '0x' + transaction.hash();
      const generation = opening ? 0n : 1n;
      const digest = sdk.txDigest(networkMagic, id, generation, generation, sdk.fromDisplayHash256(txid));
      const members = keys.map(({ publicKey, keyHash, secretKey }, slot) => ({
        schemeId: 4, publicKey, keyHash,
        signature: slot === 0 ? undefined : sign
          ? ml_dsa65.sign(digest, secretKey) : new Uint8Array(sdk.SCHEMES[4].signatureBytes),
      }));
      const proof = opening ? sdk.buildThresholdBootstrapProof({ thresholdM: 2, members })
        : sdk.buildThresholdProof(members.slice(1), roster);
      transaction.addWitness({ verificationScript, invocationScript: sdk.toHex(sdk.smartAccountInvocation(proof)) });
      return { txid, wire: Buffer.from(transaction.serialize(true), 'hex').toString('base64') };
    }
    const quote = async wire => BigInt((await host.rpc('calculatenetworkfee', [wire])).networkfee);
    const fee = await quote(encode(0n, false).wire);
    const { txid, wire } = encode(fee, true);
    assert.equal(await quote(wire), fee);
    assert.equal((await host.rpc('sendrawtransaction', [wire])).hash, txid);
    const receipts = await Promise.all(nodes.map(node => node.inclusion(txid)));
    const { block, execution } = receipts[0];
    await Promise.all(nodes.map(async (node, i) => {
      assert.equal(receipts[i].block.hash, block.hash);
      assert.deepEqual(receipts[i].execution, execution);
      assert.equal(await node.rpc('getrawtransaction', [txid, false]), wire);
    }));
    t.diagnostic(`height ${block.index}  ${opening ? '2-of-3 opening' : 'return proposal'}  ${txid}`);
    return { height: block.index, events: execution.notifications.filter(e => e.contract === sdk.CORE_HASH) };
  }

  async function readThreshold() {
    const states = await Promise.all(clients.map(async client => {
      assert.deepEqual(await client.getAccountAddress(id), proxy);
      return client.getAccount(id);
    }));
    const [account] = states;
    for (const state of states.slice(1)) assert.deepEqual(state, account);
    assert.equal(account.mode, 1);
    assert.equal(account.thresholdM, 2);
    assert.deepEqual(account.members, roster);
    assert.deepEqual(account.custodyKeyHash, roster[0]);
    assert.equal(account.epoch, 1n);
    assert.equal(account.rosterGen, 1n);
    return account;
  }

  await submit(true, sdk.bootstrapPrefixScript(id), await clients[0].getHeight() + 100);
  const before = await readThreshold();
  assert.equal(before.pendingChange, null);
  const target = [before.custodyKeyHash];
  const expiry = await clients[0].getHeight() + 100;
  const rid = sdk.proposeThresholdDigest(networkMagic, id, before.epoch, before.rosterGen, expiry, 0, target);
  const { height, events } = await submit(false, sdk.proposeThresholdScript(id, expiry, 0, target), expiry);
  assert.deepEqual(events.map(e => e.eventname), ['ThresholdProposed']);
  const [accountField, ridField, ready, end] = events[0].state.value;
  assert.equal(accountField.value, Buffer.from(id).toString('base64'));
  assert.equal(ridField.value, Buffer.from(rid).toString('base64'));
  const readyHeight = Number(ready.value), endHeight = Number(end.value);
  assert.ok(height < readyHeight && readyHeight < endHeight);
  const pendingChange = { rid, readyHeight, endHeight, epoch: before.epoch, rosterGen: before.rosterGen,
    thresholdM: 0, members: target };
  assert.deepEqual(await readThreshold(), { ...before, pendingChange });
  t.diagnostic(`four identical pending targets, window [${readyHeight}, ${endHeight}], Neo.dll ${host.identity.neoAssemblySha256}`);
});
