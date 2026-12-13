// Neo SmartAccount Witness-First protocol primitives.
// All Uint8Array hashes (UInt160 / UInt256) use raw wire order; display helpers reverse at the UI boundary.

export const CORE_HASH = '0x398dc3f0227d7efac5533ed5ce9937390c158084';
export const PROFILE_DIGEST = '66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6';
export const PROTOCOL_VERSION = 1;
export const RECORD_SCHEMA_VERSION = 1;

export const BASELINE_MILLISECONDS_PER_BLOCK = 15000;
export const THRESHOLD_DELAY_BLOCKS = 40320;
export const THRESHOLD_WINDOW_BLOCKS = 40320;
export const RECOVERY_MIN_DELAY_BLOCKS = 40320;
export const RECOVERY_WINDOW_BLOCKS = 40320;
export const THRESHOLD_ROSTER_MAX = 10;
export const GUARDIAN_ROSTER_MAX = 10;
export const WITNESS_INVOCATION_MAX_BYTES = 67072;
export const VERIFICATION_SCRIPT_MAX_BYTES = 1024;
export const TRANSACTION_MAX_BYTES = 102400;
export const APP_DOMAIN_MAX_BYTES = 256;
export const BASE_CPU_UNITS = 32768;
export const CONTRACT_CALL_CPU_UNITS = 32768;
export const HUYAO_UNIFIED_OPCODE_FEMTO_UNITS = 7242;
export const HUYAO_UNIFIED_PUSHINT8_OPCODE_FEMTO_UNITS = 7853;
export const HUYAO_UNIFIED_PUSHINT16_OPCODE_FEMTO_UNITS = 7900;
export const HUYAO_PROXY_OPCODE_FEMTO_UNITS = 17381;
export const MAX_VERIFICATION_GAS_DATOSHI = 150000000n;

export const CHECKSIG_GENERIC_INTEROP = '2d9c4132';
export const CONTRACT_CALL_INTEROP = '627d5b52';
export const GAS_TOKEN_HASH = '0xd2a4cff31913016155e38e474a2c06d08be276cf';
export const CRYPTOLIB_HASH = '0x726cb6e0cd8628a1350a611384688911ab75f51b';

export const SESSION_SCOPE_DIRECT_CONTRACT = 1;
export const SESSION_SCOPE_CALLED_BY_GUARD = 2;

export const ACTION_ROTATE = 1;
export const ACTION_PROPOSE_THRESHOLD = 2;
export const ACTION_CANCEL_THRESHOLD = 3;
export const ACTION_GRANT_SESSION = 4;
export const ACTION_REVOKE_SESSION = 5;
export const ACTION_SET_GUARDIANS = 6;
export const ACTION_CANCEL_RECOVERY = 7;
export const ACTION_REVOKE_ALL_SESSIONS = 8;
export const GUARDIAN_ACTION_INITIATE_RECOVERY = 1;

export const PROOF_TAG_SINGLE = 0;
export const PROOF_TAG_BOOTSTRAP = 1;
export const PROOF_TAG_THRESHOLD = 2;
export const PROOF_TAG_SESSION = 3;
export const PROOF_TAG_BOOTSTRAP_THRESHOLD = 4;
export const THRESHOLD_GENESIS_DOMAIN = 2;

export const REGISTER_KEY_STORAGE_OVERHEAD_BYTES = 38;
export const HARDWARE_FRAME_MAGIC = 'SA';
export const HARDWARE_FRAME_HEADER_BYTES = 16;

export const HARDWARE_TRANSPORTS = Object.freeze({
  HID: Object.freeze({ name: 'HID', maxFrameBytes: 64, usablePayloadBytes: 48 }),
  APDU: Object.freeze({ name: 'APDU', maxFrameBytes: 255, usablePayloadBytes: 239 }),
  BLE: Object.freeze({ name: 'BLE', maxFrameBytes: 244, usablePayloadBytes: 228 }),
  QR: Object.freeze({ name: 'QR', maxFrameBytes: 240, usablePayloadBytes: 224 }),
});

export const SCHEMES = Object.freeze({
  1: Object.freeze({ id: 1, name: 'secp256r1-SHA256-prehashed', family: 'ECDSA', keyBytes: 33, signatureBytes: 64, verificationCpuUnits: 32768n, launchStatus: 'Active' }),
  2: Object.freeze({ id: 2, name: 'secp256k1-SHA256-prehashed', family: 'ECDSA', keyBytes: 33, signatureBytes: 64, verificationCpuUnits: 32768n, launchStatus: 'Active' }),
  3: Object.freeze({ id: 3, name: 'UOV-Is-pkc-OV16-160-64', family: 'MQ', keyBytes: 66576, signatureBytes: 96, verificationCpuUnits: 524288n, launchStatus: 'Reserved' }),
  4: Object.freeze({ id: 4, name: 'ML-DSA-65-pure', family: 'Lattice', keyBytes: 1952, signatureBytes: 3309, verificationCpuUnits: 262144n, launchStatus: 'Active' }),
  5: Object.freeze({ id: 5, name: 'FN-DSA-512-reserved', family: 'Lattice', keyBytes: null, signatureBytes: null, verificationCpuUnits: null, launchStatus: 'Reserved' }),
  6: Object.freeze({ id: 6, name: 'Falcon-padded-512', family: 'Lattice', keyBytes: 897, signatureBytes: 666, verificationCpuUnits: 524288n, launchStatus: 'Reserved' }),
  7: Object.freeze({ id: 7, name: 'SLH-DSA-SHA2-128s-pure', family: 'Hash', keyBytes: 32, signatureBytes: 7856, verificationCpuUnits: 524288n, launchStatus: 'Reserved' }),
});

const U64 = (1n << 64n) - 1n;
const utf8 = new TextEncoder();
const b = (...values) => Uint8Array.of(...values);
const fail = (message) => { throw new TypeError(`SmartAccount: ${message}`); };

export function bytes(value, length, label = 'value') {
  if (!(value instanceof Uint8Array) || value.length !== length) {
    fail(`${label} must be a Uint8Array of ${length} bytes`);
  }
  return value;
}

export function u8(value, label = 'byte') {
  if (typeof value !== 'number' || !Number.isInteger(value) || value < 0 || value > 0xff) {
    fail(`${label} must be an integer in [0, 255]`);
  }
  return value;
}

export function u32(value, label = 'uint32') {
  if (typeof value !== 'number' || !Number.isInteger(value) || value < 0 || value > 0xffffffff) {
    fail(`${label} must be a UInt32 number`);
  }
  return value;
}

export function uint(value, max = U64, label = 'integer', min = 0n) {
  if (typeof value !== 'bigint' || value < min || value > max) {
    fail(`${label} must be a bigint in [${min}, ${max}]`);
  }
  return value;
}

export function toU64(value, label = 'uint64') {
  if (typeof value === 'bigint') return uint(value, U64, label, 0n);
  if (typeof value === 'number' && Number.isSafeInteger(value) && value >= 0) return BigInt(value);
  fail(`${label} must be a non-negative bigint or safe integer`);
}

export function fromHex(value, length) {
  if (typeof value !== 'string' || value.length !== length * 2 || /[^0-9a-f]/i.test(value)) {
    fail(`expected ${length} bytes of hex`);
  }
  return Uint8Array.from({ length }, (_, i) => Number.parseInt(value.slice(i * 2, i * 2 + 2), 16));
}

export function toHex(value) {
  if (!(value instanceof Uint8Array)) fail('toHex expects Uint8Array');
  return Array.from(value, (x) => x.toString(16).padStart(2, '0')).join('');
}

export function compareBytes(left, right) {
  const len = Math.min(left.length, right.length);
  for (let i = 0; i < len; i++) {
    if (left[i] !== right[i]) return left[i] - right[i];
  }
  return left.length - right.length;
}

export function hash160(value, label = 'Hash160') {
  if (!bytes(value, 20, label).some(Boolean)) fail(`${label} cannot be zero`);
  return value;
}

export function fromDisplayHash160(value) {
  if (typeof value !== 'string' || !/^0x/i.test(value)) fail('Hash160 display string requires 0x prefix');
  return fromHex(value.slice(2), 20).reverse();
}

export function toDisplayHash160(value) {
  return '0x' + toHex(Uint8Array.from(bytes(value, 20, 'Hash160')).reverse());
}

export function fromDisplayHash256(value) {
  if (typeof value !== 'string' || !/^0x/i.test(value)) fail('Hash256 display string requires 0x prefix');
  return fromHex(value.slice(2), 32).reverse();
}

export function toDisplayHash256(value) {
  return '0x' + toHex(Uint8Array.from(bytes(value, 32, 'Hash256')).reverse());
}

const CORE_BYTES = fromDisplayHash160(CORE_HASH);
const CHECKSIG_GENERIC_BYTES = fromHex(CHECKSIG_GENERIC_INTEROP, 4);
const CONTRACT_CALL_BYTES = fromHex(CONTRACT_CALL_INTEROP, 4);
const TX_DOMAIN_PREFIX = utf8.encode('NeoSA/Tx');
const ADMIN_DOMAIN_PREFIX = utf8.encode('NeoSA/Admin');
const MSG_DOMAIN_PREFIX = utf8.encode('NeoSA/Msg');
const GUARDIAN_DOMAIN_PREFIX = utf8.encode('NeoSA/Guardian');
const VERIFY_METHOD_BYTES = utf8.encode('verify');
const BOOTSTRAP_METHOD_BYTES = utf8.encode('bootstrapAccount');

const concat = (...parts) => {
  const out = new Uint8Array(parts.reduce((acc, part) => acc + part.length, 0));
  let offset = 0;
  for (const part of parts) {
    out.set(part, offset);
    offset += part.length;
  }
  return out;
};

const le32 = (n, label) => {
  const v = u32(n, label);
  return b(v & 0xff, (v >>> 8) & 0xff, (v >>> 16) & 0xff, (v >>> 24) & 0xff);
};

const be32 = (n, label) => {
  const v = u32(n, label);
  return b((v >>> 24) & 0xff, (v >>> 16) & 0xff, (v >>> 8) & 0xff, v & 0xff);
};

const le16 = (n, label) => {
  if (typeof n !== 'number' || !Number.isInteger(n) || n < 0 || n > 0xffff) fail(`${label} must fit UInt16`);
  return b(n & 0xff, (n >>> 8) & 0xff);
};

const be64 = (n, label) => {
  const v = uint(n, U64, label);
  return Uint8Array.from({ length: 8 }, (_, i) => Number((v >> BigInt((7 - i) * 8)) & 0xffn));
};

const le64 = (n, label) => {
  const v = uint(n, U64, label);
  return Uint8Array.from({ length: 8 }, (_, i) => Number((v >> BigInt(i * 8)) & 0xffn));
};

export function createSchemeRegistry(extensions = {}) {
  const merged = Object.create(null);
  for (const [k, v] of Object.entries(SCHEMES)) {
    merged[k] = v;
  }
  const entries = Array.isArray(extensions) ? extensions : Object.values(extensions ?? {});
  for (const raw of entries) {
    if (!raw || typeof raw !== 'object' || Array.isArray(raw)) {
      fail('scheme registry extension entry must be an object');
    }
    const id = u8(raw.id, 'scheme.id');
    if (id === 0) fail('scheme id 0 is invalid');
    if (id <= 7 && raw === SCHEMES[id]) continue;
    if (id === 5) {
      fail('scheme id 5 (FN-DSA-512-reserved) cannot be overridden or activated');
    }
    if (typeof raw.name !== 'string' || raw.name.length === 0) {
      fail(`scheme ${id} requires a non-empty name`);
    }
    const family = typeof raw.family === 'string' && raw.family.length > 0 ? raw.family : 'PostQuantum';
    const keyBytes = raw.keyBytes === null ? null : u32(raw.keyBytes, `scheme[${id}].keyBytes`);
    const signatureBytes = raw.signatureBytes === null ? null : u32(raw.signatureBytes, `scheme[${id}].signatureBytes`);
    if ((keyBytes === null) !== (signatureBytes === null)) {
      fail(`scheme ${id} keyBytes and signatureBytes must either both be null or both be integers`);
    }
    if (keyBytes !== null && (keyBytes < 1 || signatureBytes < 1)) {
      fail(`scheme ${id} wire sizes must be positive integers`);
    }
    const verificationCpuUnits = raw.verificationCpuUnits === null || raw.verificationCpuUnits === undefined
      ? null
      : uint(toU64(raw.verificationCpuUnits, `scheme[${id}].verificationCpuUnits`), U64, 'verificationCpuUnits', 1n);
    const launchStatus = raw.launchStatus === 'Active' ? 'Active' : 'Reserved';
    const isPostQuantum = typeof raw.isPostQuantum === 'boolean'
      ? raw.isPostQuantum
      : (family !== 'ECDSA' && family !== 'Unknown');
    if (id <= 7) {
      const base = SCHEMES[id];
      if (
        keyBytes !== base.keyBytes
        || signatureBytes !== base.signatureBytes
        || verificationCpuUnits !== base.verificationCpuUnits
        || family !== base.family
        || isPostQuantum !== (base.family !== 'ECDSA')
      ) {
        fail(`baseline scheme ${id} wire sizes, verificationCpuUnits, and family cannot be mutated`);
      }
    }
    if (launchStatus === 'Active' && (keyBytes === null || signatureBytes === null || verificationCpuUnits === null)) {
      fail(`Active scheme ${id} requires non-null keyBytes, signatureBytes, and verificationCpuUnits`);
    }
    const descriptor = {
      id,
      name: raw.name,
      family,
      isPostQuantum,
      keyBytes,
      signatureBytes,
      verificationCpuUnits,
      launchStatus,
    };
    if (raw.secretKeyBytes !== undefined && raw.secretKeyBytes !== null) {
      descriptor.secretKeyBytes = u32(raw.secretKeyBytes, `scheme[${id}].secretKeyBytes`);
    }
    if (raw.classicalSecurityBits !== undefined && raw.classicalSecurityBits !== null) {
      descriptor.classicalSecurityBits = u32(raw.classicalSecurityBits, `scheme[${id}].classicalSecurityBits`);
    }
    merged[id] = Object.freeze(descriptor);
  }
  return Object.freeze(merged);
}

export function schemeProfile(schemeId, schemes = SCHEMES) {
  const sid = u8(schemeId, 'schemeId');
  const registry = schemes ?? SCHEMES;
  const s = registry[sid] ?? SCHEMES[sid];
  if (!s) fail(`unknown signature scheme ${schemeId}`);
  return s;
}

// The tag is already the first byte of both tracks' key commitment preimage.
// This codec is structural. Network status and key validity are separate checks.
function taggedKeySize(schemeId, schemes) {
  const scheme = schemeProfile(schemeId, schemes);
  if (scheme.keyBytes === null) fail(`scheme ${schemeId} (${scheme.name}) cannot derive a keyHash`);
  return scheme.keyBytes;
}

export function encodeTaggedPublicKey(schemeId, publicKey, options = {}) {
  const size = taggedKeySize(schemeId, options.schemes);
  return concat(b(schemeId), bytes(publicKey, size, `scheme ${schemeId} publicKey`));
}

function checkTaggedPublicKey(tagged, schemes) {
  if (!(tagged instanceof Uint8Array) || !tagged.length) fail('missing tagged public key');
  bytes(tagged, 1 + taggedKeySize(tagged[0], schemes), 'tagged public key');
}

export function decodeTaggedPublicKey(tagged, options = {}) {
  checkTaggedPublicKey(tagged, options.schemes);
  return Object.freeze({ schemeId: tagged[0], publicKey: Uint8Array.from(tagged.subarray(1)) });
}

export const ORIGIN_SCHEME_ID = 4;

export function isPostQuantumScheme(schemeId, schemes = SCHEMES) {
  const sid = Number(schemeId);
  if (sid === 5) return false;
  const registry = schemes ?? SCHEMES;
  const s = registry[sid] ?? SCHEMES[sid];
  if (!s) return false;
  if (typeof s.isPostQuantum === 'boolean') return s.isPostQuantum;
  return s.family !== 'ECDSA';
}

const P256_ORDER = 0xffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551n;
const SECP256K1_ORDER = 0xfffffffffffffffffffffffffffffffebaaedce6af48a03bbfd25e8cd0364141n;
const VM_INT_MIN = -(1n << 255n);
const VM_INT_MAX = (1n << 255n) - 1n;

export function normalizeLowSEcdsa(schemeId, signature) {
  if (schemeId !== 1 && schemeId !== 2) fail('normalizeLowSEcdsa supports only ECDSA schemes 1 (secp256r1) and 2 (secp256k1)');
  bytes(signature, 64, 'ECDSA signature');
  const order = schemeId === 1 ? P256_ORDER : SECP256K1_ORDER;
  let r = 0n;
  let s = 0n;
  for (let i = 0; i < 32; i++) {
    r = (r << 8n) | BigInt(signature[i]);
    s = (s << 8n) | BigInt(signature[32 + i]);
  }
  if (r <= 0n || r >= order || s <= 0n || s >= order) {
    fail('ECDSA signature r and s must be in [1, n - 1]');
  }
  if (s <= (order >> 1n)) return Uint8Array.from(signature);
  let lowS = order - s;
  const out = Uint8Array.from(signature);
  for (let i = 63; i >= 32; i--) {
    out[i] = Number(lowS & 0xffn);
    lowS >>= 8n;
  }
  return out;
}

export function pushSmallInt(value) {
  if (typeof value !== 'number' || !Number.isInteger(value) || value < 0 || value > 16) {
    fail('pushSmallInt supports integers in [0, 16]');
  }
  return b(0x10 + value);
}

/** Minimal canonical positive integer push for schemeId in 1..255 (`PUSH1..16`, `PUSHINT8`, `PUSHINT16`). */
export function pushSchemeId(schemeId) {
  const sid = u8(schemeId, 'schemeId');
  if (sid === 0 || sid === 5) fail(`schemeId ${sid} is invalid or prohibited`);
  if (sid <= 16) return b(0x10 + sid);
  if (sid <= 127) return b(0x00, sid);
  return b(0x01, sid, 0x00);
}

export function pushInt(value) {
  let n;
  if (typeof value === 'bigint') {
    n = value;
  } else if (typeof value === 'number' && Number.isSafeInteger(value)) {
    n = BigInt(value);
  } else {
    fail('pushInt expects a bigint or safe integer');
  }
  if (n < VM_INT_MIN || n > VM_INT_MAX) fail('pushInt integer exceeds 256-bit NeoVM signed bounds');
  if (n === -1n) return b(0x0f); // PUSHM1
  if (n >= 0n && n <= 16n) return b(0x10 + Number(n)); // PUSH0..PUSH16
  const widths = [1, 2, 4, 8, 16, 32];
  for (let opcode = 0; opcode < widths.length; opcode++) {
    const byteLen = widths[opcode];
    const bits = BigInt(byteLen * 8);
    const min = -(1n << (bits - 1n));
    const max = (1n << (bits - 1n)) - 1n;
    if (n >= min && n <= max) {
      let twos = n < 0n ? (1n << bits) + n : n;
      const out = new Uint8Array(1 + byteLen);
      out[0] = opcode; // PUSHINT8..PUSHINT256 (0x00..0x05)
      for (let i = 1; i <= byteLen; i++) {
        out[i] = Number(twos & 0xffn);
        twos >>= 8n;
      }
      return out;
    }
  }
  fail('pushInt failed to encode integer');
}

function pushHeaderLength(size) {
  return size <= 0xff ? 2 : size <= 0xffff ? 3 : 5;
}

function pushEncodedLength(size) {
  return pushHeaderLength(size) + size;
}

// Write a minimal NeoVM PUSHDATA directly into an exactly sized output.
// Each payload is copied once. Header width includes the opcode byte.
function writePush(output, offset, data) {
  const size = data.length;
  const width = pushHeaderLength(size);
  output[offset] = width === 2 ? 0x0c : width === 3 ? 0x0d : 0x0e;
  for (let i = 1; i < width; i++) output[offset + i] = size >>> (8 * (i - 1));
  output.set(data, offset + width);
  return offset + width + size;
}

export function pushBytes(data) {
  if (!(data instanceof Uint8Array)) fail('pushBytes expects Uint8Array');
  const output = new Uint8Array(pushEncodedLength(u32(data.length, 'PUSHDATA length')));
  writePush(output, 0, data);
  return output;
}

// ============================================================================
// Track A (Native Unified Witness) & Track B (SmartAccount Proxy) Wire Builders
// ============================================================================

export function nativeUnifiedScript(commitment32) {
  return concat(pushBytes(bytes(commitment32, 32, 'commitment')), b(0x41), CHECKSIG_GENERIC_BYTES);
}

function unifiedInvocationLength(schemePush, keyBytes, signatureBytes) {
  return schemePush.length + pushEncodedLength(keyBytes) + pushEncodedLength(signatureBytes);
}

export function nativeUnifiedInvocation(schemeId, publicKey, signature, options = {}) {
  const scheme = schemeProfile(schemeId, options?.schemes);
  if (scheme.keyBytes === null || scheme.signatureBytes === null) {
    fail(`scheme ${schemeId} (${scheme.name}) has no concrete key/signature wire sizes`);
  }
  bytes(publicKey, scheme.keyBytes, `scheme ${schemeId} publicKey`);
  bytes(signature, scheme.signatureBytes, `scheme ${schemeId} signature`);
  const schemePush = pushSchemeId(schemeId);
  const size = unifiedInvocationLength(schemePush, publicKey.length, signature.length);
  if (size > WITNESS_INVOCATION_MAX_BYTES) {
    fail(`native unified invocation exceeds ${WITNESS_INVOCATION_MAX_BYTES} B limit`);
  }
  const script = new Uint8Array(size);
  script.set(schemePush);
  const signatureOffset = writePush(script, schemePush.length, publicKey);
  writePush(script, signatureOffset, signature);
  return script;
}

