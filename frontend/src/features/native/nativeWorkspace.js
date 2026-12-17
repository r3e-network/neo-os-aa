import { ABI_VERSION, expectedSignatures } from '../../shared/nativeManifest.mjs';
import { RPC_MAX_RESPONSE_BYTES, keyBatchCapacity } from '../../shared/nativeDiscovery.mjs';
import {
  BASE_CPU_UNITS,
  CORE_HASH,
  PROFILE_DIGEST,
  SCHEMES,
  SESSION_SCOPE_CALLED_BY_GUARD,
  SESSION_SCOPE_DIRECT_CONTRACT,
  SESSION_SCOPE_BOUND_CALL,
  THRESHOLD_ROSTER_MAX,
  checkPqQuorumCompleteness,
  createSchemeRegistry,
  estimateRegisterKeyFee,
  fromDisplayHash160,
  measureSingleKeyWitnesses,
  proxyScript,
  schemeProfile,
  timelockStatus,
} from '../../shared/nativeSmartAccount.mjs';
import { getAddressFromScriptHash, getScriptHashFromAddress, hash160, reverseHex, sha256Hex } from '../../utils/neo.js';

const CORE = CORE_HASH.slice(2);
const NEO = 'ef4073a0f2b305a38ec4050e4d3d28bc40ea63f5';
const GAS = 'd2a4cff31913016155e38e474a2c06d08be276cf';
const ZERO_HASH = '0'.repeat(40);
const U32 = (1n << 32n) - 1n;
const U64 = (1n << 64n) - 1n;
const VM_UINT = (1n << 255n) - 1n;
const MAX_ROSTER = THRESHOLD_ROSTER_MAX;
const BASE_CPU = BigInt(BASE_CPU_UNITS);
const EXPECTED_ABI = expectedSignatures();
const encoder = new TextEncoder();

function fail(message) { throw new Error(message); }

export class InspectorInputError extends Error {
  constructor(inputKey, message, options) {
    super(message, options);
    this.inputKey = inputKey;
  }
}

function bytesHex(bytes) {
  return Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('');
}

function fixedHex(raw, size, label, inputKey) {
  if (typeof raw !== 'string' || !new RegExp(`^(?:0x)?[0-9a-f]{${size * 2}}$`, 'i').test(raw)) {
    const message = `Invalid ${label}: enter ${size} bytes in hex.`;
    if (inputKey) throw new InspectorInputError(inputKey, message);
    fail(message);
  }
  return raw.replace(/^0x/i, '').toLowerCase();
}

function unsigned(raw, max, label) {
  if (typeof raw !== 'string' || raw.length > 77 || !/^(0|[1-9][0-9]*)$/.test(raw) || BigInt(raw) > max) {
    fail(`Invalid ${label}: expected an unsigned integer in range.`);
  }
  return BigInt(raw);
}

export function isLoopbackHost(hostname) {
  if (typeof hostname !== 'string' || hostname.length === 0) return false;
  const host = hostname.toLowerCase();
  return host === 'localhost'
    || host === '::1'
    || host === '[::1]'
    || /\.localhost$/.test(host)
    || /^127(?:\.(?:25[0-5]|2[0-4]\d|1?\d?\d)){3}$/.test(host);
}

function endpointURL(value) {
  let url;
  try { url = new URL(value); } catch { fail('Enter an absolute RPC URL.'); }
  const loopback = isLoopbackHost(url.hostname);
  if (url.protocol !== 'https:' && !(url.protocol === 'http:' && loopback)) {
    fail('RPC must use HTTPS, or HTTP on loopback.');
  }
  const appHost = globalThis.location?.hostname;
  if (loopback && appHost !== undefined && !isLoopbackHost(appHost)) {
    fail('Loopback RPC is only available when this app is served on loopback.');
  }
  if (url.username || url.password || url.search || url.hash) {
    fail('RPC credentials, query strings and fragments are not accepted.');
  }
  return url.href;
}

const SESSION_BATCH_MAX = 10;

function createRpc(endpoint) {
  let next = 0;
  return async (method, params) => {
    const id = ++next;
    let response;
    try {
      response = await fetch(endpoint, {
        method: 'POST',
        headers: { 'content-type': 'application/json' },
        credentials: 'omit',
        redirect: 'error',
        signal: AbortSignal.timeout(12_000),
        body: JSON.stringify({ jsonrpc: '2.0', id, method, params }),
      });
    } catch (error) {
      if (error?.name === 'TimeoutError') fail(`RPC ${method} timed out.`);
      await new Promise((resolve) => setTimeout(resolve, 0));
      fail(`RPC ${method} could not be reached. Check the URL, this site’s Content Security Policy and the node’s CORS policy.`);
    }
    if (!response.ok) fail(`RPC ${method} failed (HTTP ${response.status}).`);
    const message = `RPC ${method} is unavailable or returned an invalid response.`;
    const contentLenHeader = response.headers?.get?.('content-length');
    if (contentLenHeader !== null && contentLenHeader !== undefined && contentLenHeader !== '') {
      const declared = Number(contentLenHeader);
      if (Number.isFinite(declared) && declared > RPC_MAX_RESPONSE_BYTES) fail(message);
    }
    let payload;
    if (typeof response.text === 'function') {
      const raw = await response.text();
      if (typeof raw !== 'string' || raw.length > RPC_MAX_RESPONSE_BYTES) fail(message);
      try { payload = JSON.parse(raw); } catch { fail(message); }
    } else {
      payload = await response.json().catch(() => fail(message));
    }
    if (payload?.jsonrpc !== '2.0' || payload.id !== id) fail(message);
    if (method === 'getstorage' && payload.error?.code === -104) return null;
    if (payload.error || !Object.hasOwn(payload, 'result')) fail(message);
    return payload.result;
  };
}

