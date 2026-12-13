const nodeCrypto = require('node:crypto');
const { argon2id } = require('@noble/hashes/argon2.js');
const { pbkdf2 } = require('@noble/hashes/pbkdf2.js');
const { sha256, sha512 } = require('@noble/hashes/sha2.js');
const { shake256 } = require('@noble/hashes/sha3.js');
const { ripemd160 } = require('@noble/hashes/legacy.js');
const { p256 } = require('@noble/curves/nist.js');
const { secp256k1 } = require('@noble/curves/secp256k1.js');
const wire = require('../../../../shared/nativeSmartAccount.mjs');
const manifest = require('../../../../shared/nativeManifest.mjs');
const {
  assertManifest,
  discoverAccount,
  resolveAccountIdFromReceivingAddress,
  verifySpareDeviceRebinding,
  verifyOffchainLogin,
} = require('../../../../shared/nativeDiscovery.mjs');
const keystore = require('../../../../shared/pqKeystore.mjs');

const ML_DSA_65_SPKI_PREFIX = Buffer.from('308207b2300b0609608648016503040312038207a100', 'hex');
const SLH_DSA_128S_SPKI_PREFIX = Buffer.from('3030300b0609608648016503040314032100', 'hex');

function makeNodePqcVerifier(prefix, expectedPkLen, expectedSigLen) {
  if (typeof nodeCrypto.createPublicKey !== 'function' || typeof nodeCrypto.verify !== 'function') {
    return undefined;
  }
  try {
    const probeKey = Buffer.concat([prefix, Buffer.alloc(expectedPkLen)]);
    const keyObj = nodeCrypto.createPublicKey({ key: probeKey, format: 'der', type: 'spki' });
    nodeCrypto.verify(null, Buffer.alloc(32), keyObj, Buffer.alloc(expectedSigLen));
  } catch {
    return undefined;
  }
  return (signature, digest, publicKey) => {
    if (!(publicKey instanceof Uint8Array) || publicKey.length !== expectedPkLen) return false;
    if (!(signature instanceof Uint8Array) || signature.length !== expectedSigLen) return false;
    if (!(digest instanceof Uint8Array)) return false;
    try {
      const der = Buffer.concat([prefix, Buffer.from(publicKey.buffer, publicKey.byteOffset, publicKey.byteLength)]);
      const keyObj = nodeCrypto.createPublicKey({ key: der, format: 'der', type: 'spki' });
      return nodeCrypto.verify(null, digest, keyObj, signature) === true;
    } catch {
      return false;
    }
  };
}

const defaultVerifyMlDsa65 = makeNodePqcVerifier(ML_DSA_65_SPKI_PREFIX, 1952, 3309);
const defaultVerifySlhDsa128s = makeNodePqcVerifier(SLH_DSA_128S_SPKI_PREFIX, 32, 7856);

const crypto = wire.createSmartAccountCrypto({
  sha256,
  ripemd160,
  verifyEcdsa: (id, sig, digest, pk) => (
    (id === 1 ? p256 : secp256k1).verify(sig, digest, pk, { prehash: false, lowS: true })
  ),
  verifyMlDsa65: defaultVerifyMlDsa65,
  verifySlhDsa128s: defaultVerifySlhDsa128s,
});

const pqKeystore = keystore.createPqKeystoreCrypto({
  sha256,
  ripemd160,
  shake256: (data, dkLen) => shake256(data, { dkLen }),
  pbkdf2Sha512: (password, salt, c, dkLen) => pbkdf2(sha512, password, salt, { c, dkLen }),
  argon2id: (password, salt, { m, t, p }) => argon2id(password, salt, { t, m, p, dkLen: 32 }),
});