export function proxyScript(accountId) {
  hash160(accountId, 'accountId');
  return concat(
    pushBytes(accountId),
    pushSmallInt(2),
    b(0xc0), // PACK [accountId, proofBlob]
    pushSmallInt(5), // CallFlags.ReadOnly
    pushBytes(VERIFY_METHOD_BYTES),
    pushBytes(CORE_BYTES),
    b(0x41),
    CONTRACT_CALL_BYTES,
  );
}

export function bootstrapPrefixScript(accountId, trailingScript = new Uint8Array()) {
  hash160(accountId, 'accountId');
  if (!(trailingScript instanceof Uint8Array)) fail('trailingScript must be Uint8Array');
  return concat(
    pushBytes(accountId),
    pushSmallInt(1),
    b(0xc0), // PACK [accountId]
    pushSmallInt(15), // CallFlags.All
    pushBytes(BOOTSTRAP_METHOD_BYTES),
    pushBytes(CORE_BYTES),
    b(0x41),
    CONTRACT_CALL_BYTES,
    trailingScript,
  );
}

// A native registerKey call leaves exactly one ByteArray on the NeoVM stack.
// Keep its bytes private so caller mutations cannot alter a prepared argument.
class KeyRegistration {
  #script;
  constructor(schemeId, publicKey, options) {
    this.#script = registerKeyScript(schemeId, publicKey, b(), options);
    this.schemeId = schemeId;
    Object.freeze(this);
  }

  static encode(value) {
    return value.#script.slice();
  }
}

export function keyFromRegistration(schemeId, publicKey, options = {}) {
  return new KeyRegistration(schemeId, publicKey, options);
}

function keyArgument(value, label, schemeId) {
  if (!(value instanceof KeyRegistration)) return bytes(value, 32, label);
  if (schemeId !== undefined && value.schemeId !== schemeId) fail('registration scheme does not match rotation');
  return value;
}

function encodeVmArg(arg, depth = 0) {
  if (depth > 8) fail('contractCallScript argument nesting exceeds limit');
  if (arg === null) return b(0x0b); // PUSHNULL
  if (typeof arg === 'boolean') return b(arg ? 0x08 : 0x09); // PUSHT / PUSHF
  if (typeof arg === 'bigint' || typeof arg === 'number') return pushInt(arg);
  if (typeof arg === 'string') return pushBytes(utf8.encode(arg));
  if (arg instanceof Uint8Array) return pushBytes(arg);
  if (arg instanceof KeyRegistration) return KeyRegistration.encode(arg);
  if (Array.isArray(arg)) {
    if (arg.length === 0) return b(0xc2); // NEWARRAY0
    const parts = [];
    for (let i = arg.length - 1; i >= 0; i--) {
      parts.push(encodeVmArg(arg[i], depth + 1));
    }
    parts.push(pushInt(arg.length), b(0xc0)); // PACK
    return concat(...parts);
  }
  fail(`unsupported contractCallScript argument type ${typeof arg}`);
}

function sortRosterCanonical(thresholdM, members, maxCount, label) {
  const m = u8(thresholdM, `${label}ThresholdM`);
  if (!Array.isArray(members)) fail(`${label}s must be an Array`);
  if (m === 0) {
    if (members.length !== 0) fail(`disable ${label} proposal (M=0) requires an empty ${label} array`);
    return [];
  }
  if (m < 1 || m > maxCount || members.length < m || members.length > maxCount) {
    fail(`${label} requires 1 <= M <= N <= ${maxCount}`);
  }
  const list = members.map((item, idx) => Uint8Array.from(bytes(item, 32, `${label}[${idx}]`)));
  list.sort(compareBytes);
  for (let i = 1; i < list.length; i++) {
    if (compareBytes(list[i - 1], list[i]) === 0) fail(`duplicate ${label} keyHash`);
  }
  return list;
}

// Snapshot the same payment intent before either planning or reading a receipt.
export function normalizeGasPayment({ initialPublicKey, accountId, openIfMissing, recipient, amount, script }) {
  if (script !== undefined) fail('GAS payment cannot include a custom script');
  if ((initialPublicKey === undefined) === (accountId === undefined))
    fail('supply exactly one of initialPublicKey or accountId');
  if (openIfMissing !== undefined && accountId === undefined) fail('openIfMissing requires accountId');
  return {
    initialPublicKey,
    openIfMissing,
    accountId: accountId === undefined ? undefined : Uint8Array.from(hash160(accountId, 'accountId')),
    recipient: Uint8Array.from(hash160(recipient, 'recipient')),
    amount: uint(amount, VM_INT_MAX, 'amount', 1n),
  };
}

const MAX_TX_FEE = (1n << 63n) - 1n;
function checkGasBudget(amount, { balance, systemFee, networkFee, maxFee }) {
  const totalFee = uint(systemFee, MAX_TX_FEE, 'systemFee', 1n) + uint(networkFee, MAX_TX_FEE, 'networkFee', 1n);
  if (totalFee > uint(maxFee, MAX_TX_FEE, 'maxFee', 1n)) fail('combined fees exceed maxFee');
  const totalDebit = amount + totalFee;
  if (totalDebit > uint(balance, VM_INT_MAX, 'balance')) fail('insufficient GAS for payment and fees');
  return Object.freeze({ totalFee, totalDebit, remaining: balance - totalDebit });
}

export function contractCallScript(contractHash, method, args = [], callFlags = 15, trailingScript = new Uint8Array()) {
  const target = typeof contractHash === 'string'
    ? hash160(fromDisplayHash160(contractHash), 'contractHash')
    : hash160(contractHash, 'contractHash');
  if (typeof method !== 'string' || method.length === 0 || method.startsWith('_')) {
    fail('contractCallScript method must be a non-empty string not starting with "_"');
  }
  if (!Array.isArray(args)) fail('contractCallScript args must be an Array');
  if (typeof callFlags !== 'number' || !Number.isInteger(callFlags) || callFlags < 0 || callFlags > 15) {
    fail('contractCallScript callFlags must be an integer in [0, 15]');
  }
  if (!(trailingScript instanceof Uint8Array)) fail('trailingScript must be Uint8Array');
  const argPack = args.length === 0
    ? b(0xc2) // NEWARRAY0
    : concat(...args.slice().reverse().map((item) => encodeVmArg(item, 0)), pushInt(args.length), b(0xc0));
  return concat(
    argPack,
    pushInt(callFlags),
    pushBytes(utf8.encode(method)),
    pushBytes(target),
    b(0x41),
    CONTRACT_CALL_BYTES,
    trailingScript,
  );
}

/**
 * Compiles a list of Neo N3 contract calls into one atomic NeoVM Transaction.Script,
 * optionally prefixed by `bootstrapAccountId` for 1-transaction onboarding + execution
 * and emitting `OpCode.DROP` (`0x45`) after calls flagged with `dropResult` / `options.dropResults`.
 */
export function batchContractCallsScript(calls, options = {}) {
  if (!Array.isArray(calls)) fail('batchContractCallsScript calls must be an array');
  if (calls.length === 0 && !options?.bootstrapAccountId) {
    fail('batchContractCallsScript requires at least one call or options.bootstrapAccountId');
  }
  const chunks = [];
  for (let i = 0; i < calls.length; i++) {
    const c = calls[i];
    if (!c || typeof c !== 'object') fail(`batchContractCallsScript calls[${i}] must be an object`);
    const drop = c.dropResult === true || (options?.dropResults === true && c.dropResult !== false);
    chunks.push(contractCallScript(
      c.contractHash,
      c.method,
      c.args ?? [],
      c.callFlags ?? 15,
      drop ? b(0x45) : new Uint8Array(),
    ));
  }
  if (options?.trailingScript !== undefined) {
    if (!(options.trailingScript instanceof Uint8Array)) fail('options.trailingScript must be Uint8Array');
    chunks.push(options.trailingScript);
  }
  const body = chunks.length === 0 ? new Uint8Array() : concat(...chunks);
  let out = body;
  if (options?.bootstrapAccountId !== undefined && options?.bootstrapAccountId !== null) {
    const acc = options.bootstrapAccountId instanceof Uint8Array
      ? hash160(options.bootstrapAccountId, 'bootstrapAccountId')
      : hash160(fromDisplayHash160(options.bootstrapAccountId), 'bootstrapAccountId');
    out = bootstrapPrefixScript(acc, body);
  }
  const maxScriptBytes = options?.maxScriptBytes === undefined
    ? TRANSACTION_MAX_BYTES
    : Number(uint(options.maxScriptBytes, BigInt(TRANSACTION_MAX_BYTES), 'maxScriptBytes', 1n));
  if (out.length === 0 || out.length > maxScriptBytes) {
    fail(`batched Transaction.Script length (${out.length} B) must be within 1..${maxScriptBytes} bytes`);
  }
  return out;
}

export function registerKeyScript(schemeId, publicKey, trailingScript = new Uint8Array(), options = {}) {
  const scheme = schemeProfile(schemeId, options?.schemes);
  if (scheme.keyBytes === null) fail(`scheme ${schemeId} (${scheme.name}) cannot be registered`);
  return contractCallScript(CORE_BYTES, 'registerKey', [u8(schemeId, 'schemeId'), bytes(publicKey, scheme.keyBytes, 'publicKey')], 15, trailingScript);
}

function normalizeAdminAuthProof(authProof = new Uint8Array(), label = 'authProof') {
  if (!(authProof instanceof Uint8Array)) fail(`${label} must be a Uint8Array`);
  if (authProof.length === 0) return authProof;
  const tag = authProof[0];
  if (tag === PROOF_TAG_SINGLE) {
    if (authProof.length < 2) fail(`${label} with tag 0x00 must be at least 2 bytes`);
    return authProof;
  }
  if (tag === PROOF_TAG_THRESHOLD) {
    if (authProof.length < 4) fail(`${label} with tag 0x02 must be at least 4 bytes`);
    return authProof;
  }
  fail(`${label} must be empty (Witness-First self-auth) or carry master proof tag 0x00 or 0x02`);
}

export function rotateCustodyScript(accountId, newSchemeId, newKeyHash32, expiryBlock, oldAuth = new Uint8Array(), newSig, trailingScript = new Uint8Array(), options = {}) {
  const scheme = schemeProfile(newSchemeId, options?.schemes);
  if (scheme.signatureBytes === null) fail(`scheme ${newSchemeId} (${scheme.name}) cannot sign`);
  const normalizedAuth = normalizeAdminAuthProof(oldAuth, 'oldAuth');
  return contractCallScript(
    CORE_BYTES,
    'rotateCustody',
    [
      hash160(accountId, 'accountId'),
      u8(newSchemeId, 'newSchemeId'),
      keyArgument(newKeyHash32, 'newKeyHash', newSchemeId),
      u32(expiryBlock, 'expiryBlock'),
      normalizedAuth,
      bytes(newSig, scheme.signatureBytes, 'newSig'),
    ],
    15,
    trailingScript,
  );
}

export function proposeThresholdScript(accountId, expiryBlock, thresholdM, members, authProof = new Uint8Array(), trailingScript = new Uint8Array()) {
  const normalizedAuth = normalizeAdminAuthProof(authProof, 'authProof');
  const sorted = sortRosterCanonical(thresholdM, members, THRESHOLD_ROSTER_MAX, 'member');
  return contractCallScript(
    CORE_BYTES,
    'proposeThreshold',
    [hash160(accountId, 'accountId'), u32(expiryBlock, 'expiryBlock'), u8(thresholdM, 'thresholdM'), sorted, normalizedAuth],
    15,
    trailingScript,
  );
}

export function applyThresholdScript(accountId, trailingScript = new Uint8Array()) {
  return contractCallScript(CORE_BYTES, 'applyThreshold', [hash160(accountId, 'accountId')], 15, trailingScript);
}

export function cancelThresholdScript(accountId, rid32, authProof = new Uint8Array(), trailingScript = new Uint8Array()) {
  const normalizedAuth = normalizeAdminAuthProof(authProof, 'authProof');
  return contractCallScript(CORE_BYTES, 'cancelThreshold', [hash160(accountId, 'accountId'), bytes(rid32, 32, 'rid'), normalizedAuth], 15, trailingScript);
}

export function grantSessionKeyScript(
  accountId,
  sessionKeyHash32,
  scopeMode,
  allowedContract,
  validUntilBlock,
  maxFeePerTx,
  expiryBlock,
  authProof = new Uint8Array(),
  trailingScript = new Uint8Array(),
) {
  if (scopeMode !== SESSION_SCOPE_DIRECT_CONTRACT && scopeMode !== SESSION_SCOPE_CALLED_BY_GUARD) {
    fail('scopeMode must be 1 (DirectContract) or 2 (CalledByGuard)');
  }
  const target = typeof allowedContract === 'string'
    ? hash160(fromDisplayHash160(allowedContract), 'allowedContract')
    : hash160(allowedContract, 'allowedContract');
  if (compareBytes(target, CORE_BYTES) === 0) fail('allowedContract MUST NOT equal SmartAccount core');
  const normalizedAuth = normalizeAdminAuthProof(authProof, 'authProof');
  const validUntil = u32(validUntilBlock, 'validUntilBlock');
  if (validUntil < 1) fail('validUntilBlock must be >= 1');
  const feeCap = uint(toU64(maxFeePerTx, 'maxFeePerTx'), 0x7fffffffffffffffn, 'maxFeePerTx', 1n);
  return contractCallScript(
    CORE_BYTES,
    'grantSessionKey',
    [
      hash160(accountId, 'accountId'),
      keyArgument(sessionKeyHash32, 'sessionKeyHash'),
      u8(scopeMode, 'scopeMode'),
      target,
      validUntil,
      feeCap,
      u32(expiryBlock, 'expiryBlock'),
      normalizedAuth,
    ],
    15,
    trailingScript,
  );
}

export function revokeSessionKeyScript(accountId, sessionKeyHash32, expiryBlock, authProof = new Uint8Array(), trailingScript = new Uint8Array()) {
  const normalizedAuth = normalizeAdminAuthProof(authProof, 'authProof');
  return contractCallScript(
    CORE_BYTES,
    'revokeSessionKey',
    [hash160(accountId, 'accountId'), bytes(sessionKeyHash32, 32, 'sessionKeyHash'), u32(expiryBlock, 'expiryBlock'), normalizedAuth],
    15,
    trailingScript,
  );
}

export function revokeAllSessionsScript(accountId, expiryBlock, authProof = new Uint8Array(), trailingScript = new Uint8Array()) {
  const normalizedAuth = normalizeAdminAuthProof(authProof, 'authProof');
  return contractCallScript(
    CORE_BYTES,
    'revokeAllSessions',
    [hash160(accountId, 'accountId'), u32(expiryBlock, 'expiryBlock'), normalizedAuth],
    15,
    trailingScript,
  );
}

export function setGuardiansScript(accountId, expiryBlock, guardianThresholdM, guardians, authProof = new Uint8Array(), trailingScript = new Uint8Array()) {
  const normalizedAuth = normalizeAdminAuthProof(authProof, 'authProof');
  const sorted = sortRosterCanonical(guardianThresholdM, guardians, GUARDIAN_ROSTER_MAX, 'guardian');
  return contractCallScript(
    CORE_BYTES,
    'setGuardians',
    [hash160(accountId, 'accountId'), u32(expiryBlock, 'expiryBlock'), u8(guardianThresholdM, 'guardianThresholdM'), sorted, normalizedAuth],
    15,
    trailingScript,
  );
}

export function initiateRecoveryScript(accountId, newSchemeId, newKeyHash32, expiryBlock, guardianProof, trailingScript = new Uint8Array(), options = {}) {
  const scheme = schemeProfile(newSchemeId, options?.schemes);
  if (scheme.keyBytes === null) fail(`scheme ${newSchemeId} (${scheme.name}) cannot be a recovery target`);
  if (!(guardianProof instanceof Uint8Array) || guardianProof.length < 4 || guardianProof[0] !== PROOF_TAG_THRESHOLD) {
    fail('guardianProof must be tag 0x02 threshold proof (>= 4 bytes)');
  }
  return contractCallScript(
    CORE_BYTES,
    'initiateRecovery',
    [hash160(accountId, 'accountId'), u8(newSchemeId, 'newSchemeId'), bytes(newKeyHash32, 32, 'newKeyHash'), u32(expiryBlock, 'expiryBlock'), guardianProof],
    15,
    trailingScript,
  );
}

export function cancelRecoveryScript(accountId, rid32, authProof = new Uint8Array(), trailingScript = new Uint8Array()) {
  const normalizedAuth = normalizeAdminAuthProof(authProof, 'authProof');
  return contractCallScript(CORE_BYTES, 'cancelRecovery', [hash160(accountId, 'accountId'), bytes(rid32, 32, 'rid'), normalizedAuth], 15, trailingScript);
}

export function finalizeRecoveryScript(accountId, trailingScript = new Uint8Array()) {
  return contractCallScript(CORE_BYTES, 'finalizeRecovery', [hash160(accountId, 'accountId')], 15, trailingScript);
}

export function verifyByKeyHashScript({ messageHash, keyHash, signature, trailingScript = new Uint8Array() }) {
  const msg = bytes(messageHash, 32, 'messageHash');
  const kh = bytes(keyHash, 32, 'keyHash');
  if (!(signature instanceof Uint8Array) || signature.length === 0) fail('signature must be non-empty bytes');
  return contractCallScript(
    fromDisplayHash160(CRYPTOLIB_HASH),
    'verifyByKeyHash',
    [msg, kh, signature],
    5,
    trailingScript,
  );
}

export function buildSingleProof(signature, schemeId, options = {}) {
  if (!(signature instanceof Uint8Array) || signature.length === 0) fail('signature must be non-empty bytes');
  if (schemeId !== undefined) {
    const scheme = schemeProfile(schemeId, options?.schemes);
    if (scheme.signatureBytes === null) fail(`scheme ${schemeId} cannot sign`);
    bytes(signature, scheme.signatureBytes, `scheme ${schemeId} signature`);
  }
  return concat(b(PROOF_TAG_SINGLE), signature);
}

export function buildBootstrapProof(schemeId, publicKey, signature, options = {}) {
  const scheme = schemeProfile(schemeId, options?.schemes);
  if (scheme.keyBytes === null || scheme.signatureBytes === null) {
    fail(`scheme ${schemeId} (${scheme.name}) cannot be used for bootstrap`);
  }
  bytes(publicKey, scheme.keyBytes, `scheme ${schemeId} publicKey`);
  bytes(signature, scheme.signatureBytes, `scheme ${schemeId} signature`);
  return concat(b(PROOF_TAG_BOOTSTRAP, schemeId), publicKey, signature);
}

function checkInvocationSize(proofBytes) {
  if (pushEncodedLength(proofBytes) > WITNESS_INVOCATION_MAX_BYTES) {
    fail(`SmartAccount InvocationScript exceeds ${WITNESS_INVOCATION_MAX_BYTES} B limit`);
  }
}

function boundedProof(...parts) {
  checkInvocationSize(parts.reduce((total, part) => total + part.length, 0));
  return concat(...parts);
}

export function buildThresholdProof(entries, rosterOrOptions) {
  const roster = Array.isArray(rosterOrOptions) ? rosterOrOptions : rosterOrOptions?.roster;
  const schemes = Array.isArray(rosterOrOptions) ? undefined : rosterOrOptions?.schemes;
  if (!Array.isArray(roster) || roster.length < 1 || roster.length > THRESHOLD_ROSTER_MAX) {
    fail(`threshold proof requires a sorted committed roster of 1..${THRESHOLD_ROSTER_MAX} keyHashes`);
  }
  const normalizedRoster = roster.map((kh, idx) => bytes(kh, 32, `roster[${idx}]`));
  for (let i = 1; i < normalizedRoster.length; i++) {
    if (compareBytes(normalizedRoster[i - 1], normalizedRoster[i]) >= 0) {
      fail('roster members must be strictly ascending 32-byte keyHashes');
    }
  }
  if (!Array.isArray(entries) || entries.length < 1 || entries.length > normalizedRoster.length) {
    fail(`threshold proof requires 1..${normalizedRoster.length} signer entries`);
  }

  let mask = 0;
  const sigByBit = new Map();
  for (let idx = 0; idx < entries.length; idx++) {
    const entry = entries[idx];
    const keyHash = bytes(entry?.keyHash, 32, `entries[${idx}].keyHash`);
    const sig = entry?.signature;
    if (!(sig instanceof Uint8Array) || sig.length === 0) {
      fail(`entries[${idx}].signature must be non-empty bytes`);
    }
    if (entry?.schemeId !== undefined) {
      const scheme = schemeProfile(entry.schemeId, schemes);
      if (scheme.signatureBytes !== null) bytes(sig, scheme.signatureBytes, `entries[${idx}].signature`);
    }
    const bit = normalizedRoster.findIndex((member) => compareBytes(member, keyHash) === 0);
    if (bit < 0) fail(`signer keyHash ${toHex(keyHash)} is not in committed roster`);
    if ((mask & (1 << bit)) !== 0) fail('duplicate signer keyHash in threshold proof');
    mask |= 1 << bit;
    sigByBit.set(bit, sig);
  }

  const parts = [b(PROOF_TAG_THRESHOLD), le16(mask, 'signerMask')];
  for (let bit = 0; bit < normalizedRoster.length; bit++) {
    if ((mask & (1 << bit)) !== 0) parts.push(sigByBit.get(bit));
  }
  return boundedProof(...parts);
}

