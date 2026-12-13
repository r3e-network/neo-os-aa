const assert = require('node:assert/strict');
const test = require('node:test');
const { createRequire } = require('node:module');
const { mkdir, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const sdk = require('../../sdk/js/src');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { ml_dsa65 } = sdkRequire('@noble/post-quantum/ml-dsa.js');
const { tx, sc, CONST } = sdkRequire('@cityofzion/neon-js');
const { startExpress } = require('./neo-express-host.cjs');
const { balance, submitMlDsa, unit } = require('./neo-express-workload.cjs');

const gas = '0x' + CONST.NATIVE_CONTRACT_HASH.GasToken;
const target = sdk.fromDisplayHash160(gas);
const count = 3;

// Private-chain boundary case. The full fee allowance is intentionally spent here.
async function payAtCap(host, chain, accountId, agent, recipient) {
  const { rpc, networkMagic } = host;
  const proxy = sdk.proxyAddress(accountId);
  const verification = sdk.proxyScript(accountId);
  const session = await chain.getSessionKey(accountId, agent.hash);
  const script = sdk.contractCallScript(gas, 'transfer',
    [proxy, recipient, unit, null], 15, Uint8Array.of(sc.OpCode.ASSERT));
  const validUntilBlock = Math.min(await chain.getHeight() + 100, session.validUntilBlock);
  const make = (networkFee, systemFee) => new tx.Transaction({
    version: 0, nonce: 100, validUntilBlock, networkFee: String(networkFee), systemFee: String(systemFee),
    script: sdk.toHex(script), signers: [{ account: sdk.toDisplayHash160(proxy).slice(2),
      scopes: tx.WitnessScope.CustomContracts, allowedContracts: [CONST.NATIVE_CONTRACT_HASH.GasToken] }],
  });
  function encode(transaction, signature) {
    const invocation = sdk.smartAccountInvocation(sdk.buildSessionProof(agent.hash, signature, 4));
    transaction.addWitness({ verificationScript: sdk.toHex(verification), invocationScript: sdk.toHex(invocation) });
    return { wire: Buffer.from(transaction.serialize(true), 'hex').toString('base64'), invocationBytes: invocation.length };
  }
  const quote = async wire => BigInt((await rpc('calculatenetworkfee', [wire])).networkfee);
  const template = encode(make(0n, 0n), new Uint8Array(sdk.schemeProfile(4).signatureBytes));
  const networkFee = await quote(template.wire);
  const systemFee = session.maxFeePerTx - networkFee;
  assert.ok(networkFee > 0n && systemFee > 0n);
  const transaction = make(networkFee, systemFee);
  const txid = '0x' + transaction.hash();
  const digest = sdk.txDigest(networkMagic, accountId, session.epoch, session.rosterGen, sdk.fromDisplayHash256(txid));
  const { wire, invocationBytes } = encode(transaction, ml_dsa65.sign(digest, agent.secretKey));
  assert.equal(await quote(wire), networkFee);
  assert.equal((await rpc('sendrawtransaction', [wire])).hash, txid);
  const { block, execution } = await host.inclusion(txid);
  assert.ok(block.index <= validUntilBlock);
  const entry = block.tx.find(t => t.hash === txid);
  assert.equal(BigInt(entry.netfee), networkFee);
  assert.equal(BigInt(entry.sysfee), systemFee);
  assert.equal(await rpc('getrawtransaction', [txid, false]), wire);
  const transfers = execution.notifications.filter(e => e.contract === gas && e.eventname === 'Transfer');
  assert.equal(transfers.length, 1);
  const [from, to, amount] = transfers[0].state.value;
  assert.deepEqual(Buffer.from(from.value, 'base64'), Buffer.from(proxy));
  assert.deepEqual(Buffer.from(to.value, 'base64'), Buffer.from(recipient));
  assert.equal(BigInt(amount.value), unit);
  return { txid, height: block.index, blockHash: block.hash, vmState: execution.vmstate,
    sender: sdk.toNeoAddress(proxy), recipient: sdk.toNeoAddress(recipient),
    recipientBalance: String(await balance(rpc, recipient)), invocationBytes, verificationBytes: verification.length,
    networkFee: String(networkFee), systemFee: String(systemFee), maxFeePerTx: String(session.maxFeePerTx) };
}

async function exercise(host, variant, expiry) {
  const { rpc, networkMagic, genesisHash } = host;
  const chain = await sdk.discoverAccount(rpc, { networkMagic, genesisHash, activationHeight: 0 },
    { batchSigningReads: true });
  const keys = [];
  const fresh = () => {
    const pair = ml_dsa65.keygen();
    keys.push(pair);
    return { ...pair, hash: sdk.keyHash(4, pair.publicKey) };
  };
  try {
    const owner = fresh();
    const next = fresh();
    const sessions = Array.from({ length: count }, fresh);
    const accountId = sdk.accountIdFromKeyHash(owner.hash);
    const proxy = sdk.proxyAddress(accountId);
    const funding = await host.fund(sdk.toNeoAddress(proxy), 60);
    let remaining = BigInt(funding.datoshi);
    const results = [];
    async function submit(stage, script, budget, n) {
      const { txid, wire, plan, block, execution, networkFee } =
        await submitMlDsa(host, chain, owner, script, budget, results.length + 1);
      const events = execution.notifications.filter(e => e.contract === sdk.CORE_HASH).map(e => e.eventname);
      const action = stage === 'opening' ? 'AccountCreated' : stage === 'rotation' ? 'CustodyRotated' : 'SessionKeyGranted';
      assert.deepEqual(events, Array.from({ length: n }, () => ['KeyRegistered', action]).flat());
      remaining -= budget + networkFee;
      assert.equal(await balance(rpc, proxy), remaining);
      results.push({ stage, txid, height: block.index, vmState: execution.vmstate, events,
        txBytes: Buffer.from(wire, 'base64').length, scriptBytes: plan.script.length,
        networkFee: String(networkFee), systemFee: String(budget), gasConsumed: execution.gasconsumed,
        balance: String(remaining) });
    }
    await submit('opening', null, 3n * unit, 1);
    const validUntil = expiry + 500;
    const compose = (key, build) => variant === 'stack'
      ? build(sdk.keyFromRegistration(4, key.publicKey))
      : sdk.registerKeyScript(4, key.publicKey, Uint8Array.of(sc.OpCode.DROP, ...build(key.hash)));
    const grants = sessions.map(key => compose(key, arg =>
      sdk.grantSessionKeyScript(accountId, arg, sdk.SESSION_SCOPE_DIRECT_CONTRACT, target, validUntil, unit, expiry)));
    const budget = 3n * unit;
    if (variant === 'separate') {
      for (const grant of grants) await submit('grant', grant, budget, 1);
    } else {
      await submit('grant', Uint8Array.from(Buffer.concat(grants)), BigInt(count) * budget, count);
    }
    for (const key of sessions) {
      assert.deepEqual((await chain.getKey(key.hash)).publicKey, key.publicKey);
      assert.deepEqual(await chain.getSessionKey(accountId, key.hash), {
        epoch: 1n, sessionEpoch: 0n, rosterGen: 0n, scopeMode: sdk.SESSION_SCOPE_DIRECT_CONTRACT,
        allowedContract: target, validUntilBlock: validUntil, maxFeePerTx: unit,
      });
    }
    const recipient = sdk.proxyAddress(sdk.accountIdFromKeyHash(fresh().hash));
    const sessionPayment = await payAtCap(host, chain, accountId, sessions[0], recipient);
    remaining -= unit + BigInt(sessionPayment.networkFee) + BigInt(sessionPayment.systemFee);
    assert.equal(await balance(rpc, proxy), remaining);
    const acceptance = ml_dsa65.sign(sdk.rotateDigest(networkMagic, accountId, 1n, 0n, 4, next.hash, expiry), next.secretKey);
    await submit('rotation', compose(next, arg =>
      sdk.rotateCustodyScript(accountId, 4, arg, expiry, undefined, acceptance)), budget, 1);
    const state = await chain.getAccount(accountId);
    assert.equal(state.epoch, 2n);
    assert.deepEqual(state.custodyKeyHash, next.hash);
    assert.deepEqual((await chain.getKey(next.hash)).publicKey, next.publicKey);
    assert.deepEqual(await chain.getAccountAddress(accountId), proxy);
    const grantsAfterRotation = await Promise.all(sessions.map(key => chain.getSessionKey(accountId, key.hash)));
    assert.deepEqual(grantsAfterRotation, [null, null, null]);
    sessionPayment.currentAfterRotation = grantsAfterRotation.filter(row => row !== null).length;
    return { variant, address: sdk.toNeoAddress(proxy), funding, results, sessionPayment };
  } finally {
    for (const key of keys) key.secretKey.fill(0);
  }
}

test('direct registration results and atomic grants preserve live authority and lower fees', { timeout: 600_000 }, async t => {
  assert.equal(typeof sdk.keyFromRegistration, 'function');
  const host = await startExpress();
  t.after(() => host.close());
  const runs = [];
  // The same absolute deadline keeps NeoVM integer widths identical across all arms.
  const expiry = await host.rpc('getblockcount', []) + 500;
  for (const variant of ['separate', 'batch', 'stack']) runs.push(await exercise(host, variant, expiry));
  for (const { address, sessionPayment: payment } of runs) {
    assert.equal(payment?.sender, address);
    assert.equal(payment.vmState, 'HALT');
    assert.equal(payment.verificationBytes, 60);
    assert.equal(payment.invocationBytes, 3345);
    assert.equal(BigInt(payment.networkFee) + BigInt(payment.systemFee), unit);
    assert.equal(BigInt(payment.recipientBalance), unit);
    assert.equal(payment.currentAfterRotation, 0);
  }
  const total = (i, field, stage = 'grant') => runs[i].results.filter(r => r.stage === stage)
    .reduce((sum, r) => sum + BigInt(r[field]), 0n);
  assert.equal(total(0, 'systemFee'), total(2, 'systemFee'));
  assert.equal(total(0, 'scriptBytes'), total(1, 'scriptBytes'), 'same grant arguments');
  assert.equal(total(0, 'scriptBytes', 'rotation'), total(1, 'scriptBytes', 'rotation'));
  for (const [stage, n] of [['grant', count], ['rotation', 1]]) {
    assert.equal(total(1, 'scriptBytes', stage) - total(2, 'scriptBytes', stage), BigInt(35 * n));
    for (const field of ['networkFee', 'gasConsumed', 'txBytes']) {
      assert.ok(total(1, field, stage) > total(2, field, stage), field);
      if (stage === 'grant') assert.ok(total(0, field) > total(2, field), field);
    }
  }
  const dir = join(__dirname, 'out');
  await mkdir(dir, { recursive: true });
  const report = { ...host.identity, networkMagic: host.networkMagic, genesisHash: host.genesisHash, expiry, runs };
  await writeFile(join(dir, 'neo-express-registration.json'), JSON.stringify(report, null, 2) + '\n');
});
