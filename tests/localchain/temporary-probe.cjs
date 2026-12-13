const assert = require('node:assert/strict');
const { randomBytes, createHash } = require('node:crypto');
const { createRequire } = require('node:module');
const { setTimeout: delay } = require('node:timers/promises');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { tx, sc, u, wallet, CONST } = sdkRequire('@cityofzion/neon-js');
const { ml_dsa65 } = sdkRequire('@noble/post-quantum/ml-dsa.js');
const { unit } = require('./neo-express-workload.cjs');

const asBytes = data => sc.ContractParam.byteArray(data.toString('base64'));
const call = (hash, method, args) => new sc.ScriptBuilder().emitAppCall(hash.slice(2), method, args).build();
const management = '0x' + CONST.NATIVE_CONTRACT_HASH.ManagementContract;
const policy = '0x' + CONST.NATIVE_CONTRACT_HASH.PolicyContract;

// A disposable three-argument forwarder. Preserve the supplied order on
// the VM stack and restrict the manifest to TemporaryStorage.put.
function deployment(temp) {
  const script = new sc.ScriptBuilder().emit(sc.OpCode.PUSH3).emit(sc.OpCode.PACK)
    .emitPush(sc.CallFlags.All).emitString('put').emitHexString(u.HexString.fromHex(temp.slice(2)))
    .emitSysCall(sc.InteropServiceCode.SYSTEM_CONTRACT_CALL).emit(sc.OpCode.DROP).emit(sc.OpCode.RET).build();
  const nef = new sc.NEF({ compiler: 'StorageProbe', script }).serialize();
  const manifest = {
    name: 'StorageLeaseProbe', groups: [], features: {}, supportedstandards: [],
    abi: { methods: [{ name: 'store', offset: 0, safe: false, returntype: 'Void', parameters: [
      { name: 'key', type: 'ByteArray' }, { name: 'value', type: 'ByteArray' }, { name: 'until', type: 'Integer' },
    ] }], events: [] },
    permissions: [{ contract: temp, methods: ['put'] }], trusts: [], extra: null,
  };
  return call(management, 'deploy', [asBytes(Buffer.from(nef, 'hex')), asBytes(Buffer.from(JSON.stringify(manifest)))]);
}

async function prepare(host, account, script, budget, nonce) {
  const { rpc, networkMagic } = host;
  const height = await rpc('getblockcount', []);
  const signed = fee => new tx.Transaction({
    version: 0, nonce, validUntilBlock: height + 100, script,
    systemFee: String(budget), networkFee: String(fee),
    signers: [{ account: account.scriptHash, scopes: tx.WitnessScope.CalledByEntry }],
  }).sign(account, networkMagic);
  const wire = t => Buffer.from(t.serialize(true), 'hex');
  const quote = async t => BigInt((await rpc('calculatenetworkfee', [wire(t).toString('base64')])).networkfee);
  const networkFee = await quote(signed(0n));
  const final = signed(networkFee);
  assert.equal(await quote(final), networkFee);
  const txid = '0x' + final.hash();
  const bytes = wire(final);
  return { txid, networkFee, txBytes: bytes.length, encoded: bytes.toString('base64') };
}

async function submit(host, account, script, budget, nonce) {
  const { rpc } = host;
  const { txid, networkFee, txBytes, encoded } = await prepare(host, account, script, budget, nonce);
  assert.equal((await rpc('sendrawtransaction', [encoded])).hash, txid);
  const { block, execution } = await host.inclusion(txid);
  assert.equal(await rpc('getrawtransaction', [txid, false]), encoded);
  assert.equal(BigInt(block.tx.find(t => t.hash === txid).netfee), networkFee);
  return { execution, receipt: { txid, height: block.index, blockTime: block.time, vmState: execution.vmstate,
    txBytes, networkFee: String(networkFee), systemFee: String(budget),
    gasConsumed: execution.gasconsumed } };
}

async function stack(rpc, hash, method, args = []) {
  const result = await rpc('invokefunction', [hash, method, args]);
  assert.equal(result.state, 'HALT', method + ' ' + result.exception);
  return result.stack[0];
}