function abiEntrySig(entry, isMethod) {
  if (typeof entry?.name !== 'string' || !Array.isArray(entry.parameters)) return null;
  const params = [];
  for (const p of entry.parameters) {
    if (typeof p?.name !== 'string' || typeof p?.type !== 'string') return null;
    params.push(`${p.name}:${p.type}`);
  }
  if (isMethod) {
    if (typeof entry.safe !== 'boolean' || typeof entry.returntype !== 'string') return null;
    return JSON.stringify([entry.name, entry.returntype, entry.safe, ...params]);
  }
  return JSON.stringify([entry.name, ...params]);
}

function matchesAbi(declared, required, isMethod) {
  if (!Array.isArray(declared) || declared.length !== required.length) return false;
  const remaining = new Set(required.map((entry) => JSON.stringify(entry)));
  for (const entry of declared) {
    const key = abiEntrySig(entry, isMethod);
    if (!key || !remaining.delete(key)) return false;
  }
  return remaining.size === 0;
}

function requireManifest(contract) {
  if (!Number.isSafeInteger(contract?.id) || contract.id >= 0 || fixedHex(contract.hash, 20, 'native service hash') !== CORE || contract.manifest?.name !== 'SmartAccount') {
    fail('The expected native SmartAccount service was not found.');
  }
  const { manifest } = contract;
  const identity = manifest.extra?.smartAccount;
  if (
    identity?.abiVersion !== ABI_VERSION
    || identity.profileParameterDigest !== PROFILE_DIGEST
    || !matchesAbi(manifest.abi?.methods, EXPECTED_ABI.methods, true)
    || !matchesAbi(manifest.abi?.events, EXPECTED_ABI.events, false)
  ) {
    fail('The node manifest does not match the supported SmartAccount ABI and profile.');
  }
}

function tuple(item, length, label) {
  if (item?.type !== 'Array' || !Array.isArray(item.value) || item.value.length !== length) {
    fail(`Invalid ${label} shape.`);
  }
  return item.value;
}

function vmUint(item, max, label) {
  return unsigned(item?.type === 'Integer' ? item.value : null, max, label);
}

function vmBool(item, label) {
  if (item?.type !== 'Boolean' || typeof item.value !== 'boolean') fail(`Invalid ${label} boolean.`);
  return item.value;
}

function vmBytes(item, size, label, displayOrder = false) {
  const text = item?.value;
  if (item?.type !== 'ByteString' || typeof text !== 'string') fail(`Invalid ${label} bytes.`);
  if (size !== undefined && text.length !== Math.ceil(size / 3) * 4) fail(`Invalid ${label} bytes.`);
  let bytes;
  try { bytes = atob(text); } catch { fail(`Invalid ${label} bytes.`); }
  if (btoa(bytes) !== text) fail(`Invalid ${label} bytes.`);
  if (size !== undefined && bytes.length !== size) fail(`Invalid ${label} bytes.`);
  const hex = bytesHex(Array.from(bytes, (c) => c.charCodeAt(0)));
  return displayOrder ? reverseHex(hex) : hex;
}

function isNull(item) { return item?.type === 'Any' && item.value == null; }

function assertSortedUniqueHex(list, label) {
  for (let i = 1; i < list.length; i++) {
    if (list[i - 1] >= list[i]) fail(`Invalid ${label}: member keyHashes must be strictly ascending.`);
  }
}

function byte(n) { return n.toString(16).padStart(2, '0'); }
function pushBytes(hex) { return `0c${byte(hex.length / 2)}${hex}`; }
function pushInt(n) {
  if (n === 0) return '10';
  if (n >= 1 && n <= 16) return byte(0x10 + n);
  if (n <= 127) return `00${byte(n)}`;
  return `01${byte(n)}00`;
}
function readCall(contract, method, ...args) {
  const params = args.length ? `${args.reverse().join('')}${pushInt(args.length)}c0` : 'c2';
  return `${params}15${pushBytes(bytesHex(encoder.encode(method)))}${pushBytes(reverseHex(contract))}41627d5b52`;
}
const PROTOCOL_CALL = readCall(CORE, 'getProtocolInfo');
const LEDGER_INDEX_CALL = readCall('da65b600f7124ce6c79950c1772a36403104f2be', 'currentIndex');

