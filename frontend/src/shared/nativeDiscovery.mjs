import {
  APP_DOMAIN_MAX_BYTES,
  BASE_CPU_UNITS,
  batchContractCallsScript,
  contractCallScript,
  CORE_HASH,
  CRYPTOLIB_HASH,
  GAS_TOKEN_HASH,
  normalizeGasPayment,
  GUARDIAN_ROSTER_MAX,
  PROFILE_DIGEST,
  PROTOCOL_VERSION,
  REGISTER_KEY_STORAGE_OVERHEAD_BYTES,
  SCHEMES,
  THRESHOLD_ROSTER_MAX,
  bytes,
  SESSION_SCOPE_BOUND_CALL,
  checkPqQuorumCompleteness,
  compareBytes,
  createSchemeRegistry,
  decodeTaggedPublicKey,
  encodeTaggedPublicKey,
  estimateRegisterKeyFee,
  fromDisplayHash160,
  fromHex,
  hash160,
  proxyScript,
  schemeProfile,
  toDisplayHash160,
  toDisplayHash256,
  toHex,
  toU64,
  u32,
  u8,
  uint,
  walletDerivationLayer,
} from './nativeSmartAccount.mjs';
import { ABI_VERSION, expectedSignatures } from './nativeManifest.mjs';

const die = (msg) => { throw new Error(`SmartAccount discovery: ${msg}`); };
const vmMax = (1n << 255n) - 1n;
const u32Max = 0xffffffffn;
const coreBytes = fromDisplayHash160(CORE_HASH);
const expectedProfileDigest = fromHex(PROFILE_DIGEST, 32);
const rebindingReads = Symbol('rebindingReads');
const MAX_BASE64_CHARS = 136536;

// Shared client-side sizing policy. Transports still enforce their own byte limits.
export const RPC_MAX_RESPONSE_BYTES = 1_048_576;
export function keyBatchCapacity(schemes, { session = false, unknown = false } = {}) {
  const largestKey = Math.max(...Object.values(schemes).map(s => s.keyBytes ?? 0));
  const encoded = Math.max(unknown ? MAX_BASE64_CHARS : 0, Math.ceil(largestKey / 3) * 4);
  const rowBudget = encoded + 256 + (session ? 1024 : 0);
  const overhead = session ? 8192 : 4096;
  return Math.max(1, Math.floor((RPC_MAX_RESPONSE_BYTES - overhead) / rowBudget));
}

// Neo N3 LedgerContract in display byte order. Only the fixed calls below
// are admitted to this off-chain script. No wallet script or signer is used.
const LEDGER = '0xda65b600f7124ce6c79950c1772a36403104f2be';
const READ_ONLY = 5;
function accountReadScript(accountId, { signing, withAddress }) {
  const calls = batchContractCallsScript([
    signing
      ? { contractHash: LEDGER, method: 'currentIndex', callFlags: READ_ONLY }
      : { contractHash: CORE_HASH, method: 'getRecovery', args: [accountId], callFlags: READ_ONLY },
    { contractHash: CORE_HASH, method: 'getProtocolInfo', callFlags: READ_ONLY },
    ...(withAddress ? [{ contractHash: CORE_HASH, method: 'getAccountAddress', args: [accountId], callFlags: READ_ONLY }] : []),
    { contractHash: CORE_HASH, method: 'getAccount', args: [accountId], callFlags: READ_ONLY },
  ]);
  // Keep the account tuple on the stack. Return immediately if !exists
  // or mode != 0. Otherwise pack its custody hash as the sole getKey argument.
  const DUP = 0x4a, PICKITEM = 0xce, PACK = 0xc0, NEWARRAY0 = 0xc2;
  const PUSH0 = 0x10, PUSH1 = 0x11, PUSH2 = 0x12, PUSH3 = 0x13;
  const JMPIF = 0x24, JMPIFNOT = 0x26, RET = 0x40;
  const getKey = contractCallScript(CORE_HASH, 'getKey', [], READ_ONLY);
  if (getKey[0] !== NEWARRAY0) die('unexpected getKey argument encoding');
  const lookup = [DUP, PUSH2, PICKITEM, PUSH1, PACK, ...getKey.subarray(1)];
  const mode = [DUP, PUSH3, PICKITEM, JMPIF, 2 + lookup.length];
  const skip = 2 + mode.length + lookup.length; // short jump from opcode to RET
  if (skip > 127) die('getKey branch exceeds the NeoVM short jump range');
  return Uint8Array.of(...calls, DUP, PUSH0, PICKITEM, JMPIFNOT, skip, ...mode, ...lookup, RET);
}

const sig = (entry) => {
  if (typeof entry?.name !== 'string' || !Array.isArray(entry.parameters)) die('invalid ABI entry');
  return entry.parameters.map((p) => {
    if (typeof p?.name !== 'string' || typeof p?.type !== 'string') die('invalid ABI parameter');
    return `${p.name}:${p.type}`;
  });
};

function exactAbi(actual, expected, isMethod) {
  if (!Array.isArray(actual) || actual.length !== expected.length) {
    die(`unexpected ${isMethod ? 'method' : 'event'} count`);
  }
  const remaining = new Set(expected.map((entry) => JSON.stringify(entry)));
  for (const entry of actual) {
    const params = sig(entry);
    if (isMethod && (typeof entry.safe !== 'boolean' || typeof entry.returntype !== 'string')) {
      die('invalid ABI method safety or return type');
    }
    const key = JSON.stringify(
      isMethod ? [entry.name, entry.returntype, entry.safe, ...params] : [entry.name, ...params],
    );
    if (!remaining.delete(key)) die(`unexpected or duplicate ABI entry ${entry.name}`);
  }
}

export function assertManifest(manifest) {
  const metadata = manifest?.extra?.smartAccount;
  if (
    manifest?.name !== 'SmartAccount'
    || metadata?.abiVersion !== ABI_VERSION
    || metadata?.profileParameterDigest !== PROFILE_DIGEST
  ) {
    die('wrong manifest identity or profile');
  }
  const { methods, events } = expectedSignatures();
  exactAbi(manifest.abi?.methods, methods, true);
  exactAbi(manifest.abi?.events, events, false);
}

function displayHash256(value) {
  if (typeof value !== 'string' || !/^0x[0-9a-f]{64}$/i.test(value)) {
    die('expected a Neo UInt256 display hash');
  }
  return value.toLowerCase();
}

function fromDisplayHash256(value) {
  return fromHex(displayHash256(value).slice(2), 32).reverse();
}

function base64Decode(value) {
  if (typeof value !== 'string' || value.length > MAX_BASE64_CHARS) die('invalid or oversized RPC bytes');
  let raw;
  try { raw = atob(value); } catch { die('invalid Base64 in RPC ByteString'); }
  if (btoa(raw) !== value) die('noncanonical Base64');
  return Uint8Array.from(raw, (ch) => ch.charCodeAt(0));
}

function base64Encode(data) {
  let raw = '';
  for (const octet of data) raw += String.fromCharCode(octet);
  return btoa(raw);
}

function utf8Decode(raw) {
  return new TextDecoder('utf-8', { fatal: true, ignoreBOM: true }).decode(raw);
}

const BASE58_ALPHABET = '123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz';
const BASE58_LOOKUP = Object.fromEntries(Array.from(BASE58_ALPHABET, (ch, idx) => [ch, idx]));

