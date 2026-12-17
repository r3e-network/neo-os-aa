/**
 * Run node --test tests/localchain/paymaster-receipts.test.cjs without starting validators.
 * Replay the archived four-validator experiments against the funded balances,
 * plan terms and operation order in neo-express-paymaster.active.cjs. Check
 * each one-transaction block and its signed quorum independently of the ledger
 * arithmetic. Only accepted requests may appear in receipts. For targeted
 * migration expect two 1 GAS transfers after three refusals. For application
 * claims decode both plan payloads and reconcile the two-use signer limit
 * with the remaining budget and the three probe counters at every attempt.
 *
 * Headers commit to transaction IDs. The stage labels, balances, log digests
 * and rebuild record are observations from the live test. This check does
 * not re-execute contracts or authenticate those fields as consensus data.
 * For targeted migrations, decode the 173-byte C2 terms and reconstruct the
 * unsigned plan and request transaction IDs from the public script hashes,
 * account identities and amounts. Refused requests have no signed block.
 * The claim probe deployment was funded separately
 * and is not one of the sponsor's signed blocks in the application archive.
 */
const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
const { createRequire } = require('node:module');
const test = require('node:test');
const sdk = require('../../sdk/js/src');
const { tx, sc, CONST } = createRequire(require.resolve('../../sdk/js/package.json'))('@cityofzion/neon-js');
const { checkAgreement, checkHeader } = require('./validator-agreement.cjs');
const archive = require('../../docs/engineering/NEO-EXPRESS-PAYMASTER.json');
const unit = 100_000_000n;
const observers = [0, 1, 2, 3];

function verifyHeaders(report, expectedBlocks = 10) {
  const { validators, networkMagic, receipts } = report;
  assert.equal(report.consensusNodes, 4);
  assert.equal(receipts.length, expectedBlocks);
  assert.match(report.genesisHash, /^0x[0-9a-f]{64}$/);
  for (const digest of [report.neoAssemblySha256, report.hostAssemblySha256, report.dbftAssemblySha256])
    assert.match(digest, /^[0-9a-f]{64}$/);
  const pids = receipts[0].observers.map(o => o.pid);
  assert.ok(pids.every(pid => Number.isSafeInteger(pid) && pid > 0));
  for (const [i, receipt] of receipts.entries()) {
    const previous = receipts[i - 1];
    assert.equal(receipt.networkMagic, networkMagic);
    assert.ok(receipt.height > (previous?.height ?? 0));
    assert.match(receipt.executionDigest, /^[0-9a-f]{64}$/);
    checkHeader(receipt.header, receipt);
    const header = Buffer.from(receipt.header, 'base64');
    assert.equal(header.readUInt32LE(0), 0);
    // Only consecutive observed heights can be linked without additional headers.
    if (previous && receipt.height === previous.height + 1)
      assert.equal('0x' + header.subarray(4, 36).reverse().toString('hex'), previous.blockHash);

    assert.deepEqual(receipt.observers.map(o => o.node), observers);
    assert.deepEqual(receipt.observers.map(o => o.pid), pids);
    const rows = receipt.observers.map(({ node, pid, witness }) => ({ node, pid, witness, validators, receipt }));
    const actual = checkAgreement(rows, validators);
    assert.deepEqual(actual, receipt.observers.map(({ node, pid, signers }) => ({ node, pid, signers })));
  }
}

function wireHash(value) {
  assert.match(value, /^0x[0-9a-f]{40}$/);
  return Buffer.from(value.slice(2), 'hex').reverse();
}

function readTerms(terms, receipts, mode, length, slots) {
  assert.match(terms, /^[0-9a-f]+$/);
  const bytes = Buffer.from(terms, 'hex');
  assert.equal(bytes.toString('hex'), terms);
  assert.equal(bytes.length, length);
  assert.equal(bytes[0], mode);
  const start = bytes.readUInt32LE(1), end = bytes.readUInt32LE(5);
  assert.ok(start <= receipts[0].height && end - start === 300 && end >= receipts.at(-1).height);
  assert.equal(bytes.readBigUInt64LE(9), 6n * unit);
  assert.equal(bytes.readBigUInt64LE(17), BigInt(slots) * 6n * unit);
  assert.equal(bytes.readUInt32LE(25), slots);
  return bytes;
}

