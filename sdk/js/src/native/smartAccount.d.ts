export type Bytes = Uint8Array;
export type BaselineSchemeId = 1 | 2 | 3 | 4 | 5 | 6 | 7;
export type SchemeId = BaselineSchemeId | (number & {});
export type ActiveLaunchSchemeId = 1 | 2 | 4;
export type SchemeFamily = 'ECDSA' | 'MQ' | 'Lattice' | 'Hash' | 'PostQuantum' | (string & {});
export type SchemeLaunchStatus = 'Active' | 'Reserved';
export type SchemeStatus = 0 | 1 | 2;
export type AdminActionTag = 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8;
export type GuardianActionTag = 1;
export type SessionScopeMode = 1 | 2;

export interface SchemeDescriptor {
  readonly id: number;
  readonly name: string;
  readonly family: SchemeFamily;
  readonly isPostQuantum?: boolean;
  readonly keyBytes: number | null;
  readonly signatureBytes: number | null;
  readonly verificationCpuUnits: bigint | null;
  readonly launchStatus: SchemeLaunchStatus;
  readonly secretKeyBytes?: number;
  readonly classicalSecurityBits?: number;
}
export type SchemeRegistry = Readonly<Record<number, SchemeDescriptor>>;

export const CORE_HASH: '0x398dc3f0227d7efac5533ed5ce9937390c158084';
export const PROFILE_DIGEST: '66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6';
export const PROTOCOL_VERSION: 1;
export const RECORD_SCHEMA_VERSION: 1;
export const ABI_VERSION: 1;
export const BASELINE_MILLISECONDS_PER_BLOCK: 15000;
export const THRESHOLD_DELAY_BLOCKS: 40320;
export const THRESHOLD_WINDOW_BLOCKS: 40320;
export const RECOVERY_MIN_DELAY_BLOCKS: 40320;
export const RECOVERY_WINDOW_BLOCKS: 40320;
export const THRESHOLD_ROSTER_MAX: 10;
export const GUARDIAN_ROSTER_MAX: 10;
export const WITNESS_INVOCATION_MAX_BYTES: 67072;
export const VERIFICATION_SCRIPT_MAX_BYTES: 1024;
export const TRANSACTION_MAX_BYTES: 102400;
export const APP_DOMAIN_MAX_BYTES: 256;
export const BASE_CPU_UNITS: 32768;
export const CONTRACT_CALL_CPU_UNITS: 32768;
export const HUYAO_UNIFIED_OPCODE_FEMTO_UNITS: 7242;
export const HUYAO_UNIFIED_PUSHINT8_OPCODE_FEMTO_UNITS: 7853;
export const HUYAO_UNIFIED_PUSHINT16_OPCODE_FEMTO_UNITS: 7900;
export const HUYAO_PROXY_OPCODE_FEMTO_UNITS: 17381;
export const MAX_VERIFICATION_GAS_DATOSHI: 150000000n;
export const CHECKSIG_GENERIC_INTEROP: '2d9c4132';
export const CONTRACT_CALL_INTEROP: '627d5b52';
export const CRYPTOLIB_HASH: '0x726cb6e0cd8628a1350a611384688911ab75f51b';
export const SESSION_SCOPE_DIRECT_CONTRACT: 1;
export const SESSION_SCOPE_CALLED_BY_GUARD: 2;
export const ACTION_ROTATE: 1;
export const ACTION_PROPOSE_THRESHOLD: 2;
export const ACTION_CANCEL_THRESHOLD: 3;
export const ACTION_GRANT_SESSION: 4;
export const ACTION_REVOKE_SESSION: 5;
export const ACTION_SET_GUARDIANS: 6;
export const ACTION_CANCEL_RECOVERY: 7;
export const ACTION_REVOKE_ALL_SESSIONS: 8;
export const GUARDIAN_ACTION_INITIATE_RECOVERY: 1;
export const PROOF_TAG_SINGLE: 0;
export const PROOF_TAG_BOOTSTRAP: 1;
export const PROOF_TAG_THRESHOLD: 2;
export const PROOF_TAG_SESSION: 3;
export const PROOF_TAG_BOOTSTRAP_THRESHOLD: 4;
export const THRESHOLD_GENESIS_DOMAIN: 2;
export const REGISTER_KEY_STORAGE_OVERHEAD_BYTES: 38;
export const HARDWARE_FRAME_MAGIC: 'SA';
export const HARDWARE_FRAME_HEADER_BYTES: 16;

export type HardwareTransportKind = 'HID' | 'APDU' | 'BLE' | 'QR';
export interface HardwareTransportProfile {
  readonly name: HardwareTransportKind;
  readonly maxFrameBytes: number;
  readonly usablePayloadBytes: number;
}
export const HARDWARE_TRANSPORTS: Readonly<Record<HardwareTransportKind, HardwareTransportProfile>>;

export const SCHEMES: Readonly<Record<BaselineSchemeId, SchemeDescriptor>> & SchemeRegistry;
export const METHODS: readonly (readonly [string, string, boolean, ...string[]])[];
export const EVENTS: readonly (readonly [string, ...string[]])[];

export function createSchemeRegistry(extensions?: readonly SchemeDescriptor[] | Readonly<Record<number, SchemeDescriptor>>): SchemeRegistry;
export function schemeProfile(schemeId: number, schemes?: SchemeRegistry): SchemeDescriptor;
export function encodeTaggedPublicKey(schemeId: number, publicKey: Bytes, options?: SchemeLookupOptions): Bytes;
export function decodeTaggedPublicKey(tagged: Bytes, options?: SchemeLookupOptions): {
  readonly schemeId: number;
  readonly publicKey: Bytes;
};
export function isPostQuantumScheme(schemeId: number, schemes?: SchemeRegistry): boolean;
export function bytes(value: unknown, length: number, label?: string): Bytes;
export function u8(value: unknown, label?: string): number;
export function u32(value: unknown, label?: string): number;
export function uint(value: unknown, max?: bigint, label?: string, min?: bigint): bigint;
export function toU64(value: bigint | number, label?: string): bigint;
export function fromHex(value: string, length: number): Bytes;
export function toHex(value: Bytes): string;
export function compareBytes(left: Bytes, right: Bytes): number;
export function hash160(value: unknown, label?: string): Bytes;
export function fromDisplayHash160(display: string): Bytes;
export function toDisplayHash160(wire: Bytes): string;
export function fromDisplayHash256(display: string): Bytes;
export function toDisplayHash256(wire: Bytes): string;
export function normalizeLowSEcdsa(schemeId: 1 | 2, signature: Bytes): Bytes;
export function pushSmallInt(value: number): Bytes;
export function pushSchemeId(schemeId: number): Bytes;
export function pushInt(value: bigint | number): Bytes;
export function pushBytes(data: Bytes): Bytes;

export type VmScriptArg = null | boolean | number | bigint | string | Bytes | readonly VmScriptArg[];

export interface SchemeLookupOptions {
  readonly schemes?: SchemeRegistry;
}

export interface SingleKeyWitnessSize {
  readonly invocationBytes: number;
  readonly verificationBytes: number;
  readonly witnessBytes: number;
}

/** Per-signer sizes, excluding the witness count. A path above the invocation limit is null. */
export function measureSingleKeyWitnesses(schemeId: number, options?: SchemeLookupOptions): {
  readonly native: SingleKeyWitnessSize | null;
  readonly opening: SingleKeyWitnessSize | null;
  readonly payment: SingleKeyWitnessSize | null;
  readonly registrationBytes: number;
};

