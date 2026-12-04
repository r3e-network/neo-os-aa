# Neo Smart Account Post-Quantum Scheme · English speaker script

Companion deck: `Neo-Smart-Account-Post-Quantum-en-US.pptx` (16 pages, 16:9). The notes of every page are also written into the PPT speaker notes.

## Usage

- **About 19 minutes**: for security architects, core developers and auditors.
- Notes are organized per page; page numbers match the deck footer; suggested seconds are in parentheses.
- This deck has no animation clicks: one page turn per page.
- This is a design; apart from the measured ratios nothing is implemented. Baseline: `docs/proposals/SMARTACCOUNT-POST-QUANTUM.md`, `docs/SA-POST-QUANTUM.md`; measurements from `.work/pq-gas-probe`. Every number comes from these two documents and the measurements; where other documents disagree, the design note wins. The design carries no prices: the execution fee factor, primitive prices and the verification budget are set by the platform when the work is implemented.

## Three sentences to remember before starting

1. Two platform changes, one hardfork: two native CryptoLib verifiers and the key registry.
2. Post-quantum = module + primitive: PQValidator covers operations, the PQ signature script covers witnesses, and the SmartAccount native contract is unchanged.
3. Migration keeps the address: hybrid first, then custody, then guardians follow.

## Page by page

### Page 1 · Cover (about 30 s)

Hello everyone. Today's topic is the Smart Account post-quantum scheme. This is a design: apart from the measured ratios, nothing is implemented yet.

The scheme fits in one sentence: two changes in the platform, two artifacts at the account layer, and a migration that never changes the address. The algorithm chosen for now is UOV-Is-pkc, the same one as for consensus signatures.

### Page 2 · Three sentences (about 70 s)

Let me state the scheme in three sentences. First, the SA core never reads the signature field and every policy is a module, so post-quantum needs no new account standard; it is a module plus a primitive.

Second, the platform changes in two places, and that conclusion comes from complexity. On the current core one SHA-256 call is about two P-256 verifications of work, and verifying a pure-contract hash signature takes more than five hundred hash calls, about a thousand P-256 verifications, so verification must be a native primitive; a UOV-Is-pkc public key is 66 KB against a 1024-byte script limit, so the key goes into an on-chain registry.

Third, migration keeps the address: hybrid first, then custody becomes a post-quantum signature script, then guardians follow. The rest follows that order.

### Page 3 · Threat (about 80 s)

Shor's algorithm breaks every elliptic-curve signature, so P-256, custody keys and guardian keys are all included; Grover's algorithm only halves the security of hashes, so address derivation and Neo's state hashing are unaffected.

SA authenticates a principal in four places: user operations, the custody witness, governance proposers and recovery guardians. The last column of the table shows each path after the scheme: user operations go through the PQ validator module; the other three all use a PQ signature script.

The key point: consensus and accounts are not two designs but one account system. There is a single address scheme on chain, one public-key registry, one set of schemeId values and one batch of verify primitives; a validator is one kind of account in that system, and a consensus signature is one of its uses. The committee cache holds the 32-byte keyHash and header verification reads that same registry, so once a validator's consensus key is registered, the same keyHash can sign block headers and also serve as an account's custody or guardian key. The registry is therefore on the consensus verdict path and must stay append-only, while authority remains with the committee cache and NextConsensus: registering a key grants nothing.

### Page 4 · Complexity (about 90 s)

This page is the foundation of the whole scheme. One point first: the design stage carries no prices. The execution fee factor, primitive prices and the verification budget are platform parameters, adjustable with the implementation, so this page is about complexity only. One SHA-256 call from the NeoVM is about two CheckSig calls of work, measured; verifying a hash-based signature takes at least five hundred hash calls, about a thousand P-256 verifications at that ratio. The figure on the right is new: a UOV-Is-pkc public key is 66 KB, and a witness script holds 1024 bytes.

Four conclusions follow. The complexity of a hash signature is simply there: a price can be adjusted, that complexity cannot, so verification must be a native primitive. Pure-NeoVM lattice verification needs thousands of hashes per Keccak permutation, which is infeasible. A hash-signature module on the validator route runs, but every verification is still more than five hundred hash calls, so it is an emergency bridge only.

The fourth fixes the shape of the scheme: the key does not fit a verification script, so it lives in an on-chain registry and the address references only its hash. So the platform changes in two places, in one hardfork; the witness limits do not move.

### Page 5 · Scheme overview (about 70 s)

The scheme has five layers. Layer zero is the platform changes: two CryptoLib verifiers plus a key registry, hardfork-gated. Layer one is the signature blob encoding. Layer two is the two artifacts: the PQ validator module and the PQ signature script.

Layer three is routing: post-quantum accounts take the validator route only. Layer four is the SDK and wallet.

