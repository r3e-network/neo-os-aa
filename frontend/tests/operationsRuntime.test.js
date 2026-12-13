import test from 'node:test';
import assert from 'node:assert/strict';

import { getRuntimeConfig } from '../src/config/runtimeConfig.js';
import { getOperationsRuntime } from '../src/config/operationsRuntime.js';
import { createSupabaseBrowserClient, resetSupabaseClientForTests } from '../src/lib/supabaseClient.js';

test('getRuntimeConfig exposes independent Supabase settings', () => {
  const config = getRuntimeConfig({
    VITE_SA_RPC_URL: 'https://rpc.example.org',
    VITE_SUPABASE_URL: 'https://example.supabase.co',
    VITE_SUPABASE_ANON_KEY: 'public-anon-key',
  });

  assert.deepEqual(config, {
    morpheusNetwork: 'mainnet',
    rpcUrl: 'https://rpc.example.org',
    networkMagic: 860833102,
    supabaseUrl: 'https://example.supabase.co',
    supabaseAnonKey: 'public-anon-key',
    explorerBaseUrl: 'https://neotube.io/tx/',
    matrixContractHash: '',
    n3IndexApiBaseUrl: 'https://api.n3index.dev',
    n3IndexNetwork: 'mainnet',
    neoNnsContractHash: '50ac1c37690cc2cfc594472833cf57505d5f46de',
    web3AuthClientId: '',
    web3AuthProjectName: 'DID.Morpheus',
    web3AuthNetwork: 'sapphire_mainnet',
    web3AuthChainNamespace: 'eip155',
    web3AuthChainId: '0x1',
    web3AuthRpcTarget: 'https://rpc.ankr.com/eth',
    web3AuthRedirectUrl: '',
    web3AuthEmailLoginEnabled: true,
    web3AuthSmsLoginEnabled: true,
    neoDidProvider: 'web3auth',
    neoDidDomain: 'neodid.morpheus.neo',
    morpheusApiBaseUrl: 'https://oracle.meshmini.app/mainnet',
    morpheusEnvelopeVersion: '2026-04-tee-v1',
    morpheusWorkflowIds: [
      'oracle.query',
      'oracle.smart_fetch',
      'feed.sync',
      'automation.upkeep',
      'compute.execute',
      'neodid.bind',
      'neodid.action_ticket',
      'neodid.recovery_ticket',
    ],
    morpheusTopology: {
      ingressPlane: 'edge_gateway',
      orchestrationPlane: 'control_plane',
      schedulerPlane: 'control_plane',
      executionPlane: 'tee_runtime',
      riskPlane: 'independent_observer',
    },
    morpheusRiskPlane: 'independent_observer',
    morpheusRiskActions: ['observe', 'review', 'pause_scope'],
    morpheusAutomationTriggerKinds: ['interval', 'threshold'],
    morpheusOracleCvmId: 'ddff154546fe22d15b65667156dd4b7c611e6093',
    morpheusOracleCvmName: 'oracle-morpheus-neo-r3e',
    morpheusOracleAttestationExplorerUrl: '',
    morpheusDatafeedCvmId: 'ac5b6886a2832df36e479294206611652400178f',
    morpheusDatafeedCvmName: 'datafeed-morpheus-neo-r3e',
    morpheusDatafeedAttestationExplorerUrl: '',
    morpheusNeoDidServiceDid: 'did:morpheus:neo_n3:service:neodid',
    didVerificationEndpoint: '/api/did-verify',
    didNotificationEndpoint: '/api/did-notify',
    morpheusNeoDidEndpoint: '/api/morpheus-neodid',
    morpheusNeoDidResolveEndpoint: '/api/morpheus-neodid?action=resolve',
    morpheusOracleKeyEndpoint: '/api/morpheus-oracle-public-key',
    didNotificationEmailEnabled: true,
    didNotificationSmsEnabled: true,
  });
});

test('getRuntimeConfig switches implicit defaults to testnet when selected', () => {
  const config = getRuntimeConfig({
    VITE_SA_NETWORK: 'testnet',
    VITE_SUPABASE_URL: 'https://example.supabase.co',
    VITE_SUPABASE_ANON_KEY: 'public-anon-key',
  });

  assert.equal(config.rpcUrl, 'https://api.n3index.dev/testnet');
  assert.equal(config.n3IndexNetwork, 'testnet');
  assert.equal(config.neoDidDomain, '');
  assert.equal(config.morpheusNetwork, 'testnet');
  assert.equal(config.morpheusApiBaseUrl, 'https://oracle.meshmini.app/testnet');
  assert.equal(
    config.morpheusOracleAttestationExplorerUrl,
    ''
  );
  assert.equal(
    config.morpheusDatafeedAttestationExplorerUrl,
    ''
  );
});

test('getOperationsRuntime derives collaboration for the archive', () => {
  const runtime = getOperationsRuntime({
    morpheusNetwork: 'testnet',
    networkMagic: 894710606,
    supabaseUrl: 'https://example.supabase.co',
    supabaseAnonKey: 'anon',
    explorerBaseUrl: 'https://testnet.ndoras.com/transaction',
    matrixContractHash: '994c3cbe0d8641b9c911452c37191de8dd9f5f4e',
    n3IndexApiBaseUrl: 'https://api.n3index.dev',
    n3IndexNetwork: 'testnet',
    neoNnsContractHash: '50ac1c37690cc2cfc594472833cf57505d5f46de',
  });

  assert.deepEqual(runtime, {
    collaborationEnabled: true,
    morpheusNetwork: 'testnet',
    networkMagic: 894710606,
    explorerBaseUrl: 'https://testnet.ndoras.com/transaction',
    matrixContractHash: '994c3cbe0d8641b9c911452c37191de8dd9f5f4e',
    n3IndexApiBaseUrl: 'https://api.n3index.dev',
    n3IndexNetwork: 'testnet',
    neoNnsContractHash: '50ac1c37690cc2cfc594472833cf57505d5f46de',
    supabaseUrl: 'https://example.supabase.co',
    supabaseAnonKey: 'anon',
  });
});

test('createSupabaseBrowserClient returns null when Supabase env is missing', () => {
  resetSupabaseClientForTests();
  assert.equal(createSupabaseBrowserClient({ supabaseUrl: '', supabaseAnonKey: '' }), null);
});
