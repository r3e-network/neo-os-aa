// Documentation checks use the native ABI projection, never a deployed hash
// or a superseded manifest as evidence of acceptance.
import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { MORPHEUS_PUBLIC_REGISTRY } from '../src/config/generatedMorpheusRegistry.js';

const repoRoot = fileURLToPath(new URL('../..', import.meta.url));
// Normalize CRLF to the repository form, including for the fingerprint file's content pin.
const read = (relative) => fs.readFileSync(path.join(repoRoot, relative), 'utf8').replace(/\r\n?/g, '\n');
const exists = (relative) => fs.existsSync(path.join(repoRoot, relative));
const json = (relative) => JSON.parse(read(relative));
const protocolPath = 'protocol/NEO_SmartAccount_Protocol.md';
const abiPath = 'protocol/smartaccount-native.abi.json';
const nativeAbi = json(abiPath);
const nativeAbiNames = new Set([...nativeAbi.methods, ...nativeAbi.events].map(({name}) => name));

const SKIP_DIRS = new Set(['node_modules', '.git', 'obj', 'bin', 'dist', 'coverage', 'test-results', '.next', '.turbo', '.vercel', 'tmp']);
const skipped = (entry) => entry.isDirectory() && (SKIP_DIRS.has(entry.name) || /^nuget-isolated/.test(entry.name));
const tracked = [];
function walk(dir) {
  for (const entry of fs.readdirSync(path.join(repoRoot, dir), { withFileTypes: true })) {
    if (entry.name.startsWith('.') || skipped(entry)) continue;
    const relative = path.posix.join(dir, entry.name);
    if (entry.isDirectory()) walk(relative);
    else if (entry.isFile()) tracked.push(relative);
  }
}
walk('.');

const nativeSpelling = new Map([...nativeAbiNames].map((name) => [name.toLowerCase(), name]));

// JS examples can name methods of the shipping native SDK, not arbitrary unrelated
// service calls. SDK and shared-client declarations are both legitimate sources.
const sdkMethods = new Set();
for (const file of tracked.filter((file) => /^(?:sdk\/js\/src\/native\/smartAccount\.js|shared\/(?:native\w*|pqKeystore)\.mjs)$/.test(file))) {
  const src = read(file);
  for (const [, name] of src.matchAll(/^\s*(?:export\s+)?(?:(?:const|function|async|static)\s+)+([A-Za-z_]\w*)\s*(?:=\s*(?:async\s*)?\(|\()/gm)) {
    sdkMethods.add(name);
  }
  for (const [, block] of src.matchAll(/return\s+Object\.freeze\(\{([\s\S]*?)\}\);/g)) {
    for (const [, name] of block.matchAll(/\b([A-Za-z_]\w*)\b/g)) sdkMethods.add(name);
  }
}

const docPaths = tracked.filter((file) => /\.md$/.test(file) && (
  /^README(?:\.zh-CN)?\.md$/.test(file)
  || /^docs\/(?:[^/]+|engineering\/[^/]+)\.md$/.test(file)
  || /^frontend\/src\/assets\/docs\//.test(file)
));
const callableShape = /^(?:execute|register|preview|initiate|finalize|settle|update|cancel|confirm|propose|compute|get|set|is|has|can|withdraw|revoke|rotate|claim|deposit|call|lock|unlock|create|build|derive|validate|query|prepare|sign|broadcast|discover)[A-Z][A-Za-z0-9]*$/;
const framework = new Set(['CryptoLib', 'Runtime', 'Contract', 'ContractManagement', 'Ledger', 'System', 'Storage', 'Helper', 'Neo', 'CallFlags']);
const removed = /remov|superseded|no longer|not part|does not exist|not defined|not support|not expose|never existed|absent|retired|deleted|dropped|gone|移除|删除|弃用|废弃|不再|不存在|不属于|不支持|不公开/i;
const quoteCode = /`([^`\n]+)`/g;
const sentenceTail = /[.,;:!?]+$/;
function references(span) {
  const text = span.trim().replace(sentenceTail, '');
  const call = /^([A-Za-z_]\w*(?:\.\w+)*)\s*\((.*)\)$/.exec(text);
  if (call) return [{ head: call[1], called: true }];
  const parts = text.split(/\s*[,;/]\s*/);
  return parts.every((part) => /^[A-Za-z_]\w*(?:\.\w+)*$/.test(part)) ? parts.map((head) => ({ head, called: false })) : [];
}

const recordFields = new Set([...read('contracts/native/SmartAccount/SmartAccountRecords.cs')
  .matchAll(/^\s*(?:public|internal|private|protected)\s+(?!const\b)(?:static\s+)?(?:readonly\s+)?[\w.<>[\],?]+\s+([A-Z]\w*)\s*;/gm)]
  .map(([, name]) => name.replace(/^[A-Z]/, (initial) => initial.toLowerCase())));

function referenceProblem({head, called}, file, line, {fenced = false} = {}) {
  const parts = head.split('.');
  const name = parts.pop();
  if (!parts.length && name === 'S') return undefined; // The normative draft's serialization notation.
  if (parts.length && /^(?:csproj|sln|json|md|cs|mjs|js|py|sh|v|yaml|yml|vue)$/i.test(name)) return undefined;
  if (head.toLowerCase() === 'ledgercontract.currentindex') {
    return head === 'LedgerContract.currentIndex' ? undefined : `unknown callable: ${head}`;
  }
  if (parts[0] === 'CryptoLib' && name === 'verifyByKeyHash') return undefined;
  if (parts.some((receiver) => framework.has(receiver))) return undefined;
  if (parts.some((receiver) => ['saClient', 'client', 'sdk'].includes(receiver)) && called) {
    return sdkMethods.has(name) ? undefined : `unknown SDK method: ${head}`;
  }
  if (nativeAbiNames.has(name) || (fenced && name === 'verifyByKeyHash')) return undefined;
  const spelling = nativeSpelling.get(name.toLowerCase());
  if (spelling && spelling !== name) return `ABI spelling: ${head} → ${spelling}`;
  if (parts[0] === 'SmartAccount') return `unknown native ABI member: ${head}`;
  if (sdkMethods.has(name) || (!called && recordFields.has(name))) return undefined;
  const shaped = callableShape.test(name[0].toLowerCase() + name.slice(1));
  const camel = /^[a-z][A-Za-z0-9]*[A-Z][A-Za-z0-9]*$/.test(name);
  if (shaped || (called && camel)) return `unknown callable: ${head}`;
  return undefined;
}

const canonicalHashes = new Set();
(function collect(value) {
  if (typeof value === 'string' && /^0x[0-9a-f]{40}$/i.test(value)) canonicalHashes.add(value.toLowerCase());
  else if (value && typeof value === 'object') for (const child of Object.values(value)) collect(child);
})(MORPHEUS_PUBLIC_REGISTRY);

function deploymentProblems(text) {
  const problems = [];
  for (const paragraph of text.split(/\n\s*\n/)) {
    const flat = paragraph.replace(/\s+/g, ' ');
    if (!/current|canonical|verified hardened|masterHash|SA_RELAY_ALLOWED_HASH/i.test(flat) || removed.test(flat)) continue;
    for (const [hash] of flat.matchAll(/\b0x[0-9a-f]{40}\b/gi)) {
      if (!canonicalHashes.has(hash.toLowerCase())) problems.push(`unknown current deployment hash: ${hash}`);
    }
  }
  return problems;
}

const COMMENT_SYNTAX = new Map(Object.entries({
  csharp: { line: ['//'], block: ['/*', '*/'] },
  cs: { line: ['//'], block: ['/*', '*/'] },
  c: { line: ['//'], block: ['/*', '*/'] },
  javascript: { line: ['//'], block: ['/*', '*/'] },
  js: { line: ['//'], block: ['/*', '*/'] },
  typescript: { line: ['//'], block: ['/*', '*/'] },
  ts: { line: ['//'], block: ['/*', '*/'] },
  java: { line: ['//'], block: ['/*', '*/'] },
  go: { line: ['//'], block: ['/*', '*/'] },
  solidity: { line: ['//'], block: ['/*', '*/'] },
  kotlin: { line: ['//'], block: ['/*', '*/'] },
  scala: { line: ['//'], block: ['/*', '*/'] },
  dot: { line: ['//'], block: ['/*', '*/'] },
  graphviz: { line: ['//'], block: ['/*', '*/'] },
  rust: { line: ['//'], block: ['/*', '*/'], nest: true },
  swift: { line: ['//'], block: ['/*', '*/'], nest: true },
  php: { line: ['//', '#'], block: ['/*', '*/'] },
  graphql: { line: ['#'] },
  python: { line: ['#'] },
  py: { line: ['#'] },
  bash: { line: ['#'] },
  shell: { line: ['#'] },
  sh: { line: ['#'] },
  zsh: { line: ['#'] },
  yaml: { line: ['#'] },
  yml: { line: ['#'] },
  toml: { line: ['#'] },
  ini: { line: ['#'] },
  dockerfile: { line: ['#'] },
  r: { line: ['#'] },
  ruby: { line: ['#'] },
  perl: { line: ['#'] },
  powershell: { line: ['#'], block: ['<#', '#>'] },
  mermaid: { line: ['%%'], strings: false },
}));

function commentSyntax(language) {
  return COMMENT_SYNTAX.get(language) ?? {};
}

function commentLexer(language) {
  const syntax = commentSyntax(language);
  const markers = syntax.line ?? [];
  const block = syntax.block ?? null;
  let depth = 0;
  return {
    code(line) {
      let code = '';
      let index = 0;
      while (index < line.length) {
        if (depth > 0) {
          if (syntax.nest && line.startsWith(block[0], index)) { depth += 1; index += block[0].length; continue; }
          if (line.startsWith(block[1], index)) { depth -= 1; index += block[1].length; continue; }
          index += 1;
          continue;
        }
        if (syntax.strings !== false) {
          const quote = line[index];
          if (quote === '"' || quote === "'" || quote === '`') {
            const end = stringEnd(line, index, quote);
            code += line.slice(index, end);
            index = end;
            continue;
          }
        }
        if (block !== null && line.startsWith(block[0], index)) { depth = 1; index += block[0].length; continue; }
        if (markers.some((marker) => line.startsWith(marker, index))) break;
        code += line[index];
        index += 1;
      }
      return code;
    },
  };
}