The two columns compare what changes in the platform and at the account layer. The platform changes in those two places only; CheckSig and the existing hash methods, the transaction size, address derivation and the witness limits stay, and prices are out of scope. The account layer gains one module and one signature script that needs no deployment; hybrid reuses the existing threshold policy module; the SmartAccount native contract, governance, recovery and time locks are untouched.

### Page 6 · Platform changes (about 100 s)

In Neo N3 the native surface for cryptography is the CryptoLib native contract. Its methods can be called by any contract and any verification script, which is exactly what a module and a witness need, so no extra ApplicationEngine interop is required.

Two verifiers: UOV-Is-pkc is the primary scheme, with the pqov parameter set, a 66,576-byte public key and a signature of only 96 bytes; ML-DSA-65 is the backup, FIPS 204, a 1952-byte public key and a 3309-byte signature. Putting both into the core is deliberate: the scheme is a property of each key, so moving from UOV to ML-DSA later is a module and wallet matter with no further fork. UOV-Is-pkc is not standardized yet, and the exit path is the backup that ships with it: an account moves to 0x02 with addKey, the address does not change and the ledger does not fork.

The second change is the key registry, in the same contract, and this is decided: no separate native contract. A signature script has a single contract call, so only the same contract lets one call look up and verify and keeps the address derivable offline from the script template. registerPqKey stores the key and returns its hash; pqVerifyByKeyHash fetches the key by hash and verifies with the right scheme. The registry is append-only, and a key is stored once for the whole chain.

Activation goes through the hardfork flag HF_PostQuantum, opt-in and shared with stage 3 of the consensus roadmap, in the verifyWithEd25519 pattern. Prices are not fixed in this design; the verifiers are covered by the pqov known-answer vectors and the NIST ACVP vectors.

One boundary on namespaces is worth stating: schemeId 0x01 and 0x02 select a post-quantum algorithm, while NamedCurveHash uses 22 and 23 to select an ECDSA curve. Both are one byte and both name an algorithm, so the specification says they must not be interchanged: one number means one thing platform-wide only if the other namespace is declared as well.

### Page 7 · Witness anatomy (about 80 s)

This page shows how a witness is built. A witness is two scripts: the invocation script pushes the signature onto the stack, and the verification script embeds the key hash, builds the signed message and calls pqVerifyByKeyHash, which fetches the key from the registry. Together they are 206 bytes of script, 208 serialized, far inside the 1024-byte limit, so the witness capacity does not change.

The comparison bar below shows why UOV only: an ML-DSA-65 signature is 3309 bytes, 3311 in an invocation script, 2287 bytes over the limit. So the backup scheme uses the validator route only, and a custody address uses UOV-Is-pkc.

Two points: the key has to be registered, and confirmed before the transaction that uses it, because witnesses are verified before any script runs; and each witness verifies with one registry lookup, one native verification and one contract call.

### Page 8 · Signature blob (about 70 s)

The core treats field 11 of the operation as opaque bytes; the module defines the blob. It is not a serialized array but a fixed byte layout: a one-byte keyIndex, then the exact-length raw signature; the scheme id is not in the blob, the module reads it from the slot record by keyIndex. A UOV-Is-pkc blob is only 97 bytes; ML-DSA-65 is 3,310. The public key never travels with the operation: it is in the registry, and the module records its hash per keyIndex.

What is signed is a 32-byte digest in pure mode: no pre-hash, no context string. On a standalone route it is the operation digest; under a policy it is the member digest, exactly as the shipped P-256 leaves do.

Under a composite policy the existing envelope is unchanged, in the NeoVM binary serialization. P-256 plus UOV is 177 bytes, P-256 plus ML-DSA is 3,392, and both post-quantum schemes in one operation are 3,425; all fit the 8192-byte field. The member count is a hard constraint, though: an ML-DSA-65 blob is 3,310 bytes and the signature field limit is only 8,192, so a threshold policy holds at most two ML-DSA-65 members (two are measured 6,640; three are 9,959 and overflow). A UOV blob is only 97 bytes, so ten all-UOV members are 1,042 bytes and are not bound by this.

### Page 9 · PQValidator (about 80 s)

PQValidator is a validator module and can be a threshold member; there is one instance per account with sixteen key slots. validateUserOp resolves its own instance, parses the blob, asserts the strict length and a live key, calls pqVerifyByKeyHash and returns a boolean.

The core calls validators with the read-only flag, so validation neither writes state nor consumes anything; replay is stopped by the core's nonce channel and the operation digest. Both schemes are stateless, multi-use signatures, so no counter is needed.

