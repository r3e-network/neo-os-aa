import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import draftOperatorHandler from '../api/draft-operator.js';
import accountMetadataHandler from '../api/account-metadata.js';
import { checkRateLimit, resolveClientIp, resolveRateLimitFailure } from '../api/rateLimiter.js';
function createResponse() {
  return {
    statusCode: 200,
    headers: {},
    payload: null,
    status(code) {
      this.statusCode = code;
      return this;
    },
    setHeader(name, value) {
      this.headers[name.toLowerCase()] = value;
    },
    json(value) {
      this.payload = value;
      return this;
    },
  };
}

test('draft operator API returns Retry-After header when rate limited', async () => {
  const ip = `operator-test-${Date.now()}`;
  for (let i = 0; i < 10; i += 1) {
    await draftOperatorHandler({
      method: 'POST',
      headers: { 'x-forwarded-for': ip },
      socket: { remoteAddress: ip },
      body: {},
    }, createResponse());
  }

  const response = createResponse();
  await draftOperatorHandler({
    method: 'POST',
    headers: { 'x-forwarded-for': ip },
    socket: { remoteAddress: ip },
    body: {},
  }, response);

  assert.equal(response.statusCode, 429);
  assert.equal(response.payload?.error, 'rate_limit_exceeded');
  assert.ok(Number(response.payload?.retryAfter) > 0);
  assert.equal(String(response.headers['retry-after']), String(response.payload?.retryAfter));
});

test('draft operator API does not rate limit the first request for a fresh client IP', async () => {
  const ip = `operator-first-${Date.now()}`;
  const response = createResponse();
  await draftOperatorHandler({
    method: 'POST',
    headers: { 'x-forwarded-for': ip },
    socket: { remoteAddress: ip },
    body: {},
  }, response);

  assert.notEqual(response.statusCode, 429);
  assert.notEqual(response.payload?.error, 'rate_limit_exceeded');
});

test('draft operator API rate limit ignores spoofed forwarded-for by default', async () => {
  const socketIp = `operator-socket-${Date.now()}`;
  for (let i = 0; i < 10; i += 1) {
    await draftOperatorHandler({
      method: 'POST',
      headers: { 'x-forwarded-for': `spoofed-operator-${i}` },
      socket: { remoteAddress: socketIp },
      body: {},
    }, createResponse());
  }

  const response = createResponse();
  await draftOperatorHandler({
    method: 'POST',
    headers: { 'x-forwarded-for': 'spoofed-operator-final' },
    socket: { remoteAddress: socketIp },
    body: {},
  }, response);

  assert.equal(response.statusCode, 429);
  assert.equal(response.payload?.error, 'rate_limit_exceeded');
});


test('draft operator claim validates the public key and uses compare-and-set semantics', () => {
  const source = fs.readFileSync(path.resolve('api/draft-operator.js'), 'utf8');

  assert.match(source, /importOperatorPublicKey\(publicKeyJwk\)/);
  assert.match(source, /\.is\('operator_public_key', null\)/);
  assert.match(source, /operator_key_already_claimed|operator_key_claim_failed/);
});

test('draft operator mutations use operator_counter compare-and-set updates', () => {
  const source = fs.readFileSync(path.resolve('api/draft-operator.js'), 'utf8');

  assert.match(source, /\.eq\('operator_counter', expectedCounter\)/);
  assert.match(source, /operator_counter_mismatch/);
});

test('rate limiter trusts only the configured proxy header', () => {
  const snapshot = {
    SA_TRUST_PROXY_HEADERS: process.env.SA_TRUST_PROXY_HEADERS,
    TRUST_PROXY_HEADERS: process.env.TRUST_PROXY_HEADERS,
    SA_TRUST_PROXY_HEADER: process.env.SA_TRUST_PROXY_HEADER,
    TRUST_PROXY_HEADER: process.env.TRUST_PROXY_HEADER,
  };

  process.env.SA_TRUST_PROXY_HEADERS = 'true';
  process.env.SA_TRUST_PROXY_HEADER = 'cf-connecting-ip';
  delete process.env.TRUST_PROXY_HEADERS;
  delete process.env.TRUST_PROXY_HEADER;

  try {
    assert.equal(
      resolveClientIp({
        headers: {
          'x-vercel-forwarded-for': 'spoofed-vercel',
          'x-forwarded-for': 'spoofed-client',
          'x-real-ip': 'spoofed-real-ip',
          'cf-connecting-ip': 'trusted-client',
        },
        socket: { remoteAddress: 'edge-proxy' },
      }),
      'trusted-client',
    );
  } finally {
    for (const [key, value] of Object.entries(snapshot)) {
      if (value == null) delete process.env[key];
      else process.env[key] = value;
    }
  }
});

test('rate limiter refuses generic forwarded-for as a trusted proxy header', () => {
  const snapshot = {
    SA_TRUST_PROXY_HEADERS: process.env.SA_TRUST_PROXY_HEADERS,
    TRUST_PROXY_HEADERS: process.env.TRUST_PROXY_HEADERS,
    SA_TRUST_PROXY_HEADER: process.env.SA_TRUST_PROXY_HEADER,
    TRUST_PROXY_HEADER: process.env.TRUST_PROXY_HEADER,
  };

  process.env.SA_TRUST_PROXY_HEADERS = 'true';
  process.env.SA_TRUST_PROXY_HEADER = 'x-forwarded-for';
  delete process.env.TRUST_PROXY_HEADERS;
  delete process.env.TRUST_PROXY_HEADER;

  try {
    assert.equal(
      resolveClientIp({
        headers: { 'x-forwarded-for': 'spoofed-client' },
        socket: { remoteAddress: 'edge-proxy' },
      }),
      'edge-proxy',
    );
  } finally {
    for (const [key, value] of Object.entries(snapshot)) {
      if (value == null) delete process.env[key];
      else process.env[key] = value;
    }
  }
});