async function parseReceivingAddressWire(addressOrHash, hashSha256) {
  if (addressOrHash instanceof Uint8Array) return hash160(addressOrHash, 'receivingAddress');
  if (typeof addressOrHash !== 'string') die('receivingAddress must be a Uint8Array, 0x-hash, or Neo N3 Base58Check address');
  const trimmed = addressOrHash.trim();
  if (/^0x[0-9a-f]{40}$/i.test(trimmed) || /^[0-9a-f]{40}$/i.test(trimmed)) {
    return fromDisplayHash160(trimmed.startsWith('0x') ? trimmed : `0x${trimmed}`);
  }
  if (trimmed.length < 25 || trimmed.length > 36) die('invalid Neo N3 receivingAddress');
  let num = 0n;
  let leading = 0;
  for (let i = 0; i < trimmed.length; i++) {
    const d = BASE58_LOOKUP[trimmed[i]];
    if (d === undefined) die('invalid Base58Check receivingAddress');
    if (i === leading && d === 0) leading++;
    num = num * 58n + BigInt(d);
  }
  const tail = [];
  while (num > 0n) {
    tail.push(Number(num & 0xffn));
    num >>= 8n;
  }
  tail.reverse();
  const raw = new Uint8Array(leading + tail.length);
  raw.set(tail, leading);
  if (raw.length !== 25 || raw[0] !== 0x35) die('receivingAddress must be a Neo N3 Base58Check address (version 0x35)');
  const payload = raw.subarray(0, 21);
  const checksum = await hashSha256(await hashSha256(payload));
  for (let i = 0; i < 4; i++) {
    if (raw[21 + i] !== checksum[i]) die('receivingAddress Base58Check checksum mismatch');
  }
  return payload.slice(1, 21);
}

function stackValue(item, depth = 0, budget = { left: 16384 }) {
  if (--budget.left < 0) die('RPC stack item budget exceeded');
  switch (item?.type) {
    case 'Any':
      if (item.value == null) return null;
      break;
    case 'Boolean':
      if (typeof item.value === 'boolean') return item.value;
      break;
    case 'Integer':
      if (typeof item.value === 'string' && item.value.length <= 79 && /^(?:0|-?[1-9][0-9]*)$/.test(item.value)) {
        const n = BigInt(item.value);
        if (n <= vmMax && n >= -vmMax - 1n) return n;
      }
      break;
    case 'ByteString':
      return base64Decode(item.value);
    case 'Array':
      if (Array.isArray(item.value) && depth < 16 && item.value.length <= budget.left) {
        return item.value.map((v) => stackValue(v, depth + 1, budget));
      }
      break;
  }
  die(`invalid RPC stack item (${item?.type})`);
}

const expectArray = (value, count, label) => {
  if (!Array.isArray(value) || value.length !== count) die(`${label} must return a ${count}-item array`);
  return value;
};

const utf8Encode = (text) => new TextEncoder().encode(text);
const toRpcHash160 = (value, label) => ({ type: 'Hash160', value: toDisplayHash160(hash160(value, label)) });
const toRpcBytes = (value) => ({ type: 'ByteArray', value: base64Encode(value) });
const toRpcInt = (value) => ({ type: 'Integer', value: BigInt(value).toString() });

/**
 * Discovers and authenticates a SmartAccount node over a caller-supplied RPC transport.
 * `rpc(method, params)` must return the JSON-RPC `result` object.
 * `options.sha256` is used to verify `getKey(keyHash)` preimages (falls back to global WebCrypto if omitted).
 */