export function nativeUnifiedScript(commitment32: Bytes): Bytes;
export function nativeUnifiedInvocation(
  schemeId: number,
  publicKey: Bytes,
  signature: Bytes,
  options?: SchemeLookupOptions,
): Bytes;
export function parseNativeUnifiedInvocation(
  script: Bytes,
  options?: SchemeLookupOptions,
): {
  readonly schemeId: number;
  readonly publicKey: Bytes;
  readonly signature: Bytes;
};
export function proxyScript(accountId: Bytes): Bytes;
export function bootstrapPrefixScript(accountId: Bytes, trailingScript?: Bytes): Bytes;
export function contractCallScript(
  contractHash: Bytes | string,
  method: string,
  args?: readonly VmScriptArg[],
  callFlags?: number,
  trailingScript?: Bytes,
): Bytes;
export interface BatchContractCallItem {
  readonly contractHash: Bytes | string;
  readonly method: string;
  readonly args?: readonly VmScriptArg[];
  readonly callFlags?: number;
  readonly dropResult?: boolean;
}
export interface BatchContractCallsOptions {
  readonly bootstrapAccountId?: Bytes | string | null;
  readonly dropResults?: boolean;
  readonly trailingScript?: Bytes;
  readonly maxScriptBytes?: number;
}
export function batchContractCallsScript(
  calls: readonly BatchContractCallItem[],
  options?: BatchContractCallsOptions,
): Bytes;
declare const registrationBrand: unique symbol;
export type KeyRegistration = { readonly schemeId: number; readonly [registrationBrand]: true };
export function keyFromRegistration(schemeId: number, publicKey: Bytes, options?: SchemeLookupOptions): KeyRegistration;
export function registerKeyScript(schemeId: number, publicKey: Bytes, trailingScript?: Bytes, options?: SchemeLookupOptions): Bytes;
export function rotateCustodyScript(
  accountId: Bytes,
  newSchemeId: number,
  newKeyHash32: Bytes | KeyRegistration,
  expiryBlock: number,
  oldAuth: Bytes | undefined,
  newSig: Bytes,
  trailingScript?: Bytes,
  options?: SchemeLookupOptions,
): Bytes;
export function proposeThresholdScript(
  accountId: Bytes,
  expiryBlock: number,
  thresholdM: number,
  members: readonly Bytes[],
  authProof?: Bytes,
  trailingScript?: Bytes,
): Bytes;
export function applyThresholdScript(accountId: Bytes, trailingScript?: Bytes): Bytes;
export function cancelThresholdScript(
  accountId: Bytes,
  rid32: Bytes,
  authProof?: Bytes,
  trailingScript?: Bytes,
): Bytes;
export function grantSessionKeyScript(
  accountId: Bytes,
  sessionKeyHash32: Bytes | KeyRegistration,
  scopeMode: SessionScopeMode,
  allowedContract: Bytes | string,
  validUntilBlock: number,
  maxFeePerTx: bigint | number,
  expiryBlock: number,
  authProof?: Bytes,
  trailingScript?: Bytes,
): Bytes;
export function revokeSessionKeyScript(
  accountId: Bytes,
  sessionKeyHash32: Bytes,
  expiryBlock: number,
  authProof?: Bytes,
  trailingScript?: Bytes,
): Bytes;
export function revokeAllSessionsScript(
  accountId: Bytes,
  expiryBlock: number,
  authProof?: Bytes,
  trailingScript?: Bytes,
): Bytes;
export function setGuardiansScript(
  accountId: Bytes,
  expiryBlock: number,
  guardianThresholdM: number,
  guardians: readonly Bytes[],
  authProof?: Bytes,
  trailingScript?: Bytes,
): Bytes;
export function initiateRecoveryScript(
  accountId: Bytes,
  newSchemeId: number,
  newKeyHash32: Bytes,
  expiryBlock: number,
  guardianProof: Bytes,
  trailingScript?: Bytes,
  options?: SchemeLookupOptions,
): Bytes;
export function cancelRecoveryScript(
  accountId: Bytes,
  rid32: Bytes,
  authProof?: Bytes,
  trailingScript?: Bytes,
): Bytes;
export function finalizeRecoveryScript(accountId: Bytes, trailingScript?: Bytes): Bytes;
export function verifyByKeyHashScript(input: {
  readonly messageHash: Bytes;
  readonly keyHash: Bytes;
  readonly signature: Bytes;
  readonly trailingScript?: Bytes;
}): Bytes;
export interface LegacyMigrationNep17Transfer {
  readonly assetHash: Bytes | string;
  readonly amount: bigint | number | string;
  readonly data?: string | boolean | number | bigint | Bytes | null;
}
export interface LegacyMigrationNep11Transfer {
  readonly assetHash: Bytes | string;
  readonly tokenId: Bytes | string;
  readonly data?: string | boolean | number | bigint | Bytes | null;
}
export interface LegacyAccountMigrationScriptInput {
  readonly fromScriptHash: Bytes | string;
  readonly toReceivingAddress: Bytes | string;
  readonly nep17Transfers?: readonly LegacyMigrationNep17Transfer[];
  readonly nep11Transfers?: readonly LegacyMigrationNep11Transfer[];
  readonly clearVote?: boolean;
  readonly neoContractHash?: Bytes | string;
}
export function buildLegacyAccountMigrationScript(input: LegacyAccountMigrationScriptInput): Bytes;

export interface ThresholdProofEntry {
  keyHash: Bytes;
  signature: Bytes;
  schemeId?: number;
}
export type RosterMemberRef = Bytes | { readonly keyHash: Bytes; readonly schemeId: number };
export function buildSingleProof(signature: Bytes, schemeId?: number, options?: SchemeLookupOptions): Bytes;
export function buildBootstrapProof(schemeId: number, publicKey: Bytes, signature: Bytes, options?: SchemeLookupOptions): Bytes;
export function buildThresholdProof(
  entries: readonly ThresholdProofEntry[],
  roster: readonly Bytes[] | { roster: readonly Bytes[]; schemes?: SchemeRegistry },
): Bytes;
export function buildSessionProof(sessionKeyHash: Bytes, signature: Bytes, schemeId?: number, options?: SchemeLookupOptions): Bytes;
export function parseSingleProof(blob: Bytes, expectedSigBytes?: number): { tag: 0; signature: Bytes };
export function parseBootstrapProof(blob: Bytes, options?: SchemeLookupOptions): { tag: 1; schemeId: number; publicKey: Bytes; signature: Bytes };
export function parseThresholdProof(
  blob: Bytes,
  roster: readonly RosterMemberRef[],
  rosterSchemesByKeyHash?: ReadonlyMap<string, number> | Record<string, number> | ((keyHash: Bytes) => number | undefined),
  options?: SchemeLookupOptions,
): { tag: 2; signerMask: number; count: number; entries: Array<{ bitIndex: number; keyHash: Bytes; schemeId: number; signature: Bytes }> };
export interface ThresholdBootstrapMemberInput {
  readonly schemeId: number;
  readonly publicKey: Bytes;
  readonly signature?: Bytes | null;
  readonly keyHash?: Bytes | null;
}
export interface ThresholdBootstrapProofResult {
  readonly tag: 4;
  readonly thresholdM: number;
  readonly rosterCount: number;
  readonly members: Array<{ index: number; schemeId: number; publicKey: Bytes; keyHash: Bytes | null }>;
  readonly signerMask: number;
  readonly selectedIndices: number[];
  readonly signatures: Bytes[];
  readonly accountId: Bytes | null;
}
export function buildThresholdBootstrapProof(
  input: { readonly thresholdM: number; readonly members: readonly ThresholdBootstrapMemberInput[] },
  options?: SchemeLookupOptions & { readonly sha256?: (data: Bytes) => Bytes },
): Bytes;
export function parseSessionProof(blob: Bytes, expectedSigBytes?: number): { tag: 3; sessionKeyHash: Bytes; signature: Bytes };
export function parseThresholdBootstrapProof(
  blob: Bytes,
  options?: SchemeLookupOptions & { readonly sha256?: (data: Bytes) => Bytes },
): ThresholdBootstrapProofResult;
export function smartAccountInvocation(proofBlob: Bytes): Bytes;
export function parseSmartAccountInvocation(script: Bytes): {
  readonly tag: number;
  readonly proofBlob: Bytes;
};

