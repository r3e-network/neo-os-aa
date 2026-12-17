const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
const { mkdir, writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const { setTimeout: delay } = require('node:timers/promises');
const { createRequire } = require('node:module');
const test = require('node:test');
const sdk = require('../../sdk/js/src');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { tx, sc, wallet, CONST } = sdkRequire('@cityofzion/neon-js');
const { p256 } = sdkRequire('@noble/curves/nist.js');
const { ml_dsa65 } = sdkRequire('@noble/post-quantum/ml-dsa.js');
const { startExpress } = require('./neo-express-host.cjs');
const { balance, unit } = require('./neo-express-workload.cjs');
const { deployMarkerProbe } = require('./marker-host.cjs');
const { stack } = require('./temporary-probe.cjs');
const { checkAgreement, checkHeader } = require('./validator-agreement.cjs');

const gas = '0x' + CONST.NATIVE_CONTRACT_HASH.GasToken;
const sha = bytes => createHash('sha256').update(bytes).digest();
const fee = 6n * unit;
const hash = value => ({ type: 'Hash160', value: sdk.toDisplayHash160(value) });
const bytes = value => ({ type: 'ByteArray', value: Buffer.from(value).toString('base64') });
const signer = (address, scopes = tx.WitnessScope.CalledByEntry) =>
  ({ account: sdk.toDisplayHash160(address).slice(2), scopes });

function freshAccount(t) {
  const pair = ml_dsa65.keygen();
  t.after(() => pair.secretKey.fill(0));
  const keyHash = sdk.keyHash(4, pair.publicKey);
  const id = sdk.accountIdFromKeyHash(keyHash);
  return { ...pair, keyHash, id, proxy: sdk.proxyAddress(id) };
}

function freshSource(t) {
  const pair = p256.keygen();
  t.after(() => pair.secretKey.fill(0));
  const address = sdk.fromDisplayHash160('0x' + wallet.getScriptHashFromPublicKey(sdk.toHex(pair.publicKey)));
  return { ...pair, address };
}

function planId(network, sponsorId, epoch, rosterGen, adminHash) {
  const input = Buffer.alloc(106);
  input.write('NeoSA/FeePlan\x01', 0, 'ascii');
  input.writeUInt32LE(network, 14);
  input.set(sdk.fromDisplayHash160(sdk.CORE_HASH), 18);
  input.set(sponsorId, 38);
  input.writeBigUInt64BE(epoch, 58);
  input.writeBigUInt64BE(rosterGen, 66);
  input.set(adminHash, 74);
  return sha(input);
}

function terms(mode, start, end, budget, count, { source, beneficiaries, action } = {}) {
  assert.ok([0, 1, 2, 3].includes(mode), 'unsupported plan mode');
  const migration = mode === 1 || mode === 2;
  const value = Buffer.alloc(migration ? 113 : 29);
  value[0] = mode;
  value.writeUInt32LE(start, 1);
  value.writeUInt32LE(end, 5);
  value.writeBigUInt64LE(fee, 9);
  value.writeBigUInt64LE(budget, 17);
  value.writeUInt32LE(count, 25);
  if (migration) {
    value.set(sdk.fromDisplayHash160(gas), 29);
    value.writeBigUInt64LE(unit, 49);
    value.writeBigUInt64LE(2n * unit, 81);
  }
  const fields = [value];
  const hash160 = key => key instanceof Uint8Array && key.length === 20;
  if (mode === 3) {
    const { target, id, revision, perUser, method, data } = action;
    assert.ok(hash160(target) && id > 0 && perUser > 0 && /^[A-Za-z][A-Za-z0-9_]{0,31}$/.test(method)
      && data instanceof Uint8Array && data.length <= 64);
    const version = Buffer.alloc(10);
    version.writeUInt32LE(id, 0);
    version.writeUInt16LE(revision, 4);
    version.writeUInt32LE(perUser, 6);
    fields.push(target, version, Buffer.of(method.length), Buffer.from(method, 'ascii'), Buffer.of(data.length), data);
  }
  if (source !== undefined) {
    assert.ok(mode === 2 && hash160(source), 'source requires mode 2 and a script hash');
    value[0] |= 0x40;
    fields.push(source);
  }
  if (beneficiaries !== undefined) {
    assert.ok(Array.isArray(beneficiaries) && beneficiaries.length >= 1 && beneficiaries.length <= 64
      && beneficiaries.every(hash160), 'expected 1 to 64 beneficiary script hashes');
    const sorted = [...beneficiaries].sort(Buffer.compare);
    for (let i = 1; i < sorted.length; i++)
      assert.notEqual(Buffer.compare(sorted[i - 1], sorted[i]), 0, 'duplicate beneficiary');
    value[0] |= 0x80;
    fields.push(...sorted);
  }
  return Buffer.concat(fields);
}

function feeWitness(sponsorId) {
  return Buffer.concat([Buffer.from('030c01053c', 'hex'), sdk.proxyScript(sponsorId)]);
}

function application(userId, plan, source, amount = 0n) {
  const tail = [sdk.pushBytes(plan), Buffer.of(sc.OpCode.DROP)];
  if (amount) {
    tail.push(sdk.contractCallScript(gas, 'transfer', [source, sdk.proxyAddress(userId), amount, null],
      15, Uint8Array.of(sc.OpCode.ASSERT)));
  }
  return sdk.bootstrapPrefixScript(userId, Buffer.concat(tail));
}

function addProxyWitness(transaction, id, proof) {
  transaction.addWitness({ verificationScript: sdk.toHex(sdk.proxyScript(id)),
    invocationScript: sdk.toHex(sdk.smartAccountInvocation(proof)) });
}

function signProxy(transaction, network, owner, opening, sizing = false) {
  const rawHash = sdk.fromDisplayHash256('0x' + transaction.hash());
  const digest = sdk.txDigest(network, owner.id, opening ? 0n : 1n, 0n, rawHash);
  const signature = sizing ? new Uint8Array(sdk.SCHEMES[4].signatureBytes) : ml_dsa65.sign(digest, owner.secretKey);
  addProxyWitness(transaction, owner.id, opening
    ? sdk.buildBootstrapProof(4, owner.publicKey, signature) : sdk.buildSingleProof(signature, 4));
}

function signTraditional(transaction, network, owner) {
  const message = Buffer.from(transaction.getMessageForSigning(network), 'hex');
  const signature = p256.sign(message, owner.secretKey, { prehash: true });
  transaction.addWitness(tx.Witness.fromSignature(sdk.toHex(signature), sdk.toHex(owner.publicKey)));
}

function encoded(transaction, systemFee, networkFee) {
  return { txid: '0x' + transaction.hash(), wire: Buffer.from(transaction.serialize(true), 'hex').toString('base64'),
    systemFee, networkFee, total: systemFee + networkFee };
}

async function ownerTransaction(host, sponsor, script, opening, nonce, validUntilBlock) {
  const systemFee = (opening ? 3n : 2n) * unit;
  const make = (networkFee, sizing) => {
    const transaction = new tx.Transaction({ version: 0, nonce, validUntilBlock,
      signers: [signer(sponsor.proxy)], script: sdk.toHex(script),
      systemFee: String(systemFee), networkFee: String(networkFee) });
    signProxy(transaction, host.networkMagic, sponsor, opening, sizing);
    return encoded(transaction, systemFee, networkFee);
  };
  const quote = async request => BigInt((await host.rpc('calculatenetworkfee', [request.wire])).networkfee);
  const networkFee = await quote(make(0n, true));
  assert.ok(networkFee > 0n);
  const signed = make(networkFee, false);
  assert.equal(await quote(signed), networkFee);
  return signed;
}

// Only public sponsor data reaches this builder. The user's signed script
// commits to the plan, including when the source signs a migration as well.
function sponsored(network, sponsorId, user, source, amount, plan, nonce, validUntilBlock) {
  const signers = [signer(sdk.proxyAddress(sponsorId), tx.WitnessScope.None), signer(user.proxy)];
  if (amount) signers.push(signer(source.address));
  const script = application(user.id, plan, source.address, amount);
  assert.equal(script.length, amount ? 196 : 105);
  const transaction = new tx.Transaction({ version: 0, nonce, validUntilBlock, signers,
    script: sdk.toHex(script), systemFee: String(fee - unit), networkFee: String(unit) });
  addProxyWitness(transaction, sponsorId, Uint8Array.of(0x05));
  signProxy(transaction, network, user, true);
  if (amount) signTraditional(transaction, network, source);
  const result = encoded(transaction, fee - unit, unit);
  const raw = Buffer.from(result.wire, 'base64');
  const countOffset = transaction.serialize(false).length / 2;
  assert.equal(raw[countOffset], signers.length);
  assert.deepEqual(raw.subarray(countOffset + 1, countOffset + 66), feeWitness(sponsorId));
  return result;
}

function signedAction(network, sponsorId, user, action, plan, nonce, validUntilBlock) {
  const args = action.data.length ? [user.address, action.data] : [user.address];
  const script = Buffer.concat([sdk.pushBytes(plan), Buffer.of(sc.OpCode.DROP),
    sdk.contractCallScript(action.target, action.method, args, 0x0b, Buffer.of(sc.OpCode.ASSERT))]);
  const transaction = new tx.Transaction({ version: 0, nonce, validUntilBlock,
    signers: [signer(sdk.proxyAddress(sponsorId), tx.WitnessScope.None), signer(user.address)],
    script: sdk.toHex(script), systemFee: String(fee - unit), networkFee: String(unit) });
  addProxyWitness(transaction, sponsorId, Uint8Array.of(0x05));
  signTraditional(transaction, network, user);
  return encoded(transaction, fee - unit, unit);
}

function decode(item) {
  switch (item.type) {
    case 'Any': assert.equal(item.value ?? null, null); return null;
    case 'ByteString':
    case 'Buffer': return Buffer.from(item.value, 'base64');
    case 'Integer': return BigInt(item.value);
    case 'Boolean': return item.value;
    case 'Array': return item.value.map(decode);
    default: assert.fail('Unexpected NeoVM type ' + item.type);
  }
}

async function read(rpc, method, ...args) {
  const result = await rpc('invokefunction', [sdk.CORE_HASH, method, args]);
  assert.equal(result.state, 'HALT', method + ' ' + result.exception);
  assert.equal(result.stack.length, 1, method);
  return decode(result.stack[0]);
}

async function checkPlan(rpc, sponsorId, plan) {
  const actual = await read(rpc, 'getFeePlan', hash(sponsorId));
  assert.deepEqual(actual, plan ? [plan.id, plan.data, 1n, 0n, plan.budget, BigInt(plan.count)] : []);
}

async function checkAccount(rpc, user, opened) {
  const [account, key, address] = await Promise.all([
    read(rpc, 'getAccount', hash(user.id)), read(rpc, 'getKey', bytes(user.keyHash)),
    read(rpc, 'getAccountAddress', hash(user.id)),
  ]);
  assert.deepEqual(address, Buffer.from(user.proxy));
  assert.deepEqual(account, opened
    ? [true, 4n, Buffer.from(user.keyHash), 0n, 1n, 0n, 0n, [], null, 0n]
    : [false, 0n, Buffer.alloc(0), 0n, 0n, 0n, 0n, [], null, 0n]);
  assert.deepEqual(key, opened ? [4n, Buffer.from(user.publicKey)] : null);
}

function checkOpeningEvents(execution, user, source, amount) {
  const events = (contract, name) => execution.notifications
    .filter(e => e.contract === contract && e.eventname === name).map(e => decode(e.state));
  assert.deepEqual(events(sdk.CORE_HASH, 'KeyRegistered'), [[Buffer.from(user.keyHash), 4n]]);
  assert.deepEqual(events(sdk.CORE_HASH, 'AccountCreated'),
    [[Buffer.from(user.id), Buffer.from(user.proxy), 4n, Buffer.from(user.keyHash)]]);
  assert.deepEqual(events(gas, 'Transfer'), amount
    ? [[Buffer.from(source.address), Buffer.from(user.proxy), amount]] : []);
}

async function settle(t, host, request, send = true) {
  const { wire, txid, systemFee, networkFee } = request;
  if (send) assert.equal((await host.rpc('sendrawtransaction', [wire])).hash, txid);
  const rows = await Promise.all(host.nodes.map(async ({ node, pid, validators, inclusion, rpc }) => {
    const { block, execution } = await inclusion(txid);
    assert.equal(block.tx.length, 1);
    assert.equal(BigInt(block.tx[0].netfee), networkFee);
    assert.equal(BigInt(block.tx[0].sysfee), systemFee);
    assert.equal(await rpc('getblockhash', [block.index]), block.hash);
    assert.equal(await rpc('getrawtransaction', [txid, false]), wire);
    const raw = await rpc('getblockheader', [block.hash, false]);
    const header = Buffer.from(raw, 'base64').subarray(0, 109).toString('base64');
    const receipt = { networkMagic: host.networkMagic, height: block.index, blockHash: block.hash,
      txid, vmState: execution.vmstate, executionDigest: sha(JSON.stringify(execution)).toString('hex') };
    checkHeader(header, receipt);
    return { node, pid, validators, receipt, execution, header, witness: block.witnesses[0] };
  }));
  const observers = checkAgreement(rows, host.validators);
  host.receipts.push({ ...rows[0].receipt, header: rows[0].header, networkFee, systemFee,
    observers: observers.map(({ node, pid, signers }) => ({ node, pid, signers, witness: rows[node].witness })) });
  t.diagnostic('HALT ' + rows[0].receipt.height + ' ' + rows[0].receipt.blockHash + ' fee=' + request.total);
  return rows[0].execution;
}

async function reject(rpc, { txid, wire }) {
  await assert.rejects(rpc('sendrawtransaction', [wire]), { code: -500, message: /\bInvalid\b/ });
  assert.ok(!(await rpc('getrawmempool', [])).includes(txid));
  await assert.rejects(rpc('getrawtransaction', [txid, true]), { code: -103 });
  await assert.rejects(rpc('getapplicationlog', [txid, 'Application']), { code: -100 });
}

test('Paymaster wire formats reproduce the published NEP vectors', () => {
  const sponsor = Buffer.alloc(20, 0x53);
  const user = Buffer.from('5164dfb10849d7e275b05be7e4babec47c9f5cbb', 'hex');
  const source = Buffer.from('11b7272a59582d7ef17124d67e55b6b6e9e4a01b', 'hex');
  const plan = planId(860833102, sponsor, 2n, 1n, Buffer.alloc(32, 0x67));
  assert.equal(plan.toString('hex'), '9e25c3d7c26a8e6aa0ab73b967a43e45d7b0243e4b14b51caf102d836c06a593');
  assert.equal(terms(0, 1_000_001, 1_100_000, 600n * unit, 100).toString('hex'),
    '0041420f00e0c810000046c32300000000005847f80d00000064000000');
  assert.equal(sha(feeWitness(sponsor)).toString('hex'), 'a1eb29cc28c15acb23059d126ff8e756dc764f2a24a79a519bf249e1d0bce1bf');
  const plain = application(user, plan);
  const migration = application(user, plan, source, 1n);
  assert.equal(plain.length, 105);
  assert.equal(migration.length, 192);
  assert.equal(sha(plain).toString('hex'), 'a549f6a04b221b0cdd4ed5e02a65b85f102bc127253d3a09ef5c4acfa6224d20');
  assert.equal(sha(migration).toString('hex'), '606294079a5158ff14f84eb66fa3c7a431918ed8fd0023f6d7812f8cc28836b7');
});

test('targeted plan wire keeps the asset prefix, optional source and sorted proxy hashes', () => {
  const encode = (mode, restrictions) => terms(mode, 12, 300, 2n * fee, 2, restrictions);
  const source = Buffer.from('11b7272a59582d7ef17124d67e55b6b6e9e4a01b', 'hex');
  const low = Buffer.from(sdk.proxyAddress(Buffer.alloc(20, 1)));
  const high = Buffer.from(low).fill(0xff, 0, 1).fill(0, 19);
  // The low wire value sorts last in display order.
  assert.ok(Buffer.compare(low, high) < 0 && sdk.toDisplayHash160(low) > sdk.toDisplayHash160(high));
  const beneficiaries = [high, low];
  const mandatory = encode(2);
  assert.equal(mandatory.length, 113);
  assert.deepEqual(mandatory.subarray(1), encode(1).subarray(1));
  for (const mode of [0, 1, 2]) {
    const base = encode(mode);
    const one = encode(mode, { beneficiaries: [low] });
    assert.equal(one[0], 0x80 | mode);
    assert.deepEqual(one.subarray(1), Buffer.concat([base.subarray(1), low]));
    const many = Array.from({ length: 64 }, (_, i) => Buffer.alloc(20, i + 1));
    const full = encode(mode, { beneficiaries: [...many].reverse() });
    assert.deepEqual(full.subarray(base.length), Buffer.concat(many));
  }
  const fixed = encode(2, { source });
  assert.equal(fixed[0], 0x42);
  assert.deepEqual(fixed.subarray(1), Buffer.concat([mandatory.subarray(1), source]));
  const targeted = encode(2, { source, beneficiaries });
  assert.equal(targeted.length, 173);
  assert.equal(targeted[0], 0xc2);
  assert.deepEqual(targeted.subarray(1), Buffer.concat([mandatory.subarray(1), source, low, high]));
  assert.deepEqual(beneficiaries, [high, low]);
  for (const mode of [0, 1]) assert.throws(() => encode(mode, { source }), /source/);
  for (const list of [[], [low, low], [low.subarray(1)], Array.from({ length: 65 }, (_, i) => Buffer.alloc(20, i + 1))])
    assert.throws(() => encode(2, { beneficiaries: list }), /beneficiar/);
});

test('signed wire uses only public sponsor data for both opening templates', t => {
  const network = 860833102;
  const sponsor = Buffer.alloc(20, 0x53);
  const plan = planId(network, sponsor, 2n, 1n, Buffer.alloc(32, 0x67));
  const user = freshAccount(t), source = freshSource(t);
  for (const amount of [0n, unit]) {
    const { wire, txid } = sponsored(network, sponsor, user, source, amount, plan, 1, 100);
    const parsed = tx.Transaction.deserialize(Buffer.from(wire, 'base64').toString('hex'));
    assert.equal('0x' + parsed.hash(), txid);
    assert.deepEqual(parsed.signers.map(s => s.scopes), amount ? [0, 1, 1] : [0, 1]);
    const [payer, opening, transfer] = parsed.witnesses;
    assert.deepEqual(Buffer.from(payer.serialize(), 'hex'), feeWitness(sponsor));
    const invocation = Buffer.from(opening.invocationScript.toString(), 'hex');
    const proof = sdk.parseBootstrapProof(sdk.parseSmartAccountInvocation(invocation).proofBlob);
    const digest = sdk.txDigest(network, user.id, 0n, 0n, sdk.fromDisplayHash256(txid));
    assert.ok(ml_dsa65.verify(proof.signature, digest, user.publicKey));
    if (amount) {
      const message = Buffer.from(parsed.getMessageForSigning(network), 'hex');
      const signature = Buffer.from(transfer.invocationScript.toString(), 'hex').subarray(2);
      assert.ok(p256.verify(signature, message, source.publicKey, { prehash: true }));
    }
  }
});

test('application wire binds the deployment, per-user limit, campaign and existing signer', t => {
  const network = 860833102, sponsor = Buffer.alloc(20, 0x53), plan = Buffer.alloc(32, 0x6a);
  const user = freshSource(t), other = freshSource(t);
  const action = { target: Buffer.alloc(20, 0x23), id: 0x01020304, revision: 0x1234,
    perUser: 2, method: 'claim', data: Buffer.of(7, 1) };
  const data = terms(3, 1, 300, 3n * fee, 3, { action });
  assert.equal(data[0], 3);
  assert.equal(data.length, 68);
  assert.equal(data.subarray(29).toString('hex'), '23'.repeat(20) + '0403020134120200000005636c61696d020701');
  const beneficiaries = [other.address, user.address];
  const invited = terms(3, 1, 300, 3n * fee, 3, { action, beneficiaries });
  assert.equal(invited[0], 0x83);
  assert.equal(invited.length, 108);
  assert.deepEqual(invited.subarray(1), Buffer.concat([data.subarray(1), ...beneficiaries.sort(Buffer.compare)]));
  const { wire, txid } = signedAction(network, sponsor, user, action, plan, 1, 100);
  const parsed = tx.Transaction.deserialize(Buffer.from(wire, 'base64').toString('hex'));
  assert.equal('0x' + parsed.hash(), txid);
  assert.equal(parsed.script.toString().toLowerCase(), '0c20' + plan.toString('hex') + '450c0207010c14'
    + sdk.toHex(user.address) + '12c01b0c05636c61696d0c14' + '23'.repeat(20) + '41627d5b5239');
  assert.deepEqual(parsed.signers.map(s => s.scopes), [0, 1]);
  assert.equal(parsed.witnesses.length, 2);
  assert.deepEqual(Buffer.from(parsed.witnesses[0].serialize(), 'hex'), feeWitness(sponsor));
  const message = Buffer.from(parsed.getMessageForSigning(network), 'hex');
  const signature = Buffer.from(parsed.witnesses[1].invocationScript.toString(), 'hex').subarray(2);
  assert.ok(p256.verify(signature, message, user.publicKey, { prehash: true }));
  const noData = { ...action, data: Buffer.alloc(0) };
  const oneArg = terms(3, 1, 300, 3n * fee, 3, { action: noData });
  assert.equal(oneArg.length, 66);
  assert.equal(oneArg[65], 0);
  const request = signedAction(network, sponsor, user, noData, plan, 2, 100);
  const single = tx.Transaction.deserialize(Buffer.from(request.wire, 'base64').toString('hex'));
  assert.equal(single.script.toString().toLowerCase(), '0c20' + plan.toString('hex') + '450c14'
    + sdk.toHex(user.address) + '11c01b0c05636c61696d0c14' + '23'.repeat(20) + '41627d5b5239');
  assert.throws(() => terms(3, 1, 300, 3n * fee, 3, { action, source: user.address }), /source/);
});

test('four Neo Express validators settle active Paymaster openings and reject unsuccessful migrations',
  { timeout: 600_000 }, activeScenario());

test('four Neo Express validators enforce targeted beneficiaries, source and mandatory migration',
  { timeout: 600_000 }, activeScenario('targeted'));

test('four Neo Express validators settle application claims and enforce a two-use signer limit',
  { timeout: 600_000 }, activeScenario('application'));

function activeScenario(scenario = '') {
  return async t => {
    const host = await startExpress(4);
    t.after(() => host.close());
    await Promise.all(host.nodes.map(async ({ rpc }) => {
      const { protocol } = await rpc('getversion', []);
      const activation = protocol.hardforks.find(fork => fork.name === 'Iara');
      assert.equal(activation?.blockheight, 0, 'this scenario requires Iara at genesis');
      const { manifest } = await rpc('getcontractstate', [sdk.CORE_HASH]);
      assert.equal(manifest.abi.methods.length, 27);
      assert.equal(manifest.abi.events.length, 13);
      for (const name of ['setFeePlan', 'getFeePlan', 'revokeFeePlan', 'hasUsedFeePlan'])
        assert.ok(manifest.abi.methods.some(m => m.name === name), name);
    }));
    host.receipts = [];
    const observations = await exercise(t, host, scenario);
    const report = { ...host.identity, networkMagic: host.networkMagic, genesisHash: host.genesisHash,
      validators: host.validators, receipts: host.receipts, observations, rebuild: host.rebuild,
      application: host.application, targeted: host.targeted };
    const dir = join(__dirname, 'out');
    await mkdir(dir, { recursive: true });
    const filename = 'neo-express-paymaster' + (scenario ? '-' + scenario : '') + '.json';
    await writeFile(join(dir, filename),
      JSON.stringify(report, (_, value) => typeof value === 'bigint' ? String(value) : value, 2) + '\n');
  };
}

async function exercise(t, host, scenario) {
  const targeted = scenario === 'targeted';
  const { nodes, networkMagic } = host;
  const all = inspect => Promise.all(nodes.map(({ rpc }) => inspect(rpc)));
  const sponsor = freshAccount(t);
  const source = freshSource(t);
  const funding = await host.fund(sdk.toNeoAddress(sponsor.proxy), 60);
  const deposit = await host.fund(sdk.toNeoAddress(source.address), targeted ? 2 : 1);
  await Promise.all(nodes.map(node => node.inclusion(deposit.txid)));
  const start = deposit.height + 1;
  const expiry = start + 300;
  let payerGas = BigInt(funding.datoshi);
  let sourceGas = BigInt(deposit.datoshi);
  let nonce = 0;
  let plan;
  const observations = [];
  const record = (stage, txid, outcome, transfer) => observations.push({ stage, txid, outcome, payerGas, sourceGas, ...transfer,
    planId: plan?.id.toString('hex') ?? null, budget: plan?.budget ?? null, count: plan?.count ?? null });

  async function manage(stage, script, opening = false) {
    const request = await ownerTransaction(host, sponsor, script, opening, ++nonce, expiry);
    const execution = await settle(t, host, request);
    payerGas -= request.total;
    await all(async rpc => assert.equal(await balance(rpc, sponsor.proxy), payerGas));
    t.diagnostic(stage + ' ' + request.txid + ' payer=' + payerGas);
    return { execution, txid: request.txid };
  }

  async function install(mode, budget, count, restrictions) {
    const previous = plan?.id ?? Buffer.alloc(0);
    const data = terms(mode, start, expiry, budget, count, restrictions);
    const script = sdk.contractCallScript(sdk.CORE_HASH, 'setFeePlan', [sponsor.id, previous, data]);
    const { execution, txid } = await manage('setFeePlan', script);
    const id = planId(networkMagic, sponsor.id, 1n, 0n, sdk.fromDisplayHash256(txid));
    assert.deepEqual(execution.stack.map(decode), [id]);
    assert.notDeepEqual(id, previous);
    plan = { id, data, budget, count };
    await all(rpc => checkPlan(rpc, sponsor.id, plan));
  }

  async function attempt(stage, user, amount, accepted, requestedId = plan.id, signedSource = source) {
    const request = sponsored(networkMagic, sponsor.id, user, signedSource, amount, requestedId, ++nonce, expiry);
    const verify = opened => all(async rpc => {
      const [used, balances] = await Promise.all([
        read(rpc, 'hasUsedFeePlan', hash(sponsor.id), bytes(requestedId), hash(user.id)),
        Promise.all([sponsor.proxy, source.address, user.proxy].map(address => balance(rpc, address))),
        checkPlan(rpc, sponsor.id, plan), checkAccount(rpc, user, opened),
      ]);
      assert.equal(used, opened);
      assert.deepEqual(balances, [payerGas, sourceGas, opened ? amount : 0n]);
    });
    await verify(false);
    if (accepted) {
      const quotes = await all(async rpc => BigInt((await rpc('calculatenetworkfee', [request.wire])).networkfee));
      assert.ok(quotes[0] > 0n && quotes[0] <= request.networkFee && quotes.every(f => f === quotes[0]));
      const execution = await settle(t, host, request);
      checkOpeningEvents(execution, user, source, amount);
      payerGas -= fee;
      sourceGas -= amount;
      plan.budget -= fee;
      plan.count--;
    } else {
      await all(rpc => reject(rpc, request));
    }
    await verify(accepted);
    record(stage, request.txid, accepted ? 'HALT' : 'Invalid', targeted ? {
      accountId: sdk.toDisplayHash160(user.id), beneficiary: sdk.toDisplayHash160(user.proxy),
      source: amount ? sdk.toDisplayHash160(signedSource.address) : null, amount,
    } : undefined);
    t.diagnostic(stage + (accepted ? ' HALT ' : ' rejected -500 ') + request.txid + ' payer=' + payerGas + ' source=' + sourceGas
      + ' remaining=' + (plan ? plan.budget + '/' + plan.count : 'revoked'));
    return request.txid;
  }

  const opened = await manage('sponsor', sdk.bootstrapPrefixScript(sponsor.id), true);
  checkOpeningEvents(opened.execution, sponsor, source, 0n);
  await all(rpc => checkAccount(rpc, sponsor, true));
  await all(rpc => checkPlan(rpc, sponsor.id, null));
  if (scenario === 'application') {
    const { info } = await deployMarkerProbe(host, 'PaymasterClaimProbe');
    await Promise.all(nodes.map(node => node.inclusion(info.deployment.txid)));
    const deployments = await all(async rpc => {
      const target = await rpc('getcontractstate', [info.relay]);
      assert.ok(target.id > 0);
      assert.equal(target.updatecounter, 0);
      const method = target.manifest.abi.methods.find(m => m.name === 'claim');
      assert.deepEqual(method.parameters.map(p => p.type), ['Hash160', 'ByteArray']);
      assert.equal(method.returntype, 'Boolean');
      return { id: target.id, revision: target.updatecounter };
    });
    for (const deployed of deployments) assert.deepEqual(deployed, deployments[0]);
    const users = [source, freshSource(t), freshSource(t)];
    for (const user of users.slice(1)) {
      const funded = await host.fund(sdk.toNeoAddress(user.address), 1);
      await Promise.all(nodes.map(node => node.inclusion(funded.txid)));
    }
    const action = { target: sdk.fromDisplayHash160(info.relay), ...deployments[0],
      perUser: 2, method: 'claim', data: Buffer.of(7, 0) };
    const claims = [0, 0, 0];
    const plans = [];
    host.application = { compiler: info.compiler, nefSha256: info.nefSha256, deployment: info.deployment,
      target: info.relay, ...deployments[0], method: action.method, perUser: action.perUser,
      users: users.map(u => sdk.toDisplayHash160(u.address)), plans };

    const verify = () => all(async rpc => {
      await checkPlan(rpc, sponsor.id, plan);
      assert.equal(await balance(rpc, sponsor.proxy), payerGas);
      await Promise.all(users.map(async (user, index) => {
        assert.equal(await balance(rpc, user.address), unit);
        const result = await stack(rpc, info.relay, 'claims', [hash(user.address)]);
        assert.equal(decode(result), BigInt(claims[index]));
        assert.equal(await read(rpc, 'hasUsedFeePlan', hash(sponsor.id), bytes(plan.id), hash(user.address)),
          claims[index] > 0);
      }));
    });
    async function claim(stage, index, accepted, data = action.data) {
      const request = signedAction(networkMagic, sponsor.id, users[index], { ...action, data }, plan.id, ++nonce, expiry);
      if (accepted) {
        const execution = await settle(t, host, request);
        assert.deepEqual(execution.stack, []);
        assert.deepEqual(execution.notifications, []);
        claims[index]++;
        payerGas -= fee;
        plan.budget -= fee;
        plan.count--;
      } else {
        await all(rpc => reject(rpc, request));
      }
      await verify();
      observations.push({ stage, txid: request.txid, outcome: accepted ? 'HALT' : 'Invalid',
        signer: index, data: sdk.toHex(data), payerGas, planId: sdk.toHex(plan.id),
        budget: plan.budget, count: plan.count, claims: [...claims] });
      t.diagnostic(stage + ' claims=' + claims.join('/') + ' remaining=' + plan.budget + '/' + plan.count);
    }
    await install(3, 3n * fee, 3, { action });
    plans.push({ id: sdk.toHex(plan.id), terms: sdk.toHex(plan.data) });
    await verify();
    await claim('false-return', 0, false);
    action.data = Buffer.of(7, 1);
    await install(3, 3n * fee, 3, { action, beneficiaries: users.slice(0, 2).map(user => user.address) });
    plans.push({ id: sdk.toHex(plan.id), terms: sdk.toHex(plan.data) });
    const before = payerGas;
    await verify();
    await claim('unlisted-signer', 2, false);
    await claim('wrong-campaign', 0, false, Buffer.of(7, 2));
    await claim('first-use', 0, true);
    await claim('second-use', 0, true);
    await claim('limit-reached', 0, false);
    assert.deepEqual([plan.budget, plan.count], [fee, 1]);
    await claim('other-signer', 1, true);
    assert.deepEqual([claims, payerGas, plan.budget, plan.count], [[2, 1, 0], before - 3n * fee, 0n, 0]);
    return observations;
  }
  const [a, b, c, d] = Array.from({ length: 4 }, () => freshAccount(t));
  if (targeted) {
    // Fund both sources so only the selected address, not a balance shortfall, distinguishes them.
    const other = freshSource(t);
    const extra = await host.fund(sdk.toNeoAddress(other.address), 1);
    await Promise.all(nodes.map(node => node.inclusion(extra.txid)));
    const checkOther = () => all(async rpc => assert.equal(await balance(rpc, other.address), unit));
    await checkOther();
    const [first, last] = [a, b].sort((left, right) => Buffer.compare(left.proxy, right.proxy));
    await install(2, 2n * fee, 2, { source: source.address, beneficiaries: [last.proxy, first.proxy] });
    assert.equal(plan.data[0], 0xc2);
    assert.equal(plan.data.length, 173);
    // Keep only the public inputs needed to reconstruct the unsigned transactions.
    host.targeted = {
      sponsorId: sdk.toDisplayHash160(sponsor.id), id: sdk.toHex(plan.id), terms: sdk.toHex(plan.data),
      source: sdk.toDisplayHash160(source.address), otherSource: sdk.toDisplayHash160(other.address),
      beneficiaries: [first, last].map(user => sdk.toDisplayHash160(user.proxy)),
      unlisted: sdk.toDisplayHash160(c.proxy),
    };
    await attempt('unlisted-beneficiary', c, unit, false);
    await attempt('wrong-source', first, unit, false, plan.id, other);
    await checkOther();
    await attempt('missing-transfer', first, 0n, false);
    const before = payerGas;
    await attempt('first-beneficiary', first, unit, true);
    assert.deepEqual([payerGas, sourceGas, plan.budget, plan.count], [before - fee, unit, fee, 1]);
    await attempt('last-beneficiary', last, unit, true);
    assert.deepEqual([payerGas, sourceGas, plan.budget, plan.count], [before - 2n * fee, 0n, 0n, 0]);
    await checkOther();
    await all(async rpc => {
      await checkAccount(rpc, c, false);
      assert.equal(await read(rpc, 'hasUsedFeePlan', hash(sponsor.id), bytes(plan.id), hash(c.id)), false);
      for (const user of [first, last]) {
        assert.equal(await balance(rpc, user.proxy), unit);
        assert.equal(await read(rpc, 'hasUsedFeePlan', hash(sponsor.id), bytes(plan.id), hash(user.id)), true);
      }
    });
    return observations;
  }
  await install(1, 3n * fee, 2);
  await attempt('opening', a, 0n, true);
  assert.equal(sourceGas, unit);
  const failed = await attempt('insufficient-source', b, 2n * unit, false);
  const retry = await attempt('retry', b, unit, true);
  assert.notEqual(retry, failed);
  assert.equal(sourceGas, 0n);
  assert.deepEqual([plan.budget, plan.count], [fee, 0]);
  await attempt('no-slots', c, 0n, false);

  const replaced = plan.id;
  await install(0, fee, 2);
  await all(async rpc => assert.equal(
    await read(rpc, 'hasUsedFeePlan', hash(sponsor.id), bytes(replaced), hash(a.id)), false));
  await attempt('opening-only-plan', c, 0n, true);
  assert.deepEqual([plan.budget, plan.count], [0n, 1]);
  await attempt('no-budget', d, 0n, false);

  await install(0, fee, 1);
  const revoked = plan.id;
  await manage('revokeFeePlan', sdk.contractCallScript(sdk.CORE_HASH, 'revokeFeePlan', [sponsor.id, revoked]));
  plan = null;
  await attempt('revoked', d, 0n, false, revoked);

  const refill = await host.fund(sdk.toNeoAddress(source.address), 2);
  await Promise.all(nodes.map(node => node.inclusion(refill.txid)));
  sourceGas += BigInt(refill.datoshi);
  await install(1, 2n * fee, 2);
  const pair = [unit, 2n * unit].map(amount => {
    const user = freshAccount(t);
    return { user, amount, ...sponsored(networkMagic, sponsor.id, user, source, amount, plan.id, ++nonce, expiry) };
  });
  // Begin just after consensus to give both requests one full relay interval.
  const nextBlock = async height => {
    const deadline = Date.now() + 30000;
    for (;;) {
      const tip = await host.rpc('getblockcount', []);
      if (tip > height) return tip;
      assert.ok(Date.now() < deadline, 'waiting for contention block at ' + height);
      await delay(25);
    }
  };
  const height = await nextBlock(await host.rpc('getblockcount', []));
  await Promise.all(pair.map(async ({ wire, txid }) =>
    assert.equal((await host.rpc('sendrawtransaction', [wire])).hash, txid)));
  const pool = await host.rpc('getrawmempool', []);
  assert.ok(pair.every(tx => pool.includes(tx.txid)), 'both valid migrations must reach the pool together');
  assert.equal(await host.rpc('getblockcount', []), height);
  await nextBlock(height);
  const block = await host.rpc('getblock', [height, true]);
  assert.equal(block.tx.length, 1);
  const winner = pair.find(tx => tx.txid === block.tx[0].hash);
  assert.ok(winner);
  const other = pair.find(tx => tx !== winner);
  const execution = await settle(t, host, winner, false);
  checkOpeningEvents(execution, winner.user, source, winner.amount);
  payerGas -= fee;
  sourceGas -= winner.amount;
  plan.budget -= fee;
  plan.count--;
  await nextBlock(height + 1);
  await all(async rpc => {
    await checkPlan(rpc, sponsor.id, plan);
    assert.equal(await balance(rpc, sponsor.proxy), payerGas);
    assert.equal(await balance(rpc, source.address), sourceGas);
    for (const { user, amount } of pair) {
      const success = user === winner.user;
      await checkAccount(rpc, user, success);
      assert.equal(await balance(rpc, user.proxy), success ? amount : 0n);
      assert.equal(await read(rpc, 'hasUsedFeePlan', hash(sponsor.id), bytes(plan.id), hash(user.id)), success);
    }
    await reject(rpc, other);
  });
  const rebuilt = nodes.find(n => n.log.includes('FeeRebuild ' + height + ' ' + winner.txid + ' ' + other.txid));
  assert.ok(rebuilt, 'need a primary rebuild of this exact pair');
  host.rebuild = { node: rebuilt.node, height, winner: winner.txid, discarded: other.txid, amount: winner.amount };
  record('competition', winner.txid, 'HALT');
  record('competition', other.txid, 'Discarded');
  t.diagnostic('FeeRebuild ' + height + ' node=' + rebuilt.node + ' amount=' + winner.amount + ' fee=' + fee);
  return observations;
}