async function invokeRead(send, script, expected) {
  const encoded = btoa(script.match(/../g).map((n) => String.fromCharCode(parseInt(n, 16))).join(''));
  const response = await send('invokescript', [encoded]);
  if (response?.state !== 'HALT') fail('The node VM did not halt successfully on the native read.');
  if (!Array.isArray(response.stack) || response.stack.length !== expected) fail('Invalid native RPC result stack.');
  return response.stack;
}

const STATUS_NAMES = { 0: 'Reserved', 1: 'Active', 2: 'Retiring' };

const SCHEME_INFO_TEXT_DECODER = new TextDecoder('utf-8', { fatal: true });

function vmRawBytes(item, label) {
  const text = item?.value;
  if (item?.type !== 'ByteString' || typeof text !== 'string') fail(`Invalid ${label} bytes.`);
  let raw;
  try { raw = atob(text); } catch { fail(`Invalid ${label} bytes.`); }
  if (btoa(raw) !== text) fail(`Invalid ${label} bytes.`);
  return Uint8Array.from(raw, (c) => c.charCodeAt(0));
}

async function resolveSchemesFromProtocol(send, item, currentSchemes = SCHEMES, schemeDescriptors = null) {
  if (item?.type !== 'Array' || !Array.isArray(item.value) || item.value.length !== 9) {
    fail('Invalid protocol info shape.');
  }
  const rawSchemes = item.value[6];
  if (rawSchemes?.type !== 'Array' || !Array.isArray(rawSchemes.value) || rawSchemes.value.length < Object.keys(SCHEMES).length || rawSchemes.value.length > 255) {
    fail('Invalid schemeStatuses shape.');
  }
  const missingIds = [];
  for (const entry of rawSchemes.value) {
    const [sid] = tuple(entry, 2, 'scheme status row');
    const id = Number(vmUint(sid, 255n, 'schemeId'));
    if (id >= 1 && !currentSchemes[id]) missingIds.push(id);
  }
  if (missingIds.length === 0) return currentSchemes;

  const script = missingIds.map((id) => readCall(CORE, 'getSchemeInfo', pushInt(id))).join('');
  const stack = await invokeRead(send, script, missingIds.length);
  const extensions = Object.values(currentSchemes).filter((entry) => !SCHEMES[entry.id]);
  for (let i = 0; i < missingIds.length; i++) {
    const row = stack[i];
    if (isNull(row)) continue;
    const [rawId, rawName, rawPkBytes, rawSigBytes, rawCpu, rawStatus] = tuple(row, 6, 'scheme info');
    const sid = Number(vmUint(rawId, 255n, 'schemeId'));
    if (sid !== missingIds[i]) fail('RPC getSchemeInfo returned mismatched schemeId.');
    const name = SCHEME_INFO_TEXT_DECODER.decode(vmRawBytes(rawName, 'scheme name'));
    if (!name) fail(`RPC getSchemeInfo returned empty name for scheme ${sid}.`);
    const keyBytes = isNull(rawPkBytes) ? null : Number(vmUint(rawPkBytes, 0x100000n, 'scheme keyBytes'));
    const signatureBytes = isNull(rawSigBytes) ? null : Number(vmUint(rawSigBytes, 0x100000n, 'scheme signatureBytes'));
    const verificationCpuUnits = isNull(rawCpu) ? null : vmUint(rawCpu, VM_UINT, 'scheme verifyCpuUnits');
    const statusNum = Number(vmUint(rawStatus, 2n, 'scheme status'));
    const trustedDescriptor = schemeDescriptors?.[sid] ?? null;
    extensions.push({
      id: sid,
      name,
      family: sid <= 2 ? 'ECDSA' : (trustedDescriptor?.family ?? 'Unknown'),
      isPostQuantum: trustedDescriptor?.isPostQuantum === true,
      keyBytes,
      signatureBytes,
      verificationCpuUnits,
      launchStatus: statusNum === 1 ? 'Active' : 'Reserved',
    });
  }
  return createSchemeRegistry(extensions);
}