export type WitnessConditionDescriptor =
  | { readonly type: 'Boolean'; readonly expression: boolean }
  | { readonly type: 'CalledByEntry' }
  | { readonly type: 'ScriptHash'; readonly hash: string }
  | { readonly type: 'CalledByContract'; readonly hash: string }
  | { readonly type: 'Group'; readonly group: string }
  | { readonly type: 'CalledByGroup'; readonly group: string }
  | { readonly type: 'Not'; readonly expression: WitnessConditionDescriptor }
  | { readonly type: 'And'; readonly expressions: readonly WitnessConditionDescriptor[] }
  | { readonly type: 'Or'; readonly expressions: readonly WitnessConditionDescriptor[] };

export interface WitnessRuleDescriptor {
  readonly action: 'Allow' | 'Deny';
  readonly condition: WitnessConditionDescriptor;
}

export interface SessionSignerOptions {
  readonly useWitnessRules?: boolean;
  readonly entryOnly?: boolean;
  readonly restrictContracts?: readonly (Bytes | string)[];
  readonly restrictGroups?: readonly (Bytes | string)[];
  readonly denyContracts?: readonly (Bytes | string)[];
  readonly extraRules?: readonly WitnessRuleDescriptor[];
}

export type SessionSignerDescriptor =
  | { readonly account: string; readonly scopes: 'CustomContracts'; readonly allowedContracts: readonly string[] }
  | {
      readonly account: string;
      readonly scopes: 'WitnessRules';
      readonly rules: readonly WitnessRuleDescriptor[];
    };

export interface SponsoredSignerDescriptor {
  readonly account: string;
  readonly scopes: 'None';
}

export function buildSessionSigner(
  proxyAddress: Bytes | string,
  scopeMode: SessionScopeMode,
  allowedContract: Bytes | string,
  options?: SessionSignerOptions,
): SessionSignerDescriptor;

export function validateSessionSignerScope(
  signer: SessionSignerDescriptor | { readonly scopes: string; readonly allowedContracts?: readonly string[]; readonly rules?: readonly WitnessRuleDescriptor[] },
  scopeMode: SessionScopeMode,
  allowedContract: Bytes | string,
): true;

export function buildSponsoredSigners<T extends { readonly account: string }>(
  payerAccount: Bytes | string | { readonly account: Bytes | string; readonly scopes?: 'None' },
  accountSigners: readonly T[],
): readonly [SponsoredSignerDescriptor, ...(readonly T[])];

export function estimateUnifiedWitnessFee(sigCpuUnits: bigint | number, execFeeFactor?: bigint | number, schemeId?: number): bigint;
export function estimateProxyWitnessFee(sigCpuSum: bigint | number, execFeeFactor?: bigint | number): bigint;
export function estimateRegisterKeyFee(schemeId: number, storagePrice: bigint | number, options?: SchemeLookupOptions): bigint;
export interface SessionStorageStep {
  /** Storage charge for this step only, excluding execution and network fees. */
  readonly feeDatoshi: bigint;
  /** Signed change in logical bytes since before the grants. Shrinkage does not refund fees. */
  readonly retainedBytes: bigint;
}
/** Distinct keys with one starting state and price, followed by either revocation path. */
export function estimateSessionStorage(schemeId: number, storagePrice: bigint | number, options?: SchemeLookupOptions & {
  /** Positive UInt32, defaults to one. */
  readonly count?: number;
  /** All public keys already exist in the global registry. Defaults to false. */
  readonly registered?: boolean;
  /** Older records require registered keys and a generation change. Defaults to empty. */
  readonly priorSlot?: 'empty' | 'staleSession' | 'staleRevocation';
}): {
  readonly grant: SessionStorageStep;
  readonly revokeEach: SessionStorageStep;
  readonly revokeAll: SessionStorageStep;
};
export function effectiveTimelockBlocks(baseBlocks15s: number, millisecondsPerBlock?: number): number;
export interface EstimatedTimelockWindow {
  readonly millisecondsPerBlock: number;
  readonly effectiveDelayBlocks: number;
  readonly effectiveWindowBlocks: number;
  readonly estimatedDelaySeconds: number;
  readonly estimatedWindowSeconds: number;
  readonly readyHeight: number | null;
  readonly endHeight: number | null;
}
export function estimateTimelockWindow(
  baseBlocks15s?: number,
  millisecondsPerBlock?: number,
  currentHeight?: number | null,
  windowBlocks15s?: number,
): EstimatedTimelockWindow;

/** Timing only. Pass stale when the record no longer matches current authority. */
export function timelockStatus(
  height: number,
  window: { readonly readyHeight: number; readonly endHeight: number; readonly stale?: boolean },
): Readonly<{
  blocksUntilReady: number;
  blocksRemaining: number;
  /** Unconfirmed heights inside the inclusive window. Zero for stale records. */
  remainingWindowBlocks: number;
  stale: boolean;
  ready: boolean;
  expired: boolean;
  nextBlockInWindow: boolean;
}>;

export type TransactionWitnessFeeSpec =
  | bigint
  | number
  | { readonly kind: 'unified'; readonly sigCpuUnits: bigint | number; readonly schemeId?: number }
  | { readonly kind: 'proxy'; readonly sigCpuUnits: bigint | number }
  | { readonly kind: 'thresholdGenesis'; readonly sigCpuUnits?: bigint | number; readonly selectedSchemeIds?: readonly number[] };

export interface TransactionVerificationFeeEstimate {
  readonly witnessCount: number;
  readonly witnessFeesDatoshi: readonly bigint[];
  readonly totalDatoshi: bigint;
  readonly maxVerificationGasDatoshi: bigint;
  readonly withinBudget: boolean;
}

export function estimateTransactionVerificationFee(
  witnessFeesOrSpecs: readonly TransactionWitnessFeeSpec[],
  options?: { readonly execFeeFactor?: bigint | number; readonly maxVerificationGas?: bigint | number },
): TransactionVerificationFeeEstimate;

export interface RosterExpressibilityResult {
  readonly expressible: boolean;
  readonly maxProofBytes: number;
  readonly maxInvocationBytes: number;
  readonly sigCpuUnits: bigint;
  readonly maxGasDatoshi: bigint;
  readonly reason: string;
}

export function checkRosterExpressibility(
  thresholdM: number,
  memberSchemeIds: readonly number[],
  execFeeFactor?: bigint | number,
  options?: SchemeLookupOptions,
): RosterExpressibilityResult;

export interface PendingThresholdState {
  rid: Bytes;
  readyHeight: number;
  endHeight: number;
  epoch: bigint;
  rosterGen: bigint;
  thresholdM: number;
  members: Bytes[];
}

export interface AccountState {
  exists: boolean;
  custodySchemeId: number;
  custodyKeyHash: Bytes;
  mode: number;
  epoch: bigint;
  rosterGen: bigint;
  thresholdM: number;
  members: Bytes[];
  pendingChange?: PendingThresholdState | null;
  sessionEpoch?: bigint;
}

export type PqSecurityLevel = 'all_keys_pq' | 'hybrid_co_auth' | 'pq_required' | 'pq_supported' | 'classic_only';
export interface PqQuorumStatus {
  pqProtected: boolean;
  custodyIsPq: boolean;
  allKeysPq: boolean;
  hybridCoAuth: boolean;
  pqSecurityLevel: PqSecurityLevel;
  classicCount: number;
  thresholdM: number;
  nonPqSessionCount: number;
  sessionWarning: string | null;
  reason: string;
}

export interface PqQuorumAccountInput {
  readonly exists: boolean;
  readonly custodySchemeId: number;
  readonly custodyKeyHash?: Bytes | string | null;
  readonly mode: number;
  readonly thresholdM?: number;
  readonly members?: readonly (Bytes | string)[];
}

export interface PqQuorumCompletenessOptions {
  readonly schemeStatuses?: Readonly<Record<number, number>> | null;
  readonly schemes?: SchemeRegistry;
  readonly activeSessionSchemes?: readonly number[] | null;
  readonly recovery?: {
    readonly guardianThresholdM: number;
    readonly guardians: readonly (Bytes | string)[];
  } | null;
}