export async function discoverAccount(rpc, trust, options = {}) {
  const networkMagic = u32(trust?.networkMagic, 'trusted network magic');
  const genesisHash = displayHash256(trust?.genesisHash);
  const expectedGenesisWire = fromDisplayHash256(genesisHash);
  const expectedActivation = trust?.activationHeight === undefined
    ? null
    : u32(trust.activationHeight, 'trusted activationHeight');
  if (typeof rpc !== 'function') die('an RPC transport is required');

  const sha256Impl = options?.sha256
    ?? (globalThis.crypto?.subtle
      ? async (data) => new Uint8Array(await globalThis.crypto.subtle.digest('SHA-256', data))
      : null);
  const ripemd160Impl = typeof options?.ripemd160 === 'function' ? options.ripemd160 : null;
  const hashSha256 = async (data) => {
    if (typeof sha256Impl !== 'function') die('sha256 implementation or WebCrypto is required to bind getKey responses');
    return Uint8Array.from(await sha256Impl(data));
  };
  const deriveLocalProxyAddress = async (accountId) => {
    if (!ripemd160Impl) return null;
    return Uint8Array.from(await ripemd160Impl(await hashSha256(proxyScript(accountId))));
  };

  const invoke = async (hash, method, inputs = []) => {
    const rpcResult = await rpc('invokefunction', [hash, method, inputs]);
    if (rpcResult?.state !== 'HALT' || !Array.isArray(rpcResult.stack) || rpcResult.stack.length !== 1) {
      die(`${method} did not halt with exactly one stack item`);
    }
    return stackValue(rpcResult.stack[0]);
  };

  const [version, rpcGenesis, contract, blockCount] = await Promise.all([
    rpc('getversion', []),
    rpc('getblockhash', [0]),
    rpc('getcontractstate', [CORE_HASH]),
    rpc('getblockcount', []),
  ]);

  if (u32(version?.protocol?.network, 'RPC network magic') !== networkMagic || displayHash256(rpcGenesis) !== genesisHash) {
    die('trusted network identity mismatch');
  }
  if (compareBytes(fromDisplayHash160(contract?.hash), coreBytes) !== 0) {
    die('wrong core contract hash');
  }
  assertManifest(contract.manifest);

  let schemeRegistry = options?.schemes ? createSchemeRegistry(options.schemes) : SCHEMES;

  const parseHeight = (count) => (
    typeof count === 'number' && Number.isSafeInteger(count) && count >= 1
      ? u32(count - 1, 'current height')
      : die('invalid RPC block count')
  );
  const height = parseHeight(blockCount);

  // Account 9-element tuple:
  // [1, networkMagic, genesisHash, core20, profileDigest, activationHeight, schemeStatuses, storagePrice, baseCpuUnits]
  const parseProtocolInfo = (rawInfo) => {
    const [
      protocolVersion,
      infoMagic,
      infoGenesis,
      infoCore,
      infoDigest,
      rawActivationHeight,
      rawSchemeStatuses,
      rawStoragePrice,
      rawBaseCpuUnits,
    ] = expectArray(rawInfo, 9, 'getProtocolInfo');

    if (
      protocolVersion !== BigInt(PROTOCOL_VERSION)
      || infoMagic !== BigInt(networkMagic)
      || compareBytes(bytes(infoGenesis, 32, 'genesisHash'), expectedGenesisWire) !== 0
      || compareBytes(bytes(infoCore, 20, 'core20'), coreBytes) !== 0
      || compareBytes(bytes(infoDigest, 32, 'profileDigest'), expectedProfileDigest) !== 0
    ) {
      die('getProtocolInfo identity mismatch');
    }

    if (rawActivationHeight === -1n) die('SmartAccount is disabled on this network');
    const actHeight = Number(uint(rawActivationHeight, u32Max, 'activationHeight'));
    if (expectedActivation !== null && actHeight !== expectedActivation) {
      die('getProtocolInfo activationHeight does not match trusted activationHeight');
    }

    if (!Array.isArray(rawSchemeStatuses) || rawSchemeStatuses.length < Object.keys(SCHEMES).length || rawSchemeStatuses.length > 255) {
      die('schemeStatuses must be an array of 9..255 [schemeId, status] entries');
    }
    const statuses = Object.create(null);
    let prevSid = 0;
    for (let i = 0; i < rawSchemeStatuses.length; i++) {
      const [sid, st] = expectArray(rawSchemeStatuses[i], 2, `schemeStatuses[${i}]`);
      const sidNum = Number(uint(sid, 255n, `schemeStatuses[${i}].id`, 1n));
      if (sidNum <= prevSid) {
        die(`schemeStatuses must be strictly ascending unique schemeIds (got ${sidNum} after ${prevSid})`);
      }
      prevSid = sidNum;
      const statusNum = Number(uint(st, 2n, `schemeStatuses[${i}].status`));
      if (sidNum === 5 && statusNum !== 0) die('scheme 05 (FN-DSA-512-reserved) must remain status 0');
      statuses[sidNum] = statusNum;
    }
    for (const baseId of Object.keys(SCHEMES)) {
      if (statuses[baseId] === undefined) die(`schemeStatuses missing baseline scheme ${baseId}`);
    }

    const liveStoragePrice = uint(rawStoragePrice, vmMax, 'storagePrice', 1n);
    const liveBaseCpu = uint(rawBaseCpuUnits, vmMax, 'baseCpuUnits', 1n);
    if (liveBaseCpu !== BigInt(BASE_CPU_UNITS)) die('unexpected baseCpuUnits');
    return Object.freeze({
      protocolVersion: PROTOCOL_VERSION,
      networkMagic,
      genesisHash,
      coreHash: CORE_HASH,
      profileDigest: PROFILE_DIGEST,
      activationHeight: actHeight,
      schemeStatuses: Object.freeze({ ...statuses }),
      storagePrice: liveStoragePrice,
      baseCpuUnits: liveBaseCpu,
    });
  };

  const getProtocolInfo = async () => parseProtocolInfo(await invoke(CORE_HASH, 'getProtocolInfo'));
  const initialInfo = await getProtocolInfo();
  const {
    activationHeight,
    schemeStatuses,
    storagePrice,
    baseCpuUnits,
  } = initialInfo;
  if (height < activationHeight) die('SmartAccount is not active at current height');

  const getHeight = async () => parseHeight(await rpc('getblockcount', []));

  const assertSortedUniqueHashes = (items, label) => {
    for (let i = 1; i < items.length; i++) {
      if (compareBytes(items[i - 1], items[i]) >= 0) {
        die(`${label} must be strictly ascending 32-byte keyHashes`);
      }
    }
  };

  const getAccountAddress = async (accountId) => parseAddress(accountId,
    await invoke(CORE_HASH, 'getAccountAddress', [toRpcHash160(accountId, 'accountId')]));
  const parseAddress = async (accountId, raw) => {
    const addr = hash160(raw, 'receivingAddress');
    const localProxy = await deriveLocalProxyAddress(accountId);
    if (localProxy && compareBytes(addr, localProxy) !== 0) {
      die('RPC getAccountAddress does not match locally derived 60-byte proxyScript hash');
    }
    return addr;
  };

  // Single-call 10-element tuple:
  // [exists, custodySchemeId, custodyKeyHash, mode, epoch, rosterGen, thresholdM, members, pendingChange, sessionEpoch]
  const getAccount = async (accountId) => parseAccount(
    await invoke(CORE_HASH, 'getAccount', [toRpcHash160(accountId, 'accountId')]));
  const parseAccount = async (result) => {
    const raw = expectArray(result, 10, 'getAccount');
    const [exists, rawSchemeId, rawKeyHash, rawMode, rawEpoch, rawRosterGen, rawM, rawMembers, rawPending, rawSessionEpoch] = raw;
    if (typeof exists !== 'boolean') die('getAccount.exists must be boolean');
    if (!exists) {
      if (
        rawSchemeId !== 0n
        || !(rawKeyHash instanceof Uint8Array) || rawKeyHash.length !== 0
        || rawMode !== 0n
        || rawEpoch !== 0n
        || rawRosterGen !== 0n
        || rawM !== 0n
        || !Array.isArray(rawMembers) || rawMembers.length !== 0
        || rawPending !== null
        || rawSessionEpoch !== 0n
      ) {
        die('inconsistent non-existent getAccount tuple');
      }
      return {
        exists: false,
        custodySchemeId: 0,
        custodyKeyHash: new Uint8Array(),
        mode: 0,
        epoch: 0n,
        rosterGen: 0n,
        thresholdM: 0,
        members: [],
        pendingChange: null,
        sessionEpoch: 0n,
      };
    }

    const custodySchemeId = Number(uint(rawSchemeId, 255n, 'custodySchemeId', 1n));
    const custodyProfile = schemeRegistry[custodySchemeId]
      ?? (await discoverScheme(custodySchemeId))[custodySchemeId]
      ?? die(`unknown custody scheme ${custodySchemeId}`);
    if (custodyProfile.keyBytes === null) die(`reserved scheme ${custodySchemeId} cannot hold custody`);
    const custodyKeyHash = bytes(rawKeyHash, 32, 'custodyKeyHash');
    const mode = Number(uint(rawMode, 1n, 'mode'));
    const epoch = uint(rawEpoch, undefined, 'epoch', 1n);
    const rosterGen = uint(rawRosterGen);
    const thresholdM = Number(uint(rawM, BigInt(THRESHOLD_ROSTER_MAX), 'thresholdM'));
    if (!Array.isArray(rawMembers) || rawMembers.length > THRESHOLD_ROSTER_MAX) {
      die('getAccount.members must be an array of at most 10 items');
    }
    const members = rawMembers.map((m, idx) => bytes(m, 32, `members[${idx}]`));
    if (mode === 0 && (thresholdM !== 0 || members.length !== 0)) {
      die('single-key Mode 0 account cannot carry threshold roster state');
    }
    if (mode === 1 && (thresholdM < 1 || members.length < thresholdM)) {
      die('Mode 1 threshold account has invalid M-of-N dimensions');
    }
    assertSortedUniqueHashes(members, 'getAccount.members');
    const sessionEpoch = uint(rawSessionEpoch, undefined, 'sessionEpoch');

    let pendingChange = null;
    if (rawPending !== null) {
      const [rid, readyHeight, endHeight, pendingEpoch, pendingGen, pendingM, rawPendingMembers] = expectArray(
        rawPending,
        7,
        'pendingChange',
      );
      if (!Array.isArray(rawPendingMembers) || rawPendingMembers.length > THRESHOLD_ROSTER_MAX) {
        die('pendingChange.members must be an array of at most 10 items');
      }
      const pReady = Number(uint(readyHeight, u32Max, 'readyHeight'));
      const pEnd = Number(uint(endHeight, u32Max, 'endHeight'));
      if (pEnd < pReady) die('pendingChange.endHeight cannot precede readyHeight');
      const pM = Number(uint(pendingM, BigInt(THRESHOLD_ROSTER_MAX), 'pendingChange.thresholdM'));
      const pMembers = rawPendingMembers.map((m, idx) => bytes(m, 32, `pendingChange.members[${idx}]`));
      if (pM === 0 && (mode !== 1 || pMembers.length !== 1 || compareBytes(pMembers[0], custodyKeyHash) !== 0)) {
        die('pendingChange threshold exit requires Mode 1 and exactly the current custody key hash');
      }
      if (pM > 0 && pMembers.length < pM) die('pendingChange has invalid M-of-N dimensions');
      assertSortedUniqueHashes(pMembers, 'pendingChange.members');
      pendingChange = {
        rid: bytes(rid, 32, 'pendingChange.rid'),
        readyHeight: pReady,
        endHeight: pEnd,
        epoch: uint(pendingEpoch, undefined, 'pendingChange.epoch', 1n),
        rosterGen: uint(pendingGen, undefined, 'pendingChange.rosterGen'),
        thresholdM: pM,
        members: pMembers,
      };
    }

    return {
      exists: true,
      custodySchemeId,
      custodyKeyHash,
      mode,
      epoch,
      rosterGen,
      thresholdM,
      members,
      pendingChange,
      sessionEpoch,
    };
  };

  const applicationEvents = async (txid) => {
    const log = await rpc('getapplicationlog', [txid, 'Application']);
    if (log?.txid?.toLowerCase() !== txid) die('application transaction ID mismatch');
    const [execution] = expectArray(log.executions, 1, 'application log');
    if (execution?.trigger !== 'Application' || execution.vmstate !== 'HALT' || !Array.isArray(execution.notifications))
      die('application did not halt with notifications');
    return execution.notifications;
  };

  // Live reads separately check whether the opening key still controls the account.
  const readOpening = async (txid, initialPublicKey) => {
    const { schemeId } = decodeTaggedPublicKey(initialPublicKey, { schemes: schemeRegistry });
    const keyHash = bytes(await hashSha256(Uint8Array.from(initialPublicKey)), 32, 'keyHash');
    const accountId = hash160(keyHash.slice(0, 20), 'accountId');
    const receivingAddress = await deriveLocalProxyAddress(accountId);
    if (!receivingAddress) die('opening confirmation requires RIPEMD-160');
    const events = await applicationEvents(txid);
    let found = false;
    for (const event of events) {
      if (event?.eventname !== 'AccountCreated' || event.contract?.toLowerCase() !== CORE_HASH) continue;
      const [id, proxy, sid, kh] = expectArray(stackValue(event.state), 4, 'AccountCreated');
      if (compareBytes(bytes(id, 20, 'AccountCreated ID'), accountId)) continue;
      if (found || sid !== BigInt(schemeId) || compareBytes(bytes(proxy, 20, 'AccountCreated proxy'), receivingAddress)
          || compareBytes(bytes(kh, 32, 'AccountCreated keyHash'), keyHash))
        die('ambiguous or inconsistent AccountCreated event');
      found = true;
    }
    if (!found) die('missing AccountCreated event for opening');
    let info, state, proxy, key;
    if (getSigningSnapshot) {
      ({ info, state, address: proxy, key } = await getSigningSnapshot(accountId));
    } else {
      [info, state, proxy, key] = await Promise.all([
        getProtocolInfo(), getAccount(accountId), getAccountAddress(accountId), getKey(keyHash),
      ]);
    }
    const status = info.schemeStatuses[schemeId];
    if (status !== 1 && status !== 2) die('opening scheme is no longer eligible');
    if (!state.exists || state.mode !== 0 || state.epoch !== 1n || state.rosterGen !== 0n
        || state.custodySchemeId !== schemeId || compareBytes(state.custodyKeyHash, keyHash)
        || compareBytes(proxy, receivingAddress) || key?.schemeId !== schemeId)
      die('opening no longer matches live custody and registered key');
    const opening = Object.freeze({ accountId, receivingAddress, schemeId, keyHash, epoch: state.epoch, rosterGen: state.rosterGen });
    return { opening, events };
  };

  const confirmSingleKeyOpening = async (rawTxHash, initialPublicKey) =>
    (await readOpening(toDisplayHash256(rawTxHash), initialPublicKey)).opening;

  const confirmGasPayment = async (rawTxHash, intent) => {
    const { initialPublicKey, accountId, openIfMissing, recipient, amount } = normalizeGasPayment(intent);
    if (openIfMissing !== undefined) die('confirmation requires the resolved payment from plan.getPaymentIntent()');
    const txid = toDisplayHash256(rawTxHash);
    const { opening, events } = initialPublicKey !== undefined
      ? await readOpening(txid, initialPublicKey)
      : { opening: null, events: await applicationEvents(txid) };
    const sender = opening?.receivingAddress ?? await deriveLocalProxyAddress(accountId);
    if (!sender) die('GAS payment confirmation requires RIPEMD-160');
    if (!compareBytes(sender, recipient)) die('GAS payment recipient must differ from sender');
    let found = false;
    for (const event of events) {
      if (event?.eventname !== 'Transfer' || event.contract?.toLowerCase() !== GAS_TOKEN_HASH) continue;
      const [from, to, value] = expectArray(stackValue(event.state), 3, 'GAS Transfer');
      if (from === null || compareBytes(bytes(from, 20, 'GAS Transfer sender'), sender)) continue;
      if (found || compareBytes(bytes(to, 20, 'GAS Transfer recipient'), recipient) || value !== amount)
        die('ambiguous or inconsistent outgoing GAS Transfer');
      found = true;
    }
    if (!found) die('missing outgoing GAS Transfer');
    return Object.freeze({ sender, recipient, amount, opening });
  };

  const registryKeyHash = async (schemeId, publicKey) => {
    const tagged = encodeTaggedPublicKey(schemeId, publicKey, { schemes: schemeRegistry });
    return bytes(await hashSha256(tagged), 32, 'keyHash');
  };
  const getKey = async (keyHash) => {
    const kh = bytes(keyHash, 32, 'keyHash');
    return parseKey(kh, await invoke(CORE_HASH, 'getKey', [toRpcBytes(kh)]));
  };
  const parseKey = async (kh, row) => {
    if (row === null) return null;
    const [rawScheme, rawPk] = expectArray(row, 2, 'getKey');
    const schemeId = Number(uint(rawScheme, 255n, 'schemeId', 1n));
    if (!schemeRegistry[schemeId]) {
      await discoverScheme(schemeId);
    }
    const scheme = schemeProfile(schemeId, schemeRegistry);
    if (scheme.keyBytes === null) die(`reserved scheme ${schemeId} cannot hold a key`);
    const publicKey = bytes(rawPk, scheme.keyBytes, 'publicKey');
    const computed = await registryKeyHash(schemeId, publicKey);
    if (compareBytes(computed, kh) !== 0) {
      die('RPC getKey publicKey does not match the requested keyHash');
    }
    return { schemeId, publicKey, keyHash: kh };
  };

  // Decode only one invocation. Reuse the individual RPC decoders, including
  // local proxy derivation and the scheme-bound public key commitment check.
  const batchSigningReads = options?.batchSigningReads === true;
  const batchAccountReads = options?.batchAccountReads === true;
  const readSnapshot = async (accountId, purpose) => {
    const signing = purpose === 'signing';
    const withAddress = purpose !== 'status';
    const required = withAddress ? 4 : 3;
    const id = Uint8Array.from(hash160(accountId, 'accountId'));
    const result = await rpc('invokescript', [base64Encode(accountReadScript(id, { signing, withAddress }))]);
    const stack = result?.stack;
    if (result?.state !== 'HALT' || !Array.isArray(stack) || (stack.length !== required && stack.length !== required + 1))
      die(`${purpose} snapshot requires HALT with ${required} or ${required + 1} stack items`);
    const first = stackValue(stack[0]);
    const height = signing ? Number(uint(first, u32Max, 'height')) : undefined;
    const info = parseProtocolInfo(stackValue(stack[1]));
    const address = withAddress ? await parseAddress(id, stackValue(stack[2])) : undefined;
    const state = await parseAccount(stackValue(stack[required - 1]));
    const single = state.exists && state.mode === 0;
    if (stack.length !== required + Number(single)) die('account snapshot stack does not match account mode');
    const key = single ? await parseKey(state.custodyKeyHash, stackValue(stack[required])) : null;
    if (single && key?.schemeId !== state.custodySchemeId) die('missing or inconsistent registered key');
    if (signing) return { height, info, address, state, key };
    const recovery = await parseRecovery(first);
    if (state.exists !== (recovery !== null)) die('recovery state disagrees with account existence');
    return { info, address, state, key, recovery };
  };
  const getSigningSnapshot = batchSigningReads ? accountId => readSnapshot(accountId, 'signing') : undefined;

  // [schemeId, name, keyBytes, signatureBytes, verifyCpuUnits, statusAtHeight]
  const getSchemeInfo = async (schemeId) => {
    const id = u8(schemeId, 'schemeId');
    const row = await invoke(CORE_HASH, 'getSchemeInfo', [toRpcInt(id)]);
    if (row === null) return null;
    const [rawId, rawName, rawPkBytes, rawSigBytes, rawCpu, rawStatus] = expectArray(row, 6, 'getSchemeInfo');
    if (rawId !== BigInt(id)) die('getSchemeInfo schemeId mismatch');
    const name = utf8Decode(bytes(rawName, rawName instanceof Uint8Array ? rawName.length : -1, 'scheme name'));
    if (name.length === 0) die(`getSchemeInfo returned empty name for scheme ${id}`);

    const publicKeyBytes = rawPkBytes === null ? null : Number(uint(rawPkBytes, 0x100000n, 'keyBytes'));
    const signatureBytes = rawSigBytes === null ? null : Number(uint(rawSigBytes, 0x100000n, 'signatureBytes'));
    const verifyCpuUnits = rawCpu === null ? null : uint(rawCpu, vmMax, 'verifyCpuUnits', 1n);
    const status = Number(uint(rawStatus, 2n, 'status'));

    const existing = schemeRegistry[id];
    if (existing) {
      if (name !== existing.name) die(`getSchemeInfo name mismatch: ${name}`);
      if (
        publicKeyBytes !== existing.keyBytes
        || signatureBytes !== existing.signatureBytes
        || verifyCpuUnits !== existing.verificationCpuUnits
      ) {
        die(`getSchemeInfo profile dimensions mismatch for scheme ${id}`);
      }
    } else {
      if (id === 5) die('getSchemeInfo cannot activate reserved scheme 5');
      const trustedDescriptor = options?.schemeDescriptors?.[id] ?? null;
      const inferredFamily = id <= 2 ? 'ECDSA' : (trustedDescriptor?.family ?? 'Unknown');
      const inferredIsPq = trustedDescriptor?.isPostQuantum === true;
      schemeRegistry = createSchemeRegistry([
        ...Object.values(schemeRegistry).filter((entry) => !SCHEMES[entry.id]),
        {
          id,
          name,
          family: inferredFamily,
          isPostQuantum: inferredIsPq,
          keyBytes: publicKeyBytes,
          signatureBytes,
          verificationCpuUnits: verifyCpuUnits,
          launchStatus: status === 1 ? 'Active' : 'Reserved',
        },
      ]);
    }

    return { schemeId: id, name, publicKeyBytes, signatureBytes, verifyCpuUnits, status };
  };

  // Only coalesce descriptor discovery within this connection. Explicit
  // getSchemeInfo and live status reads always reach the node.
  const pendingDescriptors = new Map();
  function loadDescriptor(id) {
    if (!pendingDescriptors.has(id)) {
      const request = getSchemeInfo(id).finally(() => pendingDescriptors.delete(id));
      pendingDescriptors.set(id, request);
    }
    return pendingDescriptors.get(id);
  }

  async function discoverScheme(schemeId) {
    const id = u8(schemeId, 'schemeId');
    if (schemeRegistry[id]) return schemeRegistry;
    const info = await loadDescriptor(id);
    if (!info) die(`getSchemeInfo returned null for scheme ${id}`);
    return schemeRegistry;
  }

  const hydrateActiveSchemes = async (infoSnapshot) => {
    const info = infoSnapshot ?? (await getProtocolInfo());
    const missing = Object.keys(info.schemeStatuses)
      .map(Number)
      .filter((sid) => sid !== 5 && !schemeRegistry[sid]);
    if (missing.length > 0) {
      await Promise.all(missing.map(loadDescriptor));
    }
    return schemeRegistry;
  };

  const getSessionKey = async (accountId, sessionKeyHash) => {
    const kh = bytes(sessionKeyHash, 32, 'sessionKeyHash');
    const row = await invoke(CORE_HASH, 'getSessionKey', [
      toRpcHash160(accountId, 'accountId'),
      toRpcBytes(kh),
    ]);
    if (row === null) return null;
    const [
      rawValidUntil,
      rawAllowedContract,
      rawEpoch,
      rawRosterGen,
      rawScopeMode,
      rawMaxFeePerTx,
      rawSessionEpoch,
      rawCallConstraint,
    ] = expectArray(row, 8, 'getSessionKey');
    const allowedContract = hash160(rawAllowedContract, 'allowedContract');
    const localProxy = await deriveLocalProxyAddress(accountId);
    if (compareBytes(allowedContract, coreBytes) === 0 || (localProxy && compareBytes(allowedContract, localProxy) === 0)) {
      die('getSessionKey returned forbidden allowedContract (SmartAccount core or proxyAddress)');
    }
    return {
      validUntilBlock: Number(uint(rawValidUntil, u32Max, 'validUntilBlock')),
      allowedContract,
      epoch: uint(rawEpoch, undefined, 'session.epoch', 1n),
      rosterGen: uint(rawRosterGen, undefined, 'session.rosterGen'),
      scopeMode: Number(uint(rawScopeMode, 3n, 'session.scopeMode', 1n)),
      maxFeePerTx: uint(rawMaxFeePerTx, (1n << 63n) - 1n, 'session.maxFeePerTx', 1n),
      sessionEpoch: uint(rawSessionEpoch, undefined, 'session.sessionEpoch'),
      // Non-empty only for scope mode 3 (BoundCall): the one call this session may make, at most 99 bytes.
      callConstraint: sessionCallConstraint(rawCallConstraint, Number(uint(rawScopeMode, 3n, 'session.scopeMode', 1n))),
    };
  };

  const sessionCallConstraint = (value, scopeMode) => {
    if (!(value instanceof Uint8Array) || value.length > 99) die('getSessionKey callConstraint must be a ByteArray of at most 99 bytes');
    if ((scopeMode === SESSION_SCOPE_BOUND_CALL) !== (value.length > 0)) {
      die('getSessionKey callConstraint must be present exactly for scope mode 3');
    }
    return value;
  };

  const getTxSessionKey = async (accountId) => {
    const raw = await invoke(CORE_HASH, 'getTxSessionKey', [toRpcHash160(accountId, 'accountId')]);
    if (raw === null) return null;
    return bytes(raw, 32, 'txSessionKey');
  };

  const lookupIndex = async (proxyWire) => {
    const storageKey = Uint8Array.of(0x11, ...proxyWire);
    const rawB64 = await rpc('getstorage', [CORE_HASH, base64Encode(storageKey)]);
    if (rawB64 === null || rawB64 === undefined || rawB64 === '') return null;
    return bytes(base64Decode(rawB64), 20, '0x11 accountId');
  };
  const resolveAccountIdFromReceivingAddress = async (receivingAddress) => {
    const proxyWire = await parseReceivingAddressWire(receivingAddress, hashSha256);
    const accountIdWire = await lookupIndex(proxyWire);
    if (!accountIdWire) return null;
    const verifiedProxy = await getAccountAddress(accountIdWire);
    if (compareBytes(verifiedProxy, proxyWire) !== 0) {
      die('0x11 receivingAddress reverse index disagrees with getAccountAddress');
    }
    return accountIdWire;
  };

  const getRecovery = async (accountId) => parseRecovery(
    await invoke(CORE_HASH, 'getRecovery', [toRpcHash160(accountId, 'accountId')]));
  const parseRecovery = async (row) => {
    if (row === null) return null;
    const [rawM, rawGuardGen, rawGuardians, rawPending] = expectArray(row, 4, 'getRecovery');
    const guardianThresholdM = Number(uint(rawM, BigInt(GUARDIAN_ROSTER_MAX), 'guardianThresholdM'));
    const guardianGen = uint(rawGuardGen, undefined, 'guardianGen');
    if (!Array.isArray(rawGuardians) || rawGuardians.length > GUARDIAN_ROSTER_MAX) {
      die('getRecovery.guardians must be an array of at most 10 items');
    }
    const guardians = rawGuardians.map((g, idx) => bytes(g, 32, `guardians[${idx}]`));
    if (guardianThresholdM === 0 && guardians.length !== 0) die('cleared guardian state cannot carry guardians');
    if (guardianThresholdM > 0 && guardians.length < guardianThresholdM) die('getRecovery has invalid M-of-N dimensions');
    assertSortedUniqueHashes(guardians, 'getRecovery.guardians');
    let pendingRecovery = null;
    if (rawPending !== null) {
      const [rid, rawTargetScheme, rawTargetKh, rawReady, rawEnd, rawEpoch, rawRecGuardGen] = expectArray(
        rawPending,
        7,
        'pendingRecovery',
      );
      const targetSchemeId = Number(uint(rawTargetScheme, 255n, 'pendingRecovery.targetSchemeId', 1n));
      if (!schemeRegistry[targetSchemeId]) {
        await discoverScheme(targetSchemeId);
      }
      if (schemeProfile(targetSchemeId, schemeRegistry).keyBytes === null) {
        die(`reserved scheme ${targetSchemeId} cannot be a recovery target`);
      }
      const readyHeight = Number(uint(rawReady, u32Max, 'pendingRecovery.readyHeight'));
      const endHeight = Number(uint(rawEnd, u32Max, 'pendingRecovery.endHeight'));
      if (endHeight < readyHeight) die('pendingRecovery.endHeight cannot precede readyHeight');
      pendingRecovery = {
        rid: bytes(rid, 32, 'pendingRecovery.rid'),
        targetSchemeId,
        targetKeyHash: bytes(rawTargetKh, 32, 'pendingRecovery.targetKeyHash'),
        readyHeight,
        endHeight,
        epoch: uint(rawEpoch, undefined, 'pendingRecovery.epoch', 1n),
        guardianGen: uint(rawRecGuardGen, undefined, 'pendingRecovery.guardianGen', 1n),
      };
    }
    return {
      guardianThresholdM,
      guardianGen,
      guardians,
      pendingRecovery,
    };
  };

  const readKeyBatch = async (hashes) => {
    const script = batchContractCallsScript(hashes.map(hash =>
      ({ contractHash: CORE_HASH, method: 'getKey', args: [hash], callFlags: READ_ONLY })));
    const result = await rpc('invokescript', [base64Encode(script)]);
    if (result?.state !== 'HALT' || !Array.isArray(result.stack) || result.stack.length !== hashes.length)
      die('key batch requires HALT with one stack item per requested hash');
    return Promise.all(hashes.map((hash, i) => parseKey(hash, stackValue(result.stack[i]))));
  };

  const readKeys = async (hashes, statuses) => {
    if (!batchAccountReads) return Promise.all(hashes.map(getKey));
    const unknown = Object.keys(statuses).some(id => !schemeRegistry[id]);
    const capacity = keyBatchCapacity(schemeRegistry, { unknown });
    const requests = [];
    for (let i = 0; i < hashes.length; i += capacity)
      requests.push(readKeyBatch(hashes.slice(i, i + capacity)));
    return (await Promise.all(requests)).flat();
  };

  const readAuthority = async (accountId, purpose) => {
    const snapshot = batchAccountReads ? await readSnapshot(accountId, purpose) : null;
    const [liveInfo, account, recovery] = snapshot
      ? [snapshot.info, snapshot.state, snapshot.recovery]
      : await Promise.all([getProtocolInfo(), getAccount(accountId), getRecovery(accountId)]);
    const keySchemeMap = new Map();
    const keys = new Map();
    if (account.exists) {
      const hashes = [account.custodyKeyHash, ...account.members, ...(recovery?.guardians ?? [])];
      const unique = new Map(hashes.map(hash => [toHex(hash), hash]));
      if (snapshot?.key) {
        const hex = toHex(snapshot.key.keyHash);
        keys.set(hex, snapshot.key);
        unique.delete(hex);
      }
      const pending = [...unique.values()];
      const resolved = await readKeys(pending, liveInfo.schemeStatuses);
      for (let i = 0; i < pending.length; i++) {
        const hex = toHex(pending[i]);
        if (!resolved[i]) die(`registered key ${hex} is missing from SmartAccount key registry`);
        keys.set(hex, resolved[i]);
      }
      for (const [hex, key] of keys) keySchemeMap.set(hex, key.schemeId);
      if (keySchemeMap.get(toHex(account.custodyKeyHash)) !== account.custodySchemeId) {
        die('RPC getAccount custodySchemeId disagrees with verified getKey SHA-256 record');
      }
    }
    const pqStatus = checkPqQuorumCompleteness(account, keySchemeMap, {
      schemeStatuses: liveInfo.schemeStatuses,
      recovery,
      schemes: schemeRegistry,
    });
    return { bundle: { account, recovery, pqStatus, keySchemeMap }, address: snapshot?.address, keys };
  };
  const getAccountWithPqStatus = async (accountId) => (await readAuthority(accountId, 'status')).bundle;

  const verifyMessage = async (accountId, appDomain, payloadHash, proof) => {
    const domainBytes = typeof appDomain === 'string'
      ? utf8Encode(appDomain)
      : appDomain instanceof Uint8Array
        ? appDomain
        : die('verifyMessage appDomain must be string or Uint8Array');
    if (domainBytes.length < 1 || domainBytes.length > APP_DOMAIN_MAX_BYTES) {
      die(`verifyMessage appDomain must be 1..${APP_DOMAIN_MAX_BYTES} bytes`);
    }
    if (!(proof instanceof Uint8Array) || proof.length === 0) die('verifyMessage proof must be non-empty Uint8Array');
    const result = await invoke(CORE_HASH, 'verifyMessage', [
      toRpcHash160(accountId, 'accountId'),
      toRpcBytes(domainBytes),
      toRpcBytes(bytes(payloadHash, 32, 'payloadHash')),
      toRpcBytes(proof),
    ]);
    if (typeof result !== 'boolean') die('verifyMessage must return a boolean');
    return result;
  };

  const verifyByKeyHash = async (messageHash, keyHash, sigBytes) => {
    const msg = bytes(messageHash, 32, 'messageHash');
    const kh = bytes(keyHash, 32, 'keyHash');
    if (!(sigBytes instanceof Uint8Array) || sigBytes.length === 0) {
      die('verifyByKeyHash signature must be non-empty Uint8Array');
    }
    const result = await invoke(CRYPTOLIB_HASH, 'verifyByKeyHash', [
      toRpcBytes(msg),
      toRpcBytes(kh),
      toRpcBytes(sigBytes),
    ]);
    if (typeof result !== 'boolean') die('verifyByKeyHash must return a boolean');
    return result;
  };

  const quoteRegisterKeyFee = async (schemeId, publicKey) => {
    const sid = u8(schemeId, 'schemeId');
    if (!schemeRegistry[sid] && sid !== 5) {
      await discoverScheme(sid);
    }
    const scheme = schemeProfile(sid, schemeRegistry);
    if (scheme.keyBytes === null) die(`scheme ${sid} (${scheme.name}) cannot be registered`);
    const keyHash = publicKey == null ? null : await registryKeyHash(sid, publicKey);
    let liveInfo, keyItem;
    if (batchSigningReads && keyHash) {
      const script = batchContractCallsScript([
        { contractHash: CORE_HASH, method: 'getProtocolInfo', callFlags: READ_ONLY },
        { contractHash: CORE_HASH, method: 'getKey', args: [keyHash], callFlags: READ_ONLY },
      ]);
      const result = await rpc('invokescript', [base64Encode(script)]);
      if (result?.state !== 'HALT' || !Array.isArray(result.stack) || result.stack.length !== 2)
        die('key storage quote requires HALT with a two item stack');
      liveInfo = parseProtocolInfo(stackValue(result.stack[0]));
      keyItem = result.stack[1];
    } else {
      liveInfo = await getProtocolInfo();
    }
    if (liveInfo.schemeStatuses[sid] !== 1) {
      die(`scheme ${sid} (${scheme.name}) is not Active at current height`);
    }
    let alreadyRegistered = false;
    if (keyHash) {
      const existing = batchSigningReads ? await parseKey(keyHash, stackValue(keyItem)) : await getKey(keyHash);
      alreadyRegistered = existing !== null;
    }
    return Object.freeze({
      alreadyRegistered,
      keyHash,
      storageBytes: alreadyRegistered ? 0 : REGISTER_KEY_STORAGE_OVERHEAD_BYTES + scheme.keyBytes,
      storagePrice: liveInfo.storagePrice,
      storageFeeDatoshi: alreadyRegistered ? 0n : estimateRegisterKeyFee(sid, liveInfo.storagePrice, { schemes: schemeRegistry }),
      baseCpuUnits: liveInfo.baseCpuUnits,
    });
  };

  const chain = {
    protocolVersion: PROTOCOL_VERSION,
    abiVersion: ABI_VERSION,
    networkMagic,
    genesisHash,
    coreHash: CORE_HASH,
    profileDigest: PROFILE_DIGEST,
    height,
    activationHeight,
    schemeStatuses: Object.freeze({ ...schemeStatuses }),
    storagePrice,
    baseCpuUnits,
    schemes: () => schemeRegistry,
    getHeight,
    ...(getSigningSnapshot && { getSigningSnapshot }),
    getProtocolInfo,
    discoverScheme,
    hydrateActiveSchemes,
    quoteRegisterKeyFee,
    getAccount,
    getAccountAddress,
    confirmSingleKeyOpening,
    confirmGasPayment,
    resolveAccountIdFromReceivingAddress,
    getKey,
    getSchemeInfo,
    getSessionKey,
    getTxSessionKey,
    getRecovery,
    verifyMessage,
    verifyByKeyHash,
    getAccountWithPqStatus,
  };
  // Keep full key rows local to a single rebinding. Do not expose them in the
  // public status bundle or copy a private reader into custom chain adapters.
  if (batchAccountReads) Object.defineProperty(chain, rebindingReads, { value: Object.freeze({ readAuthority, lookupIndex }) });
  return Object.freeze(chain);
}