export function buildSessionProof(sessionKeyHash, signature, schemeId, options = {}) {
  const kh = bytes(sessionKeyHash, 32, 'sessionKeyHash');
  if (!(signature instanceof Uint8Array) || signature.length === 0) fail('signature must be non-empty bytes');
  if (schemeId !== undefined) {
    const scheme = schemeProfile(schemeId, options?.schemes);
    if (scheme.signatureBytes === null) fail(`scheme ${schemeId} cannot sign`);
    bytes(signature, scheme.signatureBytes, `scheme ${schemeId} signature`);
  }
  return boundedProof(b(PROOF_TAG_SESSION), kh, signature);
}

export function parseSingleProof(blob, expectedSigBytes) {
  if (!(blob instanceof Uint8Array) || blob.length < 2 || blob[0] !== PROOF_TAG_SINGLE) {
    fail('invalid single-key proofBlob');
  }
  const signature = blob.subarray(1);
  if (expectedSigBytes !== undefined && signature.length !== expectedSigBytes) {
    fail(`single-key proof signature length ${signature.length} !== expected ${expectedSigBytes}`);
  }
  return { tag: PROOF_TAG_SINGLE, signature };
}

export function parseBootstrapProof(blob, options = {}) {
  if (!(blob instanceof Uint8Array) || blob.length < 3 || blob[0] !== PROOF_TAG_BOOTSTRAP) {
    fail('invalid bootstrap proofBlob');
  }
  const schemeId = blob[1];
  const scheme = schemeProfile(schemeId, options?.schemes);
  if (scheme.keyBytes === null || scheme.signatureBytes === null) {
    fail(`scheme ${schemeId} has no concrete bootstrap sizes`);
  }
  const expected = 2 + scheme.keyBytes + scheme.signatureBytes;
  if (blob.length !== expected) {
    fail(`bootstrap proof length ${blob.length} !== expected ${expected}`);
  }
  return {
    tag: PROOF_TAG_BOOTSTRAP,
    schemeId,
    publicKey: blob.subarray(2, 2 + scheme.keyBytes),
    signature: blob.subarray(2 + scheme.keyBytes),
  };
}

export function parseThresholdProof(blob, roster, rosterSchemesByKeyHash, options = {}) {
  if (!(blob instanceof Uint8Array) || blob.length < 3 || blob[0] !== PROOF_TAG_THRESHOLD) {
    fail('invalid threshold proofBlob');
  }
  if (!Array.isArray(roster) || roster.length < 1 || roster.length > THRESHOLD_ROSTER_MAX) {
    fail(`parseThresholdProof requires a sorted committed roster of 1..${THRESHOLD_ROSTER_MAX} members`);
  }
  const mask = blob[1] | (blob[2] << 8);
  const allowedMask = (1 << roster.length) - 1;
  if (mask === 0 || (mask & ~allowedMask) !== 0) {
    fail('invalid threshold signerMask');
  }

  let offset = 3;
  let prevKh = null;
  const entries = [];
  for (let i = 0; i < roster.length; i++) {
    const rawMember = roster[i];
    const keyHash = rawMember instanceof Uint8Array
      ? bytes(rawMember, 32, `roster[${i}]`)
      : bytes(rawMember?.keyHash, 32, `roster[${i}].keyHash`);
    if (prevKh && compareBytes(prevKh, keyHash) >= 0) {
      fail('roster keyHashes must be strictly ascending');
    }
    prevKh = keyHash;
    if ((mask & (1 << i)) === 0) continue;

    const schemeId = rawMember instanceof Uint8Array
      ? (typeof rosterSchemesByKeyHash === 'function'
        ? rosterSchemesByKeyHash(keyHash)
        : rosterSchemesByKeyHash?.get?.(toHex(keyHash)) ?? rosterSchemesByKeyHash?.[toHex(keyHash)])
      : rawMember?.schemeId;
    if (schemeId === undefined) fail(`unknown roster member keyHash ${toHex(keyHash)}`);
    const scheme = schemeProfile(schemeId, options?.schemes);
    if (scheme.signatureBytes === null) fail(`member scheme ${schemeId} cannot sign`);
    if (offset + scheme.signatureBytes > blob.length) fail('truncated threshold signature');
    const signature = blob.subarray(offset, offset + scheme.signatureBytes);
    offset += scheme.signatureBytes;
    entries.push({ bitIndex: i, keyHash, schemeId, signature });
  }
  if (offset !== blob.length) fail('unexpected trailing bytes in threshold proofBlob');
  return { tag: PROOF_TAG_THRESHOLD, signerMask: mask, count: entries.length, entries };
}

export function parseSessionProof(blob, expectedSigBytes) {
  if (!(blob instanceof Uint8Array) || blob.length <= 1 + 32 || blob[0] !== PROOF_TAG_SESSION) {
    fail('invalid session proofBlob');
  }
  const sessionKeyHash = blob.subarray(1, 33);
  const signature = blob.subarray(33);
  if (expectedSigBytes !== undefined && signature.length !== expectedSigBytes) {
    fail(`session proof signature length ${signature.length} !== expected ${expectedSigBytes}`);
  }
  return { tag: PROOF_TAG_SESSION, sessionKeyHash, signature };
}

const HASH256_SHA_ZERO_PAD = null;

function memberKeyHashWithOptionalSha(schemeId, publicKey, explicitKeyHash, sha256Fn, schemes) {
  const scheme = schemeProfile(schemeId, schemes);
  if (scheme.keyBytes === null || scheme.signatureBytes === null) {
    fail(`scheme ${schemeId} (${scheme.name}) cannot participate in threshold genesis`);
  }
  bytes(publicKey, scheme.keyBytes, `scheme ${schemeId} publicKey`);
  if (explicitKeyHash !== undefined && explicitKeyHash !== null) {
    return bytes(explicitKeyHash, 32, 'member.keyHash');
  }
  if (typeof sha256Fn === 'function') {
    return Uint8Array.from(sha256Fn(concat(b(u8(schemeId, 'schemeId')), publicKey)));
  }
  return null;
}

export function buildThresholdBootstrapProof({ thresholdM, members }, options = {}) {
  if (!Array.isArray(members)) fail('members must be an Array');
  const n = members.length;
  const m = u8(thresholdM, 'thresholdM');
  if (m < 1 || n < m || n > THRESHOLD_ROSTER_MAX) {
    fail(`threshold genesis requires 1 <= M <= N <= ${THRESHOLD_ROSTER_MAX}`);
  }
  const registry = options?.schemes ?? SCHEMES;
  const normalized = members.map((item, idx) => {
    const sid = u8(item?.schemeId, `members[${idx}].schemeId`);
    const scheme = schemeProfile(sid, registry);
    if (scheme.keyBytes === null || scheme.signatureBytes === null) {
      fail(`scheme ${sid} (${scheme.name}) cannot sign in threshold genesis`);
    }
    const pk = bytes(item?.publicKey, scheme.keyBytes, `members[${idx}].publicKey`);
    const sig = item?.signature !== undefined && item?.signature !== null
      ? bytes(item.signature, scheme.signatureBytes, `members[${idx}].signature`)
      : null;
    const kh = memberKeyHashWithOptionalSha(sid, pk, item?.keyHash, options?.sha256, registry);
    return { schemeId: sid, publicKey: pk, signature: sig, keyHash: kh, origIndex: idx };
  });

  if (normalized.every((x) => x.keyHash !== null)) {
    normalized.sort((a, bItem) => compareBytes(a.keyHash, bItem.keyHash));
    for (let i = 1; i < normalized.length; i++) {
      if (compareBytes(normalized[i - 1].keyHash, normalized[i].keyHash) === 0) {
        fail('duplicate member keyHash in threshold genesis');
      }
    }
  }

  let signerMask = 0;
  const keyParts = [];
  const sigParts = [];
  let sigCount = 0;
  for (let i = 0; i < normalized.length; i++) {
    const item = normalized[i];
    keyParts.push(b(item.schemeId), item.publicKey);
    if (item.signature !== null) {
      signerMask |= 1 << i;
      sigParts.push(item.signature);
      sigCount++;
    }
  }
  if (sigCount !== m) {
    fail(`threshold genesis requires exactly M=${m} signatures (got ${sigCount})`);
  }
  return boundedProof(b(PROOF_TAG_BOOTSTRAP_THRESHOLD, m, n), ...keyParts, le16(signerMask, 'signerMask'), ...sigParts);
}

export function parseThresholdBootstrapProof(blob, options = {}) {
  if (!(blob instanceof Uint8Array) || blob.length < 6 || blob[0] !== PROOF_TAG_BOOTSTRAP_THRESHOLD) {
    fail('invalid threshold genesis proofBlob');
  }
  const thresholdM = blob[1];
  const rosterCount = blob[2];
  if (thresholdM < 1 || rosterCount < thresholdM || rosterCount > THRESHOLD_ROSTER_MAX) {
    fail(`invalid threshold genesis dimensions M=${thresholdM}, N=${rosterCount}`);
  }
  const registry = options?.schemes ?? SCHEMES;
  let offset = 3;
  const members = [];
  let prevKh = null;
  for (let i = 0; i < rosterCount; i++) {
    if (offset >= blob.length) fail('truncated threshold genesis member entry');
    const schemeId = blob[offset++];
    const scheme = schemeProfile(schemeId, registry);
    if (scheme.keyBytes === null || scheme.signatureBytes === null) {
      fail(`scheme ${schemeId} (${scheme.name}) invalid in threshold genesis`);
    }
    if (offset + scheme.keyBytes > blob.length) fail('truncated threshold genesis public key');
    const publicKey = blob.subarray(offset, offset + scheme.keyBytes);
    offset += scheme.keyBytes;
    const keyHashBytes = typeof options?.sha256 === 'function'
      ? Uint8Array.from(options.sha256(concat(b(schemeId), publicKey)))
      : null;
    if (keyHashBytes && prevKh && compareBytes(prevKh, keyHashBytes) >= 0) {
      fail('threshold genesis members must be strictly sorted by keyHash');
    }
    prevKh = keyHashBytes;
    members.push({ index: i, schemeId, publicKey, signatureBytes: scheme.signatureBytes, keyHash: keyHashBytes });
  }
  if (offset + 2 > blob.length) fail('truncated threshold genesis signerMask');
  const signerMask = blob[offset] | (blob[offset + 1] << 8);
  offset += 2;
  const allowedMask = (1 << rosterCount) - 1;
  if (signerMask === 0 || (signerMask & ~allowedMask) !== 0) {
    fail('invalid threshold genesis signerMask');
  }
  const selectedIndices = [];
  const signatures = [];
  for (let i = 0; i < rosterCount; i++) {
    if ((signerMask & (1 << i)) === 0) continue;
    const expectedSigLen = members[i].signatureBytes;
    if (offset + expectedSigLen > blob.length) fail('truncated threshold genesis signature');
    signatures.push(blob.subarray(offset, offset + expectedSigLen));
    selectedIndices.push(i);
    offset += expectedSigLen;
  }
  if (selectedIndices.length !== thresholdM) {
    fail(`threshold genesis signerMask popcount ${selectedIndices.length} !== M=${thresholdM}`);
  }
  if (offset !== blob.length) fail('unexpected trailing bytes in threshold genesis proofBlob');

  let accountId = null;
  if (typeof options?.sha256 === 'function') {
    const genesisHash = Uint8Array.from(options.sha256(concat(
      b(THRESHOLD_GENESIS_DOMAIN, thresholdM, rosterCount),
      ...members.map((mEntry) => mEntry.keyHash),
    )));
    accountId = Uint8Array.from(genesisHash.subarray(0, 20));
    if (!accountId.some(Boolean)) fail('derived threshold genesis accountId cannot be zero');
  }
  return {
    tag: PROOF_TAG_BOOTSTRAP_THRESHOLD,
    thresholdM,
    rosterCount,
    members: members.map(({ index, schemeId, publicKey, keyHash: kh }) => ({ index, schemeId, publicKey, keyHash: kh })),
    signerMask,
    selectedIndices,
    signatures,
    accountId,
  };
}

export function buildLegacyAccountMigrationScript({
  fromScriptHash,
  toReceivingAddress,
  nep17Transfers = [],
  nep11Transfers = [],
  clearVote = false,
  neoContractHash = '0xef4073a0f2b305a38ec4050e4d3d28bc40ea63f5',
} = {}) {
  const from = typeof fromScriptHash === 'string'
    ? hash160(fromDisplayHash160(fromScriptHash), 'fromScriptHash')
    : hash160(fromScriptHash, 'fromScriptHash');
  const to = typeof toReceivingAddress === 'string'
    ? hash160(fromDisplayHash160(toReceivingAddress), 'toReceivingAddress')
    : hash160(toReceivingAddress, 'toReceivingAddress');
  if (compareBytes(from, to) === 0) {
    fail('legacy account migration MUST target a distinct destination address (original-address migration is impossible)');
  }
  if (!Array.isArray(nep17Transfers)) fail('nep17Transfers must be an Array');
  if (!Array.isArray(nep11Transfers)) fail('nep11Transfers must be an Array');
  if (!clearVote && nep17Transfers.length === 0 && nep11Transfers.length === 0) {
    fail('legacy account migration script requires at least one transfer or clearVote=true');
  }
  const chunks = [];
  if (clearVote) {
    chunks.push(contractCallScript(neoContractHash, 'vote', [from, null], 15, b(0x39)));
  }
  for (let i = 0; i < nep17Transfers.length; i++) {
    const t = nep17Transfers[i];
    const amt = typeof t?.amount === 'bigint' ? t.amount : BigInt(t?.amount ?? 0);
    if (amt <= 0n) fail(`nep17Transfers[${i}].amount must be positive`);
    chunks.push(contractCallScript(t?.assetHash, 'transfer', [from, to, amt, t?.data ?? null], 15, b(0x39)));
  }
  for (let i = 0; i < nep11Transfers.length; i++) {
    const t = nep11Transfers[i];
    if (!(t?.tokenId instanceof Uint8Array || typeof t?.tokenId === 'string')) {
      fail(`nep11Transfers[${i}].tokenId is required`);
    }
    chunks.push(contractCallScript(t?.assetHash, 'transfer', [to, t.tokenId, t?.data ?? null], 15, b(0x39)));
  }
  const out = concat(...chunks);
  if (out.length === 0 || out.length > TRANSACTION_MAX_BYTES) {
    fail(`migration script exceeds ${TRANSACTION_MAX_BYTES} B limit`);
  }
  return out;
}

export function smartAccountInvocation(proofBlob) {
  if (!(proofBlob instanceof Uint8Array) || proofBlob.length === 0) {
    fail('proofBlob must be non-empty Uint8Array');
  }
  checkInvocationSize(proofBlob.length);
  return pushBytes(proofBlob);
}

function takeMinimalPush(program, offset, maxBytes, label) {
  if (!(program instanceof Uint8Array) || offset >= program.length) {
    fail(`${label}: unexpected end of InvocationScript`);
  }
  const op = program[offset];
  let header = 0;
  let length = 0;
  if (op === 0x0c) {
    header = 2;
    if (offset + header > program.length) fail(`${label}: truncated PUSHDATA1 header`);
    length = program[offset + 1];
  } else if (op === 0x0d) {
    header = 3;
    if (offset + header > program.length) fail(`${label}: truncated PUSHDATA2 header`);
    length = program[offset + 1] | (program[offset + 2] << 8);
  } else if (op === 0x0e) {
    header = 5;
    if (offset + header > program.length) fail(`${label}: truncated PUSHDATA4 header`);
    length = (
      (program[offset + 1]
      | (program[offset + 2] << 8)
      | (program[offset + 3] << 16)) >>> 0
    ) + (program[offset + 4] * 0x1000000);
  } else {
    fail(`${label}: expected canonical PUSHDATA opcode, got 0x${op.toString(16).padStart(2, '0')}`);
  }
  const requiredHeader = pushHeaderLength(length);
  if (header !== requiredHeader) {
    fail(`${label}: non-minimal PUSHDATA header (${header} B for ${length} B payload)`);
  }
  if (length < 0 || length > maxBytes || offset + header + length > program.length) {
    fail(`${label}: push length ${length} exceeds script bounds`);
  }
  return {
    data: program.subarray(offset + header, offset + header + length),
    nextOffset: offset + header + length,
  };
}

function takeMinimalSchemeId(script, offset, label) {
  if (!(script instanceof Uint8Array) || offset >= script.length) {
    fail(`${label}: unexpected end of InvocationScript`);
  }
  const op = script[offset];
  if (op >= 0x11 && op <= 0x20) {
    return { schemeId: op - 0x10, nextOffset: offset + 1 };
  }
  if (op === 0x00) {
    if (offset + 2 > script.length) fail(`${label}: truncated PUSHINT8 schemeId`);
    const val = script[offset + 1];
    if (val < 17 || val > 127) {
      fail(`${label}: non-minimal PUSHINT8 schemeId ${val} (must be in 17..127)`);
    }
    return { schemeId: val, nextOffset: offset + 2 };
  }
  if (op === 0x01) {
    if (offset + 3 > script.length) fail(`${label}: truncated PUSHINT16 schemeId`);
    const lo = script[offset + 1];
    const hi = script[offset + 2];
    if (hi !== 0x00 || lo < 128) {
      fail(`${label}: non-minimal PUSHINT16 schemeId [${lo}, ${hi}] (must encode 128..255)`);
    }
    return { schemeId: lo, nextOffset: offset + 3 };
  }
  fail(`${label}: expected canonical schemeId integer push (PUSH1..16 / PUSHINT8 / PUSHINT16), got 0x${op.toString(16).padStart(2, '0')}`);
}

/**
 * Decodes a Track A unified witness InvocationScript (`MinimalPushInt(schemeId) || P(publicKey) || P(rawSignature)`)
 * enforcing minimal canonical push opcodes (REQ-SA-ENC-002, REQ-SA-NATIVE-002) and exact scheme byte sizes.
 */
export function parseNativeUnifiedInvocation(script, options = {}) {
  if (!(script instanceof Uint8Array) || script.length === 0 || script.length > WITNESS_INVOCATION_MAX_BYTES) {
    fail(`native unified InvocationScript must be 1..${WITNESS_INVOCATION_MAX_BYTES} bytes`);
  }
  const { schemeId, nextOffset } = takeMinimalSchemeId(script, 0, 'schemeId push');
  const scheme = schemeProfile(schemeId, options?.schemes);
  if (scheme.keyBytes === null || scheme.signatureBytes === null) {
    fail(`scheme ${schemeId} (${scheme.name}) has no concrete wire sizes`);
  }
  const pkPush = takeMinimalPush(script, nextOffset, WITNESS_INVOCATION_MAX_BYTES, 'publicKey push');
  if (pkPush.data.length !== scheme.keyBytes) {
    fail(`scheme ${schemeId} publicKey length ${pkPush.data.length} !== expected ${scheme.keyBytes}`);
  }
  const sigPush = takeMinimalPush(script, pkPush.nextOffset, WITNESS_INVOCATION_MAX_BYTES, 'signature push');
  if (sigPush.data.length !== scheme.signatureBytes) {
    fail(`scheme ${schemeId} signature length ${sigPush.data.length} !== expected ${scheme.signatureBytes}`);
  }
  if (sigPush.nextOffset !== script.length) {
    fail('native unified InvocationScript contains trailing bytes');
  }
  return Object.freeze({
    schemeId,
    publicKey: pkPush.data,
    signature: sigPush.data,
  });
}

/**
 * Decodes a Track B SmartAccount InvocationScript (`P(proofBlob)`) enforcing minimal canonical
 * push encoding (REQ-SA-ENC-002) and zero trailing bytes.
 */
export function parseSmartAccountInvocation(script) {
  if (!(script instanceof Uint8Array) || script.length === 0 || script.length > WITNESS_INVOCATION_MAX_BYTES) {
    fail(`SmartAccount InvocationScript must be 1..${WITNESS_INVOCATION_MAX_BYTES} bytes`);
  }
  const pushed = takeMinimalPush(script, 0, WITNESS_INVOCATION_MAX_BYTES, 'proofBlob push');
  if (pushed.data.length === 0) {
    fail('SmartAccount proofBlob must be non-empty');
  }
  if (pushed.nextOffset !== script.length) {
    fail('SmartAccount InvocationScript contains trailing bytes');
  }
  return Object.freeze({
    tag: pushed.data[0],
    proofBlob: pushed.data,
  });
}

function normalizeDisplayHash160(value, label) {
  const wire = value instanceof Uint8Array
    ? hash160(value, label)
    : hash160(fromDisplayHash160(value), label);
  return { wire, display: toDisplayHash160(wire) };
}

const P256_FIELD_P = 0xffffffff00000001000000000000000000000000ffffffffffffffffffffffffn;
const P256_COEFF_B = 0x5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604bn;

function modPow(base, exp, mod) {
  let result = 1n;
  let bVal = base % mod;
  let eVal = exp;
  while (eVal > 0n) {
    if (eVal & 1n) result = (result * bVal) % mod;
    bVal = (bVal * bVal) % mod;
    eVal >>= 1n;
  }
  return result;
}

