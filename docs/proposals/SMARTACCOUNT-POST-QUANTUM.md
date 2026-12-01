# SmartAccount post-quantum scheme

> **Status (2026-11-30): design, nothing implemented.** No module, script template or
> core change named here exists in this repository yet. The numbers under
> "Measured on the current core" were taken with the local gas probe
> (`.work/pq-gas-probe` in the workspace root, outside this repository) against the
> core build that this branch pins. The design was audited on 2026-11-30 against the
> live core and module sources; every limit, price and module behavior quoted below
> was read from that code.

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

Out of scope: block headers and dBFT consensus (a Neo platform decision, the same
class of work as Ethereum's leanXMSS), state and transaction hashing (already
hash-based), the BLS12-381 native contract (not post-quantum, unused by SA).

## Measured on the current core

Every syscall and native price is multiplied by the execution fee factor (30 by
default); the figures below are what a transaction is charged.

| Item | Value | Consequence |
|---|---|---|
| `System.Crypto.CheckSig` (P-256) | 0.0098304 GAS (`CheckSigPrice` 32768 × 30) | today's reference |
| `CryptoLib.sha256` on 32 bytes, called from NeoVM | 0.0202839 GAS | one hash call costs about two P-256 verifications |
| 600 such calls in one script | 12.17 GAS | the cost is linear |
| `Helper.MaxVerificationGas` | 1.5 GAS, one budget shared by all witnesses of a transaction | every witness script must fit in what the others leave |
| `Witness.MaxInvocationScript`, `Witness.MaxVerificationScript` | 1024 bytes each | no witness can carry a 3309-byte signature |
| Network fee per byte | 1000 datoshi (0.00001 GAS) | a 3.3 KB signature costs 0.033 GAS in bytes alone |
| Storage price | 100000 datoshi (0.001 GAS) per byte | storing one 1952-byte public key costs about 2 GAS |

A hash-based signature needs at least 500 hash calls even with the shortest
practical Winternitz parameter (67 chains of 16, plus the Merkle path): about 10 GAS,
almost seven times the verification budget. Pure-NeoVM ML-DSA is also infeasible
(each Keccak permutation costs thousands of hash-priced syscalls). Two conclusions
follow. First, post-quantum verification must be a native primitive. Second, the
primitive alone protects only the validator route: every custody, guardian and
authority check in SA is a `CheckWitness`, and a witness on this core cannot carry
a post-quantum signature, so the witness capacity must change in the same
hardfork. A hash-based module remains technically installable today through the
validator route (no verification budget there) at about 10 to 14 GAS per
operation, which is acceptable only as a temporary emergency bridge, not as the
design.

## Layer 0 - platform changes (core, hardfork-gated)

The core is ours to change. Two changes ship under one hardfork flag (referred to
below as `HF_PQ1`; the final name is assigned with the core release). Both are
written up as a NEP draft,
[nep-cryptolib-post-quantum.mediawiki](nep-cryptolib-post-quantum.mediawiki).

**Native primitive.** In Neo N3 the native syscall surface for cryptography is the
`CryptoLib` native contract: a `[ContractMethod]` there is callable from every
contract and from every verification script, which is exactly what a module and a
witness need. No separate `ApplicationEngine` interop is added.

* `mldsa65Verify(byte[] message, byte[] publicKey, byte[] signature) -> bool`,
  FIPS 204 ML-DSA-65 (NIST level 3; public key 1952 bytes, signature 3309 bytes), pure
  mode over `message`. C# implementation, deterministic verification, constant-time
  comparisons. The parameter order follows the existing `verifyWithEd25519`.
* `slhDsaSha2_128sVerify(byte[] message, byte[] publicKey, byte[] signature) -> bool`,
  FIPS 205, as the fallback family with a different
  security assumption (hash-based; public key 32 bytes, signature 7856 bytes). Add
  it in the same hardfork so a wallet can choose the family per key.
* Activation follows the `verifyWithEd25519` / `HF_Echidna` pattern. Before the
  flag both methods fault; the rest of `CryptoLib` is unchanged.
* Pricing, fixed by this design and measured once the primitive exists: both
  methods declare `CpuFee = 1 << 17`, four times `CheckSig` (`1 << 15`). A call is
  charged `CpuFee` × execution fee factor: 3,932,160 datoshi, 0.0393216 GAS, at
  the default factor 30. The rule for the measurement: the price is the measured
  CPU multiple of an ECDSA verification, rounded up to the next power of two, and
  it never goes below four units, so a cheaper implementation cannot turn the
  primitive into a gas oracle.

**Witness capacity.** For transaction witnesses `Witness.MaxInvocationScript`
rises from 1024 to 8192 bytes and `Witness.MaxVerificationScript` from 1024 to
4096 bytes. Before the flag a transaction with a longer witness script is
invalid, as today. `Transaction.MaxTransactionSize` (102400 bytes) and the fee
per byte do not change, so the largest transaction a node handles is the same and
every extra byte is paid for.

