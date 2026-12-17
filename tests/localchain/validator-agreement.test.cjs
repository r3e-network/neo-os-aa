const test = require('node:test');
const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
const { createRequire } = require('node:module');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { p256 } = sdkRequire('@noble/curves/nist.js');
const { checkAgreement, checkHeader } = require('./validator-agreement.cjs');
const { startExpress } = require('./neo-express-host.cjs');

// Deterministic local fixtures, unrelated to any Neo Express wallet.
const secrets = [1, 2, 3, 4].map(i => new Uint8Array(32).fill(i));
const validators = secrets.map(sk => Buffer.from(p256.getPublicKey(sk)).toString('hex'));
const magic = 1234;
const hash = '0x' + '01234567'.repeat(8);
const message = Buffer.alloc(36);
message.writeUInt32LE(magic);
Buffer.from(hash.slice(2), 'hex').reverse().copy(message, 4);
const signatures = secrets.map(sk => Buffer.from(p256.sign(message, sk, { prehash: true })));
const syscall = createHash('sha256').update('System.Crypto.CheckMultisig').digest('hex').slice(0, 8);
const verification = Buffer.from('13' + validators.map(k => '0c21' + k).join('') + '1441' + syscall, 'hex').toString('base64');
function witness(indices) {
  const invocation = Buffer.concat(indices.flatMap(i => [Buffer.from([12, 64]), signatures[i]])).toString('base64');
  return { invocation, verification };
}
function sample() {
  return [0, 1, 2, 3].map(node => ({
    node, pid: node + 100, validators, witness: witness([0, 1, 2, 3].filter(i => i !== node)),
    receipt: { networkMagic: magic, genesisHash: '0x' + 'ab'.repeat(32),
      txid: '0x' + 'cd'.repeat(32), height: 8, blockHash: hash, vmState: 'HALT',
      wireDigest: '11'.repeat(32), executionDigest: '22'.repeat(32), stateDigest: '33'.repeat(32) },
  }));
}

function replayArchive(evidence, network, reports, count) {
  const { validators, observations } = evidence;
  const results = reports.flatMap(report => report.results);
  assert.equal(evidence.consensusNodes, 4);
  assert.equal(observations.length, count);
  assert.equal(results.length, observations.length);
  const pids = observations[0].observers.map(o => o.pid);
  for (const [index, { receipt, header, verification, witnesses, observers }] of observations.entries()) {
    const result = results[index];
    assert.equal(result.txid, receipt.txid);
    assert.equal(result.height, receipt.height);
    assert.equal(result.blockHash, receipt.blockHash);
    assert.equal(receipt.networkMagic, network.networkMagic);
    assert.equal(receipt.genesisHash, network.genesisHash);
    assert.deepEqual(observers.map(o => o.pid), pids);
    checkHeader(header, receipt);
    const rows = observers.map(({ node, pid, witness }) => ({
      node, pid, receipt, validators, witness: { invocation: witnesses[witness], verification },
    }));
    assert.deepEqual(checkAgreement(rows, validators).map(p => p.signers), observers.map(o => o.signers));
  }
}

test('threshold cost comparison preserves the roster size and both quorum proofs', () => {
  const evidence = require('../../docs/engineering/NEO-EXPRESS-THRESHOLD-COST.json');
  const { control, minimal } = evidence;
  replayArchive(evidence, evidence, [...control, ...minimal], 18);
  for (const [trials, prior] of [[control, 5], [minimal, 1]]) {
    const registration = trials[0].results.at(-1);
    const [opening, payment] = trials[1].results;
    assert.equal(registration.registrations, prior);
    assert.equal(opening.registrations, 10 - prior);
    assert.equal(opening.mask, 1023);
    assert.equal(payment.mask, 1023);
    assert.equal(opening.invocationBytes, 52628);
    assert.equal(payment.invocationBytes, 33096);
    assert.equal(BigInt(opening.gasConsumed), 1124109746n + BigInt(5 - prior) * 199000000n);
  }
  const total = (trials, field) =>
    BigInt(trials[0].results.at(-1)[field]) + BigInt(trials[1].results[0][field]);
  for (const [field, delta] of [['txBytes', 8000n], ['gasConsumed', 7866656n], ['networkFee', 8000000n]])
    assert.equal(total(control, field) - total(minimal, field), delta);
});