function normalizeCompressedGroupHex(value, label) {
  let rawBytes;
  let hex;
  if (value instanceof Uint8Array) {
    if (value.length !== 33 || (value[0] !== 0x02 && value[0] !== 0x03)) {
      fail(`${label} must be a 33-byte compressed secp256r1 public key`);
    }
    rawBytes = value;
    hex = toHex(value);
  } else if (typeof value === 'string' && /^0[23][0-9a-f]{64}$/i.test(value)) {
    hex = value.toLowerCase();
    rawBytes = fromHex(hex, 33);
  } else {
    fail(`${label} must be a 33-byte compressed secp256r1 hex public key`);
  }
  const x = BigInt('0x' + hex.slice(2));
  if (x >= P256_FIELD_P) {
    fail(`${label} x-coordinate exceeds secp256r1 field prime`);
  }
  const x3 = (((x * x) % P256_FIELD_P) * x) % P256_FIELD_P;
  const threeX = (3n * x) % P256_FIELD_P;
  const rhs = (x3 - threeX + P256_COEFF_B + P256_FIELD_P) % P256_FIELD_P;
  let y = modPow(rhs, (P256_FIELD_P + 1n) >> 2n, P256_FIELD_P);
  if ((y * y) % P256_FIELD_P !== rhs) {
    fail(`${label} is not a valid point on the secp256r1 curve`);
  }
  const wantOdd = BigInt(rawBytes[0] & 1);
  if ((y & 1n) !== wantOdd) {
    y = y === 0n ? 0n : P256_FIELD_P - y;
  }
  if ((y & 1n) !== wantOdd) {
    fail(`${label} parity does not match point compression prefix`);
  }
  return hex;
}

function isWellFormedConditionDescriptor(cond, depth) {
  if (!cond || typeof cond !== 'object' || Array.isArray(cond) || depth >= 3) return false;
  switch (cond.type) {
    case 'Boolean':
      return typeof cond.expression === 'boolean';
    case 'CalledByEntry':
      return true;
    case 'ScriptHash':
    case 'CalledByContract':
      try {
        if (cond.hash instanceof Uint8Array) return cond.hash.length === 20;
        return typeof cond.hash === 'string' && /^0x[0-9a-f]{40}$/i.test(cond.hash);
      } catch {
        return false;
      }
    case 'Group':
    case 'CalledByGroup':
      try {
        normalizeCompressedGroupHex(cond.group, cond.type);
        return true;
      } catch {
        return false;
      }
    case 'Not':
      return isWellFormedConditionDescriptor(cond.expression, depth + 1);
    case 'And':
    case 'Or':
      return Array.isArray(cond.expressions)
        && cond.expressions.length >= 1
        && cond.expressions.length <= 16
        && cond.expressions.every((child) => isWellFormedConditionDescriptor(child, depth + 1));
    default:
      return false;
  }
}

function freezeConditionDescriptor(cond, depth = 0) {
  if (!cond || typeof cond !== 'object' || Array.isArray(cond) || depth >= 3) {
    fail('extraRules contains an invalid WitnessCondition descriptor');
  }
  switch (cond.type) {
    case 'Boolean':
      return Object.freeze({ type: 'Boolean', expression: Boolean(cond.expression) });
    case 'CalledByEntry':
      return Object.freeze({ type: 'CalledByEntry' });
    case 'ScriptHash':
    case 'CalledByContract': {
      const display = cond.hash instanceof Uint8Array
        ? toDisplayHash160(bytes(cond.hash, 20, `${cond.type}.hash`))
        : toDisplayHash160(fromDisplayHash160(cond.hash));
      return Object.freeze({ type: cond.type, hash: display });
    }
    case 'Group':
    case 'CalledByGroup':
      return Object.freeze({ type: cond.type, group: normalizeCompressedGroupHex(cond.group, cond.type) });
    case 'Not':
      return Object.freeze({ type: 'Not', expression: freezeConditionDescriptor(cond.expression, depth + 1) });
    case 'And':
    case 'Or':
      return Object.freeze({
        type: cond.type,
        expressions: Object.freeze((cond.expressions ?? []).map((child) => freezeConditionDescriptor(child, depth + 1))),
      });
    default:
      fail(`unsupported WitnessCondition type "${cond.type}"`);
  }
}

function conditionEnforcesBoundaryDescriptor(cond, boundaryDisplay, requireCaller, depth) {
  if (!cond || typeof cond !== 'object' || Array.isArray(cond) || depth >= 3) return false;
  if (!requireCaller && cond.type === 'ScriptHash') {
    try {
      return normalizeDisplayHash160(cond.hash, 'ScriptHash.hash').display === boundaryDisplay;
    } catch {
      return false;
    }
  }
  if (requireCaller && cond.type === 'CalledByContract') {
    try {
      return normalizeDisplayHash160(cond.hash, 'CalledByContract.hash').display === boundaryDisplay;
    } catch {
      return false;
    }
  }
  if (cond.type === 'And') {
    if (!Array.isArray(cond.expressions) || cond.expressions.length < 1 || cond.expressions.length > 16) {
      return false;
    }
    let found = false;
    for (const child of cond.expressions) {
      if (!isWellFormedConditionDescriptor(child, depth + 1)) return false;
      if (!found && conditionEnforcesBoundaryDescriptor(child, boundaryDisplay, requireCaller, depth + 1)) {
        found = true;
      }
    }
    return found;
  }
  if (cond.type === 'Or') {
    if (!Array.isArray(cond.expressions) || cond.expressions.length < 1 || cond.expressions.length > 16) {
      return false;
    }
    return cond.expressions.every((child) => conditionEnforcesBoundaryDescriptor(child, boundaryDisplay, requireCaller, depth + 1));
  }
  return false;
}

/**
 * Client-side 1:1 mirror of `SmartAccount.IsSessionScopeSatisfied`, enforcing `WitnessScope`,
 * bounded Neo N3 `WitnessCondition` depth (`< 3`) & rule count (`<= 16`), and mandatory boundary containment.
 */
export function validateSessionSignerScope(signer, scopeMode, allowedContract) {
  if (!signer || typeof signer !== 'object' || Array.isArray(signer)) {
    fail('session signer must be an object');
  }
  const target = normalizeDisplayHash160(allowedContract, 'allowedContract');
  const reqCaller = scopeMode === SESSION_SCOPE_CALLED_BY_GUARD;
  if (scopeMode !== SESSION_SCOPE_DIRECT_CONTRACT && !reqCaller) {
    fail(`invalid session scopeMode ${scopeMode}`);
  }
  if (!reqCaller && signer.scopes === 'CustomContracts') {
    if (!Array.isArray(signer.allowedContracts) || signer.allowedContracts.length !== 1) {
      fail('DirectContract CustomContracts signer requires exactly 1 allowedContract');
    }
    const actual = normalizeDisplayHash160(signer.allowedContracts[0], 'allowedContracts[0]').display;
    if (actual !== target.display) {
      fail(`signer allowedContracts[0] (${actual}) !== allowedContract (${target.display})`);
    }
    return true;
  }
  if (signer.scopes !== 'WitnessRules') {
    fail(`session signer scopeMode ${scopeMode} rejected signer.scopes "${signer.scopes}"`);
  }
  const rules = signer.rules;
  if (!Array.isArray(rules) || rules.length < 1 || rules.length > 16) {
    fail('WitnessRules session signer requires 1..16 rules');
  }
  let hasAllow = false;
  for (let i = 0; i < rules.length; i++) {
    const rule = rules[i];
    if (!rule || typeof rule !== 'object' || !rule.condition) {
      fail(`rules[${i}] missing action or condition`);
    }
    if (rule.action === 'Deny') {
      if (!isWellFormedConditionDescriptor(rule.condition, 0)) {
        fail(`rules[${i}] Deny condition is malformed or exceeds Neo N3 nesting depth`);
      }
      continue;
    }
    if (rule.action !== 'Allow') {
      fail(`rules[${i}] unsupported action "${rule.action}"`);
    }
    if (!conditionEnforcesBoundaryDescriptor(rule.condition, target.display, reqCaller, 0)) {
      fail(`rules[${i}] Allow condition does not prove session boundary ${target.display}`);
    }
    hasAllow = true;
  }
  if (!hasAllow) {
    fail('WitnessRules session signer requires at least one boundary-enforcing Allow rule');
  }
  return true;
}

export function buildSessionSigner(proxyAddress, scopeMode, allowedContract, options = {}) {
  const { wire: account, display: accountDisplay } = normalizeDisplayHash160(proxyAddress, 'proxyAddress');
  const { wire: target, display: targetDisplay } = normalizeDisplayHash160(allowedContract, 'allowedContract');
  if (compareBytes(target, CORE_BYTES) === 0 || compareBytes(target, account) === 0) {
    fail('allowedContract cannot equal SmartAccount core or account proxyAddress');
  }
  if (scopeMode !== SESSION_SCOPE_DIRECT_CONTRACT && scopeMode !== SESSION_SCOPE_CALLED_BY_GUARD) {
    fail(`invalid session scopeMode ${scopeMode}`);
  }
  const entryOnly = options?.entryOnly === true;
  const restrictContracts = Array.isArray(options?.restrictContracts) ? options.restrictContracts : [];
  const restrictGroups = Array.isArray(options?.restrictGroups) ? options.restrictGroups : [];
  const denyContracts = Array.isArray(options?.denyContracts) ? options.denyContracts : [];
  const extraRules = Array.isArray(options?.extraRules) ? options.extraRules : [];
  const useWitnessRules = options?.useWitnessRules === true
    || entryOnly
    || restrictContracts.length > 0
    || restrictGroups.length > 0
    || denyContracts.length > 0
    || extraRules.length > 0;

  if (scopeMode === SESSION_SCOPE_DIRECT_CONTRACT && !useWitnessRules) {
    return Object.freeze({
      account: accountDisplay,
      scopes: 'CustomContracts',
      allowedContracts: [targetDisplay],
    });
  }

  const baseCondition = scopeMode === SESSION_SCOPE_DIRECT_CONTRACT
    ? Object.freeze({ type: 'ScriptHash', hash: targetDisplay })
    : Object.freeze({ type: 'CalledByContract', hash: targetDisplay });

  const andClauses = [baseCondition];
  if (entryOnly) {
    andClauses.push(Object.freeze({ type: 'CalledByEntry' }));
  }
  if (restrictContracts.length > 0) {
    const normalizedTargets = restrictContracts.map((h, i) => normalizeDisplayHash160(h, `restrictContracts[${i}]`).display);
    andClauses.push(normalizedTargets.length === 1
      ? Object.freeze({ type: 'ScriptHash', hash: normalizedTargets[0] })
      : Object.freeze({
        type: 'Or',
        expressions: Object.freeze(normalizedTargets.map((hash) => Object.freeze({ type: 'ScriptHash', hash }))),
      }));
  }
  if (restrictGroups.length > 0) {
    const normalizedGroups = restrictGroups.map((g, i) => normalizeCompressedGroupHex(g, `restrictGroups[${i}]`));
    andClauses.push(normalizedGroups.length === 1
      ? Object.freeze({ type: 'Group', group: normalizedGroups[0] })
      : Object.freeze({
        type: 'Or',
        expressions: Object.freeze(normalizedGroups.map((group) => Object.freeze({ type: 'Group', group }))),
      }));
  }

  const allowCondition = andClauses.length === 1
    ? baseCondition
    : Object.freeze({ type: 'And', expressions: Object.freeze(andClauses) });

  const frozenExtraRules = extraRules.map((rule, i) => {
    if (!rule || typeof rule !== 'object' || Array.isArray(rule)) {
      fail(`extraRules[${i}] must be a WitnessRule object`);
    }
    if (rule.action !== 'Allow' && rule.action !== 'Deny') {
      fail(`extraRules[${i}].action must be 'Allow' or 'Deny'`);
    }
    return Object.freeze({
      action: rule.action,
      condition: freezeConditionDescriptor(rule.condition, 0),
    });
  });

  const rules = [
    ...denyContracts.map((h, i) => Object.freeze({
      action: 'Deny',
      condition: Object.freeze({ type: 'ScriptHash', hash: normalizeDisplayHash160(h, `denyContracts[${i}]`).display }),
    })),
    Object.freeze({ action: 'Allow', condition: allowCondition }),
    ...frozenExtraRules,
  ];

  const signer = Object.freeze({
    account: accountDisplay,
    scopes: 'WitnessRules',
    rules: Object.freeze(rules),
  });
  validateSessionSignerScope(signer, scopeMode, target);
  return signer;
}

/**
 * Enforces Neo N3 native GAS sponsorship layout (`Signers[0] = { account: payer, scopes: 'None' }`
 * per REQ-SA-TX-002), refusing non-None payer scopes or duplicate signer accounts fail-closed.
 */
export function buildSponsoredSigners(payerAccount, accountSigners) {
  const payerRaw = payerAccount && typeof payerAccount === 'object' && !(payerAccount instanceof Uint8Array) && !Array.isArray(payerAccount)
    ? payerAccount
    : { account: payerAccount, scopes: 'None' };
  if (payerRaw.scopes !== undefined && payerRaw.scopes !== 'None') {
    fail(`fee sponsor Signers[0] MUST use scopes "None" (got "${payerRaw.scopes}")`);
  }
  const payer = normalizeDisplayHash160(payerRaw.account, 'payerAccount');
  if (!Array.isArray(accountSigners) || accountSigners.length === 0) {
    fail('buildSponsoredSigners requires at least one account signer');
  }
  const seen = new Set([payer.display]);
  const normalizedRest = [];
  for (let i = 0; i < accountSigners.length; i++) {
    const s = accountSigners[i];
    if (!s || typeof s !== 'object' || Array.isArray(s)) {
      fail(`accountSigners[${i}] must be a Signer object`);
    }
    const { display } = normalizeDisplayHash160(s.account, `accountSigners[${i}].account`);
    if (seen.has(display)) {
      fail(`duplicate signer account ${display} in Signers list`);
    }
    seen.add(display);
    normalizedRest.push(Object.freeze({ ...s, account: display }));
  }
  return Object.freeze([
    Object.freeze({ account: payer.display, scopes: 'None' }),
    ...normalizedRest,
  ]);
}

/**
 * Exact NeoVM verification fee (in datoshi, HF_Huyao + HF_Faun) for one 39-byte Track A unified witness:
 * sigCpuUnits plus exact Huyao opcode femto-units (7,242 for 1..16, 7,853 for 17..127, 7,900 for 128..255)
 * scaled by picoGas ExecFeeFactor.
 */
export function estimateUnifiedWitnessFee(sigCpuUnits, execFeeFactor = 300000n, schemeId = 1) {
  const sigCpu = toU64(sigCpuUnits, 'sigCpuUnits');
  const picoFactor = uint(toU64(execFeeFactor, 'execFeeFactor'), U64, 'execFeeFactor', 1n);
  const sid = u8(schemeId, 'schemeId');
  if (sid === 0 || sid === 5) fail(`schemeId ${sid} is invalid or prohibited`);
  const opcodeFemto = sid <= 16
    ? HUYAO_UNIFIED_OPCODE_FEMTO_UNITS
    : sid <= 127
      ? HUYAO_UNIFIED_PUSHINT8_OPCODE_FEMTO_UNITS
      : HUYAO_UNIFIED_PUSHINT16_OPCODE_FEMTO_UNITS;
  const totalFemto = (sigCpu * 1000n + BigInt(opcodeFemto)) * picoFactor;
  return (totalFemto + 9999999n) / 10000000n;
}

/**
 * Exact NeoVM verification fee (in datoshi, HF_Huyao + HF_Faun) for one proxyScript witness:
 * System.Contract.Call (32,768 CPU) + SmartAccount.verify BaseCpuUnits (32,768 CPU) + sigCpuSum,
 * plus exact 17,381 Huyao opcode femto-units scaled by picoGas ExecFeeFactor.
 */
export function estimateProxyWitnessFee(sigCpuSum, execFeeFactor = 300000n) {
  const sigCpu = toU64(sigCpuSum, 'sigCpuSum');
  const picoFactor = uint(toU64(execFeeFactor, 'execFeeFactor'), U64, 'execFeeFactor', 1n);
  const fixedCpu = BigInt(CONTRACT_CALL_CPU_UNITS + BASE_CPU_UNITS) + sigCpu;
  const totalFemto = (fixedCpu * 1000n + BigInt(HUYAO_PROXY_OPCODE_FEMTO_UNITS)) * picoFactor;
  return (totalFemto + 9999999n) / 10000000n;
}

function registrationBytes(schemeId, schemes) {
  const scheme = schemeProfile(schemeId, schemes);
  if (scheme.keyBytes === null) fail(`scheme ${schemeId} (${scheme.name}) cannot be registered`);
  return BigInt(REGISTER_KEY_STORAGE_OVERHEAD_BYTES + scheme.keyBytes);
}

// Fixed v1 templates. The script builders are checked independently against these sizes.
const UNIFIED_SCRIPT_BYTES = 39;
const PROXY_SCRIPT_BYTES = 60;

function witnessSize(invocationBytes, verificationBytes) {
  if (invocationBytes > WITNESS_INVOCATION_MAX_BYTES) return null;
  // Both verification templates have a one-byte VarInt. Invocation length
  // uses Neo serialization, distinct from the VM push inside the script.
  const prefix = invocationBytes < 0xfd ? 1 : invocationBytes <= 0xffff ? 3 : 5;
  return { invocationBytes, verificationBytes, witnessBytes: prefix + invocationBytes + 1 + verificationBytes };
}

/**
 * O(1) space and time per descriptor. A null path exceeds the invocation cap.
 * Does not check activation, total transaction size or verification GAS.
 */
export function measureSingleKeyWitnesses(schemeId, options = {}) {
  const { keyBytes, signatureBytes } = schemeProfile(schemeId, options?.schemes);
  if (!Number.isInteger(keyBytes) || keyBytes < 1 || keyBytes > 0xffffffff ||
      !Number.isInteger(signatureBytes) || signatureBytes < 1 || signatureBytes > 0xffffffff) {
    fail(`scheme ${schemeId} needs concrete positive UInt32 key and signature lengths`);
  }
  const nativeBytes = unifiedInvocationLength(pushSchemeId(schemeId), keyBytes, signatureBytes);
  // Opening pushes one blob (tag, scheme ID, key, signature). The registered
  // payment pushes just one tag and the signature, even for IDs above 127.
  return {
    native: witnessSize(nativeBytes, UNIFIED_SCRIPT_BYTES),
    opening: witnessSize(pushEncodedLength(2 + keyBytes + signatureBytes), PROXY_SCRIPT_BYTES),
    payment: witnessSize(pushEncodedLength(1 + signatureBytes), PROXY_SCRIPT_BYTES),
    registrationBytes: Number(registrationBytes(schemeId, options?.schemes)),
  };
}

function storagePricePerByte(value) {
  return uint(toU64(value, 'storagePrice'), U64, 'storagePrice', 1n);
}

/**
 * Exact storage write fee (in datoshi) for first-time `registerKey(schemeId, publicKey)`:
 * `(37 + 1 + len(publicKey)) * storagePrice`, where `storagePrice` MUST be read from live chain policy
 * (`getProtocolInfo().storagePrice`) and never hardcoded as a protocol constant.
 */
export function estimateRegisterKeyFee(schemeId, storagePrice, options = {}) {
  if (storagePrice === undefined || storagePrice === null) {
    fail('storagePrice is required for estimateRegisterKeyFee (read live storagePrice from getProtocolInfo)');
  }
  return registrationBytes(schemeId, options?.schemes) * storagePricePerByte(storagePrice);
}

/**
 * Storage-only projection for distinct keys with the same starting state.
 * A stale slot assumes a confirmed generation change. Each revocation path
 * starts after grant. Byte deltas are signed, relative to before grant.
 */
export function estimateSessionStorage(schemeId, storagePrice, { count = 1, registered = false, priorSlot = 'empty', schemes } = {}) {
  const keys = BigInt(u32(count, 'count'));
  if (!keys) fail('count must be positive');
  if (typeof registered !== 'boolean') fail('registered must be a boolean');
  if (priorSlot !== 'empty' && priorSlot !== 'staleSession' && priorSlot !== 'staleRevocation') {
    fail('priorSlot must be empty, staleSession or staleRevocation');
  }
  if (priorSlot !== 'empty' && !registered) fail('Prior session records require registered public keys');
  const price = storagePricePerByte(storagePrice);
  const registration = registrationBytes(schemeId, schemes);
  // Schema 1: contract id, prefix, account id and session key hash.
  const slot = 4n + 1n + 20n + 32n;
  const session = 58n, tombstone = 25n, control = 67n;
  // Neo bills the overlapping value at quarter price (rounded up), plus all growth.
  const rewriteUnits = bytes => (bytes + 3n) / 4n;
  const previous = priorSlot === 'staleSession' ? session : priorSlot === 'staleRevocation' ? tombstone : 0n;
  const growth = previous === 0n ? slot + session + (registered ? 0n : registration) : session - previous;
  const grantBytes = keys * growth;
  return {
    grant: { feeDatoshi: keys * (growth + rewriteUnits(previous)) * price, retainedBytes: grantBytes },
    revokeEach: { feeDatoshi: keys * rewriteUnits(tombstone) * price, retainedBytes: grantBytes - keys * (session - tombstone) },
    revokeAll: { feeDatoshi: rewriteUnits(control) * price, retainedBytes: grantBytes },
  };
}

/**
 * Policy-calibrated timelock scaling (`ComputeEffectiveTimelockBlocks`):
 * scales 15-second-baseline block counts against `Policy.GetMillisecondsPerBlock` (e.g., `40,320 -> 201,600` on 3s MainNet)
 * while enforcing a strict minimum floor of `baseBlocks15s`.
 */
