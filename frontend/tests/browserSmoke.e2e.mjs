#!/usr/bin/env node

import test from "node:test";
import assert from "node:assert/strict";
import http from "node:http";
import net from "node:net";
import path from "node:path";
import { spawn } from "node:child_process";
import { fileURLToPath } from "node:url";
import { mkdir, readFile } from "node:fs/promises";
import { chromium } from "playwright";

const MODULE_DIR = path.dirname(fileURLToPath(import.meta.url));
const FRONTEND_DIR = path.resolve(MODULE_DIR, "..");
const REPO_ROOT = path.resolve(FRONTEND_DIR, "..");
const HOST = "127.0.0.1";
const DEFAULT_PORT = Number(process.env.SA_FRONTEND_E2E_PORT || 4173);
const VITE_BIN = path.resolve(FRONTEND_DIR, "node_modules", "vite", "bin", "vite.js");
const E2E_RUN_ID = String(process.env.SA_FRONTEND_E2E_RUN_ID || new Date().toISOString().replace(/[:.]/g, "-"));
const SCREENSHOT_DIR = path.resolve(
  process.env.SA_FRONTEND_E2E_SCREENSHOT_DIR || path.join(REPO_ROOT, ".automation-logs", "frontend-e2e", E2E_RUN_ID),
);

function sleep(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

async function findAvailablePort(startPort, attempts = 50) {
  for (let port = startPort; port < startPort + attempts; port += 1) {
    const available = await new Promise((resolve) => {
      const server = net.createServer();
      server.once("error", () => resolve(false));
      server.once("listening", () => {
        server.close(() => resolve(true));
      });
      server.listen(port, HOST);
    });
    if (available) return port;
  }
  throw new Error(
    `No available preview port found from ${startPort} to ${startPort + attempts - 1}`
  );
}

async function waitForHttpReady(url, timeoutMs = 30_000) {
  const started = Date.now();
  while (Date.now() - started < timeoutMs) {
    const ok = await new Promise((resolve) => {
      const req = http.get(url, (res) => {
        res.resume();
        resolve(res.statusCode >= 200 && res.statusCode < 500);
      });
      req.on("error", () => resolve(false));
      req.setTimeout(2_000, () => {
        req.destroy();
        resolve(false);
      });
    });
    if (ok) return;
    await sleep(300);
  }
  throw new Error(`Timed out waiting for preview server at ${url}`);
}

async function stopProcess(child) {
  if (!child || child.killed) return;
  child.kill("SIGTERM");
  const exited = await new Promise((resolve) => {
    const timer = setTimeout(() => resolve(false), 5_000);
    child.once("exit", () => {
      clearTimeout(timer);
      resolve(true);
    });
  });
  if (!exited) {
    child.kill("SIGKILL");
  }
}

async function startPreviewServer(port) {
  const baseUrl = `http://${HOST}:${port}`;
  const child = spawn(
    process.execPath,
    [VITE_BIN, "preview", "--host", HOST, "--port", String(port), "--strictPort"],
    {
      cwd: FRONTEND_DIR,
      env: { ...process.env, CI: "1" },
      stdio: ["ignore", "pipe", "pipe"],
    }
  );

  let output = "";
  child.stdout.on("data", (chunk) => {
    output += String(chunk);
  });
  child.stderr.on("data", (chunk) => {
    output += String(chunk);
  });

  try {
    await waitForHttpReady(baseUrl);
  } catch (error) {
    await stopProcess(child);
    throw new Error(`${error instanceof Error ? error.message : String(error)}\n${output}`.trim());
  }

  return { child, baseUrl, output: () => output };
}

async function waitForVisible(locator, label, timeoutMs = 30_000) {
  await locator.waitFor({ state: "visible", timeout: timeoutMs });
  assert.equal(await locator.isVisible(), true, `${label} should be visible`);
}

async function ensureScreenshotDir() {
  await mkdir(SCREENSHOT_DIR, { recursive: true });
}

function safeScreenshotName(name) {
  return String(name || "")
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, "-")
    .replace(/^-+|-+$/g, "")
    .slice(0, 80) || "shot";
}