const {
  CORE_HASH,
  PROFILE_DIGEST,
  PROTOCOL_VERSION,
  RECORD_SCHEMA_VERSION,
  BASELINE_MILLISECONDS_PER_BLOCK,
  THRESHOLD_DELAY_BLOCKS,
  THRESHOLD_WINDOW_BLOCKS,
  RECOVERY_MIN_DELAY_BLOCKS,
  RECOVERY_WINDOW_BLOCKS,
  THRESHOLD_ROSTER_MAX,
  GUARDIAN_ROSTER_MAX,
  WITNESS_INVOCATION_MAX_BYTES,
  VERIFICATION_SCRIPT_MAX_BYTES,
  TRANSACTION_MAX_BYTES,
  APP_DOMAIN_MAX_BYTES,
  BASE_CPU_UNITS,
  CONTRACT_CALL_CPU_UNITS,
  HUYAO_PROXY_OPCODE_FEMTO_UNITS,
  MAX_VERIFICATION_GAS_DATOSHI,
  CONTRACT_CALL_INTEROP,
  CRYPTOLIB_HASH,
  SESSION_SCOPE_DIRECT_CONTRACT,
  SESSION_SCOPE_CALLED_BY_GUARD,
  ACTION_ROTATE,
  ACTION_PROPOSE_THRESHOLD,
  ACTION_CANCEL_THRESHOLD,
  ACTION_GRANT_SESSION,
  ACTION_REVOKE_SESSION,
  ACTION_SET_GUARDIANS,
  ACTION_CANCEL_RECOVERY,
  ACTION_REVOKE_ALL_SESSIONS,
  GUARDIAN_ACTION_INITIATE_RECOVERY,
  PROOF_TAG_SINGLE,
  PROOF_TAG_BOOTSTRAP,
  PROOF_TAG_THRESHOLD,
  PROOF_TAG_SESSION,
  PROOF_TAG_BOOTSTRAP_THRESHOLD,
  THRESHOLD_GENESIS_DOMAIN,
  REGISTER_KEY_STORAGE_OVERHEAD_BYTES,
  HARDWARE_FRAME_MAGIC,
  HARDWARE_FRAME_HEADER_BYTES,
  HARDWARE_TRANSPORTS,
  SCHEMES,
  createSchemeRegistry,
  schemeProfile,
  decodeTaggedPublicKey,
  encodeTaggedPublicKey,
  isPostQuantumScheme,
  bytes,
  u8,
  u32,
  uint,
  toU64,
  fromHex,
  toHex,
  compareBytes,
  hash160,
  fromDisplayHash160,
  toDisplayHash160,
  fromDisplayHash256,
  toDisplayHash256,
  normalizeLowSEcdsa,
  pushSmallInt,
  pushSchemeId,
  pushInt,
  pushBytes,
  measureSingleKeyWitnesses,
  proxyScript,
  bootstrapPrefixScript,
  contractCallScript,
  batchContractCallsScript,
  buildLegacyAccountMigrationScript,
  registerKeyScript,
  keyFromRegistration,
  rotateCustodyScript,
  proposeThresholdScript,
  applyThresholdScript,
  cancelThresholdScript,
  grantSessionKeyScript: rawGrantSessionKeyScript,
  revokeSessionKeyScript,
  revokeAllSessionsScript,
  setGuardiansScript,
  initiateRecoveryScript,
  cancelRecoveryScript,
  finalizeRecoveryScript,
  verifyByKeyHashScript,
  buildSingleProof,
  buildBootstrapProof,
  buildThresholdProof,
  buildSessionProof,
  buildThresholdBootstrapProof: rawBuildThresholdBootstrapProof,
  parseSingleProof,
  parseBootstrapProof,
  parseThresholdProof,
  parseSessionProof,
  parseThresholdBootstrapProof: rawParseThresholdBootstrapProof,
  smartAccountInvocation,
  parseSmartAccountInvocation,
  buildSessionSigner,
  validateSessionSignerScope,
  buildSponsoredSigners,
  estimateProxyWitnessFee,
  estimateRegisterKeyFee,
  estimateSessionStorage,
  effectiveTimelockBlocks,
  estimateTimelockWindow,
  timelockStatus,
  estimateTransactionVerificationFee,
  checkRosterExpressibility,
  checkPqQuorumCompleteness,
  createPostRotationBackupRecord,
  validateHardwareSignerCapability,
  assertHardwareSigningPreflight,
  encodeHardwareFrames,
  createSmartAccountCrypto,
} = wire;

