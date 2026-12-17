# Neo N3 verification scripts, accounts and wallets

[Review index #245](https://github.com/neo-project/proposals/issues/245) · [Review notes](../../docs/engineering/NEP-REVIEW.zh-CN.md)

All nine drafts use the Iara profile (`profileDigest = 7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e`, JCS 1,917 bytes). Configure one `HF_Iara` height for the registry, account service and fee plans.

[SmartAccount Fee Sponsorship (Paymaster)](nep-smartaccount-paymaster.md) lets a sponsor pay for a specific application action that users sign with their existing accounts. A plan can also cover account openings with optional or required asset migration. Only successful operations can be included. If the service is deployed at H, opening and plan installation start at H + 1. A plan installed then can sponsor its first transaction from H + 2.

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

9 Standard drafts, **220,611** bytes total (1,959 LF lines total). The Requires column includes related draft topics. NEP headers reserve numeric references for assigned standards.

| # | File | Title (chars) | Type | Status | Created | Requires | Lines | Bytes | SHA-256 |
|---|---|---|---|---|---|---|---|---|---|
| 1 | [`nep-pq-native-witness.md`](nep-pq-native-witness.md) | Post-Quantum Signature Algorithms for Neo N3 (44) | Standard | Draft | 2026-12-11 | - | 280 | 21,513 | `e3510e3434f5f9714c1b566bd0e79e8d81bcc94c515abc8185f6a9110d6a0d11` |
| 2 | [`nep-smartaccount-verification-script.md`](nep-smartaccount-verification-script.md) | SmartAccount Verification Script (32) | Standard | Draft | 2026-12-12 | Signature registry | 109 | 8,830 | `201f4701808140ae267c22ab0985b1b2452404d11b90ae636e298bae3895a797` |
| 3 | [`nep-smartaccount.md`](nep-smartaccount.md) | SmartAccount Witness-First Native Account (41) | Standard | Draft | 2026-12-11 | Signature registry, SA script | 367 | 62,890 | `c99ff33b1035646cb3b4695e3b2cde297e0f5216abd8eaa69c0a1116eff85a7e` |
| 4 | [`nep-pq-key-derivation.md`](nep-pq-key-derivation.md) | Post-Quantum Wallet Key Derivation (34) | Standard | Draft | 2026-12-12 | Signature registry | 148 | 12,728 | `05176d29bfc7f62f3fe7ef3759ab3b1296929fbdc6590cca07ba3521064db848` |
| 5 | [`nep-pq-keystore.md`](nep-pq-keystore.md) | Post-Quantum Private Key Encryption (35) | Standard | Draft | 2026-12-11 | 2, Signature registry, Derivation | 162 | 16,300 | `a386b32fbc0fa9c9439dc7c8a0e83ae58c6090fc05c986cd6b7713fe37b95f5a` |
| 6 | [`nep-pq-wallet.md`](nep-pq-wallet.md) | NEP-6 Wallets for PQ and SmartAccount (37) | Standard | Draft | 2026-12-12 | 6, Signature registry, SA script, SA core, Encryption | 168 | 14,420 | `a913b8a00b588f89b61842a8a52abcc4d4dbd55cab45bcf4bd68253d9a096b6a` |
| 7 | [`nep-smartaccount-client-interop.md`](nep-smartaccount-client-interop.md) | SmartAccount Wallet and dApp Interop (36) | Standard | Draft | 2026-12-11 | Signature registry, SA core, Encryption, Wallet, Derivation | 284 | 40,255 | `de7eab5cd46cd631b6b5a9bcec0f160b12a69c2b2b1628e2e876151547bbab85` |
| 8 | [`nep-pq-hardware-signer.md`](nep-pq-hardware-signer.md) | Post-Quantum Hardware Signer Protocol (37) | Standard | Draft | 2026-12-11 | Signature registry, SA core, Derivation | 148 | 16,267 | `c77467936519f968d1b27af56538a7e0469d37dde59d2e3543e6a36195fa527e` |
| 9 | [`nep-smartaccount-paymaster.md`](nep-smartaccount-paymaster.md) | SmartAccount Fee Sponsorship (Paymaster) (40) | Standard | Draft | 2026-12-13 | 17, Signature registry, SA script, SA core | 293 | 27,408 | `056fa9d2e7154339aad97950e32a22ca54f34fced51c9dac3dab09163048c9a0` |

## Where to start

- **Address recognition.** A traditional single-signature account embeds a P-256 key in 40 bytes. Every new post-quantum account uses the 60-byte SmartAccount proxy from opening onward. Switching algorithms changes the registered authority while the receiving address stays fixed.
- **Account authorization.** The native account draft defines the five authority proofs, one fee-only proof, 27 methods and 13 events, threshold updates, scoped sessions and recovery. The proxy draft owns the verification script and invocation framing.
- **Wallet files.** Use the NEP-6 extension for the outer document. The encryption draft owns the inner record. The derivation draft owns mnemonic restoration and scheme-specific backup requirements.
- **Single-key payments.** The first witness supplies the scheme and public key. SmartAccount stores both. Later payments use the registered key and carry only the proof tag and signature. Confirm the creation receipt and live authority separately.
- **Stable identity.** The optional `neo-sa-origin/v1` profile links the derivation, client and wallet drafts. A dedicated child opens the account. Current authority comes from live state. A wallet verifies the handover to the daily key before displaying a funding address.
- **Applications and devices.** Use client interoperability for discovery, login and current authority. Use the signer draft for device capabilities, display requirements and framing.
- **Application fees.** The [local sponsorship profile](../../docs/engineering/PAYMASTER-SCOPES.md) binds a deployed contract revision, method and arguments. A plan can set a per-signer limit alongside its total budget and transaction count. The upstream review links identify the proposal and may predate local revisions.

From the repository root run `python -X utf8 -B protocol/verify_protocol.py` and `python -X utf8 -B -m unittest protocol.test_nep_publication`. The latter uses Node.js for the SDK examples. Neither command writes to a network.