function stringEnd(line, start, quote) {
  let index = start + 1;
  while (index < line.length) {
    if (line[index] === '\\' && index + 1 < line.length) { index += 2; continue; }
    if (line[index] === quote) return index + 1;
    index += 1;
  }
  return line.length;
}


function docProblems(file, text) {
  const problems = [];
  let fence = null;
  let lexer;
  let historical = false;
  for (const [index, line] of text.split('\n').entries()) {
    const marker = /^\s{0,3}(`{3,}|~{3,})(\w*)/.exec(line);
    if (marker) {
      if (fence === null) {
        fence = marker[1];
        lexer = commentLexer(marker[2].toLowerCase());
      } else if (fence[0] === marker[1][0] && marker[1].length >= fence.length && !marker[2]) fence = null;
      continue;
    }
    if (!fence && /^#{1,6}\s/.test(line)) historical = /\b(?:historical|retired) interfaces\b/i.test(line);
    if (historical) continue;
    const add = (problem) => { if (problem) problems.push(`${file}:${index + 1}: ${problem}`); };
    if (fence) {
      const code = lexer.code(line);
      if (removed.test(code)) continue;
      for (const head of fenceCalls(code)) add(referenceProblem({head, called: true}, file, line, {fenced: true}));
    } else if (!removed.test(line)) {
      for (const [, span] of line.matchAll(quoteCode)) {
        for (const reference of references(span)) add(referenceProblem(reference, file, line));
      }
      for (const [, receiver, method] of line.matchAll(/\b(saClient|client|sdk)\.([A-Za-z_]\w*)\s*\(/g)) {
        if (!sdkMethods.has(method)) add(`unknown SDK method: ${receiver}.${method}`);
      }
    }
  }
  for (const problem of deploymentProblems(text)) problems.push(`${file}: ${problem}`);
  return [...new Set(problems)];
}

function fenceCalls(code) {
  const names = new Set();
  for (const [, head] of code.matchAll(/\b([A-Za-z_]\w*(?:\.\w+)*)\s*\(/g)) names.add(head);
  for (const [, head] of code.matchAll(/\b(?:operation|method|entrypoint|function|func)\s*:\s*['"]([A-Za-z_]\w*)['"]/gi)) names.add(head);
  for (const [, head] of code.matchAll(/["']([A-Za-z_]\w*)["']\s*,\s*(?:CallFlags|CallPermission)/g)) names.add(head);
  for (const [, head] of code.matchAll(/DisplayName\("([^"]+)"\)/g)) names.add(head);
  return names;
}

test('current readers carry only live SmartAccount entrypoints and SDK methods', () => {
  for (const file of ['README.md', 'README.zh-CN.md', 'docs/SDK.md', 'docs/SECURITY.md',
    'frontend/src/assets/docs/sdk-usage.md']) {
    assert.ok(docPaths.includes(file), `${file} is not covered`);
  }
  const problems = docPaths.flatMap((file) => docProblems(file, read(file)));
  assert.deepEqual(problems, [], problems.join('\n'));
});

test('inline and fenced checker mutations report their exact failures', () => {
  const guide = 'docs/SDK.md';
  const cases = [
    [guide, 'Native `verify(a, proof)`; `getProtocolInfo()`. A field: `authorityEpoch`.', []],
    [guide, '`getNonceSequence(a, id);`', ['unknown callable: getNonceSequence']],
    [guide, '`GetProtocolInfo()`', ['ABI spelling: GetProtocolInfo → getProtocolInfo']],
    [guide, '`LedgerContract.currentIndex()`', []],
    [guide, '`LedgerContract.currentindex()`', ['unknown callable: LedgerContract.currentindex']],
    [guide, '`SmartAccount.nonexistent()`', ['unknown native ABI member: SmartAccount.nonexistent']],
    [guide, 'Current SDK: `client.previewUnimplemented(a)`', ['unknown SDK method: client.previewUnimplemented']],
    [guide, '```js\ngatherChildProofPackets(context, op);\n```', ['unknown callable: gatherChildProofPackets']],
    [guide, '```csharp\nContract.Call(core, "getInventedRead", CallFlags.ReadOnly);\n```', ['unknown callable: getInventedRead']],
    [guide, '```js\nmethod: "getInventedRead"\n```', ['unknown callable: getInventedRead']],
    [guide, '```mermaid\nA --> B[GetProtocolInfo()]\n```', ['ABI spelling: GetProtocolInfo → getProtocolInfo']],
    [guide, '```cs\n[DisplayName("getInventedRead")]\n```', ['unknown callable: getInventedRead']],
  ];
  for (const [file, text, expected] of cases) {
    assert.deepEqual(docProblems(file, text).map((problem) => problem.replace(/^.*?:\d+: /, '')), expected, text);
  }
});

test('fence comment controls remove prose but preserve live code and quoted method syntax', () => {
  const file = 'docs/SDK.md';
  const closed = 'previewBogus()';
  const live = 'getInventedRead()';
  const samples = [
    ['js', `// ${closed}\n${live}`],
    ['js', `/*\n${closed}\n*/ ${live}`],
    ['js', `const url = 'https://example.org'; ${live} // ${closed}`],
    ['rust', `/* outer /* nested */ ${closed} */ ${live}`],
    ['powershell', `<#\n${closed}\n#> ${live}`],
    ['python', `# ${closed}\n${live}`],
    ['php', `// ${closed}\n# ${closed}\n${live}`],
    ['graphql', `# ${closed}\n${live}`],
    ['mermaid', `%% ${closed}\nA --> B[${live}]`],
  ];
  for (const [language, body] of samples) {
    const problems = docProblems(file, `\`\`\`${language}\n${body}\n\`\`\``);
    assert.equal(problems.length, 1, `${language}: ${problems.join('\n')}`);
    assert.match(problems[0], /unknown callable: getInventedRead$/);
  }
  assert.equal(docProblems(file, `~~~js\n/*\n~~~\n~~~js\n${live}\n~~~`).length, 1, 'a comment cannot carry over to a second fence');
});

