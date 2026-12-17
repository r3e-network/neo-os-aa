const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
const { mkdir, writeFile } = require('node:fs/promises');
const { createRequire } = require('node:module');
const { join } = require('node:path');
const test = require('node:test');
const sdk = require('../../sdk/js/src');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { tx, sc, wallet, CONST } = sdkRequire('@cityofzion/neon-js');
const { p256 } = sdkRequire('@noble/curves/nist.js');
const { ml_dsa65 } = sdkRequire('@noble/post-quantum/ml-dsa.js');
const { startExpress } = require('./neo-express-host.cjs');
const { balance, submitMlDsa, unit } = require('./neo-express-workload.cjs');
const { checkAgreement, checkHeader } = require('./validator-agreement.cjs');

const gas = '0x' + CONST.NATIVE_CONTRACT_HASH.GasToken;
const sha = bytes => createHash('sha256').update(bytes).digest();
const encode = transaction => Buffer.from(transaction.serialize(true), 'hex');
const signer = (wire, scopes = tx.WitnessScope.CalledByEntry) =>
  ({ account: sdk.toDisplayHash160(wire).slice(2), scopes });
const fees = { systemFee: String(5n * unit), networkFee: String(unit) };
const fee = BigInt(fees.systemFee) + BigInt(fees.networkFee);

// Hash an unsigned management request, leaving the sponsor without a committed plan.
function migrationPlan(network, payer, height, expiry) {
  const terms = Buffer.alloc(113);
  terms[0] = 1;
  terms.writeUInt32LE(height, 1);
  terms.writeUInt32LE(expiry, 5);
  terms.writeBigUInt64LE(fee, 9);
  terms.writeBigUInt64LE(4n * fee, 17);
  terms.writeUInt32LE(4, 25);
  terms.set(sdk.fromDisplayHash160(gas), 29);
  terms.writeBigUInt64LE(unit, 49);
  terms.writeBigUInt64LE(2n * unit, 81);
  const script = sdk.contractCallScript(sdk.CORE_HASH, 'setFeePlan', [payer.id, new Uint8Array(), terms]);
  const admin = new tx.Transaction({ version: 0, nonce: 0, validUntilBlock: expiry, ...fees,
    signers: [signer(payer.proxy)], script: sdk.toHex(script) });
  const input = Buffer.alloc(106);
  input.write('NeoSA/FeePlan\x01', 0, 'ascii');
  input.writeUInt32LE(network, 14);
  input.set(sdk.fromDisplayHash160(sdk.CORE_HASH), 18);
  input.set(payer.id, 38);
  input.writeBigUInt64BE(1n, 58); // freshly opened sponsor, rosterGen remains zero
  input.set(sdk.fromDisplayHash256('0x' + admin.hash()), 74);
  return sha(input);
}

