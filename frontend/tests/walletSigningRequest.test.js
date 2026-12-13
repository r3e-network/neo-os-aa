import test from 'node:test';
import assert from 'node:assert/strict';

import { EC } from '../src/config/errorCodes.js';

const SAMPLE = '33'.repeat(20);
const TARGET = '22'.repeat(20);
const FEE_PAYER = '11'.repeat(20);
const WALLET_ADDRESS = 'NZWalletAddressForTheShim';

function createMemoryStorage(initial = {}) {
  const values = new Map(Object.entries(initial));
  return {
    getItem: (key) => (values.has(key) ? values.get(key) : null),
    setItem: (key, value) => values.set(key, String(value)),
    removeItem: (key) => values.delete(key),
    has: (key) => values.has(key),
  };
}

function createWindowStub({ storage, providers = {} } = {}) {
  const listeners = new Map();
  return {
    localStorage: storage,
    location: { host: 'localhost', hostname: 'localhost', origin: 'http://localhost' },
    addEventListener(name, handler) {
      if (!listeners.has(name)) listeners.set(name, new Set());
      listeners.get(name).add(handler);
    },
    removeEventListener(name, handler) {
      listeners.get(name)?.delete(handler);
    },
    dispatchEvent(event) {
      for (const handler of listeners.get(event?.type) ?? []) handler(event);
      return true;
    },
    ...providers,
  };
}

let importCounter = 0;
async function loadWalletService(windowStub) {
  globalThis.window = windowStub;
  try {
    importCounter += 1;
    const moduleUrl = new URL(`../src/services/walletService.js?signing-request=${importCounter}`, import.meta.url);
    return await import(moduleUrl.href);
  } finally {
    delete globalThis.window;
  }
}

// The provider is looked up on `window` at call time, so the stub stays installed for the whole
// drive and is torn down when it ends.
async function driveWallet(provider, body) {
  const storage = createMemoryStorage();
  const windowStub = createWindowStub({ storage, providers: { NEP21Provider: provider } });
  const { walletService } = await loadWalletService(windowStub);
  globalThis.window = windowStub;
  try {
    await walletService.connect();
    return await body(walletService);
  } finally {
    delete globalThis.window;
  }
}

function nep21Shim({ address = WALLET_ADDRESS, hash = FEE_PAYER, onInvoke } = {}) {
  const seen = [];
  const provider = {
    dapiVersion: '1.0',
    name: 'WalletShim',
    // A wallet that can carry a verification script it did not create. An invoke-only wallet is
    // refused this request instead of being allowed to drop the proxy witness.
    carriesProxyWitness: true,
    getAccounts: async () => [{ address, hash }],
    invoke: async (invokeArgs, signers) => {
      seen.push({ invokeArgs, signers });
      if (onInvoke) await onInvoke({ invokeArgs, signers });
      return { txid: '0x' + 'ab'.repeat(32) };
    },
  };
  return { provider, seen };
}


test('the standard wallet adapter uses numeric witness scopes and merges duplicate signer entries', async () => {
  const { provider, seen } = nep21Shim();
  await driveWallet(provider, async (walletService) => {
    const request = {
      scriptHash: SAMPLE,
      operation: 'record',
      args: [],
      signers: [
        { account: FEE_PAYER, scopes: 'CustomContracts', allowedContracts: [SAMPLE] },
        { account: FEE_PAYER, scopes: 'CustomContracts', allowedContracts: [TARGET] },
      ],
    };
    await walletService.invoke(request);
    assert.equal(seen.length, 1);
    assert.equal(seen[0].signers.length, 1);
    const [signer] = seen[0].signers;
    assert.equal(signer.scopes, 16);
    assert.deepEqual(signer.allowedContracts, [SAMPLE, TARGET]);
    await assert.rejects(walletService.invoke({
      ...request,
      signers: [...request.signers, { account: FEE_PAYER, scopes: 'CalledByEntry' }],
    }), (error) => error.message === EC.walletSignerConflict);
    assert.equal(seen.length, 1, 'a contradictory signer list never reaches the wallet');
  });
});