function reconcileTargeted({ targeted, receipts, networkMagic }, install, observe) {
  assert.ok(targeted, 'missing targeted terms');
  const { id, terms, sponsorId, source, otherSource, beneficiaries, unlisted } = targeted;
  const bytes = readTerms(terms, receipts, 0xc2, 173, 2);
  const gas = '0x' + CONST.NATIVE_CONTRACT_HASH.GasToken;
  assert.deepEqual(bytes.subarray(29, 49), wireHash(gas));
  // Both amount bounds are unsigned 32-byte little-endian integers.
  const bounds = Buffer.alloc(64);
  bounds.writeBigUInt64LE(unit);
  bounds.writeBigUInt64LE(2n * unit, 32);
  assert.deepEqual(bytes.subarray(49, 113), bounds);
  assert.deepEqual(bytes.subarray(113, 133), wireHash(source));
  assert.notEqual(otherSource, source);
  assert.equal(beneficiaries.length, 2);
  const [first, last] = beneficiaries;
  assert.ok(!beneficiaries.includes(unlisted));
  assert.ok(Buffer.compare(wireHash(first), wireHash(last)) < 0);
  assert.deepEqual(bytes.subarray(133), Buffer.concat(beneficiaries.map(wireHash)));

  const sponsor = wireHash(sponsorId);
  const payer = sdk.toDisplayHash160(sdk.proxyAddress(sponsor));
  const validUntilBlock = bytes.readUInt32LE(5);
  let nonce = 0;
  function verifyId({ txid, systemFee, networkFee }, accounts, script) {
    const signers = accounts.map((address, i) => ({
      account: address.slice(2), scopes: i === 0 && accounts.length > 1 ? 0 : 1,
    }));
    const transaction = new tx.Transaction({ version: 0, nonce: ++nonce, validUntilBlock,
      systemFee, networkFee, signers, script: sdk.toHex(script) });
    assert.equal('0x' + transaction.hash(), txid);
  }
  verifyId(receipts[0], [payer], sdk.bootstrapPrefixScript(sponsor));
  verifyId(receipts[1], [payer], sdk.contractCallScript(sdk.CORE_HASH, 'setFeePlan', [sponsor, Buffer.alloc(0), bytes]));
  const network = Buffer.alloc(4);
  network.writeUInt32LE(networkMagic);
  const authority = Buffer.alloc(16);
  authority.writeBigUInt64BE(1n); // Epoch 1, roster generation 0.
  const plan = createHash('sha256').update('NeoSA/FeePlan\x01').update(network).update(wireHash(sdk.CORE_HASH))
    .update(sponsor).update(authority).update(sdk.fromDisplayHash256(receipts[1].txid)).digest();
  assert.equal(plan.toString('hex'), id);
  assert.equal(install(12n, 2), id);

  function migration(stage, beneficiary, from) {
    const amount = from ? unit : 0n;
    const accepted = beneficiaries.includes(beneficiary) && from === source;
    const row = observe(stage, accepted ? 'HALT' : 'Invalid', amount);
    assert.deepEqual([row.beneficiary, row.source, row.amount], [beneficiary, from, String(amount)], stage);
    const account = wireHash(row.accountId);
    assert.equal(sdk.toDisplayHash160(sdk.proxyAddress(account)), beneficiary);
    const accounts = [payer, beneficiary];
    const body = [sdk.pushBytes(plan), Buffer.of(sc.OpCode.DROP)];
    if (from) {
      accounts.push(from);
      body.push(sdk.contractCallScript(gas, 'transfer', [wireHash(from), wireHash(beneficiary), amount, null],
        15, Buffer.of(sc.OpCode.ASSERT)));
    }
    verifyId({ txid: row.txid, systemFee: String(5n * unit), networkFee: String(unit) },
      accounts, sdk.bootstrapPrefixScript(account, Buffer.concat(body)));
  }
  migration('unlisted-beneficiary', unlisted, source);
  migration('wrong-source', first, otherSource);
  migration('missing-transfer', first, null);
  migration('first-beneficiary', first, source);
  migration('last-beneficiary', last, source);
}

