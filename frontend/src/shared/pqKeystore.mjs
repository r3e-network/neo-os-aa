// Neo N3 Post-Quantum Key Derivation (neo-pq-seed/v1) and Encrypted Keystore (neo-pq-keystore v1).
// Zero-dependency shared ES module; cryptographic primitives are injected via createPqKeystoreCrypto.

import {
  SCHEMES,
  ORIGIN_SCHEME_ID,
  encodeTaggedPublicKey,
  bytes,
  compareBytes,
  createSchemeRegistry,
  fromDisplayHash160,
  fromHex,
  isPostQuantumScheme,
  nativeUnifiedScript,
  proxyScript,
  schemeProfile,
  toDisplayHash160,
  toHex,
  u32,
  u8,
} from './nativeSmartAccount.mjs';

export const PQ_KEYSTORE_MAGIC = 'neo-pq-keystore';
export const PQ_KEYSTORE_VERSION = 1;
export const NEO_PQ_SEED_LABEL = 'neo-pq-seed/v1';
const ORIGIN_INDEX = 0xffffffff;
const MAX_ORIGIN_PAGE = 64;
export const NEO_PQ_SLH128S_LABEL = 'neo-pq-slh128s/v1';
export const NEO_ADDRESS_VERSION = 0x35;

export const ARGON2ID_PROFILES = Object.freeze({
  desktop: Object.freeze({ m: 2097152, t: 1, p: 4 }),
  mobile: Object.freeze({ m: 65536, t: 3, p: 4 }),
  minimum: Object.freeze({ m: 19456, t: 2, p: 1 }),
});

export const EXPANDED_SECRET_KEY_BYTES = Object.freeze({
  1: 32,
  2: 32,
  3: 348704,
  4: 4032,
  6: 1281,
  7: 64,
});

const BASE58_ALPHABET = '123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz';
const BASE58_MAP = (() => {
  const table = new Int16Array(128).fill(-1);
  for (let i = 0; i < BASE58_ALPHABET.length; i++) {
    table[BASE58_ALPHABET.charCodeAt(i)] = i;
  }
  return table;
})();

const utf8 = new TextEncoder();
const utf8Dec = new TextDecoder('utf-8', { fatal: true, ignoreBOM: true });

const fail = (msg) => { throw new Error(`neo-pq-keystore: ${msg}`); };

const concat = (...parts) => {
  const out = new Uint8Array(parts.reduce((acc, p) => acc + p.length, 0));
  let offset = 0;
  for (const part of parts) {
    out.set(part, offset);
    offset += part.length;
  }
  return out;
};

const be32 = (n, label) => {
  const v = u32(n, label);
  return Uint8Array.of((v >>> 24) & 0xff, (v >>> 16) & 0xff, (v >>> 8) & 0xff, v & 0xff);
};

const FORBIDDEN_PROTO_KEYS = new Set(['__proto__', 'constructor', 'prototype']);

function isPlainObject(value) {
  if (value === null || typeof value !== 'object' || Array.isArray(value)) return false;
  const proto = Object.getPrototypeOf(value);
  return proto === Object.prototype || proto === null;
}

function assertNoForbiddenObjectKeys(value, depth = 0) {
  if (depth > 16) fail('nested metadata depth exceeds limit');
  if (value === null || typeof value !== 'object') return;
  if (Array.isArray(value)) {
    for (const item of value) assertNoForbiddenObjectKeys(item, depth + 1);
    return;
  }
  if (!isPlainObject(value)) fail('non-plain object in keystore JSON');
  for (const key of Object.getOwnPropertyNames(value)) {
    if (FORBIDDEN_PROTO_KEYS.has(key)) fail(`forbidden object key "${key}"`);
    assertNoForbiddenObjectKeys(value[key], depth + 1);
  }
}

function assertExactKeys(obj, allowed, label, optional = new Set()) {
  if (!isPlainObject(obj)) fail(`${label} must be a plain JSON object`);
  for (const key of Object.getOwnPropertyNames(obj)) {
    if (FORBIDDEN_PROTO_KEYS.has(key)) fail(`forbidden key "${key}" in ${label}`);
    if (!allowed.has(key) && !optional.has(key)) fail(`unknown field "${key}" in ${label}`);
  }
  for (const req of allowed) {
    if (!Object.hasOwn(obj, req)) fail(`missing required field "${req}" in ${label}`);
  }
}

function safeJsonParse(jsonStr) {
  let parsed;
  try {
    parsed = JSON.parse(jsonStr, (key, val) => {
      if (FORBIDDEN_PROTO_KEYS.has(key)) fail(`forbidden JSON key "${key}"`);
      return val;
    });
  } catch (err) {
    if (err instanceof Error && err.message.startsWith('neo-pq-keystore:')) throw err;
    fail('invalid JSON in keystore document');
  }
  return parsed;
}

function requireWellFormedString(value, label) {
  if (typeof value !== 'string') fail(`${label} must be a string`);
  if (typeof value.isWellFormed === 'function' && !value.isWellFormed()) {
    fail(`${label} contains lone UTF-16 surrogates`);
  }
  return value;
}

function requireLowerHex(value, byteLen, label) {
  if (typeof value !== 'string' || value.length !== byteLen * 2 || !/^[0-9a-f]+$/.test(value)) {
    fail(`${label} must be ${byteLen * 2} lowercase hex characters`);
  }
  return fromHex(value, byteLen);
}