function keys(contractId, key, validTill) {
  const id = Buffer.alloc(4);
  id.writeInt32LE(contractId);
  const time = Buffer.alloc(8);
  time.writeBigUInt64BE(BigInt(validTill));
  return { record: Buffer.concat([Buffer.of(1), id, key]), index: Buffer.concat([Buffer.of(2), time, id, key]), time };
}

async function observe(rpc, temp, relay, sample) {
  const { key, value, record, index, time } = sample;
  const read = async k => {
    try {
      const result = await rpc('getstorage', [temp, k.toString('base64')]);
      return Buffer.from(result, 'base64');
    } catch (error) {
      if (error.code === -104) return null;
      throw error;
    }
  };
  const [row, marker, logical] = await Promise.all([
    read(record), read(index), stack(rpc, temp, 'get', [
      { type: 'Hash160', value: relay }, asBytes(key).toJson(),
    ]),
  ]);
  if (row) assert.deepEqual(row, Buffer.concat([time, value]));
  if (marker) assert.equal(marker.length, 0);
  if (logical.type !== 'Any') assert.equal(logical.value, value.toString('base64'));
  return { readable: logical.type !== 'Any', record: row !== null, index: marker !== null };
}

async function deployProbe(host) {
  const { rpc } = host;
  const native = await rpc('getnativecontracts', []);
  const temp = native.find(n => n.manifest.name === 'TemporaryStorage')?.hash;
  assert.ok(temp, 'TemporaryStorage must be active on the local chain');
  const parameter = async method => Number((await stack(rpc, policy, method)).value);
  const maxTTL = await parameter('getTemporaryStorageMaxTTL');
  const storagePrice = await parameter('getStoragePrice');
  const feePerByte = await parameter('getFeePerByte');
  const account = new wallet.Account();
  await host.fund(account.address, 40);
  const deployed = await submit(host, account, deployment(temp), 15n * unit, 1);
  const event = deployed.execution.notifications.find(n => n.contract === management && n.eventname === 'Deploy');
  assert.ok(event, 'relay deployment');
  const relay = '0x' + Buffer.from(event.state.value[0].value, 'base64').reverse().toString('hex');
  const contractId = (await rpc('getcontractstate', [relay])).id;
  const tip = async () => rpc('getblockheader', [await rpc('getbestblockhash', []), true]);
  return { temp, relay, contractId, tip, account, maxTTL, storagePrice, feePerByte, deployed };
}

async function runProbe(host) {
  const { rpc, networkMagic, genesisHash } = host;
  const { temp, relay, contractId, tip, account, maxTTL, storagePrice, feePerByte, deployed } = await deployProbe(host);
  const rows = {};
  const samples = new Map();
  const day = 86_400_000;
  assert.ok(maxTTL >= day);
  const owner = randomBytes(20);
  for (const label of ['control', 'long', 'combined', 'short']) {
    const pair = ml_dsa65.keygen();
    pair.secretKey.fill(0);
    const tagged = Buffer.concat([Buffer.of(4), pair.publicKey]);
    const key = Buffer.concat([owner, createHash('sha256').update(tagged).digest()]);
    // Only payload lengths matter to the native storage contract.
    const value = label === 'control' ? tagged.subarray(0, 993)
      : label === 'combined' ? Buffer.concat([Buffer.alloc(33), tagged]) : tagged;
    const validTill = (await tip()).time + (label === 'short' ? 10_000 : day);
    const script = call(relay, 'store', [asBytes(key), asBytes(value), sc.ContractParam.integer(validTill)]);
    const { receipt } = await submit(host, account, script, unit, 2 + samples.size);
    const sample = { key, value, ...keys(contractId, key, validTill) };
    const before = await observe(rpc, temp, relay, sample);
    rows[label] = { ...receipt, validTill, valueBytes: value.length,
      recordBytes: 4 + sample.record.length + sample.time.length + value.length,
      indexBytes: 4 + sample.index.length, before };
    samples.set(label, sample);
  }
  const deadline = Date.now() + 45_000;
  let header = await tip();
  while (header.time <= rows.short.validTill) {
    assert.ok(Date.now() < deadline, 'waiting for a block past the temporary deadline');
    await delay(750);
    header = await tip();
  }
  for (const [label, sample] of samples) rows[label].after = await observe(rpc, temp, relay, sample);
  return { ...host.identity, networkMagic, genesisHash, temp, relay, deployment: deployed.receipt,
    maxTTL, storagePrice, feePerByte, keyBytes: samples.get('long').key.length, rows,
    after: { height: header.index, time: header.time, hash: header.hash } };
}

