import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';

test('frontend deployment vendors exactly the canonical native modules', () => {
  const canonical = new URL('../../shared/', import.meta.url);
  const vendored = new URL('../src/shared/', import.meta.url);
  const names = ['nativeDiscovery.mjs', 'nativeManifest.mjs', 'nativeSmartAccount.mjs', 'pqKeystore.mjs'];
  assert.deepEqual(fs.readdirSync(vendored).filter((name) => name.endsWith('.mjs')).sort(), names);
  for (const name of names) {
    assert.deepEqual(fs.readFileSync(new URL(name, vendored)), fs.readFileSync(new URL(name, canonical)), `${name} drifted from shared/`);
  }
});