export function checkPqQuorumCompleteness(
  accountState: PqQuorumAccountInput | AccountState | null | undefined,
  keySchemeMap: ReadonlyMap<string, number> | Record<string, number>,
  options?: PqQuorumCompletenessOptions,
): PqQuorumStatus;

export type WalletDerivationLayer = 'neo-pq-seed/v1' | 'BIP32/SLIP-10';
export interface BackupDerivationCoordinates {
  readonly layer?: WalletDerivationLayer;
  readonly account: number;
  readonly index: number;
}

export interface MemberDerivationRecord {
  readonly keyHash: string;
  readonly schemeId: number;
  readonly layer: WalletDerivationLayer;
  readonly account: number;
  readonly index: number;
}

export interface PostRotationBackupInput {
  accountId: Bytes | string;
  receivingAddress: Bytes | string;
  schemeId: number;
  keyHash: Bytes | string;
  networkMagic?: number;
  epoch?: bigint | number;
  derivation?: BackupDerivationCoordinates | null;
  memberDerivations?: readonly (BackupDerivationCoordinates & { keyHash: Bytes | string; schemeId: number })[] | null;
}

export interface PostRotationBackupRecord {
  readonly schema: 'neo-sa-backup/v1';
  readonly accountId: string;
  readonly accountIdWireHex: string;
  readonly receivingAddress: string;
  readonly custodySchemeId: number;
  readonly custodyKeyHash: string;
  readonly networkMagic: number | null;
  readonly epoch: string | null;
  readonly derivation: Readonly<Required<BackupDerivationCoordinates>> | null;
  readonly memberDerivations: readonly MemberDerivationRecord[];
}

export function createPostRotationBackupRecord(input: PostRotationBackupInput, options?: SchemeLookupOptions): PostRotationBackupRecord;

export interface HardwareSignerCapability {
  readonly schemes: readonly number[];
  readonly maxWitnessBytes: number;
  readonly maxInvocationBytes: number;
  readonly maxPreimageBytes: number;
  readonly supportsStreamingHash: boolean;
  readonly firmwarePqVerified: boolean;
}

export interface ValidatedHardwareCapability {
  readonly valid: true;
  readonly authenticated: boolean;
  readonly downgradedToClassic: boolean;
  readonly effectiveSchemes: readonly number[];
  readonly maxWitnessBytes: number;
  readonly maxInvocationBytes: number;
  readonly maxPreimageBytes: number;
  readonly supportsStreamingHash: boolean;
  readonly firmwarePqVerified: boolean;
  readonly warning: string | null;
  readonly retiringWarning?: string | null;
}

export interface HardwareValidationOptions {
  readonly authenticated?: boolean;
  readonly schemeStatuses?: Readonly<Record<number, number>> | null;
  readonly allowRetiring?: boolean;
  readonly allowReserved?: boolean;
  readonly schemes?: SchemeRegistry;
}

export type HardwareSigningPreflightIntent = 'spend' | 'migrate' | 'register' | 'bootstrap' | 'rotate_target';

export interface HardwareSigningPreflightRequest {
  readonly schemeId: number;
  readonly track?: 'A' | 'B';
  readonly domain?: ClearSigningDomain;
  readonly intent?: HardwareSigningPreflightIntent;
  readonly witnessBytes?: number;
  readonly invocationBytes?: number;
  readonly preimageBytes?: number;
}

export function validateHardwareSignerCapability(
  capability: HardwareSignerCapability,
  options?: HardwareValidationOptions,
): ValidatedHardwareCapability;

export function assertHardwareSigningPreflight(
  capability: HardwareSignerCapability,
  request: HardwareSigningPreflightRequest,
  options?: HardwareValidationOptions,
): ValidatedHardwareCapability;

export function encodeHardwareFrames(
  payload: Bytes,
  options?: { readonly transport?: HardwareTransportKind | number; readonly sessionId?: number },
): readonly Bytes[];

export type SignatureVerifierFn = (signature: Bytes, message32: Bytes, publicKey: Bytes, schemeId?: number) => boolean;

export interface SmartAccountCryptoAdapters {
  sha256: (data: Bytes) => Bytes;
  ripemd160: (data: Bytes) => Bytes;
  verifyEcdsa?: (schemeId: 1 | 2, signature: Bytes, digest: Bytes, publicKey: Bytes) => boolean;
  verifyMlDsa65?: (signature: Bytes, digest: Bytes, publicKey: Bytes) => boolean;
  verifySlhDsa128s?: (signature: Bytes, digest: Bytes, publicKey: Bytes) => boolean;
  verifiers?: Readonly<Record<number, SignatureVerifierFn>>;
  schemes?: SchemeRegistry | readonly SchemeDescriptor[];
}

export interface OffchainLoginChallengeInput {
  networkMagic: number;
  accountId: Bytes;
  epoch: bigint | number;
  rosterGen: bigint | number;
  domain: string;
  nonce: string;
}

export interface OffchainLoginChallenge {
  readonly networkMagic: number;
  readonly accountId: Bytes;
  readonly epoch: bigint;
  readonly rosterGen: bigint;
  readonly domain: string;
  readonly nonce: string;
  readonly challengeHash: Bytes;
  readonly signingDigest: Bytes;
}

export type ClearSigningDomain = 'Dnative' | 'DsaTx' | 'DsaAdmin' | 'DsaGuardian' | 'DsaMsg' | 'Dmsg';

export interface ClearSigningRequest {
  readonly domain: ClearSigningDomain;
  readonly schemeId: number;
  readonly networkMagic: number;
  readonly scriptParsed?: boolean;
  readonly rawTxHash?: Bytes;
  readonly accountId?: Bytes;
  readonly epoch?: bigint | number;
  readonly rosterGen?: bigint | number;
  readonly guardianGen?: bigint | number;
  readonly actionTag?: AdminActionTag;
  readonly newSchemeId?: number;
  readonly newKeyHash?: Bytes;
  readonly expiryBlock?: number;
  readonly thresholdM?: number;
  readonly members?: readonly Bytes[];
  readonly rid?: Bytes;
  readonly sessionKeyHash?: Bytes;
  readonly scopeMode?: SessionScopeMode;
  readonly allowedContract?: Bytes | string;
  readonly validUntilBlock?: number;
  readonly maxFeePerTx?: bigint | number;
  readonly sessionEpoch?: bigint | number;
  readonly guardianThresholdM?: number;
  readonly guardians?: readonly Bytes[];
  readonly appDomain?: string | Bytes;
  readonly payloadHash?: Bytes;
  readonly appId?: string | Bytes;
  readonly message?: string | Bytes;
}

export interface ClearSigningPacket {
  readonly domain: ClearSigningDomain;
  readonly schemeId: number;
  readonly preimageBytes: number;
  readonly preimage: Bytes;
  readonly signingDigest: Bytes;
  readonly warning: string | null;
  readonly displayFields: Readonly<Record<string, unknown>>;
}

export interface NativeOffchainMessageInput {
  readonly networkMagic: number;
  readonly schemeId: number;
  readonly appId: string | Bytes;
  readonly message: string | Bytes;
  readonly publicKey: Bytes;
  readonly signature: Bytes;
  readonly expectedAddress?: Bytes | string | null;
}

export interface HardwareFrameReassembler {
  readonly pushFrame: (frame: Bytes) => {
    readonly complete: boolean;
    readonly receivedChunks: number;
    readonly totalChunks: number;
  };
  readonly finalize: () => Bytes;
}

export interface HardwareFirmwareCoSignature {
  readonly schemeId: number;
  readonly vendorPublicKey: Bytes;
  readonly signature: Bytes;
}