async function crossingHeader(rpc, firstHeight, validTill) {
  const until = Date.now() + 60_000;
  let parent = await rpc('getblockheader', [firstHeight, true]);
  assert.ok(parent.time <= validTill);
  const summary = ({ index, hash, time, previousblockhash }) => ({ index, hash, time, previousblockhash });
  while (Date.now() < until) {
    if ((await rpc('getblockcount', [])) <= parent.index + 1) {
      await delay(400);
      continue;
    }
    const block = await rpc('getblockheader', [parent.index + 1, true]);
    assert.equal(block.previousblockhash, parent.hash);
    assert.ok(block.time > parent.time);
    if (block.time > validTill) return { parent: summary(parent), block: summary(block) };
    parent = block;
  }
  throw Error('missing block across the temporary deadline');
}

async function runEpochProbe(host) {
  const { sessionLeaseKey } = await import('../../formal/session-epochs.mjs');
  const { temp, relay, contractId, tip, account, maxTTL, storagePrice, feePerByte, deployed } = await deployProbe(host);
  const owner = randomBytes(20);
  const pair = ml_dsa65.keygen();
  pair.secretKey.fill(0);
  const tagged = Buffer.concat([Buffer.of(4), pair.publicKey]);
  const digest = createHash('sha256').update(tagged).digest();
  const value = Buffer.concat([Buffer.alloc(33), tagged]);
  const rows = {};
  const samples = new Map();
  const day = 86_400_000;
  assert.ok(maxTTL >= day);
  // Cross a byte boundary, keeping the owner and value identical.
  const variants = {
    control: Buffer.concat([owner, digest]),
    earlier: sessionLeaseKey(owner, digest, 1n, 0n, 254n),
    later: sessionLeaseKey(owner, digest, 1n, 0n, 255n),
  };
  for (const [label, key] of Object.entries(variants)) {
    const validTill = (await tip()).time + (label === 'earlier' ? 15_000 : day);
    const script = call(relay, 'store', [asBytes(key), asBytes(value), sc.ContractParam.integer(validTill)]);
    const { receipt, execution } = await submit(host, account, script, unit, 2 + samples.size);
    const sample = { key, value, ...keys(contractId, key, validTill) };
    samples.set(label, sample);
    const observers = await Promise.all(host.nodes.map(async ({ node, rpc, inclusion }) => {
      const result = await inclusion(receipt.txid);
      assert.equal(result.block.index, receipt.height);
      assert.deepEqual(result.execution, execution);
      return { node, blockHash: result.block.hash, before: await observe(rpc, temp, relay, sample) };
    }));
    assert.equal(new Set(observers.map(o => o.blockHash)).size, 1);
    rows[label] = { ...receipt, validTill, valueBytes: value.length, keyBytes: key.length,
      keyHex: key.toString('hex'), recordBytes: 4 + sample.record.length + sample.time.length + value.length,
      indexBytes: 4 + sample.index.length, observers };
  }
  // Confirm both adjacent keys coexist *after* the second write.
  const headers = await Promise.all(host.nodes.map(async ({ node, rpc }) => {
    for (const [label, sample] of samples)
      assert.deepEqual(await observe(rpc, temp, relay, sample), rows[label].observers[node].before);
    const crossing = await crossingHeader(rpc, rows.later.height, rows.earlier.validTill);
    for (const [label, sample] of samples)
      rows[label].observers[node].after = await observe(rpc, temp, relay, sample);
    return crossing;
  }));
  for (const crossing of headers) assert.deepEqual(crossing, headers[0]);
  return { ...host.identity, networkMagic: host.networkMagic, genesisHash: host.genesisHash,
    temp, relay, deployment: deployed.receipt, maxTTL, storagePrice, feePerByte, rows, crossing: headers[0] };
}

module.exports = { runProbe, runEpochProbe, asBytes, call, prepare, submit, management, policy, stack };