test('archived headers bind the single transaction, height and network to each quorum', () => {
  const evidence = require('../../docs/engineering/NEO-EXPRESS-VALIDATORS.json');
  replayArchive(evidence, evidence.payments, [evidence.payments, ...evidence.thresholds], 13);
  const { header, receipt } = evidence.observations[0];
  assert.throws(() => checkHeader('', receipt), /header length/);
  assert.throws(() => checkHeader(header, { ...receipt, blockHash: hash }), /header hash/);
  assert.throws(() => checkHeader(header, { ...receipt, height: 0 }), /header height/);
  assert.throws(() => checkHeader(header, { ...receipt, txid: hash }), /Merkle root/);
});

test('four independent observers can report different valid commit subsets', () => {
  const proofs = checkAgreement(sample(), validators);
  assert.deepEqual(proofs.map(p => p.signers.length), [3, 3, 3, 3]);
  assert.equal(new Set(proofs.flatMap(p => p.signers)).size, 4);
});

test('reject out-of-range or non-integer activation heights before launching a chain', async () => {
  for (const activationHeight of [-1, 2 ** 32, null, 1.5, '16', NaN])
    await assert.rejects(startExpress(4, { activationHeight }), /UInt32 activation height/);
});

test('an included fault requires an explicit expectation and four matching observers', () => {
  const rows = sample();
  for (const row of rows) row.receipt.vmState = 'FAULT';
  assert.throws(() => checkAgreement(rows, validators));
  assert.equal(checkAgreement(rows, validators, 'FAULT').length, 4);
  assert.throws(() => checkAgreement(sample(), validators, 'FAULT'));
  rows[2].receipt.vmState = 'HALT';
  assert.throws(() => checkAgreement(rows, validators, 'FAULT'), /receipt disagreement/);
  for (const row of rows) row.receipt.vmState = 'BREAK';
  assert.throws(() => checkAgreement(rows, validators, 'BREAK'));
});

function replaySponsorship(report) {
  const { observations, validators, networkMagic, fees, preflight } = report;
  const fee = BigInt(fees.networkFee) + BigInt(fees.systemFee);
  assert.equal(report.consensusNodes, 4);
  assert.deepEqual(preflight, { independent: [true, true], second: [false, false], asserted: ['FAULT', 'FAULT'] });
  assert.deepEqual(observations.map(r => r.stage), ['opening', 'migration', 'insufficient-source', 'retry']);
  assert.equal(new Set(observations.map(r => r.accountId)).size, 3);
  assert.equal(observations[2].accountId, observations[3].accountId);
  assert.equal(new Set(observations.map(r => r.receipt.txid)).size, 4);
  let payer = BigInt(report.initialPayerDatoshi);
  const unit = 100_000_000n;
  let source = 2n * unit;
  for (const [index, row] of observations.entries()) {
    const { receipt, header, witnesses, observers, rejectedDigest, signedDigest } = row;
    assert.equal(receipt.networkMagic, networkMagic);
    assert.ok(receipt.height > (observations[index - 1]?.receipt.height ?? 0));
    checkHeader(header, receipt);
    const expected = index === 2 ? 'FAULT' : 'HALT';
    const nodes = observers.map(({ node, pid }, i) => ({ node, pid, validators, receipt, witness: witnesses[i] }));
    assert.deepEqual(checkAgreement(nodes, validators, expected), observers);
    assert.notEqual(rejectedDigest, signedDigest);
    assert.deepEqual(row.rejectionCodes, [-500, -500, -500, -500]);
    const credit = index === 1 || index === 3 ? unit : 0n;
    source -= credit;
    payer -= fee;
    assert.deepEqual(row.balances.map(BigInt), [payer, source, credit]);
  }
}

test('replay signed sponsored controls including a charged fault and a same-account retry', () => {
  replaySponsorship(require('../../docs/engineering/NEO-EXPRESS-SPONSORSHIP.json'));
  replaySponsorship(require('../../docs/engineering/iara/public/NEO-EXPRESS-SPONSORSHIP.json'));
});

test('three signatures do not substitute for four node observations', () => {
  assert.throws(() => checkAgreement(sample().slice(0, 3), validators), /four observers/);
  for (const field of ['pid', 'node']) {
    const rows = sample();
    rows[3][field] = rows[0][field];
    assert.throws(() => checkAgreement(rows, validators), /distinct/);
  }
  const rows = sample();
  rows[2].validators = validators.slice(0, 3);
  assert.throws(() => checkAgreement(rows, validators), /validator set/);
});

