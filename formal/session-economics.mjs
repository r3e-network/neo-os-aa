// Offline comparison only. No candidate record is sent to a node.
import {
  buildSingleProof, estimateProxyWitnessFee, estimateRegisterKeyFee, estimateSessionStorage,
  estimateUnifiedWitnessFee, nativeUnifiedInvocation, nativeUnifiedScript, proxyScript,
  schemeProfile, smartAccountInvocation,
} from '../shared/nativeSmartAccount.mjs';

function checkSlots(slots, full) {
  if (!Number.isInteger(slots) || slots < 1 || slots > 0xffffffff ||
      !Number.isInteger(full) || full < 0 || full > slots) throw new RangeError('invalid slot counts');
}

// One distinct, initially unregistered public key, shared by K account slots.
// 'full' counts physical values, including expired rows never rewritten.
export function footprint(schemeId, storagePrice, slots, full) {
  checkSlots(slots, full);
  const price = BigInt(storagePrice);
  const grant = estimateSessionStorage(schemeId, storagePrice, { registered: true });
  const registration = estimateRegisterKeyFee(schemeId, storagePrice);
  const count = BigInt(slots);
  const released = count - BigInt(full);
  const payload = BigInt(1 + schemeProfile(schemeId).keyBytes);
  const alreadyRegisteredBytes = BigInt(full) * grant.grant.retainedBytes + released * grant.revokeEach.retainedBytes;
  const writes = count * grant.grant.feeDatoshi + released * grant.revokeEach.feeDatoshi;
  const globalBytes = alreadyRegisteredBytes + registration / price;
  return {
    alreadyRegisteredBytes, globalBytes,
    localBytes: alreadyRegisteredBytes + BigInt(full) * payload,
    compactGlobalBytes: globalBytes - count * (3n * 8n - 9n),
    globalWriteFee: writes + registration,
    localWriteFee: writes + count * payload * price,
  };
}

// A Neo transaction bounds both witness fields well below the 64-bit VarInt tier.
function varBytes(script) {
  const n = script.length;
  return BigInt(n + (n < 0xfd ? 1 : n <= 0xffff ? 3 : 5));
}

export function dailyWitness(schemeId, execFeeFactor) {
  const scheme = schemeProfile(schemeId);
  if (scheme.launchStatus !== 'Active') throw new RangeError('expected a launch-active scheme');
  // Only field widths are measured. No signing, key derivation or verification.
  const signature = new Uint8Array(scheme.signatureBytes);
  const ordinary = nativeUnifiedInvocation(schemeId, new Uint8Array(scheme.keyBytes), signature);
  const proxy = smartAccountInvocation(buildSingleProof(signature, schemeId));
  return {
    ordinaryBytes: varBytes(ordinary) + varBytes(nativeUnifiedScript(new Uint8Array(32))),
    proxyBytes: varBytes(proxy) + varBytes(proxyScript(new Uint8Array(20).fill(1))),
    ordinaryFee: estimateUnifiedWitnessFee(scheme.verificationCpuUnits, execFeeFactor, schemeId),
    proxyFee: estimateProxyWitnessFee(scheme.verificationCpuUnits, execFeeFactor),
  };
}

// Native TemporaryStorage prices lifetimes against the policy ceiling,
// independently of the much shorter maximum currently allowed by a chain.
const ttlCeiling = 365 * 86_400_000;
export function leaseFootprint(schemeId, { storagePrice, maxTTL }, durationMs, issued, pending) {
  checkSlots(issued, pending);
  if (!Number.isSafeInteger(maxTTL) || maxTTL < 1 || maxTTL > ttlCeiling)
    throw new RangeError('invalid or disabled maxTTL');
  if (!Number.isSafeInteger(durationMs) || durationMs < 1 || durationMs > maxTTL)
    throw new RangeError('duration outside chain policy');
  const scheme = schemeProfile(schemeId);
  if (scheme.launchStatus !== 'Active') throw new RangeError('expected a launch-active scheme');
  const normal = estimateSessionStorage(schemeId, storagePrice, { registered: true });
  const active = normal.grant.retainedBytes;
  const marker = normal.revokeEach.retainedBytes;
  const tagged = BigInt(1 + scheme.keyBytes);
  const logicalKey = 20n + 32n;
  const generationBytes = 9n;
  function layout(permanent, payload, extraKeyBytes = 0n) {
    const pricedKey = 1n + 4n + logicalKey + extraKeyBytes;
    const physicalKey = 4n + pricedKey;
    const deadline = 8n;
    const metadata = 2n * (physicalKey + deadline);
    const base = (pricedKey + payload) * BigInt(storagePrice);
    const scaled = base * BigInt(durationMs) / BigInt(ttlCeiling);
    const temporaryFee = scaled < base / 10n ? base / 10n : scaled;
    return {
      retainedBytes: BigInt(issued) * permanent + BigInt(pending) * (metadata + payload),
      storageFee: BigInt(issued) * (permanent * BigInt(storagePrice) + temporaryFee),
      temporaryFee, // Per write, before any application or network costs.
    };
  }
  const combinedPayload = tagged + active - marker;
  return {
    keyOnly: layout(active, tagged),
    combined: layout(marker, combinedPayload),
    compact: layout(marker - 3n * 8n + generationBytes, combinedPayload),
    // No stale-marker deletions assumed. One empty record per distinct key.
    indexed: layout(4n + 1n + logicalKey + generationBytes, combinedPayload, generationBytes),
  };
}

// In the one-year study, each exact partition ends in a batch of 1..32.
// Store only its minimizing last choice. No extrapolation beyond the quote table.
export function sweepPlan(count, costs) {
  if (!Number.isInteger(count) || count < 0 || count > 365) throw new RangeError('expected 0..365 keys');
  if (!Array.isArray(costs) || costs.length !== 32) throw new RangeError('expected 32 batch prices');
  for (const cost of costs)
    if (typeof cost !== 'bigint' || cost <= 0n) throw new RangeError('expected positive datoshi');
  const best = [0n];
  const last = [];
  for (let n = 1; n <= count; n++) {
    for (let size = 1; size <= Math.min(n, costs.length); size++) {
      const fee = best[n - size] + costs[size - 1];
      if (size === 1 || fee < best[n]) {
        best[n] = fee;
        last[n] = size;
      }
    }
  }
  const sizes = [];
  for (let n = count; n; n -= last[n]) sizes.push(last[n]);
  return { fee: best[count], sizes };
}
