import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import http from 'node:http';

for (const file of await fs.readdir(new URL('./api/', import.meta.url))) {
  if (file.endsWith('.js')) await import(new URL(`./api/${file}`, import.meta.url));
}
const { default: relay } = await import('./api/relay-transaction.js');
const { default: metadata } = await import('./api/account-metadata.js');
const calls = [];
const server = http.createServer((req, res) => {
  calls.push([req.method, req.url]);
  res.setHeader('Content-Type', 'application/json');
  res.end('null');
});
await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
Object.assign(process.env, {
  SUPABASE_URL: `http://127.0.0.1:${server.address().port}`,
  SUPABASE_SERVICE_ROLE_KEY: 'local-test-service-key',
  SA_RELAY_RPC_URL: `http://127.0.0.1:${server.address().port}`,
  SA_RELAY_ALLOW_RAW_FORWARD: '1',
});

function response() {
  return {
    code: 200, body: null,
    status(code) { this.code = code; return this; },
    setHeader() {},
    json(body) { this.body = body; return this; },
  };
}
function request(body) {
  return { method: 'POST', headers: {}, query: {}, body, socket: { remoteAddress: '127.0.0.1' } };
}

try {
  const relayResponse = response();
  await relay(request({ simulate: true, rawTx: 'aa' }), relayResponse);
  assert.equal(relayResponse.code, 410, JSON.stringify(relayResponse.body));

  const writeResponse = response();
  await metadata(request({ action: 'upsert', accountIdHash: '22'.repeat(20) }), writeResponse);
  assert.equal(writeResponse.code, 410, JSON.stringify(writeResponse.body));
  assert.deepEqual(calls, []);

  const readResponse = response();
  await metadata(request({ action: 'get', accountIdHash: '22'.repeat(20) }), readResponse);
  assert.equal(readResponse.code, 200, JSON.stringify(readResponse.body));
  assert.deepEqual(readResponse.body.metadata, { description: '', logo_url: '', metadata_uri: '', updated_at: null });
  assert.equal(calls.length, 1);
  assert.equal(calls[0][0], 'GET');
  assert.match(calls[0][1], /^\/rest\/v1\/sa_account_metadata\?/);
} finally {
  await new Promise((resolve) => server.close(resolve));
}