/**
 * Fail-closed spare-device account rebinding verification per `nep-smartaccount-client-interop` §3.2 (Drill 3):
 * verifies on-chain existence, `proxyAddress` stability, `0x60` key registration, and active authority membership
 * (Mode 0 `custodyKeyHash` or Mode 1 `members` threshold roster).
 */
export async function resolveAccountIdFromReceivingAddress(chainOrRpc, receivingAddress, options = {}) {
  if (chainOrRpc && typeof chainOrRpc.resolveAccountIdFromReceivingAddress === 'function') {
    return chainOrRpc.resolveAccountIdFromReceivingAddress(receivingAddress);
  }
  const sha256Impl = options?.sha256
    ?? (globalThis.crypto?.subtle
      ? async (data) => new Uint8Array(await globalThis.crypto.subtle.digest('SHA-256', data))
      : null);
  if (typeof sha256Impl !== 'function') die('sha256 implementation or WebCrypto is required to parse Base58Check addresses');
  const hashSha256 = async (data) => Uint8Array.from(await sha256Impl(data));
  const rpcFn = typeof chainOrRpc === 'function' ? chainOrRpc : chainOrRpc?.rpc;
  if (typeof rpcFn !== 'function') die('resolveAccountIdFromReceivingAddress requires a DiscoveredChain or RPC transport');
  const proxyWire = await parseReceivingAddressWire(receivingAddress, hashSha256);
  const rawB64 = await rpcFn('getstorage', [CORE_HASH, base64Encode(Uint8Array.of(0x11, ...proxyWire))]);
  if (rawB64 === null || rawB64 === undefined || rawB64 === '') return null;
  return bytes(base64Decode(rawB64), 20, '0x11 accountId');
}

