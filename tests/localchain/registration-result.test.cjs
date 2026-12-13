const test = require('node:test');
const assert = require('node:assert/strict');
const sdk = require('../../sdk/js/src');

const account = new Uint8Array(20).fill(7);
const target = new Uint8Array(20).fill(9);
const empty = new Uint8Array();
const join = (...chunks) => Uint8Array.from(Buffer.concat(chunks));

test('registerKey leaves exactly the argument consumed by rotation and grant', () => {
  for (const [scheme, length, sigBytes] of [[1, 33, 64], [2, 33, 64], [4, 1952, 3309]]) {
    const pk = new Uint8Array(length).fill(3);
    const hash = sdk.keyHash(scheme, pk);
    const reg = sdk.registerKeyScript(scheme, pk);
    const ref = sdk.keyFromRegistration(scheme, pk);
    pk.fill(0);
    for (const auth of [empty, Uint8Array.of(0, 9)]) {
      for (const build of [
        key => sdk.rotateCustodyScript(account, scheme, key, 900, auth, new Uint8Array(sigBytes), Uint8Array.of(0x40)),
        key => sdk.grantSessionKeyScript(account, key, 1, target, 1000, 5000000n, 900, auth),
        key => sdk.grantSessionKeyScript(account, key, 2, target, 1000, 5000000n, 900, auth),
      ]) {
        const plain = build(hash);
        const literal = sdk.pushBytes(hash);
        const pos = Buffer.from(plain).indexOf(literal);
        assert.ok(pos > 0);
        const composed = build(ref);
        assert.deepEqual(composed, join(plain.slice(0, pos), reg, plain.slice(pos + literal.length)));
        assert.equal(reg.length + 1 + plain.length - composed.length, 35);
        composed.fill(0);
        assert.deepEqual(build(ref).slice(pos, pos + reg.length), reg);
      }
    }
  }
});

test('registration arguments retain scheme, length, scope and proof constraints', () => {
  assert.throws(() => sdk.keyFromRegistration(4, new Uint8Array(33)), /publicKey/);
  const ref = sdk.keyFromRegistration(1, new Uint8Array(33));
  assert.ok(Object.isFrozen(ref));
  assert.throws(() => sdk.rotateCustodyScript(account, 2, ref, 900, empty, new Uint8Array(64)), /scheme/);
  assert.throws(() => sdk.grantSessionKeyScript(account, ref, 1, sdk.proxyAddress(account), 1000, 1n, 900), /proxyAddress/);
  assert.throws(() => sdk.grantSessionKeyScript(account, ref, 1, target, 1000, 1n, 900, Uint8Array.of(3)), /master proof/);
  assert.throws(() => sdk.grantSessionKeyScript(account, { script: empty }, 1, target, 1000, 1n, 900), /sessionKeyHash/);
  assert.throws(() => sdk.revokeSessionKeyScript(account, ref, 900), /sessionKeyHash/);
});

test('archived session payments reconcile the exact fee cap and balances through rotation', () => {
  const report = require('../../docs/engineering/NEO-EXPRESS-SESSION-CAP.json');
  assert.equal(report.consensusNodes, 1);
  assert.deepEqual(report.runs.map(run => run.variant), ['separate', 'batch', 'stack']);
  assert.equal(new Set(report.runs.map(run => run.address)).size, 3);
  for (const { results, sessionPayment: payment, address } of report.runs) {
    const grant = results.at(-2);
    const rotation = results.at(-1);
    assert.equal(grant.stage, 'grant');
    assert.equal(rotation.stage, 'rotation');
    assert.ok(grant.height < payment.height && payment.height < rotation.height);
    assert.equal(payment.sender, address);
    assert.notEqual(payment.recipient, address);
    assert.equal(payment.vmState, 'HALT');
    assert.equal(payment.currentAfterRotation, 0);
    assert.equal(payment.maxFeePerTx, '100000000');
    assert.equal(payment.recipientBalance, '100000000');
    assert.equal(BigInt(payment.networkFee) + BigInt(payment.systemFee), BigInt(payment.maxFeePerTx));
    const paid = BigInt(payment.recipientBalance) + BigInt(payment.maxFeePerTx);
    assert.equal(BigInt(grant.balance) - paid - BigInt(rotation.systemFee) - BigInt(rotation.networkFee),
      BigInt(rotation.balance));
  }
});