const BIP39_ENGLISH_WORDS_JOINED = 'abandon ability able about above absent absorb abstract absurd abuse access accident account accuse achieve acid acoustic acquire across act action actor actress actual adapt add addict address adjust admit adult advance advice aerobic affair afford afraid again age agent agree ahead aim air airport aisle alarm album alcohol alert alien all alley allow almost alone alpha already also alter always amateur amazing among amount amused analyst anchor ancient anger angle angry animal ankle announce annual another answer antenna antique anxiety any apart apology appear apple approve april arch arctic area arena argue arm armed armor army around arrange arrest arrive arrow art artefact artist artwork ask aspect assault asset assist assume asthma athlete atom attack attend attitude attract auction audit august aunt author auto autumn average avocado avoid awake aware away awesome awful awkward axis baby bachelor bacon badge bag balance balcony ball bamboo banana banner bar barely bargain barrel base basic basket battle beach bean beauty because become beef before begin behave behind believe below belt bench benefit best betray better between beyond bicycle bid bike bind biology bird birth bitter black blade blame blanket blast bleak bless blind blood blossom blouse blue blur blush board boat body boil bomb bone bonus book boost border boring borrow boss bottom bounce box boy bracket brain brand brass brave bread breeze brick bridge brief bright bring brisk broccoli broken bronze broom brother brown brush bubble buddy budget buffalo build bulb bulk bullet bundle bunker burden burger burst bus business busy butter buyer buzz cabbage cabin cable cactus cage cake call calm camera camp can canal cancel candy cannon canoe canvas canyon capable capital captain car carbon card cargo carpet carry cart case cash casino castle casual cat catalog catch category cattle caught cause caution cave ceiling celery cement census century cereal certain chair chalk champion change chaos chapter charge chase chat cheap check cheese chef cherry chest chicken chief child chimney choice choose chronic chuckle chunk churn cigar cinnamon circle citizen city civil claim clap clarify claw clay clean clerk clever click client cliff climb clinic clip clock clog close cloth cloud clown club clump cluster clutch coach coast coconut code coffee coil coin collect color column combine come comfort comic common company concert conduct confirm congress connect consider control convince cook cool copper copy coral core corn correct cost cotton couch country couple course cousin cover coyote crack cradle craft cram crane crash crater crawl crazy cream credit creek crew cricket crime crisp critic crop cross crouch crowd crucial cruel cruise crumble crunch crush cry crystal cube culture cup cupboard curious current curtain curve cushion custom cute cycle dad damage damp dance danger daring dash daughter dawn day deal debate debris decade december decide decline decorate decrease deer defense define defy degree delay deliver demand demise denial dentist deny depart depend deposit depth deputy derive describe desert design desk despair destroy detail detect develop device devote diagram dial diamond diary dice diesel diet differ digital dignity dilemma dinner dinosaur direct dirt disagree discover disease dish dismiss disorder display distance divert divide divorce dizzy doctor document dog doll dolphin domain donate donkey donor door dose double dove draft dragon drama drastic draw dream dress drift drill drink drip drive drop drum dry duck dumb dune during dust dutch duty dwarf dynamic eager eagle early earn earth easily east easy echo ecology economy edge edit educate effort egg eight either elbow elder electric elegant element elephant elevator elite else embark embody embrace emerge emotion employ empower empty enable enact end endless endorse enemy energy enforce engage engine enhance enjoy enlist enough enrich enroll ensure enter entire entry envelope episode equal equip era erase erode erosion error erupt escape essay essence estate eternal ethics evidence evil evoke evolve exact example excess exchange excite exclude excuse execute exercise exhaust exhibit exile exist exit exotic expand expect expire explain expose express extend extra eye eyebrow fabric face faculty fade faint faith fall false fame family famous fan fancy fantasy farm fashion fat fatal father fatigue fault favorite feature february federal fee feed feel female fence festival fetch fever few fiber fiction field figure file film filter final find fine finger finish fire firm first fiscal fish fit fitness fix flag flame flash flat flavor flee flight flip float flock floor flower fluid flush fly foam focus fog foil fold follow food foot force forest forget fork fortune forum forward fossil foster found fox fragile frame frequent fresh friend fringe frog front frost frown frozen fruit fuel fun funny furnace fury future gadget gain galaxy gallery game gap garage garbage garden garlic garment gas gasp gate gather gauge gaze general genius genre gentle genuine gesture ghost giant gift giggle ginger giraffe girl give glad glance glare glass glide glimpse globe gloom glory glove glow glue goat goddess gold good goose gorilla gospel gossip govern gown grab grace grain grant grape grass gravity great green grid grief grit grocery group grow grunt guard guess guide guilt guitar gun gym habit hair half hammer hamster hand happy harbor hard harsh harvest hat have hawk hazard head health heart heavy hedgehog height hello helmet help hen hero hidden high hill hint hip hire history hobby hockey hold hole holiday hollow home honey hood hope horn horror horse hospital host hotel hour hover hub huge human humble humor hundred hungry hunt hurdle hurry hurt husband hybrid ice icon idea identify idle ignore ill illegal illness image imitate immense immune impact impose improve impulse inch include income increase index indicate indoor industry infant inflict inform inhale inherit initial inject injury inmate inner innocent input inquiry insane insect inside inspire install intact interest into invest invite involve iron island isolate issue item ivory jacket jaguar jar jazz jealous jeans jelly jewel job join joke journey joy judge juice jump jungle junior junk just kangaroo keen keep ketchup key kick kid kidney kind kingdom kiss kit kitchen kite kitten kiwi knee knife knock know lab label labor ladder lady lake lamp language laptop large later latin laugh laundry lava law lawn lawsuit layer lazy leader leaf learn leave lecture left leg legal legend leisure lemon lend length lens leopard lesson letter level liar liberty library license life lift light like limb limit link lion liquid list little live lizard load loan lobster local lock logic lonely long loop lottery loud lounge love loyal lucky luggage lumber lunar lunch luxury lyrics machine mad magic magnet maid mail main major make mammal man manage mandate mango mansion manual maple marble march margin marine market marriage mask mass master match material math matrix matter maximum maze meadow mean measure meat mechanic medal media melody melt member memory mention menu mercy merge merit merry mesh message metal method middle midnight milk million mimic mind minimum minor minute miracle mirror misery miss mistake mix mixed mixture mobile model modify mom moment monitor monkey monster month moon moral more morning mosquito mother motion motor mountain mouse move movie much muffin mule multiply muscle museum mushroom music must mutual myself mystery myth naive name napkin narrow nasty nation nature near neck need negative neglect neither nephew nerve nest net network neutral never news next nice night noble noise nominee noodle normal north nose notable note nothing notice novel now nuclear number nurse nut oak obey object oblige obscure observe obtain obvious occur ocean october odor off offer office often oil okay old olive olympic omit once one onion online only open opera opinion oppose option orange orbit orchard order ordinary organ orient original orphan ostrich other outdoor outer output outside oval oven over own owner oxygen oyster ozone pact paddle page pair palace palm panda panel panic panther paper parade parent park parrot party pass patch path patient patrol pattern pause pave payment peace peanut pear peasant pelican pen penalty pencil people pepper perfect permit person pet phone photo phrase physical piano picnic picture piece pig pigeon pill pilot pink pioneer pipe pistol pitch pizza place planet plastic plate play please pledge pluck plug plunge poem poet point polar pole police pond pony pool popular portion position possible post potato pottery poverty powder power practice praise predict prefer prepare present pretty prevent price pride primary print priority prison private prize problem process produce profit program project promote proof property prosper protect proud provide public pudding pull pulp pulse pumpkin punch pupil puppy purchase purity purpose purse push put puzzle pyramid quality quantum quarter question quick quit quiz quote rabbit raccoon race rack radar radio rail rain raise rally ramp ranch random range rapid rare rate rather raven raw razor ready real reason rebel rebuild recall receive recipe record recycle reduce reflect reform refuse region regret regular reject relax release relief rely remain remember remind remove render renew rent reopen repair repeat replace report require rescue resemble resist resource response result retire retreat return reunion reveal review reward rhythm rib ribbon rice rich ride ridge rifle right rigid ring riot ripple risk ritual rival river road roast robot robust rocket romance roof rookie room rose rotate rough round route royal rubber rude rug rule run runway rural sad saddle sadness safe sail salad salmon salon salt salute same sample sand satisfy satoshi sauce sausage save say scale scan scare scatter scene scheme school science scissors scorpion scout scrap screen script scrub sea search season seat second secret section security seed seek segment select sell seminar senior sense sentence series service session settle setup seven shadow shaft shallow share shed shell sheriff shield shift shine ship shiver shock shoe shoot shop short shoulder shove shrimp shrug shuffle shy sibling sick side siege sight sign silent silk silly silver similar simple since sing siren sister situate six size skate sketch ski skill skin skirt skull slab slam sleep slender slice slide slight slim slogan slot slow slush small smart smile smoke smooth snack snake snap sniff snow soap soccer social sock soda soft solar soldier solid solution solve someone song soon sorry sort soul sound soup source south space spare spatial spawn speak special speed spell spend sphere spice spider spike spin spirit split spoil sponsor spoon sport spot spray spread spring spy square squeeze squirrel stable stadium staff stage stairs stamp stand start state stay steak steel stem step stereo stick still sting stock stomach stone stool story stove strategy street strike strong struggle student stuff stumble style subject submit subway success such sudden suffer sugar suggest suit summer sun sunny sunset super supply supreme sure surface surge surprise surround survey suspect sustain swallow swamp swap swarm swear sweet swift swim swing switch sword symbol symptom syrup system table tackle tag tail talent talk tank tape target task taste tattoo taxi teach team tell ten tenant tennis tent term test text thank that theme then theory there they thing this thought three thrive throw thumb thunder ticket tide tiger tilt timber time tiny tip tired tissue title toast tobacco today toddler toe together toilet token tomato tomorrow tone tongue tonight tool tooth top topic topple torch tornado tortoise toss total tourist toward tower town toy track trade traffic tragic train transfer trap trash travel tray treat tree trend trial tribe trick trigger trim trip trophy trouble truck true truly trumpet trust truth try tube tuition tumble tuna tunnel turkey turn turtle twelve twenty twice twin twist two type typical ugly umbrella unable unaware uncle uncover under undo unfair unfold unhappy uniform unique unit universe unknown unlock until unusual unveil update upgrade uphold upon upper upset urban urge usage use used useful useless usual utility vacant vacuum vague valid valley valve van vanish vapor various vast vault vehicle velvet vendor venture venue verb verify version very vessel veteran viable vibrant vicious victory video view village vintage violin virtual virus visa visit visual vital vivid vocal voice void volcano volume vote voyage wage wagon wait walk wall walnut want warfare warm warrior wash wasp waste water wave way wealth weapon wear weasel weather web wedding weekend weird welcome west wet whale what wheat wheel when where whip whisper wide width wife wild will win window wine wing wink winner winter wire wisdom wise wish witness wolf woman wonder wood wool word work world worry worth wrap wreck wrestle wrist write wrong yard year yellow you young youth zebra zero zone zoo';
let bip39WordList = null;
let bip39WordIndex = null;
function getBip39WordList() {
  if (bip39WordList) return bip39WordList;
  const words = BIP39_ENGLISH_WORDS_JOINED.split(' ');
  if (words.length !== 2048) fail('internal error: BIP39 English wordlist must contain 2048 words');
  bip39WordList = Object.freeze(words);
  return bip39WordList;
}
function getBip39WordIndex() {
  if (bip39WordIndex) return bip39WordIndex;
  const words = getBip39WordList();
  const map = new Map();
  for (let i = 0; i < words.length; i++) map.set(words[i], i);
  bip39WordIndex = map;
  return map;
}

