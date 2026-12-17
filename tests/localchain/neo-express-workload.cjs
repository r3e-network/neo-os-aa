const assert = require('node:assert/strict');
const { createRequire } = require('node:module');
const sdk = require('../../sdk/js/src');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { tx, sc, CONST } = sdkRequire('@cityofzion/neon-js');
const { p256 } = sdkRequire('@noble/curves/nist.js');
const { ml_dsa65 } = sdkRequire('@noble/post-quantum/ml-dsa.js');

const gas = '0x' + CONST.NATIVE_CONTRACT_HASH.GasToken;
const unit = 100_000_000n;
const bytes = hex => Uint8Array.from(Buffer.from(hex, 'hex'));
const only = (events, contract, name) => events.filter(n => n.contract === contract && n.eventname === name);
const eventBytes = item => Uint8Array.from(Buffer.from(item.value, 'base64'));

async function balance(rpc, wire) {
  const result = await rpc('invokefunction', [gas, 'balanceOf', [{ type: 'Hash160', value: sdk.toDisplayHash160(wire) }]]);
  assert.equal(result.state, 'HALT');
  assert.equal(result.stack[0].type, 'Integer');
  return BigInt(result.stack[0].value);
}

async function submitMlDsa(host, chain, owner, script, budget, nonce) {
  const { rpc } = host;
  const accountId = sdk.accountIdFromKeyHash(sdk.keyHash(4, owner.publicKey));
  const proxy = sdk.proxyAddress(accountId);
  const intent = script ? { accountId, script } : { initialPublicKey: sdk.encodeTaggedPublicKey(4, owner.publicKey) };
  const plan = await sdk.prepareSingleKeyTransaction(chain, intent);
  const make = networkFee => new tx.Transaction({
    version: 0, nonce, validUntilBlock: plan.height + 100,
    systemFee: String(budget), networkFee: String(networkFee), script: sdk.toHex(plan.script),
    signers: [{ account: sdk.toDisplayHash160(proxy).slice(2), scopes: tx.WitnessScope.CalledByEntry }],
  });
  const encode = (transaction, invocation) => {
    transaction.addWitness({ verificationScript: sdk.toHex(plan.verificationScript), invocationScript: sdk.toHex(invocation) });
    return Buffer.from(transaction.serialize(true), 'hex').toString('base64');
  };
  const quote = async wire => BigInt((await rpc('calculatenetworkfee', [wire])).networkfee);
  const networkFee = await quote(encode(make(0n), plan.buildNetworkFeeInvocation()));
  const transaction = make(networkFee);
  const txid = '0x' + transaction.hash();
  const hash = sdk.fromDisplayHash256(txid);
  const signature = ml_dsa65.sign(plan.signingDigest(hash), owner.secretKey);
  const wire = encode(transaction, plan.buildInvocation(hash, signature,
    { verifyMlDsa65: (sig, msg, pk) => ml_dsa65.verify(sig, msg, pk) }));
  assert.equal(await quote(wire), networkFee);
  assert.equal((await rpc('sendrawtransaction', [wire])).hash, txid);
  const { block, execution } = await host.inclusion(txid);
  const entry = block.tx.find(t => t.hash === txid);
  assert.equal(BigInt(entry.netfee), networkFee);
  assert.equal(BigInt(entry.sysfee), budget);
  assert.equal(await rpc('getrawtransaction', [txid, false]), wire);
  return { txid, wire, plan, block, execution, networkFee };
}

