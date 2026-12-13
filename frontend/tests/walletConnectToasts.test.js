import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

const composableSource = fs.readFileSync(
  path.resolve('src/composables/useWalletConnection.js'),
  'utf8',
);
function extractFunction(source, name) {
  const match = source.match(
    new RegExp(`async function ${name}\\([^)]*\\) \\{[\\s\\S]*?\\n\\}`),
  );
  assert.ok(match, `expected async function ${name} in source`);
  return match[0];
}

test('useWalletConnection is the single owner of connect success and error toasts', () => {
  const connect = extractFunction(composableSource, 'connect');
  assert.match(connect, /toast\.success/);
  assert.match(connect, /toast\.error/);

  const connectEvm = extractFunction(composableSource, 'connectEvm');
  assert.match(connectEvm, /toast\.success/);
  assert.match(connectEvm, /toast\.error/);
});
