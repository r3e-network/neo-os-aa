const assert = require('node:assert/strict');
const { execFile, spawn } = require('node:child_process');
const { once } = require('node:events');
const { copyFile, mkdir, writeFile } = require('node:fs/promises');
const { createRequire } = require('node:module');
const { join } = require('node:path');
const { createInterface } = require('node:readline');
const test = require('node:test');
const { promisify } = require('node:util');
const sdk = require('../../sdk/js/src');
const sdkRequire = createRequire(require.resolve('../../sdk/js/package.json'));
const { tx, sc, CONST } = sdkRequire('@cityofzion/neon-js');
const { startExpress } = require('./neo-express-host.cjs');
const { balance, unit } = require('./neo-express-workload.cjs');

const gas = '0x' + CONST.NATIVE_CONTRACT_HASH.GasToken;

// Only a public key and signatures leave the child. Build in the private host directory.
async function withSigner(host, scheme, exercise) {
  const cwd = join(host.scratch, 'signer');
  await mkdir(cwd);
  await copyFile(join(__dirname, 'NativeSigner.cs'), join(cwd, 'NativeSigner.cs'));
  await writeFile(join(cwd, 'Signer.csproj'), `<Project Sdk="Microsoft.NET.Sdk">
    <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework></PropertyGroup>
    <ItemGroup><Reference Include="Neo"><HintPath>../runtime/Neo.dll</HintPath></Reference></ItemGroup>
  </Project>`);
  await promisify(execFile)('dotnet', ['build', '-c', 'Release', '--nologo'], { cwd, windowsHide: true, timeout: 60_000 });
  const runtime = join(host.scratch, 'runtime');
  await copyFile(join(cwd, 'bin/Release/net10.0/Signer.dll'), join(runtime, 'Signer.dll'));
  const child = spawn('dotnet', ['exec', '--depsfile', 'neoxp.deps.json', '--runtimeconfig',
    'neoxp.runtimeconfig.json', 'Signer.dll', String(scheme)], { cwd: runtime, windowsHide: true, timeout: 90_000 });
  const exit = once(child, 'exit');
  let errors = '';
  child.stderr.on('data', data => { errors = (errors + data).slice(-1200); });
  const lines = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
  async function read(bytes) {
    const { value, done } = await lines.next();
    assert.equal(done, false, errors || 'signer exited before answering');
    const output = Uint8Array.from(Buffer.from(value, 'base64'));
    assert.equal(output.length, bytes);
    return output;
  }
  try {
    const publicKey = await read(sdk.SCHEMES[scheme].keyBytes);
    await exercise(publicKey, digest => {
      child.stdin.write(sdk.toHex(digest) + '\n');
      return read(sdk.SCHEMES[scheme].signatureBytes);
    });
  } finally {
    child.stdin.end();
    const [code] = await exit;
    assert.equal(code, 0, errors);
  }
}

for (const [scheme, storagePrice] of [[8], [3], [3, 10_000]]) {
  const name = sdk.SCHEMES[scheme].name + (storagePrice ? ' reduced storage' : ' default policy');
  test('four validators check ' + name, { timeout: 360_000 }, async t => {
    const host = await startExpress(4, { storagePrice });
    t.after(() => host.close());
    const trust = { networkMagic: host.networkMagic, genesisHash: host.genesisHash, activationHeight: 0 };
    const chains = await Promise.all(host.nodes.map(({ rpc }) => sdk.discoverAccount(rpc, trust)));
    const price = BigInt(storagePrice ?? 100_000);
    for (const chain of chains) assert.equal(chain.storagePrice, price);
    const rejected = (38n + BigInt(sdk.SCHEMES[scheme].keyBytes)) * price > 20n * unit;
    assert.equal(rejected, scheme === 3 && !storagePrice);
    await withSigner(host, scheme, async (pk, sign) => {
      const hash = sdk.keyHash(scheme, pk);
      const id = sdk.accountIdFromKeyHash(hash);
      const proxy = sdk.proxyAddress(id);
      const script = sdk.proxyScript(id);
      const recipient = sdk.proxyAddress(hash.slice(0, 20).map(value => value ^ 1));
      const funding = await host.fund(sdk.toNeoAddress(proxy), 100);
      await Promise.all(host.nodes.map(node => node.inclusion(funding.txid)));
      let remaining = BigInt(funding.datoshi);
      for (const opening of [true, false]) {
        const body = opening ? sdk.bootstrapPrefixScript(id) : sdk.contractCallScript(gas, 'transfer',
          [proxy, recipient, unit, null], 15, Uint8Array.of(sc.OpCode.ASSERT));
        const systemFee = (opening ? rejected ? 70n : 10n : 1n) * unit;
        const networkFee = 2n * unit;
        const request = new tx.Transaction({ version: 0, nonce: opening ? 1 : 2,
          systemFee: String(systemFee), networkFee: String(networkFee), script: sdk.toHex(body),
          validUntilBlock: funding.height + 100,
          signers: [{ account: sdk.toDisplayHash160(proxy).slice(2), scopes: tx.WitnessScope.CalledByEntry }] });
        const txid = '0x' + request.hash();
        const signature = await sign(sdk.txDigest(host.networkMagic, id, opening ? 0n : 1n, 0n, sdk.fromDisplayHash256(txid)));
        const proof = opening ? sdk.buildBootstrapProof(scheme, pk, signature) : sdk.buildSingleProof(signature, scheme);
        const invocation = sdk.smartAccountInvocation(proof);
        assert.equal(invocation.length, scheme === 8 ? opening ? 288 : 203 : opening ? 66679 : 99);
        request.addWitness({ verificationScript: sdk.toHex(script), invocationScript: sdk.toHex(invocation) });
        const wire = Buffer.from(request.serialize(true), 'hex').toString('base64');
        const quote = await host.rpc('calculatenetworkfee', [wire]);
        assert.ok(BigInt(quote.networkfee) <= networkFee);
        if (rejected) {
          await Promise.all(host.nodes.map(async ({ rpc }, i) => {
            await assert.rejects(rpc('sendrawtransaction', [wire]), { code: -505 });
            assert.ok(!(await rpc('getrawmempool', [])).includes(txid));
            assert.equal((await chains[i].getAccount(id)).exists, false);
            assert.equal(await chains[i].getKey(hash), null);
            assert.equal(await balance(rpc, proxy), remaining);
          }));
          t.diagnostic('UOV fee policy rejected the opening on all nodes before charging the account');
          return;
        }
        assert.equal((await host.rpc('sendrawtransaction', [wire])).hash, txid);
        remaining -= systemFee + networkFee + (opening ? 0n : unit);
        const results = await Promise.all(host.nodes.map(async ({ rpc, inclusion }, i) => {
          const { block, execution } = await inclusion(txid);
          assert.equal(await rpc('getrawtransaction', [txid, false]), wire);
          const account = await chains[i].getAccount(id);
          assert.equal(account.custodySchemeId, scheme);
          assert.deepEqual(account.custodyKeyHash, hash);
          assert.deepEqual((await chains[i].getKey(hash)).publicKey, pk);
          assert.equal(await balance(rpc, proxy), remaining);
          assert.equal(await balance(rpc, recipient), opening ? 0n : unit);
          return { hash: block.hash, height: block.index, execution };
        }));
        for (const row of results) assert.deepEqual(row, results[0]);
        t.diagnostic([name, results[0].height, invocation.length, results[0].hash].join(' '));
      }
    });
  });
}