function opening(network, payer, user, source, amount, planId, expiry, nonce) {
  const signers = [signer(payer.proxy, tx.WitnessScope.None), signer(user.proxy)];
  const tail = [sdk.pushBytes(planId), Buffer.of(sc.OpCode.DROP)];
  if (amount) {
    signers.push(signer(source.address));
    tail.push(sdk.contractCallScript(gas, 'transfer', [source.address, user.proxy, amount, null],
      15, Uint8Array.of(sc.OpCode.ASSERT)));
  }
  const script = sdk.bootstrapPrefixScript(user.id, Buffer.concat(tail));
  assert.equal(script.length, amount ? 196 : 105);
  const transaction = new tx.Transaction({ version: 0, nonce, ...fees, signers,
    validUntilBlock: expiry, script: sdk.toHex(script) });
  const txid = '0x' + transaction.hash();
  const raw = sdk.fromDisplayHash256(txid);
  const sign = (key, epoch) => ml_dsa65.sign(sdk.txDigest(network, key.id, epoch, 0n, raw), key.secretKey);
  function add(key, proof) {
    transaction.addWitness({ verificationScript: sdk.toHex(sdk.proxyScript(key.id)),
      invocationScript: sdk.toHex(sdk.smartAccountInvocation(proof)) });
  }
  add(payer, Uint8Array.of(0x05));
  add(user, sdk.buildBootstrapProof(4, user.publicKey, sign(user, 0n)));
  if (amount) {
    const message = Buffer.from(transaction.getMessageForSigning(network), 'hex');
    const signature = p256.sign(message, source.secretKey, { prehash: true });
    transaction.addWitness(tx.Witness.fromSignature(sdk.toHex(signature), sdk.toHex(source.publicKey)));
  }
  const draft = encode(transaction);
  const offset = Buffer.from(transaction.serialize(false), 'hex').length + 1;
  const feeWitness = Buffer.concat([Buffer.from('030c01053c', 'hex'), sdk.proxyScript(payer.id)]);
  assert.equal(feeWitness.length, 65);
  assert.deepEqual(draft.subarray(offset, offset + 65), feeWitness);
  // Replace only the first invocation. All other signatures must survive unchanged.
  add(payer, sdk.buildSingleProof(sign(payer, 1n), 4));
  const signed = encode(transaction);
  assert.equal('0x' + transaction.hash(), txid);
  assert.deepEqual(signed.subarray(0, offset), draft.subarray(0, offset));
  const unchanged = draft.subarray(offset + 4);
  assert.deepEqual(signed.subarray(-unchanged.length), unchanged);
  return { txid, draft, signed };
}

async function checkState({ rpc, chain }, user, payer, source, open, balances) {
  const [account, key, payerGas, sourceGas, userGas] = await Promise.all([
    chain.getAccount(user.id), chain.getKey(user.hash),
    balance(rpc, payer.proxy), balance(rpc, source.address), balance(rpc, user.proxy),
  ]);
  assert.deepEqual([payerGas, sourceGas, userGas], balances);
  assert.equal(account.exists, open);
  if (open) {
    assert.equal(account.epoch, 1n);
    assert.equal(account.custodySchemeId, 4);
    assert.deepEqual(account.custodyKeyHash, user.hash);
    assert.deepEqual(key.publicKey, user.publicKey);
    assert.deepEqual(await chain.getAccountAddress(user.id), user.proxy);
  } else {
    assert.equal(key, null);
  }
}

async function rejectDraft(nodes, { txid, draft }) {
  const codes = await Promise.all(nodes.map(async ({ rpc }) => {
    const error = await rpc('sendrawtransaction', [draft.toString('base64')]).catch(e => e);
    assert.equal(error.code, -500);
    assert.match(error.message, /\bInvalid\b/);
    return error.code;
  }));
  await Promise.all(nodes.map(async ({ rpc }) => {
    assert.ok(!(await rpc('getrawmempool', [])).includes(txid));
    await assert.rejects(rpc('getrawtransaction', [txid, true]), { code: -103 });
    await assert.rejects(rpc('getapplicationlog', [txid, 'Application']), { code: -100 });
  }));
  return codes;
}

// Exercise real GAS calls against disposable VM snapshots. This is a token
// preflight, not a transaction or an emulation of a fee-plan service.
async function checkCompetition({ rpc }, source, first, second) {
  const signers = [{ account: sdk.toDisplayHash160(source.address), scopes: 'CalledByEntry' }];
  const call = (target, amount) => sdk.contractCallScript(gas, 'transfer', [source.address, target, amount, null]);
  const a = call(first.proxy, unit), b = call(second.proxy, 2n * unit);
  const guard = Buffer.of(sc.OpCode.ASSERT);
  const invoke = (...parts) => rpc('invokescript', [Buffer.concat(parts).toString('base64'), signers]);
  const result = response => {
    assert.equal(response.state, 'HALT', response.exception);
    assert.equal(response.stack.length, 1);
    assert.equal(response.stack[0].type, 'Boolean');
    return response.stack[0].value;
  };
  const independent = [], last = [], asserted = [];
  for (const [left, right] of [[a, b], [b, a]]) {
    independent.push(result(await invoke(left)));
    last.push(result(await invoke(left, guard, right)));
    const failed = await invoke(left, guard, right, guard);
    assert.equal(failed.state, 'FAULT');
    assert.match(failed.exception, /ASSERT/i);
    asserted.push(failed.state);
  }
  assert.deepEqual(independent, [true, true]);
  assert.deepEqual(last, [false, false]);
  const after = await Promise.all([source.address, first.proxy, second.proxy].map(id => balance(rpc, id)));
  assert.deepEqual(after, [2n * unit, 0n, 0n]);
  return { independent, second: last, asserted };
}

