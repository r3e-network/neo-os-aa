import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import sdk from '../sdk/js/src/index.js';

const read = name => readFileSync(new URL('../' + name, import.meta.url), 'utf8');

test('the six wallet tasks partition the current native interface exactly once', () => {
  const review = read('docs/SA-DESIGN-REVIEW.zh-CN.md');
  const section = review.split('## 用户需要理解多少协议')[1].split('上表把')[0];
  const methods = JSON.parse(read('protocol/smartaccount-native.abi.json')).methods.map(m => m.name);
  const groups = section.split('\n').filter(row => row.startsWith('| ') && row.includes('`'))
    .map(row => [...row.split('|')[2].matchAll(/`(\w+)`/g)].map(match => match[1]));
  assert.deepEqual(groups.map(names => names.length), [6,3,3,5,5,1]);
  assert.deepEqual(groups.flat().sort(), methods.sort());
});

// Hold every non-counter argument fixed, including both request IDs and tx hash.
function digests([e,r,s,g]) {
  const magic = 860833102;
  const id = new Uint8Array(20).fill(1);
  const hash = n => new Uint8Array(32).fill(n);
  const roster = [hash(1),hash(2)];
  const signer = [magic,id,e,r];
  return {
    native: sdk.nativeDigest(magic, hash(3), 4),
    tx: sdk.txDigest(...signer, hash(3)),
    message: sdk.messageDigest(...signer, 'app.neo.org', hash(4)),
    rotate: sdk.rotateDigest(...signer, 4, hash(1), 100),
    propose: sdk.proposeThresholdDigest(...signer, 100, 2, roster),
    cancel: sdk.cancelThresholdDigest(...signer, hash(2)),
    grant: sdk.grantSessionDigest(...signer, hash(5), sdk.SESSION_SCOPE_DIRECT_CONTRACT,
      new Uint8Array(20).fill(3), 200, 1000n, 100, s),
    revoke: sdk.revokeSessionDigest(...signer, hash(5), 100),
    all: sdk.revokeAllSessionsDigest(...signer, 100, s),
    guardians: sdk.setGuardiansDigest(...signer, 100, g, 2, roster),
    recover: sdk.initiateRecoveryDigest(magic, id, e, g, 4, hash(2), 100),
    cancelRecovery: sdk.cancelRecoveryDigest(...signer, hash(4)),
  };
}

const projection = ([e,r,s,g]) => [e+r, e+r+s, e+g];
test('every bit combination of counter changes agrees with v1 SDK digest dependencies', () => {
  const before = [1n,1n,1n,1n];
  const initial = digests(before);
  const outcomes = new Set();
  for (let mask = 0; mask < 16; mask++) {
    const after = before.map((v,i) => v + BigInt((mask >> i) & 1));
    const current = digests(after);
    const [a,d,h] = projection(after).map((n,i) => n !== projection(before)[i]);
    outcomes.add(JSON.stringify([a,d,h]));
    const expected = { native:false, tx:a, message:a, rotate:a, propose:a, cancel:a, grant:d,
      revoke:a, all:d, guardians:a || h, recover:h, cancelRecovery:a };
    for (const [key, changed] of Object.entries(expected))
      assert.equal(sdk.toHex(current[key]) !== sdk.toHex(initial[key]), changed, key + ' mask ' + mask);
  }
  // A change in A implies D also changed. H is independent.
  assert.equal(outcomes.size, 6);
});

test('projections neither reconstruct v1 signatures nor fit a UInt64 at the limit', () => {
  const left = [2n,0n,0n,0n];
  const right = [1n,1n,0n,1n];
  assert.deepEqual(projection(left), projection(right));
  assert.notDeepEqual(digests(left).tx, digests(right).tx);
  assert.notDeepEqual(digests(left).recover, digests(right).recover);
  const max = (1n << 64n) - 1n;
  assert.deepEqual(projection([max,max,max,max]).map(x => x.toString(2).length), [65,66,65]);
});
