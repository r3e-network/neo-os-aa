# Neo N3 verification scripts, accounts and wallets

[Review index #245](https://github.com/neo-project/proposals/issues/245) · [Review notes](../../docs/engineering/NEP-REVIEW.zh-CN.md)

The registry and account service have distinct activation conditions. The eight base drafts use one profile (`profileDigest = 66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6`, JCS 1,627 bytes).

[SmartAccount Fee Sponsorship (Paymaster)](nep-smartaccount-paymaster.md) lets a sponsor pay for a specific application action that users sign with their existing accounts. A plan can also cover account openings with optional or required asset migration. Only successful operations can be included. The extension requires separate activation and leaves the v1 ABI unchanged.

## Which address stays the same?

A SmartAccount keeps the same receiving address when its signer, scheme or authorization policy changes. The wallet selects the opening or registered payment path for that account. See the [wallet decision flow](nep-smartaccount-client-interop.md#32-one-account-through-the-payment-lifecycle-informative), [verification architecture](nep-smartaccount.md#identity-across-authority-changes-informative) and [script example](nep-smartaccount-verification-script.md#address-continuity-example-informative).

The [signature registry](nep-pq-native-witness.md) defines eligible algorithms. The [NEP-6 wallet](nep-pq-wallet.md#example-of-a-change-of-signer-informative) stores the original identity independently of the current key.

## Upstream review

| Draft | Discussion | Pull request |
|---|---|---|
| [nep-pq-native-witness.md](nep-pq-native-witness.md) | [#246](https://github.com/neo-project/proposals/issues/246) | [#251](https://github.com/neo-project/proposals/pull/251) |
| [nep-smartaccount-verification-script.md](nep-smartaccount-verification-script.md) | [#256](https://github.com/neo-project/proposals/issues/256) | [#259](https://github.com/neo-project/proposals/pull/259) |
| [nep-smartaccount.md](nep-smartaccount.md) | [#247](https://github.com/neo-project/proposals/issues/247) | [#252](https://github.com/neo-project/proposals/pull/252) |
| [nep-pq-key-derivation.md](nep-pq-key-derivation.md) | [#258](https://github.com/neo-project/proposals/issues/258) | [#261](https://github.com/neo-project/proposals/pull/261) |
| [nep-pq-keystore.md](nep-pq-keystore.md) | [#248](https://github.com/neo-project/proposals/issues/248) | [#253](https://github.com/neo-project/proposals/pull/253) |
| [nep-pq-wallet.md](nep-pq-wallet.md) | [#257](https://github.com/neo-project/proposals/issues/257) | [#260](https://github.com/neo-project/proposals/pull/260) |
| [nep-smartaccount-client-interop.md](nep-smartaccount-client-interop.md) | [#249](https://github.com/neo-project/proposals/issues/249) | [#254](https://github.com/neo-project/proposals/pull/254) |
| [nep-pq-hardware-signer.md](nep-pq-hardware-signer.md) | [#250](https://github.com/neo-project/proposals/issues/250) | [#255](https://github.com/neo-project/proposals/pull/255) |
| [nep-smartaccount-paymaster.md](nep-smartaccount-paymaster.md) | [#262](https://github.com/neo-project/proposals/issues/262) | [#263](https://github.com/neo-project/proposals/pull/263) |

## Measured inventory

9 Standard drafts, **207,280** bytes total (1,880 LF lines total). The Requires column includes related draft topics. NEP headers reserve numeric references for assigned standards.

| # | File | Title (chars) | Type | Status | Created | Requires | Lines | Bytes | SHA-256 |
|---|---|---|---|---|---|---|---|---|---|
| 1 | [`nep-pq-native-witness.md`](nep-pq-native-witness.md) | Post-Quantum Signature Algorithms for Neo N3 (44) | Standard | Draft | 2026-12-11 | - | 252 | 19,530 | `6c689b8b1c7ef3f9fc487756755f18231c8150a78fc49ceddf055c692895364f` |
| 2 | [`nep-smartaccount-verification-script.md`](nep-smartaccount-verification-script.md) | SmartAccount Verification Script (32) | Standard | Draft | 2026-12-12 | Signature registry | 107 | 8,734 | `151edb05ffdcc1ad392dd31787962a04f2dd5d3d18d5b3c9c8b95c7d770c5740` |
| 3 | [`nep-smartaccount.md`](nep-smartaccount.md) | SmartAccount Witness-First Native Account (41) | Standard | Draft | 2026-12-11 | Signature registry, SA script | 342 | 56,319 | `53f66676d6d0b3b9ed4e40c25f94706228b90933d1e09f372f92eb4e6e2eea1f` |
| 4 | [`nep-pq-key-derivation.md`](nep-pq-key-derivation.md) | Post-Quantum Wallet Key Derivation (34) | Standard | Draft | 2026-12-12 | Signature registry | 138 | 10,837 | `bba6f958f2c45b4f2c9ac0eb93dbb701cb7e13bde7592bb95d957e79833e7ff8` |
| 5 | [`nep-pq-keystore.md`](nep-pq-keystore.md) | Post-Quantum Private Key Encryption (35) | Standard | Draft | 2026-12-11 | 2, Signature registry, Derivation | 160 | 15,806 | `2dff606040c317210a951c6dff75a674028e4aabfac018119cc937da0c4a0b59` |
| 6 | [`nep-pq-wallet.md`](nep-pq-wallet.md) | NEP-6 Wallets for PQ and SmartAccount (37) | Standard | Draft | 2026-12-12 | 6, Signature registry, SA script, SA core, Encryption | 166 | 13,962 | `eaf8149944bd3cf4a5ec744bd2ce4da254d146ed4f6202bf6c5903b4e6b361d6` |
| 7 | [`nep-smartaccount-client-interop.md`](nep-smartaccount-client-interop.md) | SmartAccount Wallet and dApp Interop (36) | Standard | Draft | 2026-12-11 | Signature registry, SA core, Encryption, Wallet, Derivation | 280 | 39,223 | `8ac157bd5bb119775d8336808b984f0b49b3520a3bd1e1029e0a843f22c4c811` |
| 8 | [`nep-pq-hardware-signer.md`](nep-pq-hardware-signer.md) | Post-Quantum Hardware Signer Protocol (37) | Standard | Draft | 2026-12-11 | Signature registry, SA core, Derivation | 144 | 15,791 | `32a4bfd82ba39ae795a9a6e97865c3b0e279465d083a15d64849fc80bad5b75d` |
| 9 | [`nep-smartaccount-paymaster.md`](nep-smartaccount-paymaster.md) | SmartAccount Fee Sponsorship (Paymaster) (40) | Standard | Draft | 2026-12-13 | 17, Signature registry, SA script, SA core | 291 | 27,078 | `bd1813719ee4d531e53cd1ba2dfbbd9c11bb7183beabc6e7bc67f57cf017441b` |

## Where to start

- **Address recognition.** A traditional single-signature account embeds a P-256 key in 40 bytes. Every new post-quantum account uses the 60-byte SmartAccount proxy from opening onward. Switching algorithms changes the registered authority while the receiving address stays fixed.
- **Account authorization.** The native account draft defines the five v1 proof variants, the 23 methods and 13 events, threshold updates, scoped sessions and recovery. The proxy draft owns the verification script and invocation framing.
- **Wallet files.** Use the NEP-6 extension for the outer document. The encryption draft owns the inner record. The derivation draft owns mnemonic restoration and scheme-specific backup requirements.
- **Single-key payments.** The first witness supplies the scheme and public key. SmartAccount stores both. Later payments use the registered key and carry only the proof tag and signature. Confirm the creation receipt and live authority separately.
- **Stable identity.** The optional `neo-sa-origin/v1` profile links the derivation, client and wallet drafts. A dedicated child opens the account. Current authority comes from live state. A wallet verifies the handover to the daily key before displaying a funding address.
- **Applications and devices.** Use client interoperability for discovery, login and current authority. Use the signer draft for device capabilities, display requirements and framing.
- **Application fees.** The [local sponsorship profile](../../docs/engineering/PAYMASTER-SCOPES.md) binds a deployed contract revision, method and arguments. A plan can set a per-signer limit alongside its total budget and transaction count. The upstream review links identify the proposal and may predate local revisions.

From the repository root run `python -X utf8 -B protocol/verify_protocol.py` and `python -X utf8 -B -m unittest protocol.test_nep_publication`. The latter uses Node.js for the SDK examples. Neither command writes to a network.
