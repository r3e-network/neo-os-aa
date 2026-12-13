import { build, createServer, preview } from 'vite';
import { chromium } from 'playwright';
import { mkdir, mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import vercel from '../../vercel.json' with { type: 'json' };
import { trust } from './nativeRpcFixture.js';

const root = fileURLToPath(new URL('../..', import.meta.url));
const headers = Object.fromEntries(vercel.headers.find((rule) => rule.source === '/(.*)').headers.map(({ key, value }) => [key, value]));
export const deploymentCsp = headers['Content-Security-Policy'];
export const hostedRpc = 'https://fixture.neo.coz.io/rpc';
export const localRpc = 'http://127.0.0.1:10332/rpc';

export async function openNativeWorkspace(t, rpc, wrap = (send) => send, { hosted = false } = {}) {
  const scratch = await mkdtemp(hosted ? join(tmpdir(), 'sa-inspector-') : join(root, 'node_modules', '.vite-native-'));
  const options = { host: '127.0.0.1', port: 0 };
  let server;
  let browser;
  t.after(async () => {
    try {
      await browser?.close();
    } finally {
      await server?.close();
      await rm(scratch, { recursive: true, force: true });
    }
  });
  if (hosted) {
    await build({ root, logLevel: 'error', build: { outDir: scratch, emptyOutDir: true } });
    server = await preview({ root, logLevel: 'error', build: { outDir: scratch }, preview: { ...options, headers } });
  } else {
    server = await createServer({ root, cacheDir: scratch, logLevel: 'error', server: { ...options, watch: { ignored: ['**/*'] } } });
    await server.listen();
  }
  browser = await chromium.launch();
  const page = await browser.newPage({ viewport: { width: 1280, height: 1000 } });
  page.setDefaultTimeout(15_000);
  // A fresh Vite cache compiles dependencies on first navigation only.
  page.setDefaultNavigationTimeout(60_000);
  const walletCalls = [];
  const errors = [];
  const attemptedRpc = [];
  await page.exposeFunction('walletProbe', (method) => walletCalls.push(method));
  await page.addInitScript(() => {
    localStorage.setItem('sa_locale', 'en');
    window.nativeCspViolations = [];
    document.addEventListener('securitypolicyviolation', (e) => window.nativeCspViolations.push([e.effectiveDirective, e.blockedURI]));
    window.neo3Dapi = Object.fromEntries(['getAccount', 'getNetwork', 'invoke', 'signMessage'].map((name) => [name, () => window.walletProbe(name)]));
  });
  page.on('pageerror', (error) => errors.push(error.message));
  const loopback = `http://127.0.0.1:${server.httpServer.address().port}`;
  const origin = hosted ? 'https://inspector.fixture.test' : loopback;
  const send = wrap(rpc.send);
  await page.route('**/*', async (route) => {
    const req = route.request();
    const url = new URL(req.url());
    if (url.origin === origin) {
      if (!hosted) return route.continue();
      const response = await route.fetch({ url: loopback + url.pathname + url.search });
      return route.fulfill({ response });
    }
    if ([trust.endpoint, hostedRpc, localRpc, localRpc.replace('http:', 'https:')].includes(url.href)) {
      attemptedRpc.push(url.href);
      const { id, method, params } = req.postDataJSON();
      return route.fulfill({ json: { jsonrpc: '2.0', id, result: await send(method, params) } });
    }
    return route.fulfill({ status: 200, contentType: 'text/css', body: '' });
  });
  const document = await page.goto(`${origin}/native`, { waitUntil: 'domcontentloaded' });
  await page.getByRole('heading', { name: 'Native accounts', exact: true }).waitFor();
  return {
    page,
    errors,
    walletCalls,
    attemptedRpc,
    documentCsp: await document.headerValue('content-security-policy'),
    async fillTrust(endpoint = trust.endpoint) {
      for (const [label, value] of [
        ['RPC endpoint', endpoint],
        ['Expected network magic', trust.magic],
        ['Expected genesis hash', trust.genesis],
        ['Expected SmartAccount activation height (H_SA)', trust.activation],
      ]) {
        await page.getByLabel(label, { exact: true }).fill(value);
      }
    },
    verify: () => page.getByRole('button', { name: 'Verify endpoint' }).click(),
    lookup: () => page.getByRole('button', { name: 'Look up account' }).click(),
    async screenshot(name) {
      const dir = process.env.NATIVE_WORKSPACE_EVIDENCE_DIR;
      if (dir) {
        await mkdir(dir, { recursive: true });
        await page.screenshot({ path: join(dir, name), fullPage: true });
      }
    },
  };
}
