// Offline research only. No prefix is reserved and no account state is mutated.
import { Buffer } from 'node:buffer';

const max64 = (1n << 64n) - 1n;
const accountBytes = 20;
const tagEnd = accountBytes + 9;
const keyBytes = tagEnd + 32;
const isU64 = n => typeof n === 'bigint' && n >= 0n && n <= max64;

export function sessionLeaseKey(account, digest, epoch, roster, sessions) {
  if (!(account instanceof Uint8Array) || account.length !== accountBytes) throw new RangeError('invalid account size');
  if (!(digest instanceof Uint8Array) || digest.length !== 32) throw new RangeError('invalid digest size');
  if (![epoch, roster, sessions].every(isU64)) throw new RangeError('counter outside UInt64');
  const sum = epoch + roster + sessions;
  const result = Buffer.alloc(keyBytes);
  result.set(account);
  result[accountBytes] = Number(sum >> 64n);
  result.writeBigUInt64BE(sum & max64, accountBytes + 1);
  result.set(digest, tagEnd);
  return result;
}

function checkKey(key) {
  if (!Buffer.isBuffer(key) || key.length !== keyBytes) throw new RangeError('invalid lease key');
}

// Count the removable prefix of an account-local sorted iterator. Inspect
// at most budget entries. Never materialize the full set or delete a record.
export function markerSweep(rows, current, budget) {
  if (!Number.isSafeInteger(budget) || budget < 1) throw new RangeError('invalid budget');
  checkKey(current);
  let previous;
  let count = 0;
  for (const key of rows) {
    checkKey(key);
    if (!key.subarray(0, accountBytes).equals(current.subarray(0, accountBytes))) throw new Error('unexpected account');
    if (previous && previous.compare(key) >= 0) throw new Error('expected strict key order');
    if (key.compare(current, accountBytes, tagEnd, accountBytes, tagEnd) >= 0) break;
    previous = key;
    if (++count === budget) break;
  }
  return count;
}

function checkClock(value) {
  if (!Number.isInteger(value?.height) || value.height < 0 || value.height > 0xffffffff || !isU64(value.time))
    throw new RangeError('invalid lease clock');
}

// Classifies the two deadlines only. A prediction cannot confirm inclusion.
export function leaseClock(parent, limits, child) {
  checkClock(parent);
  checkClock(limits);
  if (child === undefined) return parent.height >= limits.height || parent.time >= limits.time ? 'expired' : 'pending';
  checkClock(child);
  if (child.height !== parent.height + 1 || child.time <= parent.time) throw new Error('invalid child block');
  return child.height <= limits.height && child.time <= limits.time ? 'within' : 'expired';
}
