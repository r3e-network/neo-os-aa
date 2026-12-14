const assert = require('node:assert/strict');
const { createHash } = require('node:crypto');
const { createRequire } = require('node:module');
const sdk = require('../../sdk/js/src');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { p256 } = sdkRequire('@noble/curves/nist.js');
const { balance } = require('./neo-express-workload.cjs');

const hash = bytes => createHash('sha256').update(bytes).digest('hex');
const digest = value => hash(JSON.stringify(value, (_, v) => typeof v === 'bigint' ? String(v) : v));
const syscall = hash('System.Crypto.CheckMultisig').slice(0, 8);

// N3 unsigned header = version, previous hash, Merkle root, timestamp,
// nonce, index, primary and next consensus. These isolated blocks each
// contain one transaction, whose hash is the entire Merkle root.
const unsignedBytes = 4 + 32 + 32 + 8 + 8 + 4 + 1 + 20;
function checkHeader(encoded, receipt) {
  const header = Buffer.from(encoded, 'base64');
  assert.equal(header.length, unsignedBytes, 'header length');
  const blockHash = sdk.toDisplayHash256(createHash('sha256').update(header).digest());
  assert.equal(blockHash, receipt.blockHash, 'header hash');
  assert.equal(header.readUInt32LE(84), receipt.height, 'header height');
  assert.equal(sdk.toDisplayHash256(header.subarray(36, 68)), receipt.txid, 'Merkle root');
}

// The fixed Neo Express topology uses a 3-of-4 P-256 consensus witness.
// Each node may have received a different ordered subset of commits.
function commitSigners({ receipt, witness }, expected) {
  const script = Buffer.from(witness.verification, 'base64').toString('hex');
  assert.match(script, new RegExp('^13(?:0c21[0-9a-f]{66}){4}1441' + syscall + '$'), 'block verification script');
  const keys = Array.from({ length: 4 }, (_, i) => script.slice(6 + i * 70, 72 + i * 70));
  assert.deepEqual([...keys].sort(), expected, 'block validator set');
  const signatures = Buffer.from(witness.invocation, 'base64');
  const pushSize = 2 + 64;
  assert.equal(signatures.length, 3 * pushSize, 'expected three block signatures');
  const message = Buffer.alloc(36);
  message.writeUInt32LE(receipt.networkMagic);
  message.set(sdk.fromDisplayHash256(receipt.blockHash), 4);
  const signers = [];
  let cursor = 0;
  for (let offset = 0; offset < signatures.length; offset += pushSize) {
    assert.equal(signatures.readUInt16BE(offset), 0x0c40, 'block signature push');
    const signature = signatures.subarray(offset + 2, offset + pushSize);
    while (cursor < keys.length && !p256.verify(signature, message, Buffer.from(keys[cursor], 'hex'),
      { prehash: true, lowS: false })) cursor++;
    assert.ok(cursor < keys.length, 'missing ordered block signature');
    signers.push(keys[cursor++]);
  }
  return signers;
}

function checkAgreement(rows, validators, expectedState = 'HALT') {
  assert.ok(expectedState === 'HALT' || expectedState === 'FAULT');
  assert.equal(rows.length, 4, 'expected four observers');
  assert.equal(validators.length, 4, 'expected four validators');
  assert.equal(new Set(validators).size, 4, 'expected distinct validators');
  for (const field of ['pid', 'node'])
    assert.equal(new Set(rows.map(row => row[field])).size, 4, 'expected distinct ' + field);
  const expected = [...validators].sort();
  for (const row of rows) {
    assert.deepEqual([...row.validators].sort(), expected, 'validator set');
    assert.deepEqual(row.receipt, rows[0].receipt, 'receipt disagreement on node ' + row.node);
  }
  assert.equal(rows[0].receipt.vmState, expectedState);
  return rows.map(row => ({ node: row.node, pid: row.pid, signers: commitSigners(row, expected) }));
}

async function observeTransaction(host, { stage, txid, wire, accountId, proxy, recipient, roster, m }) {
  const rows = await Promise.all(host.nodes.map(async ({ node, pid, rpc, validators, inclusion }) => {
    const { block, execution } = await inclusion(txid);
    const trust = { networkMagic: host.networkMagic, genesisHash: host.genesisHash, activationHeight: 0 };
    const chain = await sdk.discoverAccount(rpc, trust, { batchSigningReads: true });
    const [encoded, snapshot, senderGas, recipientGas, canonical] = await Promise.all([
      rpc('getrawtransaction', [txid, false]), chain.getSigningSnapshot(accountId),
      balance(rpc, proxy), balance(rpc, recipient), rpc('getblockhash', [block.index]),
    ]);
    assert.equal(canonical, block.hash);
    assert.ok(snapshot.height >= block.index);
    assert.deepEqual(snapshot.address, proxy);
    assert.ok(snapshot.state.exists);
    if (roster) {
      assert.equal(snapshot.state.mode, 1);
      assert.equal(snapshot.state.epoch, 1n);
      assert.equal(snapshot.state.rosterGen, 1n);
      assert.equal(snapshot.state.thresholdM, m);
      assert.deepEqual(snapshot.state.members, roster);
      assert.equal(snapshot.key, null);
      if (stage.endsWith('-opening')) {
        for (const member of roster) assert.equal((await chain.getKey(member)).schemeId, 4);
      }
    }
    const raw = Buffer.from(encoded, 'base64');
    assert.deepEqual(raw, wire);
    assert.equal(block.witnesses.length, 1);
    assert.equal(block.tx.length, 1, 'one transaction per measured block');
    const rawHeader = await rpc('getblockheader', [block.hash, false]);
    const header = Buffer.from(rawHeader, 'base64').subarray(0, unsignedBytes).toString('base64');
    // Ignore tip-relative fields (e.g. confirmations). Compare the exact
    // transaction, application result and account values after this stage.
    const receipt = {
      networkMagic: chain.networkMagic, genesisHash: chain.genesisHash,
      txid, height: block.index, blockHash: canonical, vmState: execution.vmstate,
      wireDigest: hash(raw), executionDigest: digest(execution),
      stateDigest: digest([snapshot.address, snapshot.state, snapshot.key, senderGas, recipientGas]),
    };
    checkHeader(header, receipt);
    return { node, pid, validators, witness: block.witnesses[0], receipt, header };
  }));
  const observers = checkAgreement(rows, host.validators);
  const witnesses = [...new Set(rows.map(row => row.witness.invocation))];
  return { stage, receipt: rows[0].receipt, header: rows[0].header, verification: rows[0].witness.verification, witnesses,
    observers: observers.map((entry, i) => ({ ...entry, witness: witnesses.indexOf(rows[i].witness.invocation) })) };
}

module.exports = { checkAgreement, checkHeader, observeTransaction };
