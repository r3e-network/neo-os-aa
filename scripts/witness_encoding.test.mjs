import assert from 'node:assert/strict';
import test from 'node:test';
import * as sdk from '../shared/nativeSmartAccount.mjs';

// The spy is synchronous, confined to this test process and restored before
// assertions. Count large payload bytes only, independently of GC and timing.
function measureCopies(t, build) {
  let copied = 0;
  const set = Uint8Array.prototype.set;
  const spy = t.mock.method(Uint8Array.prototype, 'set', function (data, offset) {
    if (data.length >= 1024) copied += data.length;
    return set.call(this, data, offset);
  });
  try {
    const output = build();
    return { output, copied };
  } finally {
    spy.mock.restore();
  }
}

test('minimal NeoVM pushes use the required little-endian widths', () => {
  for (const [size, head] of [[0, [12, 0]], [255, [12, 255]], [256, [13, 0, 1]],
    [65535, [13, 255, 255]], [65536, [14, 0, 0, 1, 0]], [67067, [14, 251, 5, 1, 0]]]) {
    const payload = new Uint8Array(size).fill(0xa5);
    const script = sdk.pushBytes(payload);
    assert.deepEqual([...script.subarray(0, head.length)], head);
    assert.deepEqual(script.subarray(head.length), payload);
    if (size) assert.deepEqual(sdk.smartAccountInvocation(payload), script);
  }
  assert.throws(() => sdk.smartAccountInvocation(new Uint8Array(67068)), /67072/);
  // PUSHINT16 (3) + PUSHDATA4 (5) + key + PUSHDATA1 (2) + signature (64).
  for (const keyBytes of [66998, 66999]) {
    const schemes = sdk.createSchemeRegistry([{ id: 128, name: 'width-test', keyBytes, signatureBytes: 64 }]);
    const pk = new Uint8Array(keyBytes).fill(23);
    const sig = new Uint8Array(64).fill(42);
    const build = () => sdk.nativeUnifiedInvocation(128, pk, sig, { schemes });
    if (keyBytes === 66999) {
      assert.throws(build, /67072/);
    } else {
      const script = build();
      assert.equal(script.length, 67072);
      const decoded = sdk.parseNativeUnifiedInvocation(script, { schemes });
      assert.deepEqual(decoded.publicKey, pk);
      assert.deepEqual(decoded.signature, sig);
    }
  }
});

test('ordinary ML-DSA-65 copies each large payload once into the final invocation', t => {
  const pk = new Uint8Array(1952).fill(7);
  const sig = new Uint8Array(3309).fill(9);
  const { output, copied } = measureCopies(t, () => sdk.nativeUnifiedInvocation(4, pk, sig));
  assert.deepEqual(output, Uint8Array.of(0x14, 0x0d, 0xa0, 7, ...pk, 0x0d, 0xed, 12, ...sig));
  pk.fill(0);
  sig.fill(0);
  assert.equal(output[4], 7);
  assert.equal(output.at(-1), 9);
  assert.equal(copied, pk.length + sig.length);
});

test('proof sizing never serializes a second full SmartAccount witness', t => {
  const members = Array.from({ length: 10 }, (_, index) => ({
    schemeId: 4, keyHash: new Uint8Array(32).fill(index + 1),
    publicKey: new Uint8Array(1952).fill(index), signature: new Uint8Array(3309).fill(index + 2),
  }));
  const roster = members.map(m => m.keyHash);
  const cases = [
    [() => sdk.buildSessionProof(roster[0], members[0].signature, 4), 3309, 3342],
    [() => sdk.buildThresholdProof(members, roster), 33090, 33093],
    [() => sdk.buildThresholdBootstrapProof({ thresholdM: 10, members }), 52610, 52625],
  ];
  const results = cases.map(([build, limit, size]) => {
    const { output, copied } = measureCopies(t, build);
    assert.equal(output.length, size);
    return [copied, limit];
  });
  assert.deepEqual(results.map(r => r[0]), results.map(r => r[1]));
});

test('oversize proofs fail before copying large payloads', t => {
  const signature = new Uint8Array(sdk.WITNESS_INVOCATION_MAX_BYTES);
  const keyHash = new Uint8Array(32).fill(1);
  for (const build of [
    () => sdk.buildThresholdProof([{ keyHash, signature }], [keyHash]),
    () => sdk.buildSessionProof(keyHash, signature),
    () => sdk.smartAccountInvocation(signature),
  ]) {
    const { copied } = measureCopies(t, () => assert.throws(build, /67072/));
    assert.equal(copied, 0);
  }
});
