// Scope mode 3 (BoundCall) checks that run on every change of the shared JavaScript builder:
//   1. the differential corpus is reproducible from its seed,
//   2. the builder refuses the calls a session would reject,
//   3. an independent recognizer written from the protocol text (forward reader, not the builder)
//      reaches the recorded verdict for every corpus script and decodes exactly what was built,
//   4. the constraint encoding is canonical and round-trips through an independent parser.
import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import {
  CALL_KIND_AMOUNT_CAP, CALL_KIND_FIXED_DATA, CALL_KIND_TRANSFER_CAP,
  buildSessionCallScript, encodeCallConstraint, fromDisplayHash160,
} from '../shared/nativeSmartAccount.mjs';
import { CORPUS_PATH, corpusDigest, generateCorpus, serialize } from './bound-call-corpus.mjs';

const CONTRACT_CALL = Uint8Array.of(0x41, 0x62, 0x7d, 0x5b, 0x52);
const text = (bytes) => String.fromCharCode(...bytes);

// ---- a forward reader for the subset of the VM that the template uses. It knows nothing about the builder.
// Every push must be the shortest encoding; anything else makes the script a non-canonical near miss.
function readPush(script, at) {
  const op = script[at];
  if (op >= 0x10 && op <= 0x20) return { value: BigInt(op - 0x10), next: at + 1 };
  // Neo VM integers are little-endian two's complement in the shortest width that holds the value.
  const widths = { 0x00: 1, 0x01: 2, 0x02: 4, 0x03: 8, 0x04: 16, 0x05: 32 };
  if (op in widths) {
    const width = widths[op];
    let value = 0n;
    for (let i = width - 1; i >= 0; i--) value = (value << 8n) | BigInt(script[at + 1 + i]);
    const sign = 1n << BigInt(width * 8 - 1);
    value = value >= sign ? value - (sign << 1n) : value;
    const smaller = 1n << BigInt((width >> 1) * 8 - 1); // the bound of the next shorter PUSHINT
    const fitsShorter = width === 1 ? value >= 0n && value <= 16n : value >= -smaller && value < smaller;
    if (fitsShorter) throw new Error('a shorter push exists');
    return { value, next: at + 1 + width, width };
  }
  // Data (addresses, method names, at most 64 bytes) always uses PUSHDATA1 in the template.
  if (op === 0x0c && script[at + 1] >= 1) return { value: script.subarray(at + 2, at + 2 + script[at + 1]), next: at + 2 + script[at + 1] };
  throw new Error(`opcode ${op} at ${at} is not a push`);
}

// Recognizes `args(reversed pushes) PACK PUSH15 method target SYSCALL Contract.Call ASSERT` and returns the call.
function recognize(script) {
  try {
    let at = 0;
    const pushes = [];
    while (script[at] !== 0xc0) {
      const push = readPush(script, at);
      pushes.push(push.value);
      at = push.next;
    }
    const count = pushes.pop();
    if (count === undefined || typeof count !== 'bigint') return null;
    if (pushes.length !== Number(count)) return null;
    const args = pushes.reverse();
    let flags = readPush(script, at + 1);
    if (typeof flags.value !== 'bigint' || script[at + 1] !== 0x1f) return null; // PUSH15 only
    const method = readPush(script, flags.next);
    if (typeof method.value === 'bigint') return null;
    const target = readPush(script, method.next);
    if (typeof target.value === 'bigint' || target.value.length !== 20) return null;
    if (!CONTRACT_CALL.every((byte, i) => script[target.next + i] === byte)) return null;
    if (script[target.next + 5] !== 0x39 || target.next + 6 !== script.length) return null;
    return { target: target.value, method: text(method.value), args };
  } catch {
    return null; // a read ran off the end of the script
  }
}

// The session rule from the protocol text, applied to a recognized call.
function allowed(call, proxyWire, constraint, transferArguments) {
  if (call === null || call.target.length !== 20) return false;
  const kind = constraint[0];
  const methodLength = constraint[1];
  const method = text(constraint.subarray(2, 2 + methodLength));
  const terms = constraint.subarray(2 + methodLength);
  if (call.method !== method) return false;
  const same = (left, right) => left.length === right.length && left.every((byte, i) => byte === right[i]);
  if (kind === CALL_KIND_FIXED_DATA) {
    const data = terms.subarray(1, 1 + terms[0]);
    const expected = terms[0] === 0 ? [proxyWire] : [proxyWire, data];
    return call.args.length === expected.length && expected.every((item, i) => typeof item !== 'bigint' && same(call.args[i], item));
  }
  const amount = call.args[1];
  if (call.args.length !== 2 || typeof amount !== 'bigint' || typeof call.args[0] === 'bigint' || !same(call.args[0], proxyWire)) return false;
  let cap = 0n;
  for (const byte of terms.subarray(0, 8)) cap = (cap << 8n) | BigInt(byte);
  return amount > 0n && amount <= cap && kind === CALL_KIND_AMOUNT_CAP;
}
function transferAllowed(call, proxyWire, constraint, transferArguments) {
  if (call === null || call.method !== 'transfer') return false;
  const terms = constraint.subarray(10);
  if (constraint[0] !== CALL_KIND_TRANSFER_CAP || terms.length !== 28) return false;
  const same = (left, right) => left.length === right.length && left.every((byte, i) => byte === right[i]);
  const [from, to, amount, data] = call.args;
  if (typeof from === 'bigint' || !same(from, proxyWire)) return false;
  if (typeof to === 'bigint' || !same(to, terms.subarray(8))) return false;
  if (typeof amount !== 'bigint') return false;
  let cap = 0n;
  for (const byte of terms.subarray(0, 8)) cap = (cap << 8n) | BigInt(byte);
  if (!(amount > 0n && amount <= cap)) return false;
  if (transferArguments === 3) return call.args.length === 3;
  return call.args.length === 4 && data === 0n;
}

