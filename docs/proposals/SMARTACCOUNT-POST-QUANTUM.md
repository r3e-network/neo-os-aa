# SmartAccount post-quantum scheme

> **Status (2026-11-30): design, nothing implemented.** No module, script template or
> core change named here exists in this repository yet. The ratios under
> "Facts about complexity" were taken with the local probe
> (`.work/pq-gas-probe` in the workspace root, outside this repository) against the
> core build that this branch pins. The design was audited on 2026-11-30 against the
> live core and module sources; every limit and module behavior quoted below
> was read from that code.
> Added later on 2026-12-04: no prices at the protocol-design stage. Every GAS figure and
> pricing rule is removed, the conclusions they supported are restated as complexity arguments,
> and "Gas budget" becomes "Complexity".
> Added later on 2026-12-04: the primary family becomes UOV-Is-pkc (the consensus algorithm), ML-DSA-65 the backup
> family, both primitives entering the core in the same hardfork; a native public-key registry is added (keys on chain,
> scripts reference the key hash); the witness capacity is left unchanged and SLH-DSA is no longer registered.
> Added 2026-12-04: the "Assessment" section (registering a post-quantum key in the SA and letting the SA verify:
> feasible or not, whether `CheckWitness` needs a change, who keeps an address, which algorithm for users);
> "Comparison with Bitcoin and Ethereum" rewritten as a cross-chain comparison dated that day; work-list items 13-15.
> Decided 2026-12-04 (four items): the registry lives in `CryptoLib`, no separate native contract; the hardfork is named
> `HF_PostQuantum`, is opt-in, and is shared with stage 3 of the consensus roadmap; the exit path for UOV-Is-pkc not being
> standardized is in "Risk and exit path"; the relation between the rekey registry and a custody address is settled
> (work-list item 16, specified in section 3.8 of the rekey registry specification).
> Audited again on 2026-12-04 (evening) against the core sources, correcting this note and every product built from it:/n> the gap between `MaxStorageValueSize` and a UOV-Is-pkc public key is 1,041 bytes ("41" had dropped the "1,0"); a module
> slot keeps a 32-byte key hash, the 33-byte object being the slot record; two sentences of "Assessment" still put
> `schemeId` in the blob; the hybrid roster names one of two threshold-eligible P-256 modules; the rekey boundary for
> consensus addresses is drawn by scope, not by a registration rule (the rekey specification and the reference
> implementation have no such rule); `registerPqKey` declares the call flags its event needs.

## Terms

The words that have to be kept apart before reading this design; everything else follows SA-SPEC and
SA-MODULE-PROTOCOL.

| Term | Meaning |
|---|---|
| `schemeId` | The algorithm identifier, 1 byte. `0x01` = UOV-Is-pkc, `0x02` = ML-DSA-65; `0x00` and `0x03`–`0xFF` are invalid. It is an attribute of the **key**, not of the entry point: the same key carries the same identifier whether it is used for consensus, custody, a guardian or a validator slot. It is a **separate namespace from `NamedCurveHash` and from the curve identifier used in wallet key formats, and the two MUST NOT be interchanged**: `0x01`/`0x02` here select a post-quantum algorithm, 22/23 there select an ECDSA curve |
| `keyHash` | `SHA-256(U8(schemeId) ‖ publicKey)`, 32 bytes. Scripts and slots carry only this, never the key |
| Public-key registry | The table in `CryptoLib` storage that holds public keys by `keyHash`: key `0x01 ‖ keyHash`, value `U8(schemeId) ‖ publicKey`. Append-only, anyone may register |
| blob v1 | The module-defined encoding of the operation signature field (operation field 11): `keyIndex(1) ‖ signature(n)`. The core treats it as opaque bytes. The scheme is not in the blob: the module reads `schemeId` from the slot record it looks up by `keyIndex` |
| `keyIndex` | The slot of a key inside a validator instance, 0–15 |
| PQ signature script | One **verification script** per key (not a deployed contract). It embeds the `keyHash`, builds the signed message itself and calls `pqVerifyByKeyHash`; the address is the hash of this script |
| Validator-only account | An account whose custody is a PQ signature script. `IsSignatureContract` is false, the built-in route (validator 0) refuses it, and every operation takes a validator route |
| Mandatory validator | Action 7 `[7, validatorId, true]` makes one validator instance the account's only route. With it set, neither the built-in route nor any other standalone route applies |
| Hybrid policy | A threshold policy whose roster is `[MultiSigValidator(P-256), PQValidator]`; a `P256Validator` instance fills the P-256 seat equally, both modules being threshold-eligible. Quorum 2 = AND (both signatures), quorum 1 = OR (either) |
| Rekey registry | The `ContractManagement` record that says "this address's witness is decided by a target instead". **Not the same thing as the public-key registry**: it changes who decides, and it does not apply to consensus addresses; the public-key registry only supplies key bytes |

## Goal and threat model

Shor's algorithm breaks every signature that depends on elliptic-curve or finite-field
discrete log: the P-256 custody signature, Neo's `CheckSig`, the dBFT validator
multisig. Hash-based objects are not broken, only weakened by Grover's algorithm
(a 256-bit hash keeps 128 bits of preimage resistance; the 160-bit address keeps 80).

The scheme protects the four places where SA authenticates a principal:

| Principal | Today | Authentication path | Quantum-safe after this scheme |
|---|---|---|---|
| User operation | P-256 signature, built-in route (validator 0) | `Helper.IsSignatureContract` | PQ validator module (algorithm-agnostic route) |
| Custody witness | P-256 key | `CheckWitness` on any script hash | PQ signature script |
| Governance proposer | custody | `CheckWitness` on custody | PQ signature script |
| Recovery guardian | P-256 key | `CheckWitness` quorum | one PQ signature script per guardian |

Every post-quantum signature in this scheme signs a SHA-256 digest (the operation
digest, the member digest or the transaction hash), so forgery by collision is
bounded by SHA-256 collision resistance (NIST category 2), whatever the family.

**Consensus and accounts are one account system, not two designs.** There is a single address
scheme on chain, one public-key registry, one set of `schemeId` values and one batch of verify
primitives: a validator is one kind of account in that system, a consensus signature is one of its
uses, and a user transaction signature is another. This note covers the account side (modules,
scripts, migration); the protocol and core side (committee cache, candidate registration, header
verification looking up `keyHash`) is section 11.1 of the consensus roadmap. A key registered once
can be used at either entry point.

Out of scope: state and transaction hashing (already hash-based), the BLS12-381 native contract
(not post-quantum, unused by SA).

**The registry's state-bloat boundary.** The registry is append-only and anyone may register, so it is an open
state-write surface: every UOV-Is-pkc public key occupies about 66 KB of state permanently. Three existing
rules bound it, and no new mechanism is needed. A transaction is capped at
`Transaction.MaxTransactionSize` = 102,400 bytes and one key is 66,576 bytes, so one transaction registers at
most one key. Registration pays the storage price per byte (`engine.StoragePrice`, fixed by the core at
release together with the other native methods), so growth is paid for rather than free. An entry that cannot
be deleted only affects addresses that already reference it, and an entry an attacker writes is referenced by
no account, so it changes no decision. The implementation should price `registerPqKey` per byte and must not
give it a flat price independent of the key length, or registration becomes a cheap state-write channel.

