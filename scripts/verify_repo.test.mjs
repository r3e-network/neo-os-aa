import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import test from 'node:test';

const readWorkflow = (url) => fs.readFileSync(url, 'utf8').replace(/\r\n?/g, '\n');

function resolveBash() {
  if (process.platform === 'win32') {
    for (const candidate of [
      'C:\\Program Files\\Git\\bin\\bash.exe',
      'C:\\Program Files\\Git\\usr\\bin\\bash.exe',
    ]) {
      if (fs.existsSync(candidate)) return candidate;
    }
  }
  return 'bash';
}

const BASH_BIN = resolveBash();

function dispatch(t, args = [], failMatch = '', envOverrides = {}) {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'account-verify-'));
  t.after(() => fs.rmSync(root, { recursive: true, force: true }));

  for (const dir of ['scripts', 'protocol', 'formal', 'sdk/js/tests', 'frontend', 'commands']) {
    fs.mkdirSync(path.join(root, dir), { recursive: true });
  }
  if (envOverrides.VERIFY_OMIT_NATIVE_TEST !== '1') {
    fs.writeFileSync(path.join(root, 'sdk/js/tests/native-smartaccount.unit.test.js'), '// dispatch fixture\n');
  }

  const nativeCore = path.join(root, 'native-core');
  fs.mkdirSync(path.join(nativeCore, 'src/Neo'), { recursive: true });
  fs.writeFileSync(path.join(nativeCore, 'src/Neo/Neo.csproj'), '<Project />\n');
  fs.copyFileSync(new URL('./verify_repo.sh', import.meta.url), path.join(root, 'scripts/verify_repo.sh'));

  const stub = [
    '#!/bin/bash',
    'printf "%s %s\\n" "${0##*/}" "$*" >> "$VERIFY_TRACE"',
    'if [[ -n "$VERIFY_FAIL_MATCH" && "$*" == *"$VERIFY_FAIL_MATCH"* ]]; then exit 41; fi',
    'exit 0',
    '',
  ].join('\n');

  const commands = envOverrides.VERIFY_WITH_COQC === '1'
    ? ['node', 'python3', 'dotnet', 'npm', 'coqc']
    : ['node', 'python3', 'dotnet', 'npm'];
  for (const command of commands) {
    fs.writeFileSync(path.join(root, 'commands', command), stub, { mode: 0o755 });
  }

  const trace = path.join(root, 'commands.log');
  const commandDir = path.join(root, 'commands');
  const basePath = envOverrides.VERIFY_ISOLATE_COMMANDS === '1'
    ? [commandDir, path.dirname(BASH_BIN)].join(path.delimiter)
    : `${commandDir}${path.delimiter}${process.env.PATH || ''}`;
  const env = {
    ...process.env,
    PATH: basePath,
    HOME: root,
    TMPDIR: root,
    LANG: 'C',
    VERIFY_TRACE: trace,
    VERIFY_FAIL_MATCH: failMatch,
    NEOOS_NATIVE_CORE_SOURCE: nativeCore,
    NEOOS_REQUIRE_COMPLETE: '0',
    ...envOverrides,
  };

  const result = spawnSync(BASH_BIN, [path.join(root, 'scripts/verify_repo.sh'), ...args], {
    cwd: root,
    encoding: 'utf8',
    env,
  });

  return {
    ...result,
    root,
    trace: fs.existsSync(trace) ? fs.readFileSync(trace, 'utf8') : '',
  };
}

