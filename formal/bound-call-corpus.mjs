// Deterministic differential corpus for scope mode 3 (BoundCall) invocation scripts.
// The JavaScript builder produces the scripts; the native matcher and the Coq model in
// formal/research/BoundCall.v check the same bytes. Run `node formal/bound-call-corpus.mjs --write`
// to regenerate tests/fixtures/bound-call-corpus.json and `--check` to fail when it is stale.
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { pathToFileURL } from 'node:url';
import {
  CALL_KIND_AMOUNT_CAP as KIND_AMOUNT_CAP,
  CALL_KIND_FIXED_DATA as KIND_FIXED_DATA,
  CALL_KIND_TRANSFER_CAP as KIND_TRANSFER_CAP,
  buildSessionCallScript,
  encodeCallConstraint,
  toHex,
  fromDisplayHash160,
} from '../shared/nativeSmartAccount.mjs';

export const CORPUS_PATH = new URL('../tests/fixtures/bound-call-corpus.json', import.meta.url);
export const CORPUS_SEED = '59032026';

// Every push below is the shortest encoding, as in the shared builder.
function pushInt(value) {
  if (value >= 0n && value <= 16n) return Uint8Array.from([0x10 + Number(value)]);
  for (const width of [1, 2, 4, 8, 16, 32]) {
    const limit = 1n << BigInt(width * 8 - 1);
    if (value >= -limit && value < limit) {
      const body = new Uint8Array(width);
      let rest = value < 0n ? value + (1n << BigInt(width * 8)) : value;
      for (let i = 0; i < width; i++) {
        body[i] = Number(rest & 0xffn);
        rest >>= 8n;
      }
      return Uint8Array.from([width === 1 ? 0x00 : width === 2 ? 0x01 : width === 4 ? 0x02 : width === 8 ? 0x03 : width === 16 ? 0x04 : 0x05, ...body]);
    }
  }
  throw new Error('integer too large');
}
function pushBytes(value) {
  return value.length === 0 ? Uint8Array.of(0x10) : Uint8Array.from([0x0c, value.length, ...value]);
}
function concat(...parts) {
  const out = new Uint8Array(parts.reduce((sum, part) => sum + part.length, 0));
  let at = 0;
  for (const part of parts) {
    out.set(part, at);
    at += part.length;
  }
  return out;
}
// The same template as the builder, with full control over every element.
function callScript(target, method, flags, arguments_) {
  return concat(
    ...[...arguments_].reverse().map((argument) => (typeof argument === 'bigint' ? pushInt(argument) : pushBytes(argument))),
    pushInt(BigInt(arguments_.length)),
    Uint8Array.of(0xc0),
    typeof flags === 'bigint' ? pushInt(flags) : flags,
    pushBytes(Utf8(method)),
    pushBytes(target),
    Uint8Array.of(0x41, 0x62, 0x7d, 0x5b, 0x52),
    Uint8Array.of(0x39),
  );
}
function Utf8(text) {
  return Uint8Array.from(text, (character) => character.charCodeAt(0));
}

function rng(seed) {
  let state = BigInt(`0x${seed}`);
  return () => {
    state ^= state << 13n;
    state ^= state >> 7n;
    state ^= state << 17n;
    state &= (1n << 64n) - 1n;
    return state;
  };
}
function bytes(next, length) {
  return Uint8Array.from({ length }, () => Number(next() & 0xffn));
}
function integer(next, bits) {
  const value = next() % (1n << BigInt(bits));
  return value;
}

const PROXY = '0x' + '11'.repeat(20);
const TARGET = '0x' + '22'.repeat(20);
const OTHER = '0x' + '33'.repeat(20);
const RECIPIENT = '0x' + '44'.repeat(20);