## Facts about complexity

**Pricing is out of scope for this design.** The execution fee factor, the price of each primitive, the verification
budget shared by a transaction's witnesses (`Helper.MaxVerificationGas`) and the storage price are platform
parameters: they are set and adjusted together with the implementation. The protocol design constrains only the
**complexity** of each operation, meaning the number of verifications, the number of hash calls and the bytes
transmitted or stored, and that is all this note states. Byte limits (witness scripts, signature field, transaction
size) are consensus rules, not prices.

| Item | Value | Consequence |
|---|---|---|
| `CryptoLib.sha256` on 32 bytes, called from NeoVM, against `System.Crypto.CheckSig` (P-256) | one hash call is about two P-256 verifications (measured ratio) | hashing in a contract is on the same order of work as verifying |
| `Helper.MaxVerificationGas` | one budget shared by all witnesses of a transaction | platform parameter; the design does not depend on its value |
| `Witness.MaxInvocationScript`, `Witness.MaxVerificationScript` | 1024 bytes each | the 3309-byte ML-DSA-65 signature does not fit the invocation script; the 96-byte UOV-Is-pkc signature does, so the witness capacity needs no change |
| `ApplicationEngine.MaxStorageValueSize` | 65,535 bytes | 1,041 bytes short of a UOV-Is-pkc public key: a contract cannot store the key in one value, so keys live in the native contract's storage (the key registry) |
| `Transaction.MaxTransactionSize` | 102400 bytes | the largest transaction a node handles is unchanged |
| Network fee per byte, storage price | platform parameters | out of scope; the byte counts are under "Complexity" |

A hash-based signature needs at least 500 hash calls even with the shortest practical Winternitz parameter (67 chains
of 16, plus the Merkle path). At the ratio above that is about a thousand P-256 verifications for one check, each one a
syscall across the contract boundary. Pure-NeoVM ML-DSA is equally infeasible (each Keccak permutation is thousands of
hash calls). Two conclusions follow. First, post-quantum verification must be a native primitive: a price can be
adjusted, that complexity cannot. Second, the primitive alone protects only the validator route: every custody,
guardian and authority check in SA is a `CheckWitness`, which runs the witness script. This design does not widen the
witness; it makes the witness carry the signature only: the public key goes into the layer-0 key registry, the
verification script references the key hash (108 bytes) and the invocation script carries the 96-byte UOV-Is-pkc
signature, both far below the current 1024-byte limit. A hash-based module remains technically
installable today through the validator route (its signatures are verified under the Application trigger, not bound by
the witness script length), but every check is at least 500 hash calls, which is acceptable only as a temporary
emergency bridge, not as the design.

## Layer 0 - platform changes (core, hardfork-gated)

The core is ours to change. Two changes ship under one hardfork flag, `HF_PostQuantum`, in **the same hardfork and the
same account system as stages 2 and 3 of the consensus roadmap**: both sides need the same primitives and the same
registry, so node operators do not upgrade twice for the account side. The flag is **opt-in**, like `HF_SmartAccountV1` and
`HF_ImplicitBlockWitness`: without a configured height it does not activate, and it may sit between two configured
hardforks; if a later mandatory hardfork depends on it, the existing rule forbids skipping it. Both changes are
written up as a NEP draft,
[nep-cryptolib-post-quantum.mediawiki](nep-cryptolib-post-quantum.mediawiki).
The witness capacity does not change (see "Facts about complexity").

**Native primitives.** In Neo N3 the native syscall surface for cryptography is the
`CryptoLib` native contract: a `[ContractMethod]` there is callable from every
contract and from every verification script, which is exactly what a module and a
witness need. No separate `ApplicationEngine` interop is added.

* `uovIsPkcVerify(byte[] message, byte[] publicKey, byte[] signature) -> bool`,
  UOV-Is-pkc (pqov parameter set, NIST additional-signatures round 3; NIST category 1; public key 66,576 bytes,
  signature 96 bytes), pure mode over `message`. **Primary family.**
* `mldsa65Verify(byte[] message, byte[] publicKey, byte[] signature) -> bool`,
  FIPS 204 ML-DSA-65 (NIST level 3; public key 1952 bytes, signature 3309 bytes). **Backup family**: a different
  security assumption (lattices) from multivariate, and already standardized. It enters the core in the same hardfork
  as the primary family, so moving from UOV to ML-DSA later needs no further fork.
* Both are deterministic verification with constant-time comparisons; the parameter order follows the existing
  `verifyWithEd25519`. Activation follows the `verifyWithEd25519` / `HF_Echidna` pattern. Before the
  flag both methods fault; the rest of `CryptoLib` is unchanged.
* Pricing is out of scope for this design. The price of each method (`CpuFee`) is set by the core together with the
  existing price table when it is implemented and may be adjusted in a later release; the protocol constrains
  complexity only: one call performs one verification and writes no state.

**Public-key registry.** A UOV-Is-pkc public key is 66 KB and does not fit a verification script (1024-byte limit),
while a NEO address is the hash of that script; so the key and the address have to be separated: the key is registered
once and stored on chain, and the script carries only its hash. The registry lives in the storage of the `CryptoLib`
native contract (prefix `0x01`). **Decided: it lives in `CryptoLib`; no separate native contract.** Three reasons: a PQ
signature script has a single `System.Contract.Call`, and only with the registry in the same contract does one call do
"look up and verify"; otherwise the script needs a second cross-contract call or a wrapper contract deployed per key, and
the address can no longer be derived offline from the script template. A native contract writes its own storage and is not
bound by the 65,535-byte value limit. `pqVerifyByKeyHash` therefore does not cross a contract boundary.

* `registerPqKey(schemeId, publicKey) -> byte[32]`: `schemeId` 1 or 2, `publicKey` of the exact length for the scheme
  (66,576 or 1952 bytes). The key is `keyHash = SHA-256(U8(schemeId) ‖ publicKey)`, the value `[schemeId, publicKey]`.
  Anyone may register; if the key exists the same `keyHash` is returned and nothing is written again. The registry is
  append-only: deleting a public key would permanently break every address that references it. It emits
  `PQKeyRegistered(schemeId, keyHash)`; the event carries no key bytes.
* `pqVerifyByKeyHash(message, keyHash, signature) -> bool`: fetches the key by `keyHash` and dispatches on `schemeId`
  to the matching primitive; a `keyHash` not in the registry, or a signature of the wrong length for the scheme,
  returns `false`. It writes no state and may be used inside a read-only call.
* `getPqKey(keyHash) -> [schemeId, publicKey]`: a `safe` method for wallets and explorers.
* The registry serves consensus as well: the committee cache holds the 32-byte `keyHash` and header verification
  fetches the validator key from this same table by hash. The registry therefore sits on the consensus verdict
  path and must stay append-only; authority comes only from the committee cache and `NextConsensus`, and
  registering a key grants no permission.
* `registerPqKey` writes state, so it MUST NOT be marked `safe`: a `safe` method has `WriteStates` stripped from
  its call flags, and the registration would fault. The other four methods are read-only.

A native contract writes its own storage directly and is not bound by the 65,535-byte contract storage value limit, so
one 66,576-byte key is one value. Every registered key takes about 66 KB of state permanently (1.9 KB for ML-DSA-65);
that is the fixed cost of choosing UOV-Is-pkc.

