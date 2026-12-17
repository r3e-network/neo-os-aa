const assert = require('node:assert/strict');
const { execFile, spawn } = require('node:child_process');
const { createHash } = require('node:crypto');
const { once } = require('node:events');
const { mkdtemp, readFile, realpath, rm, writeFile, unlink } = require('node:fs/promises');
const { createServer } = require('node:net');
const { tmpdir } = require('node:os');
const { basename, dirname, join } = require('node:path');
const { setTimeout: delay } = require('node:timers/promises');
const { promisify } = require('node:util');
const run = promisify(execFile);
const hashFile = async file => createHash('sha256').update(await readFile(file)).digest('hex');

async function ports(count) {
  const listeners = Array.from({ length: count }, () => createServer());
  try {
    return await Promise.all(listeners.map(async server => {
      server.listen(0, '127.0.0.1');
      await once(server, 'listening');
      return server.address().port;
    }));
  } finally {
    for (const server of listeners) server.close();
  }
}

function transport(port) {
  let id = 0;
  return async (method, params) => {
    const request = { jsonrpc: '2.0', id: ++id, method, params };
    const response = await fetch('http://127.0.0.1:' + port + '/', {
      method: 'POST', body: JSON.stringify(request), headers: { 'content-type': 'application/json' },
      redirect: 'error', signal: AbortSignal.timeout(12000),
    });
    assert.ok(response.ok, method + ' HTTP ' + response.status);
    const body = await response.json();
    assert.equal(body.id, request.id);
    if (body.error) {
      const { code, message, data } = body.error;
      throw Object.assign(new Error(method + ' ' + code + ' ' + message + ' ' + JSON.stringify(data ?? '')), { code });
    }
    return body.result;
  };
}

async function inclusion(rpc, txid, expectedState = 'HALT') {
  assert.ok(expectedState === 'HALT' || expectedState === 'FAULT');
  const until = Date.now() + 45000;
  while (Date.now() < until) {
    let log;
    try {
      log = await rpc('getapplicationlog', [txid, 'Application']);
    } catch (error) {
      if (error.code !== -100) throw error;
    }
    if (log) {
      assert.equal(log.txid, txid);
      assert.equal(log.executions.length, 1);
      const [execution] = log.executions;
      assert.equal(execution.trigger, 'Application');
      assert.equal(execution.vmstate, expectedState, txid + ' ' + execution.exception);
      const transaction = await rpc('getrawtransaction', [txid, true]);
      assert.equal(transaction.hash, txid);
      const block = await rpc('getblock', [transaction.blockhash, true]);
      assert.equal(block.hash, transaction.blockhash);
      assert.ok(block.tx.some(entry => entry.hash === txid));
      return { block, execution };
    }
    await delay(350);
  }
  throw Error('Inclusion timeout for ' + txid);
}

async function waitForFirstBlock(nodes, timeout = 60_000) {
  const deadline = Date.now() + timeout;
  for (;;) {
    const counts = await Promise.all(nodes.map(({ rpc }) => rpc('getblockcount', [])));
    if (counts.every(count => count > 1)) break;
    assert.ok(Date.now() < deadline, 'validators did not reach height 1, block counts ' + counts.join(', '));
    await delay(100);
  }
  const hashes = await Promise.all(nodes.map(({ rpc }) => rpc('getblockhash', [1])));
  assert.equal(new Set(hashes).size, 1, 'validators disagree at height 1');
}

function expressSettings(activationHeight, storagePrice) {
  assert.ok(Number.isInteger(activationHeight) && activationHeight >= 0 && activationHeight <= 0xffffffff,
    'expected a UInt32 activation height');
  const settings = { 'protocol.Hardforks.HF_Iara': String(activationHeight),
    'chain.SecondsPerBlock': '1', 'rpc.BindAddress': '127.0.0.1' };
  if (storagePrice !== undefined) {
    assert.ok(Number.isInteger(storagePrice) && storagePrice > 0 && storagePrice <= 10_000_000, 'invalid storage price');
    settings['policy.StorageFeeFactor'] = String(storagePrice);
  }
  return settings;
}

async function startExpress(count = 1, { activationHeight = 0, storagePrice, ...other } = {}) {
  assert.ok(count === 1 || count === 4, 'expected one or four validators');
  assert.equal(Object.keys(other).length, 0, 'Only activationHeight configures Iara');
  const settings = expressSettings(activationHeight, storagePrice);
  const parent = await realpath(tmpdir());
  const dir = await mkdtemp(join(parent, 'sa-express-'));
  async function dispose() {
    const resolved = await realpath(dir);
    assert.equal(resolved, dir);
    assert.equal(dirname(resolved), parent);
    assert.match(basename(resolved), /^sa-express-[A-Za-z0-9]{6}$/);
    await rm(resolved, { recursive: true, maxRetries: 5, retryDelay: 250 });
  }
  try {
    const host = await launch(dir, count, settings);
    return { ...host, scratch: dir, async close() {
      try { await host.close(); } finally { await dispose(); }
    } };
  } catch (error) {
    await dispose();
    throw error;
  }
}