export interface HardwareFirmwareManifestInput {
  readonly imageSha256: Bytes;
  readonly version: number;
  readonly minAcceptedVersion: number;
  readonly pqSchemeId?: number;
  readonly pqVendorPublicKey?: Bytes;
  readonly pqSignature?: Bytes;
  readonly coSignatures?: readonly HardwareFirmwareCoSignature[];
  readonly firmwarePqVerified?: boolean;
  readonly classicVendorSchemeId?: 1 | 2;
  readonly classicVendorPublicKey?: Bytes;
  readonly classicSignature?: Bytes;
  readonly trustedVendorKeys?: readonly ({ readonly schemeId: number; readonly publicKey: Bytes | string } | string)[];
}

export interface SmartAccountCrypto {
  readonly computeCommitment: (schemeId: number, publicKey: Bytes) => Bytes;
  readonly nativeUnifiedAddress: {
    (commitment: Bytes, isCommitment: true): Bytes;
    (schemeId: number, publicKey: Bytes): Bytes;
  };
  readonly nativeDigest: (networkMagic: number, rawTxHash32: Bytes, schemeId: number) => Bytes;
  readonly nativeMessageDigest: (networkMagic: number, schemeId: number, appId: string | Bytes, message: string | Bytes) => Bytes;
  readonly keyHash: (schemeId: number, publicKey: Bytes) => Bytes;
  readonly resolveAccountIdentity: typeof resolveAccountIdentity;
  readonly prepareSingleKeyTransaction: typeof prepareSingleKeyTransaction;
  readonly prepareSingleKeyGasPayment: typeof prepareSingleKeyGasPayment;
  readonly prepareIdentityActivation: typeof prepareIdentityActivation;
  readonly accountIdFromKeyHash: (keyHash: Bytes) => Bytes;
  readonly thresholdGenesisHash: (thresholdM: number, memberKeyHashes: readonly Bytes[]) => Bytes;
  readonly thresholdGenesisAccountId: (thresholdM: number, memberKeyHashes: readonly Bytes[]) => Bytes;
  readonly proxyAddress: (accountId: Bytes) => Bytes;
  readonly txDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, rosterGen: bigint | number, rawTxHash32: Bytes) => Bytes;
  readonly adminDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, rosterGen: bigint | number, actionTag: AdminActionTag, payloadHash32: Bytes) => Bytes;
  readonly guardianDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, guardianGen: bigint | number, actionTag: GuardianActionTag, payloadHash32: Bytes) => Bytes;
  readonly messageDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, rosterGen: bigint | number, appDomain: string | Bytes, payloadHash32: Bytes) => Bytes;
  readonly rotatePayloadHash: (newSchemeId: number, newKeyHash32: Bytes, expiryBlock: number) => Bytes;
  readonly normalizeThresholdMembers: (thresholdM: number, members: readonly Bytes[]) => Bytes[];
  readonly proposeThresholdPayloadHash: (expiryBlock: number, thresholdM: number, members: readonly Bytes[]) => Bytes;
  readonly grantSessionPayloadHash: (sessionKeyHash32: Bytes, scopeMode: SessionScopeMode, allowedContract: Bytes | string, validUntilBlock: number, maxFeePerTx: bigint | number, expiryBlock: number, sessionEpoch: bigint | number) => Bytes;
  readonly revokeSessionPayloadHash: (sessionKeyHash32: Bytes, expiryBlock: number) => Bytes;
  readonly revokeAllSessionsPayloadHash: (expiryBlock: number, sessionEpoch: bigint | number) => Bytes;
  readonly setGuardiansPayloadHash: (expiryBlock: number, guardianGen: bigint | number, guardianThresholdM: number, guardians: readonly Bytes[]) => Bytes;
  readonly initiateRecoveryPayloadHash: (newSchemeId: number, newKeyHash32: Bytes, expiryBlock: number) => Bytes;
  readonly rotateDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, rosterGen: bigint | number, newSchemeId: number, newKeyHash32: Bytes, expiryBlock: number) => Bytes;
  readonly proposeThresholdDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, rosterGen: bigint | number, expiryBlock: number, thresholdM: number, members: readonly Bytes[]) => Bytes;
  readonly cancelThresholdDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, rosterGen: bigint | number, rid32: Bytes) => Bytes;
  readonly grantSessionDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, rosterGen: bigint | number, sessionKeyHash32: Bytes, scopeMode: SessionScopeMode, allowedContract: Bytes | string, validUntilBlock: number, maxFeePerTx: bigint | number, expiryBlock: number, sessionEpoch: bigint | number) => Bytes;
  readonly revokeSessionDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, rosterGen: bigint | number, sessionKeyHash32: Bytes, expiryBlock: number) => Bytes;
  readonly revokeAllSessionsDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, rosterGen: bigint | number, expiryBlock: number, sessionEpoch: bigint | number) => Bytes;
  readonly setGuardiansDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, rosterGen: bigint | number, expiryBlock: number, guardianGen: bigint | number, guardianThresholdM: number, guardians: readonly Bytes[]) => Bytes;
  readonly initiateRecoveryDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, guardianGen: bigint | number, newSchemeId: number, newKeyHash32: Bytes, expiryBlock: number) => Bytes;
  readonly cancelRecoveryDigest: (networkMagic: number, accountId: Bytes, epoch: bigint | number, rosterGen: bigint | number, rid32: Bytes) => Bytes;
  readonly buildOffchainLoginChallenge: (input: OffchainLoginChallengeInput) => OffchainLoginChallenge;
  readonly verifySignature: (
    schemeId: number,
    message32: Bytes,
    signature: Bytes,
    publicKey: Bytes,
    adapters?: Partial<Pick<SmartAccountCryptoAdapters, 'verifyEcdsa' | 'verifyMlDsa65' | 'verifySlhDsa128s' | 'verifiers' | 'schemes'>>,
  ) => boolean;
  readonly verifyNativeOffchainMessage: (
    input: NativeOffchainMessageInput,
    adapters?: Partial<Pick<SmartAccountCryptoAdapters, 'verifyEcdsa' | 'verifyMlDsa65' | 'verifySlhDsa128s' | 'verifiers' | 'schemes'>>,
  ) => boolean;
  readonly buildClearSigningPacket: (request: ClearSigningRequest, options?: SchemeLookupOptions) => ClearSigningPacket;
  readonly createHardwareFrameReassembler: (options: {
    readonly expectedSha256: Bytes;
    readonly expectedSessionId?: number;
  }) => HardwareFrameReassembler;
  readonly decodeHardwareFrames: (
    frames: readonly Bytes[],
    expectedSha256: Bytes,
    options?: { readonly expectedSessionId?: number },
  ) => Bytes;
  readonly verifyHardwareFirmwareManifest: (
    manifest: HardwareFirmwareManifestInput,
    adapters?: Partial<Pick<SmartAccountCryptoAdapters, 'verifyEcdsa' | 'verifyMlDsa65' | 'verifySlhDsa128s' | 'verifiers' | 'schemes'>> & {
      readonly schemeStatuses?: Readonly<Record<number, number>>;
      readonly trustedVendorKeys?: HardwareFirmwareManifestInput['trustedVendorKeys'];
    },
  ) => boolean;
}

export function createSmartAccountCrypto(adapters: SmartAccountCryptoAdapters): SmartAccountCrypto;

