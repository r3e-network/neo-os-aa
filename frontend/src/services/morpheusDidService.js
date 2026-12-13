import { RUNTIME_CONFIG } from '@/config/runtimeConfig';
import { EC } from '../config/errorCodes.js';
import { fetchWithTimeout } from '@/utils/fetchWithTimeout.js';
import { encryptJsonWithMorpheusOracleKey } from '@/utils/morpheusEncryption';
import {
  formatDelegatedIdentityTicket,
  normalizeDelegatedIdentityProvider,
} from '@/services/delegatedIdentityService.js';
import { connectedDidProfile } from '@/utils/did';
import { sanitizeHex } from '@/utils/hex';

/**
 * The Morpheus NeoDID off-chain client.
 *
 * Every call here is an HTTPS request to the Morpheus NeoDID endpoint: the
 * zkLogin ticket is sealed for the oracle's key and returned as a delegated
 * identity proof. Nothing in this module names a contract, so the wallet's
 * on-chain surface and this off-chain surface cannot drift into each other.
 */

function trim(value) {
  return String(value || '').trim();
}

function getDidProfile() {
  return connectedDidProfile.value || null;
}

function buildNeoDidSubject(profile = getDidProfile()) {
  if (!profile?.provider || !profile?.idToken) return null;
  return {
    provider: profile.provider,
    provider_uid: profile.providerUid || '',
    id_token: profile.idToken,
    metadata: {
      email: profile.email || undefined,
      phone: profile.phone || undefined,
      linked_accounts: profile.linkedAccounts || [],
      aggregate_verifier: profile.aggregateVerifier || undefined,
    },
  };
}

async function fetchOraclePublicKey() {
  const response = await fetchWithTimeout(
    `${RUNTIME_CONFIG.morpheusOracleKeyEndpoint}?${new URLSearchParams({ morpheus_network: RUNTIME_CONFIG.morpheusNetwork }).toString()}`,
    {
      method: 'GET',
      headers: { accept: 'application/json' },
    }
  );
  const body = await response.json().catch(() => ({}));
  if (!response.ok || !body?.public_key) {
    const err = new Error(EC.oracleKeyLoadFailed);
    err.rpcDetail = body?.error || null;
    throw err;
  }
  return body;
}

async function callNeoDid(action, payload = {}) {
  const normalizedAction = trim(action).toLowerCase();
  const method = normalizedAction === 'resolve' ? 'GET' : 'POST';
  const requestPayload = {
    morpheus_network: RUNTIME_CONFIG.morpheusNetwork,
    ...payload,
  };
  const url = method === 'GET'
    ? `${RUNTIME_CONFIG.morpheusNeoDidEndpoint}?${new URLSearchParams(
        Object.entries({ action: normalizedAction, ...requestPayload }).filter(([, value]) => value != null && value !== '')
      ).toString()}`
    : RUNTIME_CONFIG.morpheusNeoDidEndpoint;
  const response = await fetchWithTimeout(url, method === 'GET'
    ? { method, headers: { accept: 'application/json' } }
    : {
        method,
        headers: { 'content-type': 'application/json' },
        body: JSON.stringify({ action: normalizedAction, ...requestPayload }),
      });
  const body = await response.json().catch(() => ({}));
  if (!response.ok || body?.error) {
    const err = new Error(EC.morpheusDidRequestFailed);
    err.rpcDetail = body?.error || body?.message || null;
    throw err;
  }
  return body;
}

async function buildEncryptedSubjectPatch(extra = {}) {
  const profile = getDidProfile();
  const subject = buildNeoDidSubject(profile);
  if (!subject?.provider || !subject?.id_token) {
    throw new Error(EC.web3AuthTokenRequired);
  }
  const oracleKey = await fetchOraclePublicKey();
  const confidentialPatch = {
    id_token: subject.id_token,
    provider_uid: subject.provider_uid || undefined,
    ...extra,
  };
  const encrypted_params = await encryptJsonWithMorpheusOracleKey(
    oracleKey.public_key,
    JSON.stringify(confidentialPatch),
  );
  return {
    provider: subject.provider,
    encrypted_params,
    provider_uid: subject.provider_uid || undefined,
  };
}

class MorpheusDidService {
  /**
   * A zkLogin ticket for one delegated-identity signature over a §4.3 operation
   * digest. The proof is bound to the exact envelope the caller passes in, so a
   * ticket collected for one operation can never be replayed onto another.
   */
  async previewZkLoginTicket({
    verifierContract,
    accountIdHash,
    targetContract,
    method,
    argsHashHex,
    nonce,
    deadline,
    provider = 'web3auth',
  } = {}) {
    const profile = getDidProfile();
    const subjectPatch = await buildEncryptedSubjectPatch({
      linked_accounts: profile?.linkedAccounts || [],
      email: profile?.email || undefined,
      phone: profile?.phone || undefined,
    });
    const response = await callNeoDid('zklogin-ticket', {
      ...subjectPatch,
      network: 'neo_n3',
      verifier_contract: `0x${sanitizeHex(verifierContract)}`,
      account_id_hash: `0x${sanitizeHex(accountIdHash)}`,
      target_contract: `0x${sanitizeHex(targetContract)}`,
      method: trim(method),
      args_hash: `0x${sanitizeHex(argsHashHex)}`,
      nonce: String(nonce ?? '0'),
      deadline: String(deadline ?? '0'),
      provider: normalizeDelegatedIdentityProvider(provider),
    });
    const ticket = formatDelegatedIdentityTicket(response);
    return {
      ...response,
      verifier_params_hex: ticket.delegatedIdentityParamsHex,
      proof_hex: ticket.proofHex,
      ticket,
    };
  }
}

export const morpheusDidService = new MorpheusDidService();