function checkProtocol(item, magic, genesis, activation, schemes = SCHEMES) {
  // 9-element tuple:
  // [1, networkMagic, genesisHash, core20, profileDigest, activationHeight, schemeStatuses, storagePrice, baseCpuUnits]
  const [spec, network, rpcGenesis, contract, digest, rawActivation, rawSchemes, rawStoragePrice, rawBaseCpu] =
    tuple(item, 9, 'protocol info');
  const label = 'protocol info';
  if (rawActivation?.type === 'Integer' && rawActivation.value === '-1') fail('SmartAccount is disabled on this network.');
  if (
    vmUint(spec, U32, label) !== 1n
    || vmUint(network, U32, label) !== BigInt(magic)
    || vmBytes(rpcGenesis, 32, label, true) !== genesis
    || vmBytes(contract, 20, label, true) !== CORE
    || vmBytes(digest, 32, label) !== PROFILE_DIGEST
    || vmUint(rawActivation, U32, label) !== BigInt(activation)
    || vmUint(rawBaseCpu, VM_UINT, label) !== BASE_CPU
  ) {
    fail('The node protocol info does not match the configured network, ABI, profile and activation.');
  }
  if (rawSchemes?.type !== 'Array' || !Array.isArray(rawSchemes.value) || rawSchemes.value.length < Object.keys(SCHEMES).length || rawSchemes.value.length > 255) {
    fail('Invalid schemeStatuses shape.');
  }
  const rawPrice = vmUint(rawStoragePrice, U64, 'storagePrice');
  if (rawPrice < 1n) fail('Invalid storagePrice in getProtocolInfo.');
  const statusMap = Object.create(null);
  let prevId = 0;
  const schemeStatuses = rawSchemes.value.map((entry, idx) => {
    const [sid, st] = tuple(entry, 2, 'scheme status row');
    const id = Number(vmUint(sid, 255n, 'schemeId'));
    if (id <= prevId || (idx < Object.keys(SCHEMES).length && id !== idx + 1)) {
      fail('Unexpected scheme ordering in getProtocolInfo.');
    }
    prevId = id;
    const status = Number(vmUint(st, 2n, 'scheme status'));
    if (id === 5 && status !== 0) fail('Reserved placeholder scheme #05 must remain inactive.');
    statusMap[id] = status;
    const profile = schemeProfile(id, schemes);
    // REQ-SA-SCHEME-002 distinguishes new registrations from existing credentials.
    const quote = status === 1 && profile.keyBytes !== null;
    return {
      id,
      registrationBytes: quote ? measureSingleKeyWitnesses(id, { schemes }).registrationBytes : null,
      registerKeyFeeGas: quote ? formatGas(estimateRegisterKeyFee(id, rawPrice, { schemes })) : null,
      name: profile.name,
      family: profile.family,
      status,
      statusLabel: STATUS_NAMES[status] ?? 'Reserved',
      keyBytes: profile.keyBytes,
      signatureBytes: profile.signatureBytes,
    };
  });
  return { schemeStatuses, statusMap, storagePrice: String(rawPrice), baseCpuUnits: String(BASE_CPU) };
}

function parseAccountTuple(item, height, schemes = SCHEMES) {
  // 9-element tuple:
  // [exists, custodySchemeId, custodyKeyHash, mode, epoch, rosterGen, thresholdM, members, pendingChange, sessionEpoch]
  const [rawExists, rawSchemeId, rawKeyHash, rawMode, rawEpoch, rawGen, rawM, rawMembers, rawPending, rawSessionEpoch] =
    tuple(item, 10, 'account');
  const exists = vmBool(rawExists, 'account exists');
  const custodySchemeId = Number(vmUint(rawSchemeId, 255n, 'custody scheme'));
  const custodyKeyHash = exists
    ? vmBytes(rawKeyHash, 32, 'custody key hash')
    : (vmBytes(rawKeyHash, 0, 'empty key hash'), '');
  const mode = Number(vmUint(rawMode, 1n, 'account mode'));
  const epoch = vmUint(rawEpoch, U64, 'authority epoch');
  const rosterGen = vmUint(rawGen, U64, 'roster generation');
  const thresholdM = Number(vmUint(rawM, BigInt(MAX_ROSTER), 'threshold M'));
  if (rawMembers?.type !== 'Array' || !Array.isArray(rawMembers.value) || rawMembers.value.length > MAX_ROSTER) {
    fail('Invalid threshold member list.');
  }
  const members = rawMembers.value.map((m) => vmBytes(m, 32, 'member key hash'));
  const sessionEpoch = vmUint(rawSessionEpoch, U64, 'session epoch');

  if (!exists) {
    if (custodySchemeId !== 0 || mode !== 0 || epoch !== 0n || rosterGen !== 0n || thresholdM !== 0 || members.length || !isNull(rawPending) || sessionEpoch !== 0n) {
      fail('Inconsistent unregistered account data.');
    }
    return {
      exists: false,
      status: 'Not registered',
      mode: 0,
      modeLabel: 'Unregistered',
      epoch: '0',
      rosterGen: '0',
      sessionEpoch: '0',
      thresholdM: 0,
      custody: null,
      members: [],
      pendingChange: null,
    };
  }

  if (custodySchemeId === 0 || epoch === 0n || !schemes[custodySchemeId] || schemes[custodySchemeId].keyBytes === null) {
    fail('Invalid registered custody metadata.');
  }
  if (mode === 0 && (thresholdM !== 0 || members.length !== 0)) {
    fail('Single-key account cannot carry threshold roster state.');
  }
  if (mode === 1 && (thresholdM < 1 || members.length < thresholdM)) {
    fail('Invalid M-of-N threshold account dimensions.');
  }
  assertSortedUniqueHex(members, 'threshold roster');

  let pendingChange = null;
  if (!isNull(rawPending)) {
    const [rawRid, rawReady, rawEnd, rawPEpoch, rawPGen, rawPM, rawPMembers] =
      tuple(rawPending, 7, 'pending threshold change');
    const readyHeight = Number(vmUint(rawReady, U32, 'readyHeight'));
    const endHeight = Number(vmUint(rawEnd, U32, 'endHeight'));
    if (endHeight < readyHeight) fail('Invalid pending threshold window.');
    const pendingM = Number(vmUint(rawPM, BigInt(MAX_ROSTER), 'pending threshold M'));
    if (rawPMembers?.type !== 'Array' || !Array.isArray(rawPMembers.value) || rawPMembers.value.length > MAX_ROSTER) {
      fail('Invalid pending member list.');
    }
    const pendingMembers = rawPMembers.value.map((m) => vmBytes(m, 32, 'pending member key hash'));
    if (pendingM === 0 && (mode !== 1 || pendingMembers.length !== 1 || pendingMembers[0] !== custodyKeyHash)) {
      fail('Pending threshold exit requires Mode 1 and exactly the current custody key hash.');
    }
    if (pendingM > 0 && pendingMembers.length < pendingM) fail('Invalid pending M-of-N threshold dimensions.');
    assertSortedUniqueHex(pendingMembers, 'pending threshold roster');
    const pendingPEpoch = vmUint(rawPEpoch, U64, 'pending epoch');
    const pendingPGen = vmUint(rawPGen, U64, 'pending rosterGen');
    const stale = pendingPEpoch !== epoch || pendingPGen !== rosterGen;
    pendingChange = {
      rid: vmBytes(rawRid, 32, 'pending request id'),
      readyHeight,
      endHeight,
      epoch: String(pendingPEpoch),
      rosterGen: String(pendingPGen),
      thresholdM: pendingM,
      members: pendingMembers,
      actionLabel: pendingM === 0 ? 'Disable M-of-N (return to Single-Key)' : `Apply ${pendingM}-of-${pendingMembers.length} Threshold`,
      ...timelockStatus(height, { readyHeight, endHeight, stale }),
    };
  }

  const custodyProfile = schemeProfile(custodySchemeId, schemes);
  return {
    exists: true,
    status: mode === 1 ? `Threshold ${thresholdM}-of-${members.length}` : 'Single-Key Custody',
    mode,
    modeLabel: mode === 1 ? `M-of-N (${thresholdM} of ${members.length})` : 'Single-Key',
    epoch: String(epoch),
    rosterGen: String(rosterGen),
    sessionEpoch: String(sessionEpoch),
    thresholdM,
    custody: {
      schemeId: custodySchemeId,
      schemeName: custodyProfile.name,
      family: custodyProfile.family,
      keyHash: custodyKeyHash,
    },
    members,
    pendingChange,
  };
}

