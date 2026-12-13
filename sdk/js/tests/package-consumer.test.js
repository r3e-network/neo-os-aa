const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');
const { spawnSync } = require('node:child_process');
const { createRequire } = require('node:module');

const sdkRoot = path.resolve(__dirname, '..');

function run(command, args, cwd) {
  const env = { ...process.env };
  delete env.NODE_PATH;
  delete env.NODE_OPTIONS;
  const result = spawnSync(command, args, {
    cwd,
    env,
    encoding: 'utf8',
    timeout: 120_000,
    maxBuffer: 4 * 1024 * 1024,
    shell: process.platform === 'win32' && /\.cmd$/i.test(command),
  });
  assert.ifError(result.error);
  assert.equal(result.status, 0, `${command} ${args.join(' ')}\n${result.stdout}\n${result.stderr}`);
  return result.stdout;
}

function npm(args, cwd) {
  return process.env.npm_execpath
    ? run(process.execPath, [process.env.npm_execpath, ...args], cwd)
    : run(process.platform === 'win32' ? 'npm.cmd' : 'npm', args, cwd);
}

async function filesBelow(directory) {
  const files = [];
  for (const entry of await fs.readdir(directory, { withFileTypes: true })) {
    const file = path.join(directory, entry.name);
    assert.equal(entry.isSymbolicLink(), false, `no package symlinks: ${file}`);
    if (entry.isDirectory()) files.push(...await filesBelow(file));
    else files.push(file);
  }
  return files.sort();
}

