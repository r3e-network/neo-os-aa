# Neo N3 SmartAccount & Post-Quantum Protocol (Witness-First)

[中文](README.zh-CN.md) · [Normative Spec (zh-CN)](NEO_SmartAccount_Protocol.md) · [Parameters](profile.json) · [Native ABI](smartaccount-native.abi.json) · [NEP Submissions](neps/README.md)

**Protocol / ABI `1` · Record Schema `1` · Default PQ `ML-DSA-65 (0x04)` · Cross-Family Hash Hedge `SLH-DSA-SHA2-128s (0x07)`**

## Account identity and daily signing

A traditional account embeds a P-256 key in a 40 B single-signature script. A native post-quantum account commits to a scheme and key in a 39 B generic script. Both can pay directly and change address when the key changes. A SmartAccount binds an account ID in a 60 B proxy. It can start with ML-DSA-65 and keep its address through rotation. All three can pay their own GAS as `Signers[0]`.

New single-key accounts can opt into `neo-sa-origin/v1`. A dedicated ML-DSA-65 child opens the account. The same transaction rotates to a distinct daily key. Confirm execution and current authority before accepting funds. A mnemonic and passphrase can locate the identity but cannot replace an independent signer. Changing keys within one algorithm does not remove dependence on that algorithm.

[Wallet and recovery](../docs/SA-WALLET-EXPERIENCE.md) · [Review all eight NEPs](https://github.com/neo-project/proposals/issues/245)

### Before a key change

For ML-DSA-65, a native payment carries a 5,311 B witness. A single-key SmartAccount carries 5,330 B at opening and 3,377 B on later payments. These are serialized witness sizes. Review both pending records before rotation. Rotation cancels both, while applying a threshold or finalizing recovery cancels the other request. [State transitions](NEO_SmartAccount_Protocol.md#45-规范性多维账户状态机与并发干扰矩阵req-sa-sa-004) and [wallet confirmations](../docs/SA-WALLET-EXPERIENCE.md) cover the different effects.

## Why Witness-First Is Rooted in Neo N3

Prior prototype designs carried an ERC-4337 execution wrapper (`UserOperation` `S(Array(13))`, `executeUserOp`, `validateUserOp`, on-chain `0x56` nonce storage, single-target call limit, and 9 signing domains). Ethereum needed that wrapper because EOA verification cannot run contract logic and lacks native gas sponsorship.

Neo N3 **already has** every primitive natively at consensus level:
1. **`Signers[0]` (`tx.Sender`)** pays GAS natively (built-in sponsorship, no `EntryPoint`).
2. **`Signers[i].Scopes` (`WitnessScope`)** enforces `None`, `CalledByEntry`, `CustomContracts`, `CustomGroups`, and `WitnessRules`.
3. **`TriggerType.Verification` + `Contract.verify()`** makes witness verification first-class programmable authorization.
4. **`Transaction.Nonce` + `ValidUntilBlock` + dBFT single-block finality** eliminates on-chain nonce storage without sequential per-account nonce dependencies (subject to mempool per-account policy quotas).

Because no mainnet network has launched yet, SmartAccount drops backward-compatibility baggage and adopts a clean two-layer **Witness-First** architecture:

| Dimension | Legacy Wrapper Model (ERC-4337 Style) | SmartAccount Witness-First (Neo N3 Native) |
|---|---|---|
| Transaction Model | 13-field `UserOperation` + `executeUserOp` | Native Neo N3 `Transaction v0` + `SmartAccount.verify(accountId, proof)` |
| Script Capability | Single target, single method | **Arbitrary N3 scripts** (batch transfers, DeFi composability, NEO voting, GAS claim) |
| Replay Protection | On-chain `0x56 ‖ a20 ‖ ns32` storage (costs GAS) | Native `Transaction.Nonce` + `ValidUntilBlock` (**zero storage cost**) |
| ML-DSA Threshold Limit | **4-of-10** (capped by 16 KiB serializer) | **10-of-10** (33,096 B / 0.806 GAS < 1.5 GAS `MaxVerificationGas`) |
| SLH-DSA Threshold Limit | Impossible (2-of-3 > 16 KiB) | **8-of-10** (62,854 B / 1.278 GAS < 67,072 B witness ceiling) |
| Signing Domains | 9 + 1 (`Dnative5`) | **5** (`Dnative`, `DsaTx`, `DsaAdmin`, `DsaGuardian`, `DsaMsg`) |
| Native ABI | 19 methods / 7 events / 19-field release table | **23 methods / 13 events** / dual-mode AI sessions + `getTxSessionKey` + `revokeAllSessions` + social recovery + `verifyMessage` + `getAccount` + `getProtocolInfo` |
| User Decode Surcharge | Unconditional `4,096` CPU surcharge per entry | **0** extra decode surcharge |

## Directory Contents

- [`NEO_SmartAccount_Protocol.md`](NEO_SmartAccount_Protocol.md) — Complete normative specification (`REQ-SA-*`).
- [`profile.json`](profile.json) — Machine-readable profile (`JCS = 1,627 B`, `profileDigest = 66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6`).
- [`smartaccount-native.abi.json`](smartaccount-native.abi.json) — Closed 23-method / 13-event SmartAccount native ABI.
- [`requirements.json`](requirements.json) — Stable requirement registry (`55` requirements across `16` domains).
- [`gen_vectors.py`](gen_vectors.py) & [`vectors.json`](vectors.json) — Deterministic golden vectors (`core20`, `39 B` native script, `60 B` proxy script, `Dnative`, `DsaTx`, `DsaAdmin`, `DsaGuardian`, `DsaMsg`, and per-scheme fee/threshold bounds).
- [`verify_protocol.py`](verify_protocol.py) — Fail-closed offline verification suite checking JCS digest, NeoVM script opcodes, vectors, ABI parity, requirement anchors, and NEP-1 compliance.
- [Eight NEP drafts](neps/README.md) — [Upstream review index #245](https://github.com/neo-project/proposals/issues/245). Each proposal has its own discussion and draft PR. Run `python -X utf8 -B -m unittest protocol.test_nep_publication` to check the local drafts.
