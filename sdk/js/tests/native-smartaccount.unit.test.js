const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const test = require('node:test');
const { p256 } = require('@noble/curves/nist.js');
const { secp256k1 } = require('@noble/curves/secp256k1.js');
const { ml_dsa65 } = require('@noble/post-quantum/ml-dsa.js');
const { slh_dsa_sha2_128s } = require('@noble/post-quantum/slh-dsa.js');
const { sha256 } = require('@noble/hashes/sha2.js');
const sdk = require('../src');

test('Policy changes affect new schedules only and delay and width scale independently', () => {
  const stored = sdk.estimateTimelockWindow(40320, 3000, 7, 40320);
  const later = sdk.estimateTimelockWindow(40320, 15000, 8, 40320);
  assert.deepEqual([stored.readyHeight, stored.endHeight], [201607, 403207]);
  assert.deepEqual([later.readyHeight, later.endHeight], [40328, 80648]);
  assert.equal(sdk.timelockStatus(later.endHeight, stored).nextBlockInWindow, false);
  for (const ms of [0, 1, 2999, 3000, 14999, 15000, 15001, 0xffffffff]) {
    const w = sdk.estimateTimelockWindow(3, ms, 10, 5);
    const scale = base => Math.max(base, Math.ceil(base * 15000 / (ms || 15000)));
    assert.equal(w.readyHeight, 10 + scale(3));
    assert.equal(w.endHeight, 10 + scale(3) + scale(5));
  }
  assert.throws(() => sdk.estimateTimelockWindow(1, 15000, 0xfffffffe, 1), /UInt32/);
  assert.equal(sdk.estimateTimelockWindow(1, 15000, 0xfffffffd, 1).endHeight, 0xffffffff);
});

test('remaining window excludes waiting blocks and the confirmed tip, even at UInt32 limits', () => {
  const max = 0xffffffff;
  for (const offset of [0, max - 6]) {
    for (let start = 0; start <= 6; ++start) {
      for (let end = start; end <= 6; ++end) {
        for (let tip = 0; tip <= 6; ++tip) {
          const record = { readyHeight: offset + start, endHeight: offset + end };
          const candidates = [];
          for (let h = tip + 1; h <= end; ++h) if (h >= start) candidates.push(h);
          const status = sdk.timelockStatus(offset + tip, record);
          assert.equal(status.remainingWindowBlocks, candidates.length);
          assert.equal(status.nextBlockInWindow, candidates[0] === tip + 1);
          assert.equal(sdk.timelockStatus(offset + tip, { ...record, stale: true }).remainingWindowBlocks, 0);
        }
      }
    }
  }
  assert.equal(sdk.timelockStatus(0, { readyHeight: 0, endHeight: max }).remainingWindowBlocks, max);
  assert.equal(sdk.timelockStatus(98, { readyHeight: 100, endHeight: 120 }).remainingWindowBlocks, 21);
});

test('stored timelock endpoints distinguish the confirmed and next block without wrapping', () => {
  for (const [height, ready, expired, next] of [
    [98,false,false,false], [99,false,false,true], [100,true,false,true],
    [119,true,false,true], [120,true,false,false], [121,false,true,false],
  ]) {
    const window = { readyHeight: 100, endHeight: 120 };
    const distances = { blocksUntilReady: Math.max(0, 100-height), blocksRemaining: Math.max(0, 120-height) };
    assert.deepEqual(sdk.timelockStatus(height, window), {
      ...distances, remainingWindowBlocks: Math.min(21, distances.blocksRemaining), stale: false, ready, expired, nextBlockInWindow: next,
    });
    assert.deepEqual(sdk.timelockStatus(height, { ...window, stale: true }), {
      ...distances, remainingWindowBlocks: 0, stale: true, ready: false, expired: false, nextBlockInWindow: false,
    });
  }
  const max = 0xffffffff;
  const last = { readyHeight: max, endHeight: max };
  assert.equal(sdk.timelockStatus(max-1, last).nextBlockInWindow, true);
  assert.equal(sdk.timelockStatus(max, last).nextBlockInWindow, false);
  assert.equal(sdk.timelockStatus(0, { readyHeight: 0, endHeight: 0 }).ready, true);
  for (const invalid of [-1, max+1, NaN, 0.5, 1n, '1', null]) {
    assert.throws(() => sdk.timelockStatus(invalid, last), /UInt32/);
    for (const field of ['readyHeight','endHeight'])
      assert.throws(() => sdk.timelockStatus(1, { ...last, [field]: invalid }), /UInt32/);
  }
  assert.throws(() => sdk.timelockStatus(1, { ...last, stale: 1 }), /boolean/);
  assert.throws(() => sdk.timelockStatus(1, { ...last, endHeight: 0 }), /window/);
});

test('session storage separates incremental writes from retained state at the supplied price', () => {
  const quote = sdk.estimateSessionStorage(4, 100000n, { count: 2 });
  assert.deepEqual(quote, {
    grant: { feeDatoshi: 421000000n, retainedBytes: 4210n },
    revokeEach: { feeDatoshi: 1400000n, retainedBytes: 4144n },
    revokeAll: { feeDatoshi: 1700000n, retainedBytes: 4210n },
  });
  assert.deepEqual(sdk.estimateSessionStorage(1, 1).grant, { feeDatoshi: 186n, retainedBytes: 186n });
  assert.deepEqual(sdk.estimateSessionStorage(4, 3, { registered: true }), {
    grant: { feeDatoshi: 345n, retainedBytes: 115n },
    revokeEach: { feeDatoshi: 21n, retainedBytes: 82n },
    revokeAll: { feeDatoshi: 51n, retainedBytes: 115n },
  });
  const existing = { registered: true, count: 2 };
  assert.deepEqual(sdk.estimateSessionStorage(4, 100000n, { ...existing, priorSlot: 'staleSession' }), {
    grant: { feeDatoshi: 3000000n, retainedBytes: 0n },
    revokeEach: { feeDatoshi: 1400000n, retainedBytes: -66n },
    revokeAll: { feeDatoshi: 1700000n, retainedBytes: 0n },
  });
  assert.deepEqual(sdk.estimateSessionStorage(1, 3n, { ...existing, priorSlot: 'staleRevocation' }), {
    grant: { feeDatoshi: 240n, retainedBytes: 66n },
    revokeEach: { feeDatoshi: 42n, retainedBytes: 0n },
    revokeAll: { feeDatoshi: 51n, retainedBytes: 66n },
  });
  assert.deepEqual(sdk.estimateSessionStorage(4, 100000n, { count: 2, priorSlot: 'empty' }), quote);
  for (const priorSlot of ['staleSession', 'staleRevocation']) {
    assert.throws(() => sdk.estimateSessionStorage(4, 1, { priorSlot }), /registered/);
  }
  for (const priorSlot of ['expired', 'unknown', null, 0]) {
    assert.throws(() => sdk.estimateSessionStorage(4, 1, { ...existing, priorSlot }), /priorSlot/);
  }
  const price = (1n << 64n) - 1n;
  const many = sdk.estimateSessionStorage(4, price, { count: 0xffffffff });
  assert.equal(many.grant.feeDatoshi, price * 2105n * 0xffffffffn);
  assert.equal(many.revokeAll.feeDatoshi, 17n * price);
  const schemes = sdk.createSchemeRegistry([{ id: 128, name: 'Future-PQ-128', keyBytes: 64, signatureBytes: 128 }]);
  assert.equal(sdk.estimateSessionStorage(128, 2n, { schemes }).grant.feeDatoshi, 434n);
  for (const count of [null, 0, -1, 1.5, '2', 2 ** 32]) {
    assert.throws(() => sdk.estimateSessionStorage(4, 1, { count }), /count/);
  }
  for (const bad of [undefined, 0, -1, 2 ** 53, 1n << 64n]) {
    assert.throws(() => sdk.estimateSessionStorage(4, bad), /storagePrice/);
  }
  assert.throws(() => sdk.estimateSessionStorage(4, 1, { registered: 'false' }), /registered/);
  assert.throws(() => sdk.estimateSessionStorage(5, 1, { registered: true }), /cannot be registered/);
  assert.throws(() => sdk.estimateSessionStorage(200, 1), /unknown signature scheme/);
});

const repoRoot = path.resolve(__dirname, '../../..');
const vectors = JSON.parse(fs.readFileSync(path.join(repoRoot, 'protocol/vectors.json'), 'utf8'));
const profile = JSON.parse(fs.readFileSync(path.join(repoRoot, 'protocol/profile.json'), 'utf8'));
const manifestFixture = JSON.parse(fs.readFileSync(path.join(repoRoot, 'tests/fixtures/native-smartaccount.manifest.json'), 'utf8'));

const hex = (buf) => Buffer.from(buf).toString('hex');
const fromHex = (s) => Uint8Array.from(Buffer.from(s, 'hex'));

test('threshold exit commits the same explicit custody key in a transaction and on a hardware signer', () => {
  const accountId = fromHex(vectors.fixtures.sampleAccountIdWireHex);
  const networkMagic = vectors.fixtures.networkMagicMainnet;
  const target = sdk.keyHash(4, new Uint8Array(1952).fill(0x42));
  const request = {
    domain: 'DsaAdmin', schemeId: 4, networkMagic, accountId, epoch: 2n, rosterGen: 1n,
    actionTag: sdk.ACTION_PROPOSE_THRESHOLD, expiryBlock: 0x01020304, thresholdM: 0, members: [target],
  };
  const expectedPayload = sha256(Uint8Array.of(4, 3, 2, 1, 0, 1, ...target));
  assert.deepEqual(sdk.proposeThresholdPayloadHash(request.expiryBlock, 0, [target]), expectedPayload);
  const packet = sdk.buildClearSigningPacket(request);
  assert.deepEqual(packet.preimage.slice(-32), expectedPayload);
  assert.equal(packet.displayFields.actionName, 'ProposeThreshold');
  assert.equal(packet.displayFields.targetCustodyKeyHash, hex(target));
  assert.deepEqual(packet.displayFields.members, [hex(target)]);
  assert.deepEqual(packet.signingDigest,
    sdk.proposeThresholdDigest(networkMagic, accountId, 2n, 1n, request.expiryBlock, 0, [target]));
  assert.deepEqual(sdk.proposeThresholdScript(accountId, request.expiryBlock, 0, [target]),
    sdk.contractCallScript(sdk.CORE_HASH, 'proposeThreshold', [accountId, request.expiryBlock, 0, [target], new Uint8Array()]));
  const alternate = sdk.keyHash(4, new Uint8Array(1952).fill(0x43));
  assert.notDeepEqual(sdk.proposeThresholdPayloadHash(request.expiryBlock, 0, [alternate]), expectedPayload);
  const normal = sdk.buildClearSigningPacket({ ...request, thresholdM: 1 });
  assert.equal(Object.hasOwn(normal.displayFields, 'targetCustodyKeyHash'), false);
  assert.notDeepEqual(normal.signingDigest, packet.signingDigest);
});

test('threshold exit rejects implicit targets without changing genesis or guardian clearing', () => {
  const accountId = fromHex(vectors.fixtures.sampleAccountIdWireHex);
  const target = sdk.keyHash(4, new Uint8Array(1952).fill(0x44));
  for (const members of [[], [target, target], [target.subarray(1)], null]) {
    assert.throws(() => sdk.proposeThresholdPayloadHash(500, 0, members));
    assert.throws(() => sdk.proposeThresholdScript(accountId, 500, 0, members));
    assert.throws(() => sdk.buildClearSigningPacket({
      domain: 'DsaAdmin', schemeId: 4, networkMagic: 123, accountId, epoch: 2n, rosterGen: 1n,
      actionTag: sdk.ACTION_PROPOSE_THRESHOLD, expiryBlock: 500, thresholdM: 0, members,
    }));
  }
  assert.throws(() => sdk.thresholdGenesisHash(0, [target]));
  assert.throws(() => sdk.thresholdGenesisAccountId(0, []));
  assert.equal(sdk.checkRosterExpressibility(0, []).expressible, true);
  assert.throws(() => sdk.setGuardiansScript(accountId, 500, 0, [target]));
  assert.throws(() => sdk.setGuardiansPayloadHash(500, 1n, 0, [target]));
  assert.deepEqual(sdk.setGuardiansScript(accountId, 500, 0, []),
    sdk.contractCallScript(sdk.CORE_HASH, 'setGuardians', [accountId, 500, 0, [], new Uint8Array()]));
});