Key management uses the standard configure commands. addKey does two things: it registers the key in the core registry and keeps only the 32-byte key hash in the slot. The reason is the contract storage value limit of 65,535 bytes, 1,041 bytes short of a UOV key, so a contract cannot hold it; and the chain stores one copy. One design point: the scheme is a property of the key, one account can mix both; wallets pick the signer by module code hash.

### Page 10 · PQ signature script and hybrid (about 80 s)

Custody, guardians, module admin and recovery authority are all addresses in the core's eyes. The PQ signature script is the post-quantum counterpart of Neo's signature contract: a verification script that embeds the key hash, builds the platform's sign data itself, the network number plus the transaction hash, and calls pqVerifyByKeyHash. The signed message never comes from the witness, so a signature is bound to one transaction on one network and cannot be replayed.

No contract is deployed; the address is the script hash, derivable offline, and CheckWitness accepts it unchanged. A witness is 208 serialized bytes. A deployed contract per key was rejected: it needs a deployment, puts another contract on chain, and its address is not derived from the template offline.

The hybrid policy needs no new module: the existing threshold policy module with members P-256 multi-sig validator and PQ validator, one weight each. Quorum two is AND; quorum one is OR. The AND holds on one condition: the policy must be set as the account's required validator, otherwise the built-in route or the PQ leaf alone can authorize an operation.

### Page 11 · Routes (about 60 s)

The built-in route stays P-256 by specification and is not extended. A post-quantum account's custody is a PQ signature script, so IsSignatureContract is false, the built-in route rejects it, and every operation takes the validator route.

Account creation, freeze and credential revocation still require the custody witness, which the PQ signature script satisfies. Same for governance and recovery, with their time locks unchanged. A new account registers its custody key in one transaction first, then calls createAccount; the validator key is registered with the install action, and the same key returns the same keyHash idempotently. The result is zero change to the SmartAccount native contract itself; post-quantum capability comes from CryptoLib, the key registry and the module layer.

One boundary that is easy to misjudge: the built-in route is not an entry point for any ECDSA curve. It accepts only the 40-byte script shape IsSignatureContract recognizes and decodes the 33-byte public key in it as secp256r1; the script bytes carry no curve marker, so a secp256k1 custody cannot take validator 0 and has to install a validator module that calls CryptoLib.verifyWithECDsa with secp256k1SHA256.

### Page 12 · Migration (about 100 s)

Migration has three steps. Step one turns hybrid on: install the PQ validator, register the policy as a P-256 member plus a PQ member with quorum two through the governance path, and set the policy as the required validator. Every operation carries two signatures; address and history stay. The precondition is a recovery seat with a configured policy.

Step two makes custody PQ, in three transactions. The core has exactly one way to change custody: the recovery module's resetAccount, after a delay of seven to ninety days. First beginRecovery, with two witnesses: the current custody and the PQ signature script itself, which proves the new key signs. The configuration is frozen during the delay and operations continue under the hybrid policy. After the delay anyone can call executeRecovery.

One fact has to be stated plainly: the recovery module reinstalls the composition with empty install data, so validator keys, the policy roster, the recovery policy and hook settings are all gone. At that point the account is closed, not exposed: no validator holds a key and the built-in route rejects the PQ custody. In the third transaction the PQ custody proposes one governance batch that configures all of it again and confirms it after the 24-hour maturity; from that block the account is PQ-only and the old key is dead as a signer.

Step three moves guardians and recovery authority to their own PQ signature scripts through governed recovery configuration. New accounts skip all of this: register the custody key, then one createAccount call with PQ custody and the validator key in its install action, and the account never holds a P-256 key.

The order is a deadline: public keys in confirmed transactions remain attackable once a quantum computer exists, and a P-256 custody key is enough to start a recovery, so the first two steps must finish before that. The planning horizon uses the Ethereum Foundation's estimate, eight to twelve years from 2026.

On the page, step two is also unfolded as a four-phase timeline: beginRecovery, executeRecovery, the closed window, and the governance batch confirmation. The closed window's length is set by the governance maturity, not by the recovery delay.

Standard accounts are not in these three steps. The protocol-level rekey registry is adopted and its prototype passes the tests on the core: once it ships, an account registers once, waits about a day, keeps its address, and the old key is void. Two points to state: it is a tool for proactive migration, not for recovery from theft; and an address rekeyed to an SA has its fees paid by another address. One more hard rule on order: rotate custody to the PQ signature script first, then rekey the old custody address. In the other order an address rekeyed to a smart-account proxy is admission only, no longer a signature, and the account loses its management entry; resetAccount therefore refuses custody that points at such an address.

### Page 13 · Comparison (about 90 s)

