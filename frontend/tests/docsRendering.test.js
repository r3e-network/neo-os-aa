import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { isBlockedNodeName, shouldStripAttribute } from '../src/features/docs/rendering.js';

const frontend = fileURLToPath(new URL('..', import.meta.url));
const root = path.dirname(path.resolve(frontend));
const read = (name) => fs.readFileSync(path.join(frontend, name), 'utf8');
const repo = (name) => fs.readFileSync(path.join(root, name), 'utf8');
const help = (name) => read(`src/assets/docs/${name}.md`);
const pkg = () => JSON.parse(read('package.json'));

test('reader strips executable nodes, event handlers and JS URLs, but not safe links', () => {
  for (const name of ['script', 'IFRAME', 'object']) assert.equal(isBlockedNodeName(name), true);
  assert.equal(isBlockedNodeName('div'), false);
  for (const [k, v] of [['onclick', 'alert(1)'], ['href', 'javascript:alert(1)'], ['src', ' JAVASCRIPT:alert(1)']]) {
    assert.equal(shouldStripAttribute(k, v), true);
  }
  for (const [k, v] of [['href', 'https://example.com'], ['class', 'safe-class']]) {
    assert.equal(shouldStripAttribute(k, v), false);
  }
});

test('both indexes route readers to the sole specification, current guides, gates and talks', () => {
  for (const lang of ['', '.zh-CN']) {
    const index = repo(`docs/INDEX${lang}.md`);
    for (const name of ['GUIDE', 'ARCHITECTURE', 'SDK', 'SECURITY', 'OPERATIONS', 'SA-MODULE-PROTOCOL']) {
      assert.ok(index.includes(`(${name}${lang}.md)`), `missing ${name}${lang}`);
      assert.ok(repo(`docs/${name}${lang}.md`).includes('NEO_SmartAccount_Protocol.md'));
    }
    for (const ref of [
      'protocol/NEO_SmartAccount_Protocol.md',
      'protocol/profile.json',
      'engineering/VERIFICATION-AND-GATES.md',
      'protocol/neps/README.md',
      'Neo-SmartAccount-Protocol-Design-zh-CN.pptx',
      'Neo-SmartAccount-Whitepaper-zh-CN.pdf',
    ]) {
      assert.ok(index.includes(ref), ref);
    }
  }
  const gates = repo('docs/engineering/VERIFICATION-AND-GATES.md');
  for (const evidence of ['verify_protocol', 'coq', 'native-smartaccount.manifest.json', 'open-boundaries']) {
    assert.ok(gates.toLowerCase().includes(evidence), evidence);
  }
});

