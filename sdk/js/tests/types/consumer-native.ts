import sdkNative, {
  resolveAccountIdentity, deriveAccountIdentity, findAccountIdentities, prepareIdentityActivation, prepareSingleKeyTransaction, encodeTaggedPublicKey, decodeTaggedPublicKey,
  measureSingleKeyWitnesses,
  PROTOCOL_VERSION,
  ABI_VERSION,
  CONTRACT_CALL_INTEROP,
  CRYPTOLIB_HASH,
  PROOF_TAG_THRESHOLD,
  RECORD_SCHEMA_VERSION,
  THRESHOLD_DELAY_BLOCKS,
  THRESHOLD_WINDOW_BLOCKS,
  RECOVERY_MIN_DELAY_BLOCKS,
  THRESHOLD_ROSTER_MAX,
  GUARDIAN_ROSTER_MAX,
  WITNESS_INVOCATION_MAX_BYTES,
  MAX_VERIFICATION_GAS_DATOSHI,
  REGISTER_KEY_STORAGE_OVERHEAD_BYTES,
  HARDWARE_FRAME_MAGIC,
  HARDWARE_FRAME_HEADER_BYTES,
  SESSION_SCOPE_DIRECT_CONTRACT,
  SESSION_SCOPE_CALLED_BY_GUARD,
  createSchemeRegistry,
  pushSchemeId,
  batchContractCallsScript,
  buildSponsoredSigners,
  validateSessionSignerScope,
  assertManifest,
  discoverAccount,
  verifySpareDeviceRebinding,
  verifyOffchainLogin,
  expectedSignatures,
  normalizeLowSEcdsa,
  pushInt,
  bootstrapPrefixScript,
  contractCallScript,
  keyFromRegistration,
  registerKeyScript,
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
  parseSingleProof,
  parseBootstrapProof,
  parseThresholdProof,
  parseSessionProof,
  parseSmartAccountInvocation,
  buildSessionProof,
  buildSessionSigner,
  estimateRegisterKeyFee,
  estimateSessionStorage,
  checkPqQuorumCompleteness,
  buildOffchainLoginChallenge,
  validateHardwareSignerCapability,
  assertHardwareSigningPreflight,
  encodeHardwareFrames,
  decodeHardwareFrames,
  buildClearSigningPacket,
  verifyHardwareFirmwareManifest,
  PREFERRED_PQC_SCHEME_ID,
  expandFalcon1024Seed,
  entropyToMnemonic,
  assessMnemonicEntropy,
  validateKeystoreHeader,
  encryptPqKeystore,
  decryptPqKeystore,
  type SmartAccountCrypto,
  type PqKeystoreCrypto,
  type SchemeInfo,
  type SessionKeyState,
  type SessionScopeMode,
  type RecoveryState,
  type KeystoreHeaderValidationResult,
  type DecryptedPqKeystoreResult,
  type ValidatedHardwareCapability,
  type ClearSigningPacket,
  type SchemeRegistry,
  type SessionSignerDescriptor,
  type SponsoredSignerDescriptor,
  type DiscoveredChain,
} from '@r3e-network/neo-smart-account/native';

const checkVersion: 1 = PROTOCOL_VERSION;
const checkAbi: 1 = ABI_VERSION;
const checkSchema: 1 = RECORD_SCHEMA_VERSION;
const checkDelay: 40320 = THRESHOLD_DELAY_BLOCKS;
const checkWindow: 40320 = THRESHOLD_WINDOW_BLOCKS;
const checkRecDelay: 40320 = RECOVERY_MIN_DELAY_BLOCKS;
const checkMaxRoster: 10 = THRESHOLD_ROSTER_MAX;
const checkMaxGuard: 10 = GUARDIAN_ROSTER_MAX;
const checkWitnessMax: 67072 = WITNESS_INVOCATION_MAX_BYTES;
const checkMaxVerifGas: 3000000000n = MAX_VERIFICATION_GAS_DATOSHI;
const checkRegOverhead: 38 = REGISTER_KEY_STORAGE_OVERHEAD_BYTES;
const checkHwMagic: 'SA' = HARDWARE_FRAME_MAGIC;
const checkHwHeader: 16 = HARDWARE_FRAME_HEADER_BYTES;