Start with a question that comes up often: does post-quantum mean new addresses? It depends on whether the address encodes the key type. Bitcoin's address is a script template, so it needs a new output type (BIP-360), everyone moves coins, and BIP-361 proposes a deadline for old signatures; all drafts. An Ethereum EOA address is a public-key hash, so a new key is a new address, and the only way around it is EIP-7702 delegation to a smart account; OP has committed to moving every EOA there by 2036. BNB's BEP-713 does a precompile and smart accounts first, then protocol-level post-quantum key registration for existing addresses, with a testnet in early 2027. Algorand is already live with Falcon-1024; old addresses are kept through rekey, at three times the fee.

A NEO address is the hash of the verification script and never encoded the key type. So there is no new address format, exchanges and explorers change nothing in address parsing, an SA account upgrades in place, a standard account transfers once to an SA for now, and once the protocol-level rekey registry ships it can keep its address and rekey in place. The system's CheckWitness needs no change either: an SA account's witness already goes through the SA's verify; what is missing is the native verify primitives and the key registry.

On algorithms we differ from these chains: the primary scheme is UOV-Is-pkc with a 96-byte signature, the same as consensus; ML-DSA-65 is the backup. In architecture SA is in the same family as Ethereum and BNB: account abstraction. The difference is that SA is structurally simpler: the platform needs one hardfork, hybrid is expressed directly by an existing module, and the address format does not change. In execution the others are ahead: Ethereum has precompile drafts and a consensus plan, BNB has a phased roadmap and a testnet date, Algorand is live; we have only the design and the measurements.

### Page 14 · Evidence grading (about 70 s)

Before closing, let me grade the evidence, so it is clear which numbers on the pages can be quoted and which are still promises. Measured: the ratio of one hash call to one CheckSig call. Read from code: the witness caps, the transaction cap, the storage value cap, the recovery behavior and the hybrid-AND precondition; the source column names the files. Algorithm parameters: the UOV-Is-pkc key size, signature size and verification speed, from the pqov parameter set and public benchmarks.

Design decisions: the key registry, and both primitives entering the core together. Computed: the witness and blob byte counts, from summing script bytes. External estimate: the eight-to-twelve-year horizon, from the Ethereum Foundation.

One last note: this design carries no prices. The execution fee factor, primitive prices, the registry storage price and the verification budget are set by the platform when the work is implemented. The acronym expansions are on the last page.

### Page 15 · Roadmap (about 75 s)

Five milestones. M0 is the two core verifiers, the key registry, the hardfork flag and the test vectors. M1 is the PQ validator, the signature script builder, key registration and address derivation, profile registration and the blob constants. M2 is the SDK and wallet. M3 is the re-key runbook and the migration rehearsal. M4 is dBFT, a platform decision, which leans to UOV-Is-pkc as well.

The missing core artifacts are the two platform changes: the two CryptoLib verifiers and the key registry. Everything else is modules, SDK and documentation.

The rekey registry is not in M0 to M4, but it already has a prototype on the core: 19 tests, with the full suite of 1800 passing. Its specification parameters are still to be decided; before launch every node implementation has to carry the same three witness gates, or it will disagree with the C# nodes. The custody guard is settled: resetAccount refuses an address rekeyed to a smart-account proxy, see section 3.8 of the specification.

One gap sits outside the milestones: there is no standard storage format for a post-quantum private key. The NEP-2 payload is exactly 32 bytes and the NEP-6 key field is, by NEP-6's own wording, in NEP-2 format, so neither defines any meaning for a post-quantum key; the curve-identification proposal for wallet key formats covers ECDSA keys only. A separate proposal is needed, covering where schemeId goes, where the salt comes from and how a seed derives a key.

### Page 16 · Closing (about 20 s)

Thank you. Questions are welcome on the platform changes, the complexity and the migration order.

## Appendix A · Quick reference