test('the docs registry renders the overview and can load every referenced Markdown file', () => {
  const registry = read('src/features/docs/registry.js');
  assert.match(registry, /@\/assets\/docs\/repo-readme\.md\?raw/);
  const assets = [...registry.matchAll(/@\/assets\/docs\/([^'"?]+\.md)\?raw/g)].map((m) => m[1]);
  assert.ok(assets.length >= 14);
  for (const asset of assets) assert.ok(read('src/assets/docs/' + asset).length > 200, asset);
  assert.match(help('repo-readme'), /protocol\/NEO_SmartAccount_Protocol\.md/);
});

test('rendered lifecycle distinguishes account identity, bootstrap, M-of-N threshold delay and PQ completeness', () => {
  const flow = help('workflow');
  for (const bit of [/60 B/i, /SmartAccount/i, /bootstrapPrefixScript/i, /40,320/, /Transaction\.Nonce/]) {
    assert.match(flow, bit);
  }
  assert.match(help('guide'), /never silently downgrade/i);
  assert.match(help('workspace'), /read-only/i);
  assert.match(help('workspace'), /proxyScript/i);
});

test('the reader shows the current native SDK surface, not arbitrary addresses', () => {
  const sdk = help('sdk-usage');
  assert.match(sdk, /@r3e-network\/neo-smart-account\/native/);
  assert.ok(JSON.parse(repo('sdk/js/package.json')).exports['./native']);
  assert.match(sdk, /discoverAccount|verify_protocol/);
  assert.doesNotMatch(sdk, /0x[0-9a-f]{40}/i, 'the SDK guide contains no literal deployment anchor');
  assert.doesNotMatch(sdk, /discoverV5|prepareCustodyRotation|signCustodyRotation|executeUserOp/);
});

test('the rendered architecture keeps Record Schema 1, the shared 60 B entry point, and the 40,320-block delay distinct', () => {
  const architecture = help('architecture');
  for (const bit of [/record schema \*\*1\*\*/i, /60 B/i, /SmartAccount/i, /DsaTx/i, /DsaAdmin/i, /40,320/]) {
    assert.match(architecture, bit);
  }
  const storage = help('data-flow');
  for (const bit of [/Record Schema 1/i, /0x11/, /0x51/, /0x57/, /0x58/, /0x60/]) {
    assert.match(storage, bit);
  }
  assert.doesNotMatch(architecture, /executeUnified|validateUserOp|executeUserOp|CheckSigGeneric|39 B|two tracks/i);
});

test('quickstart points at runnable sources and explicitly open release conditions', () => {
  const readme = repo('README.md');
  for (const p of [
    'protocol/verify_protocol.py',
    'scripts/check_native_smartaccount_abi.py',
    'scripts/check_requirement_ids.py',
    'docs/SA-NATIVE-OPEN-BOUNDARIES.json',
  ]) {
    assert.ok(readme.includes(p), p);
    assert.ok(fs.existsSync(path.join(root, p)), p);
  }
  assert.match(readme, /cannot authorize/i);
  assert.match(readme, /do not establish public hardfork activation/i);
});

test('DocsView lazy-loads Markdown, renderer and languages, and supports deep links', () => {
  const view = read('src/views/DocsView.vue');
  for (const p of ['marked', 'highlight.js/lib/core', 'highlight.js/lib/languages/bash', 'highlight.js/lib/languages/javascript', 'highlight.js/lib/languages/csharp', 'mermaid']) {
    assert.ok(view.includes(`await import("${p}")`) || view.includes(`await import('${p}')`), p);
  }
  assert.doesNotMatch(view, /await import\(["']highlight\.js["']\)|import mermaid from|sanitizeRenderedHtml\(svg\)/);
  for (const token of ['useRoute', 'useRouter', 'route.query.doc', 'router.replace', 'resolveDocKey']) {
    assert.ok(view.includes(token), token);
  }
});

test('built identity dependency boundaries and browser crypto shims remain pinned', () => {
  const config = read('vite.config.js');
  assert.equal(pkg().scripts['test:bundle:browser'], 'node --test tests/deferredIdentityBundle.browser.mjs');
  assert.match(repo('scripts/verify_repo.sh'), /npm test/);
  assert.ok(pkg().devDependencies['vite-plugin-node-polyfills']);
  assert.match(config, /import \{ nodePolyfills \} from ["']vite-plugin-node-polyfills["']/);
  assert.match(config, /nodePolyfills\(\{/);
  for (const mod of ['crypto', 'buffer', 'process']) assert.match(config, new RegExp(`["']${mod}["']`));
  assert.match(config, /vm:\s*fileURLToPath\(new URL\(["']\.\/src\/shims\/vm\.js["'], import\.meta\.url\)\)/);
  assert.doesNotMatch(config, /include:\s*\[[^\]]*["']vm["']/);
  assert.match(read('src/shims/vm.js'), /runInThisContext/);
  assert.equal(pkg().devDependencies.vite, '^6.4.4');
  assert.match(JSON.parse(read('package-lock.json')).packages['node_modules/vite'].version, /^6\.4\.(?:[4-9]|\d\d+)$|^[7-9]\./);
});

test('server Neon packages stay locked and out of browser imports', () => {
  const lock = JSON.parse(read('package-lock.json'));
  assert.equal(pkg().dependencies['@cityofzion/neon-core'], undefined);
  assert.equal(pkg().dependencies['@cityofzion/neon-js'], '5.9.0');
  for (const name of ['neon-js', 'neon-api', 'neon-core']) {
    const matches = Object.entries(lock.packages).filter(([k]) => k.endsWith(`/@cityofzion/${name}`));
    assert.ok(matches.length, name);
    for (const [, entry] of matches) {
      assert.equal(entry.version, '5.9.0');
      assert.equal(Boolean(entry.dev), false);
    }
  }
  for (const file of fs.readdirSync(path.join(frontend, 'src'), { recursive: true })) {
    if (/\.(?:js|mjs|ts|vue)$/.test(file)) {
      assert.doesNotMatch(read('src/' + file), /(?:from\s*|(?:import|require)\s*\(\s*)["']@cityofzion\/neon-(?:js|core)["']/, file);
    }
  }
});

test('the landing page routes to the native inspector, not an old submission flow', () => {
  const view = read('src/views/HomeView.vue');
  assert.match(view, /Neo N3 SmartAccount/);
  assert.match(view, /native-account/);
  assert.match(view, /read.only/i);
  assert.doesNotMatch(view, /sendrawtransaction|signAndBroadcast/);
});
