import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { once } from 'node:events';
import { createServer } from 'node:http';
import test from 'node:test';
import { apiFetch } from '../../frontend/api/outboundFetch.js';
import { createNativeAccountInspector } from '../../frontend/src/features/native/nativeWorkspace.js';
import { fetchWithTimeout } from '../../frontend/src/utils/fetchWithTimeout.js';
import { A, I, N, accountId, accountLookupScript, createNativeFixture, memberClassicKeyHash, protocolScript, trust } from '../../frontend/tests/fixtures/nativeRpcFixture.js';

async function loopback(t, respond) {
  const requests = [];
  const server = createServer(async (request, response) => {
    const chunks = [];
    for await (const chunk of request) chunks.push(chunk);
    const recorded = { method: request.method, body: Buffer.concat(chunks).toString('utf8') };
    requests.push(recorded);
    try {
      respond(recorded, response);
    } catch {
      response.writeHead(500).end();
    }
  });
  server.listen(0, '127.0.0.1');
  await once(server, 'listening');
  t.after(() => new Promise((resolve, reject) => {
    server.close((error) => (error ? reject(error) : resolve()));
    server.closeAllConnections();
  }));
  return { url: `http://127.0.0.1:${server.address().port}/rpc`, requests };
}

function rpcEndpoint(t, fixture, redirect) {
  return loopback(t, (request, response) => {
    const { jsonrpc, id, method, params } = JSON.parse(request.body);
    if (redirect && method === 'invokescript' && fixture.calls.some(([prior]) => prior === 'invokescript')) {
      response.writeHead(redirect.status, { location: redirect.url }).end();
      return;
    }
    const payload = JSON.stringify({ jsonrpc, id, result: fixture.send(method, params) });
    response.writeHead(200, { 'content-type': 'application/json' }).end(payload);
  });
}

function assertAccountLookupPost(requests) {
  const scriptCalls = requests
    .map(({ method, body }) => ({ method, body: JSON.parse(body) }))
    .filter(({ body }) => body.method === 'invokescript');
  assert.ok(scriptCalls.length >= 2, 'protocol check and account lookup must reach the configured RPC');
  for (const [i, hex] of [protocolScript, accountLookupScript].entries()) {
    const { method, body } = scriptCalls[i];
    assert.equal(method, 'POST');
    assert.equal(body.jsonrpc, '2.0');
    assert.deepEqual(body.params, [Buffer.from(hex, 'hex').toString('base64')]);
  }
}

test('native account lookup succeeds against the configured loopback JSON-RPC endpoint', async (t) => {
  const fixture = createNativeFixture();
  const source = await rpcEndpoint(t, fixture);
  const inspection = await createNativeAccountInspector({ ...trust, endpoint: source.url }).lookup(accountId);
  assert.equal(inspection.accountId, accountId);
  assert.equal(inspection.network.magic, fixture.state.magic);
  assert.equal(inspection.account.status, 'Threshold 2-of-2');
  assert.equal(inspection.pqStatus.pqProtected, true);
  assert.deepEqual(inspection.balances, { neo: '17', gas: '2.00000001' });
  assertAccountLookupPost(source.requests);
});

for (const status of [307, 308]) {
  test(`native account lookup does not forward its RPC POST on HTTP ${status}`, async (t) => {
    const fixture = createNativeFixture();
    const target = await loopback(t, (_, response) => response.writeHead(200).end());
    const source = await rpcEndpoint(t, fixture, { status, url: target.url });
    await assert.rejects(createNativeAccountInspector({ ...trust, endpoint: source.url }).lookup(accountId), (error) => {
      assert.deepEqual(target.requests, [], 'the redirect destination must not receive an account lookup request or body');
      assert.match(error.message, /RPC invokescript could not be reached/);
      return true;
    });
    assertAccountLookupPost(source.requests);
  });
}

