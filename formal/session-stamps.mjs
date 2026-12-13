// Research only. The marker type is counted but has no assigned wire value.
const maxStamp = 3n * ((1n << 64n) - 1n);
const keyBytes = 4n + 1n + 20n + 32n;
const typeBytes = 1n;

export function encodeStamp(value) {
  if (typeof value !== 'bigint' || value < 0n || value > maxStamp)
    throw new RangeError('stamp outside the sum of three UInt64 counters');
  const bytes = [];
  do {
    bytes.push(Number(value & 255n));
    value >>= 8n;
  } while (value);
  return Buffer.from(bytes.reverse());
}

export function decodeStamp(bytes) {
  if (!(bytes instanceof Uint8Array) || !bytes.length || bytes.length > 9 || (bytes.length > 1 && !bytes[0]))
    throw new RangeError('expected a minimal unsigned generation');
  let value = 0n;
  for (const byte of bytes) value = (value << 8n) | BigInt(byte);
  if (value > maxStamp) throw new RangeError('generation exceeds the counter sum');
  return value;
}

// One account and a single history. O(steps) expected time, O(distinct digests) space.
export function stampTrace(steps) {
  if (!Array.isArray(steps)) throw new RangeError('expected an array of marker writes');
  const rows = new Map();
  let previous = 0n;
  let accepted = 0;
  let billed = 0n;
  let retained = 0n;
  let peakReuse = 0n;
  for (const step of steps) {
    const { generation, digest } = step ?? {};
    const encoded = encodeStamp(generation);
    if (generation < previous) throw new RangeError('expected a monotone generation');
    previous = generation;
    if (!(digest instanceof Uint8Array) || digest.length !== 32) throw new RangeError('expected a 32-byte digest');
    const hash = Buffer.from(digest).toString('hex');
    const old = rows.get(hash);
    if (old && decodeStamp(old) === generation) continue;
    if (old) {
      const growth = BigInt(encoded.length - old.length);
      const charge = (typeBytes + BigInt(old.length) + 3n) / 4n + growth;
      retained += growth;
      billed += charge;
      if (charge > peakReuse) peakReuse = charge;
    } else {
      const size = keyBytes + typeBytes + BigInt(encoded.length);
      retained += size;
      billed += size;
    }
    rows.set(hash, encoded);
    accepted++;
  }
  return { accepted, retained, billed, peakReuse };
}