Hash prices, `CheckSig`, `Helper.MaxVerificationGas` (1.5 GAS) and the address
derivation RIPEMD160(SHA256(script)) do not change. Both signatures and both
public keys fit the operation limits (signature field 8192 bytes, operation 16384
bytes), so the SmartAccount native contract itself is not changed.

## Layer 1 - signature blob (module-defined encoding of the operation signature field)

The core treats the signature field (operation field 11) as opaque. Blob v1 is a
fixed byte layout, not a serialized array, so the module pays no deserializer:

| Offset | Size | Field | Rule |
|---|---|---|---|
| 0 | 1 | `schemeId` | 1 = ML-DSA-65, 2 = SLH-DSA-SHA2-128s; any other value is rejected |
| 1 | 4 | `keyIndex` | big-endian, 0-15: the key's slot in the validator instance |
| 5 | n | `signature` | exact length for the scheme: 3309 or 7856 bytes |

A blob is therefore 3314 bytes (ML-DSA-65) or 7861 bytes (SLH-DSA). The public
key never travels in the operation; it is stored once per `keyIndex`.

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

**Composite envelope.** On a threshold route the signature field is the existing
member list `[[memberModuleId, blob], ...]` (strictly ascending member ids, 1-10
entries), serialized with the NeoVM binary serializer (`StdLib.serialize`); each
leaf picks its own entry. The serializer adds a few bytes per entry, so the field
is 3396 bytes for P-256 + ML-DSA-65 and 7943 bytes for P-256 + SLH-DSA, and both
fit the 8192-byte limit. ML-DSA-65 + SLH-DSA in one operation (about 11.2 KB)
does not fit: a policy can hold both members, but one operation can carry only
one of the two signatures next to a P-256 one.

**Scheme registry (closed).** `0x01` ML-DSA-65, `0x02` SLH-DSA-SHA2-128s;
`0x00` and `0x03`-`0xFF` are invalid. A new family is a new registry row and a
new module code hash with the same blob layout; an assigned id is never reused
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
| `validateUserOp(accountId, digest, operation)` | read-only (`CallFlags.ReadOnly`) | authenticates the core caller and resolves its own instance with `getAuthorizedModuleId` (member phase first, then validation phase), as every shipped validator does; asserts a 32-byte digest, picks its entry when routed under a policy, parses the blob, asserts exact lengths and a live key, calls the Layer-0 primitive, returns `bool`; never writes |
| `onUserOpComplete(accountId, operation, result)` | write | authenticates the core caller only; both families are multi-use, so nothing is consumed |
| `getKey(accountId, moduleId, keyIndex)` | safe | `[schemeId, publicKey]`, or empty when the slot is empty |
| `getKeyIndexes(accountId, moduleId)` | safe | the live slots, ascending |

Configuration commands (`configData` is one of them):

* `["addKey", keyIndex, schemeId, publicKey]` - `keyIndex` 0-15, `schemeId` 1 or
  2, `publicKey` exactly 1952 or 32 bytes for the scheme; an occupied slot is
  refused (`SA_OPERATION_MALFORMED`).
* `["revokeKey", keyIndex]` - clears the slot; the last live key cannot be
  revoked this way (`SA_OPERATION_MALFORMED`). The core's `revokeModuleCredentials`
  action remains the way to kill every key of the instance at once.
* `[]` - a byte-for-byte no-op, so a generic configure call never faults.

Storage: `0x01 ‖ accountId (20) ‖ moduleId (8, big-endian) ‖ keyIndex (1) →
[schemeId, publicKey]`; the instance's keys are removed by `onUninstall`. Events
(module-emitted, metadata only, never key bytes): `PQKeyAdded(accountId, moduleId,
keyIndex, schemeId)` and `PQKeyRevoked(accountId, moduleId, keyIndex)`. A
rejection in `validateUserOp` returns `false`, which the core reports as
`SA_VALIDATION_REJECTED`; the module defines no error code of its own.

**PQ signature script** (one per key; a verification script, not a deployed
contract and not a module). It is the post-quantum counterpart of Neo's signature
contract: the account address is the script hash, the script travels in the
witness, and nothing is deployed or stored. The verification script embeds the
public key, builds the platform's sign data and calls the Layer-0 primitive; the
invocation script pushes the signature:

```text
invocation    PUSHDATA2 <signature>
verification  PUSHDATA <publicKey>
              SYSCALL System.Runtime.GetNetwork
              PUSHINT64 0x100000000  ADD  PUSH4  LEFT      ; U32LE(network)
              SYSCALL System.Runtime.GetScriptContainer
              PUSH0  PICKITEM                              ; transaction hash
              CAT                                          ; 36-byte sign data
              PUSH3  PACK                                  ; [message, publicKey, signature]
              PUSH0                                        ; CallFlags.None
              PUSHDATA1 "mldsa65Verify" | "slhDsaSha2_128sVerify"
              PUSHDATA1 <CryptoLib hash>
              SYSCALL System.Contract.Call
```

