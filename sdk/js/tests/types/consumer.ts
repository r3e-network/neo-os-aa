import sdk, {
  CORE_HASH,
  PROFILE_DIGEST,
  discoverAccount,
  fromDisplayHash160,
  toDisplayHash160,
  proxyScript,
  proxyAddress,
  thresholdGenesisHash,
  thresholdGenesisAccountId,
  nativeUnifiedScript,
  nativeUnifiedAddress,
  nativeDigest,
  txDigest,
  rotateDigest,
  proposeThresholdDigest,
  cancelThresholdDigest,
  buildSingleProof,
  buildBootstrapProof,
  buildThresholdProof,
  buildThresholdBootstrapProof,
  parseThresholdBootstrapProof,
  estimateTimelockWindow,
  buildLegacyAccountMigrationScript,
  smartAccountInvocation,
  checkPqQuorumCompleteness,
  createPostRotationBackupRecord,
  type RpcTransport,
  type DiscoveredChain,
  type AccountState,
  type PqQuorumStatus,
  type SchemeId,
} from '@r3e-network/neo-smart-account';
import * as named from '@r3e-network/neo-smart-account';
import * as scoped from '@r3e-network/neo-smart-account/native';

type Equal<T, U> = (<X>() => X extends T ? 1 : 2) extends (<X>() => X extends U ? 1 : 2) ? true : false;
type Check<T extends true> = T;
type RootSurfaceMatchesNative = Check<Equal<typeof named, typeof scoped>>;

async function inspectAndSign(rpc: RpcTransport, accountId: Uint8Array, custodyPk: Uint8Array, custodySig: Uint8Array): Promise<{
  chain: DiscoveredChain;
  pqStatus: PqQuorumStatus;
  invocation: Uint8Array;
  backup: ReturnType<typeof createPostRotationBackupRecord>;
}> {
  const chain = await discoverAccount(rpc, {
    networkMagic: 860833102,
    genesisHash: '0x' + '11'.repeat(32),
  });
  const account: AccountState = await chain.getAccount(accountId);
  const { pqStatus } = await chain.getAccountWithPqStatus(accountId);
  const keyHash = sdk.keyHash(4, custodyPk);
  const addr = proxyAddress(accountId);
  const digest = txDigest(chain.networkMagic, accountId, account.epoch, account.rosterGen, new Uint8Array(32));
  const proof = buildSingleProof(custodySig, 4);
  const invocation = smartAccountInvocation(proof);
  const backup = createPostRotationBackupRecord({
    accountId,
    receivingAddress: toDisplayHash160(addr),
    schemeId: 4,
    keyHash,
    networkMagic: chain.networkMagic,
    epoch: account.epoch,
  });
  return { chain, pqStatus, invocation, backup };
}

const mlDsa: SchemeId = 4;
const slhDsa: SchemeId = 7;
const futureScheme: SchemeId = 18;
const commitment = new Uint8Array(32).fill(0x11);
const nativeScript = nativeUnifiedScript(commitment);
const nativeAddr = nativeUnifiedAddress(commitment, true);
const nativeDig = nativeDigest(860833102, new Uint8Array(32), mlDsa);

// @ts-expect-error Scheme 'bad' is invalid.
const invalidSchemeType: SchemeId = 'bad';
// @ts-expect-error Legacy operation builder must not exist on root.
void sdk.encodeOperation;
// @ts-expect-error Legacy operation digest helper must not exist on root.
void named.operationDigest;
// @ts-expect-error Legacy client must not exist on root.
void sdk.NativeSmartAccountClient;

void CORE_HASH;
void futureScheme;
void invalidSchemeType;
void PROFILE_DIGEST;
void fromDisplayHash160;
void proxyScript;
void rotateDigest;
void proposeThresholdDigest;
void cancelThresholdDigest;
void buildBootstrapProof;
void buildThresholdProof;
void checkPqQuorumCompleteness;
void slhDsa;
void nativeScript;
void nativeAddr;
void nativeDig;
void thresholdGenesisHash;
void thresholdGenesisAccountId;
void buildThresholdBootstrapProof;
void parseThresholdBootstrapProof;
void estimateTimelockWindow;
void buildLegacyAccountMigrationScript;
void inspectAndSign;