function reconcileClaims({ application, receipts }, install, observe) {
  const { deployment, users, plans, target, id, revision, perUser, method } = application;
  assert.equal(deployment.vmState, 'HALT');
  assert.ok(receipts[0].height < deployment.height && deployment.height < receipts[1].height);
  assert.ok(!receipts.some(r => r.txid === deployment.txid));
  assert.deepEqual([id > 0, revision, method, perUser], [true, 0, 'claim', 2]);
  assert.equal(plans.length, 2);
  assert.equal(users.length, 3);
  assert.equal(new Set(users).size, 3);
  const signers = users.map(wireHash);
  const listed = Buffer.concat(signers.slice(0, 2).sort(Buffer.compare));
  const claims = users.map(() => 0);

  function activate(index) {
    const { id: planId, terms } = plans[index];
    const bytes = readTerms(terms, receipts, index ? 0x83 : 3, index ? 108 : 68, 3);
    assert.deepEqual(bytes.subarray(29, 49), wireHash(target));
    assert.equal(bytes.readUInt32LE(49), id);
    assert.equal(bytes.readUInt16LE(53), revision);
    assert.equal(bytes.readUInt32LE(55), perUser);
    assert.deepEqual(bytes.subarray(59, 68), Buffer.of(5, ...Buffer.from(method), 2, 7, index));
    assert.deepEqual(bytes.subarray(68), index ? listed : Buffer.alloc(0));
    assert.equal(install(18n, 3), planId);
  }

  function claim(stage, signer, data) {
    // Only campaign 0701 both matches the restricted plan and returns true.
    const accepted = data === '0701' && signer < 2 && claims[signer] < perUser;
    const row = observe(stage, accepted ? 'HALT' : 'Invalid');
    assert.deepEqual([row.signer, row.data], [signer, data], stage);
    if (accepted) claims[signer]++;
    assert.deepEqual(row.claims, claims, stage);
  }
  activate(0);
  claim('false-return', 0, '0700');
  activate(1);
  claim('unlisted-signer', 2, '0701');
  claim('wrong-campaign', 0, '0702');
  claim('first-use', 0, '0701');
  claim('second-use', 0, '0701');
  claim('limit-reached', 0, '0701');
  claim('other-signer', 1, '0701');
  assert.deepEqual(claims, [2, 1, 0]);
}

function reconcile(report, scenario = 'original') {
  const { receipts, observations, rebuild } = report;
  const included = new Set(receipts.map(r => r.txid));
  assert.equal(included.size, receipts.length);
  assert.equal(new Set(observations.map(row => row.txid)).size, observations.length);
  let payer = 60n * unit;
  let source = scenario === 'targeted' ? 2n * unit : unit;
  let block = 0, step = 0;
  let plan = null;
  const ids = new Set();

  function charge(systemGas) {
    const receipt = receipts[block++];
    assert.ok(receipt, 'missing receipt');
    assert.equal(receipt.vmState, 'HALT');
    assert.equal(receipt.systemFee, String(systemGas * unit));
    assert.match(receipt.networkFee, /^[1-9][0-9]*$/);
    const fee = BigInt(receipt.systemFee) + BigInt(receipt.networkFee);
    payer -= fee;
    assert.ok(payer >= 0n);
    return receipt;
  }

  function install(gas, count) {
    charge(2n);
    const id = observations[step].planId;
    assert.match(id, /^[0-9a-f]{64}$/);
    assert.ok(!ids.has(id), 'replacement must use a fresh plan ID');
    ids.add(id);
    plan = { id, budget: gas * unit, count };
    return id;
  }

  function observe(stage, outcome, amount = 0n) {
    const row = observations[step++];
    assert.ok(row, 'missing observation ' + stage);
    assert.equal(row.stage, stage);
    assert.equal(row.outcome, outcome);
    assert.match(row.txid, /^0x[0-9a-f]{64}$/);
    assert.equal(included.has(row.txid), outcome === 'HALT', stage);
    if (outcome === 'HALT') {
      const receipt = charge(5n);
      assert.equal(receipt.txid, row.txid);
      assert.equal(receipt.networkFee, String(unit));
      plan.budget -= 6n * unit;
      plan.count--;
      source -= amount;
      assert.ok(plan.budget >= 0n && plan.count >= 0 && source >= 0n);
    }
    assert.equal(row.payerGas, String(payer), stage);
    assert.equal(row.sourceGas, scenario === 'application' ? undefined : String(source), stage);
    assert.deepEqual([row.planId, row.budget, row.count],
      plan ? [plan.id, String(plan.budget), plan.count] : [null, null, null], stage);
    return row;
  }

  charge(3n); // Sponsor registration.
  if (scenario === 'application') {
    reconcileClaims(report, install, observe);
  } else if (scenario === 'targeted') {
    reconcileTargeted(report, install, observe);
  } else {
    assert.ok(observers.includes(rebuild.node));
    assert.ok([String(unit), String(2n * unit)].includes(rebuild.amount));
    install(18n, 2);
    observe('opening', 'HALT');
    observe('insufficient-source', 'Invalid');
    observe('retry', 'HALT', unit);
    observe('no-slots', 'Invalid');
    install(6n, 2);
    observe('opening-only-plan', 'HALT');
    observe('no-budget', 'Invalid');
    // An unused plan is installed and revoked before the next observation.
    charge(2n);
    charge(2n);
    plan = null;
    observe('revoked', 'Invalid');

    source += 2n * unit;
    install(12n, 2);
    assert.equal(observe('competition', 'HALT', BigInt(rebuild.amount)).txid, rebuild.winner);
    assert.equal(receipts[block - 1].height, rebuild.height);
    assert.equal(observe('competition', 'Discarded').txid, rebuild.discarded);
  }
  assert.equal(block, receipts.length);
  assert.equal(step, observations.length);
}