test('default native dispatch executes protocol, script, C#, SDK, localchain and frontend lanes', (t) => {
  const result = dispatch(t);
  assert.equal(result.status, 0, result.stderr);
  assert.match(result.trace, /node --test scripts\/repo_hygiene\.test\.mjs/);
  assert.match(result.trace, /python3 protocol\/verify_protocol\.py/);
  assert.match(result.trace, /python3 scripts\/check_native_smartaccount_abi\.py/);
  assert.match(result.trace, /python3 scripts\/check_requirement_ids\.py/);
  assert.match(result.trace, /python3 scripts\/native_purity\.py/);
  assert.match(result.trace, /python3 scripts\/native_source_budget\.py/);
  assert.match(result.trace, /python3 scripts\/build_materials\.py --check/);
  assert.match(result.trace, /dotnet build SmartAccount\.sln -c Release -p:CandidateCoreRoot=.*neo-os|dotnet build SmartAccount\.sln -c Release -p:CandidateCoreRoot=/);
  assert.match(result.trace, /dotnet test tests\/SmartAccount\.Native\.Tests\/SmartAccount\.Tests\.csproj -c Release -p:CandidateCoreRoot=/);
  assert.match(result.trace, /node scripts\/check_native_receiving_addresses\.cjs /);
  assert.match(result.trace, /node --test scripts\/witness_encoding\.test\.mjs/);
  assert.match(result.trace, /node --test tests\/localchain\/validator-agreement\.test\.cjs/);
  assert.match(result.trace, /npm run types:check/);
  assert.match(result.trace, /npm run test:package/);
  assert.match(result.trace, /npm run audit:prod/);
  assert.match(result.trace, /node scripts\/sync-frontend-docs\.mjs --check/);
  assert.match(result.trace, /node --test tests\/localchain\/native-rpc-transport\.test\.mjs/);
  assert.match(result.trace, /npm run test:docs-security:browser/);
  assert.match(result.trace, /npm run test:bundle:browser/);
  assert.match(result.trace, /npm run test:native:browser/);
  assert.match(result.trace, /npm run test:e2e:browser:built/);
  assert.match(result.stdout, /formal gate: NOT RUN/);
  assert.match(result.stdout, /status=PARTIAL; notRun=formal\./);
  assert.doesNotMatch(result.trace, /contracts\/custom|--neoexpress|test:operator-recovery:browser/);
});

test('missing pinned core checkout fails closed before running dotnet', (t) => {
  const missing = path.join(os.tmpdir(), 'account-verify-missing-core');
  for (const complete of ['0', '1']) {
    const result = dispatch(t, ['--contracts-only'], '', {
      NEOOS_NATIVE_CORE_SOURCE: missing,
      NEOOS_REQUIRE_COMPLETE: complete,
    });
    assert.equal(result.status, 2);
    assert.match(result.stderr, /required pinned core checkout missing/);
    assert.doesNotMatch(result.trace, /dotnet build|dotnet test/);
    assert.doesNotMatch(result.stdout, /status=PASS/);
  }
});

test('invalid profile flags and retired flags fail closed without dispatching commands', (t) => {
  for (const args of [
    ['--profile', 'custom'],
    ['--profile', 'all'],
    ['--profile', 'unknown'],
    ['--profile=custom'],
    ['--profile'],
    ['--neoexpress'],
    ['--bogus-flag'],
  ]) {
    const result = dispatch(t, args);
    assert.notEqual(result.status, 0, args.join(' '));
    assert.equal(result.trace, '', args.join(' '));
  }
});

test('missing native SDK compatibility suite fails closed', (t) => {
  const result = dispatch(t, ['--sdk-only'], '', { VERIFY_OMIT_NATIVE_TEST: '1' });
  assert.equal(result.status, 2);
  assert.match(result.stderr, /native SDK compatibility tests are missing/);
  assert.doesNotMatch(result.trace, /npm run build|npm test/);
});

test('frontend-only mode skips C# and Python and supports --skip-e2e', (t) => {
  const full = dispatch(t, ['--profile', 'native', '--frontend-only']);
  assert.equal(full.status, 0, full.stderr);
  assert.match(full.trace, /node scripts\/sync-frontend-docs\.mjs --check/);
  assert.match(full.trace, /node --test tests\/localchain\/native-rpc-transport\.test\.mjs/);
  assert.match(full.trace, /npm run test:native:browser/);
  assert.match(full.trace, /npm run test:e2e:browser:built/);
  assert.doesNotMatch(full.trace, /python3|dotnet /);
  assert.match(full.stdout, /status=PASS/);

  const skipE2e = dispatch(t, ['--frontend-only', '--skip-e2e']);
  assert.equal(skipE2e.status, 0, skipE2e.stderr);
  assert.match(skipE2e.trace, /npm run build/);
  assert.doesNotMatch(skipE2e.trace, /test:native:browser|test:e2e:browser:built/);
});

