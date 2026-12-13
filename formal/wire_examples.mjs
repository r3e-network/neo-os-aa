// Emit concrete Coq equality goals using the actual JS serializers. These
// fixtures exercise wire widths only, without generating or verifying signatures.
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import {
  PROFILE_DIGEST, SCHEMES, THRESHOLD_ROSTER_MAX, buildBootstrapProof,
  buildSessionProof, buildSingleProof, buildThresholdBootstrapProof,
  buildThresholdProof, nativeUnifiedInvocation, smartAccountInvocation,
} from '../shared/nativeSmartAccount.mjs';

const vectors = JSON.parse(await readFile(new URL('../protocol/vectors.json', import.meta.url), 'utf8'));
assert.equal(vectors.profileDigest, PROFILE_DIGEST);
const goals = [
  'From Coq Require Import NArith.BinNat.',
  'Require Import SmartAccountPostQuantum.',
];
function example(name, term, length, scope = 'N') {
  assert.ok(Number.isSafeInteger(length) && length > 0);
  goals.push(`Example ${name} : (${term} = ${length})%${scope}.`,
    'Proof. vm_compute. reflexivity. Qed.', `Print Assumptions ${name}.`);
}

for (const domain of ['Dnative', 'DsaTx', 'DsaAdmin', 'DsaGuardian', 'DsaMsg']) {
  const rows = Object.entries(vectors.signingDomains).filter(([name]) => name.startsWith(domain));
  assert.ok(rows.length > 0);
  const width = rows[0][1].preimageBytes;
  for (const [, vector] of rows) {
    assert.equal(vector.preimageBytes, width);
    // Admin and guardian vectors store the payload hash instead of the full preimage.
    if (vector.preimageHex !== undefined) {
      const bytes = Buffer.from(vector.preimageHex, 'hex');
      assert.equal(bytes.length, width);
      assert.equal(createHash('sha256').update(bytes).digest('hex'), vector.digestHex);
    }
  }
  example(`wire_${domain}`, `signing_width ${domain}`, width, 'nat');
}

const sha256 = bytes => createHash('sha256').update(bytes).digest();
const schemeId = 4;
const { keyBytes, signatureBytes } = SCHEMES[schemeId];
const signature = new Uint8Array(signatureBytes);
const keys = Array.from({ length: THRESHOLD_ROSTER_MAX }, (_, index) => {
  const publicKey = new Uint8Array(keyBytes).fill(index + 1);
  const keyHash = sha256(Buffer.concat([Buffer.from([schemeId]), publicKey]));
  return { schemeId, publicKey, keyHash };
}).sort((a, b) => Buffer.compare(a.keyHash, b.keyHash));
const { publicKey, keyHash } = keys[0];
const size = proof => smartAccountInvocation(proof).length;
example('wire_native', '1 + pushed_bytes ML65_PK + pushed_bytes ML65_SIG',
  nativeUnifiedInvocation(schemeId, publicKey, signature).length);
example('wire_single', 'pushed_bytes (1 + ML65_SIG)', size(buildSingleProof(signature, schemeId)));
example('wire_bootstrap', 'pushed_bytes (2 + ML65_PK + ML65_SIG)',
  size(buildBootstrapProof(schemeId, publicKey, signature)));
example('wire_session', 'pushed_bytes (33 + ML65_SIG)', size(buildSessionProof(keyHash, signature, schemeId)));

for (let n = 1; n <= keys.length; n++) {
  const roster = keys.slice(0, n);
  for (let m = 1; m <= n; m++) {
    const members = roster.map((key, i) => i < m ? { ...key, signature } : key);
    const regular = buildThresholdProof(members.slice(0, m), roster.map(key => key.keyHash));
    const genesis = buildThresholdBootstrapProof({ thresholdM: m, members }, { sha256 });
    example(`wire_quorum_${m}_of_${n}`, `threshold_invocation false ${n} ${m}`, size(regular));
    example(`wire_genesis_${m}_of_${n}`, `threshold_invocation true ${n} ${m}`, size(genesis));
  }
}
process.stdout.write(goals.join('\n') + '\n');