/**
 * Evaluates BIP-39 mnemonic entropy against post-quantum NIST security floors (`nep-pq-key-derivation` §3.1, item 2):
 * flags `< 18` words (`< 192` bits) when deriving Category 3 `ML-DSA-65` (`04`) and recommends `24` words (`256` bits).
 */
export function assessMnemonicEntropy(mnemonic, targetSchemeId = 4, options = {}) {
  requireWellFormedString(mnemonic, 'mnemonic');
  const sid = u8(targetSchemeId, 'targetSchemeId');
  const schemeRegistry = options?.schemes ?? SCHEMES;
  if (sid === 5 || !schemeRegistry[sid]) fail(`prohibited or unknown targetSchemeId ${sid}`);
  const scheme = schemeRegistry[sid];
  const isPq = isPostQuantumScheme(sid, schemeRegistry);
  const norm = mnemonic.normalize('NFKD').trim().replace(/\s+/g, ' ');
  const words = norm.length === 0 ? [] : norm.split(' ');
  if (![12, 15, 18, 21, 24].includes(words.length)) {
    fail(`invalid BIP39 mnemonic word count ${words.length} (expected 12, 15, 18, 21, or 24)`);
  }
  const wordMap = getBip39WordIndex();
  for (let i = 0; i < words.length; i++) {
    if (!wordMap.has(words[i])) fail(`unknown BIP39 English mnemonic word "${words[i]}" at position ${i + 1}`);
  }
  const entropyBits = (words.length * 32) / 3;
  const requiredBits = scheme.classicalSecurityBits ?? (sid === 4 ? 192 : 128);
  const meetsCategoryFloor = entropyBits >= requiredBits;
  let warning = null;
  if (!meetsCategoryFloor) {
    warning = `${words.length}-word mnemonic (${entropyBits}-bit entropy) is below the ${requiredBits}-bit ${sid === 4 ? 'NIST Category 3' : 'NIST classical security'} floor for ${scheme.name}; generate a 24-word (256-bit) mnemonic`;
  } else if (words.length < 24 && isPq) {
    warning = `24-word (256-bit) mnemonics are recommended for new post-quantum accounts (got ${words.length} words / ${entropyBits} bits)`;
  }
  return Object.freeze({
    wordCount: words.length,
    entropyBits,
    targetSchemeId: sid,
    meetsCategoryFloor,
    recommended24Words: words.length === 24,
    warning,
  });
}

function jcsString(str) {
  requireWellFormedString(str, 'JCS string');
  let out = '"';
  for (let i = 0; i < str.length; i++) {
    const code = str.charCodeAt(i);
    if (code === 0x08) out += '\\b';
    else if (code === 0x09) out += '\\t';
    else if (code === 0x0a) out += '\\n';
    else if (code === 0x0c) out += '\\f';
    else if (code === 0x0d) out += '\\r';
    else if (code === 0x22) out += '\\"';
    else if (code === 0x5c) out += '\\\\';
    else if (code < 0x20) out += `\\u${code.toString(16).padStart(4, '0')}`;
    else out += str[i];
  }
  return `${out}"`;
}

function compareUtf16CodeUnits(a, b) {
  const len = Math.min(a.length, b.length);
  for (let i = 0; i < len; i++) {
    const diff = a.charCodeAt(i) - b.charCodeAt(i);
    if (diff !== 0) return diff;
  }
  return a.length - b.length;
}

/** RFC 8785 JSON Canonicalization Scheme (JCS) deterministic serializer. */
export function canonicalizeJcs(value) {
  if (value === null) return 'null';
  if (typeof value === 'boolean') return value ? 'true' : 'false';
  if (typeof value === 'number') {
    if (!Number.isFinite(value)) fail('JCS forbids non-finite numbers');
    return Object.is(value, -0) ? '0' : JSON.stringify(value);
  }
  if (typeof value === 'string') return jcsString(value);
  if (Array.isArray(value)) {
    return `[${value.map((item) => canonicalizeJcs(item)).join(',')}]`;
  }
  if (typeof value === 'object') {
    assertNoForbiddenObjectKeys(value);
    const keys = Object.keys(value)
      .filter((k) => value[k] !== undefined)
      .sort(compareUtf16CodeUnits);
    return `{${keys.map((k) => `${jcsString(k)}:${canonicalizeJcs(value[k])}`).join(',')}}`;
  }
  fail(`unsupported JCS type ${typeof value}`);
}