export function generateCorpus() {
  const cases = [];
  const add = (entry) => cases.push(entry);
  const scriptCase = (name, constraint, target, token, call, script, accepted, note = '') => ({
    name,
    proxy: PROXY,
    target,
    // Hash160 values in storage order, for consumers that do not parse display addresses.
    proxyWire: toHex(fromDisplayHash160(PROXY)),
    targetWire: toHex(fromDisplayHash160(target)),
    constraint: toHex(encodeCallConstraint(constraint)),
    token,
    amount: call?.amount === undefined ? null : String(call.amount),
    transferArguments: call?.transferArguments ?? null,
    script: toHex(script),
    accepted,
    note,
  });
  const tryBuild = (constraint, target, call) => {
    try {
      return buildSessionCallScript(PROXY, target, encodeCallConstraint(constraint), call);
    } catch (error) {
      return error;
    }
  };

  // ---- kind 0x01: fixed data
  for (const [label, data] of [['none', undefined], ['two', Uint8Array.of(7, 1)], ['max', bytes(rng('01'), 64)]]) {
    const constraint = { kind: KIND_FIXED_DATA, method: 'spend', ...(data ? { data } : {}) };
    const script = tryBuild(constraint, TARGET);
    add(scriptCase(`fixed-data-${label}`, constraint, TARGET, 'app', {}, script, true));
  }
  // ---- kind 0x02: amount cap
  const cap = 1_000_000_000n;
  for (const [label, amount] of [['one', 1n], ['below-cap', cap - 1n], ['cap', cap], ['two-byte', 300n], ['four-byte', 70_000n]]) {
    const constraint = { kind: KIND_AMOUNT_CAP, method: 'spend', maxAmount: cap };
    const script = tryBuild(constraint, TARGET, { amount });
    add(scriptCase(`amount-cap-${label}`, constraint, TARGET, 'app', { amount }, script, true));
  }
  // ---- kind 0x03: transfer cap on the native token (four arguments) and on a deployed token (three)
  for (const [token, arguments_] of [['native', 4], ['deployed3', 3], ['deployed4', 4]]) {
    const constraint = { kind: KIND_TRANSFER_CAP, maxAmount: 50_00000000n, recipient: RECIPIENT };
    const call = { amount: 12_345n, ...(arguments_ === 4 ? { transferArguments: 4 } : {}) };
    const script = tryBuild(constraint, token === 'native' ? '0xd2a4cff31913016155e38e474a2c06d08be276cf' : TARGET, call);
    add(scriptCase(`transfer-cap-${token}`, constraint, token === 'native' ? '0xd2a4cff31913016155e38e474a2c06d08be276cf' : TARGET, token, call, script, true));
  }

  // ---- the builder refuses what the session would reject
  const refusals = [];
  const refuse = (name, constraint, target, call) => {
    const result = tryBuild(constraint, target, call);
    if (!(result instanceof Error)) throw new Error(`${name} was built but must be refused`);
    refusals.push({ name, message: result.message });
  };
  refuse('amount-cap-zero', { kind: KIND_AMOUNT_CAP, method: 'spend', maxAmount: cap }, TARGET, { amount: 0n });
  refuse('amount-cap-negative', { kind: KIND_AMOUNT_CAP, method: 'spend', maxAmount: cap }, TARGET, { amount: -1n });
  refuse('amount-cap-above', { kind: KIND_AMOUNT_CAP, method: 'spend', maxAmount: cap }, TARGET, { amount: cap + 1n });
  refuse('amount-cap-missing', { kind: KIND_AMOUNT_CAP, method: 'spend', maxAmount: cap }, TARGET, {});
  refuse('transfer-cap-above', { kind: KIND_TRANSFER_CAP, maxAmount: 5n, recipient: RECIPIENT }, TARGET, { amount: 6n, transferArguments: 4 });
  refuse('transfer-cap-zero-recipient', { kind: KIND_TRANSFER_CAP, maxAmount: 5n, recipient: '0x' + '00'.repeat(20) }, TARGET, { amount: 1n });

  // ---- scripts near the template that the session must reject
  const bytesOf = (wire) => Uint8Array.from(wire.replace(/^0x/, '').match(/../g).map((pair) => parseInt(pair, 16)));
  const p = bytesOf(PROXY), t = bytesOf(TARGET), o = bytesOf(OTHER), r = bytesOf(RECIPIENT);
  const negative = (name, token, constraint, script, transferArguments = null, note) =>
    add(scriptCase(name, constraint, token === 'native' ? '0xd2a4cff31913016155e38e474a2c06d08be276cf' : TARGET, token, transferArguments === null ? {} : { transferArguments }, script, false, note));
  const fixed = { kind: KIND_FIXED_DATA, method: 'spend', data: Uint8Array.of(7, 1) };
  negative('fixed-data-other-data', 'app', fixed, callScript(t, 'spend', 15n, [p, Uint8Array.of(7, 2)]), null, 'second byte of the data differs');
  negative('fixed-data-shorter-data', 'app', fixed, callScript(t, 'spend', 15n, [p, Uint8Array.of(7)]));
  negative('fixed-data-without-data', 'app', fixed, callScript(t, 'spend', 15n, [p]));
  negative('fixed-data-other-proxy', 'app', fixed, callScript(t, 'spend', 15n, [o, Uint8Array.of(7, 1)]));
  negative('fixed-data-other-method', 'app', fixed, callScript(t, 'Spend', 15n, [p, Uint8Array.of(7, 1)]));
  negative('fixed-data-other-target', 'app', fixed, callScript(o, 'spend', 15n, [p, Uint8Array.of(7, 1)]));
  for (const flags of [0n, 7n, 11n, 14n, 16n, 255n]) negative(`fixed-data-flags-${flags}`, 'app', fixed, callScript(t, 'spend', flags, [p, Uint8Array.of(7, 1)]));
  negative('fixed-data-swapped', 'app', fixed, callScript(t, 'spend', 15n, [Uint8Array.of(7, 1), p]), null, 'arguments pushed in call order');
  negative('fixed-data-extra-argument', 'app', fixed, callScript(t, 'spend', 15n, [p, Uint8Array.of(7, 1), 0n]));
  const amountCap = { kind: KIND_AMOUNT_CAP, method: 'spend', maxAmount: cap };
  negative('amount-cap-zero', 'app', amountCap, callScript(t, 'spend', 15n, [p, 0n]));
  negative('amount-cap-negative', 'app', amountCap, callScript(t, 'spend', 15n, [p, -1n]));
  negative('amount-cap-above', 'app', amountCap, callScript(t, 'spend', 15n, [p, cap + 1n]));
  {
    // 300 as PUSHINT32 where the template uses PUSHINT16.
    const canonical = callScript(t, 'spend', 15n, [p, 300n]);
    const padded = concat(Uint8Array.of(0x02, 0x2c, 0x01, 0, 0), canonical.slice(3));
    negative('amount-cap-padded-amount', 'app', amountCap, padded, null, 'the amount in a longer encoding');
  }
  negative('amount-cap-without-amount', 'app', amountCap, callScript(t, 'spend', 15n, [p]));
  negative('amount-cap-swapped', 'app', amountCap, callScript(t, 'spend', 15n, [5n, p]));
  const canonical = callScript(t, 'spend', 15n, [p, 5n]);
  negative('amount-cap-truncated', 'app', amountCap, canonical.slice(0, canonical.length - 1), null, 'no ASSERT');
  negative('amount-cap-trailing-byte', 'app', amountCap, concat(canonical, Uint8Array.of(0x39)), null, 'a second ASSERT');
  negative('amount-cap-leading-nop', 'app', amountCap, concat(Uint8Array.of(0x21), canonical), null, 'NOP before the amount');
  negative('amount-cap-assert-then-drop', 'app', amountCap, concat(canonical, Uint8Array.of(0x45)), null, 'DROP after ASSERT');
  negative('amount-cap-drop-instead-of-assert', 'app', amountCap, concat(canonical.slice(0, canonical.length - 1), Uint8Array.of(0x45)), null, 'the result is dropped');
  const transferCap = { kind: KIND_TRANSFER_CAP, maxAmount: 5_00000000n, recipient: RECIPIENT };
  const nativeCall = (arguments_) => callScript(bytesOf('0xd2a4cff31913016155e38e474a2c06d08be276cf'), 'transfer', 15n, arguments_);
  negative('transfer-cap-native-three-arguments', 'native', transferCap, nativeCall([p, r, 3n]), 4, 'the data argument is missing');
  negative('transfer-cap-native-other-recipient', 'native', transferCap, nativeCall([p, o, 3n, 0n]), 4);
  negative('transfer-cap-native-above-cap', 'native', transferCap, nativeCall([p, r, 5_00000001n, 0n]), 4);
  negative('transfer-cap-native-swapped', 'native', transferCap, nativeCall([r, p, 3n, 0n]), 4, 'the proxy is not the sender');
  negative('transfer-cap-native-null-data', 'native', transferCap, nativeCall([p, r, 3n, 1n]), 4, 'the data argument is not zero');
  negative('transfer-cap-deployed-with-data', 'deployed3', transferCap, nativeCall([p, r, 3n, 0n]), 3, 'three-argument token given four arguments');
  negative('transfer-cap-deployed4-without-data', 'deployed4', transferCap, nativeCall([p, r, 3n]), 4, 'four-argument token given three arguments');

  // ---- seeded random calls through the builder
  const next = rng(CORPUS_SEED);
  const methods = ['spend', 'tip', 'withdraw', 'a1', 'Zz_9'];
  for (let i = 0; i < 240; i++) {
    const kind = 1 + Number(next() % 3n);
    const constraint = kind === KIND_FIXED_DATA
      ? { kind, method: methods[Number(next() % BigInt(methods.length))], ...(next() % 2n ? { data: bytes(next, 1 + Number(next() % 64n)) } : {}) }
      : kind === KIND_AMOUNT_CAP
        ? { kind, method: methods[Number(next() % BigInt(methods.length))], maxAmount: 1n + integer(next, 64) }
        : { kind, maxAmount: 1n + integer(next, 64), recipient: RECIPIENT };
    const native = next() % 2n === 1n;
    const call = kind === KIND_FIXED_DATA ? {} : { amount: 1n + integer(next, 64) % constraint.maxAmount };
    if (kind === KIND_TRANSFER_CAP && native) call.transferArguments = 4;
    const token = kind === KIND_TRANSFER_CAP ? (native ? 'native' : 'deployed3') : 'app';
    const script = tryBuild(constraint, token === 'native' ? '0xd2a4cff31913016155e38e474a2c06d08be276cf' : TARGET, call);
    if (script instanceof Error) throw new Error(`random case ${i} was refused: ${script.message}`);
    add(scriptCase(`random-${String(i).padStart(3, '0')}`, constraint, token === 'native' ? '0xd2a4cff31913016155e38e474a2c06d08be276cf' : TARGET, token, call, script, true));
  }

  const accepted = cases.filter((entry) => entry.accepted).length;
  const corpus = {
    purpose: 'Invocation scripts for scope mode 3 sessions, built by the shared JavaScript builder. The native matcher and the Coq model must reach the stated verdict for every case.',
    seed: CORPUS_SEED,
    counts: { cases: cases.length, accepted, rejected: cases.length - accepted, builderRefusals: refusals.length },
    builderRefusals: refusals,
    cases,
  };
  return corpus;
}

export function serialize(corpus) {
  return `${JSON.stringify(corpus, null, 2)}\n`;
}

export function corpusDigest(corpus) {
  return createHash('sha256').update(serialize(corpus)).digest('hex');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const corpus = generateCorpus();
  const text = serialize(corpus);
  if (process.argv.includes('--write')) {
    writeFileSync(CORPUS_PATH, text);
    process.stdout.write(`wrote ${corpus.counts.cases} cases to ${CORPUS_PATH.pathname}\n`);
  } else if (process.argv.includes('--check')) {
    const current = readFileSync(CORPUS_PATH, 'utf8');
    if (current !== text) {
      process.stderr.write('tests/fixtures/bound-call-corpus.json is stale; run node formal/bound-call-corpus.mjs --write\n');
      process.exit(1);
    }
    process.stdout.write(`bound-call corpus is current (${corpus.counts.cases} cases, sha256 ${corpusDigest(corpus).slice(0, 16)})\n`);
  } else {
    process.stdout.write(`${JSON.stringify(corpus.counts)} sha256 ${corpusDigest(corpus)}\n`);
  }
}
