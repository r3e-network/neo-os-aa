# Neo N3 verification scripts, accounts and wallets

[Review index #245](https://github.com/neo-project/proposals/issues/245) · [Review notes](../../docs/engineering/NEP-REVIEW.zh-CN.md)

The generic Track A and SmartAccount verification scripts have independent activation schedules and different receiving addresses. The eight drafts use one baseline (`profileDigest = 66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6`, JCS 1,627 bytes).

## Which address stays the same?

A SmartAccount keeps the same receiving address when its signer, scheme or authorization policy changes. The wallet selects the opening or registered payment path for that account. See the [wallet decision flow](nep-smartaccount-client-interop.md#32-one-account-through-the-payment-lifecycle-informative), [verification architecture](nep-smartaccount.md#identity-across-authority-changes-informative) and [script example](nep-smartaccount-verification-script.md#address-continuity-example-informative).

A [native post-quantum address](nep-pq-native-witness.md#address-changes-and-wallet-choice-informative) commits to one credential. Replacing it changes the address. The [NEP-6 wallet](nep-pq-wallet.md#example-of-a-change-of-signer-informative) preserves the distinction. The diagrams describe existing behavior and introduce no new proof or activation rule.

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

## Measured inventory

8 Standard drafts, **172,067** bytes total (1,593 LF lines total). The Requires column includes related draft topics. NEP headers reserve numeric references for assigned standards.

| # | File | Title (chars) | Type | Status | Created | Requires | Lines | Bytes | SHA-256 |
|---|---|---|---|---|---|---|---|---|---|
| 1 | [`nep-pq-native-witness.md`](nep-pq-native-witness.md) | Post-Quantum Native Verification Script (39) | Standard | Draft | 2026-12-11 | - | 375 | 33,776 | `942d5a05e63232e5cf0e04071a54685984833d0fa71b7a771c4277dac2053de8` |
| 2 | [`nep-smartaccount-verification-script.md`](nep-smartaccount-verification-script.md) | SmartAccount Verification Script (32) | Standard | Draft | 2026-12-12 | PQ script | 101 | 8,173 | `539e0d44213d49abc639e2720431eb4ff17c700174bf08d646cb5eda563edf0d` |
| 3 | [`nep-smartaccount.md`](nep-smartaccount.md) | SmartAccount Witness-First Native Account (41) | Standard | Draft | 2026-12-11 | PQ script, SA script | 311 | 51,845 | `fed98f5d4a5d96065d1c8f54bc5d65fb0047b63e931cb1d8017b143fdedd758a` |
| 4 | [`nep-pq-key-derivation.md`](nep-pq-key-derivation.md) | Post-Quantum Wallet Key Derivation (34) | Standard | Draft | 2026-12-12 | PQ script | 138 | 10,816 | `2ab0fb72c9a0b123358f645a5cb53347e4010ac3f43dc92e7adc0ee192878b43` |
| 5 | [`nep-pq-keystore.md`](nep-pq-keystore.md) | Post-Quantum Private Key Encryption (35) | Standard | Draft | 2026-12-11 | 2, PQ script, Derivation | 141 | 11,626 | `65024d1f4188b34ca4044962afdc2efdf3cc527376a421f295e30dd8a8592140` |
| 6 | [`nep-pq-wallet.md`](nep-pq-wallet.md) | NEP-6 Wallets for PQ and SmartAccount (37) | Standard | Draft | 2026-12-12 | 6, PQ script, SA script, SA core, Encryption | 172 | 11,483 | `b923d3542c672603ba7cd4c5fe313642b6b9c2c255462d9f9f0ece1a2db70788` |
| 7 | [`nep-smartaccount-client-interop.md`](nep-smartaccount-client-interop.md) | SmartAccount Wallet and dApp Interop (36) | Standard | Draft | 2026-12-11 | PQ script, SA core, Encryption, Wallet, Derivation | 276 | 38,868 | `f9b5d6bd292eb4dcd008a0d2c61afe30a092536a8628293e86c553fc79575c98` |
| 8 | [`nep-pq-hardware-signer.md`](nep-pq-hardware-signer.md) | Post-Quantum Hardware Signer Protocol (37) | Standard | Draft | 2026-12-11 | PQ script, SA core, Derivation | 142 | 15,968 | `94fc4ae4a522d07d5e8518c36823e5c4b7b4a29ea9c4c00a593baa742470bfc9` |

## Where to start

- **Address recognition.** A traditional single-signature script embeds a P-256 key in 40 bytes. The generic Track A template commits to a scheme and key in 39 bytes. The 60-byte proxy commits to the original SmartAccount ID and the service. The same initial key can produce two addresses.
- **Account authorization.** The native account draft owns all five proof variants, the 23 methods and 13 events, threshold updates, scoped sessions and recovery. The proxy draft owns the verification script and invocation framing.
- **Wallet files.** Use the NEP-6 extension for the outer document. The encryption draft owns the inner record. The derivation draft owns mnemonic restoration and scheme-specific backup requirements.
- **Single-key payments.** The first witness supplies the scheme and public key. SmartAccount stores both. Later payments use the registered key and carry only the proof tag and signature. Confirm the creation receipt and live authority separately.
- **Stable identity.** The optional `neo-sa-origin/v1` profile links the derivation, client and wallet drafts. A dedicated child opens the account. Current authority comes from live state. A wallet verifies the handover to the daily key before displaying a funding address.
- **Applications and devices.** Use client interoperability for discovery, login and current authority. Use the signer draft for device capabilities, display requirements and framing.

From the repository root run `python -X utf8 -B protocol/verify_protocol.py` and `python -X utf8 -B -m unittest protocol.test_nep_publication`. The latter uses Node.js for the SDK examples. Neither command writes to a network.