/** Unpadded RFC 4648 §5 base64url encoder. */
export function base64UrlEncode(data) {
  if (!(data instanceof Uint8Array)) fail('base64UrlEncode expects Uint8Array');
  let binary = '';
  const chunk = 0x8000;
  for (let i = 0; i < data.length; i += chunk) {
    binary += String.fromCharCode(...data.subarray(i, i + chunk));
  }
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

/** Strict unpadded RFC 4648 §5 base64url decoder (rejects padding, standard base64 chars, and non-canonical trailing bits). */
export function base64UrlDecode(text, label = 'base64url', maxEncodedChars = 1_048_576) {
  if (typeof text !== 'string' || text.length === 0 || /[^A-Za-z0-9\-_]/.test(text) || text.length % 4 === 1) {
    fail(`invalid unpadded ${label}`);
  }
  if (maxEncodedChars !== undefined && text.length > maxEncodedChars) {
    fail(`${label} exceeds maximum encoded length of ${maxEncodedChars} chars`);
  }
  const padded = text.replace(/-/g, '+').replace(/_/g, '/') + '='.repeat((4 - (text.length % 4)) % 4);
  let raw;
  try { raw = atob(padded); } catch { fail(`invalid ${label}`); }
  const out = new Uint8Array(raw.length);
  for (let i = 0; i < raw.length; i++) out[i] = raw.charCodeAt(i);
  if (base64UrlEncode(out) !== text) fail(`non-canonical ${label}`);
  return out;
}

/** Rejects compression magic headers (gzip, zlib, zstd) or compression fields before parsing/decryption. */
export function assertNoCompressionMarkers(rawInput) {
  if (rawInput instanceof Uint8Array) {
    if (
      (rawInput.length >= 2 && rawInput[0] === 0x1f && rawInput[1] === 0x8b)
      || (rawInput.length >= 2 && rawInput[0] === 0x78 && [0x01, 0x5e, 0x9c, 0xda].includes(rawInput[1]))
      || (rawInput.length >= 4 && rawInput[0] === 0x28 && rawInput[1] === 0xb5 && rawInput[2] === 0x2f && rawInput[3] === 0xfd)
    ) {
      fail('compressed keystore envelopes are forbidden');
    }
  } else if (rawInput && typeof rawInput === 'object') {
    if (
      'compression' in rawInput
      || 'compressed' in rawInput
      || (isPlainObject(rawInput.payload) && ('compression' in rawInput.payload || 'compressed' in rawInput.payload))
    ) {
      fail('compression markers in neo-pq-keystore are forbidden');
    }
  }
}

/** Enforces REQ-SA-WALLET-001 prohibition on encoding or importing PQ keys/seeds via NEP-2 6P strings. */
export function assertNotNep2ForPq(candidate, schemeId, options = {}) {
  const schemeRegistry = options?.schemes ?? SCHEMES;
  if (schemeId !== undefined) {
    const sid = u8(schemeId, 'schemeId');
    if (sid === 5 || !schemeRegistry[sid]) fail(`prohibited or unknown schemeId ${sid}`);
    if (isPostQuantumScheme(sid, schemeRegistry) && typeof candidate === 'string' && /^6P[1-9A-HJ-NP-Za-km-z]{56}$/.test(candidate)) {
      fail(`scheme ${sid} keys or seeds MUST NOT use NEP-2 6P payloads`);
    }
  }
  if (typeof candidate === 'string' && /^6P[1-9A-HJ-NP-Za-km-z]{56}$/.test(candidate)) {
    fail('NEP-2 6P payloads are forbidden in neo-pq-keystore');
  }
}

/**
 * Validates Argon2id parameters against RFC 9106 profiles:
 * - RFC 9106 high-memory desktop floor: m >= 2,097,152 KiB, t >= 1, p >= 4
 * - General minimum floor: m >= 19,456 KiB, t >= 2, p >= 1
 */
export function validateArgon2idParams(params) {
  if (!params || typeof params !== 'object') fail('missing Argon2id params');
  const { m, t, p } = params;
  if (!Number.isSafeInteger(m) || !Number.isSafeInteger(t) || !Number.isSafeInteger(p)) {
    fail('Argon2id params m, t, p must be safe integers');
  }
  if (m > 16777216 || t > 64 || p < 1 || p > 64) {
    fail('Argon2id params exceed supported safety bounds');
  }
  const meetsDesktopRfc9106 = m >= 2097152 && t >= 1 && p >= 4;
  const meetsMinimumFloor = m >= 19456 && t >= 2 && p >= 1;
  if (!meetsDesktopRfc9106 && !meetsMinimumFloor) {
    fail(`Argon2id params (m=${m}, t=${t}, p=${p}) are below minimum security floor (upgrade required)`);
  }
  return { m, t, p };
}

/** Canonical AAD: UTF8("neo-pq-keystore") || U8(version) || U8(schemeId) || JCS({"m":m,"p":p,"t":t}) || UTF8(addressHint). */
export function buildKeystoreAad({ version = PQ_KEYSTORE_VERSION, schemeId, params, addressHint }) {
  const ver = u8(version, 'version');
  const sid = u8(schemeId, 'schemeId');
  const cleanParams = validateArgon2idParams(params);
  requireWellFormedString(addressHint, 'addressHint');
  return concat(
    utf8.encode(PQ_KEYSTORE_MAGIC),
    Uint8Array.of(ver, sid),
    utf8.encode(canonicalizeJcs({ m: cleanParams.m, p: cleanParams.p, t: cleanParams.t })),
    utf8.encode(addressHint),
  );
}

const ALLOWED_TOP_KEYS = new Set([
  'magic', 'version', 'schemeId', 'kdf', 'cipher', 'payload', 'addressHint', 'meta',
]);
const ALLOWED_KDF_KEYS = new Set(['alg', 'params', 'salt']);
const ALLOWED_PARAMS_KEYS = new Set(['m', 't', 'p']);
const ALLOWED_CIPHER_KEYS = new Set(['alg', 'nonce']);
const ALLOWED_PAYLOAD_DATA_KEYS = new Set(['mode', 'data']);
const ALLOWED_PAYLOAD_REF_KEYS = new Set(['mode', 'uri', 'sha256']);

export function validateKeystoreHeader(record, options = {}) {
  const schemeRegistry = options?.schemes ?? SCHEMES;
  assertNoCompressionMarkers(record);
  assertExactKeys(record, ALLOWED_TOP_KEYS, 'keystore document');
  if (record.magic !== PQ_KEYSTORE_MAGIC) fail('invalid magic');
  if (record.version !== PQ_KEYSTORE_VERSION) fail(`unsupported version ${record.version}`);
  const schemeId = u8(record.schemeId, 'schemeId');
  if (schemeId === 5 || !schemeRegistry[schemeId] || schemeRegistry[schemeId].keyBytes === null) {
    fail(`schemeId ${schemeId} is prohibited, unbacked, or unknown`);
  }
  requireWellFormedString(record.addressHint, 'addressHint');
  assertNoForbiddenObjectKeys(record.meta);
  if (!isPlainObject(record.meta)) {
    fail('meta must be a plain object');
  }

  const isWatchOnly = record.kdf === null && record.cipher === null && record.payload === null;
  if (isWatchOnly) {
    if (typeof record.meta.publicKey !== 'string') {
      fail('watch-only record requires meta.publicKey');
    }
    if (record.addressHint.length === 0) {
      fail('watch-only record requires non-empty addressHint');
    }
    return { schemeId, isWatchOnly: true };
  }
  if (record.kdf === null || record.cipher === null || record.payload === null) {
    fail('kdf, cipher, and payload must either all be null (watch-only) or all be objects');
  }

  assertExactKeys(record.kdf, ALLOWED_KDF_KEYS, 'kdf');
  if (record.kdf.alg !== 'argon2id') fail(`unsupported kdf.alg ${record.kdf.alg}`);
  assertExactKeys(record.kdf.params, ALLOWED_PARAMS_KEYS, 'kdf.params');
  const params = validateArgon2idParams(record.kdf.params);
  const salt = base64UrlDecode(record.kdf.salt, 'kdf.salt', 22);
  if (salt.length !== 16) fail('kdf.salt must decode to 16 bytes');

  assertExactKeys(record.cipher, ALLOWED_CIPHER_KEYS, 'cipher');
  if (record.cipher.alg !== 'AES-256-GCM') fail(`unsupported cipher.alg ${record.cipher.alg}`);
  const nonce = base64UrlDecode(record.cipher.nonce, 'cipher.nonce', 16);
  if (nonce.length !== 12) fail('cipher.nonce must decode to 12 bytes');

  if (!isPlainObject(record.payload)) fail('payload must be a plain JSON object');
  const mode = record.payload.mode;
  if (mode !== 'seed' && mode !== 'sk' && mode !== 'ref') {
    fail(`unsupported payload.mode "${mode}"`);
  }
  if (schemeId === 6 && mode === 'seed') {
    fail('Falcon-padded-512 (scheme 06) forbids seed-mode persistence; use sk or ref mode');
  }
  if (mode === 'ref') {
    assertExactKeys(record.payload, ALLOWED_PAYLOAD_REF_KEYS, 'payload');
    if (typeof record.payload.uri !== 'string' || record.payload.uri.length === 0) {
      fail('ref-mode payload requires non-empty uri');
    }
    requireLowerHex(record.payload.sha256, 32, 'payload.sha256');
  } else {
    assertExactKeys(record.payload, ALLOWED_PAYLOAD_DATA_KEYS, 'payload');
    const ciphertextAndTag = base64UrlDecode(record.payload.data, 'payload.data', 1_048_576);
    if (ciphertextAndTag.length < 16 + 32) {
      fail('payload.data ciphertext is shorter than minimum 32-byte secret + 16-byte GCM tag');
    }
  }
  return { schemeId, isWatchOnly: false, params, salt, nonce, mode };
}

/** Validates a NEP-6 account entry embedding `extra.pqKeystore` per nep-pq-wallet §2. */
function sha256Sync(bytes) {
  const K = new Uint32Array([
    0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
    0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
    0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
    0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
    0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
    0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
    0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
    0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2,
  ]);
  const H = new Uint32Array([
    0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a,
    0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19,
  ]);
  const bitLen = BigInt(bytes.length) * 8n;
  const paddedLen = Math.ceil((bytes.length + 9) / 64) * 64;
  const padded = new Uint8Array(paddedLen);
  padded.set(bytes);
  padded[bytes.length] = 0x80;
  const view = new DataView(padded.buffer);
  view.setUint32(paddedLen - 8, Number((bitLen >> 32n) & 0xffffffffn), false);
  view.setUint32(paddedLen - 4, Number(bitLen & 0xffffffffn), false);
  const w = new Uint32Array(64);
  const rotr = (x, n) => (x >>> n) | (x << (32 - n));
  for (let i = 0; i < paddedLen; i += 64) {
    for (let t = 0; t < 16; t++) w[t] = view.getUint32(i + t * 4, false);
    for (let t = 16; t < 64; t++) {
      const s0 = rotr(w[t - 15], 7) ^ rotr(w[t - 15], 18) ^ (w[t - 15] >>> 3);
      const s1 = rotr(w[t - 2], 17) ^ rotr(w[t - 2], 19) ^ (w[t - 2] >>> 10);
      w[t] = (w[t - 16] + s0 + w[t - 7] + s1) >>> 0;
    }
    let [a, b, c, d, e, f, g, h] = H;
    for (let t = 0; t < 64; t++) {
      const S1 = rotr(e, 6) ^ rotr(e, 11) ^ rotr(e, 25);
      const ch = (e & f) ^ (~e & g);
      const temp1 = (h + S1 + ch + K[t] + w[t]) >>> 0;
      const S0 = rotr(a, 2) ^ rotr(a, 13) ^ rotr(a, 22);
      const maj = (a & b) ^ (a & c) ^ (b & c);
      const temp2 = (S0 + maj) >>> 0;
      h = g; g = f; f = e; e = (d + temp1) >>> 0;
      d = c; c = b; b = a; a = (temp1 + temp2) >>> 0;
    }
    H[0] = (H[0] + a) >>> 0; H[1] = (H[1] + b) >>> 0; H[2] = (H[2] + c) >>> 0; H[3] = (H[3] + d) >>> 0;
    H[4] = (H[4] + e) >>> 0; H[5] = (H[5] + f) >>> 0; H[6] = (H[6] + g) >>> 0; H[7] = (H[7] + h) >>> 0;
  }
  const out = new Uint8Array(32);
  const outView = new DataView(out.buffer);
  for (let i = 0; i < 8; i++) outView.setUint32(i * 4, H[i], false);
  return out;
}

function verifyNeoN3Base58Check(address, sha256Fn = sha256Sync) {
  if (typeof address !== 'string' || !/^N[1-9A-HJ-NP-Za-km-z]{33}$/.test(address)) {
    fail('NEP-6 account.address must be a valid Neo N3 Base58Check address starting with N');
  }
  let num = 0n;
  for (let i = 0; i < address.length; i++) {
    const code = address.charCodeAt(i);
    const digit = code < 128 ? BASE58_MAP[code] : -1;
    if (digit < 0) fail('invalid Base58 character in Neo N3 address');
    num = num * 58n + BigInt(digit);
  }
  const bytes = new Uint8Array(25);
  for (let i = 24; i >= 0; i--) {
    bytes[i] = Number(num & 0xffn);
    num >>= 8n;
  }
  if (num !== 0n || bytes[0] !== 0x35) {
    fail('NEP-6 account.address must decode to Neo N3 version byte 0x35');
  }
  const payload = bytes.slice(0, 21);
  const hash1 = Uint8Array.from(sha256Fn(payload));
  const hash2 = Uint8Array.from(sha256Fn(hash1));
  for (let i = 0; i < 4; i++) {
    if (bytes[21 + i] !== hash2[i]) fail('NEP-6 account.address Base58Check checksum mismatch');
  }
}

export function validateNep6PqAccountEntry(entry, options = {}) {
  const schemeRegistry = options?.schemes ?? SCHEMES;
  if (!isPlainObject(entry)) fail('NEP-6 account entry must be a plain object');
  assertNoForbiddenObjectKeys(entry);
  if (!isPlainObject(entry.extra)) fail('NEP-6 entry missing extra object');
  const ks = entry.extra.pqKeystore;
  if (!ks) fail('NEP-6 entry missing extra.pqKeystore');
  const { schemeId } = validateKeystoreHeader(ks, { schemes: schemeRegistry });
  if (entry.extra.scheme !== schemeId) {
    fail('NEP-6 extra.scheme must equal extra.pqKeystore.schemeId');
  }
  const isPq = isPostQuantumScheme(schemeId, schemeRegistry);
  if (isPq && entry.key != null) {
    fail('NEP-6 accounts[].key MUST be null or omitted for post-quantum accounts');
  }
  if (Object.hasOwn(entry.extra, 'curve') && isPq) {
    fail('NEP-6 extra.curve MUST NOT be set on post-quantum accounts');
  }
  verifyNeoN3Base58Check(entry.address, options.sha256 || sha256Sync);
  if (typeof ks.addressHint !== 'string' || ks.addressHint.length === 0 || entry.address !== ks.addressHint) {
    fail('NEP-6 account.address must match a non-empty extra.pqKeystore.addressHint');
  }
  return true;
}

export function createPqKeystoreCrypto({
  sha256,
  ripemd160,
  shake256,
  pbkdf2Sha512,
  argon2id,
  aesGcmEncrypt,
  aesGcmDecrypt,
  schemes: customSchemes,
}) {
  if (typeof sha256 !== 'function' || typeof ripemd160 !== 'function' || typeof shake256 !== 'function') {
    fail('createPqKeystoreCrypto requires sha256, ripemd160, and shake256');
  }
  const schemeRegistry = customSchemes ? createSchemeRegistry(customSchemes) : SCHEMES;
  const hash256 = (data) => Uint8Array.from(sha256(data));
  const hash160 = (data) => Uint8Array.from(ripemd160(hash256(data)));

  const subtle = globalThis.crypto?.subtle;
  const encryptGcm = aesGcmEncrypt ?? (async (key32, nonce12, plaintext, aad) => {
    if (!subtle) fail('WebCrypto subtle or aesGcmEncrypt adapter required');
    const cryptoKey = await subtle.importKey('raw', key32, { name: 'AES-GCM' }, false, ['encrypt']);
    const out = await subtle.encrypt({ name: 'AES-GCM', iv: nonce12, additionalData: aad, tagLength: 128 }, cryptoKey, plaintext);
    return new Uint8Array(out);
  });
  const decryptGcm = aesGcmDecrypt ?? (async (key32, nonce12, ciphertextAndTag, aad) => {
    if (!subtle) fail('WebCrypto subtle or aesGcmDecrypt adapter required');
    const cryptoKey = await subtle.importKey('raw', key32, { name: 'AES-GCM' }, false, ['decrypt']);
    let out;
    try {
      out = await subtle.decrypt({ name: 'AES-GCM', iv: nonce12, additionalData: aad, tagLength: 128 }, cryptoKey, ciphertextAndTag);
    } catch {
      fail('AES-256-GCM authentication failed (wrong password or tampered header/ciphertext)');
    }
    return new Uint8Array(out);
  });

  /** Encodes a 20-byte Neo N3 wire-order UInt160 script hash into Base58Check(0x35 || wire20). */
  const toNeoAddress = (wire20) => {
    const payload = concat(Uint8Array.of(NEO_ADDRESS_VERSION), bytes(wire20, 20, 'scriptHashWire20'));
    const checksum = hash256(hash256(payload)).subarray(0, 4);
    const raw = concat(payload, checksum);
    let num = 0n;
    for (const byte of raw) num = (num << 8n) | BigInt(byte);
    let chars = '';
    while (num > 0n) {
      chars = BASE58_ALPHABET[Number(num % 58n)] + chars;
      num /= 58n;
    }
    for (const byte of raw) {
      if (byte === 0) chars = `1${chars}`;
      else break;
    }
    return chars;
  };

  /** Decodes and verifies a Neo N3 Base58Check(0x35 || wire20) address into 20-byte wire-order UInt160. */
  const fromNeoAddress = (address) => {
    if (typeof address !== 'string' || address.length < 25 || address.length > 36) {
      fail('invalid Neo N3 Base58Check address length');
    }
    let num = 0n;
    let leadingOnes = 0;
    for (let i = 0; i < address.length; i++) {
      const code = address.charCodeAt(i);
      const digit = code < 128 ? BASE58_MAP[code] : -1;
      if (digit < 0) fail('invalid Base58 character in Neo N3 address');
      if (i === leadingOnes && digit === 0) leadingOnes++;
      num = num * 58n + BigInt(digit);
    }
    const tail = [];
    while (num > 0n) {
      tail.push(Number(num & 0xffn));
      num >>= 8n;
    }
    tail.reverse();
    const raw = new Uint8Array(leadingOnes + tail.length);
    raw.set(tail, leadingOnes);
    if (raw.length !== 25 || raw[0] !== NEO_ADDRESS_VERSION) {
      fail('Neo N3 address must decode to 25 bytes with version 0x35');
    }
    const payload = raw.subarray(0, 21);
    const expectedChecksum = hash256(hash256(payload)).subarray(0, 4);
    if (compareBytes(raw.subarray(21, 25), expectedChecksum) !== 0) {
      fail('Neo N3 Base58Check checksum mismatch');
    }
    return Uint8Array.from(raw.subarray(1, 21));
  };

  /** Encodes 16/20/24/28/32-byte CSPRNG entropy (defaulting to 32 bytes / 24 words) into a canonical BIP-39 English mnemonic. */
  const entropyToMnemonic = (entropyBytes) => {
    const ent = entropyBytes === undefined ? randomBytesOrFail(32, 'entropyBytes') : entropyBytes;
    if (!(ent instanceof Uint8Array) || ![16, 20, 24, 28, 32].includes(ent.length)) {
      fail('entropyBytes must be a Uint8Array of 16, 20, 24, 28, or 32 bytes');
    }
    if (entropyBytes === undefined && !ent.some(Boolean)) {
      fail('CSPRNG returned all-zero entropy');
    }
    const checksumBits = ent.length / 4;
    const checksumByte = hash256(ent)[0] >>> (8 - checksumBits);
    const wordsList = getBip39WordList();
    const outWords = [];
    let bitAcc = 0;
    let bitCount = 0;
    for (let i = 0; i < ent.length; i++) {
      bitAcc = (bitAcc << 8) | ent[i];
      bitCount += 8;
      if (bitCount >= 11) {
        bitCount -= 11;
        outWords.push(wordsList[(bitAcc >> bitCount) & 0x7ff]);
      }
    }
    bitAcc = (bitAcc << checksumBits) | checksumByte;
    bitCount += checksumBits;
    if (bitCount !== 11) fail('internal error: BIP39 bit accumulator misalignment');
    outWords.push(wordsList[bitAcc & 0x7ff]);
    return outWords.join(' ');
  };

  /** BIP39 rootSeed = PBKDF2-HMAC-SHA512(NFKD(mnemonic), "mnemonic" + NFKD(passphrase), 2048, 64) with strict 2,048-word & SHA-256 checksum validation. */
  const mnemonicToRootSeed = (mnemonic, passphrase = '') => {
    requireWellFormedString(mnemonic, 'mnemonic');
    requireWellFormedString(passphrase, 'passphrase');
    if (typeof pbkdf2Sha512 !== 'function') fail('pbkdf2Sha512 adapter is required');
    const normMnemonic = mnemonic.normalize('NFKD').trim().replace(/\s+/g, ' ');
    const words = normMnemonic.length === 0 ? [] : normMnemonic.split(' ');
    if (![12, 15, 18, 21, 24].includes(words.length)) {
      fail(`invalid BIP39 mnemonic word count ${words.length} (expected 12, 15, 18, 21, or 24)`);
    }
    const wordMap = getBip39WordIndex();
    const totalBits = words.length * 11;
    const checksumBits = words.length / 3;
    const entropyBits = totalBits - checksumBits;
    const entropy = new Uint8Array(entropyBits / 8);
    let bitAcc = 0;
    let bitCount = 0;
    let bytePos = 0;
    for (let i = 0; i < words.length; i++) {
      const idx = wordMap.get(words[i]);
      if (idx === undefined) fail(`unknown BIP39 English mnemonic word "${words[i]}" at position ${i + 1}`);
      bitAcc = (bitAcc << 11) | idx;
      bitCount += 11;
      while (bitCount >= 8 && bytePos < entropy.length) {
        bitCount -= 8;
        entropy[bytePos++] = (bitAcc >> bitCount) & 0xff;
      }
    }
    const actualChecksum = bitAcc & ((1 << checksumBits) - 1);
    const expectedChecksum = hash256(entropy)[0] >>> (8 - checksumBits);
    entropy.fill(0);
    if (actualChecksum !== expectedChecksum) {
      fail('BIP39 mnemonic SHA-256 checksum mismatch');
    }
    const mnemonicBytes = utf8.encode(normMnemonic);
    const salt = utf8.encode(`mnemonic${passphrase.normalize('NFKD')}`);
    try {
      const out = Uint8Array.from(pbkdf2Sha512(mnemonicBytes, salt, 2048, 64));
      return bytes(out, 64, 'rootSeed');
    } finally {
      mnemonicBytes.fill(0);
      salt.fill(0);
    }
  };

  /**
   * Flat 88-byte domain-separated SHAKE256 derivation (neo-pq-seed/v1):
   * SHAKE256(U8(14) || "neo-pq-seed/v1" || U8(schemeId) || U32BE(account) || U32BE(index) || rootSeed(64 B), 32 B).
   */
  const derivePqSeedXi = (rootSeed64, schemeId, account = 0, index = 0, options = {}) => {
    const root = bytes(rootSeed64, 64, 'rootSeed');
    const sid = u8(schemeId, 'schemeId');
    const activeRegistry = options?.schemes ?? schemeRegistry;
    if (sid === 5 || !isPostQuantumScheme(sid, activeRegistry)) {
      fail(`neo-pq-seed/v1 supports only PQ schemes; rejected schemeId ${sid}`);
    }
    const labelBytes = utf8.encode(NEO_PQ_SEED_LABEL);
    const preimage = concat(
      Uint8Array.of(labelBytes.length),
      labelBytes,
      Uint8Array.of(sid),
      be32(account, 'account'),
      be32(index, 'index'),
      root,
    );
    try {
      if (preimage.length !== 88 || preimage[0] !== 0x0e) {
        fail('internal error: neo-pq-seed/v1 preimage must be 88 bytes');
      }
      return bytes(Uint8Array.from(shake256(preimage, 32)), 32, 'xi');
    } finally {
      preimage.fill(0);
    }
  };

  /**
   * Deterministic 32-byte xi -> 48-byte FIPS 205 (SK.seed || SK.prf || PK.seed) expansion for SLH-DSA-SHA2-128s-pure:
   * SHAKE256(U8(17) || "neo-pq-slh128s/v1" || xi(32 B), 48 B).
   */
  const expandSlhDsa128sSeed = (xi32) => {
    const xi = bytes(xi32, 32, 'xi');
    const labelBytes = utf8.encode(NEO_PQ_SLH128S_LABEL);
    const preimage = concat(Uint8Array.of(labelBytes.length), labelBytes, xi);
    try {
      return bytes(Uint8Array.from(shake256(preimage, 48)), 48, 'slhDsaSeed48');
    } finally {
      preimage.fill(0);
    }
  };

  const verifyKeystoreAddressBinding = (record, options = {}) => {
    const activeRegistry = options?.schemes ?? schemeRegistry;
    const { schemeId } = validateKeystoreHeader(record, { schemes: activeRegistry });
    const scheme = schemeProfile(schemeId, activeRegistry);
    if (record.addressHint !== '') {
      fromNeoAddress(record.addressHint);
    }
    const meta = record.meta;
    const hasAccountId = meta.accountId !== undefined && meta.accountId !== null;
    if (hasAccountId) {
      if (typeof meta.publicKey !== 'string' || typeof meta.keyHash !== 'string' || typeof meta.accountId !== 'string') {
        fail('Track B SmartAccount keystore meta requires publicKey, keyHash, and 0x-prefixed accountId');
      }
    }
    let metaKh = null;
    if (meta.keyHash !== undefined && meta.keyHash !== null) {
      metaKh = requireLowerHex(meta.keyHash, 32, 'meta.keyHash');
    }
    if (meta.publicKey !== undefined && meta.publicKey !== null) {
      const pk = requireLowerHex(meta.publicKey, scheme.keyBytes, 'meta.publicKey');
      const computedKh = hash256(concat(Uint8Array.of(schemeId), pk));
      if (metaKh !== null && compareBytes(computedKh, metaKh) !== 0) {
        fail('meta.keyHash does not match SHA256(U8(schemeId) || meta.publicKey)');
      }
      if (hasAccountId) {
        if (!/^0x[0-9a-f]{40}$/.test(meta.accountId)) {
          fail('meta.accountId must be a 0x-prefixed 40-char lowercase hex Hash160');
        }
        const accWire = fromDisplayHash160(meta.accountId);
        if (!accWire.some(Boolean)) fail('meta.accountId cannot be zero');
        const expectedAddr = toNeoAddress(hash160(proxyScript(accWire)));
        if (record.addressHint !== '' && record.addressHint !== expectedAddr) {
          fail(`Track B addressHint "${record.addressHint}" does not match proxyScript address "${expectedAddr}"`);
        }
      } else if (record.addressHint !== '') {
        const expectedTrackA = toNeoAddress(hash160(nativeUnifiedScript(computedKh)));
        if (record.addressHint !== expectedTrackA) {
          fail(`Track A addressHint "${record.addressHint}" does not match unified witness address "${expectedTrackA}"`);
        }
      }
    }
    return true;
  };

  const deriveWrappingKey = (password, salt16, params) => {
    requireWellFormedString(password, 'password');
    if (password.length === 0) fail('password must be non-empty');
    if (typeof argon2id !== 'function') fail('argon2id adapter is required');
    const cleanParams = validateArgon2idParams(params);
    const pwBytes = utf8.encode(password.normalize('NFKC'));
    try {
      return bytes(
        Uint8Array.from(argon2id(pwBytes, bytes(salt16, 16, 'salt'), cleanParams)),
        32,
        'argon2idKey',
      );
    } finally {
      pwBytes.fill(0);
    }
  };

  const validatePlaintextLength = (schemeId, mode, plaintext, options = {}) => {
    if (!(plaintext instanceof Uint8Array)) fail('secretBytes must be Uint8Array');
    const activeRegistry = options?.schemes ?? schemeRegistry;
    if (mode === 'seed') {
      if (schemeId === 6) fail('Falcon-padded-512 (scheme 06) forbids seed-mode backups');
      if (plaintext.length !== 32) fail(`seed-mode secret must be 32 bytes (got ${plaintext.length})`);
      return;
    }
    if (mode === 'sk') {
      const expected = activeRegistry[schemeId]?.secretKeyBytes ?? EXPANDED_SECRET_KEY_BYTES[schemeId];
      const allowSlh48 = schemeId === 7 && plaintext.length === 48;
      if (expected !== undefined) {
        if (plaintext.length !== expected && !allowSlh48) {
          fail(`sk-mode secret for scheme ${schemeId} must be ${expected} bytes (got ${plaintext.length})`);
        }
      } else if (plaintext.length < 32) {
        fail(`sk-mode secret for scheme ${schemeId} must be at least 32 bytes (got ${plaintext.length})`);
      }
    }
  };

  const randomBytesOrFail = (len, label) => {
    const getRandom = globalThis.crypto?.getRandomValues;
    if (typeof getRandom !== 'function') fail(`${label} is required when global WebCrypto CSPRNG is unavailable`);
    const buf = new Uint8Array(len);
    getRandom.call(globalThis.crypto, buf);
    return buf;
  };

  const encryptPqKeystore = async ({
    schemeId,
    mode,
    secretBytes,
    password,
    salt16,
    nonce12,
    params = ARGON2ID_PROFILES.mobile,
    addressHint = '',
    meta = {},
    schemes: callSchemes,
  }) => {
    const sid = u8(schemeId, 'schemeId');
    const activeRegistry = callSchemes ?? schemeRegistry;
    if (sid === 5 || !activeRegistry[sid] || activeRegistry[sid].keyBytes === null) {
      fail(`schemeId ${sid} is prohibited, unbacked, or unknown`);
    }
    if (mode !== 'seed' && mode !== 'sk') fail('encryptPqKeystore mode must be "seed" or "sk"');
    validatePlaintextLength(sid, mode, secretBytes, { schemes: activeRegistry });
    assertNoForbiddenObjectKeys(meta);
    const cleanParams = validateArgon2idParams(params);
    const salt = salt16 === undefined ? randomBytesOrFail(16, 'salt16') : bytes(salt16, 16, 'salt16');
    const nonce = nonce12 === undefined ? randomBytesOrFail(12, 'nonce12') : bytes(nonce12, 12, 'nonce12');
    if (!salt.some(Boolean)) fail('salt16 must not be all-zero');
    if (!nonce.some(Boolean)) fail('nonce12 must not be all-zero');
    const key32 = deriveWrappingKey(password, salt, cleanParams);
    let ciphertextAndTag;
    try {
      const aad = buildKeystoreAad({ version: PQ_KEYSTORE_VERSION, schemeId: sid, params: cleanParams, addressHint });
      ciphertextAndTag = await encryptGcm(key32, nonce, secretBytes, aad);
    } finally {
      key32.fill(0);
    }
    const record = {
      magic: PQ_KEYSTORE_MAGIC,
      version: PQ_KEYSTORE_VERSION,
      schemeId: sid,
      kdf: { alg: 'argon2id', params: { m: cleanParams.m, t: cleanParams.t, p: cleanParams.p }, salt: base64UrlEncode(salt) },
      cipher: { alg: 'AES-256-GCM', nonce: base64UrlEncode(nonce) },
      payload: { mode, data: base64UrlEncode(ciphertextAndTag) },
      addressHint,
      meta: { ...meta },
    };
    verifyKeystoreAddressBinding(record, { schemes: activeRegistry });
    return record;
  };

  const createRefPqKeystore = ({ innerSkRecord, uri, meta, schemes: callSchemes }) => {
    const activeRegistry = callSchemes ?? schemeRegistry;
    const info = validateKeystoreHeader(innerSkRecord, { schemes: activeRegistry });
    if (info.isWatchOnly || info.mode !== 'sk') {
      fail('createRefPqKeystore requires an encrypted sk-mode inner neo-pq-keystore v1 record');
    }
    verifyKeystoreAddressBinding(innerSkRecord, { schemes: activeRegistry });
    if (typeof uri !== 'string' || uri.length === 0) fail('ref-mode uri must be a non-empty string');
    const jcsBytes = utf8.encode(canonicalizeJcs(innerSkRecord));
    const digestHex = toHex(hash256(jcsBytes));
    const innerMeta = innerSkRecord.meta && typeof innerSkRecord.meta === 'object' ? innerSkRecord.meta : {};
    const pinnedMeta = meta ? { ...structuredClone(innerMeta), ...meta } : structuredClone(innerMeta);
    for (const identityField of ['publicKey', 'keyHash', 'accountId']) {
      if (meta && meta[identityField] !== undefined && meta[identityField] !== innerMeta[identityField]) {
        fail(`ref-mode meta.${identityField} must match inner sk record`);
      }
      if (innerMeta[identityField] !== undefined) {
        pinnedMeta[identityField] = innerMeta[identityField];
      }
    }
    const record = {
      magic: PQ_KEYSTORE_MAGIC,
      version: PQ_KEYSTORE_VERSION,
      schemeId: innerSkRecord.schemeId,
      kdf: structuredClone(innerSkRecord.kdf),
      cipher: structuredClone(innerSkRecord.cipher),
      payload: { mode: 'ref', uri, sha256: digestHex },
      addressHint: innerSkRecord.addressHint,
      meta: pinnedMeta,
    };
    verifyKeystoreAddressBinding(record, { schemes: activeRegistry });
    return record;
  };

  const createWatchOnlyPqKeystore = ({ schemeId, addressHint, meta, schemes: callSchemes }) => {
    const activeRegistry = callSchemes ?? schemeRegistry;
    const record = {
      magic: PQ_KEYSTORE_MAGIC,
      version: PQ_KEYSTORE_VERSION,
      schemeId: u8(schemeId, 'schemeId'),
      kdf: null,
      cipher: null,
      payload: null,
      addressHint,
      meta: { ...meta },
    };
    verifyKeystoreAddressBinding(record, { schemes: activeRegistry });
    return record;
  };

  const decryptPqKeystore = async (recordOrJson, password, options = {}) => {
    const activeRegistry = options?.schemes ?? schemeRegistry;
    assertNoCompressionMarkers(recordOrJson);
    assertNotNep2ForPq(recordOrJson, undefined, { schemes: activeRegistry });
    let record = recordOrJson;
    if (recordOrJson instanceof Uint8Array) {
      record = safeJsonParse(utf8Dec.decode(recordOrJson));
    } else if (typeof recordOrJson === 'string') {
      record = safeJsonParse(recordOrJson);
    }
    const header = validateKeystoreHeader(record, { schemes: activeRegistry });
    verifyKeystoreAddressBinding(record, { schemes: activeRegistry });
    if (header.isWatchOnly) {
      return {
        schemeId: header.schemeId,
        mode: 'watch-only',
        secretBytes: null,
        addressHint: record.addressHint,
        meta: structuredClone(record.meta),
      };
    }

    let targetRecord = record;
    let activeHeader = header;
    if (header.mode === 'ref') {
      const resolved = typeof options.resolveRef === 'function'
        ? await options.resolveRef(record.payload.uri)
        : options.referencedRecord;
      if (!resolved) fail('ref-mode record requires options.referencedRecord or options.resolveRef');
      assertNoCompressionMarkers(resolved);
      const innerObj = typeof resolved === 'string'
        ? safeJsonParse(resolved)
        : resolved instanceof Uint8Array
          ? safeJsonParse(utf8Dec.decode(resolved))
          : resolved;
      const innerHeader = validateKeystoreHeader(innerObj, { schemes: activeRegistry });
      if (innerHeader.isWatchOnly || innerHeader.mode !== 'sk') {
        fail('referenced inner record must use payload.mode === "sk"');
      }
      const actualShaHex = toHex(hash256(utf8.encode(canonicalizeJcs(innerObj))));
      if (actualShaHex !== record.payload.sha256) {
        fail('ref-mode payload.sha256 mismatch against referenced inner sk record');
      }
      const outerMeta = record.meta && typeof record.meta === 'object' ? record.meta : {};
      const innerMeta = innerObj.meta && typeof innerObj.meta === 'object' ? innerObj.meta : {};
      if (
        innerObj.schemeId !== record.schemeId
        || innerObj.addressHint !== record.addressHint
        || canonicalizeJcs(innerObj.kdf) !== canonicalizeJcs(record.kdf)
        || canonicalizeJcs(innerObj.cipher) !== canonicalizeJcs(record.cipher)
        || (outerMeta.publicKey ?? null) !== (innerMeta.publicKey ?? null)
        || (outerMeta.keyHash ?? null) !== (innerMeta.keyHash ?? null)
        || (outerMeta.accountId ?? null) !== (innerMeta.accountId ?? null)
      ) {
        fail('ref-mode outer headers or meta identity do not match inner sk record');
      }
      verifyKeystoreAddressBinding(innerObj, { schemes: activeRegistry });
      targetRecord = innerObj;
      activeHeader = innerHeader;
    }

    const key32 = deriveWrappingKey(password, activeHeader.salt, activeHeader.params);
    let secretBytes = null;
    try {
      const aad = buildKeystoreAad({
        version: targetRecord.version,
        schemeId: activeHeader.schemeId,
        params: activeHeader.params,
        addressHint: targetRecord.addressHint,
      });
      const ciphertextAndTag = base64UrlDecode(targetRecord.payload.data, 'payload.data');
      secretBytes = await decryptGcm(key32, activeHeader.nonce, ciphertextAndTag, aad);
      validatePlaintextLength(activeHeader.schemeId, activeHeader.mode, secretBytes, { schemes: activeRegistry });
    } catch (err) {
      if (secretBytes) secretBytes.fill(0);
      throw err;
    } finally {
      key32.fill(0);
    }
    return {
      schemeId: activeHeader.schemeId,
      mode: header.mode,
      secretBytes,
      addressHint: record.addressHint,
      meta: structuredClone(record.meta),
    };
  };

  const verifyNep6PqAccountEntry = (entry, options = {}) => {
    const activeRegistry = options?.schemes ?? schemeRegistry;
    validateNep6PqAccountEntry(entry, { schemes: activeRegistry });
    fromNeoAddress(entry.address);
    verifyKeystoreAddressBinding(entry.extra.pqKeystore, { schemes: activeRegistry });
    return true;
  };

  // Fixed historical origin coordinates never depend on today's signing key.
  const deriveAccountIdentity = (rootSeed64, publicKeyFromSeed, account = 0) => {
    const seed = derivePqSeedXi(rootSeed64, ORIGIN_SCHEME_ID, account, ORIGIN_INDEX);
    try {
      const taggedPublicKey = encodeTaggedPublicKey(ORIGIN_SCHEME_ID, publicKeyFromSeed(seed));
      const keyHash = hash256(taggedPublicKey);
      const accountId = keyHash.slice(0, 20);
      const receivingAddress = hash160(proxyScript(accountId));
      return Object.freeze({
        profile: 'neo-sa-origin/v1', account, accountId, receivingAddress, keyHash, taggedPublicKey,
      });
    } finally {
      seed.fill(0);
    }
  };

  // O(count) local key generations, one account query per slot. Never send
  // the root, child seed, derivation coordinates or public key to the RPC.
  const findAccountIdentities = async (chain, rootSeed64, publicKeyFromSeed, { startAccount = 0, count = 4 } = {}) => {
    u32(startAccount, 'startAccount');
    if (!Number.isInteger(count) || count < 1 || count > MAX_ORIGIN_PAGE) fail('invalid identity scan count');
    u32(startAccount + count - 1, 'last account');
    const found = [];
    for (let i = 0; i < count; i++) {
      const identity = deriveAccountIdentity(rootSeed64, publicKeyFromSeed, startAccount + i);
      const state = await chain.getAccount(identity.accountId);
      if (state?.exists === false) continue;
      if (state?.exists !== true) fail('account state unavailable');
      const address = await chain.getAccountAddress(identity.accountId);
      if (compareBytes(identity.receivingAddress, address)) fail('identity proxy address mismatch');
      found.push(identity);
    }
    return found;
  };

  return Object.freeze({
    deriveAccountIdentity,
    findAccountIdentities,
    toNeoAddress,
    fromNeoAddress,
    entropyToMnemonic,
    mnemonicToRootSeed,
    derivePqSeedXi,
    expandSlhDsa128sSeed,
    verifyKeystoreAddressBinding,
    validateNep6PqAccountEntry: verifyNep6PqAccountEntry,
    encryptPqKeystore,
    createRefPqKeystore,
    createWatchOnlyPqKeystore,
    decryptPqKeystore,
    toDisplayAccountId: toDisplayHash160,
  });
}