| Item | Value |
| --- | --- |
| Hash-to-verification work ratio | one `CryptoLib.sha256` call from the NeoVM ≈ two CheckSig calls (measured in .work/pq-gas-probe) |
| Algorithms | primary UOV-Is-pkc (pqov parameter set, the consensus algorithm); backup ML-DSA-65 (FIPS 204); the scheme is a property of the key |
| `uovIsPkcVerify` | public key 66,576 B · signature 96 B · price out of scope |
| `mldsa65Verify` | public key 1952 B · signature 3309 B · validator route only · price out of scope |
| Key registry | `registerPqKey(schemeId, publicKey) -> keyHash`, keyHash = SHA-256(U8(schemeId) ‖ publicKey); `pqVerifyByKeyHash(message, keyHash, signature)`; append-only, one copy of a key on the chain |
| Witness script limits | 1024 B invocation, 1024 B verification, unchanged |
| Activation gate | hardfork `HF_PostQuantum` (opt-in, shared with consensus stage 3); before it all five methods fault |
| Signature field limit | 8192 B; operation limit 16384 B = 4096 args + 8192 sig + 4096 proofs |
| blob v1 | fixed byte layout `keyIndex(1) | sig`; schemeId 0x01 = UOV-Is-pkc, 0x02 = ML-DSA-65; 97 B / 3,310 B |
| Signed object | standalone route: operation digest D; under a policy: member digest D_i; witness: U32LE(network) ‖ transaction hash |
| Composite envelope | `[[memberId, blob], ...]` (unchanged, NeoVM binary serialization): P-256 + UOV-Is-pkc 177 B; P-256 + ML-DSA-65 3,392 B; UOV-Is-pkc + ML-DSA-65 3,425 B, all fit; but at most two ML-DSA-65 members |
| PQ signature script | verification script 108 B (embeds the keyHash); 206 B of script, 208 B serialized; one registry lookup, one native verification plus one contract call; nothing deployed; UOV-Is-pkc only |
| Hybrid policy | ThresholdPolicyModule with members [MultiSigValidator (P-256), PQValidator], weights 1 / 1; quorum 2 → AND, 1 → OR; the AND requires the policy to be the required validator |
| Three migration steps | 1 hybrid on → 2 custody to PQ (beginRecovery with two witnesses → executeRecovery → governance batch reconfigures) → 3 guardians to PQ; the address never changes |
| Cost of step 2 | configuration frozen during the recovery delay (7–90 days); account closed for at least 24 hours after execution |
| Key enrolment | the public key enters the registry once (UOV-Is-pkc 66,576 B, ML-DSA-65 1952 B); a module slot keeps only the 32-byte keyHash |
| Planning horizon | Ethereum Foundation CRQC estimate: 8–12 years from 2026 |
| Emergency bridge | hash-based module via the validator route, at least 500 hash calls per verification |
| Evidence grading | measured / read from code / algorithm parameter / design decision / computed / external estimate; prices are out of scope |
| Milestones | M0 platform changes · M1 artifacts · M2 SDK and wallet · M3 migration rehearsal · M4 dBFT (platform decision) |
| Identifier namespaces | `schemeId` 0x01/0x02 select a post-quantum algorithm; `NamedCurveHash` 22/23 select an ECDSA curve; both are one byte and MUST NOT be interchanged |
| Post-quantum private key format | no standard format: the NEP-2 payload is exactly 32 B and the NEP-6 `key` is in NEP-2 format; a separate proposal is needed (`schemeId`, source of the salt, seed-to-key derivation) |

## Appendix B · Questions the audience may ask

Grouped by topic. Each answer uses only conclusions present in the design note; when asked about something the design does not define, say so and do not improvise.

### A. Why change the platform

**Q: Why UOV-Is-pkc, and what if we want ML-DSA later?**

A: UOV-Is-pkc has a 96-byte signature and fast verification, and it is the same algorithm and parameter set as the consensus signatures. It is still in round 3 of the NIST additional-signatures process, not yet standardized, so ML-DSA-65 enters the core in the same hardfork as the backup family. Changing algorithm later is a module and wallet matter: deploy a validator module with a new code hash, or have the wallet pick an existing scheme id; no further fork.

**Q: Can a user choose the post-quantum algorithm?**

A: Yes. The scheme is a property of each key: each key slot carries a scheme id, which the module reads and dispatches on; the signature itself carries only the slot index. One account can hold a UOV-Is-pkc key in one slot and an ML-DSA-65 key in another, and the existing threshold policy module can combine two signatures as an AND or an OR. The boundary is the core: verify primitives exist only in CryptoLib, so adding a family means every node upgrades, which is a hardfork; once a primitive is in the core, changing algorithm is a module and wallet matter.

**Q: Why not just write a hash-signature validator module and leave the core alone?**

A: Complexity does not allow it. On the current core one CryptoLib.sha256 call from the NeoVM is about two P-256 verifications of work; verifying a hash signature takes at least five hundred hash calls, about a thousand P-256 verifications, each one a syscall. It runs on the validator route, which is acceptable as an emergency bridge. But it does not suit custody or guardians: those checks are witnesses, and every witness would need more than five hundred hash calls. A price can be adjusted, that complexity cannot, so a hash signature is a bridge, not the design.

**Q: Why a CryptoLib method and not a new syscall?**

A: In Neo N3 the native surface for cryptography already is the CryptoLib native contract. A method there is callable by any contract and any verification script, which is exactly what a module and a witness need, so no extra ApplicationEngine interop is added.

**Q: What exactly changes in the platform?**

