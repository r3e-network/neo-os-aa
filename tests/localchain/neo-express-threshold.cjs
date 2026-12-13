const assert = require('node:assert/strict');
const { createRequire } = require('node:module');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { tx, sc, CONST } = sdkRequire('@cityofzion/neon-js');
const { ml_dsa65 } = sdkRequire('@noble/post-quantum/ml-dsa.js');
const sdk = require('../../sdk/js/src');
const { unit, balance } = require('./neo-express-workload.cjs');

// Compare the original balanced split with the smallest viable split.
// Budgets are specific to the fixed scripts and this chain's storage price.
async function runThresholds(host, observe, prior = 5) {
  assert.ok(prior === 1 || prior === 5, 'expected one or five prior registrations');
  const keys = [];
  try {
    for (let i = 0; i < 15; i++) {
      const key = ml_dsa65.keygen();
      keys.push({ ...key, keyHash: sdk.keyHash(4, key.publicKey) });
    }
    const sorted = group => group.sort((a, b) => Buffer.compare(a.keyHash, b.keyHash));
    const small = sorted(keys.slice(0, 5));
    const large = sorted(keys.slice(5));
    const first = await execute(host, small, 4, observe, large.slice(0, prior));
    const second = await execute(host, large, 10, observe, [], prior);
    return [first, second];
  } finally {
    for (const key of keys) key.secretKey.fill(0);
  }
}

async function execute(host, keys, m, observe, registrations = [], prior = 0) {
  const n = keys.length;
  const { rpc, networkMagic, genesisHash } = host;
  const chain = await sdk.discoverAccount(rpc, { networkMagic, genesisHash, activationHeight: 0 },
    { batchSigningReads: true });
  const roster = keys.map(k => k.keyHash);
  const accountId = sdk.thresholdGenesisAccountId(m, roster);
  const proxy = sdk.proxyAddress(accountId);
  const recipient = sdk.proxyAddress(sdk.accountIdFromKeyHash(sdk.keyHash(4, keys[0].publicKey)));
  const verificationScript = sdk.toHex(sdk.proxyScript(accountId));
  const funding = await host.fund(sdk.toNeoAddress(proxy), 60);
  let remaining = BigInt(funding.datoshi);
  const results = [];
  const all = (1 << n) - 1;
  const selections = m === n ? [all] : keys.map((_, i) => all ^ (1 << i));
  const transfer = new sc.ScriptBuilder().emitAppCall(CONST.NATIVE_CONTRACT_HASH.GasToken, 'transfer', [
    sc.ContractParam.hash160(sdk.toDisplayHash160(proxy)), sc.ContractParam.hash160(sdk.toDisplayHash160(recipient)),
    sc.ContractParam.integer(Number(unit)), sc.ContractParam.any(null),
  ]).emit(sc.OpCode.ASSERT).build();
  const stages = [selections[0], ...selections];
  if (registrations.length) stages.push(selections[0]);
  if (n === 10) {
    for (const [i, kh] of roster.entries()) {
      const registered = await chain.getKey(kh);
      if (i < prior) assert.deepEqual(registered.publicKey, keys[i].publicKey);
      else assert.equal(registered, null);
    }
  }
  let paid = 0n;
  for (const [index, mask] of stages.entries()) {
    const opening = index === 0;
    const register = index > selections.length;
    const payment = !opening && !register;
    const stage = register ? (registrations.length === 1 ? 'register-next-one' : 'register-next-five') : m + 'of' + n + (opening ? '-opening' : '-payment-' + index);
    const { state, height } = await chain.getSigningSnapshot(accountId);
    assert.equal(state.exists, !opening, stage);
    const systemFee = payment ? 2n * unit
      : register && registrations.length === 1 ? 21n * unit / 10n
      : opening && prior === 1 ? 195n * unit / 10n
      : 13n * unit;
    const script = register ? registrations.map(k =>
      sdk.toHex(sdk.registerKeyScript(4, k.publicKey, Uint8Array.of(sc.OpCode.DROP)))).join('')
      : opening ? sdk.toHex(sdk.bootstrapPrefixScript(accountId)) : transfer;
    const make = networkFee => new tx.Transaction({
      version: 0, nonce: index + 1, validUntilBlock: height + 100,
      systemFee: String(systemFee), networkFee: String(networkFee), script,
      signers: [{ account: sdk.toDisplayHash160(proxy).slice(2), scopes: tx.WitnessScope.CalledByEntry }],
    });
    function encode(transaction, digest) {
      const members = keys.map(({ keyHash, publicKey, secretKey }, slot) => {
        const member = { schemeId: 4, keyHash, publicKey };
        if (mask & (1 << slot)) {
          member.signature = digest ? ml_dsa65.sign(digest, secretKey) : new Uint8Array(3309);
          if (digest) assert.ok(ml_dsa65.verify(member.signature, digest, publicKey));
        }
        return member;
      });
      const proof = opening ? sdk.buildThresholdBootstrapProof({ thresholdM: m, members })
        : sdk.buildThresholdProof(members.filter(k => k.signature), roster);
      const invocation = sdk.smartAccountInvocation(proof);
      transaction.addWitness({ verificationScript, invocationScript: sdk.toHex(invocation) });
      return { wire: Buffer.from(transaction.serialize(true), 'hex'), invocationBytes: invocation.length };
    }
    const quote = async wire => BigInt((await rpc('calculatenetworkfee', [wire.toString('base64')])).networkfee);
    const networkFee = await quote(encode(make(0n)).wire);
    assert.ok(networkFee > 0n && remaining > systemFee + networkFee + unit);
    const transaction = make(networkFee);
    const txid = '0x' + transaction.hash();
    const digest = sdk.txDigest(networkMagic, accountId, state.epoch, state.rosterGen, sdk.fromDisplayHash256(txid));
    const { wire, invocationBytes } = encode(transaction, digest);
    assert.equal(await quote(wire), networkFee, stage);
    const accepted = await host.nodes[index % host.nodes.length].rpc('sendrawtransaction', [wire.toString('base64')]);
    assert.equal(accepted.hash, txid);
    const { block, execution } = await host.inclusion(txid);
    assert.ok(block.index > height);
    assert.ok(BigInt(execution.gasconsumed) > 0n && BigInt(execution.gasconsumed) <= systemFee);
    const included = block.tx.find(t => t.hash === txid);
    assert.equal(BigInt(included.netfee), networkFee);
    assert.equal(BigInt(included.sysfee), systemFee);
    const registered = execution.notifications.filter(event =>
      event.contract === sdk.CORE_HASH && event.eventname === 'KeyRegistered').length;
    assert.equal(registered, opening ? n - prior : register ? registrations.length : 0, stage);
    remaining -= systemFee + networkFee + (payment ? unit : 0n);
    if (payment) paid += unit;
    assert.equal(await balance(rpc, proxy), remaining);
    assert.equal(await balance(rpc, recipient), paid);
    await observe({ stage, txid, wire, accountId, proxy, recipient, roster, m });
    results.push({ stage, txid, mask, registrations: registered, height: block.index, blockHash: block.hash, vmState: execution.vmstate,
      invocationBytes, txBytes: wire.length, systemFee: String(systemFee), networkFee: String(networkFee),
      gasConsumed: execution.gasconsumed, payerBalance: String(remaining), recipientBalance: String(paid) });
  }
  return { m, n, schemeId: 4, accountId: sdk.toDisplayHash160(accountId), proxy: sdk.toNeoAddress(proxy),
    recipient: sdk.toNeoAddress(recipient), funding, results };
}

module.exports = { runThresholds };