test('normative golden vectors match sdk/js byte-for-byte', () => {
  assert.equal(sdk.CORE_HASH, vectors.core.displayHex);
  assert.equal(sdk.PROFILE_DIGEST, vectors.profileDigest);
  assert.deepEqual(sdk.fromDisplayHash160(sdk.CORE_HASH), fromHex(vectors.core.wireHex));
  assert.equal(sdk.CONTRACT_CALL_INTEROP, vectors.interop4.ContractCall);

  const samplePk04 = Uint8Array.from([
    0x04,
    ...Array.from({ length: 31 }, (_, i) => i + 1),
    ...Array.from({ length: 1952 - 32 }, () => 0xaa),
  ]);
  const keyHash04 = sdk.keyHash(4, samplePk04);
  assert.equal(hex(keyHash04), vectors.fixtures.sampleKeyHash04Hex);

  const accountId = sdk.accountIdFromKeyHash(keyHash04);
  assert.equal(hex(accountId), vectors.fixtures.sampleAccountIdWireHex);


  const proxy = sdk.proxyScript(accountId);
  assert.equal(proxy.length, vectors.fixtures.smartAccountProxyScriptBytes);
  assert.equal(hex(proxy), vectors.fixtures.smartAccountProxyScriptHex);
  assert.equal(hex(sdk.proxyAddress(accountId)), vectors.fixtures.smartAccountProxyAddressWireHex);
  assert.equal(sdk.toNeoAddress(sdk.proxyAddress(accountId)), vectors.fixtures.smartAccountProxyAddressBase58);
  assert.deepEqual(sdk.fromNeoAddress(vectors.fixtures.smartAccountProxyAddressBase58), sdk.proxyAddress(accountId));

  const magic = vectors.fixtures.networkMagicMainnet;
  const txHash = fromHex(vectors.fixtures.txHashWireHex);
  assert.equal(hex(sdk.txDigest(magic, accountId, 1n, 0n, txHash)), vectors.signingDomains.DsaTx.digestHex);

  const newKeyHash07 = sdk.keyHash(7, new Uint8Array(32).fill(0x77));
  const rotPayload = sdk.rotatePayloadHash(7, newKeyHash07, 1_234_567);
  assert.equal(hex(rotPayload), vectors.signingDomains.DsaAdminRotate.payloadHashHex);
  assert.equal(
    hex(sdk.rotateDigest(magic, accountId, 1n, 0n, 7, newKeyHash07, 1_234_567)),
    vectors.signingDomains.DsaAdminRotate.digestHex,
  );

  const memberECDSA = sdk.keyHash(1, new Uint8Array(33).fill(0x02));
  const members = [keyHash04, newKeyHash07, memberECDSA];
  const proposePayload = sdk.proposeThresholdPayloadHash(1_234_567, 2, members);
  assert.equal(hex(proposePayload), vectors.signingDomains.DsaAdminProposeThreshold.payloadHashHex);
  const rid = sdk.proposeThresholdDigest(magic, accountId, 1n, 0n, 1_234_567, 2, members);
  assert.equal(hex(rid), vectors.signingDomains.DsaAdminProposeThreshold.ridHex);

  const exit = vectors.signingDomains.DsaAdminReturnToSingle;
  const target = [fromHex(exit.targetKeyHashHex)];
  assert.equal(hex(sdk.proposeThresholdPayloadHash(1_234_567, 0, target)), exit.payloadHashHex);
  assert.equal(hex(sdk.proposeThresholdDigest(magic, accountId, 2n, 1n, 1_234_567, 0, target)), exit.ridHex);
  const exitPacket = sdk.buildClearSigningPacket({
    domain: 'DsaAdmin', schemeId: 4, networkMagic: magic, accountId, epoch: 2n, rosterGen: 1n,
    actionTag: sdk.ACTION_PROPOSE_THRESHOLD, expiryBlock: 1_234_567, thresholdM: 0, members: target,
  });
  assert.equal(exitPacket.preimageBytes, exit.preimageBytes);
  assert.equal(hex(exitPacket.signingDigest), exit.ridHex);
  assert.equal(exitPacket.displayFields.targetCustodyKeyHash, exit.targetKeyHashHex);

  const cancelDigest = sdk.cancelThresholdDigest(magic, accountId, 2n, 1n, rid);
  assert.equal(hex(cancelDigest), vectors.signingDomains.DsaAdminCancelThreshold.digestHex);

  assert.equal(
    hex(sdk.messageDigest(magic, accountId, 1n, 0n, vectors.signingDomains.DsaMsg.appDomain, txHash)),
    vectors.signingDomains.DsaMsg.digestHex,
  );
  const proxyWire = fromHex(vectors.fixtures.smartAccountProxyAddressWireHex);
  const sessDomain = vectors.signingDomains.DsaAdminGrantSession;
  const sessKeyHash = fromHex(sessDomain.sessionKeyHashHex);
  const allowedWire = fromHex(sessDomain.allowedContractWireHex);
  assert.equal(
    hex(sdk.grantSessionPayloadHash(
      sessKeyHash,
      sessDomain.scopeMode,
      allowedWire,
      sessDomain.validUntilBlock,
      BigInt(sessDomain.maxFeePerTxDatoshi),
      1_234_567,
      BigInt(sessDomain.sessionEpoch),
    )),
    sessDomain.payloadHashHex,
  );
  assert.equal(
    hex(sdk.grantSessionDigest(
      magic,
      accountId,
      1n,
      0n,
      sessKeyHash,
      sessDomain.scopeMode,
      allowedWire,
      sessDomain.validUntilBlock,
      BigInt(sessDomain.maxFeePerTxDatoshi),
      1_234_567,
      BigInt(sessDomain.sessionEpoch),
    )),
    sessDomain.digestHex,
  );
  // Scope mode 3 (BoundCall) appends the call constraint to the same payload preimage.
  const bound = vectors.signingDomains.DsaAdminGrantSessionBoundCall;
  const boundConstraint = sdk.encodeCallConstraint({ kind: sdk.CALL_KIND_AMOUNT_CAP, method: 'spend', maxAmount: 1_000_000_000 });
  assert.equal(hex(boundConstraint), bound.callConstraintHex);
  assert.equal(boundConstraint.length, 15);
  assert.equal(
    hex(sdk.grantSessionPayloadHash(
      sessKeyHash, bound.scopeMode, allowedWire, bound.validUntilBlock,
      BigInt(bound.maxFeePerTxDatoshi), 1_234_567, BigInt(bound.sessionEpoch), boundConstraint,
    )),
    bound.payloadHashHex,
  );
  assert.equal(
    hex(sdk.grantSessionDigest(
      magic, accountId, 1n, 0n, sessKeyHash, bound.scopeMode, allowedWire, bound.validUntilBlock,
      BigInt(bound.maxFeePerTxDatoshi), 1_234_567, BigInt(bound.sessionEpoch), boundConstraint,
    )),
    bound.digestHex,
  );
  // The constraint is mandatory for scope mode 3 and forbidden for the other two modes.
  assert.throws(
    () => sdk.grantSessionKeyScript(accountId, sessKeyHash, sdk.SESSION_SCOPE_BOUND_CALL, allowedWire, 2000, 5000000n, 1000),
    /callConstraint is required/,
  );
  assert.throws(
    () => sdk.grantSessionKeyScript(accountId, sessKeyHash, sdk.SESSION_SCOPE_DIRECT_CONTRACT, allowedWire, 2000, 5000000n, 1000,
      new Uint8Array(), new Uint8Array(), { callConstraint: { kind: sdk.CALL_KIND_FIXED_DATA, method: 'spend' } }),
    /MUST be empty/,
  );
  assert.throws(() => sdk.encodeCallConstraint({ kind: 4, method: 'spend' }), /must be 1, 2 or 3/);
  assert.throws(() => sdk.encodeCallConstraint({ kind: sdk.CALL_KIND_AMOUNT_CAP, method: 'spend', maxAmount: 0 }), /maxAmount/);
  assert.throws(() => sdk.encodeCallConstraint({ kind: sdk.CALL_KIND_TRANSFER_CAP, maxAmount: 1n, recipient: sdk.toDisplayHash160(new Uint8Array(20)) }), /recipient cannot be zero/);
  assert.equal(hex(sdk.encodeCallConstraint({ kind: sdk.CALL_KIND_FIXED_DATA, method: 'claim' })), '0105636c61696d00');
  assert.equal(hex(sdk.encodeCallConstraint({ kind: sdk.CALL_KIND_FIXED_DATA, method: 'claim', data: Uint8Array.of(7, 1) })), '0105636c61696d020701');
  const recipientWire = new Uint8Array(20).fill(0x11);
  assert.equal(hex(sdk.encodeCallConstraint({ kind: sdk.CALL_KIND_TRANSFER_CAP, maxAmount: 1n, recipient: sdk.toDisplayHash160(recipientWire) })),
    '03087472616e736665720000000000000001' + '11'.repeat(20));
  // The transaction template: arguments in reverse call order, minimal pushes, PUSH15 (CallFlags.All).
  const boundProxy = sdk.proxyAddress(accountId);
  const call = sdk.buildSessionCallScript(boundProxy, allowedWire, boundConstraint, { amount: 5n });
  assert.equal(hex(call), hex(Uint8Array.from([
    ...sdk.pushInt(5n), ...sdk.pushBytes(boundProxy), 0x12, 0xc0, 0x1f,
    ...sdk.pushBytes(Uint8Array.of(0x73, 0x70, 0x65, 0x6e, 0x64)), ...sdk.pushBytes(allowedWire), 0x41, ...Uint8Array.of(0x62, 0x7d, 0x5b, 0x52), 0x39,
  ])));
  assert.equal(call.byteLength, 61);
  assert.throws(() => sdk.buildSessionCallScript(boundProxy, allowedWire, boundConstraint, { amount: 1_000_000_001n }), /exceeds/);
  assert.throws(() => sdk.buildSessionCallScript(boundProxy, allowedWire, boundConstraint, { amount: 0 }), /positive/);
  const transferCap = sdk.encodeCallConstraint({ kind: sdk.CALL_KIND_TRANSFER_CAP, maxAmount: 1n, recipient: sdk.toDisplayHash160(recipientWire) });
  const transfer = sdk.buildSessionCallScript(boundProxy, allowedWire, transferCap, { amount: 1n });
  // transfer(proxy, recipient, amount): amount, recipient, proxy, PACK, PUSH3, PUSH15.
  assert.equal(hex(transfer.subarray(45, 49)), '13c01f0c');
  // A token whose transfer takes a data argument receives null, pushed first.
  const nativeTransfer = sdk.buildSessionCallScript(boundProxy, allowedWire, transferCap, { amount: 1n, transferArguments: 4 });
  assert.equal(hex(nativeTransfer.subarray(0, 2)), '1011');
  assert.equal(hex(nativeTransfer.subarray(46, 50)), '14c01f0c');
  assert.throws(() => sdk.buildSessionCallScript(boundProxy, allowedWire, transferCap, { amount: 1n, transferArguments: 5 }), /3 or 4/);
  const fixed = sdk.buildSessionCallScript(boundProxy, allowedWire,
    sdk.encodeCallConstraint({ kind: sdk.CALL_KIND_FIXED_DATA, method: 'claim', data: Uint8Array.of(7, 1) }));
  assert.equal(hex(fixed.subarray(0, 4)), '0c020701');
  // A bound session keeps the mode 1 signer scope.
  const boundSigner = sdk.buildSessionSigner(sdk.toDisplayHash160(boundProxy), sdk.SESSION_SCOPE_BOUND_CALL, sdk.toDisplayHash160(allowedWire));
  assert.equal(boundSigner.scopes, 'CustomContracts');
  assert.equal(sdk.validateSessionSignerScope(boundSigner, sdk.SESSION_SCOPE_BOUND_CALL, sdk.toDisplayHash160(allowedWire)), true);
  assert.throws(() => sdk.validateSessionSignerScope(boundSigner, 4, sdk.toDisplayHash160(allowedWire)), /invalid session scopeMode/);
  assert.equal(
    hex(sdk.revokeSessionPayloadHash(sessKeyHash, 1_234_567)),
    vectors.signingDomains.DsaAdminRevokeSession.payloadHashHex,
  );
  assert.equal(
    hex(sdk.revokeSessionDigest(magic, accountId, 1n, 0n, sessKeyHash, 1_234_567)),
    vectors.signingDomains.DsaAdminRevokeSession.digestHex,
  );

  // Guardians, Social Recovery, RevokeAllSessions golden vectors + buildSessionSigner
  const gEcdsa = sdk.keyHash(1, new Uint8Array(33).fill(0x03));
  const guardians = [keyHash04, newKeyHash07, gEcdsa];
  const sgGen = BigInt(vectors.signingDomains.DsaAdminSetGuardians.guardianGen);
  assert.equal(
    hex(sdk.setGuardiansPayloadHash(1_234_567, sgGen, 2, guardians)),
    vectors.signingDomains.DsaAdminSetGuardians.payloadHashHex,
  );
  assert.equal(
    hex(sdk.setGuardiansDigest(magic, accountId, 1n, 0n, 1_234_567, sgGen, 2, guardians)),
    vectors.signingDomains.DsaAdminSetGuardians.digestHex,
  );
  assert.equal(
    hex(sdk.initiateRecoveryPayloadHash(7, newKeyHash07, 1_234_567)),
    vectors.signingDomains.DsaGuardianInitiateRecovery.payloadHashHex,
  );
  const recRid = sdk.initiateRecoveryDigest(magic, accountId, 1n, 1n, 7, newKeyHash07, 1_234_567);
  assert.equal(hex(recRid), vectors.signingDomains.DsaGuardianInitiateRecovery.ridHex);
  assert.equal(
    hex(sdk.cancelRecoveryDigest(magic, accountId, 1n, 0n, recRid)),
    vectors.signingDomains.DsaAdminCancelRecovery.digestHex,
  );
  assert.equal(
    hex(sdk.revokeAllSessionsPayloadHash(1_234_567, 0n)),
    vectors.signingDomains.DsaAdminRevokeAllSessions.payloadHashHex,
  );
  assert.equal(
    hex(sdk.revokeAllSessionsDigest(magic, accountId, 1n, 0n, 1_234_567, 0n)),
    vectors.signingDomains.DsaAdminRevokeAllSessions.digestHex,
  );

  const gasContract = '0xd2a4cff31913016155e38e474a2c06d08be276cf';
  const directSigner = sdk.buildSessionSigner(proxyWire, sdk.SESSION_SCOPE_DIRECT_CONTRACT, gasContract);
  assert.equal(directSigner.scopes, 'CustomContracts');
  const guardSigner = sdk.buildSessionSigner(proxyWire, sdk.SESSION_SCOPE_CALLED_BY_GUARD, gasContract);
  assert.equal(guardSigner.scopes, 'WitnessRules');
  assert.equal(guardSigner.rules[0].condition.type, 'CalledByContract');
  assert.equal(guardSigner.rules[0].condition.hash, gasContract);
});

test('single-key sizing matches independent Neon witness serialization and actual script builders', () => {
  const { tx } = require('@cityofzion/neon-js');
  function compare(id, options) {
    const { keyBytes, signatureBytes } = sdk.schemeProfile(id, options?.schemes);
    const key = new Uint8Array(keyBytes).fill(1);
    const signature = new Uint8Array(signatureBytes).fill(2);
    const proxy = sdk.proxyScript(new Uint8Array(20).fill(1));
    const measured = sdk.measureSingleKeyWitnesses(id, options);
    function actual(invocation, verification) {
      const witness = new tx.Witness({
        invocationScript: Buffer.from(invocation).toString('hex'),
        verificationScript: Buffer.from(verification).toString('hex'),
      });
      return { invocationBytes: invocation.length, verificationBytes: verification.length,
        witnessBytes: witness.serialize().length / 2 };
    }
    assert.deepEqual(measured.opening, actual(sdk.smartAccountInvocation(sdk.buildBootstrapProof(id, key, signature, options)), proxy));
    assert.deepEqual(measured.payment, actual(sdk.smartAccountInvocation(sdk.buildSingleProof(signature, id, options)), proxy));
    assert.equal(BigInt(measured.registrationBytes), sdk.estimateRegisterKeyFee(id, 1n, options));
  }
  for (const row of vectors.schemeMetrics) if (row.keyBytes !== null) compare(row.id);
  for (const id of [16, 17, 127, 128, 255]) {
    // Exercise both VM push widths and VarInt boundaries at 252/253 and 65535/65536.
    for (const size of [249, 250, 254, 255, 256, 65531, 65532, 65534, 65535, 65536]) {
      const schemes = sdk.createSchemeRegistry([{ id, name: 'test', keyBytes: 33, signatureBytes: size }]);
      compare(id, { schemes });
    }
  }
});

test('sizing distinguishes unsupported descriptors from an over-limit path', () => {
  assert.deepEqual(sdk.measureSingleKeyWitnesses(4), {
    opening: { invocationBytes: 5266, verificationBytes: 60, witnessBytes: 5330 },
    payment: { invocationBytes: 3313, verificationBytes: 60, witnessBytes: 3377 },
    registrationBytes: 1990,
  });
  for (const id of [0, 5, 10, -1, 256]) assert.throws(() => sdk.measureSingleKeyWitnesses(id));
  const size = signatureBytes => sdk.measureSingleKeyWitnesses(10, { schemes: sdk.createSchemeRegistry([
    { id: 10, name: 'boundary', keyBytes: 1, signatureBytes },
  ]) });
  const max = sdk.WITNESS_INVOCATION_MAX_BYTES;
  assert.equal(size(max - 8).opening.invocationBytes, max);
  assert.equal(size(max - 7).opening, null);
  assert.equal(size(max - 6).payment.invocationBytes, max);
  assert.equal(size(max - 5).payment, null);
  assert.equal(size(0xffffffff).payment, null);
});

test('scheme sizes and witness ceilings match profile.json metrics', () => {
  for (const row of vectors.schemeMetrics) {
    const scheme = sdk.schemeProfile(row.id);
    assert.equal(scheme.name, row.name);
    assert.equal(scheme.launchStatus, row.launchStatus);
    if (row.keyBytes === null) {
      assert.equal(scheme.keyBytes, null);
      continue;
    }
    const pk = new Uint8Array(row.keyBytes).fill(1);
    const sig = new Uint8Array(row.signatureBytes).fill(2);
    assert.equal(sdk.smartAccountInvocation(sdk.buildBootstrapProof(row.id, pk, sig)).length, row.smartAccountOpeningInvocationBytes);
    const singleBlob = sdk.buildSingleProof(sig, row.id);
    assert.equal(singleBlob.length, row.smartAccountSingleProofBytes);
    assert.equal(sdk.smartAccountInvocation(singleBlob).length, row.smartAccountSingleInvocationBytes);
  }
});

test('real ECDSA, ML-DSA-65 (FIPS 204), and SLH-DSA-SHA2-128s (FIPS 205) signatures round-trip across B', () => {
  const magic = 860833102;
  const txHash = new Uint8Array(32).fill(0x5a);
  const adapters = {
    verifyMlDsa65: (sig, msg, pk) => ml_dsa65.verify(sig, msg, pk),
    verifySlhDsa128s: (sig, msg, pk) => slh_dsa_sha2_128s.verify(sig, msg, pk),
  };

  const p256Sk = new Uint8Array(32).fill(0x11);
  const p256Pk = p256.getPublicKey(p256Sk);
  const k1Sk = new Uint8Array(32).fill(0x22);
  const k1Pk = secp256k1.getPublicKey(k1Sk);
  const ml = ml_dsa65.keygen(new Uint8Array(32).fill(0x33));
  const slh = slh_dsa_sha2_128s.keygen(new Uint8Array(48).fill(0x44));

  const mlKh = sdk.keyHash(4, ml.publicKey);
  const p256Kh = sdk.keyHash(1, p256Pk);
  const slhKh = sdk.keyHash(7, slh.publicKey);
  const accountId = sdk.accountIdFromKeyHash(mlKh);

  for (const [id, pk, signFn] of [
    [1, p256Pk, (d) => p256.sign(d, p256Sk, { prehash: false })],
    [2, k1Pk, (d) => secp256k1.sign(d, k1Sk, { prehash: false })],
    [4, ml.publicKey, (d) => ml_dsa65.sign(d, ml.secretKey)],
    [7, slh.publicKey, (d) => slh_dsa_sha2_128s.sign(d, slh.secretKey)],
  ]) {
    const dNat = sdk.txDigest(magic, accountId, 2n, 1n, txHash);
    const sig = signFn(dNat);
    assert.equal(sdk.verifySignature(id, dNat, sig, pk, adapters), true);
    const wrong = dNat.slice();
    wrong[0] ^= 0xff;
    assert.equal(sdk.verifySignature(id, wrong, sig, pk, adapters), false);
  }

  // Heterogeneous 2-of-3 Bitmask Threshold Proof (ECDSA + ML-DSA-65)
  const dTx = sdk.txDigest(magic, accountId, 2n, 1n, txHash);
  const sigMl = ml_dsa65.sign(dTx, ml.secretKey);
  const sigP256 = p256.sign(dTx, p256Sk, { prehash: false });
  const roster3 = sdk.normalizeThresholdMembers(2, [mlKh, p256Kh, slhKh]);
  const blob = sdk.buildThresholdProof([
    { keyHash: mlKh, schemeId: 4, signature: sigMl },
    { keyHash: p256Kh, schemeId: 1, signature: sigP256 },
  ], roster3);
  const parsed = sdk.parseThresholdProof(
    blob,
    roster3,
    new Map([[hex(mlKh), 4], [hex(p256Kh), 1], [hex(slhKh), 7]]),
  );
  assert.equal(parsed.count, 2);
  assert.ok(sdk.compareBytes(parsed.entries[0].keyHash, parsed.entries[1].keyHash) < 0);
  for (const entry of parsed.entries) {
    const pk = hex(entry.keyHash) === hex(mlKh) ? ml.publicKey : p256Pk;
    assert.equal(sdk.verifySignature(entry.schemeId, dTx, entry.signature, pk, adapters), true);
  }

  // 10-of-10 ML-DSA-65 bitmask proof fits well inside 67,072 B witness limit (33,096 B)
  const tenEntries = Array.from({ length: 10 }, (_, idx) => {
    const kh = new Uint8Array(32).fill(0);
    kh[0] = idx + 1;
    return { keyHash: kh, schemeId: 4, signature: sigMl };
  });
  const tenRoster = tenEntries.map((e) => e.keyHash);
  const tenInv = sdk.smartAccountInvocation(sdk.buildThresholdProof(tenEntries, tenRoster));
  assert.equal(tenInv.length, 33096);

  // Scoped Session Proof (0x03 || sessionKeyHash || rawSig) round-trip + DsaMsg verifyMessage digest
  const sessBlob = sdk.buildSessionProof(mlKh, sigMl, 4);
  const sessParsed = sdk.parseSessionProof(sessBlob, 3309);
  assert.deepEqual(sessParsed.sessionKeyHash, mlKh);
  assert.deepEqual(sessParsed.signature, sigMl);
  const dMsg = sdk.messageDigest(magic, accountId, 2n, 1n, 'app.neo.org', txHash);
  const msgSig = ml_dsa65.sign(dMsg, ml.secretKey);
  assert.equal(sdk.verifySignature(4, dMsg, msgSig, ml.publicKey, adapters), true);
});