test('rate limiter requires a socket or explicitly configured trusted proxy header', () => {
  const snapshot = {
    SA_TRUST_PROXY_HEADERS: process.env.SA_TRUST_PROXY_HEADERS,
    TRUST_PROXY_HEADERS: process.env.TRUST_PROXY_HEADERS,
    SA_TRUST_PROXY_HEADER: process.env.SA_TRUST_PROXY_HEADER,
    TRUST_PROXY_HEADER: process.env.TRUST_PROXY_HEADER,
  };

  delete process.env.SA_TRUST_PROXY_HEADERS;
  delete process.env.TRUST_PROXY_HEADERS;
  delete process.env.SA_TRUST_PROXY_HEADER;
  delete process.env.TRUST_PROXY_HEADER;

  try {
    assert.equal(
      resolveClientIp({
        headers: { 'x-forwarded-for': 'spoofed-client' },
      }),
      '',
    );
  } finally {
    for (const [key, value] of Object.entries(snapshot)) {
      if (value == null) delete process.env[key];
      else process.env[key] = value;
    }
  }
});

test('rate limiter rejects missing client identity instead of using a shared bucket', async () => {
  const rate = await checkRateLimit('');

  assert.equal(rate.allowed, false);
  assert.equal(rate.error, 'client_identity_unavailable');
});

test('rate limiter formats missing client identity without retry-after', () => {
  const failure = resolveRateLimitFailure({
    allowed: false,
    error: 'client_identity_unavailable',
    retryAfter: 60,
  });

  assert.equal(failure.statusCode, 400);
  assert.equal(failure.error, 'client_identity_unavailable');
  assert.equal(failure.retryAfter, 0);
});

function metadataEnvSnapshot() {
  const keys = [
    'SUPABASE_URL', 'VITE_SUPABASE_URL', 'SUPABASE_SERVICE_ROLE_KEY',
    'SA_RELAY_TESTNET_RPC_URL', 'SA_RELAY_RPC_URL', 'VITE_SA_RPC_URL', 'VITE_NEO_RPC_URL',
    'SA_RELAY_TESTNET_ALLOWED_HASH', 'SA_RELAY_ALLOWED_HASH', 'VITE_SA_HASH_TESTNET', 'VITE_SMART_ACCOUNT_HASH_TESTNET',
    'VITE_SA_NETWORK', 'MORPHEUS_NETWORK',
  ];
  return Object.fromEntries(keys.map((key) => [key, process.env[key]]));
}

function restoreEnv(snapshot) {
  for (const [key, value] of Object.entries(snapshot)) {
    if (value == null) delete process.env[key];
    else process.env[key] = value;
  }
}

function stubMetadataNetwork() {
  const originalFetch = globalThis.fetch;
  const calls = { reads: 0 };
  globalThis.fetch = async (url, cfg) => {
    const target = String(url);
    if (target.includes('/rest/v1/') && (!cfg?.method || cfg.method === 'GET')) {
      calls.reads += 1;
      return {
        ok: true,
        status: 200,
        json: async () => ([]),
        text: async () => '[]',
        headers: { get: () => 'application/json' },
      };
    }
    throw new Error(`unexpected fetch in metadata test: ${target}`);
  };
  return {
    calls,
    restore() { globalThis.fetch = originalFetch; },
  };
}

test('account metadata reads remain open without a control proof', async () => {
  const snapshot = metadataEnvSnapshot();
  process.env.SUPABASE_URL = 'https://stub.supabase.co';
  process.env.SUPABASE_SERVICE_ROLE_KEY = 'service-role-key';

  const originalFetch = globalThis.fetch;
  let restGetCalled = false;
  globalThis.fetch = async (url) => {
    if (String(url).includes('/rest/v1/')) restGetCalled = true;
    return {
      ok: true,
      status: 200,
      json: async () => ({ description: 'public', logo_url: '', metadata_uri: '', updated_at: null }),
      text: async () => JSON.stringify({ description: 'public', logo_url: '', metadata_uri: '', updated_at: null }),
      headers: { get: () => 'application/json' },
    };
  };

  const response = createResponse();
  try {
    await accountMetadataHandler({
      method: 'POST',
      headers: { 'x-forwarded-for': `metadata-read-${Date.now()}` },
      socket: { remoteAddress: `metadata-read-${Date.now()}` },
      body: { action: 'get', accountIdHash: 'ef'.repeat(20) },
    }, response);
  } finally {
    globalThis.fetch = originalFetch;
    restoreEnv(snapshot);
  }

  assert.equal(response.statusCode, 200);
  assert.equal(response.payload?.ok, true);
  assert.equal(restGetCalled, true);
});

test('gitignore quarantines local testnet secret artifacts', () => {
  const source = fs.readFileSync(path.resolve('..', '.gitignore'), 'utf8');

  assert.match(source, /tests\/\.env\.testnet/);
  assert.match(source, /tests\/VALIDATION_SUMMARY\.md/);
  assert.match(source, /tests\/MIXED_VERIFICATION_PLAN\.md/);
  assert.match(source, /tests\/mixed-verification-test\.js/);
  assert.match(source, /tests\/run-mixed-verification\.js/);
});