test('compare every receipt field even when three observations agree', () => {
  for (const field of Object.keys(sample()[0].receipt)) {
    const rows = sample();
    rows[3].receipt[field] = 'different';
    assert.throws(() => checkAgreement(rows, validators), /receipt disagreement/);
  }
});

test('block witness requires three distinct signatures for this network and block', () => {
  for (const indices of [[0, 1], [0, 0, 1], [2, 1, 0]]) {
    const rows = sample();
    rows[0].witness = witness(indices);
    assert.throws(() => checkAgreement(rows, validators), /signature/);
  }
  for (const patch of [{ networkMagic: magic + 1 }, { blockHash: '0x' + 'ff'.repeat(32) }]) {
    const rows = sample();
    for (const row of rows) Object.assign(row.receipt, patch);
    assert.throws(() => checkAgreement(rows, validators), /signature/);
  }
  const rows = sample();
  rows[2].witness.verification = '';
  assert.throws(() => checkAgreement(rows, validators), /verification/);
});

test('ML-DSA-65 rotation preserves one payer script across three four-validator blocks', () => {
  const report = require('../../docs/engineering/NEO-EXPRESS-PQ-ROTATION.json');
  const sdk = require('../../sdk/js/src');
  replayArchive(report, report, [report], 3);
  const { initialKeyHash: first, rotatedKeyHash: next } = report;
  assert.notEqual(first, next);
  const id = sdk.accountIdFromKeyHash(sdk.fromHex(first, 32));
  assert.equal(sdk.toDisplayHash160(id), report.accountId);
  assert.equal(sdk.toHex(sdk.proxyScript(id)), report.verificationScript);
  assert.equal(sdk.toNeoAddress(sdk.proxyAddress(id)), report.proxy);
  assert.notEqual(report.recipient, report.proxy);
  const receiver = sdk.fromDisplayHash160(report.recipientAccountId);
  assert.equal(sdk.toHex(sdk.proxyScript(receiver)), report.recipientVerificationScript);
  assert.equal(sdk.toNeoAddress(sdk.proxyAddress(receiver)), report.recipient);
  assert.deepEqual(report.results.map(r => [r.stage, r.signingScheme, r.signingKeyHash, r.custodyScheme,
    r.custodyKeyHash, r.epoch, r.recipientBalance]), [
    ['openingPayment', 4, first, 4, first, 1, '100000000'],
    ['rotation', 4, first, 4, next, 2, '100000000'],
    ['rotatedPayment', 4, next, 4, next, 2, '200000000'],
  ]);
});

for (const folder of ['iara', 'iara/public']) {
  test(folder + ' links the original payer and both public digests to the observed block history', () => {
    const history = require('../../docs/engineering/' + folder + '/NEO-EXPRESS-VALIDATORS.json');
    const rotation = require('../../docs/engineering/' + folder + '/NEO-EXPRESS-PQ-ROTATION.json');
    const single = require('../../docs/engineering/' + folder + '/NEO-EXPRESS-VERIFICATION.json');
    assert.equal(single.neoAssemblySha256, rotation.neoAssemblySha256);
    assert.equal(history.neoAssemblySha256, rotation.neoAssemblySha256);
    assert.equal(history.payments.genesisHash, rotation.genesisHash);
    assert.equal(history.payments.networkMagic, rotation.networkMagic);
    assert.deepEqual(history.validators, rotation.validators);
    replayArchive(history, history.payments, [history.payments, ...history.thresholds], 13);
    replayArchive(rotation, rotation, [rotation], 3);
    const sdk = require('../../sdk/js/src');
    for (const report of [rotation, single.pqRotation]) {
      const { initialPublicDigest: first, rotatedPublicDigest: next } = report;
      assert.notEqual(first, next);
      const id = sdk.accountIdFromKeyHash(sdk.fromHex(first, 32));
      assert.equal(sdk.toDisplayHash160(id), report.accountId);
      assert.equal(sdk.toHex(sdk.proxyScript(id)), report.verificationScript);
      assert.equal(sdk.toNeoAddress(sdk.proxyAddress(id)), report.proxy);
      assert.deepEqual(report.results.map(r => [r.stage, r.signingScheme, r.signingPublicDigest, r.custodyScheme,
        r.custodyPublicDigest, r.epoch, r.recipientBalance]), [
        ['openingPayment', 4, first, 4, first, 1, '100000000'],
        ['rotation', 4, first, 4, next, 2, '100000000'],
        ['rotatedPayment', 4, next, 4, next, 2, '200000000'],
      ]);
    }
  });
}