const expected = expectedSignatures();
const firstMethodSafe: boolean = expected.methods[0]![2];
const feeInvocation = (plan: Awaited<ReturnType<typeof prepareSingleKeyTransaction>>): Uint8Array =>
  plan.buildNetworkFeeInvocation();
async function gasPayment(chain: DiscoveredChain, accountId: Uint8Array, recipient: Uint8Array, hash: Uint8Array) {
  const input = { accountId, recipient, amount: 1n };
  const request = { ...input, openIfMissing: new Uint8Array(34) };
  const plan = await sdkNative.prepareSingleKeyGasPayment(chain, request);
  const opens: boolean = plan.opensAccount;
  const budget = plan.checkBudget({ balance: 10n, systemFee: 1n, networkFee: 2n, maxFee: 4n });
  // @ts-expect-error An unresolved conditional request cannot confirm a receipt.
  await chain.confirmGasPayment(hash, request);
  const receipt = await chain.confirmGasPayment(hash, opens ? plan.getPaymentIntent() : input);
  const amount: bigint = receipt.amount;
  return amount + budget.remaining;
}
const cryptoRef: SmartAccountCrypto = sdkNative;
const keystoreRef: PqKeystoreCrypto = sdkNative;
const infoRef = null as SchemeInfo | null;
const sessionRef = null as SessionKeyState | null;
const sessionModeCheck: SessionScopeMode | undefined = sessionRef?.scopeMode;
const recRef = null as RecoveryState | null;

const dummy20 = new Uint8Array(20).fill(0x11);
const target20 = new Uint8Array(20).fill(0x22);
const dummy32 = new Uint8Array(32).fill(0x33);
const dummy64 = new Uint8Array(64);
const dummy65 = new Uint8Array(65);
const lowS: Uint8Array = normalizeLowSEcdsa(1, new Uint8Array(64).fill(1));
const intBytes: Uint8Array = pushInt(40320);
const callBytes: Uint8Array = contractCallScript(dummy20, 'getAccount', [dummy20]);
const regBytes: Uint8Array = registerKeyScript(1, new Uint8Array(33));
const registration = keyFromRegistration(1, new Uint8Array(33));
rotateCustodyScript(dummy20, 1, registration, 100, undefined, dummy64);
grantSessionKeyScript(dummy20, registration, SESSION_SCOPE_DIRECT_CONTRACT, target20, 200, 5000000n, 100);
const rotBytes: Uint8Array = rotateCustodyScript(dummy20, 1, dummy32, 100, dummy65, dummy64);
const propBytes: Uint8Array = proposeThresholdScript(dummy20, 100, 1, [dummy32], dummy65);
const appBytes: Uint8Array = applyThresholdScript(dummy20);
const cancBytes: Uint8Array = cancelThresholdScript(dummy20, dummy32, dummy65);
const grantBytes: Uint8Array = grantSessionKeyScript(
  dummy20,
  dummy32,
  SESSION_SCOPE_DIRECT_CONTRACT,
  target20,
  200,
  5000000n,
  100,
  dummy65,
);
const revBytes: Uint8Array = revokeSessionKeyScript(dummy20, dummy32, 100, dummy65);
const revAllBytes: Uint8Array = revokeAllSessionsScript(dummy20, 100, dummy65);
const setGuardBytes: Uint8Array = setGuardiansScript(dummy20, 100, 1, [dummy32], dummy65);
const initRecProof = new Uint8Array(65);
initRecProof[0] = PROOF_TAG_THRESHOLD;
const initRecBytes: Uint8Array = initiateRecoveryScript(dummy20, 1, dummy32, 100, initRecProof);
const cancRecBytes: Uint8Array = cancelRecoveryScript(dummy20, dummy32, dummy65);
const finRecBytes: Uint8Array = finalizeRecoveryScript(dummy20);
const verifyByKhBytes: Uint8Array = verifyByKeyHashScript({ messageHash: dummy32, keyHash: dummy32, signature: dummy65 });
const propEmptyAuth: Uint8Array = proposeThresholdScript(dummy20, 100, 1, [dummy32]);
const rotEmptyAuth: Uint8Array = rotateCustodyScript(dummy20, 1, dummy32, 100, undefined, dummy65);