A: Two things under one hardfork, `HF_PostQuantum` (opt-in, shared with consensus stage 3). First, CryptoLib gains two verifiers, `uovIsPkcVerify` and `mldsa65Verify`. Second, the same contract gains a key registry, and it stays in CryptoLib rather than a separate native contract, because a signature script has a single contract call and only the same contract lets one call look up and verify: `registerPqKey` stores a key and returns its hash, and `pqVerifyByKeyHash` fetches the key by hash and verifies. The SmartAccount native contract itself is unchanged; CheckSig and the existing hash methods, the transaction size, address derivation and the witness limits do not move, and prices are out of scope.

**Q: Why a key registry? Are the verifiers not enough?**

A: They are not. A UOV-Is-pkc public key is 66,576 bytes; the verification script limit is 1024 bytes and the contract storage value limit is 65,535, so neither can hold it. A NEO address is the hash of the verification script, so the key and the address are separated: the key is registered once and stored on chain, the script carries only its 32-byte hash, and the address is still the script hash. The witness carries only the 96-byte signature, 206 bytes of script in total (208 serialized), so the witness limits do not change.

**Q: How are the two new methods priced?**

A: The design carries no price. The price of a native method is a consensus parameter and every node must agree on it, so the core sets it together with the existing price table when it implements the methods, and ships it with the hard fork. The design stage constrains complexity only: one call, one verification. Whether the execution fee factor and the verification budget follow is left to that release as well.

**Q: What is HF_PostQuantum and when does it activate?**

A: It is the hardfork flag for this change, and it is opt-in: without a configured height it does not activate, and it may sit between two configured hardforks. It is shared with stage 3 of the consensus roadmap, because both sides need the same verify primitives and the five registry methods are reachable only from contract calls and verification scripts, so they change no verdict of any existing transaction. Before the flag all five methods fault and a witness script longer than 1024 bytes is still invalid; the rest of CryptoLib is unchanged. The activation height is assigned with the core release.

**Q: UOV-Is-pkc is not standardized yet. What is the exit path?**

A: The exit path needs no account migration. ML-DSA-65 enters the core in the same batch, so an account can register a 0x02 key at any time and move custody, guardians or its policy to it without changing its address, and keys already registered keep working. The registry is append-only, so even if UOV-Is-pkc is dropped in the review, registered keys are not invalidated and the ledger does not fork; wallets simply stop registering new UOV-Is-pkc keys. A third algorithm is one more schemeId row plus one core primitive, which is a hardfork, while the blob layout, the module interface and the signature script template stay as they are. Whether consensus signatures change algorithm is a separate decision in stage 3 of the consensus roadmap; both sides share the primitives, so the core needs one hardfork only.

**Q: How do I know which numbers are measured?**

A: The evidence-grading page lists them: the ratio of hash work to verification work is a probe measurement; the witness caps, the transaction cap, the storage value cap, the recovery behavior and the hybrid precondition are read from core and module sources; the key and signature sizes are algorithm parameters; the key registry and both primitives entering together are design decisions; the witness byte counts are computed; the eight-to-twelve-year horizon is an external estimate. Prices are out of scope.

### B. Artifacts and encoding

**Q: How does the public key get on chain? Does every operation carry it?**

A: No. When a key is enrolled (one addKey command in initData, or a later configure command), the module calls `registerPqKey` to put the key in the core registry and keeps only its 32-byte hash in the slot; the signature field in the operation is only the fixed layout `keyIndex | sig`. The public key never travels with the operation. A UOV-Is-pkc public key is 66,576 bytes and is stored once for the whole chain.

**Q: How are keys added and revoked? Does custody call them directly?**

A: Through the standard configure commands, exactly like a P256Validator key change: `["addKey", keyIndex, schemeId, publicKey]` and `["revokeKey", keyIndex]`, writable only in a core configure frame, so key changes take the governance path. The last live key cannot be revoked alone; to kill every key of an instance at once, use the core's revokeModuleCredentials.

**Q: How large is a UOV-Is-pkc signature? And ML-DSA-65?**

A: A UOV-Is-pkc blob is only 97 bytes and an ML-DSA-65 blob is 3,310; the field limit is 8192 bytes, so both fit. The composite envelope uses the NeoVM binary serialization, which adds a few bytes per entry: P-256 + UOV-Is-pkc is 177 bytes, P-256 + ML-DSA-65 is 3,392, and both post-quantum schemes in one operation are 3,425. Note that the member count is a hard constraint: an ML-DSA-65 blob is 3,310 bytes, and the 8,192 limit means a threshold policy holds at most two ML-DSA-65 members (two are measured 6,640; three are 9,959 and overflow). A UOV blob is only 97 bytes, so ten all-UOV members are 1,042 bytes and are not bound by this. UOV-Is-pkc is the primary scheme; ML-DSA-65 is the backup family.

**Q: What exactly does the module sign?**

A: A 32-byte digest, pure mode, no pre-hash and no context string. On a standalone route it is the operation digest; under a policy it is the member digest, which adds the member's module id and credential generation to the operation digest, as the shipped P-256 leaves do. So one member's approval cannot stand in for another member that holds the same key.