The signed message is `U32LE(network) ‖ transactionHash`, the same 36 bytes a
P-256 witness signs, so a signature is bound to one transaction on one network
and cannot be replayed. The message never comes from the witness. The script is
2025 bytes for ML-DSA-65 and 112 bytes for SLH-DSA; a full witness is 5343 or
7975 bytes. `CheckWitness` accepts the address unchanged for custody, guardians,
the module admin, the recovery authority and the transaction sender. Verification
costs about 0.05 GAS (the primitive plus one `System.Contract.Call`), so the
sixteen signers a transaction may have fit the shared 1.5 GAS budget. A deployed
`verify` contract per key was rejected: it costs at least 10 GAS to deploy plus
about 2 GAS to store the key, carries update and destroy authority, and its
address cannot be derived offline.

**Hybrid policy** - the existing `ThresholdPolicyModule` with the roster
`[MultiSigValidator instance (P-256 key), PQValidator instance]`, weights 1 and
1. Quorum 2 is an AND (both signatures required); quorum 1 is an OR (either
key). Both leaves satisfy the core's member rules (validator instance,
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

A new account is created directly in this shape: one `createAccount` call with
the PQ custody address and its witness, whose install actions carry the
governance module, the recovery module and `PQValidator` with its first key as
`initData`. The built-in authorization flag starts on and is inert for this
custody; a governed action turns it off. No migration applies to it.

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

## Gas budget

Figures at the default policy (execution fee factor 30, 1000 datoshi per byte,
100000 datoshi per stored byte). The byte fee is the larger half of every
post-quantum cost.

| Path | Verification | Bytes | Bound |
|---|---|---|---|
| standalone ML-DSA-65 operation | one native verification, 0.0393 GAS | 3314-byte field, 0.033 GAS | the core's existing per-operation cost is added; receipt at M1 |
| hybrid P-256 + ML-DSA-65 operation | one native verification + the P-256 leaf (0.0098 GAS) | 3396-byte field, 0.034 GAS | 8192-byte signature field |
| hybrid P-256 + SLH-DSA operation | one native verification + the P-256 leaf | 7943-byte field, 0.079 GAS | 249 bytes under the field limit |
| ML-DSA-65 witness (custody, guardian, authority, sender) | about 0.05 GAS | 5343 bytes, 0.053 GAS | 1.5 GAS shared by all witnesses of the transaction |
| SLH-DSA witness | about 0.05 GAS | 7975 bytes, 0.080 GAS | same budget; twelve such witnesses fill the 102400-byte transaction |
| key enrolment, once per ML-DSA-65 key | - | about 2 GAS of storage in `PQValidator`, and about 2 GAS more for the governance intent that carries it | a 32-byte SLH-DSA key costs under 0.1 GAS |
| hash-based emergency bridge | 10 to 14 GAS per operation | - | validator route only, no verification budget there |

## What is missing (the complete work list)

| # | Item | Where | Layer |
|---|---|---|---|
| 1 | `mldsa65Verify` and `slhDsaSha2_128sVerify` in `CryptoLib`, hardfork flag, measured prices | core (SA branch only) | 0 |
| 2 | Witness capacity (8192 / 4096 bytes for transaction witnesses) under the same flag | core (SA branch only) | 0 |
| 3 | NIST ACVP test vectors wired into the core tests | core fork | 0 |
| 4 | `PQValidator` module + unit and integration tests | `contracts/plugins/validators` | 2 |
| 5 | PQ signature script builder + witness tests (replay across transactions and networks) | `sdk`, core tests | 2 |
| 6 | Profile and ABI registration (digests come from the compiled manifest; the specification is the Layer-2 section above) | `docs/proposals/smartaccount-module-abis.md`, profile schema | 2 |
| 7 | Blob v1 constants for the SDK (the normative text is Layer 1 above and SA-MODULE-PROTOCOL §5) | `sdk` | 1 |
| 8 | SDK: ML-DSA signer, blob encoder, hybrid policy builder | `sdk` | 4 |
| 9 | Wallet: hybrid signing UX (two prompts), key import | `frontend` | 4 |
| 10 | Re-key drill for custody and guardians, against the runbook in the migration section | docs | 4 |
| 11 | Gas budget for a PQ operation on mainnet-like settings | benchmark receipt | 4 |
| 12 | dBFT validator signatures | Neo platform, outside SA | - |

## Comparison with Bitcoin and Ethereum

Bitcoin's BIP-360 (P2QRH) is a new output type committing to a hash of a PQ public
key; still a draft, no activation date, and every holder must move coins to new
addresses. Ethereum's roadmap (four hard forks to 2029) migrates EOAs to smart
accounts through EIP-7702 and adds an ML-DSA precompile (EIP-8051). This scheme is
the Ethereum architecture: opt-in per account through account abstraction, no
mandatory change for existing accounts, ML-DSA-65 as the primary family.
The differences: SA already has the opaque signature field and the composite policy,
so the hybrid step needs no new contract standard; the primitive is a native
contract method rather than an EVM precompile; the address never changes; the
witness limits (1024-byte scripts, one 1.5 GAS verification budget) are
constraints Ethereum does not have, and they are the reason the platform change
has two parts and the hash-based bridge is not the primary design.