const pqStatus = checkPqQuorumCompleteness({ exists: true, custodySchemeId: 4, mode: 0 }, {});
const loginChallenge = buildOffchainLoginChallenge({
  networkMagic: 860833102,
  accountId: dummy20,
  epoch: 0,
  rosterGen: 0,
  domain: 'app.example',
  nonce: '1234',
});
const loginDigest: Uint8Array = loginChallenge.signingDigest;

function narrowHeader(h: KeystoreHeaderValidationResult): Uint8Array | null {
  return h.isWatchOnly ? null : h.salt;
}
function narrowDecrypted(d: DecryptedPqKeystoreResult): Uint8Array | null {
  return d.mode === 'watch-only' ? d.secretBytes : d.secretBytes;
}
const encPromise = encryptPqKeystore({
  schemeId: 4,
  mode: 'seed',
  secretBytes: dummy32,
  password: 'correct horse battery staple',
});
const regFee: bigint = estimateRegisterKeyFee(4, 100000n);
const retained: bigint = estimateSessionStorage(4, 100000n, { count: 2, registered: true, priorSlot: 'staleSession' }).revokeEach.retainedBytes;
const hwCap: ValidatedHardwareCapability = validateHardwareSignerCapability({
  schemes: [1, 2, 4],
  maxWitnessBytes: 4096,
  maxInvocationBytes: 6144,
  maxPreimageBytes: 256,
  supportsStreamingHash: true,
  firmwarePqVerified: true,
});
const clearPkt: ClearSigningPacket = buildClearSigningPacket({
  domain: 'DsaTx', accountId: new Uint8Array(20), epoch: 0n, rosterGen: 0n,
  schemeId: 4,
  networkMagic: 860833102,
  rawTxHash: dummy32,
});
const frames = encodeHardwareFrames(dummy32, { transport: 'APDU', sessionId: 1 });
const preferred: 9 = PREFERRED_PQC_SCHEME_ID;
const falconSeed: Uint8Array = expandFalcon1024Seed(dummy32);
const mnemonic24: string = entropyToMnemonic(dummy32);
const entropyCheck = assessMnemonicEntropy(mnemonic24, 4);

const customSchemes: SchemeRegistry = createSchemeRegistry([{
  id: 18,
  name: 'ML-DSA-87-pure-sim',
  family: 'Lattice',
  isPostQuantum: true,
  keyBytes: 2592,
  signatureBytes: 4627,
  verificationCpuUnits: 393216n,
  launchStatus: 'Reserved',
}]);
const push18Bytes: Uint8Array = pushSchemeId(18);
const narrowedSession: SessionSignerDescriptor = buildSessionSigner(dummy20, SESSION_SCOPE_CALLED_BY_GUARD, target20, {
  entryOnly: true,
  restrictContracts: ['0xd2a4cff31913016155e38e474a2c06d08be276cf'],
  denyContracts: ['0xef4073a0f2b305a38ec4050e4d3d28bc40ea63f5'],
});
const scopeOk: true = validateSessionSignerScope(narrowedSession, SESSION_SCOPE_CALLED_BY_GUARD, target20);
const sponsoredSigners: readonly [SponsoredSignerDescriptor, ...SessionSignerDescriptor[]] = buildSponsoredSigners(
  '0xef4073a0f2b305a38ec4050e4d3d28bc40ea63f5',
  [narrowedSession],
);
const batchedScript: Uint8Array = batchContractCallsScript([
  { contractHash: target20, method: 'transfer', args: [dummy20, target20, 100n, null], dropResult: true },
], { bootstrapAccountId: dummy20, maxScriptBytes: 102400 });
const trustedFwCheck: boolean = verifyHardwareFirmwareManifest(
  { imageSha256: dummy32, version: 1, minAcceptedVersion: 1, trustedVendorKeys: [{ schemeId: 4, publicKey: dummy32 }] },
  { trustedVendorKeys: [{ schemeId: 4, publicKey: dummy32 }] },
);
const checkOpening = (chain: DiscoveredChain, hash: Uint8Array, tagged: Uint8Array) =>
  chain.confirmSingleKeyOpening(hash, tagged);