function parseRecoveryTuple(item, height, accountEpoch, schemes = SCHEMES) {
  if (isNull(item)) return null;
  const [rawM, rawGuardGen, rawGuardians, rawPending] = tuple(item, 4, 'recovery state');
  const guardianThresholdM = Number(vmUint(rawM, BigInt(MAX_ROSTER), 'guardian threshold M'));
  const guardianGen = vmUint(rawGuardGen, U64, 'guardian generation');
  if (rawGuardians?.type !== 'Array' || !Array.isArray(rawGuardians.value) || rawGuardians.value.length > MAX_ROSTER) {
    fail('Invalid guardian list.');
  }
  const guardians = rawGuardians.value.map((g) => vmBytes(g, 32, 'guardian key hash'));
  if (guardianThresholdM === 0 && guardians.length !== 0) fail('Cleared guardian state cannot carry guardians.');
  if (guardianThresholdM > 0 && guardians.length < guardianThresholdM) fail('Invalid guardian M-of-N dimensions.');
  assertSortedUniqueHex(guardians, 'guardian roster');

  let pendingRecovery = null;
  if (!isNull(rawPending)) {
    const [rawRid, rawTargetScheme, rawTargetKh, rawReady, rawEnd, rawEpoch, rawRecGen] =
      tuple(rawPending, 7, 'pending recovery');
    const targetSchemeId = Number(vmUint(rawTargetScheme, 255n, 'recovery target scheme'));
    const targetProfile = schemes[targetSchemeId];
    if (!targetProfile || targetProfile.keyBytes === null) fail('Invalid recovery target scheme.');
    const readyHeight = Number(vmUint(rawReady, U32, 'recovery readyHeight'));
    const endHeight = Number(vmUint(rawEnd, U32, 'recovery endHeight'));
    if (endHeight < readyHeight) fail('Invalid pending recovery window.');
    const recEpoch = vmUint(rawEpoch, U64, 'recovery epoch');
    const recGen = vmUint(rawRecGen, U64, 'recovery guardianGen');
    const stale = guardianThresholdM === 0 || recEpoch !== accountEpoch || recGen !== guardianGen;
    pendingRecovery = {
      rid: vmBytes(rawRid, 32, 'recovery request id'),
      targetSchemeId,
      targetSchemeName: targetProfile.name,
      targetKeyHash: vmBytes(rawTargetKh, 32, 'recovery target keyHash'),
      readyHeight,
      endHeight,
      epoch: String(recEpoch),
      guardianGen: String(recGen),
      ...timelockStatus(height, { readyHeight, endHeight, stale }),
    };
  }

  return {
    guardianThresholdM,
    guardianGen: String(guardianGen),
    guardians,
    pendingRecovery,
  };
}

