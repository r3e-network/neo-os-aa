import test from 'node:test';
import assert from 'node:assert/strict';

import { getRuntimeConfig } from '../src/config/runtimeConfig.js';

test('runtime lists independent Morpheus workflows but not retired sponsorship', () => {
  const config = getRuntimeConfig({});

  assert.ok(config.morpheusWorkflowIds.includes('oracle.query'));
  assert.ok(config.morpheusWorkflowIds.includes('neodid.action_ticket'));
  assert.ok(!config.morpheusWorkflowIds.includes('paymaster.authorize'));
  assert.equal(config.morpheusEnvelopeVersion, '2026-04-tee-v1');
});
