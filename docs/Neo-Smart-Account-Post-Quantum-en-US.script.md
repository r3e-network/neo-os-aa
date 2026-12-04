# Neo Smart Account Post-Quantum Scheme · English speaker script

Companion deck: `Neo-Smart-Account-Post-Quantum-en-US.pptx` (16 pages, 16:9). The notes of every page are also written into the PPT speaker notes.

## Usage

- **About 19 minutes**: for security architects, core developers and auditors.
- Notes are organized per page; page numbers match the deck footer; suggested seconds are in parentheses.
- This deck has no animation clicks: one page turn per page.
- This is a design; apart from the measured numbers nothing is implemented. Baseline: `docs/proposals/SMARTACCOUNT-POST-QUANTUM.md`, `docs/SA-POST-QUANTUM.md`; measurements from `.work/pq-gas-probe`. Every number comes from these two documents and the measurements; where other documents disagree, the design note wins.

## Three sentences to remember before starting

1. Two platform changes, one hardfork: two native CryptoLib verifiers and the transaction witness capacity.
2. Post-quantum = module + primitive: PQValidator covers operations, the PQ signature script covers witnesses, and the SmartAccount native contract is unchanged.
3. Migration keeps the address: hybrid first, then custody, then guardians follow.

## Page by page

### Page 1 · Cover (about 30 s)

Hello everyone. Today's topic is the Smart Account post-quantum scheme. This is a design: apart from the measured numbers, nothing is implemented yet.

The scheme fits in one sentence: two changes in the platform, two artifacts at the account layer, and a migration that never changes the address.

### Page 2 · Three sentences (about 70 s)

Let me state the scheme in three sentences. First, the SA core never reads the signature field and every policy is a module, so post-quantum needs no new account standard; it is a module plus a primitive.

Second, the platform changes in two places, and that conclusion comes from measurement. On the current core one SHA-256 call costs about two P-256 verifications and a pure-contract hash signature is about ten GAS, so verification must be a native primitive; a witness script holds 1024 bytes and cannot carry a 3309-byte signature, so the witness capacity has to rise with it.

Third, migration keeps the address: hybrid first, then custody becomes a post-quantum signature script, then guardians follow. The rest follows that order.

### Page 3 · Threat (about 80 s)

Shor's algorithm breaks every elliptic-curve signature, so P-256, custody keys and guardian keys are all included; Grover's algorithm only halves the security of hashes, so address derivation and Neo's state hashing are unaffected.

SA authenticates a principal in four places: user operations, the custody witness, governance proposers and recovery guardians. The last column of the table shows each path after the scheme: user operations go through the PQ validator module; the other three all use a PQ signature script.

Three things are out of scope: the dBFT validator multisig is a platform matter, state hashing is already hash-based, and SA does not use BLS12-381.

### Page 4 · Measured (about 90 s)

This page is the foundation of the whole scheme. Every number is what a transaction is actually charged, with the execution fee factor of 30 applied. CheckSig is 0.0098 GAS; CryptoLib sha256 on a 32-byte input charges 0.0203 GAS, about two CheckSig calls; the verification budget is 1.5 GAS and it is shared by all witnesses of a transaction; the invocation script and the verification script of a witness hold 1024 bytes each.

Four conclusions follow. A hash signature needs at least five hundred hashes, about ten GAS, almost seven times the verification budget. Pure-NeoVM ML-DSA needs thousands of hashes per Keccak permutation, which is infeasible. A hash-signature module on the validator route has no verification budget and costs ten to fourteen GAS per operation; it is an emergency bridge only.

The fourth is the easiest to miss: even with a native verifier, a 3309-byte signature does not fit a 1024-byte witness, and every custody, guardian and recovery-authority check is a witness. So the platform changes in two places, in one hardfork.

### Page 5 · Scheme overview (about 70 s)

The scheme has five layers. Layer zero is the platform changes: two CryptoLib verifiers and the witness capacity, hardfork-gated. Layer one is the signature blob encoding. Layer two is the two artifacts: the PQ validator module and the PQ signature script.