async function launch(dir, count, settings) {
  const runtime = join(dir, 'runtime');
  const input = join(dir, 'test.neo-express');
  const host = join(runtime, 'neoxp.dll');
  const options = { cwd: dir, windowsHide: true, timeout: 90000, maxBuffer: 4 * 1024 * 1024 };
  const command = (...args) => run('dotnet', [host, ...args], options);
  const build = ['-NoProfile', '-File', join(__dirname, 'build-neo-express.ps1'), '-Work', dir];
  await run('pwsh', build, { ...options, timeout: 240_000 });
  const identity = {
    express: (await command('--version')).stdout.trim(),
    neoAssemblySha256: await hashFile(join(runtime, 'Neo.dll')),
    hostAssemblySha256: await hashFile(host),
    dbftAssemblySha256: await hashFile(join(runtime, 'DBFTPlugin.dll')),
    sqiSignSha256: await hashFile(join(runtime, 'neo_sqisign_i.dll')),
    uovSha256: await hashFile(join(runtime, 'uov_is_pkc.dll')),
    consensusNodes: count,
  };
  const reserved = await ports(count * 2);
  const nodes = [];
  const running = n => n.child.exitCode === null && n.child.signalCode === null;
  const close = async () => {
    try {
      if (nodes.some(running)) {
        await command('stop', '--all', '-i', input);
        await Promise.all(nodes.map(async n => {
          const [code] = await n.exit;
          assert.equal(code, 0, 'Neo Express validator ' + n.node);
        }));
      }
    } finally {
      // Startup can fail before the node exposes its stop RPC. Only dispose
      // the exact child handles launched for this temporary network.
      for (const n of nodes.filter(running)) n.child.kill();
      await Promise.allSettled(nodes.map(n => n.exit));
      await unlink(input).catch(error => { if (error.code !== 'ENOENT') throw error; });
    }
  };
  try {
    await command('create', '-c', String(count), '-o', input);
    const config = JSON.parse(await readFile(input, 'utf8'));
    const { magic: networkMagic } = config;
    assert.equal(config['consensus-nodes'].length, count);
    config['consensus-nodes'].forEach((entry, i) => {
      Object.assign(entry, { 'rpc-port': reserved[i * 2], 'tcp-port': reserved[i * 2 + 1] });
    });
    config.settings = settings;
    await writeFile(input, JSON.stringify(config));
    for (let node = 0; node < count; node++) {
      const rpc = transport(reserved[node * 2]);
      const child = spawn('dotnet', [host, 'run', '-i', input, '--node-index', String(node), '-s', '1', '--discard'], {
        cwd: dir, windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'],
      });
      const entry = { node, child, pid: child.pid, exit: once(child, 'exit'), rpc, log: '',
        inclusion: (txid, expectedState) => inclusion(rpc, txid, expectedState) };
      nodes.push(entry);
      for (const stream of [child.stdout, child.stderr]) stream.on('data', chunk => {
        entry.log = (entry.log + chunk).slice(-2000);
        if (entry.log.includes('Neo express is running')) entry.ready = true;
      });
    }
    const deadline = Date.now() + 60000;
    for (const entry of nodes) {
      while (!entry.ready) {
        if (!running(entry) || Date.now() > deadline)
          throw Error('Validator ' + entry.node + ' startup failed ' + entry.log);
        await delay(200);
      }
    }
    const { rpc } = nodes[0];
    const genesisHash = await rpc('getblockhash', [0]);
    for (const entry of nodes) {
      const version = await entry.rpc('getversion', []);
      assert.equal(version.protocol.network, networkMagic);
      assert.equal(version.protocol.validatorscount, count);
      assert.equal(await entry.rpc('getblockhash', [0]), genesisHash);
      entry.validators = (await entry.rpc('getnextblockvalidators', [])).map(v => v.publickey).sort();
      assert.equal(new Set(entry.validators).size, count, 'unexpected validator count');
      assert.deepEqual(entry.validators, nodes[0].validators);
    }
    if (count === 4) await waitForFirstBlock(nodes);
    return {
      rpc, identity, networkMagic, genesisHash, close, nodes, validators: nodes[0].validators,
      inclusion: nodes[0].inclusion,
      async fund(address, gas) {
        const result = await command('transfer', String(gas), 'GAS', 'genesis', address, '-i', input, '-j');
        const txid = result.stdout.match(/0x[0-9a-f]{64}/i)?.[0];
        assert.ok(txid, 'Neo Express did not return a funding transaction ID');
        const { block } = await inclusion(rpc, txid);
        return { txid, height: block.index, blockHash: block.hash, datoshi: String(BigInt(gas) * 100_000_000n) };
      },
    };
  } catch (error) {
    try { await close(); } catch (shutdown) {
      throw new AggregateError([error, shutdown], 'Neo Express startup and shutdown failed', { cause: error });
    }
    throw error;
  }
}
module.exports = { startExpress, waitForFirstBlock, expressSettings };