test('the real npm tarball is a self-contained, reproducible production package', { timeout: 300_000 }, async (t) => {
  const temporary = await fs.realpath(await fs.mkdtemp(path.join(os.tmpdir(), 'neo-sa-package-')));
  t.after(() => fs.rm(temporary, { recursive: true, force: true }));
  const packDirectory = path.join(temporary, 'pack');
  const consumer = path.join(temporary, 'consumer');
  await fs.mkdir(packDirectory);
  await fs.mkdir(consumer);

  const [packed] = JSON.parse(npm(['pack', '--json', '--pack-destination', packDirectory], sdkRoot));
  const tarball = path.join(packDirectory, packed.filename);
  const firstBytes = await fs.readFile(tarball);
  await fs.mkdir(path.join(sdkRoot, 'dist'), { recursive: true });
  await fs.writeFile(path.join(sdkRoot, 'dist', 'obsolete-package-output.js'), 'throw new Error("stale output");\n');
  const [repacked] = JSON.parse(npm(['pack', '--json', '--pack-destination', packDirectory], sdkRoot));
  assert.equal(repacked.integrity, packed.integrity);
  assert.deepEqual(await fs.readFile(tarball), firstBytes, 'repeated prepack produces identical bytes');
  await assert.rejects(fs.access(path.join(sdkRoot, 'dist', 'obsolete-package-output.js')), { code: 'ENOENT' });

  await fs.writeFile(path.join(consumer, 'package.json'), JSON.stringify({ name: 'sdk-consumer', private: true }));
  npm(['install', '--omit=dev', '--ignore-scripts', '--no-audit', '--no-fund', tarball], consumer);

  await t.test('CommonJS and ESM consumers execute the SmartAccount runtime graph without workspace access', () => {
    const exportedNames = JSON.parse(run(process.execPath, ['--input-type=commonjs', '-e', `
      const assert = require('node:assert/strict');
      const sdk = require('@r3e-network/neo-smart-account');
      const explicit = require('@r3e-network/neo-smart-account/native');
      assert.equal(sdk, explicit);
      assert.equal(sdk.PROTOCOL_VERSION, 1);
      assert.equal(sdk.ABI_VERSION, 1);
      assert.equal(sdk.RECORD_SCHEMA_VERSION, 1);
      assert.equal(sdk.THRESHOLD_DELAY_BLOCKS, 40320);
      assert.equal(sdk.RECOVERY_WINDOW_BLOCKS, 40320);
      assert.equal(sdk.PROOF_TAG_BOOTSTRAP_THRESHOLD, 4);
      assert.equal(sdk.NativeSmartAccountClient, undefined, 'no legacy client');
      assert.equal(sdk.encodeOperation, undefined, 'no legacy UserOperation codec');
      const accountId = Uint8Array.from({ length: 20 }, () => 42);
      assert.deepEqual(sdk.fromDisplayHash160(sdk.toDisplayHash160(accountId)), accountId);
      assert.equal(sdk.proxyScript(accountId).length, 60);
      assert.deepEqual(sdk.resolveAccountIdentity({ accountId }).verificationScript, sdk.proxyScript(accountId));
      assert.equal(sdk.proxyAddress(accountId).length, 20);
      assert.equal(sdk.bootstrapPrefixScript(accountId).length, 70);
      const txHash = new Uint8Array(32).fill(7);
      assert.equal(sdk.nativeDigest(860833102, txHash, 4).length, 32);
      assert.equal(sdk.txDigest(860833102, accountId, 1n, 0n, txHash).length, 32);
      for (const [key, value] of Object.entries(sdk)) assert.notEqual(value, undefined, key);
      process.stdout.write(JSON.stringify(Object.keys(sdk).sort()));
    `], consumer));
    assert.deepEqual(exportedNames, Object.keys(require('../src/index')).sort(), 'every source export reaches consumers');
    run(process.execPath, ['--input-type=module', '-e', `
      import assert from 'node:assert/strict';
      import sdk from '@r3e-network/neo-smart-account';
      import * as namedExports from '@r3e-network/neo-smart-account';
      import explicit from '@r3e-network/neo-smart-account/native';
      import { createRequire } from 'node:module';
      const require = createRequire(import.meta.url);
      assert.equal(sdk, explicit);
      assert.equal(sdk, require('@r3e-network/neo-smart-account'));
      for (const key of Object.keys(sdk)) assert.equal(namedExports[key], sdk[key], key);
    `], consumer);
  });

  await t.test('installed package builds Track A, bootstrap, rotation, and threshold proofs offline', () => {
    run(process.execPath, ['--input-type=module', '-e', `
      import assert from 'node:assert/strict';
      import { p256 } from '@noble/curves/nist.js';
      import {
        keyHash, accountIdFromKeyHash, proxyAddress, resolveAccountIdentity, nativeUnifiedScript, nativeUnifiedInvocation,
        nativeDigest, txDigest, rotateDigest, proposeThresholdDigest, cancelThresholdDigest,
        buildSingleProof, buildBootstrapProof, buildThresholdProof, smartAccountInvocation,
        checkPqQuorumCompleteness, verifySignature, parseThresholdProof,
      } from '@r3e-network/neo-smart-account/native';

      const sk = new Uint8Array(32).fill(0x42);
      const pk = p256.getPublicKey(sk);
      const kh = keyHash(1, pk);
      const accountId = accountIdFromKeyHash(kh);
      assert.deepEqual(resolveAccountIdentity({ accountId }).receivingAddress, proxyAddress(accountId));
      assert.equal(proxyAddress(accountId).length, 20);
      assert.equal(nativeUnifiedScript(new Uint8Array(32).fill(1)).length, 39);

      const txHash = new Uint8Array(32).fill(9);
      const dNat = nativeDigest(42, txHash, 1);
      const sigNat = p256.sign(dNat, sk, { prehash: false });
      assert.equal(verifySignature(1, dNat, sigNat, pk), true);
      assert.equal(nativeUnifiedInvocation(1, pk, sigNat).length, 102);

      const dBoot = txDigest(42, accountId, 0n, 0n, txHash);
      const sigBoot = p256.sign(dBoot, sk, { prehash: false });
      const bootBlob = buildBootstrapProof(1, pk, sigBoot);
      assert.equal(smartAccountInvocation(bootBlob).length, bootBlob.length + 2);

      const sigSingle = p256.sign(txDigest(42, accountId, 1n, 0n, txHash), sk, { prehash: false });
      assert.equal(buildSingleProof(sigSingle, 1).length, 65);

      const m1 = new Uint8Array(32).fill(0x11);
      const m2 = new Uint8Array(32).fill(0x22);
      const rot = rotateDigest(42, accountId, 1n, 0n, 4, m1, 500);
      const prop = proposeThresholdDigest(42, accountId, 1n, 0n, 500, 2, [m2, m1]);
      const canc = cancelThresholdDigest(42, accountId, 1n, 0n, prop);
      assert.notDeepEqual(rot, prop);
      assert.notDeepEqual(prop, canc);

      const roster = [m1, m2];
      const tBlob = buildThresholdProof([
        { keyHash: m2, schemeId: 1, signature: sigSingle },
        { keyHash: m1, schemeId: 1, signature: sigSingle },
      ], roster);
      const parsed = parseThresholdProof(tBlob, roster, new Map([
        [Buffer.from(m1).toString('hex'), 1],
        [Buffer.from(m2).toString('hex'), 1],
      ]));
      assert.deepEqual(parsed.entries.map(e => Buffer.from(e.keyHash).toString('hex')), [
        Buffer.from(m1).toString('hex'),
        Buffer.from(m2).toString('hex'),
      ]);

      const status = checkPqQuorumCompleteness({
        exists: true, custodySchemeId: 4, custodyKeyHash: m1, mode: 1, epoch: 2n, rosterGen: 1n,
        thresholdM: 2, members: [m1, m2],
      }, new Map([[Buffer.from(m1).toString('hex'), 4], [Buffer.from(m2).toString('hex'), 1]]));
      assert.equal(status.pqProtected, true);
    `], consumer);
  });

  const packageRoot = path.join(consumer, 'node_modules', packed.name);
  const manifest = JSON.parse(await fs.readFile(path.join(packageRoot, 'package.json'), 'utf8'));
  await t.test('all exported paths and relative module imports stay inside the installed package', async () => {
    const inside = (file) => {
      const relative = path.relative(packageRoot, file);
      assert.ok(relative && !relative.startsWith(`..${path.sep}`) && relative !== '..' && !path.isAbsolute(relative), file);
    };
    for (const [entry, conditions] of Object.entries(manifest.exports)) {
      const specifier = entry === '.' ? packed.name : `${packed.name}/${entry.slice(2)}`;
      run(process.execPath, ['-e', `require(${JSON.stringify(specifier)})`], consumer);
      run(process.execPath, ['--input-type=module', '-e', `await import(${JSON.stringify(specifier)})`], consumer);
      for (const file of Object.values(conditions)) {
        inside(path.resolve(packageRoot, file));
        await fs.access(path.resolve(packageRoot, file));
      }
    }
    const files = await filesBelow(packageRoot);
    const canonicalFiles = [
      'sdk/js/src/index.js', 'sdk/js/src/index.d.ts', 'sdk/js/src/native/smartAccount.js', 'sdk/js/src/native/smartAccount.d.ts',
      'shared/nativeSmartAccount.mjs', 'shared/nativeDiscovery.mjs', 'shared/nativeManifest.mjs', 'shared/pqKeystore.mjs', 'LICENSE',
    ];
    assert.deepEqual(packed.files.map((file) => file.path).sort(), [
      'PACKAGING.md', 'package.json', 'dist/index.mjs', 'dist/native.mjs', ...canonicalFiles.map((file) => `dist/${file}`),
    ].sort(), 'the tarball contains only the SmartAccount SDK and package metadata');
    for (const file of canonicalFiles) {
      assert.deepEqual(
        await fs.readFile(path.join(packageRoot, 'dist', file)),
        await fs.readFile(path.resolve(sdkRoot, '../..', file)),
        `canonical source bytes preserved: ${file}`,
      );
    }
    for (const file of files) {
      if (!/\.(?:js|mjs|cjs)$/.test(file)) continue;
      const source = await fs.readFile(file, 'utf8');
      const requires = [...source.matchAll(/\brequire\s*\(\s*['"]([^'"]+)['"]\s*\)/g)];
      const imports = [...source.matchAll(/\bfrom\s+['"]([^'"]+)['"]/g)];
      for (const [, specifier] of [...requires, ...imports]) {
        if (!specifier.startsWith('.')) continue;
        const resolved = createRequire(file).resolve(specifier);
        inside(resolved);
        await fs.access(resolved);
      }
    }
    for (const forbidden of ['@cityofzion/neon-js', '@noble/post-quantum', 'ethers', 'typescript']) {
      await assert.rejects(fs.access(path.join(consumer, 'node_modules', forbidden)), { code: 'ENOENT' });
    }
    for (const file of packed.files) {
      assert.ok(!/(^|\/)(?:node_modules|tests|contracts|reports|\.env[^/]*)(\/|$)/.test(file.path), file.path);
    }
  });

  await t.test('TypeScript resolves shipped declarations with no repository path aliases', async () => {
    for (const file of ['consumer', 'consumer-native']) {
      for (const ext of ['cts', 'mts']) {
        await fs.copyFile(path.join(__dirname, 'types', `${file}.ts`), path.join(consumer, `${file}.${ext}`));
      }
    }
    await fs.writeFile(path.join(consumer, 'tsconfig.json'), JSON.stringify({
      compilerOptions: {
        target: 'ES2020',
        module: 'NodeNext',
        moduleResolution: 'NodeNext',
        strict: true,
        noEmit: true,
        skipLibCheck: false,
        types: [],
      },
      files: ['consumer.cts', 'consumer.mts', 'consumer-native.cts', 'consumer-native.mts'],
    }));
    const typescriptManifestPath = require.resolve('typescript/package.json');
    const typescriptManifest = JSON.parse(await fs.readFile(typescriptManifestPath, 'utf8'));
    const tsc = path.resolve(path.dirname(typescriptManifestPath), typescriptManifest.bin.tsc);
    run(process.execPath, [tsc, '--project', 'tsconfig.json'], consumer);
  });
});