Layer three is routing: post-quantum accounts take the validator route only. Layer four is the SDK and wallet.

The two columns compare what changes in the platform and at the account layer. The platform changes in those two places only; hash prices, CheckSig, the 1.5 GAS verification budget, the transaction size and address derivation stay. The account layer gains one module and one signature script that needs no deployment; hybrid reuses the existing threshold policy module; the SmartAccount native contract, governance, recovery and time locks are untouched.

### Page 6 · Platform changes (about 100 s)

In Neo N3 the native surface for cryptography is the CryptoLib native contract. Its methods can be called by any contract and any verification script, which is exactly what a module and a witness need, so no extra ApplicationEngine interop is required.

Two methods: the ML-DSA-65 verifier, FIPS 204, 1952-byte public key, 3309-byte signature; and the SLH-DSA-SHA2-128s verifier, FIPS 205, 32-byte public key, 7856-byte signature. Both declare a price of 1 shifted left by 17, four times CheckSig; what is charged is that times the execution fee factor, 0.0393 GAS at the default factor 30.

Witness capacity: for transaction witnesses the invocation script goes from 1024 to 8192 bytes and the verification script from 1024 to 4096 bytes. The 102400-byte transaction limit and the fee per byte do not change, so the largest transaction a node handles is the same and every extra byte is paid for.

Activation goes through a hardfork flag in the verifyWithEd25519 pattern. The price rule is fixed now: after implementation, measure the CPU multiple relative to ECDSA, round up to the next power of two, never below four units. Both methods are covered by NIST ACVP vectors.

### Page 7 · Witness anatomy (about 80 s)

This page turns the second platform change into a picture. A witness is two scripts: the invocation script pushes the signature onto the stack, and the verification script embeds the public key, builds the signed message and calls the primitive. Concatenated, they are the full witness.

Read the first bar: today the invocation script holds 1024 bytes, while an ML-DSA signature alone is 3312 bytes; the 2288-byte overflow is exactly why custody cannot become PQ. After the hardfork raises the cap to 8192, ML-DSA leaves 4880 bytes spare and SLH-DSA's 7859 bytes also fit, with 333 bytes to spare. The 4096-byte verification cap is roomier still: the ML-DSA verification script is 2025 bytes.

The last two numbers are bounds: a full witness is 5343 or 7975 bytes, and twelve SLH-DSA witnesses fill the 102400-byte transaction cap; on gas, sixteen ML-DSA witnesses verify for about 0.8 GAS, inside the shared 1.5 GAS. Bytes and gas are two separate budgets; both must hold.

### Page 8 · Signature blob (about 70 s)

The core treats field 11 of the operation as opaque bytes; the module defines the blob. It is not a serialized array but a fixed byte layout: a one-byte schemeId, a four-byte big-endian keyIndex, then the exact-length raw signature, so 3314 bytes for ML-DSA and 7861 for SLH-DSA. The public key never travels with the operation; it is stored once per keyIndex when the key is added.

What is signed is a 32-byte digest in pure mode: no pre-hash, no context string. On a standalone route it is the operation digest; under a policy it is the member digest, which adds the member's module id and credential generation to the operation digest, exactly as the shipped P-256 leaves do.

Under a composite policy the existing envelope is unchanged: member ids plus blobs, in the NeoVM binary serialization, which adds a few bytes per entry. So P-256 plus ML-DSA is 3396 bytes and P-256 plus SLH-DSA is 7943 bytes, and both fit the 8192-byte field. The only thing that does not fit is ML-DSA plus SLH-DSA in one operation, about 11.2 KB.

### Page 9 · PQValidator (about 80 s)

PQValidator is a validator module and can be a threshold member; there is one instance per account with sixteen key slots. At install, initData is either empty or one addKey command. validateUserOp resolves its own instance, parses the blob, asserts the strict length and a live key, calls the primitive and returns a boolean.