function verifyKeyRow(row, expectedKeyHash, label, schemes = SCHEMES) {
  if (isNull(row)) {
    fail(`RPC getKey missing registered ${label} key (${expectedKeyHash}).`);
  }
  const [rawScheme, rawPk] = tuple(row, 2, 'registered key');
  const schemeId = Number(vmUint(rawScheme, 255n, `${label} key scheme`));
  const profile = schemeProfile(schemeId, schemes);
  if (profile.keyBytes === null) fail(`Reserved scheme #${schemeId} cannot hold a registered key.`);
  const pkHex = vmBytes(rawPk, profile.keyBytes, `${label} public key`);
  if (sha256Hex(`${byte(schemeId)}${pkHex}`) !== expectedKeyHash) {
    fail(`RPC getKey publicKey does not match ${label} keyHash.`);
  }
  return schemeId;
}

export function formatGas(value) {
  const fraction = String(value % 100000000n).padStart(8, '0').replace(/0+$/, '');
  return `${value / 100000000n}${fraction ? '.' + fraction : ''}`;
}

function parseAccountId(text) {
  const id = fixedHex(text, 20, 'account ID', 'invalidAccountId');
  if (id === ZERO_HASH) throw new InspectorInputError('zeroAccountId', 'The account ID must be nonzero.');
  return id;
}

// One display-order to wire-order conversion for previews, RPC reads and sessions.
function deriveProxy(accountId) {
  const wire = fromDisplayHash160(`0x${accountId}`);
  const verificationScript = bytesHex(proxyScript(wire));
  return { wireAccountId: bytesHex(wire), verificationScript, proxy: reverseHex(hash160(verificationScript)) };
}

// A partial ID and a receiving address are both normal while editing the lookup field.
export function previewAccountIdentity(value) {
  if (typeof value !== 'string') return null;
  let accountId;
  try {
    accountId = parseAccountId(value.trim());
  } catch (error) {
    if (error instanceof InspectorInputError) return null;
    throw error;
  }
  const { verificationScript, proxy } = deriveProxy(accountId);
  return { address: getAddressFromScriptHash(proxy), verificationScript };
}

function parseAccountInput(value) {
  const text = value.trim();
  if (text.length === 34) {
    let proxy;
    try {
      proxy = getScriptHashFromAddress(text);
    } catch (cause) {
      throw new InspectorInputError('invalidAddress', 'Invalid N3 receiving address. Check the address or enter the account ID.', { cause });
    }
    if (getAddressFromScriptHash(proxy) !== text) throw new InspectorInputError('invalidAddress', 'Invalid N3 receiving address version.');
    return { proxy };
  }
  return { accountId: parseAccountId(text) };
}

async function resolveAddressIndex(send, proxy) {
  const key = btoa(String.fromCharCode(0x11, ...fromDisplayHash160(`0x${proxy}`)));
  let result;
  try {
    result = await send('getstorage', [`0x${CORE}`, key]);
  } catch (cause) {
    throw new InspectorInputError('lookupUnavailable', 'Address lookup unavailable. Enter the backed-up account ID instead.', { cause });
  }
  if (result === null || result === '') throw new InspectorInputError('missingIndex', 'No address index found. Check the network or enter the account ID.');
  return vmBytes({ type: 'ByteString', value: result }, 20, 'address index', true);
}

function checkSessionCount(count, limit) {
  if (count > limit) {
    throw new InspectorInputError('sessionBatchTooLarge', `Submit at most ${limit} distinct session key hashes at a time.`);
  }
}

async function readAccountKeys(send, account, recovery, schemes) {
  const roles = new Map();
  for (const hash of recovery?.guardians ?? []) roles.set(hash, 'guardian');
  roles.set(account.custody.keyHash, 'custody');
  for (const hash of account.members) roles.set(hash, 'member');
  const hashes = [...roles.keys()];
  const result = new Map();
  const batchSize = keyBatchCapacity(schemes);
  for (let i = 0; i < hashes.length; i += batchSize) {
    const batch = hashes.slice(i, i + batchSize);
    const script = batch.map((kh) => readCall(CORE, 'getKey', pushBytes(kh))).join('');
    const rows = await invokeRead(send, script, batch.length);
    batch.forEach((kh, j) => result.set(kh, verifyKeyRow(rows[j], kh, roles.get(kh), schemes)));
  }
  if (result.get(account.custody.keyHash) !== account.custody.schemeId) {
    fail('RPC getAccount custodySchemeId disagrees with verified getKey SHA-256 record.');
  }
  return result;
}

