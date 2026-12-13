import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

import {
  resolveSameOriginApiEndpoint,
  isSameOriginApiEndpoint,
} from '../src/utils/sameOriginEndpoint.js';

// F-15 (re-verified from code): the client's credential-carrying API calls —
// relay broadcast (a fully-signed transaction), DID verification and DID
// notifications (the Web3Auth idToken bearer credential) — used to accept
// arbitrary absolute endpoints, so a misconfigured or attacker-influenced
// endpoint could ship those credentials to a third-party origin. The guard
// below must fail closed BEFORE any fetch: root-relative paths pass, absolute
// URLs pass only when provably same-origin, everything else is refused.

const APP_LOCATION = { origin: 'https://app.example' };

test('F-15: root-relative endpoints are same-origin by construction', () => {
  const result = resolveSameOriginApiEndpoint('/api/relay-transaction', { location: APP_LOCATION });
  assert.deepEqual(result, { ok: true, value: '/api/relay-transaction' });
  assert.equal(isSameOriginApiEndpoint('/api/relay-transaction', { location: APP_LOCATION }), true);
});

test('F-15: an absolute URL is allowed only when its origin matches the runtime origin', () => {
  assert.deepEqual(
    resolveSameOriginApiEndpoint('https://app.example/api/relay-transaction', { location: APP_LOCATION }),
    { ok: true, value: 'https://app.example/api/relay-transaction' },
    'the app\'s own origin is fine',
  );
  assert.equal(
    resolveSameOriginApiEndpoint('https://evil.example/api/relay-transaction', { location: APP_LOCATION }).reason,
    'cross_origin',
    'a third-party origin is refused',
  );
  assert.equal(
    resolveSameOriginApiEndpoint('http://app.example/api/relay-transaction', { location: APP_LOCATION }).reason,
    'cross_origin',
    'an http downgrade is a different origin',
  );
});

test('F-15: cross-origin-in-disguise and malformed endpoints fail closed', () => {
  assert.equal(resolveSameOriginApiEndpoint('', { location: APP_LOCATION }).reason, 'empty');
  assert.equal(resolveSameOriginApiEndpoint('   ', { location: APP_LOCATION }).reason, 'empty');
  assert.equal(resolveSameOriginApiEndpoint('//evil.example/relay', { location: APP_LOCATION }).reason, 'protocol_relative');
  assert.equal(resolveSameOriginApiEndpoint('javascript:alert(1)', { location: APP_LOCATION }).reason, 'unsupported_protocol');
  assert.equal(resolveSameOriginApiEndpoint('not a url at all', { location: APP_LOCATION }).reason, 'unparseable');
});

test('F-15: with no runtime origin an absolute URL can never be proven same-origin and is refused', () => {
  // Node (and any pre-location runtime) cannot prove an absolute URL is
  // same-origin; the guard must refuse rather than trust (fail closed).
  assert.equal(resolveSameOriginApiEndpoint('https://app.example/api', { location: undefined }).reason, 'origin_unavailable');
  assert.equal(resolveSameOriginApiEndpoint('https://app.example/api', {}).reason, 'origin_unavailable');
  assert.equal(
    isSameOriginApiEndpoint('https://app.example/api', { location: undefined }),
    false,
  );
});

test('F-15: the runtime location of the environment is honored when no explicit location is passed', () => {
  const originalLocation = globalThis.location;
  globalThis.location = { origin: 'https://live.example' };
  try {
    assert.equal(isSameOriginApiEndpoint('https://live.example/api/relay-transaction'), true);
    assert.equal(isSameOriginApiEndpoint('https://other.example/api/relay-transaction'), false);
  } finally {
    if (originalLocation === undefined) delete globalThis.location;
    else globalThis.location = originalLocation;
  }
});

test('F-15: didService guards the idToken-carrying endpoint before any fetch', () => {
  // didService imports through the '@/' vite alias, so its guard wiring is
  // pinned from source: the same-origin check must run BEFORE the fetch
  // that ships the idToken, using the shared guard + EC code.
  const didSource = fs.readFileSync(
    path.resolve('src/services/didService.js'),
    'utf8',
  );
  const didGuard = didSource.indexOf('resolveSameOriginApiEndpoint');
  const didFetch = didSource.indexOf('await fetchWithTimeout(endpoint');
  assert.ok(didGuard >= 0, 'didService verifies the endpoint origin');
  assert.ok(didFetch >= 0, 'didService still performs the verification fetch');
  assert.ok(didGuard < didFetch, 'the origin check runs BEFORE the idToken is sent');
  assert.match(didSource, /credentialEndpointNotSameOrigin/, 'refusal uses the shared EC error code');

});
