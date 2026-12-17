import test from 'node:test';
import assert from 'node:assert/strict';
import { A, B, H, I, accountId, createNativeFixture, custodyKeyHash, memberClassicKeyHash } from './fixtures/nativeRpcFixture.js';
import { openNativeWorkspace } from './fixtures/nativeBrowser.js';

test('editing a session hash releases the form and preserves a newer localized error', { timeout: 90_000 }, async (t) => {
  const rpc = createNativeFixture();
  const started = Promise.withResolvers();
  const release = Promise.withResolvers();
  let holdSession = false;
  const wrap = (send) => async (method, params) => {
    const result = send(method, params);
    if (holdSession && method === 'invokescript' && result.stack.length === 4) {
      holdSession = false;
      started.resolve();
      await release.promise;
    }
    return result;
  };
  const { page, fillTrust, verify, lookup, walletCalls, errors, screenshot } = await openNativeWorkspace(t, rpc, wrap);
  await fillTrust();
  await verify();
  await page.getByText('Checks passed', { exact: false }).waitFor();
  await page.getByLabel('Account ID').fill(accountId);
  await lookup();
  const field = page.getByLabel('Session key hash (32-byte hex)');
  const submit = page.getByRole('button', { name: 'Inspect session key' });
  await field.fill('aa'.repeat(32));
  holdSession = true;
  await submit.click();
  try {
    await started.promise;
    await field.fill('ab');
    assert.equal(await submit.count(), 1);
    assert.equal(await submit.isEnabled(), true);
    await submit.click();
    await page.getByRole('alert').filter({ hasText: /session key hash/i }).waitFor();
    await page.getByRole('group', { name: /language/i }).getByRole('button').last().click();
    await page.getByRole('alert').filter({ hasText: '64 位十六进制' }).waitFor();
    const summary = await page.getByTestId('native-account-summary').innerText();
    assert.match(summary, /每次签名和管理操作至少需要 1 把后量子密钥/);
    assert.match(summary, /关闭门限，恢复单钥托管/);
    const target = await page.getByTestId('threshold-exit-target').innerText();
    assert.match(target, /生效后的托管密钥/);
    assert.ok(target.includes(custodyKeyHash));
    assert.doesNotMatch(summary, /Every valid|Disable M-of-N/);
  } finally {
    release.resolve();
  }
  await page.waitForLoadState('networkidle');
  assert.equal(await page.getByTestId('native-session-summary').count(), 0);
  assert.equal(await page.getByTestId('native-account-summary').count(), 1);
  const zhField = page.getByLabel('会话密钥哈希（32 字节十六进制）');
  assert.equal(await zhField.getAttribute('aria-invalid'), 'true');
  await screenshot('session-input-zh.png');
  await zhField.fill('bb'.repeat(32));
  assert.equal(await page.getByRole('alert').count(), 0);
  await page.getByRole('button', { name: '查询会话密钥' }).click();
  await page.getByTestId('native-session-summary').waitFor();
  const beforeBatch = rpc.calls.length;
  assert.equal(await zhField.evaluate(el => el.tagName), 'TEXTAREA');
  const inspect = page.getByRole('button', { name: '查询会话密钥' });
  const summaries = page.getByTestId('native-session-summary');
  await zhField.fill(Array.from({ length: 11 }, (_, i) => i.toString(16).repeat(64)).join('\n'));
  await inspect.click();
  await page.getByRole('alert').filter({ hasText: '分批' }).waitFor();
  assert.equal(await summaries.count(), 0);
  assert.equal(rpc.calls.length, beforeBatch);
  rpc.state.sessions.set(memberClassicKeyHash, A([
    I(250), H('d2a4cff31913016155e38e474a2c06d08be276cf'), I('9007199254740993'), I(2), I(2), I(150000000), I(0), B(''),
  ]));
  await page.setViewportSize({ width: 375, height: 800 });
  await zhField.fill([memberClassicKeyHash, '', 'bb'.repeat(32), '0x' + memberClassicKeyHash.toUpperCase()].join('\n'));
  await inspect.click();
  await summaries.nth(1).waitFor();
  assert.equal(await summaries.count(), 2);
  assert.equal(rpc.calls.length - beforeBatch, 6);
  assert.match(await summaries.first().innerText(), /活跃可用/);
  assert.ok((await summaries.first().innerText()).includes(memberClassicKeyHash));
  assert.match(await summaries.last().innerText(), /未查到/);
  assert.ok((await summaries.last().innerText()).includes('bb'.repeat(32)));
  assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
  await screenshot('session-batch-zh.png');
  await zhField.fill(memberClassicKeyHash);
  assert.equal(await summaries.count(), 0);
  assert.deepEqual(walletCalls, []);
  assert.deepEqual(errors, []);
});

test('stale threshold reads cannot expose outdated pending changes across trust edits', { timeout: 90_000 }, async (t) => {
  const rpc = createNativeFixture();
  let hold = false;
  const started = Promise.withResolvers();
  const release = Promise.withResolvers();
  t.after(() => release.resolve());
  const wrap = (send) => async (method, params) => {
    const result = send(method, params);
    if (hold && method === 'invokescript' && result.stack.length === 6) {
      started.resolve();
      await release.promise;
    }
    return result;
  };
  const { page, fillTrust, verify, lookup, walletCalls, errors } = await openNativeWorkspace(t, rpc, wrap);
  await fillTrust();
  await verify();
  await page.getByText('Checks passed', { exact: false }).waitFor();
  await page.getByLabel('Account ID').fill(accountId);
  await lookup();
  await page.getByText('Pending threshold transition').waitFor();

  hold = true;
  await lookup();
  await started.promise;
  await page.getByLabel('Expected network magic').fill('124');
  const response = page.waitForResponse((res) => res.request().postData()?.includes('invokescript'));
  release.resolve();
  await (await response).finished();
  await page.getByTestId('native-account-summary').waitFor({ state: 'detached' });
  assert.equal(await page.getByTestId('native-network-state').innerText(), 'No verified endpoint');

  hold = false;
  rpc.setSingleKey();
  await page.getByLabel('Expected network magic').fill('123');
  await verify();
  await page.getByText('Checks passed', { exact: false }).waitFor();
  await lookup();
  await page.getByRole('heading', { name: 'Single-Key Custody' }).waitFor();
  assert.equal(await page.getByText('Pending threshold transition', { exact: false }).count(), 0);

  rpc.state.gas = A([I(0)]);
  await lookup();
  await page.getByRole('alert').filter({ hasText: 'Invalid GAS balance' }).waitFor();
  assert.equal(await page.getByTestId('native-account-summary').count(), 0);
  assert.deepEqual(walletCalls, []);
  assert.deepEqual(errors, []);
});
