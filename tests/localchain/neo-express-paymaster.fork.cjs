const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
const { createRequire } = require('node:module');
const { setTimeout: delay } = require('node:timers/promises');
const test = require('node:test');
const sdk = require('../../sdk/js/src');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { tx, sc } = sdkRequire('@cityofzion/neon-js');
const { ml_dsa65 } = sdkRequire('@noble/post-quantum/ml-dsa.js');
const { falcon1024padded } = sdkRequire('@noble/post-quantum/falcon.js');
const { assertManifest } = require('../../shared/nativeDiscovery.mjs');
const { startExpress } = require('./neo-express-host.cjs');
const { balance, submitMlDsa, unit } = require('./neo-express-workload.cjs');
const { checkAgreement, checkHeader } = require('./validator-agreement.cjs');

function preparePlan(network, owner, id, height) {
  const terms = Buffer.alloc(29);
  terms.writeUInt32LE(height + 2, 1);
  terms.writeUInt32LE(height + 100, 5);
  terms.writeBigUInt64LE(6n * unit, 9);
  terms.writeBigUInt64LE(6n * unit, 17);
  terms.writeUInt32LE(1, 25);
  const script = sdk.contractCallScript(sdk.CORE_HASH, 'setFeePlan', [id, new Uint8Array(), terms]);
  const request = new tx.Transaction({
    version: 0, nonce: 2, validUntilBlock: height + 100, script: sdk.toHex(script),
    systemFee: String(2n * unit), networkFee: String(unit),
    signers: [{ account: sdk.toDisplayHash160(sdk.proxyAddress(id)).slice(2), scopes: tx.WitnessScope.CalledByEntry }],
  });
  const txid = '0x' + request.hash();
  const digest = sdk.txDigest(network, id, 1n, 0n, sdk.fromDisplayHash256(txid));
  const proof = sdk.buildSingleProof(ml_dsa65.sign(digest, owner.secretKey), 4);
  request.addWitness({ verificationScript: sdk.toHex(sdk.proxyScript(id)),
    invocationScript: sdk.toHex(sdk.smartAccountInvocation(proof)) });
  return { terms, txid, wire: Buffer.from(request.serialize(true), 'hex').toString('base64') };
}

async function atTip(rpc, target) {
  const deadline = Date.now() + 60_000;
  for (;;) {
    const current = await rpc('getblockcount', []) - 1;
    if (current === target) return;
    assert.ok(current < target && Date.now() < deadline, 'expected tip ' + target + ', got ' + current);
    await delay(40);
  }
}

async function readPlan(rpc, sponsor) {
  const query = await rpc('invokefunction', [sdk.CORE_HASH, 'getFeePlan',
    [{ type: 'Hash160', value: sdk.toDisplayHash160(sponsor) }]]);
  assert.equal(query.state, 'HALT', query.exception);
  assert.equal(query.stack[0].type, 'Array');
  return query.stack[0].value;
}

function falconOpening(network, sponsor, owner, planId, expiry) {
  const hash = sdk.keyHash(9, owner.publicKey);
  const id = sdk.accountIdFromKeyHash(hash);
  const signer = (account, scopes) => ({ account: sdk.toDisplayHash160(sdk.proxyAddress(account)).slice(2), scopes });
  const script = sdk.bootstrapPrefixScript(id, Buffer.concat([sdk.pushBytes(planId), Buffer.of(sc.OpCode.DROP)]));
  const request = new tx.Transaction({
    version: 0, nonce: 3, validUntilBlock: expiry, script: sdk.toHex(script),
    systemFee: String(5n * unit), networkFee: String(unit),
    signers: [signer(sponsor, tx.WitnessScope.None), signer(id, tx.WitnessScope.CalledByEntry)],
  });
  const txid = '0x' + request.hash();
  const digest = sdk.txDigest(network, id, 0n, 0n, sdk.fromDisplayHash256(txid));
  const signature = falcon1024padded.sign(digest, owner.secretKey);
  assert.equal(signature.length, 1280);
  assert.ok(falcon1024padded.verify(signature, digest, owner.publicKey));
  for (const [account, proof] of [[sponsor, Uint8Array.of(5)], [id, sdk.buildBootstrapProof(9, owner.publicKey, signature)]]) {
    request.addWitness({ verificationScript: sdk.toHex(sdk.proxyScript(account)),
      invocationScript: sdk.toHex(sdk.smartAccountInvocation(proof)) });
  }
  return { id, hash, txid, wire: Buffer.from(request.serialize(true), 'hex').toString('base64') };
}

async function submit(host, { txid, wire }) {
  assert.equal((await host.rpc('sendrawtransaction', [wire])).hash, txid);
  const rows = await Promise.all(host.nodes.map(async ({ rpc, node, pid, inclusion, validators }) => {
    const { block, execution } = await inclusion(txid);
    assert.equal(block.version, 0);
    assert.equal(block.tx[0].version, 0);
    assert.equal(await rpc('getrawtransaction', [txid, false]), wire);

    const raw = await rpc('getblockheader', [block.hash, false]);
    const receipt = { networkMagic: host.networkMagic, height: block.index, blockHash: block.hash, txid,
      vmState: execution.vmstate, executionDigest: createHash('sha256').update(JSON.stringify(execution)).digest('hex') };
    checkHeader(Buffer.from(raw, 'base64').subarray(0, 109).toString('base64'), receipt);
    return { node, pid, validators, receipt, witness: block.witnesses[0], execution };
  }));
  checkAgreement(rows, host.validators);
  return rows[0];
}