function verifyEvents(execution, user, source, amount) {
  const events = execution.notifications;
  const account = events.filter(e => e.contract === sdk.CORE_HASH);
  assert.deepEqual(account.map(e => e.eventname), ['KeyRegistered', 'AccountCreated']);
  const [id, proxy, scheme, hash] = account[1].state.value;
  const check = (field, bytes) => assert.deepEqual(Buffer.from(field.value, 'base64'), Buffer.from(bytes));
  check(id, user.id);
  check(proxy, user.proxy);
  assert.equal(scheme.value, '4');
  check(hash, user.hash);
  const transfers = events.filter(e => e.contract === gas && e.eventname === 'Transfer');
  assert.equal(transfers.length, amount ? 1 : 0);
  if (amount) {
    const [from, to, value] = transfers[0].state.value;
    check(from, source.address);
    check(to, user.proxy);
    assert.equal(BigInt(value.value), amount);
  }
}

async function commitControl(host, nodes, request, expectedState) {
  const { txid, signed } = request;
  const wire = signed.toString('base64');
  const quote = await host.rpc('calculatenetworkfee', [wire]);
  assert.ok(BigInt(quote.networkfee) > 0n && BigInt(quote.networkfee) <= BigInt(fees.networkFee));
  assert.equal((await host.rpc('sendrawtransaction', [wire])).hash, txid);
  const rows = await Promise.all(nodes.map(async ({ node, pid, validators, inclusion, rpc }) => {
    const { block, execution } = await inclusion(txid, expectedState);
    assert.equal(block.tx.length, 1);
    assert.equal(block.tx[0].netfee, fees.networkFee);
    assert.equal(block.tx[0].sysfee, fees.systemFee);
    assert.equal(await rpc('getblockhash', [block.index]), block.hash);
    assert.equal(await rpc('getrawtransaction', [txid, false]), wire);
    const raw = await rpc('getblockheader', [block.hash, false]);
    const header = Buffer.from(raw, 'base64').subarray(0, 109).toString('base64');
    const receipt = { networkMagic: host.networkMagic, height: block.index, blockHash: block.hash,
      txid, vmState: execution.vmstate, executionDigest: sha(JSON.stringify(execution)).toString('hex') };
    checkHeader(header, receipt);
    return { node, pid, validators, receipt, header, execution, witness: block.witnesses[0] };
  }));
  const observers = checkAgreement(rows, host.validators, expectedState);
  const { receipt, header, execution } = rows[0];
  return { execution, observation: { receipt, header, observers, witnesses: rows.map(r => r.witness),
    signedDigest: sha(signed).toString('hex'), rejectedDigest: sha(request.draft).toString('hex') } };
}