async function exercise(host, ml, replacement, { budgets, combine = false, observe, payee }) {
  const { schemeId: newScheme, publicKey: newKey, sign: signWithNewKey } = replacement;
  const { rpc, networkMagic, genesisHash } = host;
  const trust = { networkMagic, genesisHash, activationHeight: 0 };
  const calls = [];
  const observed = (method, params) => { calls.push(method); return rpc(method, params); };
  const classic = await sdk.discoverAccount(observed, trust);
  const chain = await sdk.discoverAccount(observed, trust, { batchSigningReads: true });
  const signingReads = [];
  const registrationReads = [];
  assert.equal(chain.profileDigest, sdk.PROFILE_DIGEST);
  assert.equal(chain.schemeStatuses[1], 1);
  assert.equal(chain.schemeStatuses[4], 1);
  const initialPublicKey = sdk.encodeTaggedPublicKey(4, ml.publicKey);
  const initialHash = sdk.keyHash(4, ml.publicKey);
  const accountId = sdk.accountIdFromKeyHash(initialHash);
  const proxy = sdk.proxyAddress(accountId);
  const verificationScript = sdk.proxyScript(accountId);
  assert.equal(verificationScript.length, 60);
  const recipient = payee?.receivingAddress ?? sdk.proxyAddress(sdk.accountIdFromKeyHash(sdk.keyHash(4, ml_dsa65.keygen().publicKey)));
  const newHash = sdk.keyHash(newScheme, newKey);
  assert.notDeepEqual(initialHash, newHash);
  if (payee) {
    assert.deepEqual(await chain.getAccountAddress(payee.accountId), recipient);
    assert.equal((await chain.getAccount(payee.accountId)).exists, false);
  }
  assert.deepEqual(await Promise.all([chain.getKey(initialHash), chain.getKey(newHash)]), [null, null]);
  async function checkOpeningQuote(registered) {
    calls.length = 0;
    const reference = await classic.quoteRegisterKeyFee(4, ml.publicKey);
    assert.deepEqual(calls, ['invokefunction', 'invokefunction']);
    const separate = calls.length;
    calls.length = 0;
    const quote = await chain.quoteRegisterKeyFee(4, ml.publicKey);
    assert.deepEqual(calls, ['invokescript']);
    assert.deepEqual(quote, reference);
    assert.equal(quote.alreadyRegistered, registered);
    assert.equal(quote.storageFeeDatoshi, registered ? 0n : 1990n * quote.storagePrice);
    registrationReads.push({ registered, separate, batched: calls.length, storagePrice: String(quote.storagePrice),
      storageBytes: quote.storageBytes, storageFeeDatoshi: String(quote.storageFeeDatoshi) });
  }
  await checkOpeningQuote(false);
  assert.notDeepEqual(proxy, recipient);
  const funding = await host.fund(sdk.toNeoAddress(proxy), 60);
  let expectedBalance = 60n * unit;
  let paid = 0n;
  const balances = () => Promise.all([balance(rpc, proxy), balance(rpc, recipient)]);
  assert.deepEqual(await balances(), [expectedBalance, paid]);
  const transfer = bytes(new sc.ScriptBuilder().emitAppCall(CONST.NATIVE_CONTRACT_HASH.GasToken, 'transfer', [
    sc.ContractParam.hash160(sdk.toDisplayHash160(proxy)),
    sc.ContractParam.hash160(sdk.toDisplayHash160(recipient)),
    sc.ContractParam.integer(Number(unit)), sc.ContractParam.any(null),
  ]).emit(sc.OpCode.ASSERT).build());

  const results = [];
  let openingHash;
  const stages = combine ? [['openingPayment', 5266, 4]] : [['opening', 5266, 4], ['payment', 3313, 4]];
  stages.push(['rotation', 3313, 4], ['rotatedPayment', newScheme === 4 ? 3313 : 67, newScheme]);
  for (const [stage, size, signingScheme] of stages) {
    const opening = stage === 'opening' || stage === 'openingPayment';
    const payment = stage === 'openingPayment' || stage === 'payment' || stage === 'rotatedPayment';
    const validityWindow = 100;
    const rotationExpiry = stage === 'rotation' ? await chain.getHeight() + validityWindow : undefined;
    let script = transfer;
    if (stage === 'rotation') {
      const accept = sdk.rotateDigest(networkMagic, accountId, 1n, 0n, newScheme, newHash, rotationExpiry);
      const signature = signWithNewKey(accept);
      const rotate = sdk.rotateCustodyScript(accountId, newScheme, newHash, rotationExpiry, new Uint8Array(), signature);
      script = sdk.registerKeyScript(newScheme, newKey, Uint8Array.of(sc.OpCode.DROP, ...rotate));
    }
    const identity = opening ? { initialPublicKey } : { accountId };
    const intent = { ...identity, recipient, amount: unit };
    const prepare = client => payment ? sdk.prepareSingleKeyGasPayment(client, intent)
      : sdk.prepareSingleKeyTransaction(client, opening ? identity : { accountId, script });
    calls.length = 0;
    const baseline = await prepare(classic);
    const separate = calls.length;
    assert.equal(separate, opening ? 4 : 5);
    calls.length = 0;
    const plan = payment ? await sdk.prepareSingleKeyGasPayment(chain, {
      accountId, recipient, amount: unit, ...(opening && { openIfMissing: initialPublicKey }),
    }) : await prepare(chain);
    const resolved = payment ? plan.getPaymentIntent() : null;
    if (payment) {
      assert.equal(plan.opensAccount, opening);
      assert.deepEqual(resolved, intent);
    }
    assert.deepEqual(calls, ['invokescript']);
    assert.ok(Number.isSafeInteger(plan.height) && plan.height >= baseline.height);
    const validUntilBlock = rotationExpiry ?? plan.height + validityWindow;
    signingReads.push({ stage, separate, batched: calls.length, ledgerIndex: plan.height });
    for (const field of ['accountId', 'receivingAddress', 'script', 'verificationScript', 'taggedPublicKey'])
      assert.deepEqual(plan[field], baseline[field], field);
    assert.deepEqual(plan.buildNetworkFeeInvocation(), baseline.buildNetworkFeeInvocation());
    if (payment) assert.deepEqual(plan.script, opening ? sdk.bootstrapPrefixScript(accountId, transfer) : transfer);
    assert.deepEqual(plan.accountId, accountId);
    assert.deepEqual(plan.verificationScript, verificationScript);
    assert.deepEqual(plan.receivingAddress, proxy);
    assert.equal(plan.schemeId, signingScheme);
    const writesLargeKey = opening || (stage === 'rotation' && newScheme === 4);
    const systemFee = budgets ? budgets[stage] : (writesLargeKey ? 3n * unit : unit / 4n);
    assert.ok(systemFee > 0n, stage);
    const makeTransaction = networkFee => new tx.Transaction({
      version: 0, nonce: results.length + 1, validUntilBlock,
      systemFee: String(systemFee), networkFee: String(networkFee),
      signers: [{ account: sdk.toDisplayHash160(proxy).slice(2), scopes: tx.WitnessScope.CalledByEntry }],
      script: sdk.toHex(plan.script),
    });
    // The sizing witness is for calculatenetworkfee only. Sign a fresh transaction
    // after the fee is known, so the digest commits to the final unsigned bytes.
    const feeInvocation = plan.buildNetworkFeeInvocation();
    const draft = makeTransaction(0n);
    draft.addWitness({ invocationScript: sdk.toHex(feeInvocation),
      verificationScript: sdk.toHex(verificationScript) });
    const quote = await rpc('calculatenetworkfee', [Buffer.from(draft.serialize(true), 'hex').toString('base64')]);
    const networkFee = BigInt(quote.networkfee);
    assert.ok(networkFee > 0n && systemFee + networkFee < expectedBalance);
    const budget = payment ? plan.checkBudget({
      balance: expectedBalance, networkFee, systemFee, maxFee: (opening ? 4n : 1n) * unit,
    }) : null;
    const transaction = makeTransaction(networkFee);
    const txid = '0x' + transaction.hash();
    const rawHash = sdk.fromDisplayHash256(txid);
    const digest = plan.signingDigest(rawHash);
    assert.deepEqual(digest, baseline.signingDigest(rawHash));
    // A rotation changes the signer even when the scheme ID stays the same.
    const sig = stage === 'rotatedPayment' ? signWithNewKey(digest) : ml_dsa65.sign(digest, ml.secretKey);
    const invocation = plan.buildInvocation(rawHash, sig, {
      verifyMlDsa65: (signature, message, pk) => ml_dsa65.verify(signature, message, pk),
    });
    assert.equal(invocation.length, size);
    assert.equal(feeInvocation.length, size);
    transaction.addWitness({ invocationScript: sdk.toHex(invocation), verificationScript: sdk.toHex(verificationScript) });
    const wire = Buffer.from(transaction.serialize(true), 'hex');
    const finalQuote = await rpc('calculatenetworkfee', [wire.toString('base64')]);
    assert.equal(BigInt(finalQuote.networkfee), networkFee, 'signed network fee must match node quote');
    const accepted = await rpc('sendrawtransaction', [wire.toString('base64')]);
    assert.equal(accepted.hash, txid);
    const { block, execution } = await host.inclusion(txid);
    assert.ok(block.index > (results.at(-1)?.height ?? funding.height));
    assert.ok(block.index > plan.height && block.index <= validUntilBlock);
    assert.ok(BigInt(execution.gasconsumed) > 0n && BigInt(execution.gasconsumed) <= systemFee);
    const includedTx = block.tx.find(entry => entry.hash === txid);
    assert.equal(BigInt(includedTx.netfee), networkFee);
    assert.equal(BigInt(includedTx.sysfee), systemFee);
    const includedWire = await rpc('getrawtransaction', [txid, false]);
    assert.deepEqual(Buffer.from(includedWire, 'base64'), wire, 'included transaction and witness bytes');
    const notifications = execution.notifications;
    assert.equal(only(notifications, sdk.CORE_HASH, 'KeyRegistered').length, opening || stage === 'rotation' ? 1 : 0);
    assert.equal(only(notifications, sdk.CORE_HASH, 'AccountCreated').length, opening ? 1 : 0);
    assert.equal(only(notifications, sdk.CORE_HASH, 'CustodyRotated').length, stage === 'rotation' ? 1 : 0);
    const transfers = only(notifications, gas, 'Transfer');
    assert.equal(transfers.length, payment ? 1 : 0);
    if (payment) {
      const [from, to, amount] = transfers[0].state.value;
      assert.deepEqual(eventBytes(from), proxy);
      assert.deepEqual(eventBytes(to), recipient);
      assert.equal(BigInt(amount.value), unit);
      paid += unit;
    }
    expectedBalance -= systemFee + networkFee + (payment ? unit : 0n);
    const [actualBalances, state, liveAddress] = await Promise.all([
      balances(), chain.getAccount(accountId), chain.getAccountAddress(accountId),
    ]);
    assert.deepEqual(actualBalances, [expectedBalance, paid]);
    if (payment) {
      assert.equal(budget.remaining, actualBalances[0]);
      assert.equal(budget.totalFee, BigInt(includedTx.netfee) + BigInt(includedTx.sysfee));
      const receipt = await chain.confirmGasPayment(rawHash, resolved);
      assert.deepEqual(receipt.sender, proxy);
      assert.deepEqual(receipt.recipient, recipient);
      assert.equal(receipt.amount, unit);
      if (opening) assert.deepEqual(receipt.opening.accountId, accountId);
      else assert.equal(receipt.opening, null);
    } else if (opening) {
      assert.deepEqual((await chain.confirmSingleKeyOpening(rawHash, initialPublicKey)).accountId, accountId);
    }
    if (opening) {
      openingHash = rawHash;
      await checkOpeningQuote(true);
    }
    const rotated = stage === 'rotation' || stage === 'rotatedPayment';
    assert.equal(state.exists, true);
    assert.equal(state.mode, 0);
    assert.equal(state.epoch, rotated ? 2n : 1n);
    assert.equal(state.rosterGen, 0n);
    assert.equal(state.custodySchemeId, rotated ? newScheme : 4);
    assert.deepEqual(state.custodyKeyHash, rotated ? newHash : initialHash);
    assert.deepEqual((await chain.getKey(state.custodyKeyHash)).publicKey, rotated ? newKey : ml.publicKey);
    assert.deepEqual(liveAddress, proxy);
    if (stage === 'rotation') {
      assert.deepEqual((await chain.getKey(initialHash)).publicKey, ml.publicKey);
      await assert.rejects(chain.confirmSingleKeyOpening(openingHash, initialPublicKey), /no longer matches live custody/);
    }
    if (observe) await observe({ stage, txid, wire, accountId, proxy, recipient });
    results.push({ stage, txid, height: block.index, blockHash: block.hash, vmState: execution.vmstate,
      ...(payee && { signingPublicDigest: sdk.toHex(sdk.keyHash(signingScheme, sdk.decodeTaggedPublicKey(plan.taggedPublicKey).publicKey)),
        custodyPublicDigest: sdk.toHex(state.custodyKeyHash) }),
      signingScheme, custodyScheme: state.custodySchemeId, epoch: Number(state.epoch),
      txBytes: wire.length, invocationBytes: size, scriptBytes: plan.script.length,
      systemFee: String(systemFee), networkFee: String(networkFee), signedNetworkQuote: finalQuote.networkfee,
      gasConsumed: execution.gasconsumed,
      payerBalance: String(expectedBalance), recipientBalance: String(paid),
      events: notifications.map(n => n.eventname) });
  }
  if (payee) assert.equal((await chain.getAccount(payee.accountId)).exists, false);
  return { networkMagic, genesisHash, registrationReads, signingReads, profileDigest: chain.profileDigest, coreHash: sdk.CORE_HASH,
    accountId: sdk.toDisplayHash160(accountId), proxy: sdk.toNeoAddress(proxy), recipient: sdk.toNeoAddress(recipient),
    ...(payee && { recipientAccountId: sdk.toDisplayHash160(payee.accountId),
      recipientVerificationScript: sdk.toHex(payee.verificationScript),
      initialPublicDigest: sdk.toHex(initialHash), rotatedPublicDigest: sdk.toHex(newHash) }),
    verificationScript: sdk.toHex(verificationScript), funding, amounts: 'datoshi', results };
}


async function runPayments(host, budgets, combine, observe) {
  const ml = ml_dsa65.keygen();
  const secret = p256.utils.randomSecretKey();
  try {
    return await exercise(host, ml, {
      schemeId: 1, publicKey: p256.getPublicKey(secret),
      sign: digest => p256.sign(digest, secret, { prehash: false, lowS: true }),
    }, { budgets, combine, observe });
  } finally {
    ml.secretKey.fill(0);
    secret.fill(0);
  }
}

async function runPqRotation(host, observe) {
  const ml = ml_dsa65.keygen();
  const next = ml_dsa65.keygen();
  const receiver = ml_dsa65.keygen();
  try {
    const payee = sdk.resolveAccountIdentity({ initialPublicKey: sdk.encodeTaggedPublicKey(4, receiver.publicKey) });
    return await exercise(host, ml, {
      schemeId: 4, publicKey: next.publicKey,
      sign: digest => ml_dsa65.sign(digest, next.secretKey),
    }, { combine: true, payee, observe });
  } finally {
    ml.secretKey.fill(0);
    next.secretKey.fill(0);
    receiver.secretKey.fill(0);
  }
}

module.exports = { submitMlDsa, runPayments, runPqRotation, balance, unit };
