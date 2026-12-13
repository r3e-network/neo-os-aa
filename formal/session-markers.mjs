// Single-account research trace. All fee quantities are chargeable bytes
// under native Write, including the contract ID once per new storage key.
const maxStamp = 3n * ((1n << 64n) - 1n);
const header = 10n;
const suffix = 31n;
const single = 4n + 1n + 20n + 32n + header;
const rewrite = length => (length + 3n) / 4n;

export function markerTrace(steps, capacity = 4) {
  if (!Array.isArray(steps) || !Number.isInteger(capacity) || capacity < 1 || capacity > 5)
    throw new RangeError('expected a trace and capacity 1..5');
  const plain = { retained: 0n, billed: 0n };
  const group = { retained: 0n, billed: 0n };
  const markers = new Map();
  const heads = new Map();
  const overflow = new Map();
  let previous = 0n;
  let accepted = 0;
  for (const step of steps) {
    const { generation, digest } = step ?? {};
    if (typeof generation !== 'bigint' || generation < previous || generation > maxStamp)
      throw new RangeError('expected a monotone session generation');
    if (!(digest instanceof Uint8Array) || digest.length !== 32)
      throw new RangeError('expected a 32-byte digest');
    previous = generation;
    const hash = Buffer.from(digest).toString('hex');
    const prefix = digest[0];
    const tail = hash.slice(2);
    const head = heads.get(prefix);
    const occupied = overflow.has(hash) ? overflow.get(hash) === generation
      : head?.generation === generation && head.tails.has(tail);
    if (occupied !== (markers.get(hash) === generation)) throw new Error('marker decisions disagree');
    if (occupied) continue;

    accepted++;
    const known = markers.has(hash);
    plain.retained += known ? 0n : single;
    plain.billed += known ? rewrite(header) : single;
    markers.set(hash, generation);

    if (overflow.has(hash)) {
      overflow.set(hash, generation);
      group.billed += rewrite(header);
    } else if (!head || head.generation !== generation) {
      // A new head with one suffix is as large as one ungrouped row.
      group.retained += head ? -BigInt(head.tails.size - 1) * suffix : single;
      group.billed += head ? rewrite(header + suffix) : single;
      heads.set(prefix, { generation, tails: new Set([tail]) });
    } else if (head.tails.size < capacity) {
      group.retained += suffix;
      group.billed += rewrite(header + BigInt(head.tails.size) * suffix) + suffix;
      head.tails.add(tail);
    } else {
      overflow.set(hash, generation);
      group.retained += single;
      group.billed += single;
    }
  }
  return { accepted, plain, group, primary: heads.size, spills: overflow.size };
}