const grantSessionKeyScript = (
  accountId,
  sessionKeyHash32,
  scopeMode,
  allowedContract,
  validUntilBlock,
  maxFeePerTx,
  expiryBlock,
  authProof,
  trailingScript,
) => {
  const acc = hash160(accountId, 'accountId');
  const target = typeof allowedContract === 'string'
    ? hash160(fromDisplayHash160(allowedContract), 'allowedContract')
    : hash160(allowedContract, 'allowedContract');
  if (compareBytes(target, crypto.proxyAddress(acc)) === 0) {
    throw new TypeError('SmartAccount: allowedContract MUST NOT equal account proxyAddress');
  }
  return rawGrantSessionKeyScript(
    acc,
    sessionKeyHash32,
    scopeMode,
    target,
    validUntilBlock,
    maxFeePerTx,
    expiryBlock,
    authProof,
    trailingScript,
  );
};

const { ABI_VERSION, METHODS, EVENTS, expectedSignatures } = manifest;

const {
  PQ_KEYSTORE_MAGIC,
  PQ_KEYSTORE_VERSION,
  NEO_PQ_SEED_LABEL,
  NEO_PQ_SLH128S_LABEL,
  NEO_ADDRESS_VERSION,
  ARGON2ID_PROFILES,
  EXPANDED_SECRET_KEY_BYTES,
  assessMnemonicEntropy,
  canonicalizeJcs,
  base64UrlEncode,
  base64UrlDecode,
  assertNoCompressionMarkers,
  assertNotNep2ForPq,
  validateArgon2idParams,
  buildKeystoreAad,
  validateKeystoreHeader,
  createPqKeystoreCrypto,
} = keystore;

