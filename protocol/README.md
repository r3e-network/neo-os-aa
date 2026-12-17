# Neo N3 SmartAccount & Post-Quantum Protocol (Witness-First)

[中文](README.zh-CN.md) · [Normative Spec (zh-CN)](NEO_SmartAccount_Protocol.md) · [Parameters](profile.json) · [Native ABI](smartaccount-native.abi.json) · [NEP Submissions](neps/README.md)

**Protocol and ABI `1` · Record schema `1` · Activation `HF_Iara` · Preferred daily key `Falcon-padded-1024 (0x09)`**

## Account identity and daily signing

A traditional account embeds a P-256 key in its 40 B single-signature script. A post-quantum account uses the 60 B SmartAccount script from its first payment. Its original account ID and receiving address stay fixed through key and algorithm changes.

New single-key accounts can opt into `neo-sa-origin/v1`. A dedicated ML-DSA-65 child opens the account. The same transaction rotates to a distinct daily key. Confirm execution and current authority before accepting funds. A mnemonic and passphrase can locate the identity but cannot replace an independent signer. Changing keys within one algorithm does not remove dependence on that algorithm.

[Wallet and recovery](../docs/SA-WALLET-EXPERIENCE.md) · [Review the nine draft NEPs](https://github.com/neo-project/proposals/issues/245)

## What changes after opening

The opening proof (`01`) supplies the scheme ID, public key and signature. During execution, `bootstrapAccount` records the scheme and key. Later single-key payments use `00 || signature`. A verifier reads the key from current on-chain authority. Totals below include the invocation script, the 60 B verification script and both length prefixes. Price storage and execution separately.

| Active PQ signature at Iara | Opening witness | Later payment | Selection considerations |
|---|---:|---:|---|
| `09` Falcon-padded-1024 | 3,142 B | 1,348 B | Preferred daily key for a new account. The signer must support this variant. |
| `04` ML-DSA-65 | 5,330 B | 3,377 B | Existing keys remain usable. A later witness saves 1,953 B. |
| `03` UOV-Is-pkc | 66,745 B | 161 B | The 66,614 B key record costs 66.614 GAS at 100,000 datoshi/B. A 20 GAS block system fee cap precludes first registration. |
| `08` SQIsign-I-p324-3 | 352 B | 265 B | Higher verification cost. Back up a 270 B private key or a protected reference. |

Scheme IDs and proof tags are distinct. ECDSA schemes `01` and `02` also activate at Iara. IDs `05`, `06` and `07` stay reserved. If the signer lacks the selected algorithm, stop and notify the user. Never silently choose another algorithm.

## Verification and fee payment on Neo N3

1. The wallet builds a native `Transaction v0`. Replay protection uses `Transaction.Nonce`, `ValidUntilBlock` and dBFT finality. Separate signing domains cover transactions (`DsaTx`), administration (`DsaAdmin`), guardians (`DsaGuardian`) and messages (`DsaMsg`).
2. Under `TriggerType.Verification`, the proxy calls `SmartAccount.verify(accountId, proof)`. The account can use a single key, threshold or scoped session. During execution `Signers[i].Scopes` limits where each witness applies.
3. `Signers[0]` pays GAS. A user may pay directly or a third party may sign each transaction. With [Paymaster](neps/nep-smartaccount-paymaster.md), the sponsor approves a plan in advance. The user still signs. Only eligible operations that succeed in an accepted block consume plan funds.

The [deployment guide](../docs/engineering/IARA.md) explains the common height H for the registry, SmartAccount and Paymaster. Verification depends on the committed parent. If the service deploys at H, an opening or installation of a plan can first occur at H + 1. The new plan can first pay at H + 2.

## Directory Contents

- [`NEO_SmartAccount_Protocol.md`](NEO_SmartAccount_Protocol.md) — Complete normative specification (`REQ-SA-*`).
- [`profile.json`](profile.json) — Machine-readable profile (`JCS = 1,917 B`, `profileDigest = 7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e`).
- [`smartaccount-native.abi.json`](smartaccount-native.abi.json) — Closed 27-method / 13-event SmartAccount native ABI.
- [`requirements.json`](requirements.json) — Stable requirement registry (`55` requirements across `16` domains).
- [`gen_vectors.py`](gen_vectors.py) and [`vectors.json`](vectors.json) cover the proxy, four domains, proof sizes and wallet examples.
- [`verify_protocol.py`](verify_protocol.py) — Fail-closed offline verification suite checking JCS digest, NeoVM script opcodes, vectors, ABI parity, requirement anchors, and NEP-1 compliance.
- [Nine NEP drafts](neps/README.md) — [Upstream review index #245](https://github.com/neo-project/proposals/issues/245). Each proposal has its own discussion and draft PR. Run `python -X utf8 -B -m unittest protocol.test_nep_publication` to check the local drafts.