**Q: What is the PQ signature script, and why not deploy a contract?**

A: It is the post-quantum counterpart of Neo's signature contract: a verification script that embeds the 32-byte key hash, builds `U32LE(network) ‖ transaction hash` itself and calls `pqVerifyByKeyHash`, which fetches the key from the registry and verifies. The address is the script hash, CheckWitness accepts it unchanged, and a witness is 208 serialized bytes. Embedding the key in the script does not fit; a deployed contract was rejected: it needs a deployment, puts another contract on chain, and its address is not derived from the script template offline.

**Q: Can a witness signature be replayed?**

A: No. The signed message is the network number plus the transaction hash, read from the platform by the verification script itself and never supplied by the witness: the same 36 bytes a P-256 witness signs. So a signature is valid for one transaction on one network.

**Q: How is a hybrid signature expressed? Is a new module needed?**

A: No. The existing ThresholdPolicyModule with members [MultiSigValidator (P-256), PQValidator], one weight each: quorum 2 is AND, quorum 1 is OR. But the AND holds on one condition: the same governance batch must set the policy as the account's required validator, otherwise the built-in route or the standalone PQ leaf alone can authorize an operation.

**Q: How does a wallet know which signature an account uses?**

A: The profile's capabilities are four closed booleans; the signature family is not a profile field. Wallets pick the signer by module code hash; an encoding change is a new code hash.

**Q: Can schemeId and the curve numbering be confused?**

A: No, because the specification declares them as two namespaces. schemeId 0x01 and 0x02 select a post-quantum algorithm, while NamedCurveHash uses 22 and 23 to select an ECDSA curve, and the curve identifier in wallet key formats reuses the same 22 and 23. Both are one byte and both name an algorithm, so they have to be declared mutually exclusive: one number means one thing platform-wide only if the other namespace is declared as well.

**Q: How is a post-quantum private key backed up and exported?**

A: The design does not define it, and that is a gap this scheme leaves open. None of the existing wallet key formats can carry a post-quantum private key: the NEP-2 payload is exactly 32 bytes of encrypted key material, and the NEP-6 key field is, by NEP-6's own wording, in NEP-2 format, so neither defines any meaning for a post-quantum key — the addresshash salt is undefined for a post-quantum address, and 32 bytes is not a UOV-Is-pkc or ML-DSA-65 private key. Even where an algorithm can rebuild a private key from a 32-byte seed, NEP-2 states no seed-to-key derivation and no place for the algorithm identifier. The curve-identification proposal for wallet key formats covers ECDSA keys only. A separate proposal is needed for the post-quantum private key format: schemeId, the source of the salt, and the seed-to-key derivation.

**Q: Does validation consume state?**

A: No. The core calls validateUserOp with the read-only flag, `pqVerifyByKeyHash` only reads the registry, both schemes are stateless multi-use signatures (the one-time ones are LMS/XMSS), and onUserOpComplete only checks the caller. Replay is stopped by the core's nonce channel and the operation digest.

### C. Routes and migration

**Q: Why not extend the built-in route with PQ?**

A: It stays as specified. The built-in route (validator 0) keeps P-256; a PQ account's custody is a PQ signature script, so IsSignatureContract is false, the built-in route rejects it naturally and every operation takes the validator route. Account creation, freeze and credential revocation still require the custody witness, which the PQ signature script satisfies.

**Q: Does migration move assets? Does the address change?**

A: No. Every step is a credential rotation, not a move of assets: proxy address, history and assets stay.

**Q: Can the migration order change?**

A: No. The order is a deadline: public keys in confirmed transactions remain attackable once a quantum computer exists, and a P-256 custody key is enough to start a recovery, so the first two steps (hybrid, custody to PQ) must finish before that. Step three then moves guardians and recovery authority to their own PQ signature scripts. New accounts skip all three and are created with PQ custody in one createAccount call.

**Q: Why does the custody change go through a recovery reset rather than the governance time lock?**

A: Because the core has exactly one way to change custody: the recovery module's resetAccount, after a delay of 7 to 90 days. beginRecovery needs two witnesses, the current custody (or the recovery authority, or the guardian quorum) and the new custody; after the delay anyone can execute it.

**Q: Is the account usable right after the custody change?**

A: No, and that is the cost of this step. The recovery module reinstalls the composition with empty install data, so validator keys, the policy roster, the recovery policy and hook settings are all gone; the built-in route rejects the PQ custody, so the account is closed, not exposed. The PQ custody proposes one governance batch that configures it again and confirms it after the 24-hour maturity; only then does the account operate.

**Q: If we move to secp256k1 later, does the built-in route follow?**

