# Changelog

## Unreleased

### Paymaster private-network builds

- Build all validating nodes and the matching dBFT plugin from the same reviewed revision with `EnablePaymaster=true`. Record the native assembly and plugin hashes, network magic and activation heights. The base profile digest alone cannot identify this extension.
- Keep the default build on the base ABI. For a Paymaster network, check that `HF_Paymaster` is at or after SmartAccount activation. Confirm the parent manifest before management and a committed plan before sponsorship. Reject mixed releases before starting validators.
- Ship the overlay, plugin patch, node configuration and [activation and replay checks](tests/localchain/PAYMASTER.md) together. A change to trial validation requires coordinated deployment even if transaction bytes are unchanged.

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

- The [protocol](protocol/NEO_SmartAccount_Protocol.md) activates the registry before or alongside SmartAccount. All new accounts identify keys by `SHA256(U8(schemeId) || publicKey)`. The launch set includes P-256, secp256k1 and ML-DSA-65.
- Added direct threshold opening, bitmap quorum proofs, scoped session keys, guardian recovery and message verification. Threshold and recovery windows scale with the network block interval. See the [design decisions](docs/SA-DESIGN-REVIEW.zh-CN.md) and [performance measurements](docs/SA-ITERATION.zh-CN.md).
- The SDK checks quorum composition, estimates witness and session costs and supports wallet backup and hardware signing. The bilingual [inspector](frontend/src/features/native/native-workspace.md) reads accounts and batches session lookups.
- Split the [eight NEP drafts](protocol/neps/README.md) into the signature registry, one shared verification script, the native service, derivation, key encryption, NEP-6 wallet storage, client interoperability and hardware signing. Both protocols have [separate bilingual publications](docs/INDEX.md). Slide 3 and whitepaper page 4 trace the single account path through the three forms of transaction authorization. The [upstream index](https://github.com/neo-project/proposals/issues/245) links to the eight draft PRs and their discussions.

### Verification

- Added [four-validator Neo Express replay](docs/engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md) and offline checks of signed block headers for same-address rotation and ML-DSA-65 4-of-5 and 10-of-10 accounts.

- The [formal checks](formal/README.md) cover the protocol, post-quantum witness and session models. A separate comparison covers compiled arithmetic in three native methods. Full implementation refinement remains open.
- See the [verification register](docs/engineering/VERIFICATION-AND-GATES.md) for measured results and [open acceptance gates](docs/SA-NATIVE-OPEN-BOUNDARIES.json) for release limits.
