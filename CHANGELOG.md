# Changelog

## Unreleased

### Bound session calls

- Add `scopeMode = 3` (`BoundCall`) to `grantSessionKey`. A trailing `callConstraint` narrows a session to one exact call of `allowedContract`: a method with a fixed argument of up to 64 bytes (`kind 0x01`), a method with one capped integer argument (`kind 0x02`), or a NEP-17 `transfer` to one recipient with a capped amount (`kind 0x03`). The constraint is signed inside the `DsaAdmin(GrantSession)` digest and stored after the 58 B `0x59` record. Modes 1 and 2 keep their record and digest.
- The witness is valid only when the transaction script is exactly the matching call (`PUSH arguments in reverse call order.. PACK PUSH15 PUSH method PUSH allowedContract SYSCALL Contract.Call ASSERT`, minimal pushes; `CallFlags.All`; a token `transfer` with a trailing `data` parameter receives `null`). The method ABI is checked against the deployed contract at grant and at every use. Signer scope, deadlines, `maxFeePerTx`, revocation and generation invalidation keep applying. `getSessionKey` returns the constraint as an eighth field. `OracleResponse` callbacks are not supported for bound sessions.
- JS SDK: `SESSION_SCOPE_BOUND_CALL`, `CALL_KIND_*`, `encodeCallConstraint`, `buildSessionCallScript` (`{ amount, transferArguments }`), and an optional `{ callConstraint }` argument on `grantSessionKeyScript`, `grantSessionPayloadHash` and `grantSessionDigest`. The new vector `DsaAdminGrantSessionBoundCall` covers the extended digest.

### Bound session call verification

- Added a randomized native suite (`UT_SmartAccount_BoundCallFuzz`, 5 tests) that compares the contract with a forward model written in the test. `SA_FUZZ_SEED` selects the seed and `SA_FUZZ_ITERATIONS` multiplies the rounds.
- Added a deterministic differential corpus (`formal/bound-call-corpus.mjs`, 283 cases in `tests/fixtures/bound-call-corpus.json`) and `formal/bound-call.test.mjs` (5 tests). The shared JavaScript builder, the native matcher and an independent recognizer must reach the recorded verdict for every case.
- Added the research Coq model `formal/research/BoundCall.v` (42 theorems and lemmas, all closed, `coqchk` reports no axioms) and `formal/test_bound_call_research.py`, which rejects 12 mutations of the reader, the matcher and the constraint parser. These proofs are not part of the v1 counts and do not establish C#/NeoVM refinement.

### Iara account release

- Configure one `HF_Iara` height for the registry, SmartAccount and Paymaster. A single 27-method ABI replaces the separate experimental builds. Existing development databases with split activation need a fresh chain. Confirm the parent manifest before managing plans and a committed plan before sponsorship.
- Use the [pinned core export](contracts/native/core-compat/README.md), matching dBFT plugin and [activation and replay checks](tests/localchain/PAYMASTER.md). Record the native assembly, plugin and provider hashes, network magic and activation height together.
- Activate Rust UOV-Is-pkc (03), SQIsign-I p324_3 (08) and Falcon-padded-1024 (09). Retain ML-DSA-65 (04). Prefer 09 for supported new wallets. The startup tests cover all four. See [deployment and rotation](docs/engineering/IARA.md) for fees and signer constraints.
- Require the exact opening scheme and key in sponsored receipts. Local synchronous wallet verification now rejects asynchronous provider results.

### Account identity and payments