export const computeCommitment: SmartAccountCrypto['computeCommitment'];
export const nativeUnifiedAddress: SmartAccountCrypto['nativeUnifiedAddress'];
export const nativeDigest: SmartAccountCrypto['nativeDigest'];
export const nativeMessageDigest: SmartAccountCrypto['nativeMessageDigest'];
export const keyHash: SmartAccountCrypto['keyHash'];
export const accountIdFromKeyHash: SmartAccountCrypto['accountIdFromKeyHash'];
export const thresholdGenesisHash: SmartAccountCrypto['thresholdGenesisHash'];
export const thresholdGenesisAccountId: SmartAccountCrypto['thresholdGenesisAccountId'];
export const proxyAddress: SmartAccountCrypto['proxyAddress'];
export const txDigest: SmartAccountCrypto['txDigest'];
export const adminDigest: SmartAccountCrypto['adminDigest'];
export const guardianDigest: SmartAccountCrypto['guardianDigest'];
export const messageDigest: SmartAccountCrypto['messageDigest'];
export const rotatePayloadHash: SmartAccountCrypto['rotatePayloadHash'];
export const normalizeThresholdMembers: SmartAccountCrypto['normalizeThresholdMembers'];
export const proposeThresholdPayloadHash: SmartAccountCrypto['proposeThresholdPayloadHash'];
export const grantSessionPayloadHash: SmartAccountCrypto['grantSessionPayloadHash'];
export const revokeSessionPayloadHash: SmartAccountCrypto['revokeSessionPayloadHash'];
export const revokeAllSessionsPayloadHash: SmartAccountCrypto['revokeAllSessionsPayloadHash'];
export const setGuardiansPayloadHash: SmartAccountCrypto['setGuardiansPayloadHash'];
export const initiateRecoveryPayloadHash: SmartAccountCrypto['initiateRecoveryPayloadHash'];
export const rotateDigest: SmartAccountCrypto['rotateDigest'];
export const proposeThresholdDigest: SmartAccountCrypto['proposeThresholdDigest'];
export const cancelThresholdDigest: SmartAccountCrypto['cancelThresholdDigest'];
export const grantSessionDigest: SmartAccountCrypto['grantSessionDigest'];
export const revokeSessionDigest: SmartAccountCrypto['revokeSessionDigest'];
export const revokeAllSessionsDigest: SmartAccountCrypto['revokeAllSessionsDigest'];
export const setGuardiansDigest: SmartAccountCrypto['setGuardiansDigest'];
export const initiateRecoveryDigest: SmartAccountCrypto['initiateRecoveryDigest'];
export const cancelRecoveryDigest: SmartAccountCrypto['cancelRecoveryDigest'];
export const buildOffchainLoginChallenge: SmartAccountCrypto['buildOffchainLoginChallenge'];
export const verifySignature: SmartAccountCrypto['verifySignature'];
export const verifyNativeOffchainMessage: SmartAccountCrypto['verifyNativeOffchainMessage'];
export const buildClearSigningPacket: SmartAccountCrypto['buildClearSigningPacket'];
export const createHardwareFrameReassembler: SmartAccountCrypto['createHardwareFrameReassembler'];
export const decodeHardwareFrames: SmartAccountCrypto['decodeHardwareFrames'];
export const verifyHardwareFirmwareManifest: SmartAccountCrypto['verifyHardwareFirmwareManifest'];

export function expectedSignatures(): {
  methods: Array<[string, string, boolean, ...string[]]>;
  events: Array<[string, ...string[]]>;
};

export type RpcTransport = (method: string, params: readonly unknown[]) => Promise<unknown>;
export interface NetworkTrust {
  networkMagic: number;
  genesisHash: string;
  activationHeight?: number;
}
export interface DiscoveryOptions {
  /** Use a single read-only invokescript per signing snapshot, opening confirmation or known-key storage quote. */
  readonly batchSigningReads?: boolean;
  readonly sha256?: (data: Bytes) => Bytes | Promise<Bytes>;
  readonly ripemd160?: (data: Bytes) => Bytes | Promise<Bytes>;
  readonly schemes?: SchemeRegistry | readonly SchemeDescriptor[];
  readonly schemeDescriptors?: Readonly<Record<number, { readonly family?: string; readonly isPostQuantum?: boolean }>>;
}
export interface SchemeInfo {
  schemeId: number;
  name: string;
  publicKeyBytes: number | null;
  signatureBytes: number | null;
  verifyCpuUnits: bigint | null;
  status: SchemeStatus;
}
export interface SessionKeyState {
  validUntilBlock: number;
  allowedContract: Bytes;
  epoch: bigint;
  rosterGen: bigint;
  scopeMode: SessionScopeMode;
  maxFeePerTx: bigint;
  sessionEpoch: bigint;
}
export interface PendingRecoveryState {
  rid: Bytes;
  targetSchemeId: number;
  targetKeyHash: Bytes;
  readyHeight: number;
  endHeight: number;
  epoch: bigint;
  guardianGen: bigint;
}
export interface RecoveryState {
  guardianThresholdM: number;
  guardianGen: bigint;
  guardians: Bytes[];
  pendingRecovery: PendingRecoveryState | null;
}
export interface ProtocolInfoSnapshot {
  readonly protocolVersion: typeof PROTOCOL_VERSION;
  readonly networkMagic: number;
  readonly genesisHash: string;
  readonly coreHash: typeof CORE_HASH;
  readonly profileDigest: typeof PROFILE_DIGEST;
  readonly activationHeight: number;
  readonly pqWitnessHeight: number | null;
  readonly schemeStatuses: Readonly<Record<number, SchemeStatus>>;
  readonly storagePrice: bigint;
  readonly baseCpuUnits: bigint;
}

export interface RegisterKeyFeeQuote {
  readonly alreadyRegistered: boolean;
  readonly keyHash: Bytes | null;
  readonly storageBytes: number;
  readonly storagePrice: bigint;
  readonly storageFeeDatoshi: bigint;
  readonly baseCpuUnits: bigint;
}

export type CandidateKeyDerivator = (
  schemeId: number,
  account: number,
  index: number,
) => { readonly publicKey?: Bytes | null; readonly keyHash?: Bytes | string | null } | null | Promise<{ readonly publicKey?: Bytes | null; readonly keyHash?: Bytes | string | null } | null>;

export interface AccountIdentity {
  readonly profile: 'neo-sa-origin/v1';
  readonly account: number;
  readonly accountId: Bytes;
  readonly receivingAddress: Bytes;
  readonly keyHash: Bytes;
  readonly taggedPublicKey: Bytes;
}
export type MlDsa65PublicKeyFromSeed = (temporarySeed: Bytes) => Bytes;
export function deriveAccountIdentity(rootSeed64: Bytes, publicKeyFromSeed: MlDsa65PublicKeyFromSeed, account?: number): AccountIdentity;
export function findAccountIdentities(chain: DiscoveredChain, rootSeed64: Bytes, publicKeyFromSeed: MlDsa65PublicKeyFromSeed,
  options?: { readonly startAccount?: number; readonly count?: number }): Promise<AccountIdentity[]>;
export interface ResolvedAccountIdentity {
  readonly accountId: Bytes;
  /** Wire-order Hash160 of the 60-byte proxy script. */
  readonly receivingAddress: Bytes;
  readonly verificationScript: Bytes;
}
type OpeningIdentity = { readonly initialPublicKey: Bytes; readonly accountId?: never };
type SavedIdentity = { readonly accountId: Bytes; readonly initialPublicKey?: never };
/** Offline only. Use the original tagged key at creation or the saved ID after rotation. */
export function resolveAccountIdentity(input: OpeningIdentity | SavedIdentity): ResolvedAccountIdentity;
export type SingleKeyTransactionInput =
  | (OpeningIdentity & { readonly script?: Bytes })
  | (SavedIdentity & { readonly script: Bytes });
export interface SingleKeyTransactionPlan extends ResolvedAccountIdentity {
  /** Ledger index observed while preparing this transaction. */
  readonly height: number;
  readonly schemeId: number;
  readonly taggedPublicKey: Bytes;
  readonly script: Bytes;
  signingDigest(rawTxHash: Bytes): Bytes;
  /** Fresh zero-signature invocation for calculatenetworkfee only. Never broadcast it. */
  buildNetworkFeeInvocation(): Bytes;
  buildInvocation(rawTxHash: Bytes, signature: Bytes, adapters?: Parameters<SmartAccountCrypto['verifySignature']>[4]): Bytes;
}
export function prepareSingleKeyTransaction(chain: DiscoveredChain, input: SingleKeyTransactionInput): Promise<SingleKeyTransactionPlan>;

type GasTransfer = { readonly recipient: Bytes; readonly amount: bigint; readonly script?: never };
export type SingleKeyGasPaymentInput = (OpeningIdentity | SavedIdentity) & GasTransfer & { readonly openIfMissing?: never };