The core calls validators with the read-only flag, so validation neither writes state nor consumes anything; replay is stopped by the core's nonce channel and the operation digest, not by the module. SLH-DSA is a stateless, multi-use signature, not a one-time one, so neither family needs a counter.

Key management uses the standard configure commands, addKey and revokeKey, through the governance path exactly like a P256Validator key change. Storing one ML-DSA public key costs about two GAS of storage. One design point: the profile's capabilities are four closed booleans, the signature family is not a profile field; wallets pick the signer by module code hash, and a changed encoding is a new code hash.

### Page 10 · PQ signature script and hybrid (about 80 s)

Custody, guardians, module admin and recovery authority are all addresses in the core's eyes. The PQ signature script is the post-quantum counterpart of Neo's signature contract: a verification script that embeds one public key, builds the platform's sign data itself, the network number plus the transaction hash, and calls the primitive. The signed message never comes from the witness, so a signature is bound to one transaction on one network and cannot be replayed.

Nothing is deployed and nothing is stored; the address is the script hash, derivable offline, and CheckWitness accepts it unchanged. A witness is 5343 or 7975 bytes and verifies for about 0.05 GAS, so the sixteen signers a transaction may have fit the shared 1.5 GAS. A deployed contract was rejected: at least ten GAS to deploy plus two GAS of storage per key, update and destroy authority, and an address that cannot be derived offline.

The hybrid policy needs no new module: the existing threshold policy module with members P-256 multi-sig validator and PQ validator, one weight each. Quorum two is AND; quorum one is OR. The AND holds on one condition: the policy must be set as the account's required validator, otherwise the built-in route or the PQ leaf alone can authorize an operation.

### Page 11 · Routes (about 60 s)

The built-in route stays P-256 by specification and is not extended. A post-quantum account's custody is a PQ signature script, so IsSignatureContract is false, the built-in route rejects it, and every operation takes the validator route.

Account creation, freeze and credential revocation still require the custody witness, which the PQ signature script satisfies. Same for governance and recovery, with their time locks unchanged. The result is zero change to the SmartAccount native contract itself; post-quantum capability comes from CryptoLib, the witness capacity and the module layer.

### Page 12 · Migration (about 100 s)

Migration has three steps. Step one turns hybrid on: install the PQ validator, register the policy as a P-256 member plus a PQ member with quorum two through the governance path, and set the policy as the required validator. Every operation carries two signatures; address and history stay. The precondition is a recovery seat with a configured policy.

Step two makes custody PQ, in three transactions. The core has exactly one way to change custody: the recovery module's resetAccount, after a delay of seven to ninety days. First beginRecovery, with two witnesses: the current custody and the PQ signature script itself, which proves the new key signs. The configuration is frozen during the delay and operations continue under the hybrid policy. After the delay anyone can call executeRecovery.

One fact has to be stated plainly: the recovery module reinstalls the composition with empty install data, so validator keys, the policy roster, the recovery policy and hook settings are all gone. At that point the account is closed, not exposed: no validator holds a key and the built-in route rejects the PQ custody. In the third transaction the PQ custody proposes one governance batch that configures all of it again and confirms it after the 24-hour maturity; from that block the account is PQ-only.

Step three moves guardians and recovery authority to their own PQ signature scripts through governed recovery configuration. New accounts skip all of this and are created with PQ custody in one createAccount call.

The order is a deadline: public keys in confirmed transactions remain attackable once a quantum computer exists, and a P-256 custody key is enough to start a recovery, so the first two steps must finish before that. The planning horizon uses the Ethereum Foundation's estimate, eight to twelve years from 2026.

On the page, step two is also unfolded as a four-phase timeline: beginRecovery, executeRecovery, the closed window, and the governance batch confirmation. The closed window's length is set by the governance maturity, not by the recovery delay.

Standard accounts are not in these three steps: their address embeds the P-256 public key, so for now they transfer assets once to an SA. The protocol-level rekey registry is adopted and its prototype passes the tests on the core: once it ships, an account registers once, waits about a day, keeps its address, and the old key is void. Two points to state: it is a tool for proactive migration, not for recovery from theft; and an address rekeyed to an SA has its fees paid by another address.

