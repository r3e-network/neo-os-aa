import { lstat, mkdir, readFile, rm, writeFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const packageRoot = fileURLToPath(new URL('..', import.meta.url));
const repositoryRoot = path.resolve(packageRoot, '../..');
const output = path.join(packageRoot, 'dist');

async function assertSource(source, directory) {
  const stat = await lstat(source);
  if (stat.isSymbolicLink()) throw new Error(`Package source must not be a symbolic link: ${source}`);
  if (directory ? !stat.isDirectory() : !stat.isFile()) throw new Error(`Invalid package source: ${source}`);
}

async function copyFiles(source, destination, names) {
  await assertSource(source, true);
  await mkdir(destination, { recursive: true });
  for (const name of names) {
    const file = path.join(source, name);
    await assertSource(file, false);
    await writeFile(path.join(destination, name), await readFile(file), { mode: 0o644 });
  }
}

await rm(output, { recursive: true, force: true });
const sdkSource = path.join(packageRoot, 'src');
const packagedSdk = path.join(output, 'sdk/js/src');
await copyFiles(sdkSource, packagedSdk, ['index.js', 'index.d.ts']);
await copyFiles(path.join(sdkSource, 'native'), path.join(packagedSdk, 'native'), ['smartAccount.js', 'smartAccount.d.ts']);
await copyFiles(path.join(repositoryRoot, 'shared'), path.join(output, 'shared'), [
  'nativeSmartAccount.mjs', 'nativeDiscovery.mjs', 'nativeManifest.mjs', 'pqKeystore.mjs',
]);
await copyFiles(repositoryRoot, output, ['LICENSE']);

// Node cannot infer every named export of this CommonJS object.
const require = createRequire(import.meta.url);
const target = './sdk/js/src/index.js';
const publicApi = require(path.resolve(output, target));
const namedExports = Object.keys(publicApi).sort().map((name, index) => (
  `const api${index} = sdk[${JSON.stringify(name)}];\nexport { api${index} as ${JSON.stringify(name)} };`
));
await writeFile(path.join(output, 'index.mjs'), [
  `import sdk from '${target}';`, 'export default sdk;', ...namedExports, '',
].join('\n'), { mode: 0o644 });
await writeFile(path.join(output, 'native.mjs'), "export * from './index.mjs';\nexport { default } from './index.mjs';\n", { mode: 0o644 });