export function effectiveTimelockBlocks(baseBlocks15s, millisecondsPerBlock = BASELINE_MILLISECONDS_PER_BLOCK) {
  const base = BigInt(u32(baseBlocks15s, 'baseBlocks15s'));
  const ms = u32(millisecondsPerBlock, 'millisecondsPerBlock');
  const effMs = ms > 0 ? BigInt(ms) : BigInt(BASELINE_MILLISECONDS_PER_BLOCK);
  const scaled = (base * BigInt(BASELINE_MILLISECONDS_PER_BLOCK) + effMs - 1n) / effMs;
  const effective = scaled > base ? scaled : base;
  if (effective > 0xffffffffn) fail('effectiveTimelockBlocks exceeds UInt32');
  return Number(effective);
}

/** Compare a confirmed tip and its successor with stored, inclusive heights. */
export function timelockStatus(height, { readyHeight, endHeight, stale = false }) {
  u32(height, 'height');
  u32(readyHeight, 'readyHeight');
  u32(endHeight, 'endHeight');
  if (endHeight < readyHeight) fail('Invalid timelock window');
  if (typeof stale !== 'boolean') fail('stale must be a boolean');
  const blocksRemaining = Math.max(0, endHeight - height);
  // Intersect the future heights with [readyHeight, endHeight]. Both ranges
  // end at the same height, so the shorter length excludes any waiting time.
  return Object.freeze({
    blocksUntilReady: Math.max(0, readyHeight - height),
    blocksRemaining,
    remainingWindowBlocks: stale ? 0 : Math.min(blocksRemaining, endHeight - readyHeight + 1),
    stale,
    ready: !stale && height >= readyHeight && height <= endHeight,
    expired: !stale && height > endHeight,
    nextBlockInWindow: !stale && height < endHeight && height + 1 >= readyHeight,
  });
}

/**
 * Estimates wall-clock duration and exact `[readyHeight, endHeight]` window for wallets,
 * pairing deterministic block heights with active `Policy.GetMillisecondsPerBlock` timing.
 */
export function estimateTimelockWindow(
  baseBlocks15s = THRESHOLD_DELAY_BLOCKS,
  millisecondsPerBlock = 3000,
  currentHeight = null,
  windowBlocks15s = baseBlocks15s,
) {
  const delayBlocks = effectiveTimelockBlocks(baseBlocks15s, millisecondsPerBlock);
  const windowBlocks = effectiveTimelockBlocks(windowBlocks15s, millisecondsPerBlock);
  const ms = u32(millisecondsPerBlock, 'millisecondsPerBlock');
  const effMs = ms > 0 ? ms : BASELINE_MILLISECONDS_PER_BLOCK;
  const estimatedDelaySeconds = Math.round((delayBlocks * effMs) / 1000);
  const estimatedWindowSeconds = Math.round((windowBlocks * effMs) / 1000);
  let readyHeight = null;
  let endHeight = null;
  if (currentHeight !== null && currentHeight !== undefined) {
    const h = u32(currentHeight, 'currentHeight');
    if (h + delayBlocks + windowBlocks > 0xffffffff) fail('timelock window exceeds UInt32 height');
    readyHeight = h + delayBlocks;
    endHeight = readyHeight + windowBlocks;
  }
  return Object.freeze({
    millisecondsPerBlock: effMs,
    effectiveDelayBlocks: delayBlocks,
    effectiveWindowBlocks: windowBlocks,
    estimatedDelaySeconds,
    estimatedWindowSeconds,
    readyHeight,
    endHeight,
  });
}

/**
 * Sums all verification witness fees in a single transaction against `MaxVerificationGas` (`150,000,000` datoshi).
 * Each entry may be a bigint/number datoshi fee or `{ kind: 'unified' | 'proxy', sigCpuUnits, schemeId? }`.
 */
export function estimateTransactionVerificationFee(witnessFeesOrSpecs, options = {}) {
  if (!Array.isArray(witnessFeesOrSpecs)) fail('witnessFeesOrSpecs must be an array');
  const execFeeFactor = options?.execFeeFactor ?? 300000n;
  const maxVerificationGasDatoshi = toU64(
    options?.maxVerificationGas ?? MAX_VERIFICATION_GAS_DATOSHI,
    'maxVerificationGas',
  );
  const witnessFeesDatoshi = witnessFeesOrSpecs.map((entry, idx) => {
    if (typeof entry === 'bigint' || typeof entry === 'number') {
      return toU64(entry, `witness[${idx}]`);
    }
    if (!entry || typeof entry !== 'object') {
      fail(`witness[${idx}] must be a datoshi fee or witness spec object`);
    }
    if (entry.kind === 'unified') {
      return estimateUnifiedWitnessFee(entry.sigCpuUnits, execFeeFactor, entry.schemeId ?? 1);
    }
    if (entry.kind === 'proxy') {
      return estimateProxyWitnessFee(entry.sigCpuUnits, execFeeFactor);
    }
    if (entry.kind === 'thresholdGenesis') {
      if (entry.sigCpuUnits !== undefined && entry.sigCpuUnits !== null) {
        return estimateProxyWitnessFee(entry.sigCpuUnits, execFeeFactor);
      }
      if (!Array.isArray(entry.selectedSchemeIds) || entry.selectedSchemeIds.length === 0) {
        fail(`witness[${idx}] thresholdGenesis requires sigCpuUnits or non-empty selectedSchemeIds`);
      }
      const cpuSum = entry.selectedSchemeIds.reduce((sum, sid) => {
        const s = schemeProfile(sid, options?.schemes);
        if (s.verificationCpuUnits === null) fail(`scheme ${sid} cannot verify`);
        return sum + s.verificationCpuUnits;
      }, 0n);
      return estimateProxyWitnessFee(cpuSum, execFeeFactor);
    }
    fail(`witness[${idx}] kind must be 'unified', 'proxy', or 'thresholdGenesis'`);
  });
  const totalDatoshi = witnessFeesDatoshi.reduce((acc, fee) => acc + fee, 0n);
  return Object.freeze({
    witnessCount: witnessFeesDatoshi.length,
    witnessFeesDatoshi: Object.freeze(witnessFeesDatoshi),
    totalDatoshi,
    maxVerificationGasDatoshi,
    withinBudget: totalDatoshi <= maxVerificationGasDatoshi,
  });
}

/**
 * Validates worst-case M-of-N subquorum expressibility under both the 67,072 B InvocationScript limit
 * and the 1.5 GAS (150,000,000 datoshi) MaxVerificationGas limit, matching RequireRosterValidAndExpressible.
 */
export function checkRosterExpressibility(thresholdM, memberSchemeIds, execFeeFactor = 300000n, options = {}) {
  const m = u8(thresholdM, 'thresholdM');
  if (!Array.isArray(memberSchemeIds)) fail('memberSchemeIds must be an array');
  if (m === 0) {
    if (memberSchemeIds.length !== 0) fail('thresholdM == 0 requires empty memberSchemeIds');
    return Object.freeze({
      expressible: true,
      maxProofBytes: 0,
      maxInvocationBytes: 0,
      sigCpuUnits: 0n,
      maxGasDatoshi: 0n,
      reason: 'Mode 0 single-key custody has no threshold roster',
    });
  }
  if (m < 1 || memberSchemeIds.length < m || memberSchemeIds.length > THRESHOLD_ROSTER_MAX) {
    fail(`threshold requires 1 <= M <= N <= ${THRESHOLD_ROSTER_MAX}`);
  }
  const sigSizes = [];
  const cpus = [];
  for (let i = 0; i < memberSchemeIds.length; i++) {
    const scheme = schemeProfile(memberSchemeIds[i], options?.schemes);
    if (scheme.signatureBytes === null || scheme.verificationCpuUnits === null) {
      fail(`scheme ${scheme.id} (${scheme.name}) has no signature size or CPU schedule`);
    }
    sigSizes.push(scheme.signatureBytes);
    cpus.push(scheme.verificationCpuUnits);
  }
  sigSizes.sort((a, b) => a - b);
  cpus.sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));

  let maxProofBytes = 3; // 0x02 || LE16(signerMask)
  let sigCpuUnits = 0n;
  for (let i = memberSchemeIds.length - m; i < memberSchemeIds.length; i++) {
    maxProofBytes += sigSizes[i];
    sigCpuUnits += cpus[i];
  }
  const maxInvocationBytes = pushEncodedLength(maxProofBytes);
  const maxGasDatoshi = estimateProxyWitnessFee(sigCpuUnits, execFeeFactor);

  if (maxInvocationBytes > WITNESS_INVOCATION_MAX_BYTES) {
    return Object.freeze({
      expressible: false,
      maxProofBytes,
      maxInvocationBytes,
      sigCpuUnits,
      maxGasDatoshi,
      reason: `Worst-case ${m}-of-${memberSchemeIds.length} InvocationScript (${maxInvocationBytes} B) exceeds ${WITNESS_INVOCATION_MAX_BYTES} B limit`,
    });
  }
  if (maxGasDatoshi > MAX_VERIFICATION_GAS_DATOSHI) {
    return Object.freeze({
      expressible: false,
      maxProofBytes,
      maxInvocationBytes,
      sigCpuUnits,
      maxGasDatoshi,
      reason: `Worst-case ${m}-of-${memberSchemeIds.length} verification fee (${maxGasDatoshi} datoshi) exceeds ${MAX_VERIFICATION_GAS_DATOSHI} datoshi MaxVerificationGas`,
    });
  }
  return Object.freeze({
    expressible: true,
    maxProofBytes,
    maxInvocationBytes,
    sigCpuUnits,
    maxGasDatoshi,
    reason: `Worst-case ${m}-of-${memberSchemeIds.length} roster fits (${maxInvocationBytes} B / ${maxGasDatoshi} datoshi)`,
  });
}

// ============================================================================
// Layer 2 Wallet Safety Helpers (REQ-SA-WALLET-002..004)
// ============================================================================

export function checkPqQuorumCompleteness(accountState, keySchemeMap, options = {}) {
  const activeSessionSchemes = Array.isArray(options?.activeSessionSchemes) ? options.activeSessionSchemes : [];
  if (!accountState || !accountState.exists) {
    return {
      pqProtected: false,
      custodyIsPq: false,
      allKeysPq: false,
      hybridCoAuth: false,
      pqSecurityLevel: 'classic_only',
      classicCount: 0,
      thresholdM: 0,
      nonPqSessionCount: 0,
      sessionWarning: null,
      reason: 'Account does not exist yet',
    };
  }
  const schemes = options?.schemes ?? SCHEMES;
  const schemeStatuses = options?.schemeStatuses ?? null;
  const isEffectivePq = (sid) => {
    if (!isPostQuantumScheme(sid, schemes)) return false;
    if (schemeStatuses) {
      return Number(schemeStatuses[sid]) === 1;
    }
    return schemes[sid]?.launchStatus === 'Active';
  };
  const lookupScheme = (kh) => {
    const keyHex = kh instanceof Uint8Array ? toHex(kh) : String(kh).replace(/^0x/i, '').toLowerCase();
    const raw = keySchemeMap instanceof Map ? keySchemeMap.get(keyHex) : keySchemeMap?.[keyHex];
    return raw === undefined ? undefined : Number(raw);
  };

  let nonPqSessionCount = 0;
  for (const rawSessSid of activeSessionSchemes) {
    const sid = Number(rawSessSid);
    if (!schemes[sid] || schemes[sid].keyBytes === null || !isEffectivePq(sid)) {
      nonPqSessionCount++;
    }
  }
  const sessionWarning = nonPqSessionCount > 0
    ? `${nonPqSessionCount} active session key(s) use classical or non-Active PQ schemes`
    : null;

  const custodySid = Number(accountState.custodySchemeId);
  if (!schemes[custodySid] || schemes[custodySid].keyBytes === null) {
    return {
      pqProtected: false,
      custodyIsPq: false,
      allKeysPq: false,
      hybridCoAuth: false,
      pqSecurityLevel: 'classic_only',
      classicCount: 0,
      thresholdM: 0,
      nonPqSessionCount,
      sessionWarning,
      reason: `Invalid custodySchemeId ${custodySid}`,
    };
  }
  if (accountState.custodyKeyHash !== undefined && accountState.custodyKeyHash !== null) {
    const resolvedCustodySid = lookupScheme(accountState.custodyKeyHash);
    if (resolvedCustodySid !== undefined && resolvedCustodySid !== custodySid) {
      return {
        pqProtected: false,
        custodyIsPq: false,
        allKeysPq: false,
        hybridCoAuth: false,
        pqSecurityLevel: 'classic_only',
        classicCount: 0,
        thresholdM: 0,
        nonPqSessionCount,
        sessionWarning,
        reason: 'Custody keyHash scheme disagrees with custodySchemeId',
      };
    }
  }
  const custodyIsPq = isEffectivePq(custodySid);
  const mode = Number(accountState.mode);
  if (mode !== 0 && mode !== 1) {
    return {
      pqProtected: false,
      custodyIsPq,
      allKeysPq: false,
      hybridCoAuth: false,
      pqSecurityLevel: custodyIsPq ? 'pq_supported' : 'classic_only',
      classicCount: 0,
      thresholdM: 0,
      nonPqSessionCount,
      sessionWarning,
      reason: `Invalid account mode ${accountState.mode}`,
    };
  }

  // Optional guardian recovery PQ completeness check (prevents classical guardian quorum takeover)
  let guardianBypassReason = null;
  let allGuardiansPq = true;
  const recovery = options?.recovery;
  if (recovery && Number(recovery.guardianThresholdM ?? 0) > 0) {
    const gm = Number(recovery.guardianThresholdM);
    const guardians = Array.isArray(recovery.guardians) ? recovery.guardians : [];
    if (!Number.isInteger(gm) || gm < 1 || guardians.length < gm || guardians.length > GUARDIAN_ROSTER_MAX) {
      guardianBypassReason = 'Invalid guardian recovery dimensions';
      allGuardiansPq = false;
    } else {
      let classicGuardians = 0;
      let unresolvedGuardians = 0;
      for (const gKh of guardians) {
        const gSid = lookupScheme(gKh);
        if (gSid === undefined || !schemes[gSid] || schemes[gSid].keyBytes === null) {
          unresolvedGuardians++;
        } else if (!isEffectivePq(gSid)) {
          classicGuardians++;
        }
      }
      if (unresolvedGuardians > 0 || classicGuardians > 0) {
        allGuardiansPq = false;
      }
      if (unresolvedGuardians > 0) {
        guardianBypassReason = `Cannot verify guardian PQ completeness: ${unresolvedGuardians} guardian key(s) unresolved`;
      } else if (classicGuardians >= gm) {
        guardianBypassReason = `Classical guardian recovery bypass risk: ${classicGuardians} non-active-PQ guardian keys satisfy guardian M=${gm}`;
      }
    }
  }

  if (mode === 0) {
    const pqProtected = custodyIsPq && guardianBypassReason === null;
    const allKeysPq = pqProtected && allGuardiansPq && nonPqSessionCount === 0;
    const reason = !custodyIsPq
      ? (isPostQuantumScheme(custodySid, schemes)
        ? `Single-key custody uses non-Active PQ scheme #${custodySid} (rotation recommended)`
        : 'Single-key custody still uses a classical ECDSA scheme')
      : (guardianBypassReason ?? 'Single-key custody uses an active/configured post-quantum scheme');
    return {
      pqProtected,
      custodyIsPq,
      allKeysPq,
      hybridCoAuth: false,
      pqSecurityLevel: allKeysPq ? 'all_keys_pq' : (pqProtected ? 'pq_required' : (custodyIsPq ? 'pq_supported' : 'classic_only')),
      classicCount: custodyIsPq ? 0 : 1,
      thresholdM: 1,
      nonPqSessionCount,
      sessionWarning,
      reason,
    };
  }

  const members = Array.isArray(accountState.members) ? accountState.members : [];
  const thresholdM = Number(accountState.thresholdM);
  if (!Number.isInteger(thresholdM) || thresholdM < 1 || members.length < thresholdM || members.length > THRESHOLD_ROSTER_MAX) {
    return {
      pqProtected: false,
      custodyIsPq,
      allKeysPq: false,
      hybridCoAuth: false,
      pqSecurityLevel: 'classic_only',
      classicCount: 0,
      thresholdM: Number.isFinite(thresholdM) ? thresholdM : 0,
      nonPqSessionCount,
      sessionWarning,
      reason: 'Invalid M-of-N threshold dimensions',
    };
  }
  let classicCount = 0;
  let pqActiveCount = 0;
  let unresolved = 0;
  for (const kh of members) {
    const schemeId = lookupScheme(kh);
    if (schemeId === undefined || !schemes[schemeId] || schemes[schemeId].keyBytes === null) {
      unresolved++;
      continue;
    }
    if (!isEffectivePq(schemeId)) classicCount++;
    else pqActiveCount++;
  }
  if (unresolved > 0) {
    return {
      pqProtected: false,
      custodyIsPq,
      allKeysPq: false,
      hybridCoAuth: false,
      pqSecurityLevel: pqActiveCount > 0 ? 'pq_supported' : 'classic_only',
      classicCount,
      thresholdM,
      nonPqSessionCount,
      sessionWarning,
      reason: `Cannot verify PQ completeness: ${unresolved} roster member scheme(s) unresolved`,
    };
  }
  const rosterPqSafe = classicCount < thresholdM;
  const pqProtected = rosterPqSafe && guardianBypassReason === null;
  const hybridCoAuth = pqProtected && classicCount > 0 && pqActiveCount > 0 && pqActiveCount < thresholdM;
  const allKeysPq = pqProtected && custodyIsPq && classicCount === 0 && allGuardiansPq && nonPqSessionCount === 0;
  const pqSecurityLevel = allKeysPq
    ? 'all_keys_pq'
    : (hybridCoAuth
      ? 'hybrid_co_auth'
      : (pqProtected
        ? 'pq_required'
        : (pqActiveCount > 0 ? 'pq_supported' : 'classic_only')));
  const reason = !rosterPqSafe
    ? `Classical quorum bypass risk: ${classicCount} classical/retiring keys satisfy M=${thresholdM} without an active post-quantum signature`
    : (guardianBypassReason ?? `Every valid ${thresholdM}-of-${members.length} signing and admin quorum requires at least one post-quantum key (classicCount=${classicCount})`);
  return {
    pqProtected,
    custodyIsPq,
    allKeysPq,
    hybridCoAuth,
    pqSecurityLevel,
    classicCount,
    thresholdM,
    nonPqSessionCount,
    sessionWarning,
    reason,
  };
}

export function walletDerivationLayer(schemeId) {
  return schemeId === 1 || schemeId === 2 ? 'BIP32/SLIP-10' : 'neo-pq-seed/v1';
}

function normalizeBackupDerivation(raw, schemeId, label = 'derivation') {
  if (raw === undefined || raw === null) return null;
  if (typeof raw !== 'object' || Array.isArray(raw)) fail(`${label} must be an object`);
  const layer = walletDerivationLayer(schemeId);
  if (raw.layer !== undefined && raw.layer !== layer) fail(`${label}.layer must be '${layer}'`);
  return Object.freeze({
    layer,
    account: u32(raw.account, `${label}.account`),
    index: u32(raw.index, `${label}.index`),
  });
}

export function createPostRotationBackupRecord(
  { accountId, receivingAddress, schemeId, keyHash, networkMagic, epoch, derivation, memberDerivations },
  options = {},
) {
  const accBytes = accountId instanceof Uint8Array ? hash160(accountId, 'accountId') : fromDisplayHash160(accountId);
  const addrBytes = receivingAddress instanceof Uint8Array ? hash160(receivingAddress, 'receivingAddress') : fromDisplayHash160(receivingAddress);
  const khBytes = keyHash instanceof Uint8Array ? bytes(keyHash, 32, 'keyHash') : fromHex(keyHash, 32);
  const scheme = schemeProfile(Number(schemeId), options?.schemes);
  if (scheme.keyBytes === null) fail(`scheme ${scheme.id} (${scheme.name}) cannot hold custody`);
  const normalizedMembers = Array.isArray(memberDerivations)
    ? Object.freeze(memberDerivations.map((entry, idx) => {
      if (!entry || typeof entry !== 'object') fail(`memberDerivations[${idx}] must be an object`);
      const mKh = entry.keyHash instanceof Uint8Array ? bytes(entry.keyHash, 32, `memberDerivations[${idx}].keyHash`) : fromHex(entry.keyHash, 32);
      const mSid = u8(entry.schemeId, `memberDerivations[${idx}].schemeId`);
      return Object.freeze({
        keyHash: toHex(mKh),
        schemeId: mSid,
        ...normalizeBackupDerivation(entry, mSid, `memberDerivations[${idx}]`),
      });
    }))
    : Object.freeze([]);
  return Object.freeze({
    schema: 'neo-sa-backup/v1',
    accountId: toDisplayHash160(accBytes),
    accountIdWireHex: toHex(accBytes),
    receivingAddress: toDisplayHash160(addrBytes),
    custodySchemeId: Number(schemeId),
    custodyKeyHash: toHex(khBytes),
    networkMagic: networkMagic === undefined ? null : u32(networkMagic, 'networkMagic'),
    epoch: epoch === undefined ? null : toU64(epoch, 'epoch').toString(),
    derivation: normalizeBackupDerivation(derivation, Number(schemeId)),
    memberDerivations: normalizedMembers,
  });
}

// ============================================================================
// Layer 2 Hardware Signer Protocol Helpers (nep-pq-hardware-signer §1..§4)
// ============================================================================