module.exports = Object.freeze({
  CORE_HASH,
  PROFILE_DIGEST,
  PROTOCOL_VERSION,
  RECORD_SCHEMA_VERSION,
  ABI_VERSION,
  BASELINE_MILLISECONDS_PER_BLOCK,
  THRESHOLD_DELAY_BLOCKS,
  THRESHOLD_WINDOW_BLOCKS,
  RECOVERY_MIN_DELAY_BLOCKS,
  RECOVERY_WINDOW_BLOCKS,
  THRESHOLD_ROSTER_MAX,
  GUARDIAN_ROSTER_MAX,
  WITNESS_INVOCATION_MAX_BYTES,
  VERIFICATION_SCRIPT_MAX_BYTES,
  TRANSACTION_MAX_BYTES,
  APP_DOMAIN_MAX_BYTES,
  BASE_CPU_UNITS,
  CONTRACT_CALL_CPU_UNITS,
  HUYAO_PROXY_OPCODE_FEMTO_UNITS,
  MAX_VERIFICATION_GAS_DATOSHI,
  CONTRACT_CALL_INTEROP,
  CRYPTOLIB_HASH,
  SESSION_SCOPE_DIRECT_CONTRACT,
  SESSION_SCOPE_CALLED_BY_GUARD,
  ACTION_ROTATE,
  ACTION_PROPOSE_THRESHOLD,
  ACTION_CANCEL_THRESHOLD,
  ACTION_GRANT_SESSION,
  ACTION_REVOKE_SESSION,
  ACTION_SET_GUARDIANS,
  ACTION_CANCEL_RECOVERY,
  ACTION_REVOKE_ALL_SESSIONS,
  GUARDIAN_ACTION_INITIATE_RECOVERY,
  PROOF_TAG_SINGLE,
  PROOF_TAG_BOOTSTRAP,
  PROOF_TAG_THRESHOLD,
  PROOF_TAG_SESSION,
  PROOF_TAG_BOOTSTRAP_THRESHOLD,
  THRESHOLD_GENESIS_DOMAIN,
  REGISTER_KEY_STORAGE_OVERHEAD_BYTES,
  HARDWARE_FRAME_MAGIC,
  HARDWARE_FRAME_HEADER_BYTES,
  HARDWARE_TRANSPORTS,
  SCHEMES,
  createSchemeRegistry,
  METHODS,
  EVENTS,
  PQ_KEYSTORE_MAGIC,
  PQ_KEYSTORE_VERSION,
  NEO_PQ_SEED_LABEL,
  NEO_PQ_SLH128S_LABEL,
  NEO_ADDRESS_VERSION,
  ARGON2ID_PROFILES,
  EXPANDED_SECRET_KEY_BYTES,
  schemeProfile,
  decodeTaggedPublicKey,
  encodeTaggedPublicKey,
  isPostQuantumScheme,
  bytes,
  u8,
  u32,
  uint,
  toU64,
  fromHex,
  toHex,
  compareBytes,
  hash160,
  fromDisplayHash160,
  toDisplayHash160,
  fromDisplayHash256,
  toDisplayHash256,
  normalizeLowSEcdsa,
  pushSmallInt,
  pushSchemeId,
  pushInt,
  pushBytes,
  measureSingleKeyWitnesses,
  proxyScript,
  bootstrapPrefixScript,
  contractCallScript,
  batchContractCallsScript,
  buildLegacyAccountMigrationScript,
  registerKeyScript,
  keyFromRegistration,
  rotateCustodyScript,
  proposeThresholdScript,
  applyThresholdScript,
  cancelThresholdScript,
  grantSessionKeyScript,
  revokeSessionKeyScript,
  revokeAllSessionsScript,
  setGuardiansScript,
  initiateRecoveryScript,
  cancelRecoveryScript,
  finalizeRecoveryScript,
  verifyByKeyHashScript,
  buildSingleProof,
  buildBootstrapProof,
  buildThresholdProof,
  buildSessionProof,
  parseSingleProof,
  parseBootstrapProof,
  parseThresholdProof,
  parseSessionProof,
  smartAccountInvocation,
  parseSmartAccountInvocation,
  buildThresholdBootstrapProof: (input, options) => rawBuildThresholdBootstrapProof(input, {
    ...options,
    sha256: options?.sha256 ?? sha256,
  }),
  parseThresholdBootstrapProof: (blob, options) => rawParseThresholdBootstrapProof(blob, {
    ...options,
    sha256: options?.sha256 ?? sha256,
  }),
  buildSessionSigner,
  validateSessionSignerScope,
  buildSponsoredSigners,
  estimateProxyWitnessFee,
  estimateRegisterKeyFee,
  estimateSessionStorage,
  effectiveTimelockBlocks,
  estimateTimelockWindow,
  timelockStatus,
  estimateTransactionVerificationFee,
  checkRosterExpressibility,
  checkPqQuorumCompleteness,
  createPostRotationBackupRecord,
  validateHardwareSignerCapability,
  assertHardwareSigningPreflight,
  encodeHardwareFrames,
  createSmartAccountCrypto,
  assessMnemonicEntropy,
  canonicalizeJcs,
  base64UrlEncode,
  base64UrlDecode,
  assertNoCompressionMarkers,
  assertNotNep2ForPq,
  validateArgon2idParams,
  buildKeystoreAad,
  validateKeystoreHeader,
  createPqKeystoreCrypto,
  expectedSignatures,
  assertManifest,
  discoverAccount: (rpc, trust, options) => discoverAccount(rpc, trust, {
    ...options,
    sha256: options?.sha256 ?? sha256,
    ripemd160: options?.ripemd160 ?? ripemd160,
  }),
  resolveAccountIdFromReceivingAddress: (chainOrRpc, receivingAddress, options) => resolveAccountIdFromReceivingAddress(
    chainOrRpc,
    receivingAddress,
    { ...options, sha256: options?.sha256 ?? sha256 },
  ),
  verifySpareDeviceRebinding: (chain, input, options) => verifySpareDeviceRebinding(chain, input, {
    ...options,
    sha256: options?.sha256 ?? sha256,
  }),
  verifyOffchainLogin,
  ...crypto,
  ...pqKeystore,
});