test('every Paymaster receipt has a signed canonical header and four matching observer records', () => {
  verifyHeaders(archive);
});

test('sponsor debits, plan limits and GAS migrations reconcile to the included transaction set', () => {
  reconcile(archive);
});

for (const folder of ['iara', 'iara/public']) {
  test(folder + ' reconciles four-validator plan settlement, targeting and application claims', () => {
    const node = require('../../docs/engineering/' + folder + '/NEO-EXPRESS-VALIDATORS.json');
    for (const [scenario, blocks] of [['original', 10], ['targeted', 4], ['application', 6]]) {
      const suffix = scenario === 'original' ? '' : '-' + scenario.toUpperCase();
      const report = require('../../docs/engineering/' + folder + '/NEO-EXPRESS-PAYMASTER' + suffix + '.json');
      assert.equal(report.neoAssemblySha256, node.neoAssemblySha256);
      verifyHeaders(report, blocks);
      reconcile(report, scenario);
    }
  });
}

test('header, network, observer and commit-subset changes fail offline replay', () => {
  for (const mutate of [
    r => { r.receipts[0].height++; },
    r => { r.receipts[0].txid = r.receipts[1].txid; },
    r => { r.networkMagic++; },
    r => { r.receipts[0].observers.pop(); },
    r => { r.receipts[0].observers[1].pid = r.receipts[0].observers[0].pid; },
    r => { r.receipts[0].observers[0].signers.reverse(); },
    r => { r.receipts[0].observers[0].witness.invocation = r.receipts[1].observers[0].witness.invocation; },
  ]) {
    const copy = structuredClone(archive);
    mutate(copy);
    assert.throws(() => verifyHeaders(copy), assert.AssertionError, String(mutate));
  }
});

test('changes to settlement, rejections and the two competing requests cannot balance', () => {
  for (const mutate of [
    r => { r.receipts.pop(); },
    r => { r.receipts[0].systemFee = '0'; },
    r => { r.receipts[2].networkFee = '1'; },
    r => { r.receipts[2].vmState = 'FAULT'; },
    r => { r.observations[1].txid = r.receipts[0].txid; },
    r => { r.observations[1].outcome = 'HALT'; },
    r => { r.observations[1].payerGas = r.observations[2].payerGas; },
    r => { r.observations[1].count = 0; },
    r => { r.observations[2].sourceGas = '100000000'; },
    r => { r.observations[3].budget = '0'; },
    r => { r.observations[4].planId = r.observations[0].planId; },
    r => { r.observations[6].count = 1; },
    r => { r.observations.at(-1).txid = r.rebuild.winner; },
    r => { r.observations.at(-1).budget = '0'; },
    r => { r.rebuild.height++; },
    r => { r.rebuild.node = 4; },
    r => { r.rebuild.winner = r.observations[0].txid; },
    r => { r.rebuild.discarded = r.observations[1].txid; },
    r => { r.rebuild.amount = r.rebuild.amount === '100000000' ? '200000000' : '100000000'; },
  ]) {
    const copy = structuredClone(archive);
    mutate(copy);
    assert.throws(() => reconcile(copy), assert.AssertionError, String(mutate));
  }
});