/** Explicit permission for a locally new account with no unresolved earlier opening. */
export type SingleKeyGasPaymentRequest = SingleKeyGasPaymentInput | (GasTransfer & {
  readonly accountId: Bytes; readonly openIfMissing: Bytes; readonly initialPublicKey?: never;
});

export interface SingleKeyGasPaymentPlan extends SingleKeyTransactionPlan {
  readonly opensAccount: boolean;
  /** Fresh copy of the resolved intent for confirmGasPayment after inclusion. */
  getPaymentIntent(): SingleKeyGasPaymentInput;
  /** All amounts are bigint datoshi. The proxy pays both fees. */
  checkBudget(input: { balance: bigint; systemFee: bigint; networkFee: bigint; maxFee: bigint }):
    Readonly<{ totalFee: bigint; totalDebit: bigint; remaining: bigint }>;
}
export function prepareSingleKeyGasPayment(chain: DiscoveredChain, input: SingleKeyGasPaymentRequest): Promise<SingleKeyGasPaymentPlan>;
export type SingleKeyOpeningReceipt = Readonly<{
  accountId: Bytes; receivingAddress: Bytes; schemeId: number; keyHash: Bytes; epoch: 1n; rosterGen: 0n;
}>;

export interface IdentityActivation extends ResolvedAccountIdentity {
  readonly rotationDigest: Bytes;
  buildScript(newSignature: Bytes, adapters?: Parameters<SmartAccountCrypto['verifySignature']>[4]): Bytes;
}
export function prepareIdentityActivation(chain: DiscoveredChain, origin: Bytes, daily: Bytes, expiryBlock: number): Promise<IdentityActivation>;

export interface SpareDeviceRebindingInput {
  readonly accountId?: Bytes | string | null;
  readonly receivingAddress?: Bytes | string | null;
  readonly candidateSchemeId?: number | null;
  readonly candidatePublicKey?: Bytes | null;
  readonly taggedPublicKey?: Bytes | null;
  readonly candidateKeyHash?: Bytes | string | null;
  readonly expectedReceivingAddress?: Bytes | string | null;
  readonly deriveCandidate?: CandidateKeyDerivator;
  readonly schemesToScan?: readonly number[];
  readonly maxAccount?: number;
  readonly maxIndex?: number;
}

export interface SpareDeviceRebindingResult {
  readonly bound: true;
  readonly role: 'single-custody' | 'threshold-member';
  readonly accountId: Bytes;
  readonly receivingAddress: Bytes;
  readonly candidateSchemeId: number;
  readonly candidateKeyHash: Bytes;
  readonly matchedDerivation: {
    readonly layer: WalletDerivationLayer;
    readonly schemeId: number;
    readonly account: number;
    readonly index: number;
  } | null;
  readonly mode: number;
  readonly epoch: bigint;
  readonly rosterGen: bigint;
  readonly pqStatus: PqQuorumStatus;
}

export interface OffchainLoginVerificationInput {
  readonly accountId: Bytes | string;
  readonly appDomain: string | Bytes;
  readonly payloadHash: Bytes;
  readonly proof: Bytes;
  readonly expectedEpoch?: bigint | number;
  readonly expectedRosterGen?: bigint | number;
  readonly expectedNetworkMagic?: number;
  readonly allowUnpinnedAuthority?: boolean;
}

export interface OffchainLoginVerificationResult {
  readonly verified: boolean;
  readonly epoch: bigint;
  readonly rosterGen: bigint;
  readonly reason: string;
}

export interface DiscoveredChain extends Readonly<NetworkTrust> {
  readonly protocolVersion: typeof PROTOCOL_VERSION;
  readonly abiVersion: typeof ABI_VERSION;
  readonly coreHash: typeof CORE_HASH;
  readonly profileDigest: typeof PROFILE_DIGEST;
  readonly height: number;
  readonly activationHeight: number;
  readonly pqWitnessHeight: number | null;
  readonly schemeStatuses: Readonly<Record<number, SchemeStatus>>;
  readonly storagePrice: bigint;
  readonly baseCpuUnits: bigint;
  schemes(): SchemeRegistry;
  getHeight(): Promise<number>;
  /** Present only with batchSigningReads. No key for an absent or threshold account. */
  getSigningSnapshot?(accountId: Bytes): Promise<{
    height: number;
    info: ProtocolInfoSnapshot;
    address: Bytes;
    state: Awaited<ReturnType<DiscoveredChain['getAccount']>>;
    key: Awaited<ReturnType<DiscoveredChain['getKey']>>;
  }>;
  getProtocolInfo(): Promise<ProtocolInfoSnapshot>;
  discoverScheme(schemeId: number): Promise<SchemeRegistry>;
  hydrateActiveSchemes(infoSnapshot?: ProtocolInfoSnapshot): Promise<SchemeRegistry>;
  /** Supply the raw public key to price reuse. Omit it to estimate a new row. Excludes other fees. */
  quoteRegisterKeyFee(schemeId: number, publicKey?: Bytes | null): Promise<RegisterKeyFeeQuote>;
  getAccount(accountId: Bytes): Promise<AccountState & { pendingChange: PendingThresholdState | null; sessionEpoch: bigint }>;
  getAccountAddress(accountId: Bytes): Promise<Bytes>;
  /** Confirm a default opening against the application log and current Mode 0 state. */
  confirmSingleKeyOpening(rawTxHash: Bytes, initialPublicKey: Bytes): Promise<SingleKeyOpeningReceipt>;
  /** Confirm one outgoing GAS payment and, for initialPublicKey, the opening in the same log. */
  confirmGasPayment(rawTxHash: Bytes, input: SingleKeyGasPaymentInput): Promise<Readonly<{
    sender: Bytes; recipient: Bytes; amount: bigint; opening: SingleKeyOpeningReceipt | null;
  }>>;
  resolveAccountIdFromReceivingAddress(receivingAddress: Bytes | string): Promise<Bytes | null>;
  getKey(keyHash: Bytes): Promise<{ schemeId: number; publicKey: Bytes; keyHash: Bytes } | null>;
  getSchemeInfo(schemeId: number): Promise<SchemeInfo | null>;
  getSessionKey(accountId: Bytes, sessionKeyHash: Bytes): Promise<SessionKeyState | null>;
  getTxSessionKey(accountId: Bytes): Promise<Bytes | null>;
  getRecovery(accountId: Bytes): Promise<RecoveryState | null>;
  verifyMessage(accountId: Bytes, appDomain: string | Bytes, payloadHash: Bytes, proof: Bytes): Promise<boolean>;
  verifyByKeyHash(messageHash: Bytes, keyHash: Bytes, signature: Bytes): Promise<boolean>;
  getAccountWithPqStatus(accountId: Bytes): Promise<{
    account: AccountState & { pendingChange: PendingThresholdState | null; sessionEpoch: bigint };
    recovery: RecoveryState | null;
    pqStatus: PqQuorumStatus;
    keySchemeMap: Map<string, number>;
  }>;
}

export function assertManifest(manifest: unknown): void;
export function discoverAccount(rpc: RpcTransport, trust: NetworkTrust, options?: DiscoveryOptions): Promise<DiscoveredChain>;
export function resolveAccountIdFromReceivingAddress(
  chainOrRpc: DiscoveredChain | RpcTransport,
  receivingAddress: Bytes | string,
  options?: Pick<DiscoveryOptions, 'sha256'>,
): Promise<Bytes | null>;
export function verifySpareDeviceRebinding(
  chain: DiscoveredChain,
  input: SpareDeviceRebindingInput,
  options?: Pick<DiscoveryOptions, 'sha256'>,
): Promise<SpareDeviceRebindingResult>;
export function verifyOffchainLogin(
  chain: DiscoveredChain,
  input: OffchainLoginVerificationInput,
): Promise<OffchainLoginVerificationResult>;