test('assertManifest accepts the compiled native SmartAccount manifest and rejects tampering', () => {
  sdk.assertManifest(manifestFixture);
  assert.equal(manifestFixture.extra.smartAccount.abiVersion, 1);
  assert.equal(manifestFixture.abi.methods.length, 27);
  assert.equal(manifestFixture.abi.events.length, 13);

  const tampered = structuredClone(manifestFixture);
  tampered.abi.methods.pop();
  assert.throws(() => sdk.assertManifest(tampered), /method count/);

  const badDigest = structuredClone(manifestFixture);
  badDigest.extra.smartAccount.profileParameterDigest = '00'.repeat(32);
  assert.throws(() => sdk.assertManifest(badDigest), /wrong manifest identity/);
});

test('discoverAccount verifies network identity, 9-element getProtocolInfo, 10-element getAccount, getKey SHA-256, and PQ status', async () => {
  const networkMagic = 860833102;
  const genesisHash = '0x' + 'aa'.repeat(32);
  const ml = ml_dsa65.keygen(new Uint8Array(32).fill(0x71));
  const p256Pk = p256.getPublicKey(new Uint8Array(32).fill(0x72));
  const mlKh = sdk.keyHash(4, ml.publicKey);
  const p256Kh = sdk.keyHash(1, p256Pk);
  const accountId = sdk.accountIdFromKeyHash(mlKh);
  const members = [mlKh, p256Kh].sort(sdk.compareBytes);

  const I = (v) => ({ type: 'Integer', value: String(v) });
  const B = (bytes) => ({ type: 'ByteString', value: Buffer.from(bytes).toString('base64') });
  const A = (...items) => ({ type: 'Array', value: items });
  const nil = { type: 'Any', value: null };
  let corruptKey = false;

  const rpc = async (method, [hash, op, args]) => {
    if (method === 'getversion') return { protocol: { network: networkMagic } };
    if (method === 'getblockhash') return genesisHash;
    if (method === 'getblockcount') return 120;
    if (method === 'getcontractstate') return { hash: sdk.CORE_HASH, manifest: manifestFixture };
    assert.equal(method, 'invokefunction');
    assert.equal(hash, sdk.CORE_HASH);
    switch (op) {
      case 'getProtocolInfo':
        return {
          state: 'HALT',
          stack: [A(
            I(1),
            I(networkMagic),
            B(Buffer.from(genesisHash.slice(2), 'hex').reverse()),
            B(sdk.fromDisplayHash160(sdk.CORE_HASH)),
            B(fromHex(sdk.PROFILE_DIGEST)),
            I(10),
            A(...profile.scheme.map((s) => A(I(s.id), I(s.launchStatus === 'Active' ? 1 : 0)))),
            I(100000),
            I(32768),
          )],
        };
      case 'getAccount':
        return {
          state: 'HALT',
          stack: [A(
            { type: 'Boolean', value: true },
            I(4),
            B(mlKh),
            I(1),
            I(3),
            I(2),
            I(2),
            A(...members.map(B)),
            A(B(new Uint8Array(32).fill(0x99)), I(500), I(40820), I(3), I(2), I(1), A(B(p256Kh))),
            I(1),
          )],
        };
      case 'getAccountAddress':
        return { state: 'HALT', stack: [B(sdk.proxyAddress(accountId))] };
      case 'getKey': {
        const reqHex = Buffer.from(args[0].value, 'base64').toString('hex');
        if (reqHex === hex(mlKh)) {
          const pk = corruptKey ? new Uint8Array(1952).fill(0xff) : ml.publicKey;
          return { state: 'HALT', stack: [A(I(4), B(pk))] };
        }
        if (reqHex === hex(p256Kh)) return { state: 'HALT', stack: [A(I(1), B(p256Pk))] };
        return { state: 'HALT', stack: [nil] };
      }
      case 'getSchemeInfo': {
        const id = Number(args[0].value);
        const s = profile.scheme.find((item) => item.id === id);
        if (!s) return { state: 'HALT', stack: [nil] };
        return {
          state: 'HALT',
          stack: [A(
            I(s.id),
            B(Buffer.from(s.name, 'utf8')),
            s.keyBytes === null ? nil : I(s.keyBytes),
            s.signatureBytes === null ? nil : I(s.signatureBytes),
            s.verificationCpuUnits === null ? nil : I(s.verificationCpuUnits),
            I(s.launchStatus === 'Active' ? 1 : 0),
          )],
        };
      }
      case 'getSessionKey':
        return {
          state: 'HALT',
          stack: [A(
            I(5000),
            B(sdk.fromDisplayHash160('0xd2a4cff31913016155e38e474a2c06d08be276cf')),
            I(3),
            I(2),
            I(sdk.SESSION_SCOPE_CALLED_BY_GUARD),
            I(100000000),
            I(1),
            B(new Uint8Array()),
          )],
        };
      case 'getTxSessionKey':
        return { state: 'HALT', stack: [B(mlKh)] };
      case 'getRecovery':
        return {
          state: 'HALT',
          stack: [A(
            I(2),
            I(1),
            A(...members.map(B)),
            A(B(new Uint8Array(32).fill(0x88)), I(4), B(mlKh), I(40820), I(81140), I(3), I(1)),
          )],
        };
      case 'verifyMessage':
        return { state: 'HALT', stack: [{ type: 'Boolean', value: true }] };
      default:
        assert.fail(`unexpected op: ${op}`);
    }
  };

  const chain = await sdk.discoverAccount(rpc, { networkMagic, genesisHash });
  assert.equal(chain.protocolVersion, 1);
  assert.equal(chain.height, 119);
  const tagged = sdk.encodeTaggedPublicKey(4, ml.publicKey);
  const rawHash = Uint8Array.from({ length: 32 }, (_, i) => i);
  const proxy = sdk.proxyAddress(accountId);
  const creation = {
    contract: sdk.CORE_HASH, eventname: 'AccountCreated',
    state: A(B(accountId), B(proxy), I(4), B(mlKh)),
  };
  const event = { trigger: 'Application', vmstate: 'HALT', notifications: [creation] };
  const receipt = { txid: sdk.toDisplayHash256(rawHash), executions: [event] };
  const opened = A({ type: 'Boolean', value: true }, I(4), B(mlKh), I(0), I(1), I(0), I(0), A(), nil, I(0));
  let logReads = 0;
  const confirm = async (log = receipt, state = opened, key = A(I(4), B(ml.publicKey)), intent) => {
    const wallet = await sdk.discoverAccount(async (method, params) => {
      if (method === 'getapplicationlog') {
        logReads++;
        assert.deepEqual(params, [receipt.txid, 'Application']);
        return log;
      }
      if (params[1] === 'getAccount') return { state: 'HALT', stack: [state] };
      if (params[1] === 'getKey') return { state: 'HALT', stack: [key] };
      return rpc(method, params);
    }, { networkMagic, genesisHash });
    if (intent) return wallet.confirmGasPayment(rawHash, intent);
    return wallet.confirmSingleKeyOpening(rawHash, tagged);
  };
  assert.deepEqual(await confirm(), {
    accountId, receivingAddress: proxy, schemeId: 4, keyHash: mlKh, epoch: 1n, rosterGen: 0n,
  });
  const logWith = (changes) => ({ ...receipt, executions: [{ ...event, ...changes }] });
  const other = { ...creation, state: A(B(proxy), B(accountId), I(4), B(mlKh)) };
  assert.deepEqual((await confirm(logWith({ notifications: [other, creation] }))).keyHash, mlKh);
  for (const bad of [
    null, { ...receipt, txid: genesisHash }, { ...receipt, executions: [] }, { ...receipt, executions: [event, event] },
    logWith({ trigger: 'Verification' }), logWith({ vmstate: 'FAULT' }), logWith({ notifications: null }),
    ...[[], [other], [creation, creation], [{ ...creation, eventname: 'KeyRegistered' }],
      [{ ...creation, contract: sdk.CRYPTOLIB_HASH }], [{ ...creation, state: A(B(accountId)) }],
      [{ ...creation, state: A(B(accountId), B(accountId), I(4), B(mlKh)) }],
      [{ ...creation, state: A(B(accountId), B(proxy), I(1), B(mlKh)) }],
      [{ ...creation, state: A(B(accountId), B(proxy), I(4), B(p256Kh)) }],
    ].map(notifications => logWith({ notifications })),
  ]) await assert.rejects(confirm(bad), /application|creation|AccountCreated|transaction|opening/i);
  for (const [index, item] of [[1, I(1)], [2, B(p256Kh)], [4, I(2)], [5, I(1)]]) {
    const changed = structuredClone(opened);
    changed.value[index] = item;
    await assert.rejects(confirm(receipt, changed), /custody|opening/);
  }
  await assert.rejects(confirm(receipt, opened, nil), /registered|opening/);
  const recipient = sdk.proxyAddress(new Uint8Array(20).fill(2));
  const gasTransfer = {
    contract: '0x' + require('@cityofzion/neon-js').CONST.NATIVE_CONTRACT_HASH.GasToken, eventname: 'Transfer',
    state: A(B(proxy), B(recipient), I(100)),
  };
  const pay = { initialPublicKey: tagged, recipient, amount: 100n };
  const checkPayment = (notifications, intent = pay, state = opened) =>
    confirm(logWith({ notifications }), state, undefined, intent);
  const paid = [creation, gasTransfer];
  logReads = 0;
  const combined = await checkPayment(paid);
  assert.equal(logReads, 1);
  assert.deepEqual(combined.opening.accountId, accountId);
  const later = { accountId, recipient, amount: 100n };
  const unrelated = { ...gasTransfer, state: A(B(recipient), B(proxy), I(1)) };
  assert.deepEqual(await checkPayment([unrelated, gasTransfer], later),
    { sender: proxy, recipient, amount: 100n, opening: null });
  await assert.rejects(checkPayment([gasTransfer]), /AccountCreated/);
  await assert.rejects(checkPayment(paid, pay, nil), /account|opening/i);
  for (const patch of [{ amount: 0n }, { amount: 99n }, { accountId }, { recipient: proxy },
    { initialPublicKey: undefined }, { recipient: new Uint8Array(20) }, { script: new Uint8Array() }]) {
    await assert.rejects(checkPayment(paid, { ...pay, ...patch }));
  }
  for (const changes of [[], [unrelated], [gasTransfer, gasTransfer],
    [{ ...gasTransfer, contract: sdk.CORE_HASH }], [{ ...gasTransfer, eventname: 'Mint' }],
    [{ ...gasTransfer, state: A(B(proxy), B(accountId), I(100)) }],
    [{ ...gasTransfer, state: A(B(proxy), B(recipient), I(1)) }, gasTransfer],
    [{ ...gasTransfer, state: A(B(proxy), B(recipient)) }]]) {
    await assert.rejects(checkPayment([creation, ...changes]), /Transfer|payment/);
  }
  await assert.rejects(confirm(logWith({ vmstate: 'FAULT' }), opened, undefined, later), /application/i);

  const scheduled = activation => async (method, params) => {
    const result = await rpc(method, params);
    if (params[1] === 'getProtocolInfo') {
      result.stack[0].value[5] = I(activation);
    }
    return result;
  };
  const trustSchedule = { networkMagic, genesisHash, activationHeight: 100 };
  assert.equal((await sdk.discoverAccount(scheduled(100), trustSchedule)).activationHeight, 100);
  await assert.rejects(sdk.discoverAccount(scheduled(-1), trustSchedule), /SmartAccount.*disabled/i);
  await assert.rejects(sdk.discoverAccount(scheduled(99), trustSchedule), /trusted activationHeight/);
  assert.equal(chain.storagePrice, 100000n);
  assert.equal(chain.schemeStatuses[4], 1);
  assert.equal(chain.schemeStatuses[7], 0);

  const slhInfo = await chain.getSchemeInfo(7);
  assert.equal(slhInfo.name, 'SLH-DSA-SHA2-128s-pure');
  assert.equal(slhInfo.verifyCpuUnits, 524288n);
  assert.equal(slhInfo.status, 0);

  const sessInfo = await chain.getSessionKey(accountId, mlKh);
  assert.equal(sessInfo.validUntilBlock, 5000);
  assert.equal(sessInfo.epoch, 3n);
  assert.equal(sessInfo.scopeMode, sdk.SESSION_SCOPE_CALLED_BY_GUARD);
  assert.equal(sessInfo.maxFeePerTx, 100000000n);
  assert.equal(sessInfo.sessionEpoch, 1n);
  assert.deepEqual(await chain.getTxSessionKey(accountId), mlKh);
  const recInfo = await chain.getRecovery(accountId);
  assert.equal(recInfo.guardianThresholdM, 2);
  assert.equal(recInfo.guardianGen, 1n);
  assert.equal(recInfo.pendingRecovery.readyHeight, 40820);
  assert.equal(await chain.verifyMessage(accountId, 'app.neo.org', new Uint8Array(32).fill(0x55), new Uint8Array([0, 1])), true);

  const { account, pqStatus } = await chain.getAccountWithPqStatus(accountId);
  assert.equal(account.mode, 1);
  assert.equal(account.sessionEpoch, 1n);
  assert.equal(account.pendingChange.readyHeight, 500);
  assert.equal(pqStatus.pqProtected, true);
  assert.equal(pqStatus.classicCount, 1);

  corruptKey = true;
  await assert.rejects(chain.getKey(mlKh), /does not match the requested keyHash/);
});

test('REQ-SA-GATE-001 Drill 3: spare-device seed re-derives ML-DSA-65 custody key and binds to known post-rotation proxyAddress', () => {
  const networkMagic = 860833102;
  const oldP256Sk = new Uint8Array(32).fill(0x21);
  const oldP256Pk = p256.getPublicKey(oldP256Sk);
  const oldKeyHash = sdk.keyHash(1, oldP256Pk);
  const accountId = sdk.accountIdFromKeyHash(oldKeyHash);
  const receivingAddress = sdk.proxyAddress(accountId);

  // Device A generates deterministic ML-DSA-65 seed, rotates epoch 1 -> 2, and exports backup record (no secrets).
  const spareSeed = new Uint8Array(32).fill(0x88);
  const deviceAMl = ml_dsa65.keygen(spareSeed);
  const rotatedKeyHash = sdk.keyHash(4, deviceAMl.publicKey);
  const rotDigest = sdk.rotateDigest(networkMagic, accountId, 1n, 0n, 4, rotatedKeyHash, 1000);
  assert.equal(rotDigest.length, 32);

  const backupRecord = sdk.createPostRotationBackupRecord({
    accountId,
    receivingAddress,
    schemeId: 4,
    keyHash: rotatedKeyHash,
    networkMagic,
    epoch: 2n,
  });
  assert.equal(backupRecord.schema, 'neo-sa-backup/v1');
  assert.equal(backupRecord.epoch, '2');

  // Spare Device B receives only spareSeed + backupRecord and reconstructs custody identity & signs epoch=2 tx.
  const deviceBMl = ml_dsa65.keygen(spareSeed);
  const derivedKeyHash = sdk.keyHash(4, deviceBMl.publicKey);
  const restoredAccountId = sdk.fromDisplayHash160(backupRecord.accountId);
  assert.equal(backupRecord.accountIdWireHex, hex(accountId));
  assert.equal(hex(derivedKeyHash), backupRecord.custodyKeyHash);
  assert.equal(sdk.toDisplayHash160(sdk.proxyAddress(restoredAccountId)), backupRecord.receivingAddress);
  assert.deepEqual(sdk.proxyAddress(restoredAccountId), receivingAddress);

  const txHash = new Uint8Array(32).fill(0xc3);
  const dTxEpoch2 = sdk.txDigest(networkMagic, restoredAccountId, BigInt(backupRecord.epoch), 0n, txHash);
  const mlSig = ml_dsa65.sign(dTxEpoch2, deviceBMl.secretKey);
  const adapters = { verifyMlDsa65: (sig, msg, pk) => ml_dsa65.verify(sig, msg, pk) };
  assert.equal(sdk.verifySignature(4, dTxEpoch2, mlSig, deviceBMl.publicKey, adapters), true);

  // Old ECDSA key cannot authorize under epoch=2, and ML-DSA-65 signature over stale epoch=1 fails epoch=2 check.
  const oldSigEpoch2 = p256.sign(dTxEpoch2, oldP256Sk, { prehash: false });
  assert.equal(sdk.verifySignature(1, dTxEpoch2, oldSigEpoch2, oldP256Pk), true); // cryptographically valid under scheme 1...
  assert.notEqual(hex(oldKeyHash), backupRecord.custodyKeyHash); // ...but rejected because custodyKeyHash bound in backupRecord/epoch 2 is ML-DSA-65.
  const dTxEpoch1 = sdk.txDigest(networkMagic, restoredAccountId, 1n, 0n, txHash);
  assert.equal(sdk.verifySignature(4, dTxEpoch2, ml_dsa65.sign(dTxEpoch1, deviceBMl.secretKey), deviceBMl.publicKey, adapters), false);
});