The behavior of `CheckSig` and the existing hash methods, and the address derivation
RIPEMD160(SHA256(script)), do not change; how prices and the verification budget follow the
new primitives is out of scope (see "Facts about complexity"). Both signatures fit the operation limits (signature
field 8192 bytes, operation 16384 bytes), so the SmartAccount native contract itself is not changed.

## Layer 1 - signature blob (module-defined encoding of the operation signature field)

The core treats the signature field (operation field 11) as opaque. Blob v1 is a
fixed byte layout, not a serialized array, so the module needs no deserializer:

| Offset | Size | Field | Rule |
|---|---|---|---|
| 0 | 1 | `keyIndex` | 0-15: the key's slot in the validator instance |
| 1 | n | `signature` | exact length for the scheme recorded in that slot: 96 or 3309 bytes |

A blob is therefore 97 bytes (UOV-Is-pkc) or 3310 bytes (ML-DSA-65). The public
key never travels in the operation: each key is stored once in the key registry, and the module records its hash per
`keyIndex`.

**The blob carries no `schemeId`: the scheme has exactly one source.** The slot record already holds
`[schemeId, keyHash]`, so the module reads the scheme by `keyIndex` and a second copy in the blob would be pure
redundancy: it would give one field two places that can be written with different values, and the spec would then
have to say which one wins. With it removed, `schemeId` has a single authoritative source on chain (the slot record)
and the signature length must match it or be rejected -- the length check alone rules out passing a signature of one
scheme off as another, because the two lengths differ (96 vs 3309). It also makes the blob the same shape as a
`P256Validator` leaf, which likewise carries only a signature and no scheme id.

**Signed object.** The module verifies the signature in the pure mode of its
family, with no pre-hash and no context string, over a 32-byte message. On a
standalone route (`validatorId` is the PQValidator instance) the message is the
operation digest `D` that the core passes to `validateUserOp`. Under a policy it
is the member digest `D_i = SHA256(memberPreimage)`, where the 80-byte
`memberPreimage` is `UTF8("NeoSmartAccount/ThresholdMember") ‖ U1(4) ‖ D ‖
U64BE(memberModuleId) ‖ U64BE(memberCredentialGeneration)`, the same bytes the
shipped leaves use (`contracts/plugins/validators/ValidatorPayload.cs`): one
member's approval cannot stand in for another member that holds the same key,
and it dies with that member's credential generation. `D` already binds the protocol version, network, core hash,
accountId, `validatorId`, `credentialGeneration`, `authorityEpoch`,
`configurationNonce` and every unsigned field (SA-MODULE-PROTOCOL §4.3), so the
blob adds no binding of its own.

**The asymmetry with a P-256 leaf, the easiest thing to get wrong.** The two leaves do **not** sign the same
bytes, because the platform hashes differently:

| Leaf | Message handed to the verify primitive | Does the platform hash again | Bytes actually signed |
|---|---|---|---|
| P-256 (`P256Validator`) | the 32-byte digest `D` (standalone route) or `D_i` (under a policy) — `ValidatorPayload.SigningDigest` returns a digest on both routes, returning `operationDigest` unchanged on the standalone one | **yes**: `verifyWithECDsa(..., secp256r1SHA256)` applies one SHA-256 to `message`, and no platform entry verifies a raw digest | `SHA256(D)` or `SHA256(D_i)` |
| Post-quantum (`PQValidator`) | the same 32-byte digest `D` or `D_i` | **no**: pure mode, the message enters the algorithm as is | `D` or `D_i` itself |

So both leaves **hand the verify primitive the same 32 bytes**, and the difference is only that the platform hashes
once more on the P-256 path: the 32 bytes a post-quantum signer signs equal `SHA256(that same digest)` as signed by a
P-256 signer — both cover the same semantic content, but **the signing input differs**. `ValidatorPayload.cs` already
states for the P-256 side "never pass a digest here": handing a 32-byte digest to the P-256 entry hashes it a second
time and rejects every genuine signature (locked by a negative vector). The post-quantum side is the mirror image: do
not hand a preimage to `pqVerifyByKeyHash`, because pure mode does not hash and the signer signed the digest. Under a
hybrid policy one member digest therefore produces two different signing inputs, and the wallet must build them per
leaf `schemeId` rather than sharing one buffer.

**Composite envelope.** On a threshold route the signature field is the existing
member list `[[memberModuleId, blob], ...]` (strictly ascending member ids, 1-10
entries, the cap being `SmartAccountModuleProtocol.MaxCompositeMemberValidators`),
serialized with the NeoVM binary serializer (`StdLib.serialize`); each
leaf picks its own entry. The serializer adds a few bytes per entry (1 byte for a small-integer member id), so a
two-member field is:

| Member pair | Serialized field (small-integer member ids) | Against the 8192 limit |
|---|---|---|
| P-256 + UOV-Is-pkc | 177 bytes | far below |
| P-256 + ML-DSA-65 | 3,392 bytes | below |
| UOV-Is-pkc + ML-DSA-65 | 3,425 bytes | below |

These three are measured with `BinarySerializer.Serialize` over `[[memberModuleId, blob], ...]`, not derived by
arithmetic; larger member ids add a few bytes per entry (about 8 more for two members at 2^32), so wallets and the
SDK must check the serialized length rather than treat this table as an upper bound.
One operation can carry both post-quantum signatures. **The member count is a hard constraint, though: an
ML-DSA-65 blob is 3,310 bytes and `SignatureBytesMax` is only 8,192, so a threshold policy can hold at most two
ML-DSA-65 members** (measured 6,640, still inside; three members measures 9,959 and overflows). A UOV-Is-pkc blob is
only 97 bytes, so ten members all on UOV measures 1,042 bytes, far inside the limit, and the member cap does not
constrain the primary family. Wallets and the SDK must check the total field length against the members' actual
`schemeId` when building a threshold policy, not just the member count. The "all three are far below the limit"
reading holds for two-member policies only.

**Scheme registry (closed).** `0x01` UOV-Is-pkc, `0x02` ML-DSA-65;
`0x00` and `0x03`-`0xFF` are invalid. A new family needs its primitive in the core (a hardfork if it is not there
yet), a new registry row and a new module code hash with the same blob layout; an assigned id is never reused
for another algorithm.

## Layer 2 - module and signature script

**PQValidator** (`moduleType: validator`, `thresholdMemberEligible: true`).

Profile, the canonical bytes `getModuleProfile` returns (identical to
`P256Validator` except the name; the digest is pinned at implementation):

```json
{"callbacks":["validateUserOp","onUserOpComplete"],"capabilities":{"compositeLayer":0,"instanceIsolation":false,"messageCapability":false,"thresholdMemberEligible":true},"contractName":"PQValidator","lifecycle":["onInstall","onUninstall","configure"],"moduleType":"validator","profileVersion":1}
```

`instanceIsolation: false` means one instance per account; its sixteen key slots
are what hold several keys.

