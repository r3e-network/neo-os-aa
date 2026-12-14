const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
const { createRequire } = require('node:module');
const { setTimeout: delay } = require('node:timers/promises');
const test = require('node:test');
const sdk = require('../../sdk/js/src');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { tx } = sdkRequire('@cityofzion/neon-js');
const { ml_dsa65 } = sdkRequire('@noble/post-quantum/ml-dsa.js');
const { assertManifest } = require('../../shared/nativeDiscovery.mjs');
const { startExpress } = require('./neo-express-host.cjs');
const { balance, submitMlDsa, unit } = require('./neo-express-workload.cjs');
const { checkAgreement, checkHeader } = require('./validator-agreement.cjs');

const height = 12;
const extension = [
  ['getFeePlan', 'Array', true, 'sponsorId:Hash160'],
  ['hasUsedFeePlan', 'Boolean', true, 'sponsorId:Hash160', 'planId:ByteArray', 'accountId:Hash160'],
  ['revokeFeePlan', 'Void', false, 'sponsorId:Hash160', 'expectedId:ByteArray'],
  ['setFeePlan', 'ByteArray', false, 'sponsorId:Hash160', 'expectedId:ByteArray', 'terms:ByteArray'],
];

function preparePlan(network, owner, id) {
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

function checkManifest(manifest, installed) {
  const methods = manifest.abi.methods;
  const extra = methods.filter(m => extension.some(([name]) => name === m.name));
  const signatures = extra.map(m => [m.name, m.returntype, m.safe, ...m.parameters.map(p => p.name + ':' + p.type)]);
  assert.deepEqual(signatures.sort((a, b) => a[0].localeCompare(b[0])), installed ? extension : []);
  // Apply the published v1 ABI check to the complete base method and event sets.
  const base = methods.filter(m => !extra.includes(m));
  assertManifest({ ...manifest, abi: { ...manifest.abi, methods: base } });
  return methods.length;
}

async function sample(nodes, id, index, installed) {
  const rows = await Promise.all(nodes.map(async ({ rpc }) => {
    await atTip(rpc, index);
    const [contract, discovery, header, block, query] = await Promise.all([
      rpc('getcontractstate', [sdk.CORE_HASH]),
      rpc('invokefunction', [sdk.CORE_HASH, 'getProtocolInfo', []]),
      rpc('getblockheader', [index, true]),
      rpc('getblock', [index, true]),
      installed && rpc('invokefunction', [sdk.CORE_HASH, 'getFeePlan',
        [{ type: 'Hash160', value: sdk.toDisplayHash160(id) }]]),
    ]);
    assert.equal(await rpc('getblockcount', []), index + 1, 'tip changed while sampling the manifest');
    assert.equal(contract.hash, sdk.CORE_HASH);
    const methods = checkManifest(contract.manifest, installed);
    assert.equal(discovery.state, 'HALT', discovery.exception);
    const info = discovery.stack[0].value;
    assert.equal(info.length, 9);
    assert.equal(info[0].value, '1');
    assert.equal(Buffer.from(info[4].value, 'base64').toString('hex'), sdk.PROFILE_DIGEST);
    assert.equal(info[5].value, '0');
    if (installed) {
      assert.equal(query.state, 'HALT', query.exception);
      assert.equal(query.stack[0].type, 'Array');
    }
    assert.equal(header.index, index);
    assert.equal(header.version, 0);
    for (const key of ['hash', 'index', 'version', 'previousblockhash', 'merkleroot', 'nextconsensus'])
      assert.equal(block[key], header[key], key);
    for (const transaction of block.tx) assert.equal(transaction.version, 0);
    return { hash: header.hash, previous: header.previousblockhash, transactions: block.tx.map(tx => tx.hash),
      methods, info, plan: installed ? query.stack[0].value : null };
  }));
  for (const row of rows.slice(1)) assert.deepEqual(row, rows[0]);
  return rows[0];
}

async function verifyPlan(host, { terms, txid, wire }, next) {
  assert.equal(next.plan.length, 6);
  const [planId, stored, ...counters] = next.plan;
  assert.equal(Buffer.from(planId.value, 'base64').length, 32);
  assert.deepEqual(Buffer.from(stored.value, 'base64'), terms);
  assert.deepEqual(counters.map(item => BigInt(item.value)), [1n, 0n, 6n * unit, 1n]);
  const rows = await Promise.all(host.nodes.map(async ({ rpc, node, pid, inclusion, validators }) => {
    const { block, execution } = await inclusion(txid);
    assert.equal(block.index, height + 1);
    assert.equal(block.hash, next.hash);
    assert.equal(await rpc('getrawtransaction', [txid, false]), wire);
    assert.equal(execution.stack[0].value, planId.value);
    const raw = await rpc('getblockheader', [block.hash, false]);
    const receipt = { networkMagic: host.networkMagic, height: block.index, blockHash: block.hash, txid,
      vmState: execution.vmstate, executionDigest: createHash('sha256').update(JSON.stringify(execution)).digest('hex') };
    checkHeader(Buffer.from(raw, 'base64').subarray(0, 109).toString('base64'), receipt);
    return { node, pid, validators, receipt, witness: block.witnesses[0] };
  }));
  checkAgreement(rows, host.validators);
}

test('offline owner authorization binds the exact first fee plan to a version-zero transaction', t => {
  const owner = ml_dsa65.keygen();
  t.after(() => owner.secretKey.fill(0));
  const network = 860833102;
  const id = sdk.accountIdFromKeyHash(sdk.keyHash(4, owner.publicKey));
  const plan = preparePlan(network, owner, id);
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

for (const configured of [true, false]) {
  const mode = configured ? 'delayed until block 12' : 'omitted';
  test('four validators agree across the fee fork with Paymaster ' + mode, { timeout: 480_000 }, async t => {
    const host = await startExpress(4, configured ? { paymasterHeight: height } : {});
    t.after(() => host.close());
    const { nodes, networkMagic, genesisHash } = host;
    await Promise.all(nodes.map(async ({ rpc }) => {
      const { protocol } = await rpc('getversion', []);
      const heights = name => protocol.hardforks.filter(fork => fork.name === name).map(fork => fork.blockheight);
      assert.deepEqual(heights('PostQuantum'), [0]);
      assert.deepEqual(heights('Paymaster'), configured ? [height] : []);
    }));
    const owner = ml_dsa65.keygen();
    t.after(() => owner.secretKey.fill(0));
    const id = sdk.accountIdFromKeyHash(sdk.keyHash(4, owner.publicKey));
    const proxy = sdk.proxyAddress(id);
    const chain = await sdk.discoverAccount(host.rpc, { networkMagic, genesisHash, activationHeight: 0 });
    const funding = await host.fund(sdk.toNeoAddress(proxy), 15);
    const opened = await submitMlDsa(host, chain, owner, null, 3n * unit, 1);
    assert.ok(opened.block.index < height - 1);
    await Promise.all(nodes.map(node => node.inclusion(opened.txid)));
    const initial = BigInt(funding.datoshi) - 3n * unit - opened.networkFee;
    const management = configured ? preparePlan(networkMagic, owner, id) : null;
    const before = await sample(nodes, id, height - 1, false);
    const installed = await sample(nodes, id, height, configured);
    if (configured) {
      assert.deepEqual(installed.plan, []);
      assert.equal((await host.rpc('sendrawtransaction', [management.wire])).hash, management.txid);
    }
    const next = await sample(nodes, id, height + 1, configured);
    assert.deepEqual(before.info, installed.info);
    assert.deepEqual(next.info, before.info);
    assert.deepEqual([before.methods, installed.methods, next.methods], configured ? [23, 27, 27] : [23, 23, 23]);
    assert.equal(installed.previous, before.hash);
    assert.equal(next.previous, installed.hash);
    assert.deepEqual(before.transactions, []);
    assert.deepEqual(installed.transactions, []);
    assert.deepEqual(next.transactions, configured ? [management.txid] : []);
    if (configured) await verifyPlan(host, management, next);
    await Promise.all(nodes.map(async ({ rpc }) => {
      assert.equal(await balance(rpc, proxy), initial - (configured ? 3n * unit : 0n));
    }));
    t.diagnostic([mode, host.identity.neoAssemblySha256, before.hash, installed.hash, next.hash].join(' '));
  });
}
