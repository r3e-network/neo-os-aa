import { createRequire } from 'node:module';
import manifest from '../../../tests/fixtures/native-smartaccount.manifest.json' with { type: 'json' };
import { getAddressFromScriptHash, hash160, reverseHex, sha256Hex } from '../../src/utils/neo.js';

const { sc } = createRequire(import.meta.url)('@cityofzion/neon-js');
const q = (contract, method, args = []) => new sc.ScriptBuilder().emitAppCall(contract, method, args, sc.CallFlags.ReadOnly).build();
const hashParam = (value) => sc.ContractParam.hash160(value);
const bytesParam = (hex) => sc.ContractParam.byteArray(Buffer.from(hex, 'hex').toString('base64'));

export const core = '398dc3f0227d7efac5533ed5ce9937390c158084';
export const accountId = '0123456789abcdef'.repeat(2) + '01234567';
export const trust = {
  endpoint: 'https://native.fixture.test/rpc',
  magic: '123',
  genesis: '1a'.repeat(32),
  activation: '100',
};
const neo = 'ef4073a0f2b305a38ec4050e4d3d28bc40ea63f5';
const gas = 'd2a4cff31913016155e38e474a2c06d08be276cf';

const custodyPublicKey = '11'.repeat(1952);
const memberPqPublicKey = '22'.repeat(1952);
const memberClassicPublicKey = '02' + '33'.repeat(32);

export const custodyKeyHash = sha256Hex(`04${custodyPublicKey}`);
export const memberPqKeyHash = sha256Hex(`04${memberPqPublicKey}`);
export const memberClassicKeyHash = sha256Hex(`01${memberClassicPublicKey}`);

const id = hashParam(accountId);
const wireAccountId = reverseHex(accountId);
const proxy = reverseHex(hash160(`0c14${wireAccountId}12c0150c067665726966790c14${reverseHex(core)}41627d5b52`));
export const protocolScript = q(core, 'getProtocolInfo');
const indexRead = q('da65b600f7124ce6c79950c1772a36403104f2be', 'currentIndex');
const accountRead = q(core, 'getAccount', [id]);
export const accountLookupScript = [
  accountRead,
  q(core, 'getAccountAddress', [id]),
  q(neo, 'balanceOf', [hashParam(proxy)]),
  q(gas, 'balanceOf', [hashParam(proxy)]),
  q(core, 'getRecovery', [id]),
  indexRead,
].join('');

export const I = (v) => ({ type: 'Integer', value: String(v) });
export const B = (hex) => ({ type: 'ByteString', value: Buffer.from(hex, 'hex').toString('base64') });
export const H = (value) => B(reverseHex(value));
export const A = (value) => ({ type: 'Array', value });
export const N = { type: 'Any', value: null };
const truth = (value) => ({ type: 'Boolean', value });

function defaultSchemeStatuses() {
  return A([
    A([I(1), I(1)]),
    A([I(2), I(1)]),
    A([I(3), I(1)]),
    A([I(4), I(1)]),
    A([I(5), I(0)]),
    A([I(6), I(0)]),
    A([I(7), I(0)]),
    A([I(8), I(1)]),
    A([I(9), I(1)]),
  ]);
}

export function createNativeFixture() {
  const members = [memberPqKeyHash, memberClassicKeyHash].sort();
  const state = {
    height: 110,
    index: B(wireAccountId).value,
    magic: 123,
    genesis: trust.genesis,
    contract: { id: -13, hash: `0x${core}`, manifest: structuredClone(manifest) },
    protocol: A([
      I(1),
      I(123),
      H(trust.genesis),
      H(core),
      B(manifest.extra.smartAccount.profileParameterDigest),
      I(100),
      defaultSchemeStatuses(),
      I(100000),
      I(32768),
    ]),
    account: A([
      truth(true),
      I(4),
      B(custodyKeyHash),
      I(1),
      I('9007199254740993'),
      I(2),
      I(2),
      A(members.map(B)),
      A([B('aa'.repeat(32)), I(40430), I(80750), I('9007199254740993'), I(2), I(0), A([B(custodyKeyHash)])]),
      I(0),
    ]),
    keys: new Map([
      [custodyKeyHash, A([I(4), B(custodyPublicKey)])],
      [memberPqKeyHash, A([I(4), B(memberPqPublicKey)])],
      [memberClassicKeyHash, A([I(1), B(memberClassicPublicKey)])],
    ]),
    proxy: H(proxy),
    recovery: N,
    sessions: new Map(),
    neo: I(17),
    gas: I(200000001),
  };

  const calls = [];
  const send = (method, params) => {
    calls.push([method, params]);
    if (method === 'getversion') return { protocol: { network: state.magic, addressversion: 53, msperblock: state.msperblock } };
    if (method === 'getblockhash' && params[0] === 0) return `0x${state.genesis}`;
    if (method === 'getblockcount') return state.height + 1;
    if (method === 'getcontractstate' && params[0] === `0x${core}`) return state.contract;
    if (method === 'getstorage' && params[0] === `0x${core}` && params[1] === B('11' + reverseHex(proxy)).value) return state.index;
    if (method !== 'invokescript' || params.length !== 1) throw Error(`Unexpected RPC: ${method}`);

    const script = Buffer.from(params[0], 'base64').toString('hex');
    if (script === protocolScript) return { state: 'HALT', stack: [state.protocol] };
    if (script === accountLookupScript) {
      return {
        state: 'HALT',
        stack: [state.account, state.proxy, state.neo, state.gas, state.recovery, state.ledgerIndex ?? I(state.height)],
      };
    }

    // Independently rebuild every pair with neon-js and require exactly one account read.
    if (script.startsWith(accountRead)) {
      const stack = [state.account];
      let offset = accountRead.length;
      while (script.slice(offset) !== indexRead) {
        const kh = script.slice(offset + 4, offset + 68);
        const pair = q(core, 'getSessionKey', [id, bytesParam(kh)]) + q(core, 'getKey', [bytesParam(kh)]);
        if (!script.startsWith(pair, offset)) throw Error('Unexpected session read pair');
        stack.push(state.sessions.get(kh) ?? N, state.keys.get(kh) ?? N);
        offset += pair.length;
      }
      stack.push(state.ledgerIndex ?? I(state.height));
      return { state: 'HALT', stack };
    }

    // Batched getKey queries across custody, members and guardians.
    const getKeyRe = new RegExp(`^0c20([0-9a-f]{64})11c0150c066765744b65790c14${reverseHex(core)}41627d5b52`);
    let rest = script;
    const stackOut = [];
    while (rest.length > 0) {
      const m = rest.match(getKeyRe);
      if (!m) break;
      stackOut.push(state.keys.get(m[1]) ?? N);
      rest = rest.slice(m[0].length);
    }
    if (rest.length === 0 && stackOut.length > 0) {
      return { state: 'HALT', stack: stackOut };
    }

    throw Error(`Unexpected invocation script: ${script.slice(0, 80)}`);
  };

  return {
    state,
    address: getAddressFromScriptHash(proxy),
    calls,
    send,
    unregister() {
      state.account = A([truth(false), I(0), B(''), I(0), I(0), I(0), I(0), A([]), N, I(0)]);
    },
    setSingleKey(schemeId = 4, keyHash = custodyKeyHash) {
      state.account = A([truth(true), I(schemeId), B(keyHash), I(0), I('9007199254740993'), I(0), I(0), A([]), N, I(0)]);
    },
  };
}