/**
 * Fail-closed spare-device account rebinding verification per `nep-smartaccount-client-interop` §3.2 (Drill 3):
 * resolves `accountId` via `0x11` if omitted, supports optional bounded mnemonic coordinate scanning (`deriveCandidate`),
 * and verifies on-chain existence, `proxyAddress` stability, `0x60` key registration, and active authority membership
 * (Mode 0 `custodyKeyHash` or Mode 1 `members` threshold roster).
 */
export async function verifySpareDeviceRebinding(
  chain,
  {
    accountId,
    receivingAddress,
    candidateSchemeId,
    candidatePublicKey,
    taggedPublicKey,
    candidateKeyHash,
    expectedReceivingAddress,
    deriveCandidate,
    schemesToScan,
    maxAccount = 4,
    maxIndex = 8,
  },
  options = {},
) {
  if (!chain || typeof chain.getAccountWithPqStatus !== 'function') {
    die('verifySpareDeviceRebinding requires an authenticated DiscoveredChain');
  }
  const addrInput = expectedReceivingAddress ?? receivingAddress ?? null;
  const reader = chain[rebindingReads];
  const sha256Fn = options?.sha256
    ?? (globalThis.crypto?.subtle
      ? async (data) => new Uint8Array(await globalThis.crypto.subtle.digest('SHA-256', data))
      : null);
  const expected = addrInput === null ? null : await parseReceivingAddressWire(addrInput, async data => {
    if (typeof sha256Fn !== 'function') die('sha256 is required to validate expectedReceivingAddress');
    return Uint8Array.from(await sha256Fn(data));
  });
  let accWire = null;
  if (accountId !== undefined && accountId !== null) {
    accWire = accountId instanceof Uint8Array ? hash160(accountId, 'accountId') : fromDisplayHash160(accountId);
  } else if (addrInput !== null) {
    if (typeof chain.resolveAccountIdFromReceivingAddress !== 'function') {
      die('DiscoveredChain does not support 0x11 resolveAccountIdFromReceivingAddress');
    }
    accWire = reader ? await reader.lookupIndex(expected) : await chain.resolveAccountIdFromReceivingAddress(addrInput);
    if (!accWire) die('receivingAddress is not indexed in SmartAccount 0x11 registry');
  } else {
    die('verifySpareDeviceRebinding requires accountId or expectedReceivingAddress');
  }

  const snapshot = reader ? await reader.readAuthority(accWire, 'rebinding') : null;
  const [bundle, liveReceivingAddress] = snapshot
    ? [snapshot.bundle, snapshot.address]
    : await Promise.all([chain.getAccountWithPqStatus(accWire), chain.getAccountAddress(accWire)]);
  if (!bundle.account.exists) {
    die(`SmartAccount ${toDisplayHash160(accWire)} does not exist on chain`);
  }
  if (expected && compareBytes(liveReceivingAddress, expected) !== 0) {
    die('on-chain receivingAddress disagrees with backup expectedReceivingAddress');
  }

  const computeKeyHash = async (schemeId, publicKey) => {
    if (typeof sha256Fn !== 'function') die('sha256/WebCrypto is required to derive candidate keyHash');
    const preimage = new Uint8Array(1 + publicKey.length);
    preimage[0] = u8(schemeId, 'schemeId');
    preimage.set(publicKey, 1);
    return Uint8Array.from(await sha256Fn(preimage));
  };

  let sid = candidateSchemeId !== undefined && candidateSchemeId !== null ? u8(candidateSchemeId, 'candidateSchemeId') : null;
  let khWire = candidateKeyHash === undefined || candidateKeyHash === null
    ? null
    : (candidateKeyHash instanceof Uint8Array ? bytes(candidateKeyHash, 32, 'candidateKeyHash') : fromHex(candidateKeyHash, 32));
  let matchedPk = candidatePublicKey ?? null;
  let matchedDerivation = null;
  const targetHashes = bundle.account.mode === 0 ? [bundle.account.custodyKeyHash] : bundle.account.members;
  const currentSchemes = () => bundle.account.mode === 0
    ? [bundle.account.custodySchemeId]
    : [...new Set(targetHashes.map(hash => bundle.keySchemeMap?.get(toHex(hash))))];
  const registry = chain.schemes?.() ?? options.schemes ?? SCHEMES;
  if (taggedPublicKey != null) {
    const tagged = decodeTaggedPublicKey(taggedPublicKey, { schemes: registry });
    if (matchedPk || (sid !== null && sid !== tagged.schemeId)) die('conflicting tagged public key inputs');
    sid = tagged.schemeId;
    matchedPk = tagged.publicKey;
  }
  if (sid === null && matchedPk) {
    // A raw point can have the same length on multiple curves. Resolve it
    // only by matching the committed hash of a current authorized member.
    const matches = [];
    for (const candidate of currentSchemes()) {
      if (schemeProfile(candidate, registry).keyBytes !== matchedPk.length) continue;
      const hash = await computeKeyHash(candidate, matchedPk);
      if (targetHashes.some(item => compareBytes(item, hash) === 0)) matches.push(candidate);
    }
    if (matches.length !== 1) die('no unique match for public key in current authority');
    [sid] = matches;
  }

  if (sid === null && !khWire && !matchedPk && typeof deriveCandidate === 'function') {
    const scanSchemes = schemesToScan ?? currentSchemes();
    if (!Array.isArray(scanSchemes) || !scanSchemes.length || scanSchemes.length > 255)
      die('invalid recovery scheme list');
    const acctBound = u32(maxAccount, 'maxAccount');
    const idxBound = u32(maxIndex, 'maxIndex');
    if (acctBound < 1 || acctBound > 64 || idxBound < 1 || idxBound > 256) {
      die('bounded recovery scan limits out of range');
    }
    outer: for (const scanSid of scanSchemes) {
      const scanId = u8(scanSid, 'schemesToScan[]');
      if (scanId === 0 || scanId === 5 || scanId === 6 || scanId === 8) continue;
      for (let acct = 0; acct < acctBound; acct++) {
        for (let idx = 0; idx < idxBound; idx++) {
          const derived = await deriveCandidate(scanId, acct, idx);
          if (!derived) continue;
          let candKh = derived.keyHash
            ? (derived.keyHash instanceof Uint8Array ? bytes(derived.keyHash, 32, 'derived.keyHash') : fromHex(derived.keyHash, 32))
            : null;
          if (!candKh && derived.publicKey) {
            candKh = await computeKeyHash(scanId, derived.publicKey);
          }
          if (candKh && targetHashes.some((m) => compareBytes(m, candKh) === 0)) {
            sid = scanId;
            khWire = candKh;
            matchedPk = derived.publicKey ?? null;
            const layer = walletDerivationLayer(scanId);
            matchedDerivation = Object.freeze({ layer, schemeId: scanId, account: acct, index: idx });
            break outer;
          }
        }
      }
    }
    if (sid === null || !khWire) {
      die('bounded mnemonic scan found no key controlling the target SmartAccount');
    }
  } else {
    if (sid === null) die('candidateSchemeId or deriveCandidate is required');
    const activeSchemes = typeof chain.schemes === 'function' ? chain.schemes() : (options?.schemes ?? SCHEMES);
    const scheme = activeSchemes[sid]
      ? activeSchemes[sid]
      : typeof chain.discoverScheme === 'function'
        ? (await chain.discoverScheme(sid))[sid]
        : schemeProfile(sid, activeSchemes);
    if (scheme.keyBytes === null) die(`scheme ${sid} (${scheme.name}) cannot hold custody`);

    if (matchedPk !== undefined && matchedPk !== null) {
      const pk = bytes(matchedPk, scheme.keyBytes, 'candidatePublicKey');
      if (typeof sha256Fn !== 'function' && !khWire) {
        die('candidateKeyHash or sha256/WebCrypto is required to derive candidate keyHash');
      }
      if (typeof sha256Fn === 'function') {
        const computed = await computeKeyHash(sid, pk);
        if (khWire && compareBytes(computed, khWire) !== 0) {
          die('candidatePublicKey does not match candidateKeyHash');
        }
        khWire = computed;
      }
    }
    if (!khWire) die('candidatePublicKey or candidateKeyHash is required');
  }

  const registered = snapshot ? snapshot.keys.get(toHex(khWire)) : await chain.getKey(khWire);
  if (snapshot && !registered) die('candidate key does not control the target SmartAccount at current authority epoch/rosterGen');
  if (!registered || registered.schemeId !== sid) {
    die('candidate key is not registered in SmartAccount 0x60 registry with matching schemeId');
  }
  if (matchedPk && compareBytes(registered.publicKey, matchedPk) !== 0) {
    die('registered publicKey disagrees with candidatePublicKey');
  }

  let role = null;
  if (bundle.account.mode === 0) {
    if (bundle.account.custodySchemeId === sid && compareBytes(bundle.account.custodyKeyHash, khWire) === 0) {
      role = 'single-custody';
    }
  } else if (bundle.account.mode === 1) {
    if (bundle.account.members.some((m) => compareBytes(m, khWire) === 0)) {
      role = 'threshold-member';
    }
  }
  if (!role) {
    die('candidate key does not control the target SmartAccount at current authority epoch/rosterGen');
  }

  return Object.freeze({
    bound: true,
    role,
    accountId: accWire,
    receivingAddress: liveReceivingAddress,
    candidateSchemeId: sid,
    candidateKeyHash: khWire,
    matchedDerivation,
    mode: bundle.account.mode,
    epoch: bundle.account.epoch,
    rosterGen: bundle.account.rosterGen,
    pqStatus: bundle.pqStatus,
  });
}