| Method | Call flags | Behavior |
|---|---|---|
| `onInstall(accountId, moduleId, moduleType, initData)` | write | `initData` is `[]` or one `addKey` command; stores the first key. An instance without a live key approves nothing |
| `configure(accountId, moduleId, moduleType, configData)` | write, core configuration frame only | the two commands below; this is the only key-management surface, so keys change through the governed path exactly like a `P256Validator` key |
| `validateUserOp(accountId, digest, operation)` | read-only (`CallFlags.ReadOnly`) | authenticates the core caller and resolves its own instance with `getAuthorizedModuleId` (member phase first, then validation phase), as every shipped validator does; asserts a 32-byte digest, picks its entry when routed under a policy, parses the blob, asserts exact lengths and a live key, calls the Layer-0 `pqVerifyByKeyHash`, returns `bool`; never writes |
| `onUserOpComplete(accountId, operation, result)` | write | authenticates the core caller only; both families are multi-use, so nothing is consumed |
| `getKey(accountId, moduleId, keyIndex)` | safe | `[schemeId, keyHash]`, or empty when the slot is empty; the key itself is read with `getPqKey(keyHash)` |
| `getKeyIndexes(accountId, moduleId)` | safe | the live slots, ascending |

Configuration commands (`configData` is one of them):

* `["addKey", keyIndex, schemeId, publicKey]` - `keyIndex` 0-15, `schemeId` 1 or
  2, `publicKey` exactly 66,576 or 1952 bytes for the scheme. The module calls `registerPqKey` to put the key in the
  native key registry and keeps only the 32-byte `keyHash` in the slot (the slot record is 33 bytes: the scheme id and the hash); an occupied slot is
  refused (`SA_OPERATION_MALFORMED`).
* `["revokeKey", keyIndex]` - clears the slot; the last live key cannot be
  revoked this way (`SA_OPERATION_MALFORMED`). The core's `revokeModuleCredentials`
  action remains the way to kill every key of the instance at once.
* `[]` - a byte-for-byte no-op, so a generic configure call never faults.

**The 66,576-byte key of `addKey` travels the configuration path and is not bound by the operation limit.**
`OperationEncodedSizeMax` = 16,384 bytes caps only a UserOp's encoding (args 4,096 + signature 8,192 + hookProofs
4,096), whereas the `configData` of `addKey` enters through `configureModule(accountId, moduleId, data)`, action 3
`[3, moduleId, data]` of `applyConfigurationActions`, or the install action
`[1, moduleType, moduleHash, profileDigest, initData]` of a `createAccount` initial group -- all three are direct
native-contract calls whose parameters are VM arrays, so the operation encoding limit never applies. Their only byte
bound is `Transaction.MaxTransactionSize` = 102,400 bytes, so one 66,576-byte key fits and one transaction still
registers at most one key. Implementers must not put `addKey` in a UserOp signature field: that field is 8,192 bytes
and holds no post-quantum public key.

Storage: `0x01 ‖ accountId (20) ‖ moduleId (8, big-endian) ‖ keyIndex (1) →
[schemeId, keyHash]`; the instance's key slots are removed by `onUninstall`. The keys stay in the registry when
a module is uninstalled: an account's custody address and its validator key may share one public key, stored once
on the chain. (Storing keys directly in module storage was rejected: the contract storage value limit is 65,535 bytes,
so a 66,576-byte key would have to be split and each instance would keep its own copy.) Events
(module-emitted, metadata only, never key bytes): `PQKeyAdded(accountId, moduleId,
keyIndex, schemeId)` and `PQKeyRevoked(accountId, moduleId, keyIndex)`. A
rejection in `validateUserOp` returns `false`, which the core reports as
`SA_VALIDATION_REJECTED`; the module defines no error code of its own.

**PQ signature script** (one per key; a verification script, not a deployed
contract and not a module). It is the post-quantum counterpart of Neo's signature
contract: the account address is the script hash, the script travels in the
witness, and nothing is deployed. The script embeds no public key, only the key hash;
it builds the platform's sign data and calls the Layer-0 `pqVerifyByKeyHash`, which fetches the key and verifies;
the invocation script pushes the signature:

```text
invocation    PUSHDATA1 <signature>                        ; 96 bytes (UOV-Is-pkc)
verification  PUSHDATA <keyHash>                           ; 32 bytes
              SYSCALL System.Runtime.GetNetwork
              PUSHINT64 0x100000000  ADD  PUSH4  LEFT      ; U32LE(network)
              SYSCALL System.Runtime.GetScriptContainer
              PUSH0  PICKITEM                              ; transaction hash
              CAT                                          ; 36-byte sign data
              PUSH3  PACK                                  ; [message, keyHash, signature]
              PUSH5                                        ; CallFlags.ReadOnly
              PUSHDATA1 "pqVerifyByKeyHash"
              PUSHDATA1 <CryptoLib hash>
              SYSCALL System.Contract.Call
```

The signed message is `U32LE(network) ‖ transactionHash`, the same 36 bytes a
P-256 witness signs, so a signature is bound to one transaction on one network
and cannot be replayed. The message never comes from the witness. The verification script is 108 bytes, the
invocation script 98 bytes, 206 bytes of script in total (208 bytes once serialized with the two 1-byte length prefixes), all inside the current 1024-byte limit, which is why the
witness capacity needs no change. The public key has to be registered with `registerPqKey` and confirmed in an earlier
transaction: witnesses are verified before any script runs, so the registration cannot share a transaction with the
first one that uses the key. `CheckWitness` accepts the address unchanged for custody, guardians,
the module admin, the recovery authority and the transaction sender. Each witness verifies
with one registry lookup, one native verification and one `System.Contract.Call`.

**Why `CallFlags.ReadOnly` and not `CallFlags.None`.** `Helper.VerifyWitness` sets the top-level context of a
non-empty verification script to `CallFlags.ReadOnly` (`engine.LoadScript(verificationScript, … p.CallFlags =
CallFlags.ReadOnly)` in `Helper.cs`), and `CallContractInternal` intersects with `flags & callingFlags`, so a child
call can never exceed `ReadOnly`. `pqVerifyByKeyHash` reads the registry: it either reads `engine.SnapshotCache`
directly in its native implementation (which never passes the syscall `ValidateCallFlags`, so `None` works) or goes
through `System.Storage.Get` (`RequiredCallFlags = ReadStates`, under which `None` faults with "Cannot call this
SYSCALL with the flag None"). **The protocol cannot dictate which one the implementation picks**, so the witness
script must assume the worst and use `CallFlags.ReadOnly` (`PUSH5`). It is 1 byte, the same as `PUSH0`, so no byte
count changes; it also matches SmartAccount's own proxy script (`CreateCallTail(1, CallFlags.ReadOnly, "verify")`).
A `safe` annotation is no substitute: `CallContractInternal` only applies `flags &= ~(WriteStates | AllowNotify)` to a
`safe` method and never adds `ReadStates`. The implementation should mark `pqVerifyByKeyHash` `safe` and read
`SnapshotCache` directly; with both in place the path also works inside read-only calls.

This script supports UOV-Is-pkc only: the 3309-byte ML-DSA-65 signature exceeds the invocation-script limit, so the
backup family uses the validator route. Two approaches were rejected: embedding the key in the script (UOV-Is-pkc does
not fit) and a deployed `verify` contract per key (an extra deployment, another contract on chain, and an address
that is not derived from the script template alone).

**Hybrid policy** - the existing `ThresholdPolicyModule` with the roster
`[MultiSigValidator instance (P-256 key), PQValidator instance]`, weights 1 and
1. Quorum 2 is an AND (both signatures required); quorum 1 is an OR (either
key). A `P256Validator` instance fills the P-256 seat equally; both modules are threshold-eligible, and the Layer-1 table names that one. Both leaves satisfy the core's member rules (validator instance,
`thresholdMemberEligible`, not a composite layer), so nothing changes in the
module or the core. An AND holds only when the policy is the single route: the
same governed batch sets the policy instance as the account's required validator
(action 7, `[7, validatorId, true]`), which closes the built-in route and the standalone
PQValidator route for operations.

