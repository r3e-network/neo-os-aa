import assert from 'node:assert/strict';
import test from 'node:test';
import fs from 'node:fs';
import relay from '../api/relay-transaction.js';
import metadata from '../api/account-metadata.js';
import operator from '../api/draft-operator.js';
import { createOperatorMutationTransport } from '../src/features/operations/operatorMutationTransport.js';

function response() {
  return {
    code: 0, body: null, headers: {},
    setHeader(name, value) { this.headers[name.toLowerCase()] = value; },
    status(code) { this.code = code; return this; },
    json(body) { this.body = body; return this; },
  };
}

async function assertNoFetch(t, operation) {
  const fetch = t.mock.method(globalThis, 'fetch', async () => { throw new Error('unexpected outbound request'); });
  await operation();
  assert.equal(fetch.mock.callCount(), 0);
}

test('relay refuses simulation, sponsorship and raw forwarding with or without retired env switches', async (t) => {
  const switches = ['SA_RELAY_ALLOW_RAW_FORWARD', 'SA_RELAY_MAINNET_ALLOW_RAW_FORWARD', 'SA_RELAY_ALLOW_UNSPONSORED', 'SA_RELAY_INCLUDE_RAW_ERRORS', 'SA_RELAY_ALLOW_CLIENT_NETWORK', 'VITE_SA_RELAY_RAW_ENABLED', 'VITE_SA_RELAY_META_ENABLED'];
  const prior = Object.fromEntries(switches.map((key) => [key, process.env[key]]));
  t.after(() => {
    for (const [key, value] of Object.entries(prior)) {
      if (value === undefined) delete process.env[key]; else process.env[key] = value;
    }
  });
  await assertNoFetch(t, async () => {
    for (const enabled of [false, true]) {
      for (const key of switches) process.env[key] = enabled ? '1' : '0';
      for (const body of [null, {}, { rawTx: 'aa' }, { raw_transaction: 'aa' }, { simulate: true, metaInvocation: {} }, { paymaster: {}, meta_invocation: {} }, { nativeOperation: { version: 7 } }]) {
        const res = response();
        await relay({ method: 'POST', body }, res);
        assert.equal(res.code, 410);
        assert.equal(res.body.error, 'smart_account_relay_retired');
        assert.equal(res.headers['cache-control'], 'no-store');
      }
    }
    const unread = response();
    await relay({ method: 'POST', get body() { throw new Error('relay must not read a submission'); } }, unread);
    assert.equal(unread.code, 410);
    const get = response();
    await relay({ method: 'GET' }, get);
    assert.equal(get.code, 405);
    assert.equal(get.headers.allow, 'POST');
  });
});

test('metadata and archive transaction mutations reject before reading proofs or authenticating', async (t) => {
  await assertNoFetch(t, async () => {
    const res = response();
    await metadata({ method: 'POST', headers: {}, body: { action: 'upsert', get idToken() { throw new Error('must not authenticate'); }, get ownerProof() { throw new Error('must not verify legacy control proofs'); } } }, res);
    assert.equal(res.code, 410);
    assert.equal(res.body.error, 'account_metadata_write_retired');
    for (const mutation of ['setStatus', 'setRelayPreflight', 'appendSubmissionReceipt', 'appendSignature', 'appendActivity', 'broadcast']) {
      const res = response();
      const body = { action: 'mutate', mutation, get signature() { throw new Error('must not authenticate'); } };
      await operator({ method: 'POST', body }, res);
      assert.equal(res.code, 410);
      assert.equal(res.body.error, 'draft_transaction_mutation_retired');
    }
  });
});

test('browser archive transport refuses a retired action before key storage, claim or signing', async () => {
  let interactions = 0;
  const transport = createOperatorMutationTransport({
    keyStore: { read() { interactions += 1; }, write() { interactions += 1; } },
    fetchImpl() { interactions += 1; },
  });
  await assert.rejects(transport.run({ shareSlug: 'record', accessSlug: 'operator', mutation: 'setStatus' }), /only support access-link management/);
  assert.equal(interactions, 0);
});

test('archive transport does not send operator capabilities to a cross-origin endpoint', async () => {
  let interactions = 0;
  const transport = createOperatorMutationTransport({
    endpoint: 'https://unrelated.example/api/draft-operator',
    keyStore: { read() { interactions += 1; }, write() { interactions += 1; } },
    fetchImpl() { interactions += 1; },
  });
  await assert.rejects(transport.run({ shareSlug: 'record', accessSlug: 'operator', mutation: 'rotateOperatorLink' }), /credential_endpoint_not_same_origin/);
  assert.equal(interactions, 0);
});

test('archive links are still routed, but the view has no wallet or transaction execution dependencies', () => {
  const router = fs.readFileSync(new URL('../src/router/index.js', import.meta.url), 'utf8');
  assert.match(router, /tx\/:draftId/);
  assert.match(router, /transaction-info\/:txid/);
  const view = fs.readFileSync(new URL('../src/views/TransactionInfoView.vue', import.meta.url), 'utf8');
  assert.match(view, /store\.loadDraft\(slug, \{ accessSlug \}\)/);
  assert.match(view, /ownsLinks/);
  assert.match(view, /OperatorKeyBackupPanel/);
  assert.doesNotMatch(view, /useWalletConnection|metaTx|operation_body\.(args|script)|appendSignature|executeBroadcast|relayTransaction|buildRelay|signUserOp/);
});