function documentedNativeAbi(text) {
  const section = text.match(/^### 5\.1 [^\n]*\n([\s\S]*?)(?=^### 5\.2)/m)?.[1];
  assert.ok(section, 'missing normative ABI section');
  const signatures = [];
  for (const line of section.split('\n')) {
    const firstCell = /^\|\s*([^|]+)\|/.exec(line)?.[1];
    if (!firstCell) continue;
    for (const [, contract, name, args] of firstCell.matchAll(/`(?:(\w+)\.)?(\w+)\(([^)]*)\)`/g)) {
      signatures.push(`${contract ?? 'SmartAccount'}.${name}/${args.trim() ? args.split(',').length : 0}`);
    }
  }
  return signatures.sort();
}

test('the normative ABI table matches smartaccount-native.abi.json', () => {
  const expected = nativeAbi.methods.map(({name, parameters}) => `SmartAccount.${name}/${parameters.length}`).sort();
  const actual = read(protocolPath);
  assert.deepEqual(documentedNativeAbi(actual), expected, 'the protocol table must describe the checked-in native ABI exactly');
  assert.notDeepEqual(documentedNativeAbi(actual.replaceAll('verify(accountId, proof)', 'verify(accountId)')), expected);
  assert.notDeepEqual(documentedNativeAbi(actual.replaceAll('getProtocolInfo()', 'getInventedRead()')), expected);
});

function releaseEvidenceProblems(profile, ledger) {
  const problems = [];
  if (profile.status !== 'draft-unactivated' || profile.implementationVerified !== false || ledger.implementationVerified !== false) {
    problems.push('candidate evidence may not assert activation or complete implementation verification');
  }
  if (profile.normativeSpec !== protocolPath || ledger.normativeSpec !== protocolPath
    || profile.protocolVersion !== 1 || ledger.abiVersion !== 1 || ledger.protocolVersion !== 1
    || ledger.recordSchemaVersion !== profile.recordSchemaVersion) {
    problems.push('release metadata must name the current specification and wire generation');
  }
  const signature = ({id, owner, evidence}) => JSON.stringify([id, owner, evidence]);
  if (!ledger.boundaries.every(({status}) => status === 'OPEN')
    || JSON.stringify(ledger.boundaries.map(signature).sort()) !== JSON.stringify(profile.openGates.map(signature).sort())) {
    problems.push('the open-boundaries ledger must retain all profile gates and their evidence obligations');
  }
  return problems;
}

function securityLanguageProblems(text) {
  const problems = [];
  for (const paragraph of text.split(/\n\s*\n/)) {
    const flat = paragraph.replace(/\s+/g, ' ');
    if (/\b(?:per[- ]callback (?:gas|fee) (?:limit|cap|bound)|individual callback (?:gas|fee) (?:limit|cap|bound))\b/i.test(flat)
      && !/\b(?:not|no|never|without|separate|unsupported)\b/i.test(flat)) {
      problems.push('a transaction fee is not a per-callback gas bound');
    }
  }
  return problems;
}

test('release claims stay bounded by the matching ledger and transaction gas scope', () => {
  const profile = json('contracts/native/profile.json');
  const ledger = json('docs/SA-NATIVE-OPEN-BOUNDARIES.json');
  assert.ok(profile.openGates.length >= 8, 'the current release-evidence inventory was truncated');
  assert.deepEqual(releaseEvidenceProblems(profile, ledger), []);
  assert.match(releaseEvidenceProblems({...profile, implementationVerified: true}, ledger)[0], /may not assert activation/);
  const withoutExternalGate = {...ledger, boundaries: ledger.boundaries.filter(({id}) => id !== 'PUBLIC-HARDFORK-ACTIVATION')};
  assert.match(releaseEvidenceProblems(profile, withoutExternalGate)[0], /retain all profile gates/);
  const falselyClosed = {...ledger, boundaries: ledger.boundaries.map((entry, index) => index === 0 ? {...entry, status: 'CLOSED'} : entry)};
  assert.match(releaseEvidenceProblems(profile, falselyClosed)[0], /retain all profile gates/);
  const security = read('docs/SECURITY.md');
  assert.match(security, /system fee caps the transaction, not each callback/i);
  for (const file of [...docPaths, protocolPath]) assert.deepEqual(securityLanguageProblems(read(file)), [], file);
  assert.deepEqual(securityLanguageProblems('The system fee enforces a per-callback gas cap.'), ['a transaction fee is not a per-callback gas bound']);
});

test('Morpheus anchors validate independently of native protocol claims', () => {
  assert.ok(canonicalHashes.size > 0, 'the generated registry contains no network anchors');
  const canonical = [...canonicalHashes][0];
  const unknown = `0x${createHash('sha256').update('documentation anchor negative control').digest('hex').slice(0, 40)}`;
  assert.deepEqual(deploymentProblems(`Current Morpheus deployment:\n${canonical}`), []);
  assert.deepEqual(deploymentProblems(`Current Morpheus deployment:\n${unknown}`), [`unknown current deployment hash: ${unknown}`]);
});

const GITLEAKS_CONFIG = '.gitleaks.toml';
// Exact historical locations only. The reviewed matches are build hashes, nonce
// vectors, public key hashes, storage indexes, published addresses and encoder examples.
const REVIEWED_GITLEAKS_IGNORE = {
  path: '.gitleaksignore',
  sha256: 'ea24d2e4ea05ccafb73b4864cdc1e58c05595e1319eaa73302d5a372e2ea1203',
  findings: 379,
  historicalPath: 'docs/reports/aa-artifact-reproducibility-20261025.json',
  byCommitAndPath: {
    'a3c3c8cb548b013b3ec68027cf38f26b4f5aa168:docs/engineering/NEO-EXPRESS-PQ-ROTATION.json': 8,
    'a3c3c8cb548b013b3ec68027cf38f26b4f5aa168:formal/research/joint-review.test.mjs': 1,
    'a3c3c8cb548b013b3ec68027cf38f26b4f5aa168:protocol/neps/nep-pq-key-derivation.md': 1,
    'a3c3c8cb548b013b3ec68027cf38f26b4f5aa168:protocol/neps/nep-pq-keystore.md': 2,
    'a3c3c8cb548b013b3ec68027cf38f26b4f5aa168:protocol/neps/nep-pq-wallet.md': 1,
    'a3c3c8cb548b013b3ec68027cf38f26b4f5aa168:protocol/vectors.json': 1,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:docs/engineering/NEO-EXPRESS-LEASE-EPOCHS.json': 1,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:docs/engineering/NEO-EXPRESS-PQ-ROTATION.json': 8,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:frontend/src/shared/nativeSmartAccount.mjs': 1,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:protocol/neps/nep-pq-key-derivation.md': 1,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:protocol/neps/nep-pq-keystore.md': 1,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:protocol/neps/nep-pq-native-witness.md': 1,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:protocol/neps/nep-pq-wallet.md': 1,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:protocol/neps/nep-smartaccount-client-interop.md': 1,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:protocol/vectors.json': 5,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:shared/nativeSmartAccount.mjs': 1,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:tests/fixtures/sa-origin-v1.json': 2,
    '40f5a8d45537c4330178ec69efa633cb62abbe43:tests/fixtures/sa-registered-key.json': 2,
    '012a3b4c323e692f750c6d1115c68868cbac2d18:formal/refinement/fixtures/current-method-proof/method-proof.json': 15,
    '012a3b4c323e692f750c6d1115c68868cbac2d18:tests/SmartAccount.Native.Tests/TestFile/smartaccount-v4-vectors.json': 1,
    '012a3b4c323e692f750c6d1115c68868cbac2d18:tests/fixtures/sa-module-protocol/golden-vectors/nonce-channel.json': 2,
    '66b1715894f1eb38354ccc02f6cbdeb1c29911aa:docs/SDK.md': 1,
    '9f6819c399df876b15db4143a146d35dc5cad42d:docs/SA-MODULE-PROTOCOL.md': 1,
    '9f6819c399df876b15db4143a146d35dc5cad42d:docs/reports/sa-artifact-reproducibility-20261118.json': 37,
    '9f6819c399df876b15db4143a146d35dc5cad42d:frontend/src/config/generatedMorpheusRegistry.js': 4,
    '9f6819c399df876b15db4143a146d35dc5cad42d:frontend/src/config/generatedMorpheusRuntimeCatalog.js': 4,
    'bdf41dd1cc5ee4fabcb14bad5a5add8c7fb47f5e:docs/reports/sa-artifact-reproducibility-20261118.json': 26,
    'c315fe38b8765c6fefe693dde80c42369ac62606:tests/SmartAccount.Native.Tests/TestFile/smartaccount-v4-vectors.json': 1,
    'c315fe38b8765c6fefe693dde80c42369ac62606:tests/fixtures/sa-module-protocol/golden-vectors/nonce-channel.json': 4,
    'da74a6f1870f2749899e60b5ec1b1f22476c6bc4:docs/reports/aa-artifact-reproducibility-20261025.json': 37,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/core-nep-model/result.json': 17,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/gate-recheck/result.json': 17,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/governed-config-formal.json': 17,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/module-admission/result.json': 17,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/module-configuration/policy-model.json': 17,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/module-install-forms/result.json': 17,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/module-removal/result.json': 17,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/module-wire-types/typed-build.json': 8,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/native-nep/module-build.json': 8,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/native-nep/result.json': 17,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/result.json': 17,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/storage-getter-regression/result.json': 20,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:docs/reports/smartaccount-current-20261124/subscription-model/result.json': 17,
    '56ad7f6c86e9bc307767377011ab0d4ebdb7bd65:formal/refinement/ordinary_query_references.py': 1,
  },
};
// Every file name gitleaks resolves a configuration or an ignore set from, anywhere in the tree.
const GITLEAKS_CONFIG_FILES = ['.gitleaks.toml', '.gitleaksignore'];
// The keys the reviewed form of an allowance carries. Any other suppression key (`commits`,
// `stopwords`, ...) is a lever this review did not triage and is reported rather than ignored.
const ALLOWLIST_REVIEWED_KEYS = ['targetRules', 'condition', 'paths', 'regexTarget', 'regexes'];
const ALLOWLIST_KNOWN_KEYS = [...ALLOWLIST_REVIEWED_KEYS, 'commits', 'stopwords'];
const reviewedAllowlists = () => [
  {
    id: 'morpheus-golden-envelope-keypair',
    fields: {
      targetRules: ['generic-api-key'],
      condition: 'AND',
      paths: ['^sdk/js/tests/morpheus-envelope-roundtrip\\.unit\\.test\\.js$'],
      regexTarget: 'match',
      regexes: ["^GOLDEN_PRIVATE_KEY_PKCS8 = 'MC4CAQAwBQYDK2VuBCIEI[A-Za-z0-9+/]{43}'$"],
    },
    literalPath: 'sdk/js/tests/morpheus-envelope-roundtrip.unit.test.js',
    // What gitleaks hands to the regex under regexTarget = "match": the assignment without the
    // surrounding statement, which is the form the reviewed value was triaged in (DS-CU-163
    // section 12.4).
    matchOf: (line) => (line.match(/\bGOLDEN_PRIVATE_KEY_PKCS8 = '[^']*'/) || [])[0],
    // The declared boundary, asserted in both directions: the identifier, the DER prefix and the
    // width are pinned; the 43 characters of key material are not, because pinning them would copy
    // a private key into the guard. Another identifier, another prefix or another width is
    // reported; a different key under the reviewed identifier is allowed on purpose.
    accepts: [`GOLDEN_PRIVATE_KEY_PKCS8 = 'MC4CAQAwBQYDK2VuBCIEI${'A'.repeat(43)}'`],
    rejects: [
      { why: 'the same key material under a different identifier', line: `GOLDEN_OTHER_KEY_PKCS8 = 'MC4CAQAwBQYDK2VuBCIEI${'A'.repeat(43)}'` },
      { why: 'a different DER prefix under the reviewed identifier', line: `GOLDEN_PRIVATE_KEY_PKCS8 = 'MC4CAQAwBQYDK2VuBCIF${'A'.repeat(43)}'` },
      { why: 'a shorter key than the reviewed width', line: `GOLDEN_PRIVATE_KEY_PKCS8 = 'MC4CAQAwBQYDK2VuBCIEI${'A'.repeat(42)}'` },
    ],
  },
];

const escapeRegex = (text) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

// One line of TOML, with comments removed and triple-quoted strings kept whole. `open` carries a
// triple quote that is still open at the end of the line, so a multi-line description can never
// hide a table header or a key from this parser.
function scanTomlLine(raw) {
  let code = '';
  let open = null;
  for (let index = 0; index < raw.length;) {
    const three = raw.slice(index, index + 3);
    if (three === "'''" || three === '"""') {
      code += three;
      open = open === three ? null : open || three;
      index += 3;
      continue;
    }
    if (!open && raw[index] === '#') break;
    code += raw[index];
    index += 1;
  }
  return { code, open };
}

function tomlStatements(text) {
  const statements = [];
  let open = null;
  for (const raw of text.split('\n')) {
    if (open) {
      if (raw.includes(open)) open = null;
      statements.push('');
      continue;
    }
    const scanned = scanTomlLine(raw);
    if (scanned.open) open = scanned.open;
    statements.push(scanned.code);
  }
  return statements;
}

function splitTomlList(inner) {
  const items = [];
  let current = '';
  let open = null;
  for (let index = 0; index < inner.length;) {
    const three = inner.slice(index, index + 3);
    if (three === "'''" || three === '"""') {
      open = open === three ? null : open || three;
      current += three;
      index += 3;
      continue;
    }
    if (!open && (inner[index] === '"' || inner[index] === "'")) { open = inner[index]; current += inner[index]; index += 1; continue; }
    if (!open && inner[index] === ',') { items.push(current); current = ''; index += 1; continue; }
    current += inner[index];
    index += 1;
  }
  if (current.trim()) items.push(current);
  return items.map((item) => item.trim()).filter((item) => item !== '');
}

// Values are compared by value, not by spelling: quoting style, whitespace, a trailing comma or a
// different key order do not change what gitleaks suppresses, so they must not change this verdict.
function parseTomlValue(raw) {
  const value = raw.trim();
  if (value.startsWith('[')) {
    return splitTomlList(value.slice(1, value.lastIndexOf(']'))).map((item) => parseTomlValue(item));
  }
  for (const quote of ["'''", '"""', '"', "'"]) {
    if (value.length >= 2 * quote.length && value.startsWith(quote) && value.endsWith(quote)) {
      return value.slice(quote.length, value.length - quote.length);
    }
  }
  if (value === 'true') return true;
  if (value === 'false') return false;
  return value;
}

// The whole file as suppression carriers. Every table the review did not triage is a carrier too:
// [allowlist] and [[rules.allowlists]] suppress findings just as [[allowlists]] does.
function parseGitleaksConfig(text) {
  const parsed = {
    topLevel: new Map(), allowlists: [], legacyTables: [], ruleBlocks: [],
    ruleAllowlists: [], otherTables: [], extend: new Map(), extendAt: 0,
  };
  let current = null;
  tomlStatements(text).forEach((line, index) => {
    const at = index + 1;
    const trimmed = line.trim();
    if (!trimmed) return;
    const header = trimmed.match(/^\[\[?([^\]]+?)\]\]?$/);
    if (header) {
      const name = header[1].trim();
      if (name === 'allowlists') { current = { kind: 'allowlist', name, fields: new Map(), at }; parsed.allowlists.push(current); return; }
      if (name === 'allowlist') { current = { kind: 'legacy', name, fields: new Map(), at }; parsed.legacyTables.push(current); return; }
      if (name === 'rules') { current = { kind: 'rule', name, fields: new Map(), at }; parsed.ruleBlocks.push(current); return; }
      if (name === 'rules.allowlists' || name === 'rules.allowlist') {
        current = { kind: 'rule-allowlist', name, fields: new Map(), at };
        parsed.ruleAllowlists.push(current);
        return;
      }
      if (name === 'extend') { current = { kind: 'extend', name, fields: parsed.extend, at }; parsed.extendAt = at; return; }
      current = { kind: 'other', name, fields: new Map(), at };
      parsed.otherTables.push(current);
      return;
    }
    const assignment = trimmed.match(/^([A-Za-z_][\w.-]*)\s*=\s*([\s\S]*)$/);
    if (!assignment) return;
    const [, key, rawValue] = assignment;
    if (!current) parsed.topLevel.set(key, parseTomlValue(rawValue));
    else current.fields.set(key, parseTomlValue(rawValue));
  });
  return parsed;
}

const canonicalAllowlist = (fields) => JSON.stringify(Object.fromEntries(
  [...ALLOWLIST_KNOWN_KEYS].sort().filter((key) => fields.has(key)).map((key) => [key, fields.get(key)])));

const sameAllowlist = (entry, block) => canonicalAllowlist(new Map(Object.entries(entry.fields))) === canonicalAllowlist(block.fields);

const describeAllowlist = (block) => `${block.fields.has('paths') ? `paths ${JSON.stringify(block.fields.get('paths'))}` : 'no path'}`
  + `${block.fields.has('regexes') ? `, regexes ${JSON.stringify(block.fields.get('regexes'))}` : ', no regex'}`
  + `${block.fields.has('description') ? `, "${String(block.fields.get('description')).slice(0, 60)}"` : ''}`;

// Return every carrier outside the primary config for validation. Only the exact
// pinned root fingerprint file is also reviewed; nested configurations stay refused.
function otherGitleaksFiles() {
  const found = [];
  (function walk(dir) {
    for (const entry of fs.readdirSync(path.join(repoRoot, dir), { withFileTypes: true })) {
      if (skipped(entry)) continue;
      const relative = path.join(dir, entry.name);
      if (entry.isDirectory()) { if (!entry.name.startsWith('.')) walk(relative); continue; }
      if (GITLEAKS_CONFIG_FILES.includes(entry.name) && relative !== GITLEAKS_CONFIG)
        found.push(relative.split(path.sep).join('/'));
    }
  })('.');
  return found.sort();
}

// The reported set. An empty array is the only accepting verdict; every entry names the carrier it
// refuses and the line it sits on. Nothing here reports a boolean or an exit code, so a mutant can
// only be killed by a violation that names it.
function configurationViolations(text, files = otherGitleaksFiles(),
  ignoreText = exists(REVIEWED_GITLEAKS_IGNORE.path) ? read(REVIEWED_GITLEAKS_IGNORE.path) : '') {
  const problems = [];
  const add = (kind, detail) => problems.push(`${kind}: ${detail}`);
  if (!text.trim()) {
    add('missing-configuration', `${GITLEAKS_CONFIG} is absent; the reviewed allowances are not the ones a scan would apply`);
    return problems;
  }
  const parsed = parseGitleaksConfig(text);
  for (const table of parsed.legacyTables) {
    add('legacy-singular-table', `${GITLEAKS_CONFIG}:${table.at} uses [allowlist], the pre-8.19 table this review did not triage; alone it suppresses globally, and gitleaks refuses it beside [[allowlists]]`);
  }
  for (const block of parsed.ruleBlocks) {
    add('rule-override', `${GITLEAKS_CONFIG}:${block.at} redefines a rule ([[rules]]); a redefinition can drop a default rule's detection or carry its own allowance`);
  }
  for (const block of parsed.ruleAllowlists) {
    add('rule-scoped-allowlist', `${GITLEAKS_CONFIG}:${block.at} attaches an allowance to one rule ([${block.name}]), a placement this review did not triage`);
  }
  for (const table of parsed.otherTables) {
    add('unknown-table', `${GITLEAKS_CONFIG}:${table.at} carries [${table.name}], which the reviewed configuration does not`);
  }
  for (const [key, value] of parsed.topLevel) {
    if (['minVersion', 'maxVersion', 'title', 'description'].includes(key)) continue;
    add('unreviewed-key', `${GITLEAKS_CONFIG} sets the top-level ${key} = ${JSON.stringify(value)}, which the reviewed configuration does not`);
  }
  for (const key of parsed.extend.keys()) {
    if (key !== 'path' && key !== 'useDefault') add('unreviewed-extend-key', `${GITLEAKS_CONFIG}:${parsed.extendAt} sets unreviewed [extend] ${key}`);
  }
  if (parsed.extend.has('path')) {
    add('extend-path', `${GITLEAKS_CONFIG}:${parsed.extendAt} reaches another configuration through [extend] path = ${JSON.stringify(parsed.extend.get('path'))}; that file is outside this guard's inventory`);
  }
  if (!parsed.extend.has('useDefault')) {
    add('defaults-missing', `${GITLEAKS_CONFIG} does not set [extend] useDefault = true; the default rules are the detection this configuration must keep`);
  } else if (parsed.extend.get('useDefault') !== true) {
    add('defaults-disabled', `${GITLEAKS_CONFIG}:${parsed.extendAt} sets [extend] useDefault = ${JSON.stringify(parsed.extend.get('useDefault'))}; the default rules are the detection this configuration must keep`);
  }
  const remaining = [...reviewedAllowlists()];
  parsed.allowlists.forEach((block) => {
    for (const key of block.fields.keys()) {
      if (key === 'description' || ALLOWLIST_REVIEWED_KEYS.includes(key)) continue;
      add('unreviewed-field', `${GITLEAKS_CONFIG}:${block.at} sets ${key} inside a [[allowlists]] block; the reviewed form carries only ${ALLOWLIST_REVIEWED_KEYS.join(', ')}`);
    }
    const at = remaining.findIndex((entry) => sameAllowlist(entry, block));
    if (at === -1) {
      add('unreviewed-allowlist', `${GITLEAKS_CONFIG}:${block.at} carries a [[allowlists]] block (${describeAllowlist(block)}) that is not one of the ${reviewedAllowlists().length} allowances this review triaged`);
    } else {
      remaining.splice(at, 1);
    }
  });
  for (const entry of remaining) {
    add('missing-allowlist', `${GITLEAKS_CONFIG} does not carry the reviewed ${entry.id} allowance as reviewed; every suppression the scanner applies must be one the review triaged`);
  }
  for (const file of files) {
    if (file === REVIEWED_GITLEAKS_IGNORE.path
      && createHash('sha256').update(ignoreText).digest('hex') === REVIEWED_GITLEAKS_IGNORE.sha256) continue;
    add('extra-configuration', `${file} is outside the reviewed configuration/fingerprint set or has unreviewed contents`);
  }
  return problems;
}

const violationKinds = (problems) => [...new Set(problems.map((problem) => problem.split(':')[0]))].sort();

const configurationProblems = () => configurationViolations(exists(GITLEAKS_CONFIG) ? read(GITLEAKS_CONFIG) : '');

// The reviewed allowances, each held to one file and one value, with both directions of that
// boundary asserted. DS-CU-163 section 12.4 established the shape with planted secrets in a clone;
// here it runs against the repository copy itself, for every entry rather than for one.
test('CU-202: every reviewed allowance stays attached to the one value it triaged', () => {
  const ignoreText = read(REVIEWED_GITLEAKS_IGNORE.path);
  assert.equal(createHash('sha256').update(ignoreText).digest('hex'), REVIEWED_GITLEAKS_IGNORE.sha256,
    'the historical ignore file must contain only the exact reviewed fingerprint bytes');
  const fingerprints = ignoreText.trimEnd().split('\n');
  assert.equal(fingerprints.length, REVIEWED_GITLEAKS_IGNORE.findings);
  assert.equal(new Set(fingerprints).size, REVIEWED_GITLEAKS_IGNORE.findings);
  const actualGroups = {};
  for (const fingerprint of fingerprints) {
    const match = /^([0-9a-f]{40}:[^:]+):generic-api-key:\d+$/.exec(fingerprint);
    assert.ok(match, 'an exception must identify a commit, path, rule and line');
    actualGroups[match[1]] = (actualGroups[match[1]] ?? 0) + 1;
  }
  assert.deepEqual(actualGroups, REVIEWED_GITLEAKS_IGNORE.byCommitAndPath);
  assert.ok(reviewedAllowlists().length > 0, 'the reviewed allowance inventory must not be empty');
  for (const entry of reviewedAllowlists()) {
    const where = entry.id;
    assert.equal(entry.fields.targetRules.length, 1, `${where}: the allowance must suppress exactly one rule`);
    assert.equal(entry.fields.condition, 'AND', `${where}: every clause of the allowance must have to match`);
    assert.ok(['line', 'match'].includes(entry.fields.regexTarget), `${where}: the allowance must constrain a reviewed target, not ${entry.fields.regexTarget}`);
    // The path half: one file, named literally, with no pattern power and no second match anywhere
    // in the tree. A wildcard, a missing anchor or a prefix match breaks the equality below.
    assert.equal(entry.fields.paths.length, 1, `${where}: the allowance must name exactly one path`);
    assert.equal(entry.fields.paths[0], `^${escapeRegex(entry.literalPath)}$`,
      `${where}: the path clause must be the literal path and nothing else`);
    const pathRegex = new RegExp(entry.fields.paths[0]);
    const reached = tracked.filter((file) => pathRegex.test(file));
    assert.deepEqual(reached, [entry.literalPath], `${where}: the path clause must reach exactly the one file it triages`);
    assert.equal(entry.fields.regexes.length, 1, `${where}: one reviewed match regex`);
    const source = entry.fields.regexes[0];
    assert.match(source, /^\^[\s\S]*\$$/, `${where}: the match regex must be anchored at both ends`);
    const pattern = new RegExp(source);
    const matchesLine = (line) => {
      const target = entry.matchOf(line);
      return typeof target === 'string' && pattern.test(target);
    };
    assert.equal(read(entry.literalPath).split('\n').filter(matchesLine).length, 1,
      `${where}: the allowance must match exactly one line of the fixture`);
    for (const accepted of entry.accepts) assert.ok(matchesLine(accepted), `${where}: the reviewed assignment was lost`);
    for (const {why, line} of entry.rejects) assert.ok(!matchesLine(line), `${where}: ${why} must still be reported`);
  }
});

test('CU-202: the gitleaks configuration carries the reviewed allowance set and nothing else', () => {
  const problems = configurationProblems();
  assert.deepEqual(problems, [], `the gitleaks configuration carries suppressions the review did not triage:\n${problems.join('\n')}`);
});

// One mutant per widening shape, taken from the reviewed text itself. Each is refused by a
// violation that names the shape it adds, and the assertion is on the reported set, so no kill is
// incidental and none is read off an exit code.
test('CU-202: every widening of the gitleaks configuration is refused by the shape it adds', () => {
  const base = read(GITLEAKS_CONFIG);
  const appended = (text) => `${base}\n${text}`;
  // Literal replacement, every occurrence: the reviewed value appears in the block's comment as
  // well as in its regex, and a mutant that only rewrote the comment would not be a mutant.
  const replaced = (from, to) => base.split(from).join(to);
  const [entry] = reviewedAllowlists();
  const block = base.split('[[allowlists]]').slice(1).find((section) => section.includes(entry.fields.paths[0]));
  assert.ok(block, 'the reviewed fixture allowance must exist before mutating it');
  const inFixtureBlock = (from, to) => {
    assert.ok(block.includes(from), `mutation anchor is missing: ${from}`);
    return base.replace(block, () => block.replace(from, () => to));
  };
  const withoutFixtureField = (key) => base.replace(block, () => block.split('\n')
    .filter((line) => !line.trimStart().startsWith(`${key} = `)).join('\n'));
  const shapes = [
    { name: 'control: the reviewed configuration', text: base, kinds: [] },
    { name: 'a second allowance block, global on paths and regexes', text: appended("\n[[allowlists]]\ndescription = \"mutant: a global allowance\"\npaths = ['''.*''']\nregexes = ['''.*''']\n"), kinds: ['unreviewed-allowlist'], names: 'a global allowance' },
    { name: 'a second allowance block, global path only', text: appended("\n[[allowlists]]\ndescription = \"mutant: a global path\"\npaths = ['''.*''']\n"), kinds: ['unreviewed-allowlist'], names: 'a global path' },
    { name: 'a second allowance block, global regex only', text: appended("\n[[allowlists]]\ndescription = \"mutant: a global regex\"\nregexes = ['''.*''']\n"), kinds: ['unreviewed-allowlist'], names: 'a global regex' },
    { name: 'a second allowance block, one rule named but a global regex', text: appended("\n[[allowlists]]\ndescription = \"mutant: rule-scoped global regex\"\ntargetRules = [\"generic-api-key\"]\nregexes = ['''.*''']\n"), kinds: ['unreviewed-allowlist'], names: 'rule-scoped global regex' },
    { name: 'a second allowance block, an empty path regex', text: appended("\n[[allowlists]]\ndescription = \"mutant: empty path\"\npaths = ['''''' ]\n"), kinds: ['unreviewed-allowlist'], names: 'empty path' },
    { name: 'a commit allowlist', text: appended("\n[[allowlists]]\ndescription = \"mutant: commit allowlist\"\ncommits = [\"a64f88968d43fb7daca25ecd2f6965e96d194c59\"]\n"), kinds: ['unreviewed-allowlist', 'unreviewed-field'], names: 'commits inside a [[allowlists]] block' },
    { name: 'a stopword allowance', text: appended("\n[[allowlists]]\ndescription = \"mutant: stopword\"\ntargetRules = [\"generic-api-key\"]\nstopwords = [\"8f3a9c2b\"]\n"), kinds: ['unreviewed-allowlist', 'unreviewed-field'], names: 'stopwords inside a [[allowlists]] block' },
    { name: 'a decoy block that names the fixture and is placed first', text: replaced('[[allowlists]]', "[[allowlists]]\ndescription = \"mutant: fixture decoy\"\npaths = ['''.*''']\nregexes = ['''.*''']\n\n[[allowlists]]"), kinds: ['unreviewed-allowlist'], names: 'fixture decoy' },
    { name: 'the pre-8.19 singular table, alone', text: "minVersion = \"v8.30.1\"\n\n[extend]\nuseDefault = true\n\n[allowlist]\ndescription = \"mutant: legacy\"\npaths = ['''.*''']\nregexes = ['''.*''']\n", kinds: ['legacy-singular-table', 'missing-allowlist'], names: '[allowlist], the pre-8.19 table' },
    { name: 'a rule redefinition that can never match', text: appended("\n[[rules]]\nid = \"generic-api-key\"\ndescription = \"mutant: rule redefinition\"\nregex = '''nevermatches'''\n"), kinds: ['rule-override'], names: 'redefines a rule' },
    { name: 'a rule-scoped allowance under a new rule', text: appended("\n[[rules]]\nid = \"mutant-rule\"\ndescription = \"mutant: rule scope\"\nregex = '''apiKey'''\n[[rules.allowlists]]\nregexes = ['''.*''']\n"), kinds: ['rule-override', 'rule-scoped-allowlist'], names: '[rules.allowlists]' },
    { name: 'a configuration reached through [extend] path', text: replaced('useDefault = true', 'path = "cu202-extra.toml"'), kinds: ['defaults-missing', 'extend-path'], names: '[extend] path' },
    { name: 'an individual default rule disabled', text: replaced('useDefault = true', 'useDefault = true\ndisabledRules = ["generic-api-key"]'), kinds: ['unreviewed-extend-key'], names: 'disabledRules' },
    { name: 'the default rules switched off', text: replaced('useDefault = true', 'useDefault = false'), kinds: ['defaults-disabled'], names: 'useDefault' },
    { name: 'the exact reviewed historical ignore file', text: base, files: ['.gitleaksignore'], kinds: [] },
    { name: 'an unreviewed .gitleaksignore entry', text: base, files: ['.gitleaksignore'], ignoreText: 'unreviewed\n', kinds: ['extra-configuration'], names: '.gitleaksignore' },
    { name: 'an extra fingerprint beside the reviewed set', text: base, files: ['.gitleaksignore'], ignoreText: `${read(REVIEWED_GITLEAKS_IGNORE.path)}unreviewed\n`, kinds: ['extra-configuration'], names: '.gitleaksignore' },
    { name: 'a nested ignore file with reviewed contents', text: base, files: ['frontend/.gitleaksignore'], kinds: ['extra-configuration'], names: 'frontend/.gitleaksignore' },
    { name: 'a nested configuration', text: base, files: ['frontend/.gitleaks.toml'], kinds: ['extra-configuration'], names: 'frontend/.gitleaks.toml' },
    { name: 'an unknown top-level key', text: replaced('minVersion = "v8.30.1"', 'minVersion = "v8.30.1"\nkeywords = ["mutant"]'), kinds: ['unreviewed-key'], names: 'keywords' },
    { name: 'an unknown table', text: appended("\n[[mutant-table]]\ndescription = \"mutant: unknown table\"\n"), kinds: ['unknown-table'], names: 'mutant-table' },
    { name: 'a broader value regex inside the reviewed block', text: inFixtureBlock('[A-Za-z0-9+/]{43}', '.*'), kinds: ['missing-allowlist', 'unreviewed-allowlist'], names: entry.id },
    { name: 'a second target rule inside the reviewed block', text: inFixtureBlock('targetRules = ["generic-api-key"]', 'targetRules = ["generic-api-key", "stripe-access-token"]'), kinds: ['missing-allowlist', 'unreviewed-allowlist'], names: entry.id },
    { name: 'a different regexTarget inside the reviewed block', text: inFixtureBlock('regexTarget = "match"', 'regexTarget = "line"'), kinds: ['missing-allowlist', 'unreviewed-allowlist'], names: entry.id },
    { name: 'OR instead of AND inside the reviewed block', text: inFixtureBlock('condition = "AND"', 'condition = "OR"'), kinds: ['missing-allowlist', 'unreviewed-allowlist'], names: entry.id },
    { name: 'the reviewed block without its path', text: withoutFixtureField('paths'), kinds: ['missing-allowlist', 'unreviewed-allowlist'], names: 'no path' },
    { name: 'the reviewed block without its value regex', text: withoutFixtureField('regexes'), kinds: ['missing-allowlist', 'unreviewed-allowlist'], names: 'no regex' },
  ];
  for (const shape of shapes) {
    const problems = configurationViolations(shape.text, shape.files || [], shape.ignoreText);
    const kinds = violationKinds(problems);
    assert.deepEqual(kinds, [...shape.kinds].sort(), `${shape.name}: the configuration must be refused for the shapes it adds, and for nothing else:\n${problems.join('\n') || '(nothing reported)'}`);
    if (shape.names) {
      assert.ok(problems.some((problem) => problem.includes(shape.names)),
        `${shape.name}: the refusal must name what it refuses (${shape.names}):\n${problems.join('\n')}`);
    }
  }
});

// The scanner-level direction of the same rule, on a throwaway repository: the reviewed
// configuration still reports a secret nothing triaged, and the widening that would silence it is
// refused by the guard rather than by an exit code. Skipped, explicitly, where gitleaks is absent.
test('CU-202: a planted secret survives the reviewed configuration, and the widening that silences it is refused', (t) => {
  let available = true;
  try {
    execFileSync('gitleaks', ['version'], { stdio: 'pipe' });
  } catch {
    available = false;
  }
  if (!available) return t.skip('gitleaks is not on PATH: the scanner-level direction of this rule is unmeasured in this run');
  const scratch = fs.mkdtempSync(path.join(os.tmpdir(), 'cu202-gitleaks-'));
  const git = (...args) => execFileSync('git', args, { cwd: scratch, stdio: 'pipe' });
  const write = (relative, body) => {
    fs.mkdirSync(path.dirname(path.join(scratch, relative)), { recursive: true });
    fs.writeFileSync(path.join(scratch, relative), body);
  };
  try {
    git('init', '--quiet');
    git('config', 'user.name', 'CU-202');
    git('config', 'user.email', 'cu-202@localhost');
    write(GITLEAKS_CONFIG, read(GITLEAKS_CONFIG));
    git('add', '-A');
    git('commit', '--quiet', '-m', 'base');
    const base = execFileSync('git', ['rev-parse', 'HEAD'], { cwd: scratch, encoding: 'utf8' }).trim();
    // Synthetic, high-entropy key material: it is what the rules report, so every direction below
    // measures a real suppression rather than a value no rule would have found.
    const material = 'Zq7xK2mP9vL4nR8tB3wY6cH1jF5dG0sA9bC2eD4fGh6';
    assert.equal(material.length, 43, 'the probe material must be the 43 characters the reviewed keypair allowance pins');
    // Derived, not written down, so this guard carries no scanner-visible secret of its own: the
    // branch's canonical scan is a gate, and a test that plants a literal secret in itself reds it.
    const probeSecret = createHash('sha256').update('CU-202 round 3 probe').digest('hex').slice(0, 48);
    assert.equal(probeSecret.length, 48, 'the probe secret must be the 48 characters the rule reports');
    // A secret nothing triaged; the reviewed identifier carrying that material; and the same
    // material under an identifier the reviewed allowance does not name.
    write('frontend/src/config/probe.js', `export const apiKey = "${probeSecret}";\n`);
    write('sdk/js/tests/morpheus-envelope-roundtrip.unit.test.js', `const GOLDEN_PRIVATE_KEY_PKCS8 = 'MC4CAQAwBQYDK2VuBCIEI${material}';\n`);
    write('frontend/src/config/probe-key.js', `const GOLDEN_OTHER_KEY_PKCS8 = 'MC4CAQAwBQYDK2VuBCIEI${material}';\n`);
    git('add', '-A');
    git('commit', '--quiet', '-m', 'plant');
    const plant = execFileSync('git', ['rev-parse', 'HEAD'], { cwd: scratch, encoding: 'utf8' }).trim();
    const scan = (label, config) => {
      write(GITLEAKS_CONFIG, config);
      const report = path.join(scratch, `${label}.json`);
      // The canonical invocation this repository documents; the verdict is read from the report
      // rather than from the exit code, because a scan that fails writes no report at all.
      try {
        execFileSync('gitleaks', ['git', '--redact', '--no-banner', '--exit-code', '1', `--log-opts=${base}..${plant}`, '--report-format', 'json', `--report-path=${report}`, '.'], { cwd: scratch, stdio: 'pipe' });
      } catch { /* a finding is the expected outcome of the reviewed run */ }
      assert.ok(fs.existsSync(report), `${label}: the scan produced no report`);
      return (JSON.parse(fs.readFileSync(report, 'utf8')) || []).map((found) => `${found.RuleID} ${found.File}`).sort();
    };
    const reviewedConfig = read(GITLEAKS_CONFIG);
    // Both directions of the reviewed keypair allowance: the shape it triaged is not reported, and
    // the same material under another identifier is.
    assert.deepEqual(scan('reviewed', reviewedConfig), [
      'generic-api-key frontend/src/config/probe-key.js',
      'generic-api-key frontend/src/config/probe.js',
    ], 'the reviewed configuration must still report every secret it did not triage');
    // The direction above is only a suppression if the same line is reported without the
    // allowance: the block is removed and the scan must find it.
    const withoutKeypair = reviewedConfig.split('[[allowlists]]')
      .filter((block, index) => index === 0 || !block.includes('morpheus-envelope-roundtrip')).join('[[allowlists]]');
    assert.ok(!withoutKeypair.includes('morpheus-envelope-roundtrip'), 'the control must actually remove the reviewed keypair allowance');
    assert.deepEqual(scan('without-keypair', withoutKeypair), [
      'generic-api-key frontend/src/config/probe-key.js',
      'generic-api-key frontend/src/config/probe.js',
      'generic-api-key sdk/js/tests/morpheus-envelope-roundtrip.unit.test.js',
    ], 'without the reviewed allowance the fixture line must be reported; otherwise the suppression above proves nothing');
    // The widening the reviewer appended. It silences the scan, which is why the guard has to
    // refuse it: the refusal is asserted on the reported set, and the harm is measured here.
    const widened = `${reviewedConfig}\n[[allowlists]]\ndescription = "reviewer probe: a global allowance"\npaths = ['''.*''']\nregexes = ['''.*''']\n`;
    assert.deepEqual(scan('widened', widened), [], 'the widening must be what silences the scan; if it is not, this measurement is not the reviewer\'s');
    const problems = configurationViolations(widened, []);
    assert.equal(violationKinds(problems).includes('unreviewed-allowlist'), true,
      `the guard must refuse the configuration that silences the scan:\n${problems.join('\n') || '(nothing reported)'}`);

    // Historical fingerprints cannot authorize a new credential in the same
    // report path: its new commit produces a different finding identity.
    write(GITLEAKS_CONFIG, reviewedConfig);
    const historicalIgnore = read(REVIEWED_GITLEAKS_IGNORE.path);
    write(REVIEWED_GITLEAKS_IGNORE.path, historicalIgnore);
    write(REVIEWED_GITLEAKS_IGNORE.historicalPath, `${JSON.stringify({ apiKey: probeSecret })}\n`);
    git('add', '-A');
    git('commit', '--quiet', '-m', 'new report credential control');
    const newCommit = execFileSync('git', ['rev-parse', 'HEAD'], { cwd: scratch, encoding: 'utf8' }).trim();
    const newReport = path.join(scratch, 'new-report-credential.json');
    try {
      execFileSync('gitleaks', ['git', '--redact=100', '--no-banner', '--exit-code', '1',
        `--log-opts=${plant}..${newCommit}`, '--report-format', 'json', `--report-path=${newReport}`, '.'],
      { cwd: scratch, stdio: 'pipe' });
    } catch { /* the new credential must still be reported */ }
    assert.ok(fs.existsSync(newReport), 'the new-commit control must produce an actual scanner report');
    const newFindings = JSON.parse(fs.readFileSync(newReport, 'utf8')).map((found) => ({
      rule: found.RuleID, file: found.File, commit: found.Commit, fingerprint: found.Fingerprint,
    }));
    assert.deepEqual(newFindings.map(({ rule, file }) => `${rule} ${file}`),
      [`generic-api-key ${REVIEWED_GITLEAKS_IGNORE.historicalPath}`],
      'the historical ignore set must not hide a new credential in the same report path');
    assert.equal(newFindings[0].commit, newCommit);
    assert.ok(!historicalIgnore.split('\n').includes(newFindings[0].fingerprint),
      'a new commit must not borrow a reviewed historical fingerprint');
  } finally {
    fs.rmSync(scratch, { recursive: true, force: true });
  }
});

function headingSequence(text) {
  const headings = [];
  let fence = null;
  for (const line of text.split('\n')) {
    const marker = /^(\s{0,3})(`{3,}|~{3,})/.exec(line);
    if (marker) {
      if (!fence) fence = marker[2][0];
      else if (marker[2][0] === fence) fence = null;
      continue;
    }
    if (fence) continue;
    const heading = /^(#{2,3})\s+(.*?)\s*#*\s*$/.exec(line);
    if (heading) headings.push({ level: heading[1].length, text: heading[2] });
  }
  return headings;
}

test('bilingual books: every Chinese counterpart carries the H2/H3 chapters of its English book', () => {
  const pairs = tracked.filter((file) => file.startsWith('docs/') && file.endsWith('.zh-CN.md')
    && exists(file.replace(/\.zh-CN\.md$/, '.md')))
    .map((file) => [file.replace(/\.zh-CN\.md$/, '.md'), file]);
  pairs.push(['README.md', 'README.zh-CN.md']);
  for (const book of ['INDEX', 'GUIDE', 'ARCHITECTURE', 'SDK', 'SA-MODULE-PROTOCOL',
    'SA-POST-QUANTUM', 'OPERATIONS', 'SECURITY', 'SA-WALLET-EXPERIENCE',
    'SA-WITNESS-DIAGNOSTICS', 'SA-INDEXER-DISCOVERY', 'SA-SPEC']) {
    assert.ok(pairs.some(([en]) => en === `docs/${book}.md`), `missing Chinese counterpart for ${book}`);
  }
  for (const [english, chinese] of pairs) {
    const expected = headingSequence(read(english)).map(({level}) => level);
    const found = headingSequence(read(chinese)).map(({level}) => level);
    assert.deepEqual(found, expected, `${chinese}: H2/H3 structure differs from ${english}`);
  }
});

const retiredNative = /\b(?:smartaccount-v6\.idl\.json|GetNonceSequence|getNonceSequence|executeUserOp|validateUserOp|registerAccount|builtinEnabled|moduleRevision|setBuiltinAuthorization|setRequiredValidator|proposeConfiguration|registerRekey|cancelRekey|getRekey|HF_AccountRekey|RekeyKind)\b/;
const retiredProposals = /(?:nep-smartaccount-(?:entry-verifier|module-interface|module-profiles)|nep-cryptolib-post-quantum)\.md/i;
// Migration phrasing uses the same window-based negation rule as
// scripts/check_unified_protocol.py: a denial word within the 30 characters
// before the phrase, cut at the last clause boundary, makes it a legitimate
// denial (including insertions like 「没有任何原址迁入」 or "without any
// original-address migration"); affirmatives still fail.
const migrationPhrase = /原址迁入|保留原地址|原址迁移|(?:original-address|address-preserving)\s+migration/gi;
const negationEn = /\b(?:no|not|never|without|nor|neither|cannot|can't|won't|isn't|aren't|doesn't|don't|didn't)\b/i;
const negationZh = /[不未没无]/;
function retiredMigrationHit(text) {
  for (const m of text.matchAll(migrationPhrase)) {
    let window = text.slice(Math.max(0, m.index - 30), m.index);
    const cuts = [...window.matchAll(/[。！？；.!?\n]/g)];
    if (cuts.length) window = window.slice(cuts[cuts.length - 1].index + 1);
    if (!negationEn.test(window) && !negationZh.test(window)) return m[0];
  }
  return null;
}

function nativeReaderProblems(file, text) {
  const problems = [];
  for (const [, raw] of text.matchAll(/\[[^\]\n]+\]\(([^\s)]+)\)/g)) {
    if (/^(?:[a-z][a-z\d+.-]*:|[/#])/i.test(raw)) continue;
    const target = path.posix.normalize(path.posix.join(path.posix.dirname(file), raw.split('#')[0]));
    if (!exists(target)) problems.push(`missing checkout target: ${target}`);
    if (retiredProposals.test(target)) problems.push(`retired draft is in active navigation: ${target}`);
  }
  if (retiredNative.test(text)) problems.push(`retired protocol name: ${text.match(retiredNative)[0]}`);
  const migrationHit = retiredMigrationHit(text);
  if (migrationHit) problems.push(`retired migration phrasing: ${migrationHit}`);
  return problems;
}

test('reader docs link to protocol/, not retired drafts or legacy protocols', () => {
  for (const file of tracked.filter((name) => /^docs\/(?:INDEX|GUIDE|ARCHITECTURE|SDK|SA-MODULE-PROTOCOL|SA-POST-QUANTUM|OPERATIONS|SECURITY)(?:\.zh-CN)?\.md$/.test(name))) {
    const text = read(file);
    assert.ok(text.includes(`(../${protocolPath})`), `${file}: missing canonical protocol link`);
    assert.deepEqual(nativeReaderProblems(file, text), [], file);
  }
  assert.ok(exists('protocol/profile.json'));
  assert.equal(nativeAbi.abiVersion, 1);
  for (const method of ['bootstrapAccount', 'registerKey', 'verify', 'rotateCustody', 'proposeThreshold', 'applyThreshold', 'cancelThreshold', 'getAccount', 'getProtocolInfo']) {
    assert.ok(nativeAbiNames.has(method), `active native method missing: ${method}`);
  }
  const original = read('docs/INDEX.md');
  const planted = `${original}\n[retired](proposals/nep-smartaccount-entry-verifier.md) \`getNonceSequence\` [missing](missing.md)`;
  const failures = nativeReaderProblems('docs/INDEX.md', planted);
  assert.ok(failures.some((failure) => failure.startsWith('retired draft')));
  assert.ok(failures.includes('retired protocol name: getNonceSequence'));
  assert.ok(failures.includes('missing checkout target: docs/missing.md'));
  const affirmative = nativeReaderProblems('docs/INDEX.md', `${original}\nWe plan an original-address migration; call registerRekey next.`);
  assert.ok(affirmative.some((failure) => failure.startsWith('retired migration phrasing')));
  assert.ok(affirmative.includes('retired protocol name: registerRekey'));
  const denial = nativeReaderProblems('docs/INDEX.md', `${original}\nThere is no address-preserving migration exists or is planned. 不存在原址迁入，不保留原地址。`);
  assert.deepEqual(denial, []);
  const zhAffirmative = nativeReaderProblems('docs/INDEX.md', `${original}\n下一步支持原址迁移。`);
  assert.ok(zhAffirmative.some((failure) => failure.startsWith('retired migration phrasing')));
  const insertionDenial = nativeReaderProblems('docs/INDEX.md', `${original}\n不存在任何原址迁移，没有任何原址迁入。Launch proceeds without any original-address migration; no address-preserving migration of any form is planned.`);
  assert.deepEqual(insertionDenial, []);
  const crossClause = nativeReaderProblems('docs/INDEX.md', `${original}\n不存在原址迁入。We will ship an address-preserving migration.`);
  assert.ok(crossClause.some((failure) => failure.startsWith('retired migration phrasing')));
});

test('both indices route to NEPs, decks/whitepapers, and open gates without deleted archives', () => {
  const evidence = read('docs/engineering/VERIFICATION-AND-GATES.md');
  const nativeCount = evidence.match(/Full NeoVM & consensus overlay tests \(`([\d,]+)\/\1`/)?.[1];
  const sdkCount = evidence.match(/`(\d+)\/\1` unit tests/)?.[1];
  assert.equal(nativeCount, '1,605');
  assert.equal(sdkCount, '70');
  for (const lang of ['', '.zh']) {
    const help = read(`frontend/src/assets/docs/sdk-usage${lang}.md`);
    for (const token of ['prepareSingleKeyTransaction', 'confirmSingleKeyOpening', '5,266 B', '3,313 B']) assert.ok(help.includes(token), token);
  }
  const repo = 'https://github.com/r3e-network/neo-os-aa';
  for (const file of ['frontend/package.json', 'sdk/js/package.json']) {
    const pkg = JSON.parse(read(file));
    assert.equal(pkg.homepage, repo);
    assert.equal(pkg.repository.url, `git+${repo}.git`);
  }
  assert.ok(read('frontend/src/components/layout/MainLayout.vue').includes(repo));
  for (const suffix of ['.md', '.zh-CN.md']) {
    const readme = read(`README${suffix}`);
    assert.ok(readme.includes(`${sdkCount} ${suffix === '.md' ? 'unit' : '项单元'}`));
    const frontendCount = evidence.match(/`(\d+)` passed unit/)?.[1];
    assert.ok(readme.includes(`${frontendCount} ${suffix === '.md' ? 'unit' : '项单元'}`));
  }
  for (const file of ['docs/INDEX.md', 'docs/INDEX.zh-CN.md']) {
    const text = read(file);
    assert.ok(text.includes(nativeCount), `${file}: stale native test count`);
    assert.ok(text.includes(file.endsWith('.zh-CN.md') ? `${sdkCount} 条 JS SDK` : `${sdkCount} JS SDK`), `${file}: stale SDK test count`);
    for (const token of [
      'protocol/neps/README.md',
      'engineering/VERIFICATION-AND-GATES.md',
      'engineering/SMARTACCOUNT-STABLE-ADDRESS.zh-CN.md',
      'SA-NATIVE-OPEN-BOUNDARIES.json',
      'Neo-SmartAccount-Whitepaper-zh-CN.pdf',
      'Neo-SmartAccount-Whitepaper-en-US.pdf',
      'Neo-SmartAccount-Protocol-Design-zh-CN.pptx',
      'Neo-SmartAccount-Protocol-Design-en-US.pptx',
      'Neo-SmartAccount-Protocol-Design-zh-CN.script.md',
      'Neo-SmartAccount-Protocol-Design-en-US.script.md',
      ...['zh-CN', 'en-US'].flatMap(lang => [
        `Neo-Post-Quantum-Whitepaper-${lang}.pdf`,
        `Neo-Post-Quantum-Protocol-Design-${lang}.pptx`,
        `Neo-Post-Quantum-Protocol-Design-${lang}.script.md`,
      ]),
    ]) {
      assert.ok(text.includes(token), `${file}: missing ${token}`);
      if (/^Neo-(SmartAccount|Post-Quantum)-/.test(token)) {
        assert.ok(exists(`docs/${token}`), `missing generated deliverable: docs/${token}`);
        for (const readme of ['README.md', 'README.zh-CN.md']) {
          assert.ok(read(readme).includes(`docs/${token}`), `${readme}: missing ${token}`);
        }
      }
    }
    assert.doesNotMatch(text, /presentation-20261210|PRESENTATION\.zh-CN|conformance-v5|Neo-Smart-Account-/);
  }
  for (const token of ['SmartAccountWitnessFirst.v', 'SA-NATIVE-OPEN-BOUNDARIES.json', 'build_materials.py']) {
    assert.ok(evidence.includes(token), `VERIFICATION-AND-GATES.md missing token: ${token}`);
  }
  assert.doesNotMatch(evidence, /conformance-v5|formal\/units|formal\/\.runs/);
});