test('shared outbound transports refuse redirect replay of POST bodies', async (t) => {
  const payload = JSON.stringify({ jsonrpc: '2.0', id: 1, method: 'getversion', params: [] });
  const transports = [['browser fetch', fetchWithTimeout], ['server fetch', apiFetch]];
  for (const status of [307, 308]) {
    for (const [name, send] of transports) {
      await t.test(`${name}, HTTP ${status}`, async (sub) => {
        const target = await loopback(sub, (_, response) => response.writeHead(200).end());
        const source = await loopback(sub, (_, response) => response.writeHead(status, { location: target.url }).end());
        await assert.rejects(send(source.url, { method: 'POST', redirect: 'follow', body: payload }));
        assert.deepEqual(target.requests, []);
        assert.deepEqual(source.requests, [{ method: 'POST', body: payload }]);
      });
    }
  }
});

test('native account inspector rejects credentials, queries and fragments before reaching RPC', async (t) => {
  const source = await loopback(t, (_, response) => response.writeHead(500).end());
  for (const suffix of ['?token=1', '#frag']) {
    assert.throws(
      () => createNativeAccountInspector({ ...trust, endpoint: `${source.url}${suffix}` }),
      /credentials, query strings and fragments/,
    );
  }
  const authed = source.url.replace('http://', 'http://user:pass@');
  assert.throws(
    () => createNativeAccountInspector({ ...trust, endpoint: authed }),
    /credentials, query strings and fragments/,
  );
  assert.equal(source.requests.length, 0);
});