void checkOpening;
const readSnapshot = async (rpc: Parameters<typeof discoverAccount>[0], trust: Parameters<typeof discoverAccount>[1]) => {
  const chain = await discoverAccount(rpc, trust, { batchSigningReads: true, batchAccountReads: true });
  const snapshot = await chain.getSigningSnapshot?.(dummy20);
  const height: number | undefined = snapshot?.height;
  const pk: Uint8Array | undefined = snapshot?.key?.publicKey;
  const payment = await prepareSingleKeyTransaction(chain, { accountId: dummy20, script: dummy32 });
  const ledgerIndex: number = payment.height;
  return { height, pk, ledgerIndex };
};
void readSnapshot;
const loginCheck = verifyOffchainLogin({} as DiscoveredChain, {
  accountId: dummy20,
  appDomain: 'app.example',
  payloadHash: dummy32,
  proof: dummy65,
  expectedEpoch: 1n,
  expectedRosterGen: 0n,
  expectedNetworkMagic: 860833102,
});

const witnessBytes: number | undefined = measureSingleKeyWitnesses(4).opening?.witnessBytes;
const rowBytes: number = sdkNative.measureSingleKeyWitnesses(4).registrationBytes;
void [witnessBytes, rowBytes];
const nextWindow: boolean = sdkNative.timelockStatus(99, { readyHeight: 100, endHeight: 120 }).nextBlockInWindow;
void nextWindow;
const remaining: number = sdkNative.timelockStatus(98, { readyHeight: 100, endHeight: 120 }).remainingWindowBlocks;
void remaining;

// @ts-expect-error legacy discovery helper must not exist.
void sdkNative.discoverV5;
// @ts-expect-error legacy manifest validator must not exist.
void sdkNative.assertManifestV5;

void [
  CRYPTOLIB_HASH,
  CONTRACT_CALL_INTEROP,
  PROOF_TAG_THRESHOLD,
  verifyByKhBytes,
  propEmptyAuth,
  rotEmptyAuth,
  trustedFwCheck,
  loginCheck,
  checkVersion,
  checkAbi,
  checkSchema,
  checkDelay,
  checkWindow,
  checkRecDelay,
  checkMaxRoster,
  checkMaxGuard,
  checkWitnessMax,
  checkMaxVerifGas,
  checkRegOverhead,
  checkHwMagic,
  checkHwHeader,
  firstMethodSafe,
  assertManifest,
  discoverAccount,
  verifySpareDeviceRebinding,
  verifyOffchainLogin,
  expected,
  lowS,
  intBytes,
  callBytes,
  regBytes,
  rotBytes,
  propBytes,
  appBytes,
  cancBytes,
  grantBytes,
  revBytes,
  revAllBytes,
  setGuardBytes,
  initRecBytes,
  cancRecBytes,
  finRecBytes,
  pqStatus,
  loginDigest,
  narrowHeader,
  narrowDecrypted,
  encPromise,
  regFee,
  retained,
  hwCap,
  clearPkt,
  frames,
  mnemonic24,
  entropyCheck,
  preferred,
  falconSeed,
  customSchemes,
  push18Bytes,
  narrowedSession,
  scopeOk,
  sponsoredSigners,
  batchedScript,
  assertHardwareSigningPreflight,
  decodeHardwareFrames,
  verifyHardwareFirmwareManifest,
  validateKeystoreHeader,
  decryptPqKeystore,
  bootstrapPrefixScript,
  parseSingleProof,
  parseBootstrapProof,
  parseThresholdProof,
  parseSessionProof,
  parseSmartAccountInvocation,
  buildSessionProof,
  buildSessionSigner,
  gasPayment,
  feeInvocation,
  cryptoRef,
  keystoreRef,
  infoRef,
  sessionRef,
  sessionModeCheck,
  recRef,
  resolveAccountIdentity, deriveAccountIdentity, findAccountIdentities, prepareIdentityActivation, prepareSingleKeyTransaction, encodeTaggedPublicKey, decodeTaggedPublicKey,
];

const offline = resolveAccountIdentity({ initialPublicKey: new Uint8Array(34) });
const fixedScript: Uint8Array = sdkNative.resolveAccountIdentity({ accountId: offline.accountId }).verificationScript;
// @ts-expect-error The original ID and a new opening key cannot be supplied together.
resolveAccountIdentity({ initialPublicKey: new Uint8Array(34), accountId: offline.accountId });