/**
 * Live off-chain login verification per `nep-smartaccount-client-interop` §2.2 (Drill 1):
 * reads live `(epoch, rosterGen)` via `getAccount(accountId)`, rejects stale pre-rotation challenges,
 * and invokes `SmartAccount.verifyMessage(accountId, appDomain, payloadHash32, proof)`.
 */
export async function verifyOffchainLogin(
  chain,
  {
    accountId,
    appDomain,
    payloadHash,
    proof,
    expectedEpoch,
    expectedRosterGen,
    expectedNetworkMagic,
    allowUnpinnedAuthority = false,
  },
) {
  if (!chain || typeof chain.getAccount !== 'function' || typeof chain.verifyMessage !== 'function') {
    die('verifyOffchainLogin requires an authenticated DiscoveredChain');
  }
  if (!allowUnpinnedAuthority && (expectedEpoch === undefined || expectedRosterGen === undefined)) {
    die('verifyOffchainLogin requires expectedEpoch and expectedRosterGen unless allowUnpinnedAuthority is true');
  }
  if (expectedNetworkMagic !== undefined) {
    const wantMagic = u32(expectedNetworkMagic, 'expectedNetworkMagic');
    if (wantMagic !== chain.networkMagic) {
      return Object.freeze({
        verified: false,
        epoch: 0n,
        rosterGen: 0n,
        reason: `Network magic mismatch: token=${wantMagic} !== live=${chain.networkMagic}`,
      });
    }
  }
  const accWire = accountId instanceof Uint8Array ? hash160(accountId, 'accountId') : fromDisplayHash160(accountId);
  const account = await chain.getAccount(accWire);
  if (!account.exists) {
    return Object.freeze({ verified: false, epoch: 0n, rosterGen: 0n, reason: 'Account does not exist on chain' });
  }
  if (expectedEpoch !== undefined && account.epoch !== toU64(expectedEpoch, 'expectedEpoch')) {
    return Object.freeze({
      verified: false,
      epoch: account.epoch,
      rosterGen: account.rosterGen,
      reason: `Stale authority epoch: token=${toU64(expectedEpoch)} !== live=${account.epoch}`,
    });
  }
  if (expectedRosterGen !== undefined && account.rosterGen !== toU64(expectedRosterGen, 'expectedRosterGen')) {
    return Object.freeze({
      verified: false,
      epoch: account.epoch,
      rosterGen: account.rosterGen,
      reason: `Stale rosterGen: token=${toU64(expectedRosterGen)} !== live=${account.rosterGen}`,
    });
  }
  const ok = await chain.verifyMessage(accWire, appDomain, bytes(payloadHash, 32, 'payloadHash'), proof);
  return Object.freeze({
    verified: ok,
    epoch: account.epoch,
    rosterGen: account.rosterGen,
    reason: ok ? 'Verified against live SmartAccount authority state' : 'SmartAccount.verifyMessage rejected signature/proof',
  });
}