### Page 13 · Comparison (about 90 s)

Start with a question that comes up often: does post-quantum mean new addresses? It depends on whether the address encodes the key type. Bitcoin's address is a script template, so it needs a new output type (BIP-360), everyone moves coins, and BIP-361 proposes a deadline for old signatures; all drafts. An Ethereum EOA address is a public-key hash, so a new key is a new address, and the only way around it is EIP-7702 delegation to a smart account; OP has committed to moving every EOA there by 2036. BNB's BEP-713 does a precompile and smart accounts first, then protocol-level post-quantum key registration for existing addresses, with a testnet in early 2027. Algorand is already live with Falcon-1024; old addresses are kept through rekey, at three times the fee.

A NEO address is the hash of the verification script and never encoded the key type. So there is no new address format, exchanges and explorers change nothing in address parsing, an SA account upgrades in place, a standard account transfers once to an SA for now, and once the protocol-level rekey registry ships it can keep its address and rekey in place. The system's CheckWitness needs no change either: an SA account's witness already goes through the SA's verify; what is missing is the native verify primitive and witness capacity.

SA, Ethereum and BNB share one architecture: account abstraction plus ML-DSA. The difference is that SA is structurally simpler: the platform needs one hardfork, hybrid is expressed directly by an existing module, and the address format does not change. In execution the others are ahead: Ethereum has precompile drafts and a consensus plan, BNB has a phased roadmap and a testnet date, Algorand is live; we have only the design and the measurements.

### Page 14 · Evidence grading (about 70 s)

Before closing, let me grade the evidence, so it is clear which numbers on the pages can be quoted and which are still promises. Measured: the hash and CheckSig prices, from the gas probe after genesis persistence. Read from code: the witness caps, the verification cap, the transaction cap, the recovery behavior and the hybrid-AND precondition; the source column names the files.

Design decisions: the declared price and the witness capacity. Those two numbers are what we propose now; after M0 implements them we measure the CPU multiple and re-set them by the rule, so do not quote them as measurements. Computed: the witness byte counts and the roughly 0.05 GAS verification, from summing script bytes and adding the primitive price to Contract.Call. External estimate: the eight-to-twelve-year horizon, from the Ethereum Foundation.

Units, once: 1 GAS is 100 million datoshi; prose keeps four decimals and tables carry the exact charged value. The acronym expansions are on the last page.

### Page 15 · Roadmap (about 75 s)

Five milestones. M0 is the two core methods, the witness capacity, the hardfork flag, ACVP vectors and measured prices. M1 is the PQ validator, the signature script builder, profile registration and the blob constants. M2 is the SDK and wallet. M3 is the re-key runbook and the migration rehearsal. M4 is dBFT, a platform decision.

The missing core artifacts are the two platform changes: the two CryptoLib methods and the witness capacity. Everything else is modules, SDK and documentation.

The rekey registry is not in M0 to M4, but it already has a prototype on the core: 19 tests, with the full suite of 1800 passing. Its specification parameters are still to be decided; before launch every node implementation has to carry the same three witness gates, or it will disagree with the C# nodes.

### Page 16 · Closing (about 20 s)

Thank you. Questions are welcome on the platform changes, the pricing and the migration order.

## Appendix A · Quick reference