// ---- an independent parser for the constraint bytes (the wire text in the protocol specification)
function parseConstraint(bytes) {
  if (bytes.length < 2) return null;
  const [kind, methodLength] = bytes;
  if (methodLength < 1 || methodLength > 32 || bytes.length < 2 + methodLength) return null;
  const method = text(bytes.subarray(2, 2 + methodLength));
  if (!/^[A-Za-z][A-Za-z0-9_]*$/.test(method)) return null;
  const terms = bytes.subarray(2 + methodLength);
  const be64 = (at) => {
    let value = 0n;
    for (const byte of terms.subarray(at, at + 8)) value = (value << 8n) | BigInt(byte);
    return value;
  };
  if (kind === CALL_KIND_FIXED_DATA) {
    if (terms.length < 1 || terms[0] > 64 || terms.length !== 1 + terms[0]) return null;
    return { kind, method, ...(terms[0] === 0 ? {} : { data: terms.subarray(1) }) };
  }
  if (kind === CALL_KIND_AMOUNT_CAP) {
    if (terms.length !== 8 || be64(0) === 0n) return null;
    return { kind, method, maxAmount: be64(0) };
  }
  if (kind === CALL_KIND_TRANSFER_CAP) {
    if (terms.length !== 28 || be64(0) === 0n || terms.subarray(8).every((byte) => byte === 0)) return null;
    return { kind, method, maxAmount: be64(0), recipient: '0x' + Buffer.from(terms.subarray(8)).toString('hex') };
  }
  return null;
}

const corpus = generateCorpus();
const recorded = readFileSync(CORPUS_PATH, 'utf8');

test('the differential corpus is reproducible and current', () => {
  assert.equal(serialize(corpus), recorded, 'run node formal/bound-call-corpus.mjs --write');
  const digest = createHash('sha256').update(recorded).digest('hex');
  assert.equal(digest, corpusDigest(corpus));
  assert.equal(corpus.counts.cases, corpus.cases.length);
  assert.equal(corpus.counts.accepted, corpus.cases.filter((entry) => entry.accepted).length);
  assert.ok(corpus.counts.accepted > 200 && corpus.counts.rejected > 30 && corpus.counts.builderRefusals >= 6);
  for (const kind of [CALL_KIND_FIXED_DATA, CALL_KIND_AMOUNT_CAP, CALL_KIND_TRANSFER_CAP]) {
    assert.ok(corpus.cases.some((entry) => Number(entry.constraint.slice(0, 2)) === kind));
  }
  assert.deepEqual(new Set(corpus.cases.map((entry) => entry.token)), new Set(['app', 'native', 'deployed3', 'deployed4']));
  assert.equal(new Set(corpus.cases.map((entry) => entry.name)).size, corpus.cases.length);
});

test('the builder refuses what a session would reject', () => {
  assert.equal(new Set(corpus.builderRefusals.map((entry) => entry.name)).size, corpus.builderRefusals.length);
  for (const { message } of corpus.builderRefusals) assert.match(message, /^SmartAccount: /);
  // Rebuilt directly, so a change to the builder cannot silently turn a refusal into a script.
  const proxy = '0x' + '11'.repeat(20), target = '0x' + '22'.repeat(20);
  const constraint = { kind: CALL_KIND_AMOUNT_CAP, method: 'spend', maxAmount: 1000n };
  for (const call of [{ amount: 0n }, { amount: -5n }, { amount: 1001n }, {}]) {
    assert.throws(() => buildSessionCallScript(proxy, target, encodeCallConstraint(constraint), call), /SmartAccount: call\.amount/);
  }
  assert.throws(() => buildSessionCallScript(proxy, target, encodeCallConstraint({ kind: CALL_KIND_TRANSFER_CAP, maxAmount: 5n, recipient: '0x' + '00'.repeat(20) }), { amount: 1n }), /recipient/);
  assert.throws(() => buildSessionCallScript(proxy, target, encodeCallConstraint({ kind: CALL_KIND_TRANSFER_CAP, maxAmount: 5n, recipient: target }), { amount: 6n }), /exceeds/);
  assert.throws(() => buildSessionCallScript(proxy, target, encodeCallConstraint({ kind: CALL_KIND_TRANSFER_CAP, maxAmount: 5n, recipient: target }), { amount: 1n, transferArguments: 5 }), /transferArguments/);
});

