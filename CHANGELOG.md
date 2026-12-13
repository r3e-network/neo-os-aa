# Changelog

## Unreleased

### Account identity and payments

- A SmartAccount keeps its original receiving address across key rotation, threshold changes and recovery. Its 60-byte proxy and the 39-byte ordinary witness derive different addresses. See the [wallet walkthrough](docs/SA-WALLET-EXPERIENCE.md).
- SmartAccount records the scheme and public key at opening. Later single-key witnesses carry the proof tag and signature. Wallets use `prepareSingleKeyTransaction` and `chain.confirmSingleKeyOpening` to manage the transition.
- Added `prepareSingleKeyGasPayment`, fee and balance checks, and `chain.confirmGasPayment`. The [Neo Express run](docs/engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md) includes opening with a payment, changing the signer and paying again from the same address.
- Added optional [`neo-sa-origin/v1`](docs/engineering/SMARTACCOUNT-STABLE-ADDRESS.zh-CN.md) to separate the opening key from the daily signer in one transaction. Restored accounts remain read-only until the wallet verifies current authority.
- Added optional [single-execution signing reads](docs/SDK.md#fetch-signing-state-in-one-read) and `plan.height`. Both transports keep the same transaction bytes and signing domains.
- Reduced copying of large ML-DSA-65 payloads in ordinary witness, session, threshold and threshold opening encoders. The canonical length rules are shared with the estimator.

### Protocol and clients

- Added `keyFromRegistration` to pass a native registration result directly to a rotation or session grant. The [Neo Express comparison](docs/engineering/NEO-EXPRESS-REGISTRATION.json) separates batching savings from the 35 bytes saved per registration result.

- The [protocol](protocol/NEO_SmartAccount_Protocol.md) separates scheme activation, ordinary witnesses and SmartAccount activation. Both tracks identify keys by `SHA256(U8(schemeId) || publicKey)`. The launch set includes P-256, secp256k1 and ML-DSA-65.
- Added direct threshold opening, bitmap quorum proofs, scoped session keys, guardian recovery and message verification. Threshold and recovery windows scale with the network block interval. See the [design decisions](docs/SA-DESIGN-REVIEW.zh-CN.md) and [performance measurements](docs/SA-ITERATION.zh-CN.md).
- The SDK checks quorum composition, estimates witness and session costs and supports wallet backup and hardware signing. The bilingual [inspector](frontend/src/features/native/native-workspace.md) reads accounts and batches session lookups.
- Split the [eight NEP drafts](protocol/neps/README.md) into two verification scripts, the native service, derivation, key encryption, NEP-6 wallet storage, client interoperability and hardware signing. Both protocols have [separate bilingual publications](docs/INDEX.md).

### Verification

- Added [four-validator Neo Express replay](docs/engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md) and offline checks of signed block headers for same-address rotation and ML-DSA-65 4-of-5 and 10-of-10 accounts.

- The [formal checks](formal/README.md) cover the protocol, post-quantum witness and session models. A separate comparison covers compiled arithmetic in three native methods. Full implementation refinement remains open.
- See the [verification register](docs/engineering/VERIFICATION-AND-GATES.md) for measured results and [open acceptance gates](docs/SA-NATIVE-OPEN-BOUNDARIES.json) for release limits.