| Item | Value |
| --- | --- |
| CheckSig charged | `1 << 15` × execution fee factor 30 = 0.0098304 GAS (the reference unit) |
| CryptoLib.sha256, 32 bytes | 0.0202839 GAS, about 2 CheckSig calls (measured in .work/pq-gas-probe) |
| Verification budget | 1.5 GAS, shared by all witnesses of a transaction (`Helper.MaxVerificationGas`) |
| Witness script limits | today 1024 B invocation, 1024 B verification; after `HF_PQ1` 8192 B / 4096 B for transaction witnesses |
| Per-byte prices | network fee 0.00001 GAS per byte; storage 0.001 GAS per byte |
| `mldsa65Verify` | FIPS 204 · public key 1952 B · signature 3309 B · declared `1 << 17`, charged 0.0393216 GAS at factor 30 |
| `slhDsaSha2_128sVerify` | FIPS 205 · public key 32 B · signature 7856 B · declared `1 << 17`, charged 0.0393216 GAS at factor 30 |
| Price rule | measured CPU multiple of ECDSA, rounded up to the next power of two, never below four units |
| Activation gate | hardfork flag `HF_PQ1` (placeholder, final name assigned with the core release); before it both methods fault and longer witness scripts are invalid |
| Signature field limit | 8192 B; operation limit 16384 B = 4096 args + 8192 sig + 4096 proofs |
| blob v1 | fixed byte layout `schemeId(1) | keyIndex(4, BE) | sig`; schemeId 0x01 = ML-DSA-65, 0x02 = SLH-DSA-SHA2-128s; 3314 B / 7861 B |
| Signed object | standalone route: operation digest D; under a policy: member digest D_i; witness: U32LE(network) ‖ transaction hash |
| Composite envelope | `[[memberId, blob], ...]` (unchanged, NeoVM binary serialization): P-256 + ML-DSA = 3396 B; P-256 + SLH-DSA = 7943 B, both fit; ML-DSA + SLH-DSA ≈ 11.2 KB does not fit |
| PQ signature script | verification script 2025 B (ML-DSA-65) / 112 B (SLH-DSA); full witness 5343 B / 7975 B; verification about 0.05 GAS; nothing deployed, nothing stored |
| Hybrid policy | ThresholdPolicyModule with members [MultiSigValidator (P-256), PQValidator], weights 1 / 1; quorum 2 → AND, 1 → OR; the AND requires the policy to be the required validator |
| Three migration steps | 1 hybrid on → 2 custody to PQ (beginRecovery with two witnesses → executeRecovery → governance batch reconfigures) → 3 guardians to PQ; the address never changes |
| Cost of step 2 | configuration frozen during the recovery delay (7–90 days); account closed for at least 24 hours after execution |
| Key enrolment cost | about 2 GAS of storage per ML-DSA-65 public key, about 2 GAS more for the governance intent that carries it |
| Planning horizon | Ethereum Foundation CRQC estimate: 8–12 years from 2026 |
| Emergency bridge | hash-based module via the validator route, 10–14 GAS per operation |
| Units and rounding | 1 GAS = 100,000,000 datoshi; prose keeps four decimals, tables carry exact charged values |
| Evidence grading | measured / read from code / design decision / computed / external estimate; unmeasured prices re-set at M0 by the rule |
| Milestones | M0 platform changes · M1 artifacts · M2 SDK and wallet · M3 migration rehearsal · M4 dBFT (platform decision) |

## Appendix B · Questions the audience may ask

Grouped by topic. Each answer uses only conclusions present in the design note; when asked about something the design does not define, say so and do not improvise.

### A. Why change the platform

**Q: Why not just write a hash-signature validator module and leave the core alone?**

A: The measurements do not allow it. On the current core one CryptoLib.sha256 call costs about 0.0203 GAS, about two P-256 verifications; a hash signature needs at least five hundred hashes, about 10 GAS. It runs on the validator route at 10–14 GAS per operation, which is acceptable as an emergency bridge. But it cannot protect custody or guardians, because those checks are witnesses and all witnesses of a transaction share 1.5 GAS. So a hash signature is a bridge, not the design.

**Q: Why a CryptoLib method and not a new syscall?**

A: In Neo N3 the native surface for cryptography already is the CryptoLib native contract. A method there is callable by any contract and any verification script, which is exactly what a module and a witness need, so no extra ApplicationEngine interop is added.

**Q: What exactly changes in the platform?**

A: Two things under one hardfork flag, `HF_PQ1`. First, CryptoLib gains `mldsa65Verify` and `slhDsaSha2_128sVerify`. Second, for transaction witnesses the invocation script limit goes from 1024 to 8192 bytes and the verification script limit from 1024 to 4096 bytes. The SmartAccount native contract itself is unchanged, and hash prices, CheckSig, the 1.5 GAS verification budget, the transaction size and address derivation do not move.