test('the independent recognizer reaches the recorded verdict and decodes what was built', () => {
  let decoded = 0;
  for (const entry of corpus.cases) {
    const script = Uint8Array.from(entry.script.match(/../g).map((pair) => parseInt(pair, 16)));
    const constraint = Uint8Array.from(entry.constraint.match(/../g).map((pair) => parseInt(pair, 16)));
    const proxy = fromDisplayHash160(entry.proxy);
    const call = recognize(script);
    const target = fromDisplayHash160(entry.target);
    const same = (left, right) => left.length === right.length && left.every((byte, i) => byte === right[i]);
    const matchesTarget = call !== null && same(call.target, target);
    const verdict = matchesTarget && (Number(entry.constraint.slice(0, 2)) === CALL_KIND_TRANSFER_CAP
      ? transferAllowed(call, proxy, constraint, entry.transferArguments ?? 3)
      : allowed(call, proxy, constraint));
    assert.equal(verdict, entry.accepted, entry.name);
    if (entry.accepted) {
      decoded++;
      // Exactly the template, so re-encoding the recognized call gives the same bytes.
      const kind = Number(entry.constraint.slice(0, 2));
      const methodLength = Number.parseInt(entry.constraint.slice(2, 4), 16);
      const dataLength = Number.parseInt(entry.constraint.slice(4 + 2 * methodLength, 6 + 2 * methodLength), 16);
      const expected = kind === CALL_KIND_FIXED_DATA ? (dataLength === 0 ? 1 : 2)
        : kind === CALL_KIND_TRANSFER_CAP ? (entry.transferArguments ?? 3) : 2;
      assert.equal(call.args.length, expected, `${entry.name} (${entry.token})`);
    }
  }
  assert.equal(decoded, corpus.counts.accepted);
});

test('the constraint encoding is canonical and round-trips through the independent parser', () => {
  const examples = [
    { kind: CALL_KIND_FIXED_DATA, method: 'spend' },
    { kind: CALL_KIND_FIXED_DATA, method: 'tip', data: Uint8Array.of(7, 1, 0, 255) },
    { kind: CALL_KIND_AMOUNT_CAP, method: 'withdraw', maxAmount: 1n },
    { kind: CALL_KIND_AMOUNT_CAP, method: 'a', maxAmount: (1n << 64n) - 1n },
    { kind: CALL_KIND_TRANSFER_CAP, maxAmount: 50_00000000n, recipient: '0x' + '44'.repeat(20) },
  ];
  for (const example of examples) {
    const bytes = encodeCallConstraint(example);
    const parsed = parseConstraint(bytes);
    assert.ok(parsed, `parses ${bytes.length} bytes`);
    assert.deepEqual({ ...parsed, data: parsed.data ?? undefined }, { ...example, method: example.method ?? 'transfer', data: example.data });
    assert.deepEqual(encodeCallConstraint(parsed), bytes, 're-encoding the parse gives the same bytes');
  }
  // Malformed encodings the native parser rejects as well.
  for (const hex of ['00', '0200', '01ff', '020100', '0301000000000000000000' + '00'.repeat(20), '020261620000000000000000', '0161016200ff', '0100', '04016100']) {
    assert.equal(parseConstraint(Uint8Array.from(hex.match(/../g).map((pair) => parseInt(pair, 16)))), null, hex);
  }
});

test('random calls through the builder decode to the inputs', () => {
  let state = 0x59032026n;
  const next = () => {
    state ^= state << 13n; state ^= state >> 7n; state ^= state << 17n; state &= (1n << 64n) - 1n;
    return state;
  };
  const proxy = '0x' + '11'.repeat(20), target = '0x' + '22'.repeat(20);
  for (let i = 0; i < 400; i++) {
    const kind = 1 + Number(next() % 3n);
    const method = ['spend', 'tip', 'a1', 'Zz_9'][Number(next() % 4n)];
    const constraint = kind === CALL_KIND_FIXED_DATA ? { kind, method }
      : kind === CALL_KIND_AMOUNT_CAP ? { kind, method, maxAmount: 1n + next() }
        : { kind, maxAmount: 1n + next(), recipient: '0x' + '44'.repeat(20) };
    const bytes = encodeCallConstraint(constraint);
    const amount = kind === CALL_KIND_FIXED_DATA ? undefined : 1n + next() % constraint.maxAmount;
    const call = kind === CALL_KIND_FIXED_DATA ? {} : { amount };
    const script = buildSessionCallScript(proxy, target, bytes, call);
    const decoded = recognize(script);
    assert.ok(decoded, `case ${i} is recognized`);
    assert.deepEqual(Buffer.from(decoded.target).toString('hex'), Buffer.from(fromDisplayHash160(target)).toString('hex'));
    assert.equal(decoded.method, kind === CALL_KIND_TRANSFER_CAP ? 'transfer' : method);
    assert.deepEqual(Buffer.from(decoded.args[0]).toString('hex'), Buffer.from(fromDisplayHash160(proxy)).toString('hex'));
    if (amount !== undefined) assert.equal(decoded.args[kind === CALL_KIND_TRANSFER_CAP ? 2 : 1], amount);
  }
});