test('discoverAccount getAccountWithPqStatus and verifyOffchainLogin enforce live authority and network pinning over loopback JSON-RPC', async (t) => {
  const nativeSdk = createRequire(import.meta.url)('../../sdk/js/src/native/smartAccount.js');
  const fixture = createNativeFixture();
  fixture.state.recovery = A([I(0), I(0), A([]), N]);
  const baseSend = fixture.send;
  fixture.send = (method, params) => {
    if (method === 'invokescript') {
      const script = Buffer.from(params[0], 'base64');
      if (script.includes('getRecovery')) {
        const { recovery, protocol, proxy, account } = fixture.state;
        const stack = script.includes('getAccountAddress') ? [recovery, protocol, proxy, account] : [recovery, protocol, account];
        return { state: 'HALT', stack };
      }
    }
    if (method === 'invokefunction') {
      const fnName = params[1];
      const args = params[2] ?? [];
      if (fnName === 'getProtocolInfo') return { state: 'HALT', stack: [fixture.state.protocol] };
      if (fnName === 'getAccountAddress') return { state: 'HALT', stack: [fixture.state.proxy] };
      if (fnName === 'getAccount') return { state: 'HALT', stack: [fixture.state.account] };
      if (fnName === 'getRecovery') return { state: 'HALT', stack: [fixture.state.recovery] };
      if (fnName === 'getKey') {
        const khHex = Buffer.from(args[0].value, 'base64').toString('hex');
        return { state: 'HALT', stack: [fixture.state.keys.get(khHex) ?? { type: 'Any', value: null }] };
      }
      if (fnName === 'verifyMessage') return { state: 'HALT', stack: [{ type: 'Boolean', value: true }] };
    }
    return baseSend(method, params);
  };
  const source = await rpcEndpoint(t, fixture);
  const rpcTransport = async (method, params) => {
    const res = await fetchWithTimeout(source.url, {
      method: 'POST',
      headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ jsonrpc: '2.0', id: 1, method, params }),
    });
    const json = await res.json();
    return json.result;
  };
  const unsupported = await fetchWithTimeout(source.url, {
    method: 'POST', body: JSON.stringify({ jsonrpc: '2.0', id: 0, method: 'unsupported', params: [] }),
  });
  assert.equal(unsupported.status, 500);
  const network = {
    networkMagic: Number(trust.magic),
    genesisHash: `0x${trust.genesis}`,
    activationHeight: Number(trust.activation),
  };
  const chain = await nativeSdk.discoverAccount(rpcTransport, network);
  const accWire = nativeSdk.fromDisplayHash160(`0x${accountId}`);
  const statusBundle = await chain.getAccountWithPqStatus(accWire);
  assert.equal(statusBundle.pqStatus.pqProtected, true);

  await t.test('mixed roster and address-only rebinding preserve the live epoch over HTTP', async () => {
    const grouped = await nativeSdk.discoverAccount(rpcTransport, network, { batchAccountReads: true });
    const start = source.requests.length;
    assert.deepEqual(await grouped.getAccountWithPqStatus(accWire), statusBundle);
    const binding = await nativeSdk.verifySpareDeviceRebinding(grouped, {
      receivingAddress: fixture.address,
      candidateSchemeId: 1,
      candidateKeyHash: nativeSdk.fromHex(memberClassicKeyHash, 32),
    });
    assert.equal(binding.role, 'threshold-member');
    assert.equal(binding.epoch, 9007199254740993n);
    assert.deepEqual(binding.pqStatus, statusBundle.pqStatus);
    assert.deepEqual(source.requests.slice(start).map(r => JSON.parse(r.body).method),
      ['invokescript', 'invokescript', 'getstorage', 'invokescript', 'invokescript']);
  });

  // Missing expectedEpoch/expectedRosterGen fails closed unless allowUnpinnedAuthority: true
  await assert.rejects(
    nativeSdk.verifyOffchainLogin(chain, {
      accountId: accWire,
      appDomain: 'app.neo.org',
      payloadHash: new Uint8Array(32).fill(0x11),
      proof: new Uint8Array(65),
    }),
    /expectedEpoch and expectedRosterGen/,
  );

  // Wrong networkMagic fails closed cleanly
  const badMagic = await nativeSdk.verifyOffchainLogin(chain, {
    accountId: accWire,
    appDomain: 'app.neo.org',
    payloadHash: new Uint8Array(32).fill(0x11),
    proof: new Uint8Array(65),
    expectedEpoch: 9007199254740993n,
    expectedRosterGen: 2n,
    expectedNetworkMagic: Number(trust.magic) + 1,
  });
  assert.equal(badMagic.verified, false);
  assert.match(badMagic.reason, /Network magic mismatch/);

  // Exact match succeeds via loopback verifyMessage invoke
  const good = await nativeSdk.verifyOffchainLogin(chain, {
    accountId: accWire,
    appDomain: 'app.neo.org',
    payloadHash: new Uint8Array(32).fill(0x11),
    proof: new Uint8Array(65),
    expectedEpoch: 9007199254740993n,
    expectedRosterGen: 2n,
    expectedNetworkMagic: Number(trust.magic),
  });
  assert.equal(good.verified, true);

  // A threshold account cannot silently spend using the retained custody key.
  const input = { accountId: accWire, script: Uint8Array.of(0x11) };
  await assert.rejects(nativeSdk.prepareSingleKeyTransaction(chain, input), /single-key account/);
  const [exists, scheme, kh] = fixture.state.account.value;
  const epoch = 9007199254740994n;
  fixture.state.account = A([exists, scheme, kh, I(0), I(epoch), I(3), I(0), A([]), N, I(0)]);
  const payment = await nativeSdk.prepareSingleKeyTransaction(chain, input);
  const rawHash = Uint8Array.from({ length: 32 }, (_, i) => i);
  assert.equal(payment.schemeId, 4);
  assert.equal(payment.taggedPublicKey.length, 1953);
  assert.deepEqual(payment.receivingAddress, nativeSdk.proxyAddress(accWire));
  assert.deepEqual(payment.signingDigest(rawHash), nativeSdk.txDigest(Number(trust.magic), accWire, epoch, 3n, rawHash));
  fixture.state.keys.clear();
  await assert.rejects(nativeSdk.prepareSingleKeyTransaction(chain, input), /registered key/);
});
