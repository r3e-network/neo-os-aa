// Cross-check the exact native engine export (or golden vectors + 320 bit patterns) with the consumer-facing SDK.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { CORE_HASH, fromDisplayHash160, proxyAddress, proxyScript, toDisplayHash160, toNeoAddress } = require('../sdk/js/src');

const vectorsPath = path.resolve(__dirname, '..', 'protocol', 'vectors.json');
const vectors = JSON.parse(fs.readFileSync(vectorsPath, 'utf8'));
assert.equal(vectors.core.displayHex, CORE_HASH);
const sampleRaw = Buffer.from(vectors.fixtures.sampleAccountIdWireHex, 'hex');
assert.equal(Buffer.from(proxyScript(sampleRaw)).toString('hex'), vectors.fixtures.smartAccountProxyScriptHex);
assert.equal(Buffer.from(proxyAddress(sampleRaw)).toString('hex'), vectors.fixtures.smartAccountProxyAddressWireHex);
assert.equal(toNeoAddress(proxyAddress(sampleRaw)), vectors.fixtures.smartAccountProxyAddressBase58);

if (process.argv[2]) {
  const { core, cases, assemblySha256 } = JSON.parse(fs.readFileSync(process.argv[2], 'utf8'));
  assert.equal(core, CORE_HASH);
  assert.match(assemblySha256, /^[a-f0-9]{64}$/);
  assert.equal(cases.length, 320);
  const seen = new Set();
  for (const { accountId, script, address } of cases) {
    assert.match(accountId, /^0x[0-9a-f]{40}$/);
    const raw = fromDisplayHash160(accountId);
    assert.equal(Buffer.from(proxyScript(raw)).toString('hex'), script);
    assert.equal(toDisplayHash160(proxyAddress(raw)), address);
    seen.add(accountId);
  }
  for (let i = 0n; i < 160n; i++) {
    const bit = 1n << i;
    for (const n of [bit, ((1n << 160n) - 1n) ^ bit]) {
      assert.ok(seen.has('0x' + n.toString(16).padStart(40, '0')));
    }
  }
  console.log(`${cases.length} native receiving addresses and scripts matched the SDK (DLL ${assemblySha256}).`);
} else {
  const addresses = new Set();
  for (let bit = 0; bit < 160; bit++) {
    for (const inverted of [false, true]) {
      const raw = new Uint8Array(20);
      if (inverted) raw.fill(0xff);
      raw[Math.floor(bit / 8)] ^= 1 << (bit % 8);
      const script = proxyScript(raw);
      assert.equal(script.length, 60);
      addresses.add(toDisplayHash160(proxyAddress(raw)));
    }
  }
  assert.equal(addresses.size, 320);
  console.log(`320 canonical bit-pattern receiving addresses and golden Base58Check vector matched the SDK.`);
}