test('four Neo Express validators distinguish a missing plan, charged FAULT and retry',
  { timeout: 600_000 }, async t => {
    const host = await startExpress(4);
    t.after(() => host.close());
    const trust = { networkMagic: host.networkMagic, genesisHash: host.genesisHash, activationHeight: 0 };
    const nodes = await Promise.all(host.nodes.map(async node => {
      const contract = await node.rpc('getcontractstate', [sdk.CORE_HASH]);
      const methods = contract.manifest.abi.methods.map(m => m.name);
      assert.ok(methods.includes('bootstrapAccount'));
      for (const name of ['setFeePlan', 'getFeePlan', 'revokeFeePlan', 'hasUsedFeePlan'])
        assert.ok(methods.includes(name), name);
      return { ...node, chain: await sdk.discoverAccount(node.rpc, trust, { batchSigningReads: true }) };
    }));
    function fresh() {
      const key = ml_dsa65.keygen();
      t.after(() => key.secretKey.fill(0));
      const hash = sdk.keyHash(4, key.publicKey);
      const id = sdk.accountIdFromKeyHash(hash);
      return { ...key, hash, id, proxy: sdk.proxyAddress(id) };
    }
    const payer = fresh(), plain = fresh(), first = fresh(), second = fresh();
    const key = p256.keygen();
    t.after(() => key.secretKey.fill(0));
    const source = { ...key, address: sdk.fromDisplayHash160('0x' + wallet.getScriptHashFromPublicKey(sdk.toHex(key.publicKey))) };
    const funding = await host.fund(sdk.toNeoAddress(payer.proxy), 30);
    const tokenFunding = await host.fund(sdk.toNeoAddress(source.address), 2);
    await Promise.all(nodes.map(node => node.inclusion(tokenFunding.txid)));
    const opened = await submitMlDsa(host, nodes[0].chain, payer, null, 3n * unit, 1);
    await Promise.all(nodes.map(node => node.inclusion(opened.txid)));
    for (const { rpc } of nodes) {
      const query = await rpc('invokefunction', [sdk.CORE_HASH, 'getFeePlan',
        [{ type: 'Hash160', value: sdk.toDisplayHash160(payer.id) }]]);
      assert.equal(query.state, 'HALT', query.exception);
      assert.deepEqual(query.stack[0].value, []);
    }
    let payerGas = BigInt(funding.datoshi) - 3n * unit - opened.networkFee;
    const initialPayerDatoshi = String(payerGas);
    let sourceGas = 2n * unit;
    const trials = await Promise.all(nodes.map(node => checkCompetition(node, source, first, second)));
    for (const trial of trials) assert.deepEqual(trial, trials[0]);
    const expiry = opened.block.index + 300;
    const planId = migrationPlan(host.networkMagic, payer, opened.block.index + 1, expiry);
    const observations = [];
    for (const [stage, user, amount, expectedState] of [
      ['opening', plain, 0n, 'HALT'], ['migration', first, unit, 'HALT'],
      ['insufficient-source', second, 2n * unit, 'FAULT'], ['retry', second, unit, 'HALT'],
    ]) {
      const request = opening(host.networkMagic, payer, user, source, amount, planId, expiry, observations.length + 2);
      const read = (open, credit) => Promise.all(nodes.map(node => checkState(node, user, payer, source,
        open, [payerGas, sourceGas, credit])));
      await read(false, 0n);
      const rejectionCodes = await rejectDraft(nodes, request);
      await read(false, 0n);
      const { execution, observation } = await commitControl(host, nodes, request, expectedState);
      payerGas -= fee;
      if (expectedState === 'HALT') {
        verifyEvents(execution, user, source, amount);
        sourceGas -= amount;
      } else {
        assert.match(execution.exception, /ASSERT/i);
        assert.ok(sourceGas < amount);
      }
      const success = expectedState === 'HALT';
      const credit = success ? amount : 0n;
      await read(success, credit);
      const balances = [payerGas, sourceGas, credit].map(String);
      observations.push({ stage, ...observation, balances, rejectionCodes, accountId: sdk.toDisplayHash160(user.id) });
      t.diagnostic([stage, observation.receipt.height, expectedState, ...balances].join(' '));
    }
    const report = { ...host.identity, ...trust, validators: host.validators, fees, initialPayerDatoshi,
      preflight: trials[0], observations };
    const dir = join(__dirname, 'out');
    await mkdir(dir, { recursive: true });
    await writeFile(join(dir, 'neo-express-sponsorship.json'), JSON.stringify(report, null, 2) + '\n');
  });