**Q: Why touch the witness limits? Are the verifiers not enough?**

A: They are not. The verifiers alone protect only the validator route, that is, user operations. Every custody, governance proposer, guardian and recovery-authority check is a CheckWitness, and today the invocation and verification scripts of a witness hold 1024 bytes each: not enough for a 3309-byte signature or a 1952-byte public key. The 102400-byte transaction limit and the fee per byte do not change, so a node's load does not grow.

**Q: How was the price 1 << 17 chosen?**

A: The declared price is four times CheckSig; what is charged is the declared price times the execution fee factor, 0.0393216 GAS at the default factor 30. The rule is fixed now: once the primitive exists, measure the CPU multiple relative to an ECDSA verification, round up to the next power of two, never below four units. The purpose is to stop a faster implementation from turning the primitive into a gas oracle.

**Q: What is HF_PQ1 and when does it activate?**

A: It is a placeholder for the hardfork flag; the final name and the activation height are assigned with the core release. Before the flag both methods fault and a witness script longer than 1024 bytes is still invalid; the rest of CryptoLib is unchanged.

**Q: How do I know which numbers are measured?**

A: The evidence-grading page lists them: the hash and CheckSig prices are probe measurements; the witness caps, the verification cap, the recovery behavior and the hybrid precondition are read from core and module sources; the declared price and the witness capacity are design decisions, re-set at M0 after measuring the CPU multiple; the witness byte counts and the roughly 0.05 GAS are computed; the eight-to-twelve-year horizon is an external estimate.

### B. Artifacts and encoding

**Q: How does the public key get on chain? Does every operation carry it?**

A: No. PQValidator stores schemeId and the public key per keyIndex at install (one addKey command in initData) or later through a configure command; the signature field in the operation is only the fixed layout `schemeId | keyIndex | sig`. The public key never travels with the operation. Storing one ML-DSA-65 public key costs about 2 GAS of storage.

**Q: How are keys added and revoked? Does custody call them directly?**

A: Through the standard configure commands, exactly like a P256Validator key change: `["addKey", keyIndex, schemeId, publicKey]` and `["revokeKey", keyIndex]`, writable only in a core configure frame, so key changes take the governance path. The last live key cannot be revoked alone; to kill every key of an instance at once, use the core's revokeModuleCredentials.

**Q: Does a 3309-byte ML-DSA signature fit? And SLH-DSA?**

A: Both fit. The field limit is 8192 bytes, the ML-DSA-65 blob is 3314 bytes and the SLH-DSA blob is 7861 bytes. The composite envelope uses the NeoVM binary serialization, which adds a few bytes per entry: P-256 + ML-DSA is 3396 bytes and P-256 + SLH-DSA is 7943 bytes, both within the limit. The only thing that does not fit is ML-DSA and SLH-DSA in one operation, about 11.2 KB. ML-DSA-65 is the primary family; SLH-DSA is the fallback family with a different security assumption.

**Q: What exactly does the module sign?**

A: A 32-byte digest, pure mode, no pre-hash and no context string. On a standalone route it is the operation digest; under a policy it is the member digest, which adds the member's module id and credential generation to the operation digest, as the shipped P-256 leaves do. So one member's approval cannot stand in for another member that holds the same key.

**Q: What is the PQ signature script, and why not deploy a contract?**

A: It is the post-quantum counterpart of Neo's signature contract: a verification script that embeds one public key, builds `U32LE(network) ‖ transaction hash` itself and calls the primitive. The address is the script hash and CheckWitness accepts it unchanged. A deployed contract was rejected: at least 10 GAS to deploy plus about 2 GAS of storage per key, update and destroy authority, no offline address; and under the 1024-byte witness limits it could not be used either.

**Q: Can a witness signature be replayed?**