async function captureScreenshot(page, name) {
  await ensureScreenshotDir();
  const filename = `${safeScreenshotName(name)}.png`;
  const filePath = path.join(SCREENSHOT_DIR, filename);
  await page.screenshot({ path: filePath, fullPage: true });
  return filePath;
}

async function checkHomeLayout(page) {
  const home = page.locator('.sa-home-band');
  assert.equal(await home.locator('img[alt=""]').count(), 1, 'decorative artwork');
  await home.locator('img').evaluate(img => img.decode());
  const width = page.viewportSize().width;
  assert.ok(await home.evaluate(el => el.scrollWidth <= el.clientWidth), 'home fits viewport');
  const title = await home.locator('h1').evaluate(el => ({
    size: parseFloat(getComputedStyle(el).fontSize), fits: el.scrollWidth <= el.clientWidth + 1
  }));
  assert.ok(title.fits && title.size >= (width >= 1200 ? 64 : 32), JSON.stringify(title));
  for (const link of await home.getByRole('link').all()) {
    const box = await link.boundingBox();
    assert.ok(box.x >= 0 && box.x + box.width <= width && box.height >= 44, 'visible touch target');
  }
}

test("built app supports read-only inspection, draft archives and bilingual protocol publications", async (t) => {
  const server = await startPreviewServer(await findAvailablePort(DEFAULT_PORT));
  t.after(() => stopProcess(server.child));
  const browser = await chromium.launch({ headless: true });
  t.after(() => browser.close());
  const page = await browser.newPage({ viewport: { width: 1440, height: 960 } });
  const { baseUrl } = server;
  const errors = [];
  const requests = [];
  const publicationRequests = [];
  page.on('pageerror', (error) => errors.push(error.message));
  await page.route('**/*', (route) => route.request().url().startsWith(`${baseUrl}/`) ? route.continue() : route.abort());
  page.on('request', (request) => {
    if (/\.(pdf|pptx|md)$/i.test(new URL(request.url()).pathname)) publicationRequests.push(request.url());
    if (['xhr', 'fetch'].includes(request.resourceType())) requests.push(request.url());
  });
  await page.addInitScript(() => {
    if (!localStorage.getItem('sa_locale')) localStorage.setItem('sa_locale', 'en');
    if (sessionStorage.getItem('smoke_archive_initialized')) return;
    sessionStorage.setItem('smoke_archive_initialized', '1');
    localStorage.setItem('sa_transaction_drafts_local_v1', JSON.stringify({ archived: {
      draft_id: 'archived', share_slug: 'archived', collaboration_slug: 'collaborator', operator_slug: 'operator',
      status: 'draft', operation_body: { method: 'archiveFixture', args: ['should-not-render'] }, signatures: [],
    } }));
  });

  await page.goto(baseUrl, { waitUntil: 'domcontentloaded' });
  await waitForVisible(page.getByRole('heading', { name: 'Neo N3 SmartAccount' }), 'native home headline');
  await checkHomeLayout(page);
  await captureScreenshot(page, 'desktop-home');
  const compareLink = page.locator('.benefits a[href="/docs?doc=compare"]');
  assert.equal(await compareLink.count(), 1, 'address comparison is reachable without an RPC');
  await compareLink.click();
  const comparison = page.locator('.witness-comparison');
  const picker = comparison.getByRole('combobox');
  await waitForVisible(picker, 'local witness comparison');
  const values = () => comparison.locator('[data-size]').allTextContents();
  const ml = ['5,330 B', '3,377 B'];
  const ec = ['163 B', '129 B'];
  const compatibility = comparison.getByRole('checkbox');
  await waitForVisible(compatibility, 'optional comparison with independent scripts');
  assert.equal(await compatibility.isChecked(), false);
  assert.equal(await picker.inputValue(), '9');
  assert.deepEqual(await values(), ['3,142 B', '1,348 B']);
  await picker.selectOption('8');
  assert.deepEqual(await values(), ['352 B', '265 B']);
  await picker.selectOption('3');
  assert.deepEqual(await values(), ['66,745 B', '161 B']);
  assert.match(await comparison.innerText(), /66\.614 GAS.*20 GAS/);
  await picker.selectOption('4');
  assert.doesNotMatch(await comparison.innerText(), /20 GAS/);
  assert.deepEqual(await values(), ml);
  assert.equal(await comparison.locator('.lifecycle li').count(), 3);
  assert.doesNotMatch(await comparison.innerText(), /CheckSigGeneric|39 B|40 B/);
  await captureScreenshot(page, 'shared-script-en');
  await compatibility.check();
  assert.deepEqual(await values(), ml);
  assert.match(await comparison.innerText(), /1,953 B/);
  assert.match(await comparison.innerText(), /1,990 B/);
  assert.equal(await picker.locator('option').count(), 6);
  assert.doesNotMatch(await comparison.innerText(), /CheckSigGeneric|39 B/);
  for (const size of ['40 B', '60 B']) {
    assert.ok((await comparison.innerText()).includes('Verification script · ' + size));
  }
  assert.ok(await picker.evaluate(el => getComputedStyle(el).appearance !== 'none'), 'picker has native affordance');
  const detail = comparison.locator('summary');
  await detail.click();
  assert.match(await comparison.locator('details').innerText(), /3313 \+ 60 \+ 4 = 3,377 B/);
  await detail.click();
  await page.evaluate(() => window.scrollTo({ top: 0, behavior: 'instant' }));
  await page.mouse.move(2, 2);
  await captureScreenshot(page, 'compare-en');
  await comparison.getByRole('heading', { level: 1, name: 'One account, one verification script' }).waitFor();
  const headings = comparison.locator('.paths h2');
  assert.deepEqual(await headings.allTextContents(), ['Traditional account', 'SmartAccount']);
  await picker.selectOption('1');
  assert.equal(await headings.nth(1).innerText(), 'SmartAccount');
  assert.deepEqual(await values(), ec);
  assert.match(await comparison.innerText(), /34 B/);
  await detail.click();
  assert.match(await comparison.locator('details').innerText(), /67 \+ 60 \+ 2 = 129 B/);
  await detail.click();
  assert.match(await comparison.innerText(), /71 B/);
  await page.getByRole('button', { name: '切换到中文' }).click();
  await comparison.getByRole('heading', { level: 1, name: '一个账户，一份验证脚本' }).waitFor();
  assert.equal(await picker.inputValue(), '1');
  assert.equal(await compatibility.isChecked(), true);
  assert.match(await comparison.innerText(), /验证脚本 · 60 B/);
  await picker.selectOption('2');
  assert.deepEqual(await values(), ec);
  await picker.selectOption('4');
  assert.deepEqual(await values(), ml);
  assert.match(await comparison.innerText(), /1,953 B/);
  assert.match(await comparison.innerText(), /1,990 B/);
  assert.deepEqual(await headings.allTextContents(), ['传统账户', 'SmartAccount']);
  assert.match(page.url(), /docs\?doc=compare$/);
  for (const language of ['zh', 'en']) {
    if (language === 'en') await page.getByRole('button', { name: 'Switch to English' }).click();
    for (const width of [320, 390, 768, 1024, 1440]) {
      await page.setViewportSize({ width, height: 960 });
      assert.ok(await comparison.evaluate(el => el.scrollWidth <= el.clientWidth), `comparison fits ${width}`);
      const bars = await comparison.locator('[data-bar]').evaluateAll(rows => rows.map(el => el.getBoundingClientRect().width));
      assert.equal(bars.length, 2);
      bars.forEach((w, i) => assert.ok(w > 0 && Math.abs(w - bars[0] * [5330, 3377][i] / 5330) < 1));
      if (width === 390 && language === 'zh') {
        await page.evaluate(() => window.scrollTo({ top: 0, behavior: 'instant' }));
        await captureScreenshot(page, 'compare-zh');
      }
    }
  }
  await compatibility.uncheck();
  assert.deepEqual(await values(), ml);
  await comparison.locator('a[href="/docs?doc=payments"]').click();
  await waitForVisible(page.getByRole('heading', { name: 'Three transactions from one address' }), 'payments from comparison');
  await page.goBack();
  await waitForVisible(picker, 'back to comparison');
  await page.goBack();
  await waitForVisible(compareLink, 'home after comparison');
  await page.getByRole('link', { name: 'Look up a native account' }).click();
  await waitForVisible(page.getByRole('heading', { name: 'Native accounts', exact: true }), 'native account workspace');
  assert.equal(await page.getByRole('button', { name: 'Look up account' }).isDisabled(), true);
  assert.equal(await page.getByText('No verified endpoint').isVisible(), true);
  assert.equal(await page.locator('.steps a[href="/docs?doc=compare"][target="_blank"]').count(), 1);
  await captureScreenshot(page, 'desktop-native');

  await checkReferences(page, baseUrl);
  await page.goto(`${baseUrl}/tx/archived`, { waitUntil: 'domcontentloaded' });
  await waitForVisible(page.getByRole('heading', { name: 'Archived transaction draft' }), 'archived transaction heading');
  await waitForVisible(page.getByText('archiveFixture', { exact: true }), 'historical transaction reference');
  assert.equal(await page.getByText('should-not-render').count(), 0);
  await page.getByRole('heading', { name: 'Recorded details' }).waitFor();
  assert.equal(await page.locator('main .copy-field').count(), 1);
  await page.setViewportSize({ width: 320, height: 840 });
  await checkReadingLayout(page);
  await page.setViewportSize({ width: 1440, height: 960 });
  assert.equal(await page.getByRole('button', { name: /sign|connect|broadcast|rotate|preflight|relay/i }).count(), 0);
  await page.goto(`${baseUrl}/tx/archived?access=operator`, { waitUntil: 'domcontentloaded' });
  const rotate = page.getByRole('button', { name: 'Rotate collaborator link' });
  await waitForVisible(rotate, 'authorized archive link management');
  await rotate.click();
  await page.getByText(/\?access=collaborator$/).waitFor({ state: 'detached' });
  await waitForVisible(page.locator('main code').filter({ hasText: /\?access=(?!operator$)[a-z0-9-]+$/i }), 'rotated collaborator link');
  assert.equal(await page.getByRole('button', { name: /sign|connect|broadcast|preflight|relay/i }).count(), 0);
  await captureScreenshot(page, 'desktop-archive');
  assert.deepEqual(requests, [], 'no default chain, submission, or authentication calls');

  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(baseUrl, { waitUntil: 'domcontentloaded' });
  await waitForVisible(page.getByRole('heading', { name: 'Neo N3 SmartAccount' }), 'native mobile home');
  await checkHomeLayout(page);
  await captureScreenshot(page, 'mobile-home');
  await page.getByRole('button', { name: '切换到中文' }).click();
  for (const width of [320, 768, 1536]) {
    await page.setViewportSize({ width, height: 1024 });
    await checkHomeLayout(page);
  }
  await page.locator('.sa-home-band .btn-secondary').click();
  await waitForVisible(page.locator('.markdown-body h1'), 'Chinese guide');
  assert.doesNotMatch(await page.locator('.markdown-body p').first().innerText(), /\*\*/);
  await page.getByRole('button', { name: 'Switch to English' }).click();
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(`${baseUrl}/docs`, { waitUntil: 'domcontentloaded' });
  await waitForVisible(page.getByLabel(/Search documentation/i), 'documentation search');
  await captureScreenshot(page, 'mobile-docs');
  await waitForVisible(page.locator('.markdown-body h1'), 'guide article');
  assert.ok(await page.locator('.markdown-body').evaluate(el => el.scrollWidth <= el.clientWidth + 1));
  const guideTable = page.locator('.markdown-body table').first();
  await guideTable.waitFor();
  assert.ok(await guideTable.evaluate(table => table.scrollWidth <= table.parentElement.clientWidth),
    'all three payment columns fit a 390 px phone');
  await page.setViewportSize({ width: 320, height: 844 });
  const overflow = await guideTable.evaluate(table => {
    for (let el = table; el && !el.classList.contains('markdown-body'); el = el.parentElement) {
      if (el.scrollWidth > el.clientWidth && ['auto', 'scroll'].includes(getComputedStyle(el).overflowX)) return true;
    }
    return false;
  });
  assert.equal(overflow, true, 'phone readers can scroll to the last column inside the article');
  const tableRegion = page.locator('.markdown-body .doc-table').first();
  await tableRegion.focus();
  for (let i = 0; i < 12; ++i) await page.keyboard.press('ArrowRight');
  await page.waitForFunction(() => {
    const row = document.querySelector('.markdown-body .doc-table');
    return row.scrollLeft + row.clientWidth >= row.scrollWidth - 1;
  }, null, { timeout: 2000 });
  assert.equal(await page.evaluate(() => window.scrollX), 0);
  await tableRegion.evaluate(el => { el.scrollLeft = 0; el.blur(); });
  await page.evaluate(() => window.scrollTo(0, 0));
  await page.setViewportSize({ width: 390, height: 844 });
  const paymentLink = page.locator('.markdown-body a[href="/docs?doc=payments"]');
  assert.equal(await paymentLink.count(), 1);
  await paymentLink.click();
  for (const locale of ['en', 'zh-CN']) {
    if (locale === 'zh-CN') await page.getByRole('button', { name: '切换到中文' }).click();
    await page.getByRole('heading', { name: locale === 'en' ? 'Three transactions from one address' : '同一地址的三笔交易' }).waitFor();
    const diagrams = page.locator('.mermaid-container');
    await diagrams.locator('svg').nth(1).waitFor();
    assert.equal(await diagrams.count(), 2);
    assert.match(await diagrams.first().textContent(), /CustodyRotated/);
    assert.ok(await diagrams.first().evaluate(el => {
      const lines = [...el.querySelectorAll('line.actor-line')].map(line => line.getBoundingClientRect().left);
      const labels = [...el.querySelectorAll('text.messageText')];
      return lines.length === 3 && labels.length >= 9 && labels.every(text => {
        const { left, right } = text.getBoundingClientRect();
        return lines.every(x => x < left - 4 || x > right + 4);
      });
    }), 'sequence labels clear the lifelines');
    for (const diagram of await diagrams.all()) {
      assert.equal(await diagram.getAttribute('tabindex'), '0');
      assert.ok(await diagram.evaluate(el => {
        const svg = el.querySelector('svg');
        return svg.clientWidth >= svg.viewBox.baseVal.width * 0.95 && el.scrollWidth > el.clientWidth;
      }));
    }
    assert.ok(await page.locator('.markdown-body').evaluate(el => el.scrollWidth <= el.clientWidth + 1));
  }
  await page.getByRole('button', { name: 'Switch to English' }).click();
  const toggle = page.locator('[aria-controls="doc-chapters"]');
  await toggle.click();
  const library = page.getByRole('button', { name: 'Whitepapers & slides', exact: true });
  assert.equal(await library.count(), 1, 'publications chapter is discoverable');
  await library.click();
  await page.waitForURL('**/docs?doc=publications');
  const shelf = page.locator('.publication-shelf');
  await waitForVisible(shelf, 'two independent protocol editions');
  assert.equal(await toggle.getAttribute('aria-expanded'), 'false');
  assert.equal(await page.locator('vite-error-overlay').count(), 0);
  assert.deepEqual(publicationRequests, [], 'no eager document transfers');
  for (const [language, width] of [['en-US', 1440], ['zh-CN', 390]]) {
    await page.setViewportSize({ width, height: width === 390 ? 844 : 950 });
    if (language === 'zh-CN') await page.getByRole('button', { name: '切换到中文' }).click();
    await shelf.getByRole('heading', { level: 1, name: language === 'zh-CN' ? '白皮书与演示' : 'Whitepapers & slides' }).waitFor();
    assert.equal(await shelf.getByRole('link').count(), 6);
    assert.match(page.url(), /docs\?doc=publications$/);
    for (const protocol of ['SmartAccount', 'Post-Quantum']) {
      const section = shelf.locator(`[data-protocol="${protocol}"]`);
      for (const suffix of [`Whitepaper-${language}.pdf`, `Protocol-Design-${language}.pptx`, `Protocol-Design-${language}.script.md`]) {
        const file = `Neo-${protocol}-${suffix}`;
        const link = section.locator(`a[data-file="${file}"]`);
        const url = new URL(await link.getAttribute('href'), page.url());
        assert.equal(url.origin, baseUrl);
        const expected = await readFile(path.join(REPO_ROOT, 'docs', file));
        if (file.endsWith('.pdf')) {
          assert.equal(await link.getAttribute('target'), '_blank');
          const res = await page.request.get(url.href);
          assert.ok(res.ok());
          assert.equal((await res.body()).equals(expected), true, file);
        } else {
          const [download] = await Promise.all([page.waitForEvent('download'), link.click()]);
          assert.equal(download.suggestedFilename(), file);
          assert.equal((await readFile(await download.path())).equals(expected), true, file);
        }
      }
    }
    await shelf.locator('img').evaluateAll(images => Promise.all(images.map(img => img.decode())));
    await page.evaluate(() => window.scrollTo(0, 0));
    await captureScreenshot(page, `publications-${language}`);
    for (const w of [320, 390, 768, 1024, 1440]) {
      await page.setViewportSize({ width: w, height: 950 });
      assert.ok(await shelf.evaluate(el => el.scrollWidth <= el.clientWidth), `shelf fits ${w}`);
      for (const link of await shelf.getByRole('link').all()) {
        const box = await link.boundingBox();
        assert.ok(box.x >= 0 && box.x + box.width <= w && box.height >= 44, `link fits ${w}`);
      }
    }
  }
  await page.getByRole('button', { name: '概览与已验证状态' }).click();
  await page.locator('.markdown-body h1').waitFor();
  const overview = page.locator('.markdown-body');
  assert.doesNotMatch(await overview.innerText(), /docs\/Neo-.*\.(pdf|pptx)/);
  await overview.getByRole('link', { name: '查看鉴权架构' }).click();
  const chart = page.locator('.mermaid-container');
  await chart.locator('svg').waitFor();
  for (const tag of ['0x00', '0x01', '0x02', '0x03', '0x04', 'DirectContract', 'CalledByGuard']) {
    assert.ok((await chart.textContent()).includes(tag), tag);
  }
  const clippedLabels = await chart.locator('foreignObject').evaluateAll(labels => labels
    .filter(label => [...label.querySelectorAll('p')].some(p =>
      p.getBoundingClientRect().bottom > label.getBoundingClientRect().bottom + 1))
    .map(label => label.textContent));
  assert.deepEqual(clippedLabels, [], 'article styles must not clip diagram labels');
  assert.ok(await chart.evaluate(el => el.scrollWidth <= el.clientWidth), 'desktop verification diagram fits');
  await page.goBack();
  await overview.getByRole('link', { name: '白皮书与演示' }).click();
  await waitForVisible(shelf, 'open from overview');
  assert.equal(await page.locator('footer a[href="/docs?doc=publications"]').count(), 1);

  assert.deepEqual(errors, []);
});

