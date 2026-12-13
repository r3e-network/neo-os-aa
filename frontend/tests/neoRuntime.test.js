import test from 'node:test';
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { createRequire } from 'node:module';

import {
  DEFAULT_NEO_ADDRESS_VERSION,
  getAddressFromScriptHash,
  getScriptHashFromAddress,
  hash160,
  reverseHex,
  invokeReadFunction,
} from '../src/utils/neo.js';

const require = createRequire(import.meta.url);
const nativeSdk = require('../../sdk/js/src/index.js');
import { proxyScript, toDisplayHash160, CORE_HASH } from '../src/shared/nativeSmartAccount.mjs';

const hash160Hex = (hex) => createHash('ripemd160')
  .update(createHash('sha256').update(Buffer.from(hex, 'hex')).digest())
  .digest('hex');

test('reverseHex reverses byte order', () => {
  assert.equal(reverseHex('0123456789abcdef'), 'efcdab8967452301');
});

test('Neo address helpers round-trip a known script hash', () => {
  const scriptHash = '13ef519c362973f9a34648a9eac5b71250b2a80a';
  const address = getAddressFromScriptHash(scriptHash);

  assert.equal(address, 'NLtL2v28d7TyMEaXcPqtekunkFRksJ7wxu');
  assert.equal(getScriptHashFromAddress(address), scriptHash);
  assert.equal(DEFAULT_NEO_ADDRESS_VERSION, 53);
  assert.equal(hash160(reverseHex(scriptHash)), hash160Hex(reverseHex(scriptHash)));
});

test('frontend and SDK derive the same native proxy script and receiving address', () => {
  const id = Buffer.from('89abcdef0123456789abcdef0123456789abcdef', 'hex');
  const script = Buffer.from(proxyScript(id)).toString('hex');
  assert.equal(script, `0c14${id.toString('hex')}12c0150c067665726966790c14${reverseHex(CORE_HASH)}41627d5b52`);
  assert.equal(Buffer.from(nativeSdk.proxyScript(id)).toString('hex'), script);
  const display = toDisplayHash160(Buffer.from(hash160Hex(script), 'hex'));
  assert.equal(display, nativeSdk.toDisplayHash160(Buffer.from(hash160Hex(script), 'hex')));
  assert.equal(getScriptHashFromAddress(getAddressFromScriptHash(display)), display.slice(2));
  assert.throws(() => proxyScript(Buffer.alloc(20)));
});

test('invokeReadFunction posts an invokefunction payload', async () => {
  const calls = [];
  const originalFetch = globalThis.fetch;
  globalThis.fetch = async (url, options) => {
    calls.push([url, options]);
    return {
      ok: true,
      status: 200,
      async json() {
        return { result: { state: 'HALT', stack: [] } };
      },
    };
  };

  try {
    const result = await invokeReadFunction('https://rpc.example.org', '0xabc', 'getThing', [
      { type: 'Hash160', value: '0011' },
    ]);

    assert.deepEqual(result, { state: 'HALT', stack: [] });
    assert.equal(calls.length, 1);
    const [url, options] = calls[0];
    assert.equal(url, 'https://rpc.example.org');
    assert.equal(options.method, 'POST');
    const payload = JSON.parse(options.body);
    assert.equal(payload.method, 'invokefunction');
    assert.deepEqual(payload.params, ['0xabc', 'getThing', [{ type: 'Hash160', value: '0011' }]]);
  } finally {
    globalThis.fetch = originalFetch;
  }
});
