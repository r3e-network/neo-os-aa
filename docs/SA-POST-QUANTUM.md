# Neo Smart Account Post-Quantum Scheme

This whitepaper states how the Neo Smart Account (SA) protocol survives the fall
of elliptic-curve signatures. It is derived from the
[post-quantum design note](proposals/SMARTACCOUNT-POST-QUANTUM.md),
[SA-MODULE-PROTOCOL.md](SA-MODULE-PROTOCOL.md) and the
[v4.1 IDL](proposals/smartaccount-v4.1.idl.json); where this book disagrees with
them, they win. Nothing described here is implemented, and the protocol is
unpublished with no network activation, so this is a design with complexity
constraints, not a statement about a running network.

## Contents

1. [Executive summary](#executive-summary)
2. [What a quantum computer breaks](#what-a-quantum-computer-breaks)
3. [Complexity constraints](#complexity-constraints)
4. [Design principles](#design-principles)
5. [Platform changes](#platform-changes)
6. [Signature encoding](#signature-encoding)
7. [Module and signature script](#module-and-signature-script)
8. [Routes and administrative authority](#routes-and-administrative-authority)
9. [Migration](#migration)
10. [Roadmap](#roadmap)
11. [Comparison with other chains](#comparison-with-other-chains)
12. [References](#references)

## Executive summary

Every signature SA uses today is P-256. Shor's algorithm turns a cryptographically
relevant quantum computer (CRQC) into a forge of any custody key whose public key
has been seen, which is every key that has ever signed. The answer is not a new
account standard: SA was built so that the core never reads the signature field
and the policy is a module. The scheme keeps that property and changes the
platform in two places.

* **Two platform changes, one hardfork.** `CryptoLib` gains `uovIsPkcVerify` (UOV-Is-pkc) and `mldsa65Verify`
  (FIPS 204), and the same contract gains a public-key registry: a public key is registered once and stored on
  chain, the verification script references only its hash, and a witness carries only the 96-byte signature, so
  no witness limit changes. The transaction size limit, the address derivation and the SmartAccount native
  contract do not change; prices are out of scope.
* **Two artifacts.** A `PQValidator` module for operations and a PQ signature
  script for witnesses: a verification script, one per key, carrying only the key hash, nothing deployed. The
  hybrid step reuses the existing `ThresholdPolicyModule` unchanged.
* **Algorithm chosen per key, currently UOV-Is-pkc.** The scheme is a property of each key: one account can hold
  a UOV-Is-pkc key in one slot and an ML-DSA-65 key in another. UOV-Is-pkc is the consensus algorithm as well,
  with a 96-byte signature; ML-DSA-65 is the backup family, standardized and based on a different assumption.
  Both primitives enter the core together, so changing algorithm later is a module and wallet matter with no
  further fork.
* **Address-stable migration.** Hybrid on, custody to PQ, P-256 off. The account
  address, its history and its assets never move. The custody step costs the
  recovery delay and then at least 24 hours in which the account cannot operate.
* **Complexity, not assumption.** One SHA-256 call from the NeoVM is about two
  `CheckSig` calls of work (measured), and a hash-based signature needs at least
  500 hash calls, about a thousand P-256 verifications. That rules out
  pure-contract post-quantum verification and fixes the native primitive as the
  only primary path: a price can be adjusted, that complexity cannot.
* **No new address protocol.** A NEO address is the hash of the verification
  script and never encoded the key type. The SA address is fixed at creation by
  "custody + salt" and survives key and module changes. So an SA account becomes
  post-quantum in place: address, assets and history stay, and exchanges and
  explorers need no change to address parsing. Accounts that already are SAs do
  not move. A standard account transfers once to an SA for now; once the
  protocol-level rekey registry is live (adopted, not yet shipped; see the
  [design note's "Protocol-level conversion" section](proposals/SMARTACCOUNT-POST-QUANTUM.md#protocol-level-conversion-upgrading-a-standard-account-in-place-adopted-specification-drafted))
  it can keep its address and rekey in place, which voids the old private key. The system's
  `CheckWitness` needs no change either: an account's verification logic is
  already defined by the account, and an SA account's witness already enters the
  SA's `verify`. Evidence and boundaries: the "Assessment" section of the
  [design note](proposals/SMARTACCOUNT-POST-QUANTUM.md#assessment-register-a-post-quantum-key-in-the-sa-and-let-the-sa-verify-2026-12-04).

## What a quantum computer breaks

Shor's algorithm solves the discrete logarithm problem on every curve and in every
finite field, so P-256, secp256k1, Ed25519 and BLS12-381 signatures all fall.
Grover's algorithm only halves the exponent of a symmetric search: a 256-bit hash
keeps 128 bits of preimage resistance and the 160-bit address keeps 80 bits, which
is the same position Bitcoin and Ethereum are in.

SA authenticates a principal in four places, and the table names each path as the
core implements it today.

| Principal | Today | Authentication path | After the scheme |
|---|---|---|---|
| User operation | P-256 signature, built-in route (validator 0) | `Helper.IsSignatureContract` | `PQValidator` through the validator route |
| Custody witness | P-256 key | `CheckWitness` on any script hash | PQ signature script |
| Governance proposer | custody | `CheckWitness` on custody | PQ signature script |
| Recovery guardian | P-256 key | `CheckWitness` quorum | one PQ signature script per guardian |

Every post-quantum signature here signs a SHA-256 digest (the operation digest,
the member digest or the transaction hash), so forgery by collision is bounded by
SHA-256 collision resistance, whatever the family.

**Consensus and accounts are one account system, not two designs.** There is a single address
scheme on chain, one public-key registry, one set of `schemeId` values and one batch of verify
primitives: a validator is one kind of account in that system, a consensus signature is one of its
uses, and a user transaction signature is another. A key registered once is usable at either entry
point. This book covers the account side; the protocol and core side (committee cache holding
`keyHash`, header verification reading the same registry, registration preceding election) is
section 11.1 of the consensus roadmap.

Three things are out of scope. State and transaction hashing are already hash-based. The
BLS12-381 native contract is not post-quantum, and SA does not use it.

**The storage and backup format of a post-quantum private key is out of scope.** None of the existing wallet key
formats can carry a post-quantum private key: the NEP-2 payload is exactly 32 bytes of encrypted key material, and
the NEP-6 `key` field is, by NEP-6's own wording, in NEP-2 format, so neither defines any meaning for a post-quantum
key — the `addresshash` salt is undefined for a post-quantum address, and 32 bytes is not a UOV-Is-pkc or ML-DSA-65
private key. Even where an algorithm can rebuild a private key from a 32-byte seed, NEP-2 states no seed-to-key
derivation and no place for the algorithm identifier. The curve-identification proposal for wallet key formats covers
ECDSA keys only and **does not cover post-quantum keys**. A separate proposal is needed for the post-quantum private
key format — `schemeId`, the source of the salt, and the seed-to-key derivation — and it is not part of this scheme.

## Complexity constraints

**Pricing is out of scope for this book.** The execution fee factor, the price of each primitive, the verification
budget shared by a transaction's witnesses and the storage price are platform parameters: they are set and adjusted
together with the implementation. The protocol design constrains complexity only, meaning the number of verifications,
the number of hash calls and the bytes. The byte limits were read from the core source; the ratio of hash work to
verification work was measured with the local probe on the core build this branch pins.

| Item | Value | Consequence |
|---|---|---|
| `CryptoLib.sha256`, 32-byte input, called from NeoVM, against `CheckSig` | one hash call is about two P-256 verifications (measured) | hashing in a contract is on the same order of work as verifying |
| `Helper.MaxVerificationGas` | one budget shared by all witnesses of a transaction | platform parameter; the design does not depend on its value |
| Witness invocation / verification script | 1024 / 1024 bytes | the 96-byte UOV-Is-pkc signature fits; the 3309-byte ML-DSA-65 signature does not |
| Transaction size limit | 102400 bytes | the largest transaction a node handles is unchanged |
| Contract storage value | 65,535 bytes | 1,041 bytes short of a UOV-Is-pkc public key: keys can only live in the native registry |
| Signature field / operation | 8192 / 16384 bytes | both UOV-Is-pkc and ML-DSA-65 objects fit |

A hash-based signature needs at least 500 hash calls with the shortest practical Winternitz parameter, about a thousand
P-256 verifications, each one a syscall; pure-NeoVM ML-DSA is worse: each Keccak permutation is thousands of hash
calls. Post-quantum verification must be native, and the witness must be able to carry the signature: with the
key in the registry, a witness is 208 serialized bytes. A hash-based
module is still installable today through the validator route (its signatures are verified under the Application
trigger, not bound by the witness script length); that is an emergency bridge, not the design.

## Design principles

1. **Algorithm-agnostic core.** The core keeps treating the signature field as
   opaque bytes and keeps routing through validators. Post-quantum cryptography is
   a module plus a primitive, never a new branch in the native contract.
2. **Crypto agility per key.** The scheme is a property of a key, not of the
   protocol; UOV-Is-pkc and ML-DSA-65 enter the core together, and changing
   algorithm afterwards needs no further fork.
3. **Hybrid first.** No account has to trust a new family alone on day one: the
   threshold policy already expresses "P-256 AND PQ" and "P-256 OR PQ".
4. **Address stability.** The proxy address never changes; migration is a
   credential rotation, not a move of assets.
5. **Reuse the standard.** The pqov UOV-Is-pkc parameter set and FIPS 204 are
   used unmodified, each with its test vectors; no home-grown scheme. A PQ key
   becomes an address the way a P-256 key does today, through a verification
   script: the script carries the key hash, and the key itself is registered on chain.

## Platform changes

Both changes ship under one hardfork flag, `HF_PostQuantum`, and are written up as one
[NEP draft](proposals/nep-cryptolib-post-quantum.mediawiki). The flag is opt-in, like `HF_SmartAccountV1` and
`HF_ImplicitBlockWitness`, and it is the same hard fork and the same account system as stages 2 and 3 of the consensus
roadmap: both sides need the same verify primitives and the same registry, so node operators do not upgrade twice for the
account side.

**Native primitive.** In Neo N3 the native syscall surface for cryptography is the
`CryptoLib` native contract; a `[ContractMethod]` there is callable from every
contract and every verification script, which is what a module and a witness
need. No separate `ApplicationEngine` interop is added.

| Method | Standard | Public key | Signature |
|---|---|---|---|
| `CheckSig` (unchanged) | ECDSA P-256 | 33 bytes compressed | 64 bytes |
| `uovIsPkcVerify` | UOV-Is-pkc, pqov parameter set (NIST additional-signatures round 3) | 66,576 bytes | 96 bytes |
| `mldsa65Verify` | FIPS 204, ML-DSA-65 | 1952 bytes | 3309 bytes |

Activation follows the `verifyWithEd25519` / `HF_Echidna` pattern. Before the flag
these methods fault. The price of each method (`CpuFee`) and the storage price of the registry are set by the core
together with the existing price table when it is implemented; this book gives no figure.
The verify methods are deterministic verifiers with constant-time comparisons, and they
are covered by the pqov known-answer vectors and the NIST ACVP vectors in the core tests.

**Public-key registry.** A UOV-Is-pkc public key is 66 KB and does not fit a verification script, while a NEO
address is the hash of that script; so the key and the address are separated: `registerPqKey(schemeId, publicKey)`
stores the key in the storage of `CryptoLib` and returns `keyHash = SHA-256(U8(schemeId) ‖ publicKey)`;
`pqVerifyByKeyHash(message, keyHash, signature)` fetches the key by hash and dispatches on the scheme. The registry
is append-only, anyone may register, and a key is stored once for the whole chain. The registry lives in `CryptoLib`
(decided; no separate native contract): a post-quantum signature script has a single contract call, and only with the
registry in the same contract does one call look up and verify, with the address derived offline from the script template
alone. The witness limits, header and consensus witnesses, and the transaction size limit (102400 bytes) do not change.

The behavior of `CheckSig` and the existing hash methods, and the
RIPEMD160(SHA256(script)) address derivation, do not change.

**`schemeId` and the ECDSA curve identifier are separate namespaces and MUST NOT be interchanged.** `0x01`/`0x02`
here select a post-quantum algorithm; `NamedCurveHash` (and the curve identifier used in wallet key formats) uses
22/23 to select an ECDSA curve. Both are one byte and both name an algorithm, so they have to be declared mutually
exclusive: one number means one thing platform-wide only if the other namespace is declared as well.

## Signature encoding

The operation's signature field (field 11) is opaque to the core; the blob is
defined by the module and is the same byte layout for both families: a fixed
layout, not a serialized array.

| Offset | Size | Field | Meaning |
|---|---|---|---|
| 0 | 1 | `keyIndex` | 0-15: the key's slot in the validator instance |
| 1 | n | `signature` | the raw signature, exact length for the scheme recorded in that slot |

The scheme id is not in the blob: the module reads it from the slot record it looks up by `keyIndex`, so the
signature length must match the scheme recorded in that slot or the operation is rejected.

The public key never travels in the operation: a key is registered in the key registry once when it is added, and
the module records its hash per `keyIndex`. A blob is 97 bytes (UOV-Is-pkc) or 3,310 bytes (ML-DSA-65).
The module verifies a 32-byte message in the pure mode of its scheme: the
operation digest on a standalone route, the member digest (which adds the
member's module id and credential generation) under a policy, exactly as the
P-256 leaves do. The operation digest already binds validator, generation, epoch
and nonce, so the blob adds no binding of its own. Under a composite policy the
existing envelope stays `[[memberId, blob], ...]` in the NeoVM binary
serialization (measured): 177 bytes for P-256 + UOV-Is-pkc, 3,392 bytes for P-256 + ML-DSA-65 and
3,425 bytes for UOV-Is-pkc + ML-DSA-65, all inside the 8192-byte field. **The member count is a hard
constraint: an ML-DSA-65 blob is 3,310 bytes and `SignatureBytesMax` is only 8,192 bytes, so a threshold
policy can hold at most two ML-DSA-65 members** (measured 6,640, still inside the limit; three members
measure 9,959 and overflow). A UOV-Is-pkc blob is only 97 bytes, so ten
all-UOV members measure 1,042 bytes, far below the limit. Wallets and SDKs must check the total
field length against each member's actual `schemeId` when building a threshold policy, not just the member
count.

## Module and signature script

**PQValidator** is a validator module (`thresholdMemberEligible: true`), one
instance per account with sixteen key slots.

| Method | Call flags | Behavior |
|---|---|---|
| `onInstall(accountId, moduleId, moduleType, initData)` | write | `initData` is `[]` or one `addKey` command |
| `configure(accountId, moduleId, moduleType, configData)` | write, core configuration frame only | `addKey` / `revokeKey` commands; the only key-management surface, so keys change through the governed path like a `P256Validator` key (planned; does not exist in any build yet) |
| `validateUserOp(accountId, digest, operation)` | read-only | resolves its own instance, parses the blob, asserts the key is live, calls `pqVerifyByKeyHash`, returns `bool` |
| `onUserOpComplete(accountId, operation, result)` | write | authenticates the core caller only; both families are multi-use, nothing is consumed |

The core calls `validateUserOp` with `CallFlags.ReadOnly`, so validation writes
nothing and consumes nothing. Replays are stopped by the core's nonce channel and
by the operation digest, not by the module. The normative profile, command
arrays, storage layout and events are in the
[design note](proposals/SMARTACCOUNT-POST-QUANTUM.md).

**PQ signature script** is the post-quantum counterpart of Neo's signature
contract: a verification script that embeds one key hash, builds the platform's
sign data `U32LE(network) ‖ transactionHash` and calls `pqVerifyByKeyHash`. Nothing is
deployed; the address is the script hash, so each key has
its own address, and `CheckWitness` accepts it unchanged as custody, guardian,
module admin, recovery authority or transaction sender. The signature is bound
to one transaction on one network and cannot be replayed. The verification script
is 108 bytes, the invocation script 98 bytes, 206 bytes of script in total and 208 bytes serialized, far inside the current 1024-byte limit; each
witness verifies with one registry lookup, one native verification and one contract call. The key has to be
registered and confirmed in an earlier transaction. This script carries UOV-Is-pkc only; the ML-DSA-65 signature
exceeds the invocation-script limit, so the backup family uses the validator route. Embedding the key in the script
(UOV-Is-pkc does not fit) and a deployed `verify` contract per key (an extra deployment, and an address that is not
derived from the template offline) were both rejected.

**Hybrid policy** is the existing `ThresholdPolicyModule` with the roster
`[MultiSigValidator (P-256), PQValidator]`, weights 1 and 1. A quorum of 2 is an
AND; a quorum of 1 is an OR. No change to the module or the core. The AND holds
only when the policy is the account's required validator, set in the same
governed batch; otherwise the built-in route or the PQ leaf alone would still
authorize an operation.

**Module discovery.** The profile schema's `capabilities` object is closed, so the
signature family is not a profile field. A wallet identifies the signer by the
module's code hash, as it does for every standard module; the SDK ships the signer
next to the known code hashes. An encoding change is a new code hash, never an
in-place update.

## Routes and administrative authority

The built-in route (validator 0) stays P-256 by specification, so a post-quantum
account is a validator-only account: its custody is a PQ signature script,
`IsSignatureContract` is false, the built-in route rejects it, and every operation
takes the validator route. Administrative calls (account creation, freeze,
credential revocation, governance proposals, recovery requests) still require the
custody witness, which the PQ signature script satisfies. Governance proposals,
confirmations and recovery requests keep their time locks; only the address that
signs them changes.

**The built-in route is not an entry point for any ECDSA curve.** It accepts only the 40-byte script shape
`Helper.IsSignatureContract` recognizes and decodes the 33-byte public key in it as secp256r1; the script bytes
carry no curve marker, so a secp256k1 custody cannot take validator 0 and has to install a validator module that
calls `CryptoLib.verifyWithECDsa(..., secp256k1SHA256)`. An implementer adding a secp256k1 validator must not
assume the built-in route follows the curve.

## Migration

The core has one entry that changes custody: `resetAccount`, reachable only
through the recovery module after its delay (7 to 90 days). The recovery module
reinstalls the account's composition with empty install data, so validator keys,
the policy roster, the recovery policy and hook settings are gone after a reset,
and the built-in route is on again. That fixes the order:

1. **Hybrid on.** Install `PQValidator`, then through the governance path enrol
   the policy `[P-256 member, PQ member]` with quorum 2 and set it as the required
   validator. Every operation carries both signatures; the address and the
   history do not change. A recovery seat with a configured policy must exist,
   because step 2 needs it.
2. **Custody to PQ.** Three transactions. The current custody and the PQ
   signature script both witness `beginRecovery`; the configuration is frozen
   until it executes, and operations continue under the hybrid policy. After the
   delay anyone calls `executeRecovery`: custody is the PQ address and the
   account is closed, because no validator holds a key and the built-in route
   rejects the PQ custody. The PQ custody then proposes one governance batch
   (the `PQValidator` key, the recovery policy, hooks) and confirms it after 24
   hours. From that block the account is PQ-only; the P-256 key is dead as a
   signer.
3. **Guardians to PQ.** Each guardian address and the recovery authority move to
   their own PQ signature scripts through the governed recovery configuration.

A new account skips all of this, in two transactions. **The first registers the custody key only** (about 66 KB),
and it has to be confirmed first because custody is a PQ signature script and witnesses are verified before any
script of the transaction runs. **The second is `createAccount`** with the PQ custody address, installing
governance, recovery and `PQValidator` with its first validator key -- that `addKey` registers the validator key
inside the same transaction and needs no separate transaction of its own. When custody and the validator share one
key, `addKey` returns the same `keyHash` idempotently and the chain keeps a single copy.

The order is a deadline, not a preference: public keys in confirmed transactions
stay attackable after a CRQC exists, and a P-256 custody key is enough to start a
recovery, so steps 1 and 2 must be finished before that date. The Ethereum
Foundation's estimate of 8 to 12 years from 2026 is the planning horizon. If a
CRQC arrives early, the hash-based bridge (at least 500 hash calls per verification, through the
validator route) buys time for accounts that have not migrated; it is not a
destination.

**Custody addresses and the rekey registry.** The rekey registry (adopted, with a core reference implementation) lets a
standard account change keys while keeping its address. For a smart account the consequence depends on the target kind:
after a rekey to a smart-account proxy (kind=1) the address's witness is only that account's admission and no longer a
signature, so as the custody address of any account it can no longer start a freeze, a credential revocation, a
governance proposal or a recovery request; after a rekey to a verification contract (kind=0) the witness is decided by
that contract's `verify`, and whether custody still works depends on that contract. The order is therefore rotate custody
first and rekey the old custody address afterwards, and `resetAccount` refuses a custody address whose `getRekey` returns
kind=1 (pending or effective). Details are in section 3.8 of the rekey registry specification.

**Risk and exit path.** The primary family, UOV-Is-pkc, is still in NIST additional-signatures round 3 and is not
standardized. The exit path needs no account migration: ML-DSA-65 enters the core in the same batch, so an account can
register a `0x02` key with `addKey` at any time and move custody, guardians or its policy to it without changing its
address; the registry is append-only, so even if UOV-Is-pkc is dropped in the review, registered keys are not invalidated
and the ledger does not fork; a third algorithm is one more `schemeId` row plus one core primitive, which is a hardfork,
while the blob layout and the module interface stay as they are. **The choice is one decision, not two**: consensus and
accounts use the same `schemeId` values and the same primitives, so the core needs one hardfork only, and both entry points
take the same exit path when the algorithm changes.

## Roadmap

| Milestone | Delivers | Gate |
|---|---|---|
| M0 | `uovIsPkcVerify`, `mldsa65Verify`, key registry, `HF_PostQuantum` (opt-in, same hardfork as consensus stages 2 and 3), pqov and ACVP vectors | core unit tests; known-answer vectors pass; registry and witness replay tests |
| M1 | `PQValidator`, PQ signature script builder (key-hash template), key registration and address derivation, profile and ABI registration, blob v1 constants | module unit and integration tests |
| M2 | SDK: UOV-Is-pkc and ML-DSA-65 signers, blob encoder, hybrid policy builder; wallet two-prompt UX | SDK tests; end-to-end hybrid operation on the local chain |
| M3 | Re-key runbooks; custody, guardian and recovery migration rehearsed | rehearsal receipt on a mainnet-like settings file |
| M4 | dBFT validator signatures to UOV-Is-pkc: committee cache holds `keyHash`, header verification reads the same registry, registration precedes election | core; same registry as M0, see consensus roadmap stages 2 and 3 |

## Comparison with other chains

(Updated 2026-12-04. Full evidence in the [design note](proposals/SMARTACCOUNT-POST-QUANTUM.md).)

**Whether post-quantum means a new address protocol depends on whether the address encodes the key type.**

| Chain | What fixes the address | Can a standard account keep it | Move assets? | Status (2026-12-04) |
|---|---|---|---|---|
| Bitcoin | Script template | No: needs a new output type (BIP-360) | Yes; BIP-361 proposes a deadline for old signatures | All drafts; nothing activated on mainnet |
| Ethereum | EOA address = public-key hash | Not by changing the key; yes through EIP-7702 delegation | No | Mainnet transactions are still ECDSA only |
| OP / Superchain | Same as Ethereum | Same | No | Commitment to deprecate ECDSA EOAs by January 2036 |
| BNB Smart Chain | Same as Ethereum | Planned for phase 2 | No | Precompile and smart accounts first; testnet targeted around January 2027 |
| Algorand | Account address = public-key hash | Yes (rekey) | No | Falcon-1024, live, 3x fee |
| Neo (this design) | Address = hash of the verification script | SA accounts yes; standard accounts once the rekey registry (adopted) is effective | SA accounts no; standard accounts once for now | Design, not implemented; the rekey registry has a C# prototype |

The route by which a standard account upgrades in place is the rekey registry (adopted 2026-12-04; specification in `neo-native-core/docs/account-rekey-registry.zh-CN.md`): register once with the old key, it takes effect in about a day, the address stays and the old key is void. It is a tool for proactive migration, not for recovery from theft.

Bitcoin's address is a script template, so it needs a new output type and every holder moves coins. Ethereum-style EOA
addresses are derived from the public key, so a new key is a new address, and only delegation to a smart account
(EIP-7702) or protocol-level key registration gets around it. Algorand's native post-quantum accounts use a new address
format, and old addresses are kept through rekey. A NEO address is the hash of the verification script and never
encoded the key type: no new address format, no new address version byte, and no change to address parsing for
exchanges or explorers. Only the content of the script and the size of the witness change.

This design has the architecture of Ethereum and BNB: opt-in per account through account abstraction, no mandatory
change for existing SA accounts, UOV-Is-pkc as the primary family with ML-DSA-65 as backup. The differences are in SA's favor on structure and
in the others' favor on execution. SA already has the opaque signature field and the composite policy, so
the hybrid step needs no new contract standard; the primitive is a native contract
method rather than an EVM precompile; the address format does not change. Ethereum has precompile drafts
and a consensus plan, BNB has a phased roadmap and a testnet date, Algorand is live;
SA has this design and the measured facts that forced it.

## References

* FIPS 204, Module-Lattice-Based Digital Signature Standard (ML-DSA).
* The UOV signature proposal and the pqov reference implementation (UOV-Is-pkc parameter set); NIST additional
  signatures, round 3 (14 May 2026).
* RFC 8391 (XMSS), RFC 8554 (LMS): the hash-based bridge family.
* EIP-8051: precompile for ML-DSA signature verification (Ethereum, draft); EIP-7702: Set Code for EOAs (Ethereum, live).
* BIP-360: Pay to Quantum Resistant Hash (Bitcoin, draft); BIP-361: Post Quantum Migration and Legacy Signature Sunset (Bitcoin, draft).
* BEP-713: BNB Smart Chain post-quantum security roadmap; BEP-736: post-quantum verification precompile (both proposals).
* Algorand developer docs, "Post-Quantum Accounts" (rekey, salted addresses, fees).
* [SMARTACCOUNT-POST-QUANTUM.md](proposals/SMARTACCOUNT-POST-QUANTUM.md): the design note with the work list.
* [nep-cryptolib-post-quantum.mediawiki](proposals/nep-cryptolib-post-quantum.mediawiki): the NEP draft for the two platform changes (verify primitives and key registry).
* [nep-wallet-curve-identification.mediawiki](proposals/nep-wallet-curve-identification.mediawiki): the proposal for the ECDSA curve identifier in wallet key formats (ECDSA keys only; it does not cover post-quantum keys).
* Consensus post-quantum migration roadmap: `neo-native-core/docs/pqc-consensus-roadmap.zh-CN.md` (Chinese).
