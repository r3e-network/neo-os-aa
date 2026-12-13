import { RUNTIME_CONFIG } from './runtimeConfig.js';

export function getOperationsRuntime(config = RUNTIME_CONFIG) {
  const collaborationEnabled = Boolean(config.supabaseUrl && config.supabaseAnonKey);

  return {
    collaborationEnabled,
    morpheusNetwork: config.morpheusNetwork,
    networkMagic: config.networkMagic,
    explorerBaseUrl: config.explorerBaseUrl,
    matrixContractHash: config.matrixContractHash,
    n3IndexApiBaseUrl: config.n3IndexApiBaseUrl,
    n3IndexNetwork: config.n3IndexNetwork,
    neoNnsContractHash: config.neoNnsContractHash,
    supabaseUrl: config.supabaseUrl,
    supabaseAnonKey: config.supabaseAnonKey,
  };
}

export const OPERATIONS_RUNTIME = getOperationsRuntime();
