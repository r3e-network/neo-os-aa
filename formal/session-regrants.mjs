// Offline storage model for one account and one initially unregistered key.
// Successful regrants only. Does not simulate the authority or generate a transaction.
import { readFileSync } from 'node:fs';
import { estimateSessionStorage, schemeProfile } from '../shared/nativeSmartAccount.mjs';
import { stampTrace } from './session-stamps.mjs';

const day = 86_400_000;
const ceiling = 365 * day;
const recordKey = 1n + 4n + 20n + 32n;
const recordAndIndex = 2n * (4n + recordKey + 8n);

export function compareRegrants(schemeId, { storagePrice, maxTTL }, grants) {
  if (!Array.isArray(grants) || !grants.length) throw new RangeError('expected at least one grant');
  if (!Number.isSafeInteger(maxTTL) || maxTTL < 1 || maxTTL > ceiling)
    throw new RangeError('invalid temporary storage policy');
  const scheme = schemeProfile(schemeId);
  if (scheme.launchStatus !== 'Active') throw new RangeError('expected a launch-active scheme');
  const fresh = estimateSessionStorage(schemeId, storagePrice).grant;
  const repeat = estimateSessionStorage(schemeId, storagePrice, { registered: true, priorSlot: 'staleSession' }).grant;
  const price = BigInt(storagePrice);
  const payload = 33n + 1n + BigInt(scheme.keyBytes);
  const digest = new Uint8Array(32); // One symbolic hash across the entire trace.
  let previousTime = 0;
  let deadline = -1;
  let overwrites = 0;
  let payloadFee = 0n;
  const markers = stampTrace(grants.map(step => {
    const { generation, atMs, durationMs } = step ?? {};
    if (!Number.isSafeInteger(atMs) || atMs < previousTime ||
        !Number.isSafeInteger(durationMs) || durationMs < 1 || durationMs > maxTTL ||
        !Number.isSafeInteger(atMs + durationMs)) throw new RangeError('invalid grant time or duration');
    // TemporaryStorage.Put reprices from now, even when the new deadline is earlier.
    const visible = atMs <= deadline;
    if (visible) overwrites++;
    const units = visible ? (payload + 3n) / 4n : recordKey + payload;
    const base = units * price;
    const scaled = base * BigInt(durationMs) / BigInt(ceiling);
    payloadFee += scaled < base / 10n ? base / 10n : scaled;
    previousTime = atMs;
    deadline = atMs + durationMs;
    return { generation, digest };
  }));
  if (markers.accepted !== grants.length) throw new RangeError('same-generation regrant');
  const markerFee = markers.billed * price;
  return {
    v1Fee: fresh.feeDatoshi + repeat.feeDatoshi * BigInt(grants.length - 1),
    v1Bytes: fresh.retainedBytes,
    markerFee, payloadFee, candidateFee: markerFee + payloadFee, overwrites,
    beforeCleanupBytes: markers.retained + recordAndIndex + payload,
    afterCleanupBytes: markers.retained,
  };
}

if (import.meta.main) {
  const source = new URL('../docs/engineering/NEO-EXPRESS-TEMPORARY.json', import.meta.url);
  const { storagePrice, maxTTL } = JSON.parse(readFileSync(source, 'utf8'));
  const policy = { storagePrice, maxTTL };
  const samples = (scheme, gap, counts) => Object.fromEntries(counts.map(n => {
    const grants = Array.from({ length: n }, (_, i) => ({
      generation: BigInt(i + 1), atMs: i * (day + gap), durationMs: day,
    }));
    return [n, compareRegrants(scheme, policy, grants)];
  }));
  const report = {
    model: 'Storage only, datoshi. ML-DSA-65 unless labeled. Keys are grant counts.',
    policy, durationMs: day, afterDeadlineGapMs: 1,
    atDeadline: samples(4, 0, [1, 52, 53, 365]),
    afterDeadline: samples(4, 1, [1, 10, 11, 365]),
    p256AfterDeadline: samples(1, 1, [1, 365]),
  };
  process.stdout.write(JSON.stringify(report, (_, v) => typeof v === 'bigint' ? String(v) : v, 2) + '\n');
}