**Module discovery.** The profile schema's `capabilities` object is closed (four
booleans), so the signature family is not a profile field: a wallet identifies the
signer by the module's code hash, exactly as it does for every standard module,
and the SDK ships the signer next to the known code hashes. A module update that
changes the encoding is a new code hash, never an in-place change.

## Layer 3 - built-in route

The built-in route (validator 0) stays P-256 by specification. A post-quantum
account is a validator-only account: its custody is a PQ signature script, so
`IsSignatureContract` is false and the built-in route rejects it; every operation
takes the validator route. Administrative calls (`createAccount`, freeze,
credential revocation, governance proposals, recovery requests) still require the
custody witness, which the PQ signature script satisfies. The SmartAccount native
contract does not change.

A new account is created directly in this shape, in two transactions. **The first registers the custody key only**:
`registerPqKey(schemeId, custodyPublicKey)`, about 66 KB, and it has to be confirmed first because custody is a PQ
signature script and witnesses are verified before any script of the transaction runs. **The second is
`createAccount`**, with the PQ custody address and its witness, whose install actions carry the governance module,
the recovery module and `PQValidator` with its first validator key as `initData` -- that `addKey` registers the
validator key inside the same transaction and needs no separate transaction of its own. When custody and the
validator share one key (recommended: a single 66 KB copy on the whole chain), the `addKey` of the second
transaction returns the same `keyHash` idempotently and writes nothing. The built-in authorization flag starts on
and is inert for this custody; a governed action turns it off. No migration applies to it.

## Migration path (address-stable)

The core has exactly one entry that changes custody: `resetAccount`, reachable
only through the account's installed recovery module after its delay (7 to 90
days). The live module fixes what a reset does: it reinstalls every contract of
the account's composition under new module ids with empty install data, so all
module-private state (validator keys, the policy roster, the recovery policy,
hook settings) is gone, the built-in authorization is on again and the required
validator is cleared. That fact fixes the order:

1. **Hybrid on.** Install `PQValidator` with the PQ key, then through the
   governance path enrol the policy `[P-256 member, PQ member]` with quorum 2 and
   set it as the required validator. Every operation carries both signatures; the
   account address and history do not change. This step also makes sure a
   recovery seat with a configured policy is installed, which step 2 requires.
2. **Custody to PQ.** Three transactions:
   1. `beginRecovery(accountId, pqCustody)` with two witnesses: the current
      custody (or the recovery authority, or the guardian quorum) and the PQ
      signature script itself, which proves the new key signs. The request pins
      the authority epoch, the configuration nonce and the recovery policy, so
      the configuration must not change until it executes; operations continue
      under the hybrid policy.
   2. After the delay anyone calls `executeRecovery(accountId)`. Custody is now
      the PQ address, the authority epoch advances, and the composition is back
      but unconfigured. The built-in route is on by rule and rejects the PQ
      custody, and no validator holds a key, so the account validates no
      operation: it is closed, not exposed.
   3. The PQ custody proposes one governance batch: `addKey` on `PQValidator`,
      the recovery policy (with PQ guardian addresses), the hook settings and, if
      wanted, the policy roster and the required validator. It confirms the batch
      after the governance maturity (24 hours). The account operates again from
      that block, PQ-only, and the P-256 key is dead as a signer.
3. **Guardians and recovery authority to PQ.** Each guardian address and the
   recovery authority move to their own PQ signature scripts through the governed
   recovery configuration, either in the batch of step 2 or separately; their
   time locks do not change.

The cost of step 2 is the recovery delay with a frozen configuration, then at
least 24 hours in which the account cannot operate. The order matters: the public
keys exposed in already-confirmed transactions stay attackable after a
cryptographically relevant quantum computer exists, and a P-256 custody key is
enough to start a recovery, so steps 1 and 2 must complete before that date, not
after. The Ethereum Foundation's estimate for that date (8 to 12 years from 2026)
is the planning horizon used here.

## Assessment: register a post-quantum key in the SA and let the SA verify (2026-12-04)

This section answers the four questions implementers and auditors ask most: why `CheckWitness` needs no change,
why registering a key is not enough, who keeps an address, and why UOV-Is-pkc can be chosen before it is
standardized. **It is the rationale of the design, not part of the protocol**; the normative text is Layers 0-3
and "Migration path" above.

The proposal under assessment: a user registers a post-quantum public key in the SA and post-quantum verification
replaces ECDSA; the system's `CheckWitness` is updated so that an SA account is verified by the SA; users then keep
their accounts and do not migrate assets. The attached question: does post-quantum mean a new address protocol.

**Verdict: feasible, and layers 0-3 of this design are its implementation. Three of the four points already hold; one needs no work.**

| Proposal | State of the code | What is needed |
|---|---|---|
| Register a post-quantum public key in the SA | The core treats the signature field as opaque bytes; a validator module may keep any key in its own storage. Existing modules store the raw 33-byte P-256 key; the key type is implied by which module is installed, and the record has no algorithm field | Implement the layer-2 `PQValidator` (public key in the native key registry, never transmitted) |
| Replace ECDSA with post-quantum verification | The platform has no post-quantum verify primitive; a pure-NeoVM hash verification takes about a thousand hash calls | The layer-0 primitive. Consensus signatures and account operations currently choose the same algorithm (UOV-Is-pkc); the verify primitive is the same artifact, and both entry points read the same closed registry |
| "Update `CheckWitness`: an SA account is verified by the SA" | **Already the live rule; no change needed** (evidence below) | None |
| Keep the account, move no assets | The SA address is fixed at creation as `RIPEMD160(SHA256(domain ‖ custody ‖ salt))` (`SmartAccountProtocol.GetAccountId`); changing keys or modules later does not change it | Holds only for accounts that already are SAs; standard accounts below |

### Why `CheckWitness` needs no change

* `Helper.VerifyWitnesses` (`src/Neo/SmartContract/Helper.cs:335-362`) has exactly two paths. With a non-empty
  verification script it executes that script in the VM, requiring only that "the script's hash equals the hash the
  witness claims" and "it is not a native contract"; with an empty script it calls the deployed contract's `verify`.
  Both paths mean "the account defines its own verification logic"; the platform does not care which signature is inside.
* An SA account's verification script is a 60-byte proxy: `PUSHDATA1 accountId` followed by a dynamic call to the native
  `SmartAccount.verify(accountId)` (`SmartAccountProtocol.CreateVerificationScript`), and the account address is the
  hash of that script. So an SA account's transaction witness already enters the SA's `verify` today.
* `Runtime.CheckWitness` for an SA account lands on `verify` as well (the Application-trigger branch in
  `SmartAccount.Execution.cs`). Any contract asking "did this SA account sign this transaction?" needs no change.
