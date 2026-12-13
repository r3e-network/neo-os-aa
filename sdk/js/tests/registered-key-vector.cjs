// Deterministic public interoperability vector. Never use the test seed for funds.
const { writeFile } = require('node:fs/promises');
const { join } = require('node:path');
const { tx, sc, CONST } = require('@cityofzion/neon-js');
const { ml_dsa65 } = require('@noble/post-quantum/ml-dsa.js');
const sdk = require('../src');

const { p256 } = require('@noble/curves/nist.js');
const testP256Secret = () => new Uint8Array(32).fill(0x72);

async function buildVector() {
  const newSecret = testP256Secret();
  const networkMagic = 860833102;
  const pair = ml_dsa65.keygen(new Uint8Array(32).fill(0x71));
  try {
    const schemeId = 4;
    const { publicKey, secretKey } = pair;
    const initialPublicKey = sdk.encodeTaggedPublicKey(schemeId, publicKey);
    const keyHash = sdk.keyHash(schemeId, publicKey);
    const accountId = sdk.accountIdFromKeyHash(keyHash);
    const receivingAddress = sdk.proxyAddress(accountId);
    const info = { networkMagic, genesisHash: '0x' + 'aa'.repeat(32), activationHeight: 0, schemeStatuses: { 1: 1, 4: 1 } };
    const chain = {
      ...info, schemes: () => sdk.SCHEMES, getProtocolInfo: async () => info,
      getHeight: async () => 0, getAccountAddress: async (id) => sdk.proxyAddress(id),
      getAccount: async () => ({ exists: false }),
    };
    const scriptHex = new sc.ScriptBuilder()
      .emitPush(sc.ContractParam.hash160(sdk.toDisplayHash160(receivingAddress)))
      .emitSysCall(sc.InteropServiceCode.SYSTEM_RUNTIME_CHECKWITNESS)
      .emit(sc.OpCode.ASSERT).build();
    const script = Uint8Array.from(Buffer.from(scriptHex, 'hex'));
    const opening = await sdk.prepareSingleKeyTransaction(chain, { initialPublicKey, script });
    function registered(pk, sid, epoch, height) {
      const custodyKeyHash = sdk.keyHash(sid, pk);
      return {
        ...chain, getHeight: async () => height,
        getAccount: async () => ({ exists: true, mode: 0, custodyKeyHash, custodySchemeId: sid, epoch, rosterGen: 0n }),
        getKey: async () => ({ schemeId: sid, keyHash: custodyKeyHash, publicKey: pk }),
      };
    }
    const recipient = sdk.proxyAddress(sdk.accountIdFromKeyHash(sdk.keyHash(1, p256.getPublicKey(newSecret, true))));
    const transferHex = new sc.ScriptBuilder()
      .emitAppCall(CONST.NATIVE_CONTRACT_HASH.GasToken, 'transfer', [
        sc.ContractParam.hash160(sdk.toDisplayHash160(receivingAddress)),
        sc.ContractParam.hash160(sdk.toDisplayHash160(recipient)),
        sc.ContractParam.integer(100_000_000),
        sc.ContractParam.any(null),
      ])
      .emit(sc.OpCode.ASSERT).build();
    const transfer = Uint8Array.from(Buffer.from(transferHex, 'hex'));
    const payment = await sdk.prepareSingleKeyTransaction(registered(publicKey, 4, 1n, 1), { accountId, script: transfer });
    const newPublicKey = p256.getPublicKey(newSecret);
    const newKeyHash = sdk.keyHash(1, newPublicKey);
    const expiry = 12;
    const accept = sdk.rotateDigest(networkMagic, accountId, 1n, 0n, 1, newKeyHash, expiry);
    const newSignature = p256.sign(accept, newSecret, { prehash: false, lowS: true });
    // The account's current witness authorizes the entry call. The incoming
    // key signs the separate administration digest. Drop registerKey's result.
    const rotate = sdk.rotateCustodyScript(accountId, 1, newKeyHash, expiry, new Uint8Array(), newSignature);
    const rotation = await sdk.prepareSingleKeyTransaction(registered(publicKey, 4, 1n, 2), {
      accountId, script: sdk.registerKeyScript(1, newPublicKey, Uint8Array.of(sc.OpCode.DROP, ...rotate)),
    });
    const rotatedPayment = await sdk.prepareSingleKeyTransaction(registered(newPublicKey, 1, 2n, 3), { accountId, script: transfer });
    const vector = { networkMagic, accountId: sdk.toHex(accountId), receivingAddress: sdk.toHex(receivingAddress),
      keyHash: sdk.toHex(keyHash), publicKey: sdk.toHex(publicKey),
      recipient: sdk.toHex(recipient), newKeyHash: sdk.toHex(newKeyHash), newPublicKey: sdk.toHex(newPublicKey) };
    for (const [name, plan, nonce] of [
      ['opening', opening, 1], ['payment', payment, 2], ['rotation', rotation, 3], ['rotatedPayment', rotatedPayment, 4],
    ]) {
      const transaction = new tx.Transaction({
        version: 0, nonce, networkFee: '60000000', systemFee: '1000000000', validUntilBlock: 12,
        signers: [{ account: sdk.toDisplayHash160(plan.receivingAddress).slice(2), scopes: tx.WitnessScope.CalledByEntry }],
        script: sdk.toHex(plan.script),
      });
      const hash = sdk.fromDisplayHash256('0x' + transaction.hash());
      const digest = plan.signingDigest(hash);
      const signature = plan.schemeId === 4
        ? ml_dsa65.sign(digest, secretKey, { extraEntropy: false })
        : p256.sign(digest, newSecret, { prehash: false, lowS: true });
      const invocation = plan.buildInvocation(hash, signature, {
        verifyMlDsa65: (sig, digest, pk) => ml_dsa65.verify(sig, digest, pk),
      });
      transaction.addWitness({ invocationScript: sdk.toHex(invocation), verificationScript: sdk.toHex(plan.verificationScript) });
      vector[name + 'Hash'] = sdk.toHex(hash);
      vector[name] = transaction.serialize(true);
    }
    return vector;
  } finally {
    pair.secretKey.fill(0);
    newSecret.fill(0);
  }
}

module.exports = { buildVector, testP256Secret };
if (require.main === module) {
  buildVector().then(vector => writeFile(join(__dirname, '../../../tests/fixtures/sa-registered-key.json'),
    JSON.stringify(vector, null, 2) + '\n'));
}
