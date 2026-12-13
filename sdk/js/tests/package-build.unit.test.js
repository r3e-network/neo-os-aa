const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');
const { spawnSync } = require('node:child_process');

async function buildFixture(t) {
  const root = await fs.mkdtemp(path.join(os.tmpdir(), 'neo-sa-build-'));
  t.after(() => fs.rm(root, { recursive: true, force: true }));
  const sdk = path.join(root, 'sdk/js');
  await fs.mkdir(path.join(sdk, 'scripts'), { recursive: true });
  await fs.mkdir(path.join(sdk, 'src/native'), { recursive: true });
  await fs.mkdir(path.join(root, 'shared'));
  await fs.copyFile(path.join(__dirname, '../scripts/build-package.mjs'), path.join(sdk, 'scripts/build-package.mjs'));
  await fs.writeFile(path.join(root, 'LICENSE'), 'license fixture');
  await fs.writeFile(path.join(sdk, 'src/index.js'), "module.exports = require('./native/smartAccount.js');\n");
  await fs.writeFile(path.join(sdk, 'src/index.d.ts'), "export * from './native/smartAccount';\n");
  await fs.writeFile(path.join(sdk, 'src/native/smartAccount.js'), "module.exports = require('../../../../shared/nativeSmartAccount.mjs');\n");
  await fs.writeFile(path.join(sdk, 'src/native/smartAccount.d.ts'), 'export declare const value: number;\n');
  await fs.writeFile(path.join(root, 'shared/nativeSmartAccount.mjs'), 'export const value = 1;\n');
  await fs.writeFile(path.join(root, 'shared/nativeDiscovery.mjs'), '');
  await fs.writeFile(path.join(root, 'shared/nativeManifest.mjs'), '');
  await fs.writeFile(path.join(root, 'shared/pqKeystore.mjs'), '');
  const run = () => spawnSync(process.execPath, [path.join(sdk, 'scripts/build-package.mjs')], {
    cwd: os.tmpdir(), encoding: 'utf8', timeout: 10_000,
  });
  return { root, sdk, run };
}

test('package build copies only the native source graph from any cwd and clears old output', async (t) => {
  const { root, sdk, run } = await buildFixture(t);
  await fs.writeFile(path.join(sdk, 'src/.env'), 'not for publication');
  await fs.writeFile(path.join(root, 'shared/unrelated.mjs'), 'export const unrelated = 2;\n');
  await fs.mkdir(path.join(sdk, 'dist'));
  await fs.writeFile(path.join(sdk, 'dist/stale.mjs'), 'export const stale = 3;\n');
  const result = run();
  assert.equal(result.status, 0, result.stderr);
  assert.equal(await fs.readFile(path.join(sdk, 'dist/sdk/js/src/native/smartAccount.d.ts'), 'utf8'), 'export declare const value: number;\n');
  assert.equal(await fs.readFile(path.join(sdk, 'dist/shared/nativeSmartAccount.mjs'), 'utf8'), 'export const value = 1;\n');
  assert.equal(await fs.readFile(path.join(sdk, 'dist/LICENSE'), 'utf8'), 'license fixture');
  const url = (name) => JSON.stringify(require('node:url').pathToFileURL(path.join(sdk, 'dist', name)).href);
  const imported = spawnSync(process.execPath, ['--input-type=module', '-e', `
    import sdk, { value } from ${url('index.mjs')};
    import explicit, { value as nativeValue } from ${url('native.mjs')};
    if (value !== 1 || nativeValue !== value || explicit !== sdk) throw new Error('incorrect ESM export');
  `], { encoding: 'utf8' });
  assert.equal(imported.status, 0, imported.stderr);
  for (const file of ['sdk/js/src/.env', 'shared/unrelated.mjs', 'stale.mjs']) {
    await assert.rejects(fs.access(path.join(sdk, 'dist', file)), { code: 'ENOENT' });
  }
});

test('package build fails when canonical shared sources are absent', async (t) => {
  const { root, run } = await buildFixture(t);
  await fs.rm(path.join(root, 'shared'), { recursive: true });
  const result = run();
  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /ENOENT/);
});

for (const target of ['module', 'directory']) {
  test(`package build refuses a symbolic-link source ${target}`, async (t) => {
    const { root, sdk, run } = await buildFixture(t);
    if (target === 'module') {
      const entry = path.join(sdk, 'src/native/smartAccount.js');
      await fs.unlink(entry);
      await fs.symlink(path.join(root, 'LICENSE'), entry);
    } else {
      await fs.rename(path.join(root, 'shared'), path.join(root, 'external'));
      await fs.symlink(path.join(root, 'external'), path.join(root, 'shared'), 'dir');
    }
    const result = run();
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /symbolic link/);
  });
}
