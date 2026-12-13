import test from 'node:test';
import assert from 'node:assert/strict';

import {
  buildTransactionExplorerUrl,
  extractLatestTransactionId,
  normalizeTransactionId,
} from '../src/features/operations/explorer.js';

test('normalizeTransactionId trims and prefixes transaction ids', () => {
  assert.equal(normalizeTransactionId('ab'.repeat(32)), '0x' + 'ab'.repeat(32));
  assert.equal(normalizeTransactionId('0x' + 'cd'.repeat(32)), '0x' + 'cd'.repeat(32));
  assert.equal(normalizeTransactionId('bad'), '');
});

test('transaction references preserve display order and require exactly 32 bytes', () => {
  const digits = 'aB09'.repeat(16);
  for (const prefix of ['', '0x', '0X']) {
    assert.equal(normalizeTransactionId(`  ${prefix}${digits}  `), '0x' + digits);
  }
  for (const bad of ['', null, '0X', digits.slice(1), digits + '0', digits.slice(1) + 'z', '0x0x' + digits]) {
    assert.equal(normalizeTransactionId(bad), '');
    assert.equal(buildTransactionExplorerUrl('https://example.test/tx', bad), '');
  }
});

test('buildTransactionExplorerUrl joins the explorer base and normalized txid', () => {
  assert.equal(
    buildTransactionExplorerUrl('https://testnet.ndoras.com/transaction', 'ab'.repeat(32)),
    `https://testnet.ndoras.com/transaction/${'0x' + 'ab'.repeat(32)}`,
  );
});

test('extractLatestTransactionId returns the newest broadcast txid from activity', () => {
  const txid = extractLatestTransactionId([
    { type: 'relay_preflight', detail: 'Relay Ready', createdAt: '2026-03-09T00:00:00.000Z' },
    { type: 'broadcast_client', detail: '0x' + '11'.repeat(32), createdAt: '2026-03-09T00:01:00.000Z' },
    { type: 'broadcast_relay', detail: '0x' + '22'.repeat(32), createdAt: '2026-03-09T00:02:00.000Z' },
  ]);

  assert.equal(txid, '0x' + '22'.repeat(32));
});