A: No. The signed message is the network number plus the transaction hash, read from the platform by the verification script itself and never supplied by the witness: the same 36 bytes a P-256 witness signs. So a signature is valid for one transaction on one network.

**Q: How is a hybrid signature expressed? Is a new module needed?**

A: No. The existing ThresholdPolicyModule with members [MultiSigValidator (P-256), PQValidator], one weight each: quorum 2 is AND, quorum 1 is OR. But the AND holds on one condition: the same governance batch must set the policy as the account's required validator, otherwise the built-in route or the standalone PQ leaf alone can authorize an operation.

**Q: How does a wallet know which signature an account uses?**

A: The profile's capabilities are four closed booleans; the signature family is not a profile field. Wallets pick the signer by module code hash; an encoding change is a new code hash.

**Q: Does validation consume state? Does SLH-DSA need a reuse counter?**

A: No, and it needs none. The core calls validateUserOp with the read-only flag; both families are stateless, multi-use signatures (the one-time ones are LMS/XMSS, not SLH-DSA), and onUserOpComplete only checks the caller. Replay is stopped by the core's nonce channel and the operation digest.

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

**Q: When will a quantum computer arrive?**

A: The scheme does not predict; it uses a planning horizon: the Ethereum Foundation's CRQC estimate is eight to twelve years from 2026. If it arrives early, the hash-signature bridge buys time, but it is not the destination.

### D. Relation to other projects

**Q: Is our scheme better than Ethereum's?**

A: The architecture is the same: account abstraction plus ML-DSA. Structurally SA is simpler: the platform needs one hardfork, hybrid is expressed directly by an existing module, and the address never changes. In execution Ethereum is ahead: the precompile spec, gas numbers and consensus plan exist; we have the design and the measurements.

**Q: Against Bitcoin's BIP-360?**

A: BIP-360 is a new output type; holders move coins; it is still a draft with no activation date. SA keeps the account address, which is the structural difference.

**Q: Does post-quantum mean a new address protocol?**

A: No. Whether addresses change depends on whether the address encodes the key type. Bitcoin's does (a script template), so it needs a new output type. An Ethereum EOA address is a public-key hash, so a new key is a new address, and only workarounds exist. A NEO address is the hash of the verification script and is independent of the algorithm: no new format, no new version byte, no change to address parsing at exchanges or explorers. What changes is what the script contains and how large the witness is.

**Q: Is registering a post-quantum key in the SA enough?**

A: No. The built-in route is P-256 by construction, and a P-256 custody can still start a recovery. After registering, the policy with the PQ member must be set as the required validator and custody must move to a PQ signature script; only then is the old door closed. The "P-256 AND PQ" hybrid is transitional and gives no post-quantum security until the P-256 side is withdrawn.

**Q: What about users who are not on a smart account?**

A: For now a standard account's address embeds its P-256 public key, so a new key is a new address. Those users transfer assets once to their own SA, or create a new account with a PQ signature script. A protocol-level rekey registry changes this: register once with the old key, wait about a day for it to take effect, and from then on the address's witness is decided by a verification contract or an SA. The old key is void, while the address, assets, votes, domains and whitelisted addresses all stay in place. It has been prototyped and tested on the core, the specification is drafted, and the direction is adopted. It still needs a P-256-signed registration before the quantum computer exists. Two limits should be stated: it is a tool for proactive migration, not for recovery from theft, since the old key keeps working during the waiting period; and an address rekeyed to an SA cannot pay its own fees, so another address pays. Beneficiary addresses hard-coded in contracts need a change path from each contract.

**Q: What about dBFT consensus?**

A: Out of scope. Block headers and the dBFT validator multisig are a Neo platform decision, listed as milestone M4; the SA scheme covers the four authentication paths at the account layer. The 1024-byte limit of header and consensus witnesses is not part of this change either.

**Q: Where can we go now?**

A: M0: the two CryptoLib methods, the witness capacity, the hardfork flag, NIST ACVP vectors and measured prices. Those two platform changes are the only missing core artifacts; M1–M3 are modules, SDK and documentation.