test('checkRosterExpressibility enforces exact proxy gas ceilings', () => {
  assert.equal(sdk.estimateProxyWitnessFee(1048576n, 300000n), 33423882n);

  // Roster expressibility at default F=300,000 vs elevated F=7,042,490
  const ml10 = sdk.checkRosterExpressibility(10, Array(10).fill(4), 300000n);
  assert.equal(ml10.expressible, true);
  assert.equal(ml10.maxInvocationBytes, 33096);
  assert.equal(ml10.maxGasDatoshi, 316539402n);

  const slh8 = sdk.checkRosterExpressibility(8, Array(10).fill(7), 300000n);
  assert.equal(slh8.expressible, true);
  assert.equal(slh8.maxInvocationBytes, 62854);
  assert.equal(slh8.maxGasDatoshi, 127795722n);

  const slh9 = sdk.checkRosterExpressibility(9, Array(10).fill(7), 300000n);
  assert.equal(slh9.expressible, false);
  assert.match(slh9.reason, /67072/);

  const slh8Elevated = sdk.checkRosterExpressibility(8, Array(10).fill(7), 7042490n);
  assert.equal(slh8Elevated.expressible, false);
  assert.equal(slh8Elevated.maxGasDatoshi, 3000000301n);
  assert.match(slh8Elevated.reason, /MaxVerificationGas/);

  // Session builders reject SmartAccount core hash and self proxyAddress
  assert.throws(
    () => sdk.grantSessionPayloadHash(new Uint8Array(32).fill(0x11), sdk.SESSION_SCOPE_CALLED_BY_GUARD, sdk.CORE_HASH, 1000, 1000000n, 500, 0n),
    /SmartAccount core/,
  );
  const accSelf = new Uint8Array(20).fill(0x22);
  const proxy = sdk.proxyAddress(accSelf);
  assert.throws(
    () => sdk.grantSessionDigest(860833102, accSelf, 1n, 0n, new Uint8Array(32).fill(0x11), sdk.SESSION_SCOPE_DIRECT_CONTRACT, proxy, 1000, 1000000n, 500, 0n),
    /proxyAddress/,
  );
  assert.throws(
    () => sdk.buildSessionSigner(proxy, sdk.SESSION_SCOPE_DIRECT_CONTRACT, sdk.CORE_HASH),
    /SmartAccount core/,
  );
  assert.throws(
    () => sdk.buildSessionSigner(proxy, sdk.SESSION_SCOPE_DIRECT_CONTRACT, proxy),
    /proxyAddress/,
  );
});

test('nep-pq-keystore TC-1/TC-2/TC-3 KATs and low-S / security guards enforce fail-closed wallet semantics', async () => {
  // TC-1 BIP39 + neo-pq-seed/v1 flat SHAKE256 derivation KATs
  const abandon12 = 'abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon about';
  assert.equal(
    hex(sdk.mnemonicToRootSeed(abandon12, 'TREZOR')),
    'c55257c360c07c72029aebc1b53c05ed0362ada38ead3e3e9efa3708e53495531f09a6987599d18264c1e1c92f2cf141630c7a3c4ab7c81b2f001698e7463b04',
  );
  const zoo24 = 'zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo vote';
  const rootSeed = sdk.mnemonicToRootSeed(zoo24, '');
  assert.equal(
    hex(rootSeed),
    'e28a37058c7f5112ec9e16a3437cf363a2572d70b6ceb3b6965447623d620f14d06bb321a26b33ec15fcd84a3b5ddfd5520e230c924c87aaa0d559749e044fef',
  );
  const xi03 = sdk.derivePqSeedXi(rootSeed, 3, 0, 0);
  const xi04 = sdk.derivePqSeedXi(rootSeed, 4, 0, 0);
  const xi06 = sdk.derivePqSeedXi(rootSeed, 6, 0, 0);
  const xi07 = sdk.derivePqSeedXi(rootSeed, 7, 0, 0);
  assert.equal(hex(xi03), 'a7a6c15ac481e1ae667e8dbd154b8103ad464a6ce8d066e765fb496cd7dce1fb');
  assert.equal(hex(xi04), '428a20b8daec6fd13d137668bbd6219a8d19b8b975d47a0bc4330e78161f78ab');
  assert.equal(hex(xi06), 'a2c3843c3e4330f4e34a099075d8e12b6709e86d594aaa9b5a7fe368607df1c6');
  assert.equal(hex(xi07), '7d4004224400e22f0c97a82183f10f4a9a462c8fc2f6c482f59b1a2637c77ef2');

  const mlFromXi = ml_dsa65.keygen(xi04);
  assert.equal(hex(mlFromXi.publicKey.subarray(0, 32)), '55a7128b697017918bdfc2430d8e5e292138abf0ea62c75f58938cafee5ae3d5');
  assert.equal(hex(sha256(mlFromXi.publicKey)), '5ae25477e0a9fcae12f3785c58298a26678961d7ca3cc5f5e9633b90c51e3c61');
  assert.equal(hex(sdk.computeCommitment(4, mlFromXi.publicKey)), '67b8303b3b2d6d36a3a7a7d3ab39c4e35e575b1432d841a4990fb9f84f773fc7');
  const kh04 = sdk.keyHash(4, mlFromXi.publicKey);
  const addr04 = sdk.toNeoAddress(sdk.proxyAddress(sdk.accountIdFromKeyHash(kh04)));
  assert.equal(addr04, vectors.layer2Vectors.pqSeedV1.mldsa65Xi04_0_0ProxyAddress);

  const slhSeed48 = sdk.expandSlhDsa128sSeed(xi07);
  const slhFromXi = slh_dsa_sha2_128s.keygen(slhSeed48);
  assert.equal(hex(slhFromXi.publicKey), '7952912b20e28324a404e7b198652dad6ed020dc88c065e8191a3aa40131a7bd');

  // TC-2 neo-pq-keystore v1 seed / sk / ref / watch-only round-trips + NEP-6 entry check
  const password = 'correct horse battery staple';
  const salt16 = Uint8Array.from({ length: 16 }, (_, i) => i);
  const nonce12 = Uint8Array.from({ length: 12 }, (_, i) => i);
  const seedKs = await sdk.encryptPqKeystore({
    schemeId: 4,
    mode: 'seed',
    secretBytes: xi04,
    password,
    salt16,
    nonce12,
    params: sdk.ARGON2ID_PROFILES.minimum,
    addressHint: addr04,
    meta: { publicKey: hex(mlFromXi.publicKey), keyHash: hex(kh04), accountId: sdk.toDisplayHash160(sdk.accountIdFromKeyHash(kh04)), label: 'ML-DSA-65' },
  });
  assert.equal(
    sdk.validateNep6PqAccountEntry({
      address: addr04,
      label: 'PQ Main',
      isDefault: true,
      lock: false,
      key: null,
      contract: null,
      extra: { scheme: 4, pqKeystore: seedKs },
    }),
    true,
  );
  const decSeed = await sdk.decryptPqKeystore(seedKs, password);
  assert.deepEqual(decSeed.secretBytes, xi04);

  // SmartAccount keystore binding + sk / ref mode
  const saAccId = sdk.accountIdFromKeyHash(kh04);
  const saAddr = sdk.toNeoAddress(sdk.proxyAddress(saAccId));
  const skKs = await sdk.encryptPqKeystore({
    schemeId: 4,
    mode: 'sk',
    secretBytes: mlFromXi.secretKey,
    password,
    salt16,
    nonce12,
    params: sdk.ARGON2ID_PROFILES.minimum,
    addressHint: saAddr,
    meta: {
      publicKey: hex(mlFromXi.publicKey),
      keyHash: hex(kh04),
      accountId: sdk.toDisplayHash160(saAccId),
      label: 'ML-DSA-65 SmartAccount',
    },
  });
  const refKs = sdk.createRefPqKeystore({ innerSkRecord: skKs, uri: 'keystore://local/mldsa-sk.json' });
  const decRef = await sdk.decryptPqKeystore(refKs, password, { referencedRecord: skKs });
  assert.deepEqual(decRef.secretBytes, mlFromXi.secretKey);

  // Watch-only KAT & RFC 9106 desktop profile validation (m=2097152, t=1, p=4 accepted!)
  assert.deepEqual(sdk.validateArgon2idParams(sdk.ARGON2ID_PROFILES.desktop), { m: 2097152, t: 1, p: 4 });
  const p256G = '036b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296';
  const woKs = sdk.createWatchOnlyPqKeystore({
    schemeId: 1,
    addressHint: vectors.layer2Vectors.pqSeedV1.watchOnlyP256ProxyAddress,
    meta: { publicKey: p256G, keyHash: hex(sdk.keyHash(1, fromHex(p256G))), accountId: sdk.toDisplayHash160(sdk.accountIdFromKeyHash(sdk.keyHash(1, fromHex(p256G)))), label: 'watch-only' },
  });
  assert.equal((await sdk.decryptPqKeystore(woKs)).mode, 'watch-only');

  // TC-3 Negative rejections: scheme 01/02/05 in neo-pq-seed/v1, Falcon seed mode, AAD tamper, NEP-2 6P, high-S ECDSA, non-32B verifySignature
  assert.throws(() => sdk.derivePqSeedXi(rootSeed, 1, 0, 0), /supports only PQ schemes/);
  assert.throws(() => sdk.derivePqSeedXi(rootSeed, 5, 0, 0), /supports only PQ schemes/);
  assert.equal(sdk.isPostQuantumScheme(5), false);
  await assert.rejects(
    sdk.encryptPqKeystore({ schemeId: 6, mode: 'seed', secretBytes: xi06, password, salt16, nonce12, params: sdk.ARGON2ID_PROFILES.minimum }),
    /Falcon-padded-512.*forbids seed-mode/,
  );
  const tamperedAad = structuredClone(seedKs);
  tamperedAad.kdf.params.t = 3;
  await assert.rejects(sdk.decryptPqKeystore(tamperedAad, password), /authentication failed/);
  assert.throws(() => sdk.assertNotNep2ForPq('6PYLHmDf6AjF4AsVtosmxHuPYeuyJL3SLuw7J1U8i7HxKAnYNsp61HYRfF', 4), /NEP-2/);
  assert.throws(() => sdk.validateArgon2idParams({ m: 19456, t: 1, p: 1 }), /below minimum security floor/);

  // Canonical low-S ECDSA enforcement & 32-byte message32 validation in verifySignature
  const ecSk = new Uint8Array(32).fill(0x19);
  const ecPk = p256.getPublicKey(ecSk);
  const digest = new Uint8Array(32).fill(0xab);
  const lowSig = p256.sign(digest, ecSk, { prehash: false });
  assert.equal(sdk.verifySignature(1, digest, lowSig, ecPk), true);
  assert.throws(() => sdk.verifySignature(1, new Uint8Array(31), lowSig, ecPk), /32 bytes/);
  const nP256 = 0xffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551n;
  const sLow = BigInt('0x' + hex(lowSig.subarray(32)));
  const sHighHex = (nP256 - sLow).toString(16).padStart(64, '0');
  const highSig = Uint8Array.from([...lowSig.subarray(0, 32), ...fromHex(sHighHex)]);
  assert.equal(sdk.verifySignature(1, digest, highSig, ecPk), false);
  const normalizedLow = sdk.normalizeLowSEcdsa(1, highSig);
  assert.deepEqual(normalizedLow, lowSig);
  assert.equal(sdk.verifySignature(1, digest, normalizedLow, ecPk), true);
  assert.throws(() => sdk.normalizeLowSEcdsa(1, new Uint8Array(64)), /\[1, n - 1\]/);
});

test('runtime exports match TypeScript value declarations 1:1', () => {
  const dtsPath = path.join(__dirname, '..', 'src', 'native', 'smartAccount.d.ts');
  const dtsText = fs.readFileSync(dtsPath, 'utf8');
  const declaredValues = new Set();
  for (const match of dtsText.matchAll(/^export\s+(?:const|function)\s+([A-Za-z0-9_]+)\b/gm)) {
    declaredValues.add(match[1]);
  }
  const runtimeKeys = new Set(Object.keys(sdk));
  const missingInDts = [...runtimeKeys].filter((k) => !declaredValues.has(k)).sort();
  const extraInDts = [...declaredValues].filter((k) => !runtimeKeys.has(k)).sort();
  assert.deepEqual(missingInDts, [], `runtime exports missing in smartAccount.d.ts: ${missingInDts.join(', ')}`);
  assert.deepEqual(extraInDts, [], `smartAccount.d.ts value declarations missing at runtime: ${extraInDts.join(', ')}`);
});

test('NeoVM integer encoding, 12 state-changing script builders, and login signingDigest', () => {
  assert.deepEqual(sdk.pushInt(-1), Uint8Array.of(0x0f));
  assert.deepEqual(sdk.pushInt(0), Uint8Array.of(0x10));
  assert.deepEqual(sdk.pushInt(16), Uint8Array.of(0x20));
  assert.deepEqual(sdk.pushInt(17), Uint8Array.of(0x00, 17));
  assert.deepEqual(sdk.pushInt(-128), Uint8Array.of(0x00, 0x80));
  assert.deepEqual(sdk.pushInt(40320), Uint8Array.of(0x02, 0x80, 0x9d, 0x00, 0x00));
  assert.deepEqual(sdk.pushInt(5000000n), Uint8Array.of(0x02, 0x40, 0x4b, 0x4c, 0x00));
  assert.throws(() => sdk.pushInt(1n << 255n), /256-bit NeoVM signed bounds/);

  const acc = new Uint8Array(20).fill(0x11);
  const target = new Uint8Array(20).fill(0x22);
  const khA = new Uint8Array(32).fill(0xbb);
  const khB = new Uint8Array(32).fill(0xaa);
  const rid = new Uint8Array(32).fill(0x33);
  const sig64 = new Uint8Array(64).fill(0x44);
  const proof = sdk.buildSingleProof(sig64, 1);

  // contractCallScript matches bootstrapPrefixScript byte-for-byte
  assert.deepEqual(
    sdk.contractCallScript(sdk.CORE_HASH, 'bootstrapAccount', [acc], 15),
    sdk.bootstrapPrefixScript(acc),
  );

  // All 12 state-changing builders produce valid SYSCALL System.Contract.Call scripts
  const gProof = sdk.buildThresholdProof([{ keyHash: khA, signature: sig64, schemeId: 1 }], [khA]);
  const scripts = [
    sdk.registerKeyScript(1, new Uint8Array(33).fill(0x02)),
    sdk.rotateCustodyScript(acc, 1, khA, 1000, proof, sig64),
    sdk.proposeThresholdScript(acc, 1000, 2, [khA, khB], proof),
    sdk.applyThresholdScript(acc),
    sdk.cancelThresholdScript(acc, rid, proof),
    sdk.grantSessionKeyScript(acc, khA, sdk.SESSION_SCOPE_CALLED_BY_GUARD, target, 2000, 5000000n, 1000, proof),
    sdk.revokeSessionKeyScript(acc, khA, 1000, proof),
    sdk.revokeAllSessionsScript(acc, 1000, proof),
    sdk.setGuardiansScript(acc, 1000, 2, [khA, khB], proof),
    sdk.initiateRecoveryScript(acc, 1, khA, 1000, gProof),
    sdk.cancelRecoveryScript(acc, rid, proof),
    sdk.finalizeRecoveryScript(acc),
  ];
  for (const s of scripts) {
    assert.ok(s instanceof Uint8Array && s.length > 30);
    assert.equal(hex(s.subarray(s.length - 5)), '41627d5b52');
  }

  // Canonical auto-sorting makes unsorted [khA, khB] identical to sorted [khB, khA]
  assert.deepEqual(
    sdk.proposeThresholdScript(acc, 1000, 2, [khA, khB], proof),
    sdk.proposeThresholdScript(acc, 1000, 2, [khB, khA], proof),
  );
  assert.deepEqual(
    sdk.setGuardiansScript(acc, 1000, 2, [khA, khB], proof),
    sdk.setGuardiansScript(acc, 1000, 2, [khB, khA], proof),
  );
  assert.throws(
    () => sdk.grantSessionKeyScript(acc, khA, sdk.SESSION_SCOPE_DIRECT_CONTRACT, sdk.CORE_HASH, 2000, 5000000n, 1000, proof),
    /MUST NOT equal SmartAccount core/,
  );

  // Case-insensitive 0X hex display parsing & login challenge signingDigest
  assert.deepEqual(
    sdk.fromDisplayHash160('0X398DC3F0227D7EFAC5533ED5CE9937390C158084'),
    sdk.fromDisplayHash160(sdk.CORE_HASH),
  );
  const challenge = sdk.buildOffchainLoginChallenge({
    networkMagic: 860833102,
    accountId: acc,
    epoch: 2n,
    rosterGen: 1n,
    domain: 'dapp.neo.org',
    nonce: 'nonce-42',
  });
  assert.deepEqual(
    challenge.signingDigest,
    sdk.messageDigest(860833102, acc, 2n, 1n, 'dapp.neo.org', challenge.challengeHash),
  );
});