test('--formal executes Coq model checks and emits status=PASS when complete', (t) => {
  const formal = dispatch(t, ['--contracts-only', '--formal'], '', { VERIFY_WITH_COQC: '1' });
  assert.equal(formal.status, 0, formal.stderr);
  assert.match(formal.trace, /python3 -m unittest discover -s formal -p test_\*\.py/);
  assert.match(formal.trace, /python3 formal\/verify\.py --model-only/);
  assert.match(formal.stdout, /status=PASS/);
  assert.doesNotMatch(formal.stdout, /NOT RUN/);

  const missingCoqc = dispatch(t, ['--sdk-only', '--formal'], '', { VERIFY_ISOLATE_COMMANDS: '1' });
  assert.equal(missingCoqc.status, 2);
  assert.match(missingCoqc.stderr, /required Coq compiler \(coqc\) missing for --formal/);
  assert.doesNotMatch(missingCoqc.stdout, /status=PASS/);

  const standaloneFormal = dispatch(t, ['--sdk-only', '--formal'], '', { VERIFY_WITH_COQC: '1' });
  assert.equal(standaloneFormal.status, 0, standaloneFormal.stderr);
  assert.match(standaloneFormal.trace, /python3 formal\/verify\.py --model-only/);
  assert.match(standaloneFormal.stdout, /status=PASS/);

  const incomplete = dispatch(t, [], '', { NEOOS_REQUIRE_COMPLETE: '1' });
  assert.equal(incomplete.status, 2);
  assert.match(incomplete.stderr, /required complete gate unavailable: formal/);
});

test('failures in protocol, ABI, purity, or localchain RPC gates halt downstream build and test steps', (t) => {
  for (const gate of ['protocol/verify_protocol.py', 'check_native_smartaccount_abi.py', 'native_purity.py']) {
    const blocked = dispatch(t, ['--contracts-only'], gate);
    assert.equal(blocked.status, 41, gate);
    assert.doesNotMatch(blocked.trace, /dotnet build|dotnet test/);
  }
  const rpcBlocked = dispatch(t, ['--frontend-only'], 'tests/localchain/native-rpc-transport.test.mjs');
  assert.equal(rpcBlocked.status, 41);
  assert.doesNotMatch(rpcBlocked.trace, /npm test|npm run build/);
});

test('GitHub workflows align to SmartAccount gates, pinned actions, and never watch archived reports', () => {
  const ci = readWorkflow(new URL('../.github/workflows/ci.yml', import.meta.url));
  const native = readWorkflow(new URL('../.github/workflows/native-profile.yml', import.meta.url));
  const corpus = readWorkflow(new URL('../.github/workflows/protocol-corpus.yml', import.meta.url));

  assert.match(ci, /python3 protocol\/verify_protocol\.py/);
  assert.match(ci, /python3 scripts\/check_native_smartaccount_abi\.py/);
  assert.match(ci, /python3 scripts\/check_requirement_ids\.py/);
  assert.match(ci, /python3 scripts\/native_purity\.py/);
  assert.match(ci, /python3 scripts\/native_source_budget\.py/);
  assert.match(ci, /run: \.\/scripts\/verify_repo\.sh --profile native/);
  assert.match(ci, /run: npm run test:native:browser/);
  assert.doesNotMatch(ci, /conformance-v5\/candidate\/materialize\.py|--profile custom/);

  assert.match(native, /protocol\/\*\*/);
  assert.match(native, /contracts\/native\/\*\*/);
  assert.match(native, /formal\/coq\/SmartAccountWitnessFirst\.v/);
  for (const file of ['coq/SmartAccountCil.v', 'read_cil.ps1', 'check_cil.py', 'test_cil.py']) {
    assert.equal(native.split(`'formal/${file}'`).length, 3, file);
  }
  const check = 'python3 -B formal/check_cil.py contracts/native/bin/Release/net10.0/Neo.dll';
  assert.ok(native.indexOf(check) > native.indexOf('./scripts/verify_repo.sh --profile native --contracts-only'));
  assert.match(native, /python3 -B -m unittest formal\.test_cil/);
  assert.match(native, /\.\/scripts\/verify_repo\.sh --profile native --contracts-only/);
  assert.doesNotMatch(native, /docs\/reports\/|conformance-v5\/candidate\/materialize\.py/);

  assert.match(corpus, /protocol\/verify_protocol\.py/);
  assert.match(corpus, /formal\/verify\.py --model-only/);
  assert.match(corpus, /scripts\/test_materials\.py/);
  assert.match(corpus, /apt-get install -y coq/);
});

