#!/usr/bin/env node
/**
 * Renders a self-contained SmartAccount Witness-First whitepaper HTML document to A4 PDF
 * via Playwright Chromium without invoking external Office/WPS processes.
 */
import fs from 'node:fs';
import { createInterface } from 'node:readline';
import path from 'node:path';
import { createRequire } from 'node:module';
import { pathToFileURL } from 'node:url';

const require = createRequire(import.meta.url);

function parseArgs(argv) {
  const out = { headerFooter: true };
  for (let i = 2; i < argv.length; i += 1) {
    const flag = argv[i];
    if (flag === '--html' || flag === '--pdf' || flag === '--title') {
      out[flag.slice(2)] = argv[i + 1];
      i += 1;
    } else if (flag === '--no-header-footer') {
      out.headerFooter = false;
    } else {
      throw new Error(`Unknown flag: ${flag}`);
    }
  }
  if (!out.html || !out.pdf) {
    throw new Error('Usage: render_whitepaper_pdf.mjs --html <file> --pdf <file> [--title <text>] [--no-header-footer]');
  }
  return out;
}


const repoRoot = path.resolve(path.dirname(new URL(import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')), '..');
const { chromium } = require(path.join(repoRoot, 'frontend/node_modules/playwright'));

async function render(page, args) {
  const htmlPath = path.resolve(args.html);
  const pdfPath = path.resolve(args.pdf);
  const headerTitle = (args.title || 'Neo N3 SmartAccount Witness-First').replace(/[<>&"]/g, '');
  fs.mkdirSync(path.dirname(pdfPath), { recursive: true });
  await page.goto(pathToFileURL(htmlPath).href, { waitUntil: 'load' });
  await page.evaluate(() => document.fonts?.ready);
  const chinese = await page.evaluate(() => document.documentElement.lang === 'zh-CN');
  const series = await page.evaluate(() => document.querySelector('.cover-tag span')?.textContent || 'NEO N3');
  const status = chinese ? '协议草案 · 公共网络尚未激活' : 'Draft · Unactivated on Public Networks';
  await page.pdf({
    path: pdfPath,
    format: 'A4',
    printBackground: true,
    preferCSSPageSize: true,
    displayHeaderFooter: args.headerFooter,
    ...(args.headerFooter
      ? {
          headerTemplate: `<div style="width:100%;font-size:10px;color:#385d55;padding:0 16mm;display:flex;justify-content:space-between;font-family:'Microsoft YaHei','Segoe UI',sans-serif;"><span>${headerTitle}</span><span>${series}</span></div>`,
          footerTemplate: `<div style="width:100%;font-size:10px;color:#385d55;padding:0 16mm;display:flex;justify-content:space-between;font-family:'Microsoft YaHei','Segoe UI',sans-serif;"><span>${status}</span><span><span class="pageNumber"></span> / <span class="totalPages"></span></span></div>`,
          margin: { top: '18mm', bottom: '18mm', left: '15mm', right: '15mm' },
        }
      : {
          margin: { top: '0mm', bottom: '0mm', left: '0mm', right: '0mm' },
        }),
  });
}

const browser = await chromium.launch({ headless: true });
try {
  const page = await browser.newPage({ viewport: { width: 1240, height: 1754 } });
  if (process.argv[2] === '--stream') {
    // The generator resolves the contents page between requests.
    for await (const line of createInterface({ input: process.stdin })) {
      await render(page, JSON.parse(line));
      process.stdout.write('printed\n');
    }
  } else {
    await render(page, parseArgs(process.argv));
  }
} finally {
  await browser.close();
}
