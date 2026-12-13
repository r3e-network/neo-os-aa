import { readFile, stat, writeFile } from 'node:fs/promises';

const modules = ['nativeSmartAccount.mjs', 'nativeDiscovery.mjs', 'nativeManifest.mjs', 'pqKeystore.mjs'];
const canonicalDir = new URL('../../shared/', import.meta.url);
const mirrorDir = new URL('../src/shared/', import.meta.url);
const standalone = await stat(canonicalDir).then(() => false, (error) => {
  if (error.code !== 'ENOENT') throw error;
  return true;
});

for (const name of modules) {
  const target = new URL(name, mirrorDir);
  if (standalone) {
    await readFile(target);
    continue;
  }
  const source = await readFile(new URL(name, canonicalDir));
  const current = await readFile(target).catch((error) => {
    if (error.code !== 'ENOENT') throw error;
  });
  if (!current?.equals(source)) await writeFile(target, source);
}