const HARDWARE_MAGIC_BYTES = Uint8Array.of(0x53, 0x41); // ASCII("SA")
const ADMIN_ACTION_NAMES = Object.freeze({
  [ACTION_ROTATE]: 'Rotate',
  [ACTION_PROPOSE_THRESHOLD]: 'ProposeThreshold',
  [ACTION_CANCEL_THRESHOLD]: 'CancelThreshold',
  [ACTION_GRANT_SESSION]: 'GrantSession',
  [ACTION_REVOKE_SESSION]: 'RevokeSession',
  [ACTION_SET_GUARDIANS]: 'SetGuardians',
  [ACTION_CANCEL_RECOVERY]: 'CancelRecovery',
  [ACTION_REVOKE_ALL_SESSIONS]: 'RevokeAllSessions',
});

const be16 = (n, label) => {
  if (typeof n !== 'number' || !Number.isInteger(n) || n < 0 || n > 0xffff) fail(`${label} must fit UInt16`);
  return b((n >>> 8) & 0xff, n & 0xff);
};

/**
 * Validates a hardware signer capability object per `nep-pq-hardware-signer` §1.1–§1.2:
 * enforces `{1, 2, 3, 4, 6, 7}` membership, self-consistency against scheme wire sizes,
 * PQ firmware authentication flag, and unauthenticated classic-only `[1, 2]` downgrade floor.
 */
export function validateHardwareSignerCapability(capability, options = {}) {
  if (!capability || typeof capability !== 'object' || Array.isArray(capability)) {
    fail('hardware capability must be an object');
  }
  const schemeRegistry = options?.schemes ?? SCHEMES;
  const {
    schemes,
    maxWitnessBytes,
    maxInvocationBytes,
    maxPreimageBytes,
    supportsStreamingHash,
    firmwarePqVerified,
  } = capability;
  if (!Array.isArray(schemes) || schemes.length === 0) {
    fail('hardware capability.schemes must be a non-empty array');
  }
  if (
    !Number.isSafeInteger(maxWitnessBytes) || maxWitnessBytes < 66
    || !Number.isSafeInteger(maxInvocationBytes) || maxInvocationBytes < 67 || maxInvocationBytes > WITNESS_INVOCATION_MAX_BYTES
    || !Number.isSafeInteger(maxPreimageBytes) || maxPreimageBytes < 37
  ) {
    fail('hardware capability byte limits are invalid or out of bounds');
  }
  if (typeof supportsStreamingHash !== 'boolean' || typeof firmwarePqVerified !== 'boolean') {
    fail('hardware capability supportsStreamingHash and firmwarePqVerified must be booleans');
  }
  const seen = new Set();
  for (const sid of schemes) {
    if (!Number.isInteger(sid) || sid < 1 || sid > 255 || sid === 5 || !schemeRegistry[sid] || schemeRegistry[sid].keyBytes === null) {
      fail(`hardware capability advertises prohibited or unknown schemeId ${sid}`);
    }
    if (seen.has(sid)) fail(`hardware capability contains duplicate schemeId ${sid}`);
    seen.add(sid);
    const scheme = schemeRegistry[sid];
    const pkItemLen = pushEncodedLength(scheme.keyBytes);
    const sigItemLen = pushEncodedLength(scheme.signatureBytes);
    const schemePushLen = sid <= 16 ? 1 : sid <= 127 ? 2 : 3;
    const trackAInvLen = schemePushLen + pkItemLen + sigItemLen;
    if (maxWitnessBytes < sigItemLen || maxWitnessBytes < pkItemLen) {
      fail(`hardware capability self-contradiction: scheme ${sid} item (${Math.max(pkItemLen, sigItemLen)} B) exceeds maxWitnessBytes (${maxWitnessBytes} B)`);
    }
    if (maxInvocationBytes < trackAInvLen) {
      fail(`hardware capability self-contradiction: scheme ${sid} Track A invocation (${trackAInvLen} B) exceeds maxInvocationBytes (${maxInvocationBytes} B)`);
    }
  }
  const authenticated = options?.authenticated !== false;
  const advertisesPq = schemes.some((sid) => isPostQuantumScheme(sid, schemeRegistry));
  if (authenticated && advertisesPq && !firmwarePqVerified) {
    fail('hardware device advertising post-quantum schemes MUST have firmwarePqVerified === true');
  }
  const effectiveSchemes = authenticated ? [...schemes] : schemes.filter((sid) => sid === 1 || sid === 2);
  if (effectiveSchemes.length === 0) {
    fail('unauthenticated hardware device has no classic fallback schemes ([1, 2])');
  }
  const downgradedToClassic = !authenticated && advertisesPq;
  return Object.freeze({
    valid: true,
    authenticated,
    downgradedToClassic,
    effectiveSchemes: Object.freeze(effectiveSchemes),
    maxWitnessBytes,
    maxInvocationBytes,
    maxPreimageBytes,
    supportsStreamingHash,
    firmwarePqVerified,
    warning: !authenticated
      ? 'Unauthenticated capability declaration downgraded to classic-only ([1, 2]); PQ signing disabled'
      : null,
  });
}

/**
 * Deterministic pre-flight check before dispatching a hardware signing ceremony (`nep-pq-hardware-signer` §1.2).
 */
export function assertHardwareSigningPreflight(capability, request, options = {}) {
  const cap = validateHardwareSignerCapability(capability, options);
  const schemeRegistry = options?.schemes ?? SCHEMES;
  if (!request || typeof request !== 'object') fail('hardware signing preflight requires a request object');
  const sid = u8(request.schemeId, 'request.schemeId');
  if (request.track !== undefined && request.track !== 'A' && request.track !== 'B') {
    fail(`hardware signing preflight track must be 'A' or 'B' (got ${request.track})`);
  }
  if (!cap.effectiveSchemes.includes(sid)) {
    fail(`scheme ${sid} is not permitted on this hardware session (effectiveSchemes=[${cap.effectiveSchemes.join(',')}])`);
  }
  const intent = request.intent ?? null;
  if (intent !== null && !['spend', 'migrate', 'register', 'bootstrap', 'rotate_target'].includes(intent)) {
    fail(`hardware signing preflight intent '${intent}' is unsupported`);
  }
  const scheme = schemeProfile(sid, schemeRegistry);
  let retiringWarning = null;
  if (options?.schemeStatuses) {
    const rawStatus = options.schemeStatuses[sid];
    const status = rawStatus === undefined ? -1 : Number(rawStatus);
    if (status === 2) {
      if (intent === 'register' || intent === 'bootstrap' || intent === 'rotate_target') {
        fail(`scheme ${sid} is Retiring (2) and cannot be used for ${intent}`);
      }
      const allowRetiring = options?.allowRetiring === true || intent === 'spend' || intent === 'migrate';
      if (!allowRetiring) {
        fail(`scheme ${sid} is not Active on target network (status=${status})`);
      }
      retiringWarning = 'RETIRING SCHEME — MIGRATE';
    } else if (status !== 1 && !(options?.allowReserved === true && status === 0)) {
      fail(`scheme ${sid} is not Active on target network (status=${status})`);
    }
  } else if (scheme.launchStatus !== 'Active' && options?.allowReserved !== true) {
    fail(`scheme ${sid} (${scheme.name}) is Reserved at launch without live schemeStatuses`);
  }
  const defaultWitnessBytes = pushEncodedLength(scheme.signatureBytes);
  const schemePushLen = sid <= 16 ? 1 : sid <= 127 ? 2 : 3;
  const defaultInvBytes = request.track === 'B'
    ? pushEncodedLength(1 + scheme.signatureBytes)
    : schemePushLen + pushEncodedLength(scheme.keyBytes) + pushEncodedLength(scheme.signatureBytes);
  const domainDefaultPreimage = request.domain === 'Dnative'
    ? 37
    : request.domain === 'DsaTx'
      ? 102
      : request.domain === 'DsaAdmin' || request.domain === 'DsaGuardian'
        ? 103
        : request.domain === 'DsaMsg'
          ? 134
          : 105;
  const witnessBytes = request.witnessBytes === undefined ? defaultWitnessBytes : u32(request.witnessBytes, 'witnessBytes');
  const invocationBytes = request.invocationBytes === undefined ? defaultInvBytes : u32(request.invocationBytes, 'invocationBytes');
  const preimageBytes = request.preimageBytes === undefined ? domainDefaultPreimage : u32(request.preimageBytes, 'preimageBytes');
  if (witnessBytes > cap.maxWitnessBytes) {
    fail(`requested witness item (${witnessBytes} B) exceeds device maxWitnessBytes (${cap.maxWitnessBytes} B)`);
  }
  if (invocationBytes > cap.maxInvocationBytes || invocationBytes > WITNESS_INVOCATION_MAX_BYTES) {
    fail(`requested invocation (${invocationBytes} B) exceeds device maxInvocationBytes (${cap.maxInvocationBytes} B)`);
  }
  if (preimageBytes > cap.maxPreimageBytes && !cap.supportsStreamingHash) {
    fail(`requested preimage (${preimageBytes} B) exceeds device maxPreimageBytes (${cap.maxPreimageBytes} B) without streaming hash`);
  }
  return Object.freeze({ ...cap, retiringWarning });
}

function resolveTransportUsableBytes(transport) {
  if (typeof transport === 'number' && Number.isInteger(transport) && transport >= 16 && transport <= 65519) {
    return transport;
  }
  const key = String(transport ?? 'APDU').toUpperCase();
  const spec = HARDWARE_TRANSPORTS[key];
  if (!spec) fail(`unknown hardware transport "${transport}" (expected HID, APDU, BLE, or QR)`);
  return spec.usablePayloadBytes;
}

/**
 * Encodes a payload into 16-byte framed chunks per `nep-pq-hardware-signer` §3.1:
 * `ASCII("SA") || U32BE(sessionId) || U32BE(totalBytes) || U16BE(totalChunks) || U16BE(chunkIndex) || U16BE(chunkLen) || chunkPayload`.
 */
export function encodeHardwareFrames(payload, options = {}) {
  if (!(payload instanceof Uint8Array) || payload.length === 0) {
    fail('encodeHardwareFrames requires a non-empty Uint8Array payload');
  }
  const usable = resolveTransportUsableBytes(options?.transport);
  const sessionId = options?.sessionId === undefined ? 1 : u32(options.sessionId, 'sessionId');
  const totalBytes = payload.length;
  const totalChunks = Math.ceil(totalBytes / usable);
  if (totalChunks > 0xffff) fail('payload exceeds 65,535 hardware chunks');
  const frames = [];
  for (let i = 0; i < totalChunks; i++) {
    const start = i * usable;
    const slice = payload.subarray(start, Math.min(totalBytes, start + usable));
    frames.push(concat(
      HARDWARE_MAGIC_BYTES,
      be32(sessionId, 'sessionId'),
      be32(totalBytes, 'totalBytes'),
      be16(totalChunks, 'totalChunks'),
      be16(i, 'chunkIndex'),
      be16(slice.length, 'chunkLen'),
      slice,
    ));
  }
  return Object.freeze(frames);
}

// ============================================================================
// Crypto Factory (hashes, script addresses, signing domains, verifier adapters)
// ============================================================================