for (const [scenario, blocks] of [['targeted', 4], ['application', 6]]) {
  const load = () => require('../../docs/engineering/NEO-EXPRESS-PAYMASTER-' + scenario.toUpperCase() + '.json');
  test(scenario + ' sponsorship has four matching observers with signed block headers', () => {
    verifyHeaders(load(), blocks);
    for (const mutate of [
      r => { r.receipts.at(-1).observers[2].witness.invocation = r.receipts[0].observers[2].witness.invocation; },
      r => { r.receipts.at(-1).observers.pop(); },
      r => { r.receipts[0].txid = r.observations[0].txid; },
    ]) {
      const copy = structuredClone(load());
      mutate(copy);
      assert.throws(() => verifyHeaders(copy, blocks), assert.AssertionError, String(mutate));
    }
  });

  test(scenario + ' sponsorship preserves all balances and usage on refusal and charges once on success', () => {
    reconcile(load(), scenario);
    const cases = [
      r => { r.receipts.at(-1).networkFee = '1'; },
      r => { r.receipts.at(-1).vmState = 'FAULT'; },
      r => { r.receipts.push(r.receipts.at(-1)); },
      r => { r.observations[0].txid = r.receipts[0].txid; },
      r => { r.observations[0].payerGas = r.observations.at(-1).payerGas; },
      r => { r.observations[1].count--; },
      r => { r.observations.at(-1).budget = '1'; },
      r => { r.observations.at(-1).planId = '0'.repeat(64); },
      r => { r.observations.at(-2).outcome = 'Discarded'; },
    ];
    if (scenario === 'targeted') cases.push(
      r => { r.observations[1].sourceGas = String(unit); },
      r => { r.observations.at(-1).sourceGas = String(unit); },
      r => { r.observations[2].stage = 'wrong-source'; },
      r => { delete r.targeted; },
      ...[0, 9, 17, 25, 29, 49, 80, 81, 112, 113, 133, 153].map(offset => r => {
        const bytes = Buffer.from(r.targeted.terms, 'hex');
        bytes[offset] ^= 1;
        r.targeted.terms = bytes.toString('hex');
      }),
      r => { r.targeted.beneficiaries.reverse(); },
      r => { r.targeted.unlisted = r.targeted.beneficiaries[1]; },
      r => { r.targeted.otherSource = r.targeted.source; },
      r => { r.targeted.sponsorId = r.targeted.source; },
      r => { r.networkMagic++; },
      r => { r.targeted.id = '0'.repeat(64); },
      r => { r.observations[1].source = r.targeted.otherSource = r.targeted.unlisted; },
      r => { r.receipts[1].networkFee = '1'; },
      r => { r.observations[0].beneficiary = r.targeted.beneficiaries[0]; },
      r => { r.observations[1].source = r.targeted.source; },
      r => { r.observations[2].amount = String(unit); },
      r => { r.observations[3].accountId = r.observations[4].accountId; },
      r => { r.observations[4].amount = String(2n * unit); },
      r => { r.observations[1].txid = '0x' + '0'.repeat(64); },
    );
    else cases.push(
      r => { r.application.plans[0].terms = r.application.plans[1].terms; },
      ...[9, 17, 25, 55, 68].map(offset => r => {
        const plan = r.application.plans[1];
        const bytes = Buffer.from(plan.terms, 'hex');
        bytes[offset] ^= 1; // Fee cap, budget, slots, per-user limit and first listed hash.
        plan.terms = bytes.toString('hex');
      }),
      r => { r.application.users.reverse(); },
      r => { r.application.revision++; },
      r => { r.application.perUser++; },
      r => { r.observations[0].claims[0]++; },
      r => { r.observations[2].data = '0701'; },
      r => { r.observations[5].claims[0]++; },
      r => { r.observations[6].signer = 0; },
      r => { r.observations[6].claims = [3, 0, 0]; },
    );
    for (const mutate of cases) {
      const copy = structuredClone(load());
      mutate(copy);
      assert.throws(() => reconcile(copy, scenario), assert.AssertionError, String(mutate));
    }
  });
}