A: No, and that is exactly the easy misjudgement. The built-in route accepts only the 40-byte script shape IsSignatureContract recognizes and decodes the 33-byte public key in it as secp256r1; the script bytes carry no curve marker, so a secp256k1 custody cannot take validator 0 and has to install a validator module that calls CryptoLib.verifyWithECDsa with secp256k1SHA256. An implementer adding a secp256k1 validator must not assume the built-in route follows the curve.

**Q: When will a quantum computer arrive?**

A: The scheme does not predict; it uses a planning horizon: the Ethereum Foundation's CRQC estimate is eight to twelve years from 2026. If it arrives early, the hash-signature bridge buys time, but it is not the destination.

### D. Relation to other projects

**Q: Is our scheme better than Ethereum's?**

A: The architecture is the same: account abstraction. The algorithm differs: our primary scheme is UOV-Is-pkc with a 96-byte signature, the same as consensus; Ethereum and BNB go with ML-DSA. Structurally SA is simpler: the platform needs one hardfork, hybrid is expressed directly by an existing module, and the address never changes. In execution Ethereum is ahead: the precompile spec and the consensus plan exist; we have the design and the measurements.

**Q: Against Bitcoin's BIP-360?**

A: BIP-360 is a new output type; holders move coins; it is still a draft with no activation date. SA keeps the account address, which is the structural difference.

**Q: Does post-quantum mean a new address protocol?**

A: No. Whether addresses change depends on whether the address encodes the key type. Bitcoin's does (a script template), so it needs a new output type. An Ethereum EOA address is a public-key hash, so a new key is a new address, and only workarounds exist. A NEO address is the hash of the verification script and is independent of the algorithm: no new format, no new version byte, no change to address parsing at exchanges or explorers. What changes is what the script contains and how large the witness is.

**Q: Is registering a post-quantum key in the SA enough?**

A: No. The built-in route is P-256 by construction, and a P-256 custody can still start a recovery. After registering, the policy with the PQ member must be set as the required validator and custody must move to a PQ signature script; only then is the old door closed. The "P-256 AND PQ" hybrid is transitional and gives no post-quantum security until the P-256 side is withdrawn.

**Q: What about users who are not on a smart account?**

A: For now a standard account's address embeds its P-256 public key, so a new key is a new address. Those users transfer assets once to their own SA, or create a new account with a PQ signature script. A protocol-level rekey registry changes this: register once with the old key, wait about a day for it to take effect, and from then on the address's witness is decided by a verification contract or an SA. The old key is void, while the address, assets, votes, domains and whitelisted addresses all stay in place. It has been prototyped and tested on the core, the specification is drafted, and the direction is adopted. It still needs a P-256-signed registration before the quantum computer exists. Two limits should be stated: it is a tool for proactive migration, not for recovery from theft, since the old key keeps working during the waiting period; and an address rekeyed to an SA cannot pay its own fees, so another address pays. Beneficiary addresses hard-coded in contracts need a change path from each contract. On order there is one more hard rule: rotate custody to the PQ signature script first, then rekey the old custody address.

**Q: How does the rekey registry relate to a custody address?**

A: Whether a rekeyed address can still be a custody address depends on the target kind. After a rekey to a smart-account proxy (kind=1) the address's witness is only that account's admission and no longer a signature, so as the custody address of any account it can no longer start a freeze, a credential revocation, a governance proposal or a recovery request. After a rekey to a verification contract (kind=0) the witness is decided by that contract's verify, and whether custody still works depends on that contract. The order is therefore rotate custody to the PQ signature script first, then rekey the old custody address. resetAccount refuses custody that points at an address whose getRekey returns kind=1, pending or effective, and a wallet must warn when a rekey is started for an address in use as custody. The rule is specified in section 3.8 of the rekey registry specification.

**Q: What about dBFT consensus?**

A: Not two designs, one account system. There is a single public-key registry on chain, one set of schemeId values and one batch of verify primitives: a validator is one kind of account in that system, and a consensus signature is one of its uses. The committee cache holds the 32-byte keyHash and header verification reads that same registry, so once a validator's consensus key is registered, the same keyHash can sign block headers and also serve as an account's custody or guardian key. The registry is therefore on the consensus verdict path and must stay append-only; authority remains with the committee cache and NextConsensus, and registering a key grants nothing. The algorithm choice is one decision as well: consensus and accounts use the same schemeId values, both entry points take the same exit path when the algorithm changes, and the core needs one hardfork only. The protocol and core side is section 11.1 of the consensus roadmap.

**Q: Where can we go now?**

A: M0: the two CryptoLib verifiers, the key registry, the hardfork flag HF_PostQuantum and the test vectors. Those two platform changes are the only missing core artifacts; M1–M3 are modules, SDK and documentation.