export function createNativeAccountInspector(input, sendOverride) {
  const endpoint = endpointURL(input.endpoint.trim());
  const magic = Number(unsigned(input.magic.trim(), U32, 'expected network magic'));
  const genesis = fixedHex(input.genesis.trim(), 32, 'expected genesis hash');
  const activation = Number(unsigned(input.activation.trim(), U32, 'expected SmartAccount activation height'));
  const send = sendOverride ?? createRpc(endpoint);

  async function discover() {
    const [version, blockZero, count, contract] = await Promise.all([
      send('getversion', []),
      send('getblockhash', [0]),
      send('getblockcount', []),
      send('getcontractstate', [`0x${CORE}`]),
    ]);
    if (version?.protocol?.network !== magic) fail('RPC network magic does not match the expected network.');
    if (fixedHex(blockZero, 32, 'RPC genesis hash') !== genesis) fail('RPC genesis hash does not match the expected network.');
    if (!Number.isSafeInteger(count) || count < 1 || count > Number(U32) + 1) fail('Invalid RPC block count.');
    const height = count - 1;
    if (height < activation) {
      fail(`SmartAccount is not active: node height ${height} is below HF_Iara (${activation}).`);
    }
    requireManifest(contract);
    const [info] = await invokeRead(send, PROTOCOL_CALL, 1);
    const schemes = await resolveSchemesFromProtocol(send, info, SCHEMES, input?.schemeDescriptors ?? null);
    const { statusMap, ...protocolDetails } = checkProtocol(info, magic, genesis, activation, schemes);
    const sessionBatchLimit = Math.min(SESSION_BATCH_MAX, keyBatchCapacity(schemes, { session: true }));
    // This discovery hint may differ from the Policy clock. Never use it for eligibility.
    const ms = version.protocol.msperblock;
    const reportedBlockMs = Number.isInteger(ms) && ms > 0 && ms <= Number(U32) ? ms : null;
    return { network: { magic, activation, height, reportedBlockMs, sessionBatchLimit, ...protocolDetails }, schemes, statusMap };
  }

  async function verify() {
    return (await discover()).network;
  }

  // Bind time decisions to the record read. Discovery can be a block behind.
  async function readSnapshot(script, expected, network) {
    const stack = await invokeRead(send, script + LEDGER_INDEX_CALL, expected + 1);
    const ledgerHeight = Number(vmUint(stack[expected], U32, 'ledger height'));
    if (ledgerHeight < network.height) fail('Ledger height moved backwards. Look up the account again.');
    return { stack, ledgerHeight };
  }

  async function lookup(inputId) {
    const requested = parseAccountInput(inputId);
    const { network, schemes, statusMap } = await discover();
    const accountId = requested.accountId ?? await resolveAddressIndex(send, requested.proxy);
    if (accountId === ZERO_HASH) fail('Invalid address index. The account ID must be nonzero.');
    const { wireAccountId, verificationScript, proxy } = deriveProxy(accountId);
    if (requested.proxy && requested.proxy !== proxy) fail('Address index does not match the receiving address.');
    const arg = pushBytes(wireAccountId);
    const proxyArg = pushBytes(reverseHex(proxy));
    const script = readCall(CORE, 'getAccount', arg)
      + readCall(CORE, 'getAccountAddress', arg)
      + readCall(NEO, 'balanceOf', proxyArg)
      + readCall(GAS, 'balanceOf', proxyArg)
      + readCall(CORE, 'getRecovery', arg);
    const { stack: [record, address, neo, gas, recoveryRow], ledgerHeight } = await readSnapshot(script, 5, network);
    if (vmBytes(address, 20, 'receiving address', true) !== proxy) {
      fail('The reported receiving address does not match the proxy script.');
    }

    const account = parseAccountTuple(record, ledgerHeight, schemes);
    if (requested.proxy && !account.exists) fail('This receiving address is not registered. Check the network or enter the account ID.');
    const recovery = account.exists ? parseRecoveryTuple(recoveryRow, ledgerHeight, BigInt(account.epoch), schemes) : null;
    const keySchemeMap = account.exists ? await readAccountKeys(send, account, recovery, schemes) : new Map();
    const describeKey = (keyHash) => {
      const schemeId = keySchemeMap.get(keyHash);
      const { name, family } = schemeProfile(schemeId, schemes);
      return { keyHash, schemeId, schemeName: name, family };
    };
    if (recovery) recovery.guardianDetails = recovery.guardians.map(describeKey);
    const memberDetails = account.members.map(describeKey);

    const pqStatus = checkPqQuorumCompleteness(
      {
        exists: account.exists,
        custodySchemeId: account.custody?.schemeId ?? 0,
        custodyKeyHash: account.custody?.keyHash ?? null,
        mode: account.mode,
        thresholdM: account.thresholdM,
        members: account.members,
      },
      keySchemeMap,
      { schemeStatuses: statusMap, recovery, schemes },
    );

    return {
      network,
      ledgerHeight,
      accountId,
      proxyScriptHash: `0x${proxy}`,
      verificationScript,
      account: { ...account, members: memberDetails },
      recovery,
      pqStatus,
      address: getAddressFromScriptHash(proxy),
      balances: {
        neo: String(vmUint(neo, VM_UINT, 'NEO balance')),
        gas: formatGas(vmUint(gas, VM_UINT, 'GAS balance')),
      },
    };
  }

  async function inspectSessionKey(inputAccountId, inputSessionKeyHash) {
    const [result] = await inspectSessionKeys(inputAccountId, [inputSessionKeyHash]);
    return result;
  }

  async function inspectSessionKeys(inputAccountId, inputs) {
    const accountId = parseAccountId(inputAccountId.trim());
    if (!Array.isArray(inputs) || !inputs.length) {
      throw new InspectorInputError('invalidSessionHash', 'Enter at least one session key hash.');
    }
    const unique = new Set();
    for (const value of inputs) {
      unique.add(fixedHex(typeof value === 'string' ? value.trim() : value, 32, 'session key hash', 'invalidSessionHash'));
      checkSessionCount(unique.size, SESSION_BATCH_MAX);
    }
    const { network, schemes, statusMap } = await discover();
    checkSessionCount(unique.size, network.sessionBatchLimit);

    const { wireAccountId, proxy } = deriveProxy(accountId);
    const accArg = pushBytes(wireAccountId);
    const hashes = [...unique];
    const script = readCall(CORE, 'getAccount', accArg) + hashes.map(hash => {
      const key = pushBytes(hash);
      return readCall(CORE, 'getSessionKey', accArg, key) + readCall(CORE, 'getKey', key);
    }).join('');
    const { stack, ledgerHeight } = await readSnapshot(script, 1 + 2 * hashes.length, network);
    const account = parseAccountTuple(stack[0], ledgerHeight, schemes);
    const context = { network, ledgerHeight, schemes, statusMap, account, proxy };
    return hashes.map((hash, i) => parseSessionResult(hash, stack[2 * i + 1], stack[2 * i + 2], context));
  }

  function parseSessionResult(sessionKeyHash, rawSession, rawKey, { network, ledgerHeight, schemes, statusMap, account, proxy }) {
    let keyScheme = null;
    if (!isNull(rawKey)) {
      const sid = verifyKeyRow(rawKey, sessionKeyHash, 'session', schemes);
      const prof = schemeProfile(sid, schemes);
      keyScheme = { schemeId: sid, schemeName: prof.name, family: prof.family };
    }

    if (!account.exists || isNull(rawSession)) {
      return {
        exists: false,
        active: false,
        expired: false,
        generationMismatch: false,
        schemeInactive: false,
        sessionKeyHash,
        keyScheme,
        network,
        ledgerHeight,
      };
    }

    const [
      rawValidUntil,
      rawAllowedContract,
      rawEpoch,
      rawRosterGen,
      rawScopeMode,
      rawMaxFee,
      rawSessionEpoch,
      rawCallConstraint,
    ] = tuple(rawSession, 8, 'session key');
    const validUntilBlock = Number(vmUint(rawValidUntil, U32, 'session validUntilBlock'));
    const allowedHex = vmBytes(rawAllowedContract, 20, 'session allowedContract', true);
    if (allowedHex === ZERO_HASH || allowedHex === CORE || allowedHex === proxy) {
      fail('RPC getSessionKey returned a forbidden allowedContract.');
    }
    const sessEpoch = vmUint(rawEpoch, U64, 'session epoch');
    const sessRosterGen = vmUint(rawRosterGen, U64, 'session rosterGen');
    const scopeMode = Number(vmUint(rawScopeMode, 3n, 'session scopeMode'));
    if (scopeMode !== SESSION_SCOPE_DIRECT_CONTRACT && scopeMode !== SESSION_SCOPE_CALLED_BY_GUARD
      && scopeMode !== SESSION_SCOPE_BOUND_CALL) {
      fail('Invalid session scopeMode.');
    }
    const maxFee = vmUint(rawMaxFee, (1n << 63n) - 1n, 'session maxFeePerTx');
    if (maxFee < 1n) fail('Invalid session maxFeePerTx.');
    const sessGen = vmUint(rawSessionEpoch, U64, 'session sessionEpoch');
    // A bound session (scope mode 3) carries the one call it may make; other sessions carry nothing.
    const callConstraint = vmBytes(rawCallConstraint, undefined, 'session callConstraint');
    if (callConstraint.length > 198 || (scopeMode === SESSION_SCOPE_BOUND_CALL) !== (callConstraint.length > 0)) {
      fail('Invalid session callConstraint.');
    }

    const generationMismatch =
      String(sessEpoch) !== account.epoch
      || String(sessRosterGen) !== account.rosterGen
      || String(sessGen) !== account.sessionEpoch;
    const expired = ledgerHeight > validUntilBlock;
    const schemeStatus = keyScheme ? (statusMap[keyScheme.schemeId] ?? 0) : 0;
    const schemeInactive = keyScheme === null || (schemeStatus !== 1 && schemeStatus !== 2);

    return {
      exists: true,
      active: !expired && !generationMismatch && !schemeInactive,
      expired,
      generationMismatch,
      schemeInactive,
      sessionKeyHash,
      keyScheme,
      scopeMode,
      allowedContract: `0x${allowedHex}`,
      validUntilBlock,
      blocksRemaining: Math.max(0, validUntilBlock - ledgerHeight),
      maxFeePerTxDatoshi: String(maxFee),
      maxFeePerTxGas: formatGas(maxFee),
      epoch: String(sessEpoch),
      rosterGen: String(sessRosterGen),
      sessionEpoch: String(sessGen),
      callConstraint,
      network,
      ledgerHeight,
    };
  }

  return { verify, lookup, inspectSessionKey, inspectSessionKeys };
}