test('both workflows test an isolated Iara export of the pinned public core', () => {
  for (const name of ['ci', 'native-profile']) {
    const workflow = readWorkflow(new URL(`../.github/workflows/${name}.yml`, import.meta.url));
    const prepare = workflow.indexOf('python3 -B contracts/native/core-compat/prepare.py');
    assert.ok(prepare > workflow.indexOf('repository: jim8y/neo'));
    assert.ok(prepare < workflow.indexOf('./scripts/verify_repo.sh --profile native'));
    assert.ok(workflow.includes('--source "$GITHUB_WORKSPACE/native-core"'));
    assert.ok(workflow.includes('--output "$RUNNER_TEMP/native-core-iara"'));
    assert.ok(workflow.includes('NEOOS_NATIVE_CORE_SOURCE: ${{ runner.temp }}/native-core-iara'));
    assert.ok(!workflow.includes('NEOOS_NATIVE_CORE_SOURCE: ${{ github.workspace }}/native-core'));
  }
});

test('native workflow tests a single Iara binary with all fee methods', () => {
  const workflow = readWorkflow(new URL('../.github/workflows/native-profile.yml', import.meta.url));
  const steps = workflow.split('      - name: ');
  assert.ok(!workflow.includes('EnablePaymaster'));
  const nativeTests = steps.filter(step => step.includes('./scripts/verify_repo.sh --profile native --contracts-only'));
  assert.equal(nativeTests.length, 1);
  assert.ok(nativeTests[0].includes('NEOOS_NATIVE_CORE_SOURCE:'));
});

test('native workflow tracks wallet vectors for pushes and pull requests', () => {
  const workflow = readWorkflow(new URL('../.github/workflows/native-profile.yml', import.meta.url));
  const filters = workflow.split('  workflow_dispatch:')[0].split('    paths:\n').slice(1);
  assert.equal(filters.length, 2);
  for (const filter of filters) {
    const paths = filter.split('\n').filter(line => line.startsWith('      - '));
    for (const pattern of ['tests/fixtures/*.json', 'sdk/js/tests/account-identity.unit.test.js',
      'sdk/js/tests/registered-key*', 'formal/wire_examples.mjs']) {
      assert.ok(paths.includes(`      - '${pattern}'`), pattern);
    }
  }
});

test('native job reports the compiled check separately from model verification', () => {
  const workflow = readWorkflow(new URL('../.github/workflows/native-profile.yml', import.meta.url));
  assert.match(workflow, /id: compiled_arithmetic/);
  assert.match(workflow, /steps\.compiled_arithmetic\.outcome/);
  assert.match(workflow, /protocol-corpus\.yml/);
  assert.doesNotMatch(workflow, /Neither the formal model gate nor/);
});

test('formal help reflects the required commands and verification scope', (t) => {
  const help = dispatch(t, ['--help']);
  assert.equal(help.status, 0);
  assert.match(help.stdout, /--formal.*coqc.*coqchk/);
  assert.doesNotMatch(help.stdout, /Coq 8\.18\.0/);
});

test('manual database replay points to the maintained instructions', () => {
  const sql = readWorkflow(new URL('../supabase/tests/replay_assertions.sql', import.meta.url));
  assert.match(sql, /supabase\/README\.md/);
  assert.doesNotMatch(sql, /\.yml\.disabled/);
  assert.equal(fs.existsSync(new URL('../.github/workflows/supabase-migrations.yml.disabled', import.meta.url)), false);
  const guide = readWorkflow(new URL('../supabase/README.md', import.meta.url));
  assert.ok(guide.includes('supabase/migrations/*.sql'));
  assert.ok(guide.includes('supabase/tests/replay_assertions.sql'));
});
