// Closed SmartAccount ABI, matching protocol/smartaccount-native.abi.json.

export const ABI_VERSION = 1;

export const METHODS = [
  ['applyThreshold', 'Void', false, 'accountId:Hash160'],
  ['bootstrapAccount', 'Void', false, 'accountId:Hash160'],
  ['cancelRecovery', 'Void', false, 'accountId:Hash160', 'rid:ByteArray', 'authProof:ByteArray'],
  ['cancelThreshold', 'Void', false, 'accountId:Hash160', 'rid:ByteArray', 'authProof:ByteArray'],
  ['finalizeRecovery', 'Void', false, 'accountId:Hash160'],
  ['getAccount', 'Array', true, 'accountId:Hash160'],
  ['getAccountAddress', 'Hash160', true, 'accountId:Hash160'],
  ['getFeePlan', 'Array', true, 'sponsorId:Hash160'],
  ['getKey', 'Array', true, 'keyHash:ByteArray'],
  ['getProtocolInfo', 'Array', true],
  ['getRecovery', 'Array', true, 'accountId:Hash160'],
  ['getSchemeInfo', 'Array', true, 'schemeId:Integer'],
  ['getSessionKey', 'Array', true, 'accountId:Hash160', 'sessionKeyHash:ByteArray'],
  ['getTxSessionKey', 'ByteArray', true, 'accountId:Hash160'],
  ['grantSessionKey', 'Void', false, 'accountId:Hash160', 'sessionKeyHash:ByteArray', 'scopeMode:Integer', 'allowedContract:Hash160', 'validUntilBlock:Integer', 'maxFeePerTx:Integer', 'callConstraint:ByteArray', 'expiryBlock:Integer', 'authProof:ByteArray'],
  ['hasUsedFeePlan', 'Boolean', true, 'sponsorId:Hash160', 'planId:ByteArray', 'accountId:Hash160'],
  ['initiateRecovery', 'ByteArray', false, 'accountId:Hash160', 'newSchemeId:Integer', 'newKeyHash:ByteArray', 'expiryBlock:Integer', 'guardianProof:ByteArray'],
  ['proposeThreshold', 'ByteArray', false, 'accountId:Hash160', 'expiryBlock:Integer', 'thresholdM:Integer', 'members:Array', 'authProof:ByteArray'],
  ['registerKey', 'ByteArray', false, 'schemeId:Integer', 'publicKey:ByteArray'],
  ['revokeAllSessions', 'Void', false, 'accountId:Hash160', 'expiryBlock:Integer', 'authProof:ByteArray'],
  ['revokeFeePlan', 'Void', false, 'sponsorId:Hash160', 'expectedId:ByteArray'],
  ['revokeSessionKey', 'Void', false, 'accountId:Hash160', 'sessionKeyHash:ByteArray', 'expiryBlock:Integer', 'authProof:ByteArray'],
  ['rotateCustody', 'Void', false, 'accountId:Hash160', 'newSchemeId:Integer', 'newKeyHash:ByteArray', 'expiryBlock:Integer', 'oldAuth:ByteArray', 'newSig:ByteArray'],
  ['setFeePlan', 'ByteArray', false, 'sponsorId:Hash160', 'expectedId:ByteArray', 'terms:ByteArray'],
  ['setGuardians', 'Void', false, 'accountId:Hash160', 'expiryBlock:Integer', 'thresholdM:Integer', 'guardians:Array', 'authProof:ByteArray'],
  ['verify', 'Boolean', true, 'accountId:Hash160', 'proof:ByteArray'],
  ['verifyMessage', 'Boolean', true, 'accountId:Hash160', 'appDomain:ByteArray', 'payloadHash:ByteArray', 'proof:ByteArray'],
];

export const EVENTS = [
  ['KeyRegistered', 'keyHash:ByteArray', 'schemeId:Integer'],
  ['AccountCreated', 'accountId:Hash160', 'receivingAddress:Hash160', 'schemeId:Integer', 'keyHash:ByteArray'],
  ['CustodyRotated', 'accountId:Hash160', 'newSchemeId:Integer', 'newKeyHash:ByteArray', 'epoch:Integer'],
  ['ThresholdProposed', 'accountId:Hash160', 'rid:ByteArray', 'readyHeight:Integer', 'endHeight:Integer'],
  ['ThresholdApplied', 'accountId:Hash160', 'rid:ByteArray', 'epoch:Integer', 'rosterGen:Integer', 'thresholdM:Integer'],
  ['ThresholdCancelled', 'accountId:Hash160', 'rid:ByteArray'],
  ['SessionKeyGranted', 'accountId:Hash160', 'sessionKeyHash:ByteArray', 'scopeMode:Integer', 'allowedContract:Hash160', 'validUntilBlock:Integer', 'maxFeePerTx:Integer'],
  ['SessionKeyRevoked', 'accountId:Hash160', 'sessionKeyHash:ByteArray'],
  ['AllSessionsRevoked', 'accountId:Hash160', 'sessionEpoch:Integer'],
  ['GuardiansUpdated', 'accountId:Hash160', 'guardianThresholdM:Integer', 'guardianGen:Integer', 'guardianCount:Integer'],
  ['RecoveryInitiated', 'accountId:Hash160', 'rid:ByteArray', 'targetSchemeId:Integer', 'targetKeyHash:ByteArray', 'readyHeight:Integer', 'endHeight:Integer'],
  ['RecoveryFinalized', 'accountId:Hash160', 'rid:ByteArray', 'newSchemeId:Integer', 'newKeyHash:ByteArray', 'epoch:Integer'],
  ['RecoveryCancelled', 'accountId:Hash160', 'rid:ByteArray'],
];

export const expectedSignatures = () => ({
  methods: METHODS.map((entry) => entry.slice()),
  events: EVENTS.map((entry) => entry.slice()),
});