* The only things missing are the two layer-0 items (the primitives and the key registry). The reason is that `verify` does not itself verify signatures:
  under the Verification trigger it only performs admission (the entry script must be exactly one `executeUserOp`);
  the signature check happens under the Application trigger in `executeUserOp` → `validateUserOp`. Verification there is not bound by the shared
  witness budget, but it can still call only what `CryptoLib` already offers.

### The part that is easy to miss: register a key and the old door stays open

The built-in route (validator 0) is P-256 by construction: `VerifyBuiltInOperationSignature` requires the custody
address to be a P-256 signature-contract address. So after "registering a post-quantum key in the SA" the account may
still have a P-256 door: the built-in route, and a P-256 custody that can start a recovery. To actually "replace
ECDSA", steps 1 and 2 of "Migration path" must be completed: set the policy with the PQ member as the required
validator, and move custody to a PQ signature script. Registering a key without moving custody adds a new lock while
the old lock stays on the door. Likewise the quorum-2 hybrid (P-256 AND PQ) is transitional only: the P-256 key can
still sign, and post-quantum security begins when the P-256 side is withdrawn.

### Who keeps an address and who moves once

| Account type | What fixes the address | Can the algorithm change in place | What the holder does |
|---|---|---|---|
| SA account | Hash of "custody + salt" at creation; independent of the key algorithm | Yes | Register the PQ key, move custody to PQ ("Migration path"). Address, assets and history unchanged |
| Standard account (single-signature or multisig) | The verification script embeds the P-256 public key; the address is the script hash | No: a new public key is a new address. The rekey registry (adopted, not yet live) changes this once effective | Now: transfer assets once to their own SA, or create a new account with the layer-2 PQ signature script (a new address). After the registry ships: register a rekey in place (next section) |
| Addresses hard-coded in contracts (vesting beneficiaries, domain holders, etc.) | Not something the holder can transfer | - | Each contract must offer its own way to change the beneficiary |

Before a cryptographically relevant quantum computer exists, a standard account can do this with one ordinary
transfer at no cost beyond time pressure. After that point the transfer needs a P-256 signature, so, like every chain's
migration, **it must happen before**.

### Protocol-level conversion: upgrading a standard account in place (adopted, specification drafted)

The goal is to turn a standard account into a smart account in place: same address, no asset movement, and the old
private key no longer has any power. Checked line by line against the source: **the current protocol cannot do it; it
needs one protocol change, a small and well-defined one, with precedents on other chains**. Adopted on 2026-12-04.
The protocol specification is `neo-native-core/docs/account-rekey-registry.zh-CN.md` (Chinese); a local C# reference
implementation with 19 unit tests, committed to the core repository, passes the full suite 1800/1800, which shows the path works. The
parameters in the specification (delay in blocks, names, activation height) are still to be decided.

**Why it cannot work today.** A standard account's address is the hash of its verification script
(`Helper.ToScriptHash`, Helper.cs:273). For a non-empty verification script the witness check imposes exactly two
conditions: not a native contract, and `hash == witness.ScriptHash` (Helper.cs:346-347). So an address can only ever
carry that one fixed P-256 script; neither the algorithm nor the SA proxy script can be attached to it.

**The mechanism: a rekey registry.** The native `ContractManagement` contract records, per address, "the witness of
this address is decided by a target": either a contract with a parameterless `verify()`, or a smart account.
Registration is signed by the existing P-256 key (m-of-n for multisig accounts) and enters a pending period of 5,760
blocks, during which the old key can cancel it or change the target. Once effective it is irreversible and there is no
path back to a standard account. That is the revocation.

The reference implementation showed that the gate has to be in three places; miss one and the old key comes back:

1. The general witness check (`Helper.VerifyWitness`): effective record and non-empty script → reject (the whole basis
   of the revocation); empty script → run the target. For a contract target an empty frame whose script hash is the
   address is placed underneath it, so the contract reads the address itself from `Runtime.CallingScriptHash`; only then
   can one shared contract serve many accounts safely.
2. The transaction-level shortcut (`Transaction.VerifyStateDependent`): signature and multisig witnesses never reach
   `VerifyWitness`; they get a shape check and `CheckSig`. A rekeyed account must skip it. **The first version of the
   reference implementation missed exactly this, and the tests caught it.**
3. Contract execution (`Runtime.CheckWitness`): an address rekeyed to a smart account is an *alias* of that account and
   follows the proxy address's rules: never authorized by signer scope, authorized only inside the account's own
   authorized target call, and never allowed to pay fees.

**Becoming a smart account needs no change to the SA specification.** Derived from the source earlier, two changes
looked necessary (the caller check at the witness entry point, and the scope of authorization). The prototype showed
neither is: the registry runs the address under **the account's own proxy script**, so SA admission is reused as it is;
alias authorization is handled in `CheckWitnessInternal` by the proxy address's existing rules. This is a node change;
the SA contract and its specification stay untouched.

**Boundaries that must be written into the specification.**

- Transactions only. Block header consensus addresses go through the same verification function, and header verification
  never consults the rekey registry: a rekey changes which subject decides an address's witness, and for a consensus address
  that subject must always remain the committee. The boundary is drawn by scope, not by a rule at registration: the rekey
  specification has no "refuse a consensus address" clause and the reference implementation has no such check, because
  the committee changes every epoch and cannot be identified reliably when a record is written. This boundary belongs
  to the rekey registry; the **post-quantum key registry has no such limit**, it only supplies key bytes and changes no
  address's deciding subject.
- Code that bypasses `CheckWitness` and calls `CheckSig` on a hard-coded public key is unaffected; validator candidates
  are registered by public key and are unaffected too.
- An alias cannot pay fees: admission is not a signature, and anyone can produce a valid admission. An alias's
  transactions need another address to pay.
- Rekeying does not change the account's own built-in route. If the account was created with the rekeyed address as its
  custody, the old key can still start operations through the account's built-in path. To kill the old key completely,
  the custody address must not be it.
- It is a proactive migration tool, not a theft-recovery tool: during the pending period the old key still works and can
  cancel or overwrite the registration. If a key is suspected compromised, move the assets to a brand-new address first.

**Worth doing?** Compared with "transfer once to an SA", the gain is everything that **cannot be transferred**: votes,
domain ownership, exchange whitelisted addresses, lock beneficiaries, addresses hard-coded in contracts all stay in
place. Of the three costs, "changing the hottest path" is done in the reference implementation and verified with 22
single-point mutations (21 caught by targeted tests, 1 not observable), and "changing the SA specification" turned out
to be unnecessary. What remains, "synchronising every node implementation" (neo-go and others), is a hard requirement
before launch. The time window does not change: registration also needs a P-256 signature and also has to happen before
the quantum computer exists.

Conclusion: adopted. Precedent is ample (BNB phase 2, Algorand rekey, Ethereum EIP-7702).

### Which algorithm for ordinary users (multi-algorithm support)

**The algorithm is chosen per account; the platform does not fix it for the user.** Each account installs its own
validator module, and keys are registered per slot with a scheme id, which the module reads from the slot
record and dispatches on; the signature itself carries only the slot index. One account can hold a UOV-Is-pkc key in one slot and an ML-DSA-65 key in another, and the existing
threshold policy module can combine two signatures as an AND or an OR. The boundary is the core: verify primitives exist
only in `CryptoLib`, so adding a family means every node upgrades, which is a hardfork. Once a primitive is in the core,
changing algorithm is a module and wallet matter: deploy a validator module with a new code hash, or have the wallet pick
an existing id, and keys already registered keep working.