test('pqKeystore hardening: BIP-39 wordlist & checksum, prototype pollution, surrogates, and CSPRNG defaults', async () => {
  // BIP-39 unknown word & bad SHA-256 checksum rejection
  assert.throws(
    () => sdk.mnemonicToRootSeed('notaword abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon about'),
    /unknown BIP39 English mnemonic word/,
  );
  assert.throws(
    () => sdk.mnemonicToRootSeed('abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon zoo'),
    /BIP39 mnemonic SHA-256 checksum mismatch/,
  );

  // Prototype pollution & unknown top-level/nested field rejection
  const pollutedJson = '{"magic":"neo-pq-keystore","version":1,"schemeId":4,"kdf":null,"cipher":null,"payload":null,"addressHint":"","meta":{"label":"ok"},"__proto__":{"polluted":true}}';
  assert.throws(() => sdk.validateKeystoreHeader(JSON.parse(pollutedJson)), /forbidden|unknown/);
  await assert.rejects(sdk.decryptPqKeystore(pollutedJson), /forbidden JSON key "__proto__"/);

  const extraKeyObj = {
    magic: 'neo-pq-keystore',
    version: 1,
    schemeId: 4,
    kdf: null,
    cipher: null,
    payload: null,
    addressHint: '',
    meta: { label: 'watch' },
    extraUnexpected: 123,
  };
  assert.throws(() => sdk.validateKeystoreHeader(extraKeyObj), /unknown field "extraUnexpected"/);

  // Lone UTF-16 surrogate rejection per RFC 8785 §3.2.2.2
  assert.throws(() => sdk.canonicalizeJcs({ bad: '\ud800' }), /lone UTF-16 surrogates/);

  // Default CSPRNG salt16/nonce12 generation & all-zero salt/nonce rejection
  const secret32 = new Uint8Array(32).fill(0x5a);
  const autoKs = await sdk.encryptPqKeystore({
    schemeId: 4,
    mode: 'seed',
    secretBytes: secret32,
    password: 'strong-passphrase-for-csprng-test',
    params: sdk.ARGON2ID_PROFILES.minimum,
  });
  const decAuto = await sdk.decryptPqKeystore(autoKs, 'strong-passphrase-for-csprng-test');
  assert.deepEqual(decAuto.secretBytes, secret32);

  await assert.rejects(
    sdk.encryptPqKeystore({
      schemeId: 4,
      mode: 'seed',
      secretBytes: secret32,
      password: 'strong-passphrase-for-csprng-test',
      salt16: new Uint8Array(16),
      nonce12: new Uint8Array(12).fill(1),
      params: sdk.ARGON2ID_PROFILES.minimum,
    }),
    /salt16 must not be all-zero/,
  );
  await assert.rejects(
    sdk.encryptPqKeystore({
      schemeId: 4,
      mode: 'seed',
      secretBytes: secret32,
      password: 'strong-passphrase-for-csprng-test',
      salt16: new Uint8Array(16).fill(1),
      nonce12: new Uint8Array(12),
      params: sdk.ARGON2ID_PROFILES.minimum,
    }),
    /nonce12 must not be all-zero/,
  );

  // BIP-39 entropyToMnemonic (12..24 words + default 24-word CSPRNG) & assessMnemonicEntropy (§3.1.2)
  assert.equal(
    sdk.entropyToMnemonic(new Uint8Array(16).fill(0x00)),
    'abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon about',
  );
  const fullOnes32 = new Uint8Array(32).fill(0xff);
  const zoo24 = sdk.entropyToMnemonic(fullOnes32);
  assert.equal(zoo24, 'zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo vote');
  const random24 = sdk.entropyToMnemonic();
  assert.equal(random24.split(' ').length, 24);
  assert.equal(sdk.mnemonicToRootSeed(random24).length, 64);

  const check12 = sdk.assessMnemonicEntropy('abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon about', 4);
  assert.equal(check12.meetsCategoryFloor, false);
  assert.equal(check12.entropyBits, 128);
  assert.match(check12.warning, /Category 3/);

  const check18 = sdk.assessMnemonicEntropy(sdk.entropyToMnemonic(new Uint8Array(24).fill(0x42)), 4);
  assert.equal(check18.meetsCategoryFloor, true);
  assert.equal(check18.recommended24Words, false);
  assert.match(check18.warning, /24-word/);

  const check24 = sdk.assessMnemonicEntropy(zoo24, 4);
  assert.equal(check24.meetsCategoryFloor, true);
  assert.equal(check24.recommended24Words, true);
  assert.equal(check24.warning, null);
});

test('nep-pq-hardware-signer TC-1/TC-2/TC-3: capability rules, ML-DSA-65 firmware KAT, clear signing, and 16-byte chunk framing', () => {
  const { sha256 } = require('@noble/hashes/sha2.js');
  const adapters = {
    verifyMlDsa65: (sig, msg, pk) => ml_dsa65.verify(sig, msg, pk),
  };

  // TC-1: Capability Matching, Unauthenticated Downgrade, & Rejection Matrix
  const midTierCap = {
    schemes: [1, 2, 4],
    maxWitnessBytes: 4096,
    maxInvocationBytes: 6144,
    maxPreimageBytes: 256,
    supportsStreamingHash: true,
    firmwarePqVerified: true,
  };
  const validCap = sdk.validateHardwareSignerCapability(midTierCap);
  assert.equal(validCap.valid, true);
  assert.equal(validCap.downgradedToClassic, false);
  assert.deepEqual(validCap.effectiveSchemes, [1, 2, 4]);

  assert.equal(sdk.assertHardwareSigningPreflight(midTierCap, { schemeId: 4, intent: 'bootstrap' }, { schemeStatuses: { 4: 1 } }).valid, true);
  assert.equal(sdk.assertHardwareSigningPreflight(midTierCap, { schemeId: 4, intent: 'spend' }, { schemeStatuses: { 4: 1 } }).valid, true);

  // Refused pre-flight: full 10-of-10 single-device witness (33,096 > 6,144), reserved live-chain status (0), or unauthenticated PQ session
  assert.throws(
    () => sdk.assertHardwareSigningPreflight(midTierCap, { schemeId: 4, invocationBytes: 33096 }),
    /maxInvocationBytes/,
  );
  assert.throws(
    () => sdk.assertHardwareSigningPreflight(midTierCap, { schemeId: 4 }, { schemeStatuses: { 4: 0 } }),
    /not Active/,
  );
  const downgraded = sdk.validateHardwareSignerCapability(midTierCap, { authenticated: false });
  assert.equal(downgraded.downgradedToClassic, true);
  assert.deepEqual(downgraded.effectiveSchemes, [1, 2]);
  assert.throws(
    () => sdk.assertHardwareSigningPreflight(midTierCap, { schemeId: 4 }, { authenticated: false }),
    /not permitted/,
  );

  // Invalid capabilities: scheme 05, UOV self-contradiction (66,680 > 6,144), or PQ without firmwarePqVerified
  assert.throws(
    () => sdk.validateHardwareSignerCapability({ ...midTierCap, schemes: [1, 5] }),
    /prohibited or unknown schemeId 5/,
  );
  assert.throws(
    () => sdk.validateHardwareSignerCapability({ ...midTierCap, schemes: [1, 3] }),
    /self-contradiction/,
  );
  assert.throws(
    () => sdk.validateHardwareSignerCapability({ ...midTierCap, firmwarePqVerified: false }),
    /firmwarePqVerified/,
  );

  // TC-2: Post-Quantum Firmware Verification KAT (ML-DSA-65 derived from xi(04, 0, 0))
  const zoo24 = 'zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo vote';
  const xi04 = sdk.derivePqSeedXi(sdk.mnemonicToRootSeed(zoo24, ''), 4, 0, 0);
  const vendorMl = ml_dsa65.keygen(xi04);
  assert.equal(hex(sha256(vendorMl.publicKey)), '5ae25477e0a9fcae12f3785c58298a26678961d7ca3cc5f5e9633b90c51e3c61');
  assert.equal(hex(sdk.computeCommitment(4, vendorMl.publicKey)), '67b8303b3b2d6d36a3a7a7d3ab39c4e35e575b1432d841a4990fb9f84f773fc7');
  const firmwareImageHash = fromHex('dae304547aa6c1dc5a8cc911c2072ba886cf41b73d4b16b045bd7afdf6026eab');
  const firmwareSig = ml_dsa65.sign(firmwareImageHash, vendorMl.secretKey, { extraEntropy: false });
  assert.equal(hex(sha256(firmwareSig)), 'a947944ea30549397fab7e7db39167c80dd2c62d2870f586cd149587d0359fd2');
  assert.equal(
    sdk.verifyHardwareFirmwareManifest({
      imageSha256: firmwareImageHash,
      version: 5,
      minAcceptedVersion: 5,
      pqVendorPublicKey: vendorMl.publicKey,
      pqSignature: firmwareSig,
      firmwarePqVerified: true,
    }, adapters),
    true,
  );
  const badFwSig = firmwareSig.slice();
  badFwSig[100] ^= 0x01;
  assert.equal(
    sdk.verifyHardwareFirmwareManifest({
      imageSha256: firmwareImageHash,
      version: 5,
      minAcceptedVersion: 5,
      pqVendorPublicKey: vendorMl.publicKey,
      pqSignature: badFwSig,
      firmwarePqVerified: true,
    }, adapters),
    false,
  );
  assert.throws(
    () => sdk.verifyHardwareFirmwareManifest({
      imageSha256: firmwareImageHash,
      version: 4,
      minAcceptedVersion: 5,
      pqVendorPublicKey: vendorMl.publicKey,
      pqSignature: firmwareSig,
    }, adapters),
    /rollback rejected/,
  );
  assert.throws(
    () => sdk.verifyHardwareFirmwareManifest({
      imageSha256: firmwareImageHash,
      version: 5,
      minAcceptedVersion: 5,
      firmwarePqVerified: true,
    }, adapters),
    /classic-only update rejected/,
  );

  // TC-3: Clear-Signing Domain Isolation across all 6 domains & 16-byte "SA" Chunk Reassembly
  assert.throws(() => sdk.buildClearSigningPacket({ domain: 'DsaTx', rawDigest: new Uint8Array(32) }), /prohibited/);

  const magic = vectors.fixtures.networkMagicMainnet;
  const accountId = fromHex(vectors.fixtures.sampleAccountIdWireHex);
  const sessDomain = vectors.signingDomains.DsaAdminGrantSession;
  const clearGrant = sdk.buildClearSigningPacket({
    domain: 'DsaAdmin',
    schemeId: 4,
    networkMagic: magic,
    accountId,
    epoch: 1n,
    rosterGen: 0n,
    actionTag: sdk.ACTION_GRANT_SESSION,
    sessionKeyHash: fromHex(sessDomain.sessionKeyHashHex),
    scopeMode: sessDomain.scopeMode,
    allowedContract: fromHex(sessDomain.allowedContractWireHex),
    validUntilBlock: sessDomain.validUntilBlock,
    maxFeePerTx: BigInt(sessDomain.maxFeePerTxDatoshi),
    expiryBlock: 1_234_567,
    sessionEpoch: BigInt(sessDomain.sessionEpoch),
  });
  assert.equal(clearGrant.preimageBytes, 105);
  assert.equal(hex(clearGrant.signingDigest), '517deebe314f21c55a671181c810b86c0dcb02c12df423d9d79cda00c472e69e');
  assert.equal(clearGrant.displayFields.actionName, 'GrantSession');

  const txHash = fromHex(vectors.fixtures.txHashWireHex);
  assert.equal(
    hex(sdk.buildClearSigningPacket({ domain: 'DsaTx', schemeId: 4, networkMagic: magic, accountId, epoch: 1n, rosterGen: 0n, rawTxHash: txHash }).signingDigest),
    vectors.signingDomains.DsaTx.digestHex,
  );
  assert.equal(
    hex(sdk.buildClearSigningPacket({
      domain: 'DsaGuardian',
      schemeId: 4,
      networkMagic: magic,
      accountId,
      epoch: 1n,
      guardianGen: 1n,
      newSchemeId: 7,
      newKeyHash: sdk.keyHash(7, new Uint8Array(32).fill(0x77)),
      expiryBlock: 1_234_567,
    }).signingDigest),
    vectors.signingDomains.DsaGuardianInitiateRecovery.ridHex,
  );
  const clearMessage = (appDomain) => sdk.buildClearSigningPacket({
    domain: 'DsaMsg', schemeId: 4, networkMagic: magic, accountId,
    epoch: 1n, rosterGen: 0n, appDomain, payloadHash: txHash,
  });
  const messageVector = vectors.signingDomains.DsaMsg;
  assert.equal(hex(clearMessage(messageVector.appDomain).signingDigest), messageVector.digestHex);
  const utf8 = new TextEncoder();
  const maxDomain = '\u{20000}'.repeat(64);
  for (const text of ['neo.\u{20000}', 'neo.\u{1f40b}', maxDomain]) {
    const encoded = utf8.encode(text);
    const expected = sdk.messageDigest(magic, accountId, 1n, 0n, encoded, txHash);
    for (const input of [text, encoded]) {
      const packet = clearMessage(input);
      assert.equal(packet.displayFields.appDomain, text);
      assert.deepEqual(packet.signingDigest, expected);
    }
  }
  assert.throws(() => clearMessage(maxDomain + 'a'), /1\.\.256 bytes/);
  for (const text of ['neo.\ud800', 'neo.\udc00']) {
    assert.throws(() => clearMessage(text), /lone UTF-16 surrogates/);
  }
  assert.throws(() => clearMessage(Uint8Array.of(0xed, 0xa0, 0x80)), TypeError);
  for (const text of ['neo.\n', 'neo.\u0085', 'neo.\u202e', 'neo.\u2067']) {
    for (const input of [text, utf8.encode(text)]) {
      assert.throws(() => clearMessage(input), /forbidden control or bidirectional override/);
    }
  }

  // Exact NEP §3.1 chunk counts across HID (48 B), APDU (239 B), BLE (228 B), QR (224 B)
  for (const [byteLen, expectedCounts] of [
    [5266, { HID: 110, APDU: 23, BLE: 24, QR: 24 }],
    [3313, { HID: 70, APDU: 14, BLE: 15, QR: 15 }],
    [7893, { HID: 165, APDU: 34, BLE: 35, QR: 36 }],
    [66576, { HID: 1387, APDU: 279, BLE: 292, QR: 298 }],
  ]) {
    const sample = Uint8Array.from({ length: byteLen }, (_, idx) => (idx * 31 + 7) & 0xff);
    const sampleHash = sha256(sample);
    for (const [transport, count] of Object.entries(expectedCounts)) {
      const frames = sdk.encodeHardwareFrames(sample, { transport, sessionId: 0x01020304 });
      assert.equal(frames.length, count);
      assert.equal(frames[0][0], 0x53); // 'S'
      assert.equal(frames[0][1], 0x41); // 'A'
      assert.ok(frames[0].length <= sdk.HARDWARE_TRANSPORTS[transport].maxFrameBytes);
      assert.deepEqual(sdk.decodeHardwareFrames(frames, sampleHash, { expectedSessionId: 0x01020304 }), sample);
    }
  }

  // Dropping or corrupting chunk #12 of 23 APDU chunks MUST fail closed
  const openingWitness = sdk.smartAccountInvocation(sdk.buildBootstrapProof(4, vendorMl.publicKey, firmwareSig));
  assert.equal(openingWitness.length, 5266);
  const openingHash = sha256(openingWitness);
  const apdu23 = sdk.encodeHardwareFrames(openingWitness, { transport: 'APDU', sessionId: 77 });
  assert.equal(apdu23.length, 23);
  assert.equal(apdu23[22].length, 16 + 8); // 22 * 239 + 8 = 5,266
  const dropped12 = apdu23.filter((_, idx) => idx !== 11);
  assert.throws(() => sdk.decodeHardwareFrames(dropped12, openingHash), /out-of-sequence/);
  const corrupted12 = apdu23.map((f, idx) => {
    if (idx !== 11) return f;
    const copy = f.slice();
    copy[20] ^= 0xff;
    return copy;
  });
  assert.throws(() => sdk.decodeHardwareFrames(corrupted12, openingHash), /SHA-256 checksum mismatch/);
});