- Unify all new accounts on the 60 B SmartAccount proxy. Register keys once, retain traditional N3 scripts and return nine fields from `getProtocolInfo()`.
- SmartAccount records the scheme and public key at opening. Later single-key witnesses carry the proof tag and signature. Wallets use `prepareSingleKeyTransaction` and `chain.confirmSingleKeyOpening` to manage the transition.
- Added `prepareSingleKeyGasPayment`, fee and balance checks, and `chain.confirmGasPayment`. The [Neo Express run](docs/engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md) includes opening with a payment, changing the signer and paying again from the same address.
- Added optional [`neo-sa-origin/v1`](docs/engineering/SMARTACCOUNT-STABLE-ADDRESS.zh-CN.md) to separate the opening key from the daily signer in one transaction. Restored accounts remain read-only until the wallet verifies current authority.
- Added optional [single-execution signing reads](docs/SDK.md#fetch-signing-state-in-one-read) and `plan.height`. Both transports keep the same transaction bytes and signing domains.
- Reduced copying of large ML-DSA-65 payloads in opening proofs, session, threshold and threshold opening encoders. The canonical length rules are shared with the estimator.

### Protocol and clients

- Kept a single 60 B verification script and pinned the lifetime calling convention for its native verifier. Scheme discovery follows introduction, activation, retirement in progress and full retirement at the queried height.
- Changed the prelaunch return to single control. Both proposal and execution check `M=0, N=1, members=[custodyKeyHash]`. The pending record is 93 B. Rebuild empty-target requests and signatures, including cancellation authorizations. The profile digest alone cannot distinguish these drafts. See the [decision record](docs/engineering/SA-PQ-V1-DECISIONS.zh-CN.md) and [four-validator experiment](docs/engineering/NEO-EXPRESS-CUSTODY-TARGET.zh-CN.md).
- Restored the order of native balance and witness-count errors in state-dependent validation. Complete verification still checks signer and witness counts.
- Added `keyFromRegistration` to pass a native registration result directly to a rotation or session grant. The [Neo Express comparison](docs/engineering/NEO-EXPRESS-REGISTRATION.json) separates batching savings from the 35 bytes saved per registration result.

- The [protocol](protocol/NEO_SmartAccount_Protocol.md) activates the registry with SmartAccount and Paymaster. All new accounts identify keys by `SHA256(U8(schemeId) || publicKey)`. P-256 and secp256k1 remain available alongside the four active post-quantum schemes.
- Added direct threshold opening, bitmap quorum proofs, scoped session keys, guardian recovery and message verification. Threshold and recovery windows scale with the network block interval. See the [design decisions](docs/SA-DESIGN-REVIEW.zh-CN.md) and [performance measurements](docs/SA-ITERATION.zh-CN.md).
- The SDK checks quorum composition, estimates witness and session costs and supports wallet backup and hardware signing. The bilingual [inspector](frontend/src/features/native/native-workspace.md) reads accounts and batches session lookups.
- Split the [eight NEP drafts](protocol/neps/README.md) into the signature registry, one shared verification script, the native service, derivation, key encryption, NEP-6 wallet storage, client interoperability and hardware signing. Both protocols have [separate bilingual publications](docs/INDEX.md). Slide 3 and whitepaper page 4 trace the single account path through the three forms of transaction authorization. The [upstream index](https://github.com/neo-project/proposals/issues/245) links to the eight draft PRs and their discussions.

### Verification

- Added [four-validator Neo Express replay](docs/engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md) and offline checks of signed block headers for same-address rotation and ML-DSA-65 4-of-5 and 10-of-10 accounts.

- The [formal checks](formal/README.md) cover the protocol, post-quantum witness and session models. A separate comparison covers compiled arithmetic in three native methods. Full implementation refinement remains open.
- See the [verification register](docs/engineering/VERIFICATION-AND-GATES.md) for measured results and [open acceptance gates](docs/SA-NATIVE-OPEN-BOUNDARIES.json) for release limits.

### Dependencies

- Pinned the transitive `semver` to `7.8.6` in `frontend/` (GHSA-rfgr-cjwv-66j6, moderate ReDoS in range parsing) and raised the `vite` dev dependency to `^6.4.6` (GHSA-p4f5-76q4-ffq7, critical remote code execution from a network-exposed dev server). `npm run audit:prod` and `npm run audit:all` now report reviewed low-severity advisories only.