Current choice: **UOV-Is-pkc as the primary family** (the same algorithm and parameter set as consensus signatures; see
the consensus roadmap), **ML-DSA-65 as the backup family**, both primitives entering the core in the same hardfork.

| Setting | What is stored on chain | What travels each time | Suitable algorithm |
|---|---|---|---|
| Consensus signatures (validators) | The committee cache holds the 32-byte `keyHash`; the key is in the same registry | Only the signature | UOV-Is-pkc: public key 66,576 bytes, signature 96 bytes |
| User operation (validator route) | Public key registered once, in the key registry | The signature (plus one P-256 signature during hybrid) | UOV-Is-pkc; backup ML-DSA-65 |
| Witness script (custody, guardians, a standalone PQ address) | Same | Witness: signature plus a 108-byte script | UOV-Is-pkc only (the ML-DSA-65 signature exceeds the invocation-script limit) |

| Algorithm | Security category | Public key | Signature | Assessment |
|---|---|---|---|---|
| UOV-Is-pkc (pqov parameters, NIST additional-signatures round 3) | NIST category 1 | 66,576 | 96 | **Primary family of this design.** Shortest signature. Verification is 282,842 cycles (UOV round-2 spec Table 2, Skylake AVX2 median), on par with ECDSA P-256 at about 311,689 cycles (SUPERCOP) and 3.9x slower than ML-DSA-44 at 72,633 cycles — the `-pkc` verification includes public-key expansion, while the `-classic` variant needs only 60,916. The key is large, so it lives on chain and the address references its hash. Not yet standardized, which is why the backup family must enter the core in the same batch |
| ML-DSA-65 (FIPS 204) | 3 | 1,952 | 3,309 | **Backup family.** Standardized, lattice-based, a different assumption from multivariate; validator route only |
| ML-DSA-44 (FIPS 204) | 2 | 1,312 | 2,420 | BNB's choice; not registered |
| FN-DSA-512 / 1024 (FIPS 206) | 1 / 5 | 897 / 1,793 | 666 / 1,280 | Smallest; the standard is not final and signing (floating point, Gaussian sampling, constant time) is the easiest to get wrong. Next registry row, once the standard is final |
| SLH-DSA-SHA2-128s (FIPS 205) | 1 | 32 | 7,856 | Not registered: the backup already has a different security assumption in ML-DSA-65, and this signature is the longest |

**One registry, one set of `schemeId` values, one batch of primitives, and a key usable at either entry point.** The
`schemeId` in the account-side slot record and the `keyHash` in the consensus-side committee cache point at the same key
registry in `CryptoLib` and dispatch on the same ids to the same primitives. A validator's consensus key, once
registered, can sign block headers and also serve as an account's custody key, guardian key or validator-slot key: the
key is a property of the account, not of the entry point.
By complexity, one UOV-Is-pkc operation adds a 97-byte signature field, and a key of about 66 KB is stored once at
enrolment; see "Complexity".

### Risk and exit path: UOV-Is-pkc is not standardized yet (decided 2026-12-04)

The primary family is UOV-Is-pkc because it is the consensus algorithm, has the shortest signature (96 bytes) and verifies
fast. The risk is that it is still in NIST additional-signatures round 3, not standardized, and that multivariate
cryptanalysis moves faster than lattice cryptanalysis. The exit path is designed so that **no account has to migrate**:

1. **The backup family enters the core in the same batch.** ML-DSA-65 (`schemeId` `0x02`) ships in the same hardfork, so
   any account can register an ML-DSA-65 key at any time and move custody, guardians or its policy to it. The algorithm is
   a property of the key: `addKey` with another `schemeId` is all it takes, the address does not change, and keys already
   registered keep working.
2. **If UOV-Is-pkc is dropped in the review, or an analysis against that parameter set appears.** The registry is
   append-only, so registered keys are never invalidated and the ledger does not fork; wallets stop registering new
   UOV-Is-pkc keys, and accounts move to `0x02` with `addKey` and revoke the UOV slots. The only irreversible part is the
   state a registered key occupies (about 66 KB each), which affects no verdict.
3. **If a third algorithm is needed** (FN-DSA once FIPS 206 is final): one more registry row plus one core primitive is a
   hardfork; the blob layout, the module interface and the signature script template stay as they are.

**The choice is one decision, not two.** Consensus and accounts use the same `schemeId` values and the same primitives,
so the core needs one hardfork only, and both entry points take the same exit path when the algorithm changes. The public
wording does not change: community copy says "the current preference is UOV-Is-pkc; the final choice follows the official
announcement".

### What wallets and the ecosystem must catch up with

* Signatures are no longer 64 bytes. Backends that read the signature field or verify signatures themselves (login,
  API authentication, sweeps) and multisig services must support blob v1, or call the module's `validateUserOp`
  through `invokefunction`.
* Message signing (`SignerDomain` / `SigningModule`) needs a PQ variant; today it offers only secp256k1, secp256r1,
  native script and DKIM.
* Exchange deposit addresses do not change. Withdrawals sent from an SA need hybrid signing.
* A new post-quantum address needs its key registered first (one transaction, about 66 KB); the address is derived offline
  from the script template and the key hash.
* The hybrid "P-256 AND PQ" provides no post-quantum security; it gives users and wallets time to adapt.
* **There is no standard storage format for a post-quantum private key.** The NEP-2 payload is exactly 32 bytes of
  encrypted key material, and the NEP-6 `key` field is, by NEP-6's own wording, in NEP-2 format; **neither defines any
  meaning for a post-quantum key** — the `addresshash` salt is undefined for a post-quantum address, and 32 bytes is
  not a UOV-Is-pkc or ML-DSA-65 private key. Even where an algorithm can rebuild a private key from a 32-byte seed,
  NEP-2 states no seed-to-key derivation and no place for the algorithm identifier. The curve-identification proposal
  for wallet key formats covers ECDSA keys only and **does not cover post-quantum keys**. A wallet needs its own
  post-quantum private key format carrying `schemeId`; this proposal does not define one. See item 17 of the work list.

## Complexity

The design compares complexity only: how many more verifications an operation needs, how many more bytes it carries,
how much more state it stores. Prices are set by the platform and are out of scope here.

| Path | Verification | Bytes | Bound |
|---|---|---|---|
| standalone UOV-Is-pkc operation | one registry lookup + one native verification | 97-byte field | 8192-byte signature field, 16384-byte operation |
| standalone ML-DSA-65 operation (backup family) | one registry lookup + one native verification | 3,310-byte field | same |
| hybrid P-256 + UOV-Is-pkc operation | one native verification + one P-256 verification | 177-byte field (measured) | 8192-byte signature field |
| hybrid UOV-Is-pkc + ML-DSA-65 operation | two native verifications | 3,425-byte field (measured) | both post-quantum families can sign one operation; at most two ML-DSA-65 members (three overflows 8192) |
| UOV-Is-pkc witness (custody, guardian, authority, sender) | one registry lookup + one native verification + one contract call | 206 bytes of script (verification 108, invocation 98; 208 serialized) | under the current 1024-byte limit; no widening |
| key registration, once per key | one SHA-256 | 66,576-byte key into the registry (1952 bytes for ML-DSA-65) | permanent; a module slot keeps a 33-byte record (1 byte of scheme id and the 32-byte key hash) |
| hash-based emergency bridge | at least 500 hash calls per verification | - | validator route only |