test('offline owner authorization binds the exact first fee plan to a version-zero transaction', t => {
  const owner = ml_dsa65.keygen();
  t.after(() => owner.secretKey.fill(0));
  const network = 860833102;
  const id = sdk.accountIdFromKeyHash(sdk.keyHash(4, owner.publicKey));
  const plan = preparePlan(network, owner, id, 12);
  const request = tx.Transaction.deserialize(Buffer.from(plan.wire, 'base64').toString('hex'));
  assert.equal(request.version, 0);
  assert.equal('0x' + request.hash(), plan.txid);
  assert.equal(request.signers.length, 1);
  assert.equal(request.signers[0].scopes, tx.WitnessScope.CalledByEntry);
  const invocation = Buffer.from(request.witnesses[0].invocationScript.toString(), 'hex');
  const { signature } = sdk.parseSingleProof(sdk.parseSmartAccountInvocation(invocation).proofBlob);
  const message = sdk.txDigest(network, id, 1n, 0n, sdk.fromDisplayHash256(plan.txid));
  assert.ok(ml_dsa65.verify(signature, message, owner.publicKey));
});

for (const activationHeight of [0, 12]) {
  test('four validators authorize a Falcon-padded-1024 opening with Iara at ' + activationHeight,
    { timeout: 480_000 }, async t => {
      const host = await startExpress(4, { activationHeight });
      t.after(() => host.close());
      const { nodes, networkMagic, genesisHash } = host;
      const owner = ml_dsa65.keygen();
      const user = falcon1024padded.keygen();
      t.after(() => { owner.secretKey.fill(0); user.secretKey.fill(0); });
      const id = sdk.accountIdFromKeyHash(sdk.keyHash(4, owner.publicKey));
      const proxy = sdk.proxyAddress(id);
      const funding = await host.fund(sdk.toNeoAddress(proxy), 15);
      if (activationHeight) assert.ok(funding.height < activationHeight - 1);
      const chains = await Promise.all(nodes.map(async ({ rpc, inclusion }) => {
        await inclusion(funding.txid);
        const { protocol } = await rpc('getversion', []);
        assert.equal(protocol.hardforks.find(f => f.name === 'Iara')?.blockheight, activationHeight);
        if (activationHeight) {
          await atTip(rpc, activationHeight - 1);
          await assert.rejects(rpc('getcontractstate', [sdk.CORE_HASH]), { code: -102 });
          assert.equal(await balance(rpc, proxy), BigInt(funding.datoshi));
          await atTip(rpc, activationHeight);
          const previous = await rpc('getblockhash', [activationHeight - 1]);
          const header = await rpc('getblockheader', [activationHeight, true]);
          assert.equal(header.previousblockhash, previous);
          assert.equal(header.version, 0);
        }
        const { manifest } = await rpc('getcontractstate', [sdk.CORE_HASH]);
        assertManifest(manifest);
        assert.equal(manifest.abi.methods.length, 27);
        assert.equal(manifest.abi.events.length, 13);
        assert.deepEqual(await readPlan(rpc, id), []);
        const chain = await sdk.discoverAccount(rpc, { networkMagic, genesisHash, activationHeight });
        assert.equal(chain.profileDigest, '7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e');
        assert.deepEqual({ ...chain.schemeStatuses }, { 1: 1, 2: 1, 3: 1, 4: 1, 5: 0, 6: 0, 7: 0, 8: 1, 9: 1 });
        return chain;
      }));
      const opened = await submitMlDsa(host, chains[0], owner, null, 3n * unit, 1);
      assert.ok(opened.block.index > activationHeight);
      const plan = preparePlan(networkMagic, owner, id, opened.block.index);
      const installed = await submit(host, plan);
      assert.ok(installed.receipt.height > opened.block.index);
      const planId = Buffer.from(installed.execution.stack[0].value, 'base64');
      assert.equal(planId.length, 32);
      const opening = falconOpening(networkMagic, id, user, planId, opened.block.index + 100);
      async function checkState(used) {
        await Promise.all(nodes.map(async ({ rpc }, i) => {
          const [storedId, stored, ...counters] = await readPlan(rpc, id);
          assert.deepEqual(Buffer.from(storedId.value, 'base64'), planId);
          assert.deepEqual(Buffer.from(stored.value, 'base64'), plan.terms);
          assert.deepEqual(counters.map(item => BigInt(item.value)), [1n, 0n, used ? 0n : 6n * unit, used ? 0n : 1n]);
          assert.equal(await balance(rpc, proxy), BigInt(funding.datoshi) - opened.networkFee - (used ? 12n : 6n) * unit);
          assert.equal(await balance(rpc, sdk.proxyAddress(opening.id)), 0n);
          const account = await chains[i].getAccount(opening.id);
          assert.equal(account.exists, used);
          if (used) {
            assert.equal(account.custodySchemeId, 9);
            assert.deepEqual(account.custodyKeyHash, opening.hash);
            assert.deepEqual((await chains[i].getKey(opening.hash)).publicKey, user.publicKey);
          }
        }));
      }
      await checkState(false);
      const settled = await submit(host, opening);
      assert.ok(settled.receipt.height > installed.receipt.height);
      await checkState(true);
      t.diagnostic([host.identity.neoAssemblySha256, opened.block.index, installed.receipt.height,
        settled.receipt.height, settled.receipt.blockHash].join(' '));
    });
}