async function checkReadingLayout(page) {
  const clipped = await page.locator('main').evaluate(main => [...main.querySelectorAll('section, dl, form, code, h1, h2, button, a')]
    .filter(el => el.clientWidth && el.scrollWidth > el.clientWidth + 1).map(el => el.tagName));
  assert.deepEqual(clipped, []);
  for (const button of await page.locator('main button:visible').all()) {
    const box = await button.boundingBox();
    assert.ok(box.width >= 44 && box.height >= 44, 'tap target fits a finger');
  }
}

async function checkReferences(page, baseUrl) {
  const digits = 'ab12'.repeat(16);
  const main = page.locator('main');
  const txPath = '/transaction-info/';
  const field = main.getByRole('textbox');
  const hash = main.locator('.copy-field code');
  const alert = main.getByRole('alert');
  const submit = main.locator('button[type=submit]');
  const scripts = [];
  const record = request => { if (request.resourceType() === 'script') scripts.push(request.url()); };
  page.on('request', record);
  await page.goto(baseUrl + txPath + 'bad', { waitUntil: 'domcontentloaded' });
  await main.getByRole('heading', { name: 'Transaction reference' }).waitFor();
  assert.equal(await alert.count(), 1, 'malformed hash has an inline explanation');
  assert.equal(await field.inputValue(), 'bad');
  assert.equal(await main.locator('a[target=_blank]').count(), 0);
  await page.getByRole('button', { name: '切换到中文' }).click();
  await alert.getByText(/64 位/).waitFor();
  await field.fill(digits + 'a');
  await submit.click();
  assert.equal(await field.inputValue(), digits + 'a');
  assert.equal(await alert.count(), 1);
  await field.fill(' 0X' + digits + ' ');
  await field.press('Enter');
  await page.waitForURL(baseUrl + txPath + '0x' + digits);
  await hash.waitFor();
  assert.equal(await hash.innerText(), '0x' + digits);
  assert.equal(await alert.count(), 0);
  assert.match(await main.innerText(), /未查询链上状态/);
  const outbound = main.locator('a[target=_blank]');
  assert.ok((await outbound.getAttribute('href')).endsWith('/0x' + digits));
  assert.ok(!scripts.some(url => /TransactionInfoView-|OperatorKeyBackupPanel-/.test(url)), 'hash-only route skips the archive');
  page.off('request', record);
  await page.setViewportSize({ width: 390, height: 844 });
  await checkReadingLayout(page);
  await captureScreenshot(page, 'reference-zh');
  await page.getByRole('button', { name: 'Switch to English' }).click();
  await page.evaluate(() => Object.defineProperty(navigator, 'clipboard', {
    configurable: true, value: { writeText: async () => { throw new DOMException('Denied', 'NotAllowedError'); } },
  }));
  await main.getByRole('button', { name: /Copy transaction hash/i }).click();
  await alert.getByText(/manually/).waitFor();
  await page.evaluate(() => Object.defineProperty(navigator, 'clipboard', {
    configurable: true, value: { writeText: async value => { window.copiedTransaction = value; } },
  }));
  await main.getByRole('button', { name: /Copy transaction hash/i }).click();
  assert.equal(await page.evaluate(() => window.copiedTransaction), '0x' + digits);
  assert.equal(await alert.count(), 0);
  await page.evaluate(() => {
    Object.defineProperty(navigator, 'clipboard', { configurable: true, value: undefined });
    document.execCommand = () => false;
  });
  await main.getByRole('button', { name: /Copy transaction hash/i }).click();
  await alert.getByText(/manually/).waitFor();
  assert.equal(await page.locator('textarea').count(), 0);
  await page.evaluate(() => { document.execCommand = () => { throw new Error('Unsupported'); }; });
  await main.getByRole('button', { name: /Copy transaction hash/i }).click();
  assert.equal(await page.locator('textarea').count(), 0);
  await page.setViewportSize({ width: 1440, height: 960 });
  await main.locator('a[href="/transaction-info"]').click();
  await field.waitFor();
  assert.equal(await alert.count(), 0);
  await submit.click();
  await alert.waitFor();
  await page.goto(baseUrl + '/console');
  const entry = main.locator('a[href="/transaction-info"]');
  await entry.waitFor();
  await entry.click();
  await field.waitFor();
  assert.equal(await field.inputValue(), '');
  await page.goto(baseUrl + '/tx/absent');
  await alert.waitFor();
  await page.getByRole('button', { name: '切换到中文' }).click();
  await alert.getByText(/无法加载归档/).waitFor();
  await main.locator('a[href="/console"]').waitFor();
  await page.goto(baseUrl + '/unavailable-route');
  await main.getByRole('heading', { name: '页面未找到' }).waitFor();
  assert.equal(await main.locator('a[href="/"]').count(), 1);
  assert.equal(await page.locator('link[href*="fonts.googleapis.com"]').count(), 0);
  await page.getByRole('button', { name: 'Switch to English' }).click();
}