## What is missing (the complete work list)

| # | Item | Where | Layer |
|---|---|---|---|
| 1 | `uovIsPkcVerify` and `mldsa65Verify` in `CryptoLib`, hardfork flag `HF_PostQuantum` (opt-in, same hardfork as consensus stages 2 and 3) | core | 0 |
| 2 | Key registry: `registerPqKey`, `pqVerifyByKeyHash`, `getPqKey`, under the same flag, in `CryptoLib` (decided; no separate native contract); shared by accounts and validators, append-only | core | 0 |
| 3 | pqov known-answer tests for UOV-Is-pkc and NIST ACVP vectors for ML-DSA-65 wired into the core tests; registry hash and dispatch tests | core | 0 |
| 4 | `PQValidator` module + unit and integration tests | `contracts/plugins/validators` | 2 |
| 5 | PQ signature script builder (key-hash template) + witness tests (replay across transactions and networks, unregistered key) | `sdk`, core tests | 2 |
| 6 | Profile and ABI registration (digests come from the compiled manifest; the specification is the Layer-2 section above) | `docs/proposals/smartaccount-module-abis.md`, profile schema | 2 |
| 7 | Blob v1 constants for the SDK (the normative text is Layer 1 above and SA-MODULE-PROTOCOL §5) | `sdk` | 1 |
| 8 | SDK: UOV-Is-pkc and ML-DSA-65 signers, blob encoder, key registration and address derivation, hybrid policy builder | `sdk` | 4 |
| 9 | Wallet: hybrid signing UX (two prompts), key import | `frontend` | 4 |
| 10 | Re-key drill for custody and guardians, against the runbook in the migration section | docs | 4 |
| 11 | Performance receipt for a PQ operation on mainnet-like settings (registry lookup, key expansion, verification time, transaction size) | benchmark receipt | 4 |
| 12 | Consensus signatures to UOV-Is-pkc: committee cache holds `keyHash`, header verification reads the same registry, registration precedes election | core; see consensus roadmap stages 2 and 3 | 0 |
| 13 | Assess a governed custody-rotation action (no `resetAccount`), shortening migration from "recovery delay + 24 hours unusable" to one governance batch | core | 3 |
| 14 | PQ variant of message signing (`SigningModule`) | modules | 2 |
| 15 | FN-DSA registry row (once FIPS 206 is final); ACVP vectors | core, modules | 0-2 |
| 16 | Relation between a custody address and the rekey registry (specified, **guard not implemented**): `resetAccount` (and the governed custody rotation of item 13, if adopted) must refuse a custody address whose `getRekey` returns kind=1 (pending or effective), so an account cannot lose its only management entry; a wallet must warn when a rekey is started for an address in use as custody; the order is rotate custody first, rekey the old custody address afterwards. Specified in section 3.8 of the rekey registry specification. `ResetAccount` in `SmartAccount.Modules.cs` currently only calls `RequireAuthorityAddress` and never reads `getRekey`, so the guard and its test still have to be added | core, docs | 3 |
| 17 | Storage and backup format for a post-quantum private key: the NEP-2 payload is exactly 32 bytes and the NEP-6 `key` field is, by NEP-6's own wording, in NEP-2 format, so neither defines a meaning for a post-quantum key; the curve-identification proposal for wallet key formats covers ECDSA keys only. A separate proposal is needed for the post-quantum private key format: `schemeId`, the source of the salt, and the seed-to-key derivation | wallets / a new NEP | 4 |

## Comparison with other chains (updated 2026-12-04)

**Whether post-quantum means a new address protocol depends on whether the address encodes the key type.** Bitcoin's
address is a script template, so it needs a new output type. Ethereum-style EOA addresses are derived from the public
key, so a new key is a new address, and only delegation or protocol-level registration gets around it. Algorand's
native post-quantum accounts use a new address format, and old addresses are kept through rekey. A NEO address is the
hash of the verification script and never encoded the key type: **no new address format, no new address version
byte, and no change to address parsing for exchanges or explorers.** Only the content of the script and the size of
the witness change.

| Chain | What fixes the address | Can a standard account keep it | Approach | Move assets? | Status as of 2026-12-04 |
|---|---|---|---|---|---|
| Bitcoin | Script template; common addresses are a hash of the public key or script | No | New output type BIP-360 (P2MR, entered the BIPs repository February 2026); signature candidates ML-DSA, SLH-DSA, FN-DSA, SHRINCS | Yes. BIP-361 proposes banning sends to old addresses after about 3 years and retiring old signatures after about 5 | All drafts; nothing activated on mainnet |
| Ethereum | EOA address = Keccak hash of the public key | Not by changing the key; yes through EIP-7702 delegation | EIP-7702 (live May 2025) delegates EOAs to smart accounts; ML-DSA precompile EIP-8051 and Frame Transactions EIP-8141 are drafts; consensus plans a hash-based scheme (leanSig) | No | Mainnet transactions are still ECDSA only; Foundation target 2029 |
| OP / Superchain | Same as Ethereum | Same | Commitment to deprecate ECDSA EOAs by January 2036, migrating all of them through EIP-7702 | No | Roadmap; needs governance approval |
| BNB Smart Chain | Same as Ethereum | Planned for phase 2 | BEP-713, four phases: built-in verify precompile (BEP-736) with ERC-4337 smart accounts; network communication (no hardfork); opt-in post-quantum key registration preserving addresses (hardfork); consensus vote aggregation and others (hardfork). Algorithm ML-DSA-44 | No | Testnet targeted around January 2027; mainnet unset |
| Algorand | Account address = hash of the public key | Yes (rekey) | Falcon-1024: mainnet account authorization November 2025; v5.0.0 (August 2026) native post-quantum accounts with a salted new address format; existing accounts rekey to a post-quantum address; 3x fee | No | **Live** |
| Neo (this design) | Address = hash of the verification script; algorithm-agnostic | SA accounts yes; standard accounts once the rekey registry (adopted) is effective | Native verify primitives + key registry + validator module; standard accounts also have the rekey registry | SA accounts no; standard accounts once for now | Design, not implemented; the rekey registry has a C# reference implementation |

This design has the architecture of Ethereum and BNB: opt-in per account through account abstraction, UOV-Is-pkc as the
primary family with ML-DSA-65 as backup, no mandatory change for existing SA accounts. The differences favor SA on structure and the others
on execution. SA already has the opaque signature field and the composite policy, so the hybrid step needs no new
contract standard; the primitive is a native contract method rather than an EVM precompile; the address format does
not change. The witness limits (1024-byte scripts) are constraints Ethereum and BNB do not have; the key registry
is what leaves them unchanged. Ethereum has precompile drafts and a consensus plan, BNB has a phased roadmap and a testnet date,
Algorand is live; SA has this design and the measured facts that forced it. Bitcoin's direction (a new output type
plus a forced move) does not suit Neo: its addresses were never tied to an algorithm, so there is no reason to
introduce a new address for post-quantum.