export interface Argon2idParams {
  readonly m: number;
  readonly t: number;
  readonly p: number;
}
export type PqKeystoreMode = 'seed' | 'sk' | 'ref';
export interface PqKeystoreMeta {
  readonly publicKey?: string;
  readonly keyHash?: string;
  readonly accountId?: string;
  readonly label?: string;
  readonly [key: string]: unknown;
}
export interface PqKeystoreRecord {
  readonly magic: 'neo-pq-keystore';
  readonly version: 1;
  readonly schemeId: number;
  readonly kdf: { readonly alg: 'argon2id'; readonly params: Argon2idParams; readonly salt: string } | null;
  readonly cipher: { readonly alg: 'AES-256-GCM'; readonly nonce: string } | null;
  readonly payload:
    | { readonly mode: 'seed' | 'sk'; readonly data: string }
    | { readonly mode: 'ref'; readonly uri: string; readonly sha256: string }
    | null;
  readonly addressHint: string;
  readonly meta: PqKeystoreMeta;
}

export const PQ_KEYSTORE_MAGIC: 'neo-pq-keystore';
export const PQ_KEYSTORE_VERSION: 1;
export const NEO_PQ_SEED_LABEL: 'neo-pq-seed/v1';
export const NEO_PQ_SLH128S_LABEL: 'neo-pq-slh128s/v1';
export const NEO_ADDRESS_VERSION: 0x35;
export const ARGON2ID_PROFILES: Readonly<{
  desktop: Argon2idParams;
  mobile: Argon2idParams;
  minimum: Argon2idParams;
}>;
export const EXPANDED_SECRET_KEY_BYTES: Readonly<Record<1 | 2 | 3 | 4 | 6 | 7, number>>;

export interface MnemonicEntropyAssessment {
  readonly wordCount: number;
  readonly entropyBits: number;
  readonly targetSchemeId: number;
  readonly meetsCategoryFloor: boolean;
  readonly recommended24Words: boolean;
  readonly warning: string | null;
}
export function assessMnemonicEntropy(mnemonic: string, targetSchemeId?: number, options?: SchemeLookupOptions): MnemonicEntropyAssessment;
export function canonicalizeJcs(value: unknown): string;
export function base64UrlEncode(data: Bytes): string;
export function base64UrlDecode(text: string, label?: string, maxEncodedChars?: number): Bytes;
export function assertNoCompressionMarkers(rawInput: unknown): void;
export function assertNotNep2ForPq(candidate: unknown, schemeId?: number, options?: SchemeLookupOptions): void;
export function validateArgon2idParams(params: Argon2idParams): Argon2idParams;
export function buildKeystoreAad(input: { version?: number; schemeId: number; params: Argon2idParams; addressHint: string }): Bytes;
export type KeystoreHeaderValidationResult =
  | {
      readonly schemeId: number;
      readonly isWatchOnly: true;
    }
  | {
      readonly schemeId: number;
      readonly isWatchOnly: false;
      readonly params: Argon2idParams;
      readonly salt: Bytes;
      readonly nonce: Bytes;
      readonly mode: PqKeystoreMode;
    };

export function validateKeystoreHeader(record: unknown, options?: SchemeLookupOptions): KeystoreHeaderValidationResult;
export function validateNep6PqAccountEntry(entry: unknown, options?: SchemeLookupOptions): true;
export function toNeoAddress(wire20: Bytes): string;
export function fromNeoAddress(address: string): Bytes;
export function entropyToMnemonic(entropyBytes?: Bytes): string;
export function mnemonicToRootSeed(mnemonic: string, passphrase?: string): Bytes;
export function derivePqSeedXi(rootSeed64: Bytes, schemeId: SchemeId, account?: number, index?: number, options?: SchemeLookupOptions): Bytes;
export function expandSlhDsa128sSeed(xi32: Bytes): Bytes;
export function verifyKeystoreAddressBinding(record: PqKeystoreRecord, options?: SchemeLookupOptions): true;
export function encryptPqKeystore(input: {
  schemeId: number;
  mode: 'seed' | 'sk';
  secretBytes: Bytes;
  password: string;
  salt16?: Bytes;
  nonce12?: Bytes;
  params?: Argon2idParams;
  addressHint?: string;
  meta?: PqKeystoreMeta;
  schemes?: SchemeRegistry;
}): Promise<PqKeystoreRecord>;
export function createRefPqKeystore(input: {
  innerSkRecord: PqKeystoreRecord;
  uri: string;
  meta?: PqKeystoreMeta;
  schemes?: SchemeRegistry;
}): PqKeystoreRecord;
export function createWatchOnlyPqKeystore(input: {
  schemeId: number;
  addressHint: string;
  meta: PqKeystoreMeta;
  schemes?: SchemeRegistry;
}): PqKeystoreRecord;
export type DecryptedPqKeystoreResult =
  | {
      readonly schemeId: number;
      readonly mode: 'watch-only';
      readonly secretBytes: null;
      readonly addressHint: string;
      readonly meta: PqKeystoreMeta;
    }
  | {
      readonly schemeId: number;
      readonly mode: PqKeystoreMode;
      readonly secretBytes: Bytes;
      readonly addressHint: string;
      readonly meta: PqKeystoreMeta;
    };

export function decryptPqKeystore(
  recordOrJson: PqKeystoreRecord | string | Bytes,
  password?: string,
  options?: {
    referencedRecord?: PqKeystoreRecord | string | Bytes;
    resolveRef?: (uri: string) => Promise<PqKeystoreRecord | string | Bytes>;
    schemes?: SchemeRegistry;
  },
): Promise<DecryptedPqKeystoreResult>;
export function toDisplayAccountId(wire20: Bytes): string;

export interface PqKeystoreCryptoAdapters {
  readonly sha256: (data: Bytes) => Bytes;
  readonly ripemd160: (data: Bytes) => Bytes;
  readonly shake256: (data: Bytes, dkLen: number) => Bytes;
  readonly pbkdf2Sha512?: (password: Bytes, salt: Bytes, iterations: number, dkLen: number) => Bytes;
  readonly argon2id?: (password: Bytes, salt: Bytes, params: Argon2idParams) => Bytes;
  readonly aesGcmEncrypt?: (key32: Bytes, nonce12: Bytes, plaintext: Bytes, aad: Bytes) => Promise<Bytes>;
  readonly aesGcmDecrypt?: (key32: Bytes, nonce12: Bytes, ciphertextAndTag: Bytes, aad: Bytes) => Promise<Bytes>;
  readonly schemes?: SchemeRegistry | readonly SchemeDescriptor[];
}

export interface PqKeystoreCrypto {
  readonly toNeoAddress: typeof toNeoAddress;
  readonly fromNeoAddress: typeof fromNeoAddress;
  readonly entropyToMnemonic: typeof entropyToMnemonic;
  readonly mnemonicToRootSeed: typeof mnemonicToRootSeed;
  readonly derivePqSeedXi: typeof derivePqSeedXi;
  readonly deriveAccountIdentity: typeof deriveAccountIdentity;
  readonly findAccountIdentities: typeof findAccountIdentities;
  readonly expandSlhDsa128sSeed: typeof expandSlhDsa128sSeed;
  readonly verifyKeystoreAddressBinding: typeof verifyKeystoreAddressBinding;
  readonly validateNep6PqAccountEntry: typeof validateNep6PqAccountEntry;
  readonly encryptPqKeystore: typeof encryptPqKeystore;
  readonly createRefPqKeystore: typeof createRefPqKeystore;
  readonly createWatchOnlyPqKeystore: typeof createWatchOnlyPqKeystore;
  readonly decryptPqKeystore: typeof decryptPqKeystore;
  readonly toDisplayAccountId: typeof toDisplayAccountId;
}

export function createPqKeystoreCrypto(adapters: PqKeystoreCryptoAdapters): PqKeystoreCrypto;

declare const smartAccount: Readonly<Omit<typeof import('./smartAccount.js'), 'default'>>;
export default smartAccount;
