const assert = require('node:assert/strict');
const { execFile } = require('node:child_process');
const { createHash } = require('node:crypto');
const { readFile } = require('node:fs/promises');
const { createRequire } = require('node:module');
const { join } = require('node:path');
const { promisify } = require('node:util');
const { wallet } = createRequire(require.resolve('../../sdk/js/package.json'))('@cityofzion/neon-js');
const { asBytes, call, submit, management, policy, stack } = require('./temporary-probe.cjs');
const { unit } = require('./neo-express-workload.cjs');

async function compile(dir, name) {
  const compileArgs = { cwd: dir, windowsHide: true, timeout: 120_000 };
  const nccs = args => promisify(execFile)('nccs', args, compileArgs);
  const compiler = (await nccs(['--version'])).stdout.trim();
  assert.match(compiler, /^3\.9\.1\+/);
  await nccs([join(__dirname, name + '.cs'), '-o', dir]);
  const nef = await readFile(join(dir, name + '.nef'));
  const manifest = await readFile(join(dir, name + '.manifest.json'));
  return { compiler, nefSha256: createHash('sha256').update(nef).digest('hex'),
    script: call(management, 'deploy', [asBytes(nef), asBytes(manifest)]) };
}

async function deployMarkerProbe(host, name) {
  const { compiler, nefSha256, script } = await compile(host.scratch, name);
  const account = new wallet.Account();
  await host.fund(account.address, 40);
  const deployment = await submit(host, account, script, 15n * unit, 1);
  const deploy = deployment.execution.notifications.find(n => n.contract === management && n.eventname === 'Deploy');
  const relay = '0x' + Buffer.from(deploy.state.value[0].value, 'base64').reverse().toString('hex');
  const feePerByte = Number((await stack(host.rpc, policy, 'getFeePerByte')).value);
  const invoke = (method, args) => host.rpc('invokescript', [Buffer.from(call(relay, method, args), 'hex').toString('base64')]);
  let nonce = 1;
  async function measure(method, args) {
    const quote = await invoke(method, args);
    assert.equal(quote.state, 'HALT', method + ' ' + quote.exception);
    const { receipt, execution } = await submit(host, account, call(relay, method, args), BigInt(quote.gasconsumed), ++nonce);
    assert.equal(receipt.gasConsumed, receipt.systemFee);
    assert.deepEqual(execution.stack, quote.stack);
    const validators = await Promise.all(host.nodes.map(async ({ node, inclusion }) => {
      const result = await inclusion(receipt.txid);
      assert.deepEqual(result.execution, execution);
      assert.equal(result.block.index, receipt.height);
      assert.equal(result.block.hash, await host.rpc('getblockhash', [receipt.height]));
      return node;
    }));
    return { ...receipt, validators, blockHash: await host.rpc('getblockhash', [receipt.height]),
      result: execution.stack.length ? Number(execution.stack[0].value) : undefined };
  }

  const info = { ...host.identity, networkMagic: host.networkMagic, genesisHash: host.genesisHash, compiler, nefSha256,
    relay, feePerByte, deployment: deployment.receipt };
  return { info, account, invoke, measure, nextNonce: () => ++nonce };
}

module.exports = { deployMarkerProbe };