test('invocation minimal-push parsers, registerKey fee estimator, spare-device rebinding, and off-chain login helpers', async () => {
  const ecSk = new Uint8Array(32).fill(0x29);
  const ecPk = p256.getPublicKey(ecSk);
  const dmsg = sdk.messageDigest(860833102, new Uint8Array(20).fill(1), 1n, 0n, 'dapp.neo.org', sha256(Buffer.from('hello-neo')));
  const ecSig = p256.sign(dmsg, ecSk, { prehash: false });

  const saBlob = sdk.buildSingleProof(ecSig, 1);
  const saInv = sdk.smartAccountInvocation(saBlob);
  const saParsed = sdk.parseSmartAccountInvocation(saInv);
  assert.equal(saParsed.tag, sdk.PROOF_TAG_SINGLE);
  assert.deepEqual(saParsed.proofBlob, saBlob);
  assert.throws(() => sdk.parseSmartAccountInvocation(Uint8Array.of(0x0d, 65, 0x00, ...saBlob)), /non-minimal PUSHDATA/);
  assert.throws(() => sdk.parseSmartAccountInvocation(Uint8Array.of(...saInv, 0x00)), /trailing bytes/);

  // 2. Exact (37 + 1 + len(pk)) * storagePrice registerKey fee quotes + script builder guards
  assert.throws(() => sdk.estimateRegisterKeyFee(4), /storagePrice is required/);
  assert.equal(sdk.estimateRegisterKeyFee(1, 100000n), 7100000n); // 71 B * 100,000 = 0.071 GAS
  assert.equal(sdk.estimateRegisterKeyFee(3, 100000n), 6661400000n); // 66,614 B * 100,000 = 66.614 GAS
  assert.equal(sdk.estimateRegisterKeyFee(4, 100000n), 199000000n); // 1,990 B * 100,000 = 1.990 GAS
  assert.equal(sdk.estimateRegisterKeyFee(6, 100000n), 93500000n); // 935 B * 100,000 = 0.935 GAS
  assert.equal(sdk.estimateRegisterKeyFee(7, 100000n), 7000000n); // 70 B * 100,000 = 0.070 GAS
  assert.throws(() => sdk.initiateRecoveryScript(new Uint8Array(20).fill(0x11), 5, new Uint8Array(32), 100, saBlob), /cannot be a recovery target/);
  const selfAcc = new Uint8Array(20).fill(0x31);
  assert.throws(
    () => sdk.grantSessionKeyScript(selfAcc, new Uint8Array(32).fill(1), sdk.SESSION_SCOPE_DIRECT_CONTRACT, sdk.proxyAddress(selfAcc), 200, 100000n, 100, saBlob),
    /proxyAddress/,
  );

  // 3. DiscoveredChain.quoteRegisterKeyFee, verifySpareDeviceRebinding (Drill 3), and verifyOffchainLogin (Drill 1)
  const networkMagic = 860833102;
  const genesisHash = '0x' + 'bb'.repeat(32);
  const ml = ml_dsa65.keygen(new Uint8Array(32).fill(0x61));
  const mlKh = sdk.keyHash(4, ml.publicKey);
  const origAccountId = sdk.accountIdFromKeyHash(sdk.keyHash(1, ecPk));
  const origProxy = sdk.proxyAddress(origAccountId);
  let keyAlreadyRegistered = false;

  const I = (v) => ({ type: 'Integer', value: String(v) });
  const B = (b) => ({ type: 'ByteString', value: Buffer.from(b).toString('base64') });
  const A = (...items) => ({ type: 'Array', value: items });
  const nil = { type: 'Any', value: null };

  const rpc = async (method, [, op, args]) => {
    if (method === 'getversion') return { protocol: { network: networkMagic } };
    if (method === 'getblockhash') return genesisHash;
    if (method === 'getblockcount') return 50;
    if (method === 'getcontractstate') return { hash: sdk.CORE_HASH, manifest: manifestFixture };
    if (op === 'getProtocolInfo') {
      return {
        state: 'HALT',
        stack: [A(
          I(1),
          I(networkMagic),
          B(Buffer.from(genesisHash.slice(2), 'hex').reverse()),
          B(sdk.fromDisplayHash160(sdk.CORE_HASH)),
          B(fromHex(sdk.PROFILE_DIGEST)),
          I(0),
          A(...profile.scheme.map((s) => A(I(s.id), I(s.launchStatus === 'Active' ? 1 : 0)))),
          I(100000),
          I(32768),
        )],
      };
    }
    if (op === 'getAccount') {
      return {
        state: 'HALT',
        stack: [A({ type: 'Boolean', value: true }, I(4), B(mlKh), I(0), I(2), I(0), I(0), A(), nil, I(0))],
      };
    }
    if (op === 'getAccountAddress') return { state: 'HALT', stack: [B(origProxy)] };
    if (op === 'getRecovery') return { state: 'HALT', stack: [nil] };
    if (op === 'getKey') {
      const reqHex = Buffer.from(args[0].value, 'base64').toString('hex');
      if (reqHex === hex(mlKh) && keyAlreadyRegistered) {
        return { state: 'HALT', stack: [A(I(4), B(ml.publicKey))] };
      }
      return { state: 'HALT', stack: [nil] };
    }
    if (op === 'verifyMessage') return { state: 'HALT', stack: [{ type: 'Boolean', value: true }] };
    assert.fail(`unexpected op: ${op}`);
  };

  const chain = await sdk.discoverAccount(rpc, { networkMagic, genesisHash });
  // Opening a deterministic origin checks the empty state with the same
  // decoder used later for a rotated account. A registration quote can be
  // requested before disclosing a public key to the RPC endpoint.
  const beforeRegistration = async (method, args) => {
    if (args[1] === 'getAccount') {
      return { state: 'HALT', stack: [A({ type: 'Boolean', value: false }, I(0), B([]), I(0), I(0), I(0), I(0), A(), nil, I(0))] };
    }
    if (args[1] === 'getSchemeInfo') return { state: 'HALT', stack: [nil] };
    if (args[1] === 'verifyByKeyHash') return { state: 'HALT', stack: [{ type: 'Boolean', value: false }] };
    return rpc(method, args);
  };
  const unopened = await sdk.discoverAccount(beforeRegistration, { networkMagic, genesisHash });
  const absent = await unopened.getAccount(origAccountId);
  assert.equal(absent.exists, false);
  assert.equal(absent.epoch, 0n);
  assert.equal((await unopened.quoteRegisterKeyFee(4)).storageFeeDatoshi, 199000000n);
  assert.equal((await unopened.discoverScheme(4))[4].keyBytes, 1952);
  await assert.rejects(unopened.discoverScheme(111));
  assert.equal(await unopened.verifyByKeyHash(mlKh, mlKh, new Uint8Array(3309)), false);
  await assert.rejects(unopened.verifyByKeyHash(mlKh, mlKh, new Uint8Array()), /non-empty/);
  const login = { accountId: origAccountId, expectedNetworkMagic: networkMagic, expectedEpoch: 2n, expectedRosterGen: 0n };
  assert.match((await sdk.verifyOffchainLogin(unopened, login)).reason, /exist/);
  assert.match((await sdk.verifyOffchainLogin(chain, { ...login, expectedNetworkMagic: 0 })).reason, /Network magic/);
  assert.match((await sdk.verifyOffchainLogin(chain, { ...login, expectedRosterGen: 1n })).reason, /rosterGen/);
  const firstQuote = await chain.quoteRegisterKeyFee(4, ml.publicKey);
  assert.equal(firstQuote.alreadyRegistered, false);
  assert.equal(firstQuote.storageBytes, 1990);
  assert.equal(firstQuote.storageFeeDatoshi, 199000000n);

  keyAlreadyRegistered = true;
  const secondQuote = await chain.quoteRegisterKeyFee(4, ml.publicKey);
  assert.equal(secondQuote.alreadyRegistered, true);
  assert.equal(secondQuote.storageFeeDatoshi, 0n);

  const rebound = await sdk.verifySpareDeviceRebinding(chain, {
    accountId: origAccountId,
    candidateSchemeId: 4,
    candidatePublicKey: ml.publicKey,
    expectedReceivingAddress: origProxy,
  });
  assert.equal(rebound.bound, true);
  assert.equal(rebound.role, 'single-custody');
  assert.equal(rebound.epoch, 2n);

  // Old P-256 key fails spare-device rebinding after rotation to ML-DSA-65!
  await assert.rejects(
    sdk.verifySpareDeviceRebinding(chain, {
      accountId: origAccountId,
      candidateSchemeId: 1,
      candidatePublicKey: ecPk,
      expectedReceivingAddress: origProxy,
    }),
    /not registered|does not control/,
  );

  // Off-chain login verification rejects stale epoch=1 token and accepts live epoch=2 token
  const staleLogin = await sdk.verifyOffchainLogin(chain, {
    accountId: origAccountId,
    appDomain: 'vault.neo.org',
    payloadHash: new Uint8Array(32).fill(0x77),
    proof: saBlob,
    expectedEpoch: 1n,
    expectedRosterGen: 0n,
  });
  assert.equal(staleLogin.verified, false);
  assert.match(staleLogin.reason, /Stale authority epoch/);

  const liveLogin = await sdk.verifyOffchainLogin(chain, {
    accountId: origAccountId,
    appDomain: 'vault.neo.org',
    payloadHash: new Uint8Array(32).fill(0x77),
    proof: saBlob,
    expectedEpoch: 2n,
    expectedRosterGen: 0n,
  });
  assert.equal(liveLogin.verified, true);
});

test('scheme 0x01..0xFF agility: PUSHINT8/PUSHINT16, custom registry, keystore, dynamic RPC discovery & multi-scheme firmware', async () => {
  const custom18 = {
    id: 0x12,
    name: 'ML-DSA-87-pure-sim',
    family: 'Lattice',
    isPostQuantum: true,
    keyBytes: 64,
    signatureBytes: 96,
    verificationCpuUnits: 393216n,
    launchStatus: 'Active',
    secretKeyBytes: 96,
    classicalSecurityBits: 256,
  };
  const custom128 = {
    id: 0x80,
    name: 'SLH-DSA-256s-sim',
    family: 'Hash',
    isPostQuantum: true,
    keyBytes: 64,
    signatureBytes: 128,
    verificationCpuUnits: 524288n,
    launchStatus: 'Reserved',
  };
  const registry = sdk.createSchemeRegistry([custom18, custom128]);
  assert.equal(sdk.isPostQuantumScheme(0x12, registry), true);
  assert.equal(sdk.isPostQuantumScheme(0x80, registry), true);
  assert.equal(sdk.isPostQuantumScheme(5, registry), false);
  assert.throws(() => sdk.createSchemeRegistry([{ id: 5, name: 'bad', family: 'Lattice', keyBytes: 32, signatureBytes: 32, verificationCpuUnits: 1n }]));

  assert.deepEqual(Array.from(sdk.pushSchemeId(4)), [0x14]);
  assert.deepEqual(Array.from(sdk.pushSchemeId(18)), [0x00, 0x12]);
  assert.deepEqual(Array.from(sdk.pushSchemeId(128)), [0x01, 0x80, 0x00]);

  const pk18 = new Uint8Array(64).fill(0x18);
  const sig18 = new Uint8Array(96).fill(0x81);
  const proof18 = sdk.buildBootstrapProof(18, pk18, sig18, { schemes: registry });
  const inv18 = sdk.smartAccountInvocation(proof18);
  assert.equal(proof18[1], 18);
  assert.deepEqual(sdk.parseSmartAccountInvocation(inv18).proofBlob, proof18);
  assert.throws(() => sdk.parseSmartAccountInvocation(Uint8Array.of(0x0d, proof18.length, 0, ...proof18)), /non-minimal/);

  // Keystore supports future PQ schemeId 18 (neo-pq-seed/v1 + Argon2id + AES-256-GCM)
  const mnemonic24 = sdk.entropyToMnemonic(new Uint8Array(32).fill(0x42));
  const rootSeed = sdk.mnemonicToRootSeed(mnemonic24);
  const xi18 = sdk.derivePqSeedXi(rootSeed, 18, 0, 0, { schemes: registry });
  assert.equal(xi18.length, 32);
  const kh18 = sdk.createSmartAccountCrypto({
    sha256: require('@noble/hashes/sha2.js').sha256,
    ripemd160: require('@noble/hashes/legacy.js').ripemd160,
    schemes: registry,
    verifiers: {
      18: (sig, msg, pk) => sig.length === 96 && msg.length === 32 && pk.length === 64,
    },
  }).keyHash(18, pk18);
  const ksCrypto = sdk.createPqKeystoreCrypto({
    sha256: require('@noble/hashes/sha2.js').sha256,
    ripemd160: require('@noble/hashes/legacy.js').ripemd160,
    shake256: (d, dkLen) => require('@noble/hashes/sha3.js').shake256(d, { dkLen }),
    pbkdf2Sha512: (pw, salt, c, dkLen) => require('@noble/hashes/pbkdf2.js').pbkdf2(require('@noble/hashes/sha2.js').sha512, pw, salt, { c, dkLen }),
    argon2id: (pw, salt, { m, t, p }) => require('@noble/hashes/argon2.js').argon2id(pw, salt, { t, m, p, dkLen: 32 }),
    schemes: registry,
  });
  const enc18 = await ksCrypto.encryptPqKeystore({
    schemeId: 18,
    mode: 'seed',
    secretBytes: xi18,
    password: 'agility-passphrase',
    salt16: new Uint8Array(16).fill(0x21),
    nonce12: new Uint8Array(12).fill(0x22),
    params: sdk.ARGON2ID_PROFILES.minimum,
    addressHint: '',
    meta: { publicKey: hex(pk18), keyHash: hex(kh18) },
  });
  const decKs18 = await ksCrypto.decryptPqKeystore(enc18, 'agility-passphrase');
  assert.equal(decKs18.schemeId, 18);
  assert.deepEqual(decKs18.secretBytes, xi18);

  // Dynamic getProtocolInfo with 10 schemes + on-demand getSchemeInfo(18) discovery
  const networkMagic = 860833102;
  const genesisHash = '0x' + '11'.repeat(32);
  const genWire = fromHex('11'.repeat(32)).reverse();
  const B = (bytes) => ({ type: 'ByteString', value: Buffer.from(bytes).toString('base64') });
  const I = (n) => ({ type: 'Integer', value: String(n) });
  const A = (...items) => ({ type: 'Array', value: items });
  const rpc8 = async (method, params) => {
    if (method === 'getversion') return { protocol: { network: networkMagic } };
    if (method === 'getblockhash') return genesisHash;
    if (method === 'getblockcount') return 10;
    if (method === 'getcontractstate') return { hash: sdk.CORE_HASH, manifest: manifestFixture };
    const [, op, args] = params;
    if (op === 'getProtocolInfo') {
      return {
        state: 'HALT',
        stack: [A(
          I(1),
          I(networkMagic),
          B(genWire),
          B(sdk.fromDisplayHash160(sdk.CORE_HASH)),
          B(fromHex(sdk.PROFILE_DIGEST)),
          I(0),
          A(...profile.scheme.map((s) => A(I(s.id), I(s.launchStatus === 'Active' ? 1 : 0))), A(I(18), I(1))),
          I(100000),
          I(32768),
        )],
      };
    }
    if (op === 'getSchemeInfo' && Number(args[0].value) === 18) {
      return {
        state: 'HALT',
        stack: [A(I(18), B(Buffer.from('ML-DSA-87-pure-sim')), I(64), I(96), I(393216), I(1))],
      };
    }
    if (op === 'getKey') return { state: 'HALT', stack: [{ type: 'Any' }] };
    assert.fail(`unexpected op: ${op}`);
  };
  const chain8 = await sdk.discoverAccount(rpc8, { networkMagic, genesisHash });
  assert.equal(chain8.schemeStatuses[18], 1);
  await chain8.hydrateActiveSchemes();
  assert.equal(chain8.schemes()[18].name, 'ML-DSA-87-pure-sim');
  const quote18 = await chain8.quoteRegisterKeyFee(18, pk18);
  assert.equal(quote18.storageBytes, 38 + 64);

  // Multi-scheme PQ firmware manifest + hybrid Lattice + future scheme 18 co-signature
  const imgHash = new Uint8Array(32).fill(0x55);
  const mlKp = ml_dsa65.keygen(new Uint8Array(32).fill(0x61));
  const mlSig = ml_dsa65.sign(imgHash, mlKp.secretKey);
  const agCrypto = sdk.createSmartAccountCrypto({
    sha256: require('@noble/hashes/sha2.js').sha256,
    ripemd160: require('@noble/hashes/legacy.js').ripemd160,
    verifyMlDsa65: (sig, msg, pk) => ml_dsa65.verify(sig, msg, pk),
    schemes: registry,
    verifiers: {
      18: (sig, msg, pk) => sig[0] === 0x81 && pk.length === 64 && msg.length === 32,
    },
  });
  assert.equal(agCrypto.verifyHardwareFirmwareManifest({
    imageSha256: imgHash,
    version: 2,
    minAcceptedVersion: 1,
    pqSchemeId: 18,
    pqVendorPublicKey: pk18,
    pqSignature: sig18,
    coSignatures: [{ schemeId: 4, vendorPublicKey: mlKp.publicKey, signature: mlSig }],
  }), true);
});