export function createSmartAccountCrypto({
  sha256,
  ripemd160,
  verifyEcdsa,
  verifyMlDsa65,
  verifySlhDsa128s,
  verifiers = {},
  schemes: customSchemes,
}) {
  if (typeof sha256 !== 'function' || typeof ripemd160 !== 'function') {
    fail('createSmartAccountCrypto requires sha256 and ripemd160 functions');
  }
  const schemeRegistry = customSchemes ? createSchemeRegistry(customSchemes) : SCHEMES;
  const hashBytes = (value) => Uint8Array.from(sha256(value));
  const scriptHash = (script) => Uint8Array.from(ripemd160(hashBytes(script)));

  const keyHash = (schemeId, publicKey) =>
    hashBytes(encodeTaggedPublicKey(schemeId, publicKey, { schemes: schemeRegistry }));

  /** Unified Track A + Track B public key commitment: `SHA256(U8(schemeId) || publicKey)`. */
  const computeCommitment = (schemeId, publicKey) => keyHash(schemeId, publicKey);

  const nativeUnifiedAddress = (schemeIdOrCommitment, publicKeyOrIsCommitment = false) => {
    const c = publicKeyOrIsCommitment === true
      ? bytes(schemeIdOrCommitment, 32, 'commitment')
      : computeCommitment(schemeIdOrCommitment, publicKeyOrIsCommitment);
    return scriptHash(nativeUnifiedScript(c));
  };

  const thresholdGenesisHash = (thresholdM, memberKeyHashes) => {
    const sorted = normalizeThresholdMembers(thresholdM, memberKeyHashes);
    if (sorted.length === 0) fail('threshold genesis requires M >= 1');
    return hashBytes(concat(
      b(THRESHOLD_GENESIS_DOMAIN, u8(thresholdM, 'thresholdM'), sorted.length),
      ...sorted,
    ));
  };

  const thresholdGenesisAccountId = (thresholdM, memberKeyHashes) =>
    accountIdFromKeyHash(thresholdGenesisHash(thresholdM, memberKeyHashes));

  const nativeDigest = (networkMagic, rawTxHash32, schemeId) => {
    const s = u8(schemeId, 'schemeId');
    const scheme = schemeProfile(s, schemeRegistry);
    if (scheme.keyBytes === null) fail(`scheme ${s} (${scheme.name}) cannot sign`);
    const preimage = concat(le32(networkMagic, 'networkMagic'), bytes(rawTxHash32, 32, 'rawTxHash'), b(s));
    return hashBytes(preimage);
  };

  /** Off-chain Track A message envelope Dmsg (neo-native-msg/v1) per nep-smartaccount-client-interop. */
  const nativeMessageDigest = (networkMagic, schemeId, appId, message) => {
    const s = u8(schemeId, 'schemeId');
    const scheme = schemeProfile(s, schemeRegistry);
    if (scheme.keyBytes === null) fail(`scheme ${s} (${scheme.name}) cannot sign`);
    const appIdBytes = typeof appId === 'string'
      ? utf8.encode(appId)
      : appId instanceof Uint8Array
        ? appId
        : fail('appId must be a string or Uint8Array');
    if (appIdBytes.length < 1 || appIdBytes.length > APP_DOMAIN_MAX_BYTES) {
      fail(`appId must be 1..${APP_DOMAIN_MAX_BYTES} bytes`);
    }
    const msgBytes = typeof message === 'string'
      ? utf8.encode(message)
      : message instanceof Uint8Array
        ? message
        : fail('message must be a string or Uint8Array');
    const preimage = concat(
      le32(networkMagic, 'networkMagic'),
      b(17),
      utf8.encode('neo-native-msg/v1'),
      b(s),
      be32(appIdBytes.length, 'appIdLen'),
      appIdBytes,
      msgBytes,
    );
    return hashBytes(preimage);
  };

  const accountIdFromKeyHash = (kh) => {
    const id = bytes(kh, 32, 'keyHash').subarray(0, 20);
    if (!id.some(Boolean)) fail('derived accountId cannot be zero');
    return Uint8Array.from(id);
  };

  const proxyAddress = (accountId) => scriptHash(proxyScript(accountId));

  // Identity is fixed at genesis. Current signing credentials are resolved separately.
  const accountIdentity = (accountId) => {
    const verificationScript = proxyScript(accountId);
    return Object.freeze({ accountId, receivingAddress: scriptHash(verificationScript), verificationScript });
  };

  const resolveAccountIdentity = (input) => {
    const { initialPublicKey, accountId } = input ?? {};
    if ((initialPublicKey === undefined) === (accountId === undefined))
      fail('supply exactly one of initialPublicKey or accountId');
    if (accountId !== undefined) return accountIdentity(Uint8Array.from(hash160(accountId, 'accountId')));
    checkTaggedPublicKey(initialPublicKey, schemeRegistry);
    return accountIdentity(accountIdFromKeyHash(hashBytes(initialPublicKey)));
  };

  const txDigest = (networkMagic, accountId, epoch, rosterGen, rawTxHash32) => {
    const preimage = concat(
      TX_DOMAIN_PREFIX,
      b(PROTOCOL_VERSION),
      le32(networkMagic, 'networkMagic'),
      CORE_BYTES,
      hash160(accountId, 'accountId'),
      be64(toU64(epoch, 'epoch'), 'epoch'),
      be64(toU64(rosterGen, 'rosterGen'), 'rosterGen'),
      bytes(rawTxHash32, 32, 'rawTxHash'),
    );
    return hashBytes(preimage);
  };

  const scopedActionDigest = (prefix, networkMagic, accountId, counterA, counterB, tag, payloadHash32) => {
    const preimage = concat(
      prefix,
      b(PROTOCOL_VERSION),
      le32(networkMagic, 'networkMagic'),
      CORE_BYTES,
      hash160(accountId, 'accountId'),
      be64(toU64(counterA, 'counterA'), 'counterA'),
      be64(toU64(counterB, 'counterB'), 'counterB'),
      b(tag),
      bytes(payloadHash32, 32, 'payloadHash'),
    );
    return hashBytes(preimage);
  };

  const adminDigest = (networkMagic, accountId, epoch, rosterGen, actionTag, payloadHash32) => {
    const tag = u8(actionTag, 'actionTag');
    if (
      tag !== ACTION_ROTATE
      && tag !== ACTION_PROPOSE_THRESHOLD
      && tag !== ACTION_CANCEL_THRESHOLD
      && tag !== ACTION_GRANT_SESSION
      && tag !== ACTION_REVOKE_SESSION
      && tag !== ACTION_SET_GUARDIANS
      && tag !== ACTION_CANCEL_RECOVERY
      && tag !== ACTION_REVOKE_ALL_SESSIONS
    ) {
      fail(`invalid admin action tag ${tag}`);
    }
    return scopedActionDigest(ADMIN_DOMAIN_PREFIX, networkMagic, accountId, epoch, rosterGen, tag, payloadHash32);
  };

  const guardianDigest = (networkMagic, accountId, epoch, guardianGen, actionTag, payloadHash32) => {
    const tag = u8(actionTag, 'actionTag');
    if (tag !== GUARDIAN_ACTION_INITIATE_RECOVERY) {
      fail(`invalid guardian action tag ${tag}`);
    }
    return scopedActionDigest(GUARDIAN_DOMAIN_PREFIX, networkMagic, accountId, epoch, guardianGen, tag, payloadHash32);
  };

  const messageDigest = (networkMagic, accountId, epoch, rosterGen, appDomain, payloadHash32) => {
    const domainBytes = typeof appDomain === 'string'
      ? utf8.encode(appDomain)
      : appDomain instanceof Uint8Array
        ? appDomain
        : fail('appDomain must be a string or Uint8Array');
    if (domainBytes.length < 1 || domainBytes.length > APP_DOMAIN_MAX_BYTES) {
      fail(`appDomain must be 1..${APP_DOMAIN_MAX_BYTES} bytes`);
    }
    const preimage = concat(
      MSG_DOMAIN_PREFIX,
      b(PROTOCOL_VERSION),
      le32(networkMagic, 'networkMagic'),
      CORE_BYTES,
      hash160(accountId, 'accountId'),
      be64(toU64(epoch, 'epoch'), 'epoch'),
      be64(toU64(rosterGen, 'rosterGen'), 'rosterGen'),
      hashBytes(domainBytes),
      bytes(payloadHash32, 32, 'payloadHash'),
    );
    return hashBytes(preimage);
  };

  const rotatePayloadHash = (newSchemeId, newKeyHash32, expiryBlock) => {
    const scheme = schemeProfile(newSchemeId, schemeRegistry);
    if (scheme.keyBytes === null) fail(`scheme ${newSchemeId} (${scheme.name}) cannot hold custody`);
    return hashBytes(concat(
      b(u8(newSchemeId, 'newSchemeId')),
      bytes(newKeyHash32, 32, 'newKeyHash'),
      le32(expiryBlock, 'expiryBlock'),
    ));
  };

  const normalizeThresholdMembers = (thresholdM, members) => {
    if (!Array.isArray(members)) fail('members must be an array');
    const m = u8(thresholdM, 'thresholdM');
    if (m === 0) {
      if (members.length !== 0) fail('thresholdM == 0 requires empty members list');
      return [];
    }
    if (m < 1 || members.length < m || members.length > THRESHOLD_ROSTER_MAX) {
      fail(`threshold requires 1 <= M <= N <= ${THRESHOLD_ROSTER_MAX}`);
    }
    const sorted = members.map((k, idx) => bytes(k, 32, `members[${idx}]`)).sort(compareBytes);
    for (let i = 1; i < sorted.length; i++) {
      if (compareBytes(sorted[i - 1], sorted[i]) === 0) fail('duplicate member keyHash');
    }
    return sorted;
  };

  const proposeThresholdPayloadHash = (expiryBlock, thresholdM, members) => {
    const sorted = normalizeThresholdMembers(thresholdM, members);
    return hashBytes(concat(
      le32(expiryBlock, 'expiryBlock'),
      b(u8(thresholdM, 'thresholdM'), u8(sorted.length, 'memberCount')),
      ...sorted,
    ));
  };

  const rotateDigest = (networkMagic, accountId, epoch, rosterGen, newSchemeId, newKeyHash32, expiryBlock) =>
    adminDigest(networkMagic, accountId, epoch, rosterGen, ACTION_ROTATE,
      rotatePayloadHash(newSchemeId, newKeyHash32, expiryBlock));

  const proposeThresholdDigest = (networkMagic, accountId, epoch, rosterGen, expiryBlock, thresholdM, members) =>
    adminDigest(networkMagic, accountId, epoch, rosterGen, ACTION_PROPOSE_THRESHOLD,
      proposeThresholdPayloadHash(expiryBlock, thresholdM, members));

  const cancelThresholdDigest = (networkMagic, accountId, epoch, rosterGen, rid32) =>
    adminDigest(networkMagic, accountId, epoch, rosterGen, ACTION_CANCEL_THRESHOLD, bytes(rid32, 32, 'rid'));

  const grantSessionPayloadHash = (
    sessionKeyHash32,
    scopeMode,
    allowedContract,
    validUntilBlock,
    maxFeePerTx,
    expiryBlock,
    sessionEpoch,
  ) => {
    if (sessionEpoch === undefined) fail('sessionEpoch is required for grantSessionPayloadHash');
    const mode = u8(scopeMode, 'scopeMode');
    if (mode !== SESSION_SCOPE_DIRECT_CONTRACT && mode !== SESSION_SCOPE_CALLED_BY_GUARD) {
      fail(`invalid session scopeMode ${scopeMode}`);
    }
    const target = allowedContract instanceof Uint8Array
      ? hash160(allowedContract, 'allowedContract')
      : fromDisplayHash160(allowedContract);
    hash160(target, 'allowedContract');
    if (compareBytes(target, CORE_BYTES) === 0) {
      fail('allowedContract cannot equal SmartAccount core');
    }
    const validUntil = u32(validUntilBlock, 'validUntilBlock');
    if (validUntil < 1) fail('validUntilBlock must be >= 1');
    const fee = uint(toU64(maxFeePerTx, 'maxFeePerTx'), (1n << 63n) - 1n, 'maxFeePerTx', 1n);
    const sessEpoch = toU64(sessionEpoch, 'sessionEpoch');
    return hashBytes(concat(
      bytes(sessionKeyHash32, 32, 'sessionKeyHash'),
      b(mode),
      target,
      le32(validUntil, 'validUntilBlock'),
      le64(fee, 'maxFeePerTx'),
      le32(expiryBlock, 'expiryBlock'),
      be64(sessEpoch, 'sessionEpoch'),
    ));
  };

  const grantSessionDigest = (
    networkMagic,
    accountId,
    epoch,
    rosterGen,
    sessionKeyHash32,
    scopeMode,
    allowedContract,
    validUntilBlock,
    maxFeePerTx,
    expiryBlock,
    sessionEpoch,
  ) => {
    const target = allowedContract instanceof Uint8Array
      ? hash160(allowedContract, 'allowedContract')
      : fromDisplayHash160(allowedContract);
    if (compareBytes(target, proxyAddress(accountId)) === 0) {
      fail('allowedContract cannot equal account proxyAddress');
    }
    return adminDigest(
      networkMagic,
      accountId,
      epoch,
      rosterGen,
      ACTION_GRANT_SESSION,
      grantSessionPayloadHash(sessionKeyHash32, scopeMode, target, validUntilBlock, maxFeePerTx, expiryBlock, sessionEpoch),
    );
  };

  const revokeSessionPayloadHash = (sessionKeyHash32, expiryBlock) =>
    hashBytes(concat(bytes(sessionKeyHash32, 32, 'sessionKeyHash'), le32(expiryBlock, 'expiryBlock')));

  const revokeSessionDigest = (networkMagic, accountId, epoch, rosterGen, sessionKeyHash32, expiryBlock) =>
    adminDigest(
      networkMagic,
      accountId,
      epoch,
      rosterGen,
      ACTION_REVOKE_SESSION,
      revokeSessionPayloadHash(sessionKeyHash32, expiryBlock),
    );

  const revokeAllSessionsPayloadHash = (expiryBlock, sessionEpoch) =>
    hashBytes(concat(le32(expiryBlock, 'expiryBlock'), be64(toU64(sessionEpoch, 'sessionEpoch'), 'sessionEpoch')));

  const revokeAllSessionsDigest = (networkMagic, accountId, epoch, rosterGen, expiryBlock, sessionEpoch) =>
    adminDigest(
      networkMagic,
      accountId,
      epoch,
      rosterGen,
      ACTION_REVOKE_ALL_SESSIONS,
      revokeAllSessionsPayloadHash(expiryBlock, sessionEpoch),
    );

  const setGuardiansPayloadHash = (expiryBlock, guardianGen, guardianThresholdM, guardians) => {
    if (guardians === undefined) {
      fail('setGuardiansPayloadHash requires (expiryBlock, guardianGen, guardianThresholdM, guardians)');
    }
    const sorted = sortRosterCanonical(guardianThresholdM, guardians, GUARDIAN_ROSTER_MAX, 'guardian');
    return hashBytes(concat(
      le32(expiryBlock, 'expiryBlock'),
      be64(toU64(guardianGen, 'guardianGen'), 'guardianGen'),
      b(u8(guardianThresholdM, 'guardianThresholdM'), u8(sorted.length, 'guardianCount')),
      ...sorted,
    ));
  };

  const setGuardiansDigest = (networkMagic, accountId, epoch, rosterGen, expiryBlock, guardianGen, guardianThresholdM, guardians) =>
    adminDigest(
      networkMagic,
      accountId,
      epoch,
      rosterGen,
      ACTION_SET_GUARDIANS,
      setGuardiansPayloadHash(expiryBlock, guardianGen, guardianThresholdM, guardians),
    );

  const initiateRecoveryPayloadHash = (newSchemeId, newKeyHash32, expiryBlock) =>
    rotatePayloadHash(newSchemeId, newKeyHash32, expiryBlock);

  const initiateRecoveryDigest = (networkMagic, accountId, epoch, guardianGen, newSchemeId, newKeyHash32, expiryBlock) =>
    guardianDigest(
      networkMagic,
      accountId,
      epoch,
      guardianGen,
      GUARDIAN_ACTION_INITIATE_RECOVERY,
      initiateRecoveryPayloadHash(newSchemeId, newKeyHash32, expiryBlock),
    );

  const cancelRecoveryDigest = (networkMagic, accountId, epoch, rosterGen, rid32) =>
    adminDigest(networkMagic, accountId, epoch, rosterGen, ACTION_CANCEL_RECOVERY, bytes(rid32, 32, 'rid'));

  const buildOffchainLoginChallenge = ({ networkMagic, accountId, epoch, rosterGen, domain, nonce }) => {
    if (typeof domain !== 'string' || domain.length === 0) fail('login domain must be a non-empty string');
    if (typeof nonce !== 'string' || nonce.length === 0) fail('login nonce must be a non-empty string');
    const acc = hash160(accountId, 'accountId');
    const domainBytes = utf8.encode(domain);
    const nonceBytes = utf8.encode(nonce);
    if (domainBytes.length > APP_DOMAIN_MAX_BYTES) fail(`login domain exceeds ${APP_DOMAIN_MAX_BYTES} bytes`);
    if (nonceBytes.length > APP_DOMAIN_MAX_BYTES) fail(`login nonce exceeds ${APP_DOMAIN_MAX_BYTES} bytes`);
    const e64 = toU64(epoch, 'epoch');
    const rg64 = toU64(rosterGen, 'rosterGen');
    const challengeHash = hashBytes(concat(
      utf8.encode('NeoSA/Login'),
      le32(networkMagic, 'networkMagic'),
      CORE_BYTES,
      acc,
      be64(e64, 'epoch'),
      be64(rg64, 'rosterGen'),
      le16(domainBytes.length, 'domain length'),
      domainBytes,
      le16(nonceBytes.length, 'nonce length'),
      nonceBytes,
    ));
    const signingDigest = messageDigest(networkMagic, acc, e64, rg64, domain, challengeHash);
    return Object.freeze({
      networkMagic: u32(networkMagic, 'networkMagic'),
      accountId: acc,
      epoch: e64,
      rosterGen: rg64,
      domain,
      nonce,
      challengeHash,
      signingDigest,
    });
  };

  const verifySignature = (schemeId, message32, signature, publicKey, adapters = {}) => {
    const activeRegistry = adapters?.schemes ?? schemeRegistry;
    const scheme = schemeProfile(schemeId, activeRegistry);
    if (scheme.keyBytes === null || scheme.signatureBytes === null) {
      fail(`scheme ${schemeId} (${scheme.name}) has no concrete verifier`);
    }
    bytes(message32, 32, 'message32');
    bytes(publicKey, scheme.keyBytes, `scheme ${schemeId} publicKey`);
    bytes(signature, scheme.signatureBytes, `scheme ${schemeId} signature`);
    const customFn = adapters?.verifiers?.[schemeId] ?? verifiers?.[schemeId];
    if (typeof customFn === 'function') {
      return Boolean(customFn(signature, message32, publicKey, schemeId));
    }
    if (schemeId === 1 || schemeId === 2) {
      const fn = adapters.verifyEcdsa ?? verifyEcdsa;
      if (typeof fn !== 'function') fail('ECDSA verifier not configured');
      return Boolean(fn(schemeId, signature, message32, publicKey));
    }
    if (schemeId === 4) {
      const fn = adapters.verifyMlDsa65 ?? verifyMlDsa65;
      if (typeof fn !== 'function') fail('ML-DSA-65 verifier not configured');
      return Boolean(fn(signature, message32, publicKey));
    }
    if (schemeId === 7) {
      const fn = adapters.verifySlhDsa128s ?? verifySlhDsa128s;
      if (typeof fn !== 'function') fail('SLH-DSA-SHA2-128s verifier not configured');
      return Boolean(fn(signature, message32, publicKey));
    }
    fail(`no local verifier wired for scheme ${schemeId} (${scheme.name})`);
  };

  const verifyNativeOffchainMessage = (
    { networkMagic, schemeId, appId, message, publicKey, signature, expectedAddress },
    adapters = {},
  ) => {
    const sid = u8(schemeId, 'schemeId');
  if (sid === 0 || sid === 5) fail(`schemeId ${sid} is invalid or prohibited`);
    const activeRegistry = adapters?.schemes ?? schemeRegistry;
    const scheme = schemeProfile(sid, activeRegistry);
    if (scheme.keyBytes === null || scheme.signatureBytes === null) {
      fail(`scheme ${sid} (${scheme.name}) cannot verify off-chain messages`);
    }
    bytes(publicKey, scheme.keyBytes, `scheme ${sid} publicKey`);
    bytes(signature, scheme.signatureBytes, `scheme ${sid} signature`);
    const derivedAddr = nativeUnifiedAddress(sid, publicKey);
    if (expectedAddress !== undefined && expectedAddress !== null) {
      const targetAddr = expectedAddress instanceof Uint8Array
        ? hash160(expectedAddress, 'expectedAddress')
        : fromDisplayHash160(expectedAddress);
      if (compareBytes(derivedAddr, targetAddr) !== 0) return false;
    }
    const dmsg = nativeMessageDigest(networkMagic, sid, appId, message);
    return verifySignature(sid, dmsg, signature, publicKey, adapters);
  };

  const decodeDisplaySafeText = (value, label, maxBytes = APP_DOMAIN_MAX_BYTES) => {
    let text;
    let rawBytes;
    if (typeof value === 'string') {
      text = value;
      rawBytes = utf8.encode(text);
    } else if (value instanceof Uint8Array) {
      rawBytes = value;
      text = new TextDecoder('utf-8', { fatal: true }).decode(rawBytes);
    } else {
      fail(`${label} must be a UTF-8 string or Uint8Array`);
    }
    if (rawBytes.length < 1 || rawBytes.length > maxBytes) {
      fail(`${label} must be 1..${maxBytes} bytes`);
    }
    if (/[\uD800-\uDFFF]/.test(text)) {
      fail(`${label} contains lone UTF-16 surrogates`);
    }
    if (/[\x00-\x1F\x7F-\x9F\u202A-\u202E\u2066-\u2069\u200E\u200F\u061C]/.test(text)) {
      fail(`${label} contains forbidden control or bidirectional override characters`);
    }
    return { text, rawBytes };
  };

  const buildClearSigningPacket = (request, options = {}) => {
    if (!request || typeof request !== 'object' || Array.isArray(request)) {
      fail('clear-signing request must be an object');
    }
    if (request.rawDigest !== undefined || typeof request.domain !== 'string') {
      fail('blind raw-digest consensus signing is prohibited (nep-pq-hardware-signer §2.1)');
    }
    const activeRegistry = options?.schemes ?? schemeRegistry;
    const sid = u8(request.schemeId, 'schemeId');
    const scheme = schemeProfile(sid, activeRegistry);
    if (scheme.keyBytes === null) fail(`scheme ${sid} (${scheme.name}) cannot sign`);
    const magic = u32(request.networkMagic, 'networkMagic');
    const scriptParsed = request.scriptParsed !== false;
    const hashOnlyWarning = scriptParsed ? null : 'Unparsed Script / Hash-Only Confirmation';

    switch (request.domain) {
      case 'Dnative': {
        const rawTxHash = bytes(request.rawTxHash, 32, 'rawTxHash');
        const preimage = concat(le32(magic, 'networkMagic'), rawTxHash, b(sid));
        const signingDigest = hashBytes(preimage);
        return Object.freeze({
          domain: 'Dnative',
          schemeId: sid,
          preimageBytes: preimage.length,
          preimage,
          signingDigest,
          warning: hashOnlyWarning,
          displayFields: Object.freeze({
            networkMagic: magic,
            schemeId: sid,
            schemeName: scheme.name,
            txHash: toDisplayHash256(rawTxHash),
            warning: hashOnlyWarning,
          }),
        });
      }
      case 'DsaTx': {
        const acc = hash160(request.accountId, 'accountId');
        const ep = toU64(request.epoch, 'epoch');
        const rg = toU64(request.rosterGen, 'rosterGen');
        const rawTxHash = bytes(request.rawTxHash, 32, 'rawTxHash');
        const preimage = concat(
          TX_DOMAIN_PREFIX,
          b(PROTOCOL_VERSION),
          le32(magic, 'networkMagic'),
          CORE_BYTES,
          acc,
          be64(ep, 'epoch'),
          be64(rg, 'rosterGen'),
          rawTxHash,
        );
        const signingDigest = hashBytes(preimage);
        return Object.freeze({
          domain: 'DsaTx',
          schemeId: sid,
          preimageBytes: preimage.length,
          preimage,
          signingDigest,
          warning: hashOnlyWarning,
          displayFields: Object.freeze({
            networkMagic: magic,
            coreHash: CORE_HASH,
            accountId: toDisplayHash160(acc),
            proxyAddress: toDisplayHash160(proxyAddress(acc)),
            epoch: ep.toString(),
            rosterGen: rg.toString(),
            txHash: toDisplayHash256(rawTxHash),
            warning: hashOnlyWarning,
          }),
        });
      }
      case 'DsaAdmin': {
        const acc = hash160(request.accountId, 'accountId');
        const ep = toU64(request.epoch, 'epoch');
        const rg = toU64(request.rosterGen, 'rosterGen');
        const tag = u8(request.actionTag, 'actionTag');
        const actionName = ADMIN_ACTION_NAMES[tag];
        if (!actionName) fail(`invalid DsaAdmin actionTag ${tag}`);
        let payloadHash;
        let actionParams;
        if (tag === ACTION_ROTATE) {
          const targetScheme = schemeProfile(request.newSchemeId, activeRegistry);
          if (targetScheme.keyBytes === null) {
            fail(`rotate target scheme ${request.newSchemeId} (${targetScheme.name}) cannot hold custody`);
          }
          payloadHash = rotatePayloadHash(request.newSchemeId, request.newKeyHash, request.expiryBlock);
          actionParams = {
            newSchemeId: request.newSchemeId,
            newKeyHash: toHex(request.newKeyHash),
            expiryBlock: request.expiryBlock,
          };
        } else if (tag === ACTION_PROPOSE_THRESHOLD) {
          const sorted = normalizeThresholdMembers(request.thresholdM, request.members);
          payloadHash = proposeThresholdPayloadHash(request.expiryBlock, request.thresholdM, sorted);
          actionParams = {
            expiryBlock: request.expiryBlock,
            thresholdM: request.thresholdM,
            memberCount: sorted.length,
            members: sorted.map(toHex),
          };
        } else if (tag === ACTION_CANCEL_THRESHOLD || tag === ACTION_CANCEL_RECOVERY) {
          payloadHash = bytes(request.rid, 32, 'rid');
          actionParams = { rid: toHex(payloadHash) };
        } else if (tag === ACTION_GRANT_SESSION) {
          const target = request.allowedContract instanceof Uint8Array
            ? hash160(request.allowedContract, 'allowedContract')
            : fromDisplayHash160(request.allowedContract);
          if (compareBytes(target, proxyAddress(acc)) === 0) {
            fail('allowedContract cannot equal account proxyAddress');
          }
          payloadHash = grantSessionPayloadHash(
            request.sessionKeyHash,
            request.scopeMode,
            target,
            request.validUntilBlock,
            request.maxFeePerTx,
            request.expiryBlock,
            request.sessionEpoch,
          );
          actionParams = {
            sessionKeyHash: toHex(request.sessionKeyHash),
            scopeMode: request.scopeMode,
            allowedContract: toDisplayHash160(target),
            validUntilBlock: request.validUntilBlock,
            maxFeePerTx: toU64(request.maxFeePerTx, 'maxFeePerTx').toString(),
            expiryBlock: request.expiryBlock,
            sessionEpoch: toU64(request.sessionEpoch, 'sessionEpoch').toString(),
          };
        } else if (tag === ACTION_REVOKE_SESSION) {
          payloadHash = revokeSessionPayloadHash(request.sessionKeyHash, request.expiryBlock);
          actionParams = {
            sessionKeyHash: toHex(request.sessionKeyHash),
            expiryBlock: request.expiryBlock,
          };
        } else if (tag === ACTION_SET_GUARDIANS) {
          const sortedG = sortRosterCanonical(request.guardianThresholdM, request.guardians, GUARDIAN_ROSTER_MAX, 'guardian');
          payloadHash = setGuardiansPayloadHash(request.expiryBlock, request.guardianGen, request.guardianThresholdM, sortedG);
          actionParams = {
            expiryBlock: request.expiryBlock,
            guardianGen: toU64(request.guardianGen, 'guardianGen').toString(),
            guardianThresholdM: request.guardianThresholdM,
            guardianCount: sortedG.length,
            guardians: sortedG.map(toHex),
          };
        } else {
          payloadHash = revokeAllSessionsPayloadHash(request.expiryBlock, request.sessionEpoch);
          actionParams = {
            expiryBlock: request.expiryBlock,
            sessionEpoch: toU64(request.sessionEpoch, 'sessionEpoch').toString(),
          };
        }
        const preimage = concat(
          ADMIN_DOMAIN_PREFIX,
          b(PROTOCOL_VERSION),
          le32(magic, 'networkMagic'),
          CORE_BYTES,
          acc,
          be64(ep, 'epoch'),
          be64(rg, 'rosterGen'),
          b(tag),
          payloadHash,
        );
        const signingDigest = hashBytes(preimage);
        return Object.freeze({
          domain: 'DsaAdmin',
          schemeId: sid,
          preimageBytes: preimage.length,
          preimage,
          signingDigest,
          warning: null,
          displayFields: Object.freeze({
            networkMagic: magic,
            coreHash: CORE_HASH,
            accountId: toDisplayHash160(acc),
            epoch: ep.toString(),
            rosterGen: rg.toString(),
            actionTag: tag,
            actionName,
            ...actionParams,
          }),
        });
      }
      case 'DsaGuardian': {
        const targetScheme = schemeProfile(request.newSchemeId, activeRegistry);
        if (targetScheme.keyBytes === null) {
          fail(`recovery target scheme ${request.newSchemeId} (${targetScheme.name}) cannot hold custody`);
        }
        const acc = hash160(request.accountId, 'accountId');
        const ep = toU64(request.epoch, 'epoch');
        const gg = toU64(request.guardianGen, 'guardianGen');
        const payloadHash = initiateRecoveryPayloadHash(request.newSchemeId, request.newKeyHash, request.expiryBlock);
        const preimage = concat(
          GUARDIAN_DOMAIN_PREFIX,
          b(PROTOCOL_VERSION),
          le32(magic, 'networkMagic'),
          CORE_BYTES,
          acc,
          be64(ep, 'epoch'),
          be64(gg, 'guardianGen'),
          b(GUARDIAN_ACTION_INITIATE_RECOVERY),
          payloadHash,
        );
        const signingDigest = hashBytes(preimage);
        return Object.freeze({
          domain: 'DsaGuardian',
          schemeId: sid,
          preimageBytes: preimage.length,
          preimage,
          signingDigest,
          warning: null,
          displayFields: Object.freeze({
            networkMagic: magic,
            coreHash: CORE_HASH,
            accountId: toDisplayHash160(acc),
            epoch: ep.toString(),
            guardianGen: gg.toString(),
            actionName: 'InitiateRecovery',
            newSchemeId: request.newSchemeId,
            newKeyHash: toHex(request.newKeyHash),
            expiryBlock: request.expiryBlock,
          }),
        });
      }
      case 'DsaMsg': {
        const acc = hash160(request.accountId, 'accountId');
        const ep = toU64(request.epoch, 'epoch');
        const rg = toU64(request.rosterGen, 'rosterGen');
        const { text: domainText, rawBytes: domainBytes } = decodeDisplaySafeText(request.appDomain, 'appDomain');
        const payloadHash = bytes(request.payloadHash, 32, 'payloadHash');
        const preimage = concat(
          MSG_DOMAIN_PREFIX,
          b(PROTOCOL_VERSION),
          le32(magic, 'networkMagic'),
          CORE_BYTES,
          acc,
          be64(ep, 'epoch'),
          be64(rg, 'rosterGen'),
          hashBytes(domainBytes),
          payloadHash,
        );
        const signingDigest = hashBytes(preimage);
        return Object.freeze({
          domain: 'DsaMsg',
          schemeId: sid,
          preimageBytes: preimage.length,
          preimage,
          signingDigest,
          warning: 'Unparsed Script / Hash-Only Confirmation',
          displayFields: Object.freeze({
            networkMagic: magic,
            accountId: toDisplayHash160(acc),
            epoch: ep.toString(),
            rosterGen: rg.toString(),
            appDomain: domainText,
            payloadHash: toHex(payloadHash),
          }),
        });
      }
      case 'Dmsg': {
        const { text: appText, rawBytes: appBytes } = decodeDisplaySafeText(request.appId, 'appId');
        if (typeof request.message === 'string' && /[\uD800-\uDFFF]/.test(request.message)) {
          fail('Dmsg message contains lone UTF-16 surrogates');
        }
        const msgBytes = typeof request.message === 'string'
          ? utf8.encode(request.message)
          : request.message instanceof Uint8Array
            ? request.message
            : fail('message must be a string or Uint8Array');
        const preimage = concat(
          le32(magic, 'networkMagic'),
          b(17),
          utf8.encode('neo-native-msg/v1'),
          b(sid),
          be32(appBytes.length, 'appIdLen'),
          appBytes,
          msgBytes,
        );
        const signingDigest = hashBytes(preimage);
        return Object.freeze({
          domain: 'Dmsg',
          schemeId: sid,
          preimageBytes: preimage.length,
          preimage,
          signingDigest,
          warning: null,
          displayFields: Object.freeze({
            badge: 'Off-Chain Message',
            networkMagic: magic,
            schemeId: sid,
            appId: appText,
            messageSha256: toHex(hashBytes(msgBytes)),
          }),
        });
      }
      default:
        fail(`unsupported clear-signing domain "${request.domain}"`);
    }
  };

  const createHardwareFrameReassembler = ({ expectedSha256, expectedSessionId } = {}) => {
    const manifestHash = bytes(expectedSha256, 32, 'expectedSha256');
    const pinnedSession = expectedSessionId === undefined ? null : u32(expectedSessionId, 'expectedSessionId');
    let session = null;
    let totalBytes = 0;
    let totalChunks = 0;
    let nextIndex = 0;
    let out = null;
    let offset = 0;
    let finalized = false;

    const pushFrame = (frame) => {
      if (finalized) fail('hardware frame reassembler is already finalized');
      if (!(frame instanceof Uint8Array) || frame.length <= HARDWARE_FRAME_HEADER_BYTES) {
        fail('hardware frame is shorter than 16-byte header + 1-byte payload');
      }
      if (frame[0] !== 0x53 || frame[1] !== 0x41) {
        fail('invalid hardware frame magic (expected ASCII "SA")');
      }
      const view = new DataView(frame.buffer, frame.byteOffset, frame.byteLength);
      const frameSession = view.getUint32(2, false);
      const frameTotalBytes = view.getUint32(6, false);
      const frameTotalChunks = view.getUint16(10, false);
      const chunkIndex = view.getUint16(12, false);
      const chunkLen = view.getUint16(14, false);
      if (chunkLen === 0 || frame.length !== HARDWARE_FRAME_HEADER_BYTES + chunkLen) {
        fail(`hardware frame chunkLen (${chunkLen}) disagrees with frame byte length (${frame.length - 16})`);
      }
      if (session === null) {
        if (pinnedSession !== null && frameSession !== pinnedSession) {
          fail(`unexpected hardware frame sessionId ${frameSession} !== ${pinnedSession}`);
        }
        if (frameTotalBytes === 0 || frameTotalBytes > WITNESS_INVOCATION_MAX_BYTES * 2 || frameTotalChunks === 0 || frameTotalChunks > frameTotalBytes) {
          fail('invalid hardware frame totalBytes or totalChunks');
        }
        session = frameSession;
        totalBytes = frameTotalBytes;
        totalChunks = frameTotalChunks;
        out = new Uint8Array(totalBytes);
      } else if (frameSession !== session || frameTotalBytes !== totalBytes || frameTotalChunks !== totalChunks) {
        fail('inconsistent hardware frame header across session chunks');
      }
      if (chunkIndex !== nextIndex) {
        fail(`out-of-sequence hardware frame chunkIndex ${chunkIndex} (expected ${nextIndex})`);
      }
      if (offset + chunkLen > totalBytes) {
        fail('hardware frame payload overflows declared totalBytes');
      }
      const remainingChunks = totalChunks - nextIndex - 1;
      const remainingBytes = totalBytes - (offset + chunkLen);
      if (remainingBytes < remainingChunks || (remainingChunks === 0 && remainingBytes !== 0)) {
        fail('hardware frame chunk length disagrees with remaining declared totalBytes/totalChunks');
      }
      out.set(frame.subarray(HARDWARE_FRAME_HEADER_BYTES), offset);
      offset += chunkLen;
      nextIndex++;
      return { complete: nextIndex === totalChunks, receivedChunks: nextIndex, totalChunks };
    };

    const finalize = () => {
      if (session === null || nextIndex !== totalChunks || offset !== totalBytes) {
        fail(`incomplete hardware frame reassembly (${nextIndex}/${totalChunks} chunks, ${offset}/${totalBytes} bytes)`);
      }
      finalized = true;
      const actualHash = hashBytes(out);
      if (compareBytes(actualHash, manifestHash) !== 0) {
        out.fill(0);
        fail('hardware frame whole-message SHA-256 checksum mismatch');
      }
      return out;
    };

    return Object.freeze({ pushFrame, finalize });
  };

  const decodeHardwareFrames = (frames, expectedSha256, options = {}) => {
    if (!Array.isArray(frames) || frames.length === 0) {
      fail('decodeHardwareFrames requires a non-empty array of frames');
    }
    const reassembler = createHardwareFrameReassembler({
      expectedSha256,
      expectedSessionId: options?.expectedSessionId,
    });
    for (const frame of frames) reassembler.pushFrame(frame);
    return reassembler.finalize();
  };

  const verifyHardwareFirmwareManifest = (
    {
      imageSha256,
      version,
      minAcceptedVersion,
      pqSchemeId = 4,
      pqVendorPublicKey,
      pqSignature,
      coSignatures = [],
      firmwarePqVerified = true,
      classicVendorSchemeId,
      classicVendorPublicKey,
      classicSignature,
      trustedVendorKeys,
    },
    adapters = {},
  ) => {
    const imgHash = bytes(imageSha256, 32, 'imageSha256');
    const ver = u32(version, 'version');
    const floor = u32(minAcceptedVersion, 'minAcceptedVersion');
    if (ver < floor) {
      fail(`firmware rollback rejected: version ${ver} < monotonic floor ${floor}`);
    }
    if (typeof firmwarePqVerified !== 'boolean') fail('firmwarePqVerified must be boolean');
    const activeRegistry = adapters?.schemes ?? schemeRegistry;
    const rawTrusted = trustedVendorKeys ?? adapters?.trustedVendorKeys;
    let trustedSet = null;
    if (rawTrusted !== undefined && rawTrusted !== null) {
      if (!Array.isArray(rawTrusted) || rawTrusted.length === 0) {
        fail('trustedVendorKeys must be a non-empty array when provided');
      }
      trustedSet = new Set(rawTrusted.map((entry, idx) => {
        if (typeof entry === 'string') {
          const m = /^(\d+):([0-9a-f]+)$/i.exec(entry.trim());
          if (!m) fail(`trustedVendorKeys[${idx}] string must use "<schemeId>:<hex>" format`);
          return `${u8(Number(m[1]), `trustedVendorKeys[${idx}].schemeId`)}:${m[2].toLowerCase()}`;
        }
        if (!entry || typeof entry !== 'object') {
          fail(`trustedVendorKeys[${idx}] must be an object or "<schemeId>:<hex>" string`);
        }
        const tSid = u8(entry.schemeId, `trustedVendorKeys[${idx}].schemeId`);
        const pkHex = entry.publicKey instanceof Uint8Array
          ? toHex(entry.publicKey)
          : (typeof entry.publicKey === 'string' && /^[0-9a-f]+$/i.test(entry.publicKey)
            ? entry.publicKey.toLowerCase()
            : fail(`trustedVendorKeys[${idx}].publicKey must be Uint8Array or hex string`));
        return `${tSid}:${pkHex}`;
      }));
    }
    const assertVendorTrusted = (sid, pkBytes) => {
      if (trustedSet && !trustedSet.has(`${sid}:${toHex(pkBytes)}`)) {
        fail(`firmware signer (scheme=${sid}) is not in trustedVendorKeys`);
      }
    };
    const assertActiveFirmwarePq = (sid) => {
      const desc = activeRegistry[sid];
      if (!desc || desc.keyBytes === null) {
        fail(`firmware PQ signer scheme ${sid} is unknown or unbacked`);
      }
      if (adapters?.schemeStatuses) {
        if (Number(adapters.schemeStatuses[sid]) !== 1) {
          fail(`firmware PQ signer scheme ${sid} is not Active on target network`);
        }
      } else if (desc.launchStatus !== 'Active' && !adapters?.verifiers?.[sid]) {
        fail(`firmware PQ signer scheme ${sid} (${desc.name}) is Reserved without Active status or verifier`);
      }
    };

    const seenCoSigners = new Set();
    let pqVerifiedCount = 0;

    const hasPqPk = pqVendorPublicKey !== undefined && pqVendorPublicKey !== null;
    const hasPqSig = pqSignature !== undefined && pqSignature !== null;
    if (hasPqPk !== hasPqSig) {
      fail('incomplete PQ primary signer tuple: both pqVendorPublicKey and pqSignature are required');
    }
    if (hasPqPk && hasPqSig) {
      const pqSid = u8(pqSchemeId, 'pqSchemeId');
      if (pqSid === 5 || !isPostQuantumScheme(pqSid, activeRegistry)) {
        fail(`firmware PQ primary signer requires an active post-quantum scheme != 5 (got ${pqSid})`);
      }
      assertActiveFirmwarePq(pqSid);
      if (!(pqVendorPublicKey instanceof Uint8Array) || !(pqSignature instanceof Uint8Array)) {
        fail('PQ-protected firmware requires vendorPublicKey and pqSignature bytes');
      }
      assertVendorTrusted(pqSid, pqVendorPublicKey);
      seenCoSigners.add(`${pqSid}:${toHex(pqVendorPublicKey)}`);
      if (!verifySignature(pqSid, imgHash, pqSignature, pqVendorPublicKey, adapters)) {
        return false;
      }
      pqVerifiedCount++;
    }

    if (coSignatures !== undefined && coSignatures !== null) {
      if (!Array.isArray(coSignatures)) fail('firmware manifest coSignatures must be an array');
      for (let i = 0; i < coSignatures.length; i++) {
        const co = coSignatures[i];
        const sid = u8(co?.schemeId, `coSignatures[${i}].schemeId`);
        if (sid === 5) fail('coSignatures cannot use prohibited scheme 05');
        if (!(co?.vendorPublicKey instanceof Uint8Array) || !(co?.signature instanceof Uint8Array)) {
          fail(`coSignatures[${i}] requires vendorPublicKey and signature bytes`);
        }
        const isPq = isPostQuantumScheme(sid, activeRegistry);
        if (isPq) assertActiveFirmwarePq(sid);
        assertVendorTrusted(sid, co.vendorPublicKey);
        const pairKey = `${sid}:${toHex(co.vendorPublicKey)}`;
        if (seenCoSigners.has(pairKey)) {
          fail(`duplicate firmware signer (${sid}) in coSignatures`);
        }
        seenCoSigners.add(pairKey);
        if (!verifySignature(sid, imgHash, co.signature, co.vendorPublicKey, adapters)) {
          return false;
        }
        if (isPq) pqVerifiedCount++;
      }
    }

    if (firmwarePqVerified && pqVerifiedCount === 0) {
      fail('PQ-protected firmware requires at least one verified post-quantum signature; classic-only update rejected');
    }
    const hasAnyClassic =
      (classicVendorSchemeId !== undefined && classicVendorSchemeId !== null)
      || (classicVendorPublicKey !== undefined && classicVendorPublicKey !== null)
      || (classicSignature !== undefined && classicSignature !== null);
    if (hasAnyClassic) {
      if (classicVendorSchemeId !== 1 && classicVendorSchemeId !== 2) {
        fail('classicVendorSchemeId must be 1 (secp256r1) or 2 (secp256k1)');
      }
      if (!(classicVendorPublicKey instanceof Uint8Array) || !(classicSignature instanceof Uint8Array)) {
        fail('incomplete classic firmware signer tuple: classicVendorPublicKey and classicSignature are required');
      }
      assertVendorTrusted(classicVendorSchemeId, classicVendorPublicKey);
      if (!verifySignature(classicVendorSchemeId, imgHash, classicSignature, classicVendorPublicKey, adapters)) {
        return false;
      }
    } else if (!firmwarePqVerified && seenCoSigners.size === 0) {
      fail('firmware manifest contains neither PQ nor classic signature');
    }
    return true;
  };

  const readSigningState = async (chain, id) => {
    let info, height, state, liveAddress, key;
    if (chain.getSigningSnapshot) {
      ({ info, height, state, address: liveAddress, key } = await chain.getSigningSnapshot(id));
    } else {
      [info, height, state, liveAddress] = await Promise.all([
        chain.getProtocolInfo(), chain.getHeight(), chain.getAccount(id), chain.getAccountAddress(id),
      ]);
    }
    if (info.networkMagic !== chain.networkMagic || info.genesisHash !== chain.genesisHash)
      fail('activation network mismatch');
    const next = u32(height, 'height') + 1;
    if (!Number.isInteger(info.activationHeight) || info.activationHeight < 0 || next < info.activationHeight)
      fail('SmartAccount not active at next height');
    const identity = accountIdentity(id);
    if (compareBytes(identity.receivingAddress, liveAddress)) fail('proxy address mismatch');
    return { info, height, next, state, identity, key };
  };

  // Opening commits to one tagged key. Subsequent plans retain the original ID
  // across rotations and resolve the signing key only from live Mode 0 custody.
  const prepareSingleKeyTransaction = (chain, input) => prepareSingleKeyPlan(chain, input);
  const prepareSingleKeyGasPayment = (chain, input) => prepareSingleKeyPlan(chain, input, true);

  const prepareSingleKeyPlan = async (chain, input, isGasPayment = false) => {
    const payment = isGasPayment ? normalizeGasPayment(input) : null;
    const { initialPublicKey, accountId, script = b() } = payment ?? input;
    const requireOpening = initialPublicKey !== undefined;
    if (requireOpening === (accountId !== undefined)) fail('supply exactly one of initialPublicKey or accountId');
    if (!(script instanceof Uint8Array) || (!requireOpening && !payment && !script.length)) fail('invalid transaction script');
    let calls = payment ? null : Uint8Array.from(script);
    const origin = requireOpening ? initialPublicKey : payment?.openIfMissing;
    let key = origin === undefined ? null : decodeTaggedPublicKey(origin, { schemes: chain.schemes() });
    const derived = key && accountIdFromKeyHash(hashBytes(origin));
    const id = requireOpening ? derived : Uint8Array.from(hash160(accountId, 'accountId'));
    if (derived && compareBytes(derived, id)) fail('opening key does not match accountId');
    const { info, height, state, identity, key: liveKey } = await readSigningState(chain, id);
    const { receivingAddress: address } = identity;
    // Never infer an opening from a failed read, threshold mode or a missing signer.
    const opening = requireOpening || (key !== null && state.exists === false);
    if (payment) {
      if (!compareBytes(address, payment.recipient)) fail('GAS payment recipient must differ from sender');
      calls = contractCallScript(GAS_TOKEN_HASH, 'transfer', [address, payment.recipient, payment.amount, null],
        15, b(0x39)); // ASSERT the transfer result, including in the opening transaction.
    }
    let epoch = 0n, rosterGen = 0n;
    if (opening) {
      if (state.exists !== false) fail('account exists or state is unavailable');
    } else {
      if (state.exists !== true || state.mode !== 0) fail('an existing single-key account is required');
      epoch = toU64(state.epoch, 'epoch');
      rosterGen = toU64(state.rosterGen, 'rosterGen');
      if (!epoch) fail('registered account epoch cannot be zero');
      const kh = bytes(state.custodyKeyHash, 32, 'custodyKeyHash');
      const record = chain.getSigningSnapshot ? liveKey : await chain.getKey(kh);
      if (!record || record.schemeId !== state.custodySchemeId || compareBytes(bytes(record.keyHash, 32, 'keyHash'), kh))
        fail('registered key does not match current custody');
      key = record;
    }
    const options = { schemes: chain.schemes() };
    const { schemeId } = key;
    const tagged = encodeTaggedPublicKey(schemeId, key.publicKey, options);
    const publicKey = opening ? key.publicKey : tagged.slice(1);
    if (!opening && compareBytes(hashBytes(tagged), state.custodyKeyHash)) fail('registered public key commitment mismatch');
    const status = info.schemeStatuses[schemeId];
    if (status !== 1 && (opening || status !== 2)) fail('opening requires Active, custody requires Active or Retiring');
    const magic = info.networkMagic;
    const signingDigest = (rawTxHash) => txDigest(magic, id, epoch, rosterGen, rawTxHash);
    const encodeInvocation = (signature) => smartAccountInvocation(opening
      ? buildBootstrapProof(schemeId, publicKey, signature, options)
      : buildSingleProof(signature, schemeId, options));
    return Object.freeze({
      height, accountId: id.slice(), receivingAddress: address, verificationScript: identity.verificationScript,
      schemeId, taggedPublicKey: tagged, script: opening ? bootstrapPrefixScript(id, calls) : calls,
      signingDigest,
      ...(payment && {
        opensAccount: opening,
        // A receipt must use the original decision even after the account changes.
        getPaymentIntent() {
          const identity = opening
            ? { initialPublicKey: encodeTaggedPublicKey(schemeId, publicKey, options) }
            : { accountId: id.slice() };
          return { ...identity, recipient: payment.recipient.slice(), amount: payment.amount };
        },
        checkBudget: (fees) => checkGasBudget(payment.amount, fees),
      }),
      // Size only for calculatenetworkfee. The final transaction must be signed separately.
      buildNetworkFeeInvocation() {
        return encodeInvocation(new Uint8Array(schemeProfile(schemeId, options.schemes).signatureBytes));
      },
      buildInvocation(rawTxHash, signature, adapters = {}) {
        if (!verifySignature(schemeId, signingDigest(rawTxHash), signature, publicKey, { ...adapters, ...options }))
          fail('invalid transaction signature');
        return encodeInvocation(signature);
      },
    });
  };

  // The new key signs first. The opening key signs the final transaction,
  // including this script, after fees, signers and the transaction hash are set.
  const prepareIdentityActivation = async (chain, origin, daily, expiryBlock) => {
    const options = { schemes: chain.schemes() };
    const initial = decodeTaggedPublicKey(origin, options);
    if (initial.schemeId !== ORIGIN_SCHEME_ID) fail('wrong origin scheme for neo-sa-origin/v1');
    const { schemeId, publicKey } = decodeTaggedPublicKey(daily, options);
    const originHash = hashBytes(origin);
    const target = hashBytes(daily);
    if (!compareBytes(originHash, target)) fail('daily key must be distinct from origin');
    const id = accountIdFromKeyHash(originHash);
    const expiry = u32(expiryBlock, 'expiryBlock');
    const { info, next, state, identity } = await readSigningState(chain, id);
    if (expiry < next) fail('expiryBlock precedes next height');
    if (info.schemeStatuses[initial.schemeId] !== 1 || info.schemeStatuses[schemeId] !== 1)
      fail('origin and daily schemes must both be Active');
    if (state.exists !== false) fail('account exists or state is unavailable');
    const digest = rotateDigest(info.networkMagic, id, 1n, 0n, schemeId, target, expiry);
    return Object.freeze({
      accountId: id.slice(), receivingAddress: identity.receivingAddress,
      verificationScript: identity.verificationScript, rotationDigest: digest.slice(),
      buildScript(signature, adapters = {}) {
        if (!verifySignature(schemeId, digest, signature, publicKey, { ...adapters, ...options }))
          fail('invalid daily key signature');
        const rotate = rotateCustodyScript(id, schemeId, target, expiry, b(), signature, b(), options);
        // registerKey returns its hash. Drop it before the void rotation call.
        return bootstrapPrefixScript(id, registerKeyScript(schemeId, publicKey, concat(b(0x45), rotate), options));
      },
    });
  };

  return Object.freeze({
    resolveAccountIdentity,
    prepareSingleKeyTransaction,
    prepareSingleKeyGasPayment,
    prepareIdentityActivation,
    computeCommitment,
    nativeUnifiedAddress,
    nativeDigest,
    nativeMessageDigest,
    keyHash,
    accountIdFromKeyHash,
    thresholdGenesisHash,
    thresholdGenesisAccountId,
    proxyAddress,
    txDigest,
    adminDigest,
    guardianDigest,
    messageDigest,
    rotatePayloadHash,
    normalizeThresholdMembers,
    proposeThresholdPayloadHash,
    grantSessionPayloadHash,
    revokeSessionPayloadHash,
    revokeAllSessionsPayloadHash,
    setGuardiansPayloadHash,
    initiateRecoveryPayloadHash,
    rotateDigest,
    proposeThresholdDigest,
    cancelThresholdDigest,
    grantSessionDigest,
    revokeSessionDigest,
    revokeAllSessionsDigest,
    setGuardiansDigest,
    initiateRecoveryDigest,
    cancelRecoveryDigest,
    buildOffchainLoginChallenge,
    verifySignature,
    verifyNativeOffchainMessage,
    buildClearSigningPacket,
    createHardwareFrameReassembler,
    decodeHardwareFrames,
    verifyHardwareFirmwareManifest,
  });
}
