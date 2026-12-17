const assert = require('node:assert/strict');
const { createRequire } = require('node:module');
const { setTimeout: delay } = require('node:timers/promises');
const test = require('node:test');
const sdk = require('../../sdk/js/src');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { tx } = sdkRequire('@cityofzion/neon-js');
const { ml_dsa65 } = sdkRequire('@noble/post-quantum/ml-dsa.js');
const { startExpress } = require('./neo-express-host.cjs');
const { balance, unit } = require('./neo-express-workload.cjs');

async function atHeight(rpc, height) {
  const deadline = Date.now() + 60_000;
  for (;;) {
    const tip = await rpc('getblockcount', []) - 1;
    if (tip === height) return;
    assert.ok(tip < height && Date.now() < deadline, 'expected height ' + height + ', observed ' + tip);
    await delay(50);
  }
}

test('delayed HF_Iara requires the deployed service in the parent on all four nodes',
  { timeout: 480_000 }, async t => {
    const activationHeight = 16;
    const host = await startExpress(4, { activationHeight });
    t.after(() => host.close());
    const { networkMagic, genesisHash, nodes } = host;
    const trust = { networkMagic, genesisHash, activationHeight };
    const key = ml_dsa65.keygen();
    t.after(() => key.secretKey.fill(0));
    const hash = sdk.keyHash(4, key.publicKey);
    const id = sdk.accountIdFromKeyHash(hash);
    const proxy = sdk.proxyAddress(id);
    const transaction = new tx.Transaction({
      version: 0, nonce: 1, validUntilBlock: activationHeight + 100,
      systemFee: String(5n * unit), networkFee: String(unit),
      script: sdk.toHex(sdk.bootstrapPrefixScript(id)),
      signers: [{ account: sdk.toDisplayHash160(proxy).slice(2), scopes: tx.WitnessScope.CalledByEntry }],
    });
    const txid = '0x' + transaction.hash();
    const digest = sdk.txDigest(networkMagic, id, 0n, 0n, sdk.fromDisplayHash256(txid));
    const proof = sdk.buildBootstrapProof(4, key.publicKey, ml_dsa65.sign(digest, key.secretKey));
    transaction.addWitness({ invocationScript: sdk.toHex(sdk.smartAccountInvocation(proof)),
      verificationScript: sdk.toHex(sdk.proxyScript(id)) });
    const wire = Buffer.from(transaction.serialize(true), 'hex').toString('base64');
    await Promise.all(nodes.map(async ({ rpc }) => {
      const { protocol } = await rpc('getversion', []);
      const fork = protocol.hardforks.find(h => h.name === 'Iara');
      assert.equal(fork?.blockheight, activationHeight);
    }));
    const funding = await host.fund(sdk.toNeoAddress(proxy), 10);
    assert.ok(funding.height < activationHeight - 1);
    await Promise.all(nodes.map(async ({ rpc, inclusion }) => {
      await inclusion(funding.txid);
      for (const parent of [activationHeight - 2, activationHeight - 1]) {
        await atHeight(rpc, parent);
        await assert.rejects(rpc('getcontractstate', [sdk.CORE_HASH]), { code: -102 });
        await assert.rejects(rpc('sendrawtransaction', [wire]), { code: -509 });
        assert.ok(!(await rpc('getrawmempool', [])).includes(txid));
        assert.equal(await balance(rpc, proxy), 10n * unit);
        assert.equal(await rpc('getblockcount', []), parent + 1);
      }
      await atHeight(rpc, activationHeight);
      const { hash, manifest } = await rpc('getcontractstate', [sdk.CORE_HASH]);
      assert.equal(hash, sdk.CORE_HASH);
      assert.equal(manifest.abi.methods.length, 27);
      assert.equal(manifest.abi.events.length, 13);
    }));
    assert.equal((await host.rpc('sendrawtransaction', [wire])).hash, txid);
    const observations = await Promise.all(nodes.map(async ({ rpc, inclusion }) => {
      const { block, execution } = await inclusion(txid);
      assert.equal(block.index, activationHeight + 1);
      assert.equal(await rpc('getrawtransaction', [txid, false]), wire);
      const chain = await sdk.discoverAccount(rpc, trust);
      assert.deepEqual({ ...chain.schemeStatuses }, { 1: 1, 2: 1, 3: 1, 4: 1, 5: 0, 6: 0, 7: 0, 8: 1, 9: 1 });
      const account = await chain.getAccount(id);
      assert.equal(account.epoch, 1n);
      assert.deepEqual(account.custodyKeyHash, hash);
      assert.deepEqual((await chain.getKey(hash)).publicKey, key.publicKey);
      assert.equal(await balance(rpc, proxy), 4n * unit);
      const headers = await Promise.all([activationHeight - 1, activationHeight, block.index]
        .map(index => rpc('getblockheader', [index, true])));
      assert.deepEqual(headers.map(h => h.version), [0, 0, 0]);
      assert.equal(headers[2].hash, block.hash);
      for (let i = 1; i < headers.length; i++) assert.equal(headers[i].previousblockhash, headers[i - 1].hash);
      return { hashes: headers.map(h => h.hash), execution };
    }));
    for (const result of observations) assert.deepEqual(result, observations[0]);
    t.diagnostic('four validators at H-1 / H / H+1: ' + observations[0].hashes.join(' '));
  });