test('Neo N3 AA builders: narrowed WitnessRules AI-agent sessions, atomic multi-call DROP batch, Signers[0] sponsorship', () => {
  const accountId = new Uint8Array(20).fill(0x41);
  const proxy = sdk.proxyScript(accountId);
  assert.equal(proxy.length, 60);
  const guardHash = '0x1111111111111111111111111111111111111111';
  const gasHash = '0xd2a4cff31913016155e38e474a2c06d08be276cf';
  const neoHash = '0xef4073a0f2b305a38ec4050e4d3d28bc40ea63f5';
  const proxyDisplay = sdk.toDisplayHash160(sdk.proxyAddress(accountId));

  // Mode 1 default preserves exact CustomContracts
  const m1Default = sdk.buildSessionSigner(proxyDisplay, 1, gasHash);
  assert.equal(m1Default.scopes, 'CustomContracts');
  assert.equal(sdk.validateSessionSignerScope(m1Default, 1, gasHash), true);

  // Mode 1 narrowed with CalledByEntry + Group (and off-curve P-256 point rejected)
  const p256Gen = '036b17d1f2e12c4247f8bce6e563a440f277037d812deb33a0f4a13945d898c296';
  const m1Narrow = sdk.buildSessionSigner(proxyDisplay, 1, gasHash, {
    entryOnly: true,
    restrictGroups: [p256Gen],
  });
  assert.throws(
    () => sdk.buildSessionSigner(proxyDisplay, 1, gasHash, { restrictGroups: ['02' + 'aa'.repeat(32)] }),
    /not a valid point on the secp256r1 curve/,
  );
  assert.equal(m1Narrow.scopes, 'WitnessRules');
  assert.equal(m1Narrow.rules[0].condition.type, 'And');
  assert.equal(sdk.validateSessionSignerScope(m1Narrow, 1, gasHash), true);

  // Mode 2 narrowed with Deny(NEO) + Allow(And(CalledByContract(guard), Or(ScriptHash(GAS), ScriptHash(guard))))
  const m2Narrow = sdk.buildSessionSigner(proxyDisplay, 2, guardHash, {
    denyContracts: [neoHash],
    restrictContracts: [gasHash, guardHash],
  });
  assert.equal(m2Narrow.scopes, 'WitnessRules');
  assert.equal(m2Narrow.rules[0].action, 'Deny');
  assert.equal(m2Narrow.rules[1].action, 'Allow');
  assert.equal(sdk.validateSessionSignerScope(m2Narrow, 2, guardHash), true);

  // Unsound WitnessRules fail-closed rejection (Boolean true, weakened Or, wrong condition type, excess depth)
  assert.throws(() => sdk.validateSessionSignerScope({
    account: proxyDisplay,
    scopes: 'WitnessRules',
    rules: [{ action: 'Allow', condition: { type: 'Boolean', expression: true } }],
  }, 2, guardHash));
  assert.throws(() => sdk.validateSessionSignerScope({
    account: proxyDisplay,
    scopes: 'WitnessRules',
    rules: [{
      action: 'Allow',
      condition: {
        type: 'Or',
        expressions: [
          { type: 'CalledByContract', hash: guardHash },
          { type: 'CalledByEntry' },
        ],
      },
    }],
  }, 2, guardHash));
  assert.throws(() => sdk.validateSessionSignerScope({
    account: proxyDisplay,
    scopes: 'WitnessRules',
    rules: [{
      action: 'Allow',
      condition: {
        type: 'And',
        expressions: [{
          type: 'And',
          expressions: [{
            type: 'Or',
            expressions: [{ type: 'CalledByContract', hash: guardHash }],
          }],
        }],
      },
    }],
  }, 2, guardHash), /boundary/);

  // Signers[0] sponsorship builder rejects non-None payer or duplicate account
  const sponsorHash = '0x2222222222222222222222222222222222222222';
  const signers = sdk.buildSponsoredSigners(sponsorHash, [m2Narrow]);
  assert.equal(signers.length, 2);
  assert.deepEqual(signers[0], { account: sponsorHash, scopes: 'None' });
  assert.throws(() => sdk.buildSponsoredSigners({ account: sponsorHash, scopes: 'CalledByEntry' }, [m2Narrow]), /None/);
  assert.throws(() => sdk.buildSponsoredSigners(proxyDisplay, [m2Narrow]), /duplicate/);

  // Atomic multi-call batch builder with bootstrapAccountId prefix + OpCode.DROP (0x45)
  const batch = sdk.batchContractCallsScript([
    { contractHash: gasHash, method: 'transfer', args: [sdk.proxyAddress(accountId), sdk.fromDisplayHash160(sponsorHash), 1000n, null], callFlags: 15, dropResult: true },
    { contractHash: guardHash, method: 'spend', args: [sdk.proxyAddress(accountId)], callFlags: 15 },
  ], { bootstrapAccountId: accountId });
  assert.deepEqual(Array.from(batch.subarray(0, 70)), Array.from(sdk.bootstrapPrefixScript(accountId)));
  assert.ok(batch.includes(0x45), 'expected DROP opcode between non-void batched calls');
});

test('Step 4 security & parity hardenings: Witness-First authProof=[], keystore ref/Base58Check, fail-closed PQ & Node 24 PQC', async () => {
  const { ml_dsa65 } = require('@noble/post-quantum/ml-dsa.js');
  const { slh_dsa_sha2_128s } = require('@noble/post-quantum/slh-dsa.js');
  const { sha256 } = require('@noble/hashes/sha2.js');

  const acc = new Uint8Array(20).fill(0x21);
  const khA = new Uint8Array(32).fill(0x11);
  const khB = new Uint8Array(32).fill(0x22);
  const target = new Uint8Array(20).fill(0x33);
  const rid = new Uint8Array(32).fill(0x44);
  const sig64 = new Uint8Array(64).fill(0x55);
  const empty = new Uint8Array(0);

  // Witness-First empty authProof across all 8 DsaAdmin builders (both [] and omitted)
  const adminEmptyScripts = [
    sdk.rotateCustodyScript(acc, 1, khA, 100, empty, sig64),
    sdk.rotateCustodyScript(acc, 1, khA, 100, undefined, sig64),
    sdk.proposeThresholdScript(acc, 100, 1, [khA], empty),
    sdk.proposeThresholdScript(acc, 100, 1, [khA]),
    sdk.cancelThresholdScript(acc, rid, empty),
    sdk.cancelThresholdScript(acc, rid),
    sdk.grantSessionKeyScript(acc, khA, sdk.SESSION_SCOPE_DIRECT_CONTRACT, target, 200, 1000n, 100, empty),
    sdk.grantSessionKeyScript(acc, khA, sdk.SESSION_SCOPE_DIRECT_CONTRACT, target, 200, 1000n, 100),
    sdk.revokeSessionKeyScript(acc, khA, 100, empty),
    sdk.revokeSessionKeyScript(acc, khA, 100),
    sdk.revokeAllSessionsScript(acc, 100, empty),
    sdk.revokeAllSessionsScript(acc, 100),
    sdk.setGuardiansScript(acc, 100, 1, [khA], empty),
    sdk.setGuardiansScript(acc, 100, 1, [khA]),
    sdk.cancelRecoveryScript(acc, rid, empty),
    sdk.cancelRecoveryScript(acc, rid),
  ];
  for (const s of adminEmptyScripts) {
    assert.equal(hex(s.subarray(s.length - 5)), '41627d5b52');
  }
  const sessionProof = sdk.buildSessionProof(khA, sig64, 1);
  assert.throws(() => sdk.rotateCustodyScript(acc, 1, khA, 100, sessionProof, sig64), /0x00 or 0x02/);
  assert.throws(() => sdk.grantSessionKeyScript(acc, khA, sdk.SESSION_SCOPE_DIRECT_CONTRACT, target, 0, 1000n, 100, empty), /validUntilBlock must be >= 1/);
  assert.throws(() => sdk.initiateRecoveryScript(acc, 1, khA, 100, sdk.buildSingleProof(sig64, 1)), /0x02/);

  // CryptoLib.verifyByKeyHash builder + batchContractCallsScript > 65536 B ceiling
  assert.equal(sdk.CRYPTOLIB_HASH, '0x726cb6e0cd8628a1350a611384688911ab75f51b');
  const verifyScript = sdk.verifyByKeyHashScript({ messageHash: rid, keyHash: khA, signature: sig64 });
  assert.equal(hex(verifyScript.subarray(verifyScript.length - 5)), '41627d5b52');
  const largeArg = new Uint8Array(70000).fill(0x7a);
  const bigBatch = sdk.batchContractCallsScript([{ contractHash: target, method: 'blob', args: [largeArg], dropResult: true }]);
  assert.ok(bigBatch.length > 65536 && bigBatch.length <= sdk.TRANSACTION_MAX_BYTES);

  // PUSHDATA4 positive large length (> 0x010000 in 32-bit safe unsigned arithmetic)
  const bigSchemeReg = sdk.createSchemeRegistry([{
    id: 0x30,
    name: 'Test-Large-PQ',
    family: 'Lattice',
    keyBytes: 66000,
    signatureBytes: 64,
    verificationCpuUnits: 65536n,
    launchStatus: 'Active',
  }]);
  const bigProof = sdk.buildBootstrapProof(0x30, new Uint8Array(66000).fill(0x12), new Uint8Array(64).fill(1), { schemes: bigSchemeReg });
  assert.deepEqual(sdk.parseSmartAccountInvocation(sdk.smartAccountInvocation(bigProof)).proofBlob, bigProof);

  // Zero hash inside Deny rule + deep-frozen extraRules immutability
  const proxyDisp = sdk.toDisplayHash160(sdk.proxyAddress(acc));
  const extraCond = { type: 'CalledByContract', hash: '0x0000000000000000000000000000000000000000' };
  const extraRule = { action: 'Deny', condition: extraCond };
  const frozenSigner = sdk.buildSessionSigner(proxyDisp, 1, '0xd2a4cff31913016155e38e474a2c06d08be276cf', { extraRules: [extraRule] });
  extraCond.type = 'Boolean';
  assert.equal(frozenSigner.rules[1].condition.type, 'CalledByContract');
  assert.throws(() => { 'use strict'; frozenSigner.rules[1].action = 'Allow'; }, TypeError);
  assert.equal(frozenSigner.rules[1].action, 'Deny');

  // pqKeystore hardenings: ref-mode meta identity pinning, keyBytes === null, base64UrlDecode bounds, Base58Check
  const mlSeed = new Uint8Array(32).fill(0x91);
  const mlPair = ml_dsa65.keygen(mlSeed);
  const mlKh = sdk.keyHash(4, mlPair.publicKey);
  const saId = sdk.accountIdFromKeyHash(mlKh);
  const saAddr = sdk.toNeoAddress(sdk.proxyAddress(saId));
  const skRecord = await sdk.encryptPqKeystore({
    schemeId: 4,
    mode: 'sk',
    secretBytes: mlPair.secretKey,
    password: 'strong-passphrase-step4',
    params: sdk.ARGON2ID_PROFILES.minimum,
    addressHint: saAddr,
    meta: { publicKey: hex(mlPair.publicKey), keyHash: hex(mlKh), accountId: sdk.toDisplayHash160(saId), label: 'inner' },
  });
  assert.throws(
    () => sdk.createRefPqKeystore({
      innerSkRecord: skRecord,
      uri: 'keystore://local/inner.json',
      meta: { keyHash: '00'.repeat(32) },
    }),
    /meta\.keyHash must match/,
  );
  const badAddr = saAddr.slice(0, -1) + (saAddr.endsWith('1') ? '2' : '1');
  assert.throws(
    () => sdk.validateNep6PqAccountEntry({ address: badAddr, extra: { scheme: 4, pqKeystore: { ...skRecord, addressHint: badAddr } } }),
    /Base58Check checksum mismatch/,
  );
  assert.throws(() => sdk.base64UrlDecode('A'.repeat(30), 'salt', 22), /exceeds maximum encoded length/);
  const nullRegistry = sdk.createSchemeRegistry([{ id: 0x31, name: 'Placeholder', family: 'PostQuantum', keyBytes: null, signatureBytes: null, verificationCpuUnits: null, launchStatus: 'Reserved' }]);
  assert.throws(() => sdk.validateKeystoreHeader({ ...skRecord, schemeId: 0x31 }, { schemes: nullRegistry }), /unbacked/);

  // Fail-closed checkPqQuorumCompleteness for Reserved scheme 07 without Active status
  const reservedStatus = sdk.checkPqQuorumCompleteness({ exists: true, custodySchemeId: 7, mode: 0 }, {});
  assert.equal(reservedStatus.pqProtected, false);

  // Clear-signing bidi spoof rejection + hardware frame trailing chunk invariant + firmware trustedVendorKeys & incomplete tuple
  assert.throws(
    () => sdk.buildClearSigningPacket({
        domain: 'DsaMsg', accountId: new Uint8Array(20).fill(1), epoch: 1n, rosterGen: 0n,
      schemeId: 4,
      networkMagic: 860833102,
        appDomain: 'evil\u202Eapp',
        payloadHash: new Uint8Array(32),
    }),
    /bidirectional override/,
  );
  const reasm = sdk.createHardwareFrameReassembler({ expectedSha256: sha256(new Uint8Array([1, 2, 3, 4])), expectedSessionId: 1 });
  const badFrame = new Uint8Array(18);
  badFrame[0] = 0x53; badFrame[1] = 0x41;
  const view = new DataView(badFrame.buffer);
  view.setUint32(2, 1, false);
  view.setUint32(6, 4, false);
  view.setUint16(10, 2, false);
  view.setUint16(12, 0, false);
  view.setUint16(14, 2, false);
  badFrame.set(Uint8Array.of(0, 1), 16);
  reasm.pushFrame(badFrame);
  // Push chunk 1 with len 1 instead of 2 -> remainingBytes 1 != 0 fails immediately on pushFrame
  const badFrame2 = new Uint8Array(17);
  badFrame2[0] = 0x53; badFrame2[1] = 0x41;
  const view2 = new DataView(badFrame2.buffer);
  view2.setUint32(2, 1, false);
  view2.setUint32(6, 4, false);
  view2.setUint16(10, 2, false);
  view2.setUint16(12, 1, false);
  view2.setUint16(14, 1, false);
  assert.throws(() => reasm.pushFrame(badFrame2), /disagrees with remaining/);

  const imgHash = sha256(Buffer.from('fw-image'));
  const fwSig = ml_dsa65.sign(imgHash, mlPair.secretKey, { extraEntropy: false });
  assert.throws(
    () => sdk.verifyHardwareFirmwareManifest({
      imageSha256: imgHash,
      version: 1,
      minAcceptedVersion: 1,
      pqSchemeId: 4,
      pqVendorPublicKey: mlPair.publicKey,
    }),
    /incomplete PQ primary signer tuple/,
  );
  assert.throws(
    () => sdk.verifyHardwareFirmwareManifest({
      imageSha256: imgHash,
      version: 1,
      minAcceptedVersion: 1,
      pqSchemeId: 4,
      pqVendorPublicKey: mlPair.publicKey,
      pqSignature: fwSig,
      trustedVendorKeys: [{ schemeId: 4, publicKey: '00'.repeat(1952) }],
    }),
    /not in trustedVendorKeys/,
  );
  assert.equal(
    sdk.verifyHardwareFirmwareManifest({
      imageSha256: imgHash,
      version: 1,
      minAcceptedVersion: 1,
      pqSchemeId: 4,
      pqVendorPublicKey: mlPair.publicKey,
      pqSignature: fwSig,
      trustedVendorKeys: [{ schemeId: 4, publicKey: mlPair.publicKey }],
    }),
    true,
  );

  // Zero-adapter Node 24 built-in ML-DSA-65 and SLH-DSA-SHA2-128s verification!
  const slhPair = slh_dsa_sha2_128s.keygen(new Uint8Array(48).fill(0x5a));
  const slhMsg = new Uint8Array(32).fill(0x6b);
  const slhSig = slh_dsa_sha2_128s.sign(slhMsg, slhPair.secretKey);
  assert.equal(sdk.verifySignature(4, imgHash, fwSig, mlPair.publicKey), true);
  assert.equal(sdk.verifySignature(7, slhMsg, slhSig, slhPair.publicKey), true);
  const badMlSig = fwSig.slice();
  badMlSig[0] ^= 0xff;
  assert.equal(sdk.verifySignature(4, imgHash, badMlSig, mlPair.publicKey), false);
});

test('Audit closure: 3s Policy timelock scaling, multi-witness 3G cap, F=300001, Retiring hw, fail-closed >9, guardianGen=3/epoch=7 KATs, 0x11 bounded restore', async () => {
  const { sha256 } = require('@noble/hashes/sha2.js');
  // 1. Policy-calibrated timelock scaling (3s -> 201,600, 15s -> 40,320, 30s -> 40,320 floor)
  assert.equal(sdk.BASELINE_MILLISECONDS_PER_BLOCK, 15000);
  assert.equal(sdk.effectiveTimelockBlocks(sdk.THRESHOLD_DELAY_BLOCKS, 3000), 201600);
  assert.equal(sdk.effectiveTimelockBlocks(sdk.THRESHOLD_DELAY_BLOCKS, 15000), 40320);
  assert.equal(sdk.effectiveTimelockBlocks(sdk.THRESHOLD_DELAY_BLOCKS, 30000), 40320);

  // 2. F=300000 exact fee (33,423,882) and multi-witness 3,000,000,000 datoshi shared budget
  const okTxBudget = sdk.estimateTransactionVerificationFee([
    { kind: 'proxy', sigCpuUnits: 1048576n },
    { kind: 'proxy', sigCpuUnits: 10n * 1048576n },
  ], { execFeeFactor: 300000n });
  assert.equal(okTxBudget.witnessCount, 2);
  assert.equal(okTxBudget.totalDatoshi, 33423882n + 316539402n);
  assert.equal(okTxBudget.withinBudget, true);
  const overTxBudget = sdk.estimateTransactionVerificationFee([
    { kind: 'proxy', sigCpuUnits: 10n * 8388608n },
    { kind: 'proxy', sigCpuUnits: 10n * 8388608n },
  ], { execFeeFactor: 300000n });
  assert.equal(overTxBudget.withinBudget, false);

  // 3. Additive non-zero counter KATs (guardianGen=3, sessionEpoch=7) match protocol/vectors.json
  const magicMainnet = vectors.fixtures.networkMagicMainnet;
  const expiryBlock = 1234567;
  const accountIdWire = fromHex(vectors.fixtures.sampleAccountIdWireHex);
  const sampleKh04 = fromHex(vectors.fixtures.sampleKeyHash04Hex);
  const newKh07 = sha256(Buffer.concat([Buffer.from([7]), Buffer.alloc(32, 0x77)]));
  const members3 = [sampleKh04, newKh07, sha256(Buffer.concat([Buffer.from([1]), Buffer.alloc(33, 0x03)]))];
  const sg3Ph = sdk.setGuardiansPayloadHash(expiryBlock, 3n, 2, members3);
  const sg3Dig = sdk.setGuardiansDigest(magicMainnet, accountIdWire, 1n, 0n, expiryBlock, 3n, 2, members3);
  assert.equal(hex(sg3Ph), vectors.signingDomains.DsaAdminSetGuardiansGen3.payloadHashHex);
  assert.equal(hex(sg3Dig), vectors.signingDomains.DsaAdminSetGuardiansGen3.digestHex);

  const ra7Ph = sdk.revokeAllSessionsPayloadHash(expiryBlock, 7n);
  const ra7Dig = sdk.revokeAllSessionsDigest(magicMainnet, accountIdWire, 1n, 0n, expiryBlock, 7n);
  assert.equal(hex(ra7Ph), vectors.signingDomains.DsaAdminRevokeAllSessionsEpoch7.payloadHashHex);
  assert.equal(hex(ra7Dig), vectors.signingDomains.DsaAdminRevokeAllSessionsEpoch7.digestHex);

  // 4. Hardware preflight handles Retiring (2): permits spend/migrate with warning, blocks register/rotate_target
  const hwCap = { schemes: [1, 2, 4], maxWitnessBytes: 4096, maxInvocationBytes: 6144, maxPreimageBytes: 256, supportsStreamingHash: true, firmwarePqVerified: true };
  for (const [id, limit, opening] of [[4, 3312, 5266], [3, 66581, 66679]]) {
    const cap = { ...hwCap, schemes: [id], maxWitnessBytes: limit, maxInvocationBytes: opening };
    sdk.validateHardwareSignerCapability(cap);
    assert.throws(() => sdk.validateHardwareSignerCapability({ ...cap, maxWitnessBytes: limit - 1 }), /maxWitnessBytes/);
    assert.throws(() => sdk.validateHardwareSignerCapability({ ...cap, maxInvocationBytes: opening - 1 }), /maxInvocationBytes/);
  }
  const mig = sdk.assertHardwareSigningPreflight(
    hwCap,
    { schemeId: 4, domain: 'DsaTx', intent: 'migrate' },
    { schemeStatuses: { 1: 1, 2: 1, 4: 2 } },
  );
  assert.equal(mig.retiringWarning, 'RETIRING SCHEME — MIGRATE');
  assert.throws(
    () => sdk.assertHardwareSigningPreflight(
      hwCap,
      { schemeId: 4, domain: 'DsaAdmin', intent: 'rotate_target' },
      { schemeStatuses: { 1: 1, 2: 1, 4: 2 }, allowRetiring: true },
    ),
    /Retiring \(2\) and cannot be used for rotate_target/,
  );

  // 5. allKeysPq + activeSessionSchemes audit
  const hybridStatus = sdk.checkPqQuorumCompleteness(
    {
      exists: true,
      custodySchemeId: 4,
      mode: 1,
      thresholdM: 2,
      members: [sampleKh04, newKh07, members3[0]],
    },
    { [hex(sampleKh04)]: 4, [hex(newKh07)]: 1 },
    { schemeStatuses: { 1: 1, 4: 1 }, activeSessionSchemes: [1, 4] },
  );
  assert.equal(hybridStatus.pqProtected, true);
  assert.equal(hybridStatus.allKeysPq, false);
  assert.equal(hybridStatus.nonPqSessionCount, 1);
  assert.match(hybridStatus.sessionWarning, /1 active session key/);

  // 6. Fail-closed dynamic >9 scheme discovery, cleared getRecovery guardianGen, and 0x11 bounded scan restore
  const pk18 = new Uint8Array(64).fill(0x9a);
  const kh18 = sha256(Buffer.concat([Buffer.from([18]), pk18]));
  const mlSeed = new Uint8Array(32).fill(0x42);
  const mlKp = ml_dsa65.keygen(mlSeed);
  const mlKh = sdk.keyHash(4, mlKp.publicKey);
  const dynAccId = sdk.accountIdFromKeyHash(mlKh);
  const dynProxy = sdk.proxyAddress(dynAccId);
  const dynAddr = sdk.toNeoAddress(dynProxy);
  const B = (bytes) => ({ type: 'ByteString', value: Buffer.from(bytes).toString('base64') });
  const I = (n) => ({ type: 'Integer', value: String(n) });
  const A = (...items) => ({ type: 'Array', value: items });
  const magic = 860833102;
  const genesisHash = '0x' + '22'.repeat(32);
  const rpc = async (method, params) => {
    if (method === 'getversion') return { protocol: { network: magic } };
    if (method === 'getblockhash') return genesisHash;
    if (method === 'getblockcount') return 20;
    if (method === 'getcontractstate') return { hash: sdk.CORE_HASH, manifest: manifestFixture };
    if (method === 'getstorage') {
      const key = Buffer.from(params[1], 'base64');
      assert.equal(key[0], 0x11);
      assert.equal(Buffer.compare(key.subarray(1), Buffer.from(dynProxy)), 0);
      return Buffer.from(dynAccId).toString('base64');
    }
    const [, op, args] = params;
    if (op === 'getProtocolInfo') {
      return {
        state: 'HALT',
        stack: [A(
          I(1), I(magic), B(fromHex('22'.repeat(32)).reverse()),
          B(sdk.fromDisplayHash160(sdk.CORE_HASH)), B(fromHex(sdk.PROFILE_DIGEST)),
          I(1), A(...profile.scheme.map((s) => A(I(s.id), I(s.launchStatus === 'Active' ? 1 : 0))), A(I(18), I(1))),
          I(100000), I(32768),
        )],
      };
    }
    if (op === 'getSchemeInfo' && Number(args[0].value) === 18) {
      return { state: 'HALT', stack: [A(I(18), B(Buffer.from('Future-Sig-18')), I(64), I(96), I(393216), I(1))] };
    }
    if (op === 'getAccount') {
      return { state: 'HALT', stack: [A({ type: 'Boolean', value: true }, I(4), B(mlKh), I(0), I(2), I(0), I(0), A(), { type: 'Any', value: null }, I(0))] };
    }
    if (op === 'getAccountAddress') return { state: 'HALT', stack: [B(dynProxy)] };
    if (op === 'getRecovery') return { state: 'HALT', stack: [A(I(0), I(3), A(), { type: 'Any', value: null })] };
    if (op === 'getKey') {
      const req = Buffer.from(args[0].value, 'base64');
      if (Buffer.compare(req, Buffer.from(mlKh)) === 0) return { state: 'HALT', stack: [A(I(4), B(mlKp.publicKey))] };
      if (Buffer.compare(req, Buffer.from(kh18)) === 0) return { state: 'HALT', stack: [A(I(18), B(pk18))] };
    }
    assert.fail(`unexpected rpc ${method}/${op}`);
  };
  const chainUnverified = await sdk.discoverAccount(rpc, { networkMagic: magic, genesisHash });
  await chainUnverified.hydrateActiveSchemes();
  assert.equal(chainUnverified.schemes()[18].family, 'Unknown');
  assert.equal(chainUnverified.schemes()[18].isPostQuantum, false);

  const recCleared = await chainUnverified.getRecovery(dynAccId);
  assert.equal(recCleared.guardianThresholdM, 0);
  assert.equal(recCleared.guardianGen, 3n);

  const resolvedId = await sdk.resolveAccountIdFromReceivingAddress(chainUnverified, dynAddr);
  assert.deepEqual(resolvedId, dynAccId);

  const backup = sdk.createPostRotationBackupRecord({
    accountId: dynAccId,
    receivingAddress: dynProxy,
    schemeId: 4,
    keyHash: mlKh,
    networkMagic: magic,
    epoch: 2n,
    derivation: { account: 0, index: 3 },
  });
  assert.equal(backup.derivation.layer, 'neo-pq-seed/v1');
  assert.equal(backup.derivation.index, 3);

  const restored = await sdk.verifySpareDeviceRebinding(chainUnverified, {
    receivingAddress: dynAddr,
    schemesToScan: [4],
    maxAccount: 1,
    maxIndex: 5,
    deriveCandidate: (sid, acct, idx) => (sid === 4 && acct === 0 && idx === 3 ? { publicKey: mlKp.publicKey } : { publicKey: new Uint8Array(1952) }),
  });
  assert.equal(restored.bound, true);
  assert.equal(restored.role, 'single-custody');
  assert.deepEqual(restored.matchedDerivation, { layer: 'neo-pq-seed/v1', schemeId: 4, account: 0, index: 3 });
});

test('finalization features: threshold genesis 0x04, 4-timelock window UX, hybridCoAuth, and atomic legacy migration', () => {
  assert.equal(sdk.RECOVERY_WINDOW_BLOCKS, 40320);
  assert.equal(sdk.PROOF_TAG_BOOTSTRAP_THRESHOLD, 4);
  assert.equal(sdk.THRESHOLD_GENESIS_DOMAIN, 2);

  // 1. Direct Threshold Genesis 2-of-3 golden vector matching protocol/vectors.json
  const tgVec = vectors.fixtures.thresholdGenesis2of3;
  const membersKh = tgVec.membersHex.map((h) => fromHex(h));
  assert.equal(hex(sdk.thresholdGenesisHash(tgVec.thresholdM, membersKh)), tgVec.genesisHashHex);
  const tgAccId = sdk.thresholdGenesisAccountId(tgVec.thresholdM, membersKh);
  assert.equal(hex(tgAccId), tgVec.accountIdWireHex);
  assert.equal(sdk.toNeoAddress(sdk.proxyAddress(tgAccId)), tgVec.proxyAddressBase58);

  // 2. Build and round-trip parse a 0x04 Direct Threshold Genesis proofBlob
  const k1 = p256.getPublicKey(new Uint8Array(32).fill(0x11));
  const k2 = p256.getPublicKey(new Uint8Array(32).fill(0x22));
  const k3 = p256.getPublicKey(new Uint8Array(32).fill(0x33));
  const sig1 = new Uint8Array(64).fill(0xa1);
  const sig2 = new Uint8Array(64).fill(0xb2);
  const membersSorted = [
    { schemeId: 1, publicKey: k1, signature: sig1 },
    { schemeId: 1, publicKey: k2, signature: sig2 },
    { schemeId: 1, publicKey: k3 },
  ].sort((a, b) => sdk.compareBytes(sdk.keyHash(a.schemeId, a.publicKey), sdk.keyHash(b.schemeId, b.publicKey)));
  const blob04 = sdk.buildThresholdBootstrapProof({ thresholdM: 2, members: membersSorted });
  assert.equal(blob04[0], sdk.PROOF_TAG_BOOTSTRAP_THRESHOLD);
  const parsed04 = sdk.parseThresholdBootstrapProof(blob04);
  assert.equal(parsed04.tag, 4);
  assert.equal(parsed04.thresholdM, 2);
  assert.equal(parsed04.rosterCount, 3);
  assert.equal(parsed04.signatures.length, 2);
  assert.ok(parsed04.accountId instanceof Uint8Array && parsed04.accountId.length === 20);
  const inv04 = sdk.smartAccountInvocation(blob04);
  assert.equal(sdk.parseSmartAccountInvocation(inv04).tag, 4);

  // 3. estimateTimelockWindow pairs Policy block time with height window
  const w3s = sdk.estimateTimelockWindow(sdk.RECOVERY_WINDOW_BLOCKS, 3000, 100_000);
  assert.equal(w3s.effectiveDelayBlocks, 201600);
  assert.equal(w3s.effectiveWindowBlocks, 201600);
  assert.equal(w3s.readyHeight, 301600);
  assert.equal(w3s.endHeight, 503200);
  assert.equal(w3s.estimatedDelaySeconds, 604800);

  // 4. checkPqQuorumCompleteness reports hybridCoAuth & 5-level pqSecurityLevel
  const m0 = new Uint8Array(32).fill(0x01);
  const m1 = new Uint8Array(32).fill(0x02);
  const m2 = new Uint8Array(32).fill(0x03);
  const hybridStatus = sdk.checkPqQuorumCompleteness(
    { exists: true, custodySchemeId: 4, mode: 1, thresholdM: 2, members: [m0, m1, m2] },
    new Map([[hex(m0), 1], [hex(m1), 4], [hex(m2), 1]]),
  );
  // N_classic=2 >= M=2 -> classic downgrade (pqProtected=false, pqSupported)
  assert.equal(hybridStatus.pqProtected, false);
  assert.equal(hybridStatus.pqSecurityLevel, 'pq_supported');

  const trueHybrid = sdk.checkPqQuorumCompleteness(
    { exists: true, custodySchemeId: 4, mode: 1, thresholdM: 3, members: [m0, m1, m2] },
    new Map([[hex(m0), 1], [hex(m1), 4], [hex(m2), 4]]),
  );
  // 3-of-3 with 1 classic + 2 PQ -> neither family alone can satisfy M=3!
  assert.equal(trueHybrid.pqProtected, true);
  assert.equal(trueHybrid.hybridCoAuth, true);
  assert.equal(trueHybrid.pqSecurityLevel, 'hybrid_co_auth');
  assert.equal(trueHybrid.allKeysPq, false);

  // 5. buildLegacyAccountMigrationScript forbids same-address migration & compiles atomic script
  const legacyAcc = new Uint8Array(20).fill(0x41);
  const destAcc = new Uint8Array(20).fill(0x42);
  const gasHash = '0xd2a4cff31913016155e38e474a2c06d08be276cf';
  assert.throws(
    () => sdk.buildLegacyAccountMigrationScript({
      fromScriptHash: legacyAcc,
      toReceivingAddress: legacyAcc,
      nep17Transfers: [{ assetHash: gasHash, amount: 100n }],
    }),
    /distinct destination address/,
  );
  const migScript = sdk.buildLegacyAccountMigrationScript({
    fromScriptHash: legacyAcc,
    toReceivingAddress: destAcc,
    clearVote: true,
    nep17Transfers: [{ assetHash: gasHash, amount: 500_000_000n }],
  });
  assert.ok(migScript.length > 0 && migScript[migScript.length - 1] === 0x39);
});
