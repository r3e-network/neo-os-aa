# Neo N3 SmartAccount Witness-First

**[Normative specification: SmartAccount Witness-First Protocol](protocol/NEO_SmartAccount_Protocol.md)** · **[中文](README.zh-CN.md)** · [Protocol parameters](protocol/profile.json) · [Native ABI (27 methods / 13 events)](protocol/smartaccount-native.abi.json) · [Golden vectors](protocol/vectors.json) · [NEP drafts](protocol/neps/README.md)

## One address from the first payment through rotation

On a network running the [Iara rules](docs/engineering/IARA.md), a new account can use a post-quantum signature for its first payment. The wallet creates one 60 B verification script before showing the first receiving QR code. The address survives key rotation, threshold changes, delegated sessions and recovery.

The first payment registers the scheme and key. Subsequent single-key proofs carry only a tag and signature. The first signer, `Signers[0]`, pays GAS.

### [Changes in the v1 draft](docs/engineering/SA-PQ-V1-DECISIONS.zh-CN.md)

- To return from threshold control to one key, propose `M=0, N=1, members=[custodyKeyHash]`. Both proposal and execution check that this sole target matches the current custody key and remains usable. The active single-key account has no threshold roster.
- Scheme discovery uses the candidate block height. A future ID is absent before introduction. After full retirement it remains visible with status 0.
- Let H be the `HF_Iara` height. When `OnPersist` first deploys the service at H, the first opening or fee plan can be included at H + 1. A new plan can pay from H + 2 because verification reads committed parent state.

## Recognizing existing addresses

Both accounts can pay directly. Sponsorship is optional. The lengths below refer to verification scripts.

| Account | Verification script | After rotation |
|---|---|---|
| Traditional account (single key) | 40 B, embeds a P-256 public key | New address |
| SmartAccount | 60 B, binds an account ID. After registration the node reads current authority on chain. | Same address |

Traditional accounts retain their original addresses. Moving their assets into SmartAccount requires an explicit transfer. Replacing a registered key never requires moving assets.

## Who signs and who pays

The user authorizes a transaction through `SmartAccount.verify(accountId, proof)`. Neo checks the witness during `TriggerType.Verification` and applies `Signers[].Scopes` when the script executes. Transactions retain the N3 nonce, `ValidUntilBlock` and dBFT finality without an extra sequential account counter.

A user can pay directly or ask a separate fee payer to sign each transaction. With [Paymaster](protocol/neps/nep-smartaccount-paymaster.md), a sponsor approves a plan once. The user still signs each operation. Nodes check the user, target, permitted execution and fees against that plan. Only a successful operation in an accepted block consumes sponsor funds and quota. The fee-only proof (`05`) cannot authorize spending the user’s assets.

## Iara activation and signer selection

One `HF_Iara` height enables the registry, SmartAccount and Paymaster. Mempool checks use the next block height. Replay uses the block’s own height. Prior rules apply before activation. Only eligible SmartAccount witnesses may use the extended invocation limit after activation.

The proxy script binds the account ID. Proof tags select a single key (`00`), single-key opening (`01`), threshold (`02`), limited session (`03`) or threshold opening (`04`). Proof tags and algorithm IDs are separate fields. The wallet selects the signing key from current on-chain authority.

Offer **Falcon-padded-1024** (`09`) first for new daily keys. This is wallet guidance. Existing ML-DSA-65 accounts can keep their keys. Changing algorithms requires explicit approval. Stop if the chosen signer does not support the selected scheme.

| ID | Scheme | Family | `pk` / `sig` (B) | Verify CPU | Opening Inv (B) | Max Threshold | Baseline (`HF_Iara`) |
| ---: | --- | --- | ---: | ---: | ---: | --- | --- |
| `01` | `secp256r1-SHA256-prehashed` (low-S) | ECDSA | `33 / 64` | `32,768` | `101` | `10-of-10` (`646 B`) | **Active** |
| `02` | `secp256k1-SHA256-prehashed` (low-S) | ECDSA | `33 / 64` | `32,768` | `101` | `10-of-10` (`646 B`) | **Active** |
| `03` | `UOV-Is-pkc-OV16-160-64` | MQ | `66,576 / 96` | `32,768` | `66,679` | `10-of-10` (`966 B`) | **Active** |
| `04` | `ML-DSA-65-pure` (FIPS 204) | Lattice | `1,952 / 3,309` | `1,048,576` | `5,266` | `10-of-10` (`33,096 B`) | **Active** |
| `05` | `FN-DSA-512-reserved` | Lattice | — | — | — | — | Reserved |
| `06` | `Falcon-padded-512` | Lattice | `897 / 666` | `524,288` | `1,568` | `10-of-10` (`6,666 B`) | Reserved |
| `07` | `SLH-DSA-SHA2-128s-pure` (FIPS 205) | Hash | `32 / 7,856` | `524,288` | `7,893` | `8-of-10` (`62,854 B`) | Reserved |
| `08` | `SQIsign-I-p324-3` | Isogeny | `83 / 200` | `8,388,608` | `288` | `10-of-10` (`2,006 B`) | **Active** |
| `09` | `Falcon-padded-1024` | Lattice | `1,793 / 1,280` | `262,144` | `3,078` | `10-of-10` (`12,806 B`) | **Active** |

The last size in each row is the threshold invocation. The [vectors](protocol/vectors.json) assume one scheme, a 67,072 B invocation limit and a 30 GAS (`3,000,000,000` datoshi) verification budget. Reserved rows show capacity estimates only.

**Check UOV registration against block policy.** At 100,000 datoshi/B, the 66,614 B key entry alone costs 66.614 GAS. A block with a 20 GAS system fee cap cannot include this first registration. A sponsor cannot raise that cap. Check the target chain’s storage price, fee policy and existing key record before requesting a signature.

## Does changing keys require another account?

**A SmartAccount keeps its receiving address and QR code.** The first payment can open the account. The wallet then uses the original ID to look up who can sign. The user approves a key change. Threshold rules, guardian recovery and limited sessions all keep the same address.

[Follow three transactions](docs/SA-WALLET-EXPERIENCE.md#three-transactions-from-one-address) · [See the verification architecture](docs/ARCHITECTURE.md) · [Integrate GAS payments](docs/SDK.md#pay-gas-from-a-single-key-account)

## Account identity and daily signing

A traditional account embeds a P-256 key in its 40 B single-signature script. A post-quantum account uses the 60 B SmartAccount script from its first payment. Its original account ID and receiving address stay fixed through key and algorithm changes.

New accounts use `proxyScript(accountId)`. The first `0x01` witness supplies a scheme ID, public key and signature. Verification is read-only. During Application the `bootstrapAccount` prefix registers the key and account. Confirm both execution and payment before reusing the account. Later single-key payments push `0x00 || rawSig`. The node resolves the scheme and key from current state. The invocation falls from 3,078 B to 1,284 B for Falcon-padded-1024. For ML-DSA-65 it falls from 5,266 B to 3,313 B.

New single-key accounts can opt into `neo-sa-origin/v1`. A dedicated ML-DSA-65 child opens the account. The same transaction rotates to a distinct daily key. Confirm execution and current authority before accepting funds. A mnemonic and passphrase can locate the identity but cannot replace an independent signer. Changing keys within one algorithm does not remove dependence on that algorithm.

[Wallet and recovery](docs/SA-WALLET-EXPERIENCE.md) · [Review the nine draft NEPs](https://github.com/neo-project/proposals/issues/245)

## Neo N3 Accounts in the Post-Quantum Era

The [English and Chinese editions](docs/INDEX.md#neo-n3-accounts-in-the-post-quantum-era) include a technical whitepaper and an operations guide. Each has an editable presentation and speaker notes.

## Whitepapers and presentations by protocol

SmartAccount covers account identity, thresholds, delegated sessions and recovery. The post-quantum signature protocol covers the scheme registry, registered keys and signing devices for post-quantum accounts. Both use the same Iara activation height as Paymaster.

| Protocol | English | 中文 |
| --- | --- | --- |
| **SmartAccount** · 27 slides · 34 PDF pages | [PDF](docs/Neo-SmartAccount-Whitepaper-en-US.pdf) · [PPTX](docs/Neo-SmartAccount-Protocol-Design-en-US.pptx) · [Script](docs/Neo-SmartAccount-Protocol-Design-en-US.script.md) | [PDF](docs/Neo-SmartAccount-Whitepaper-zh-CN.pdf) · [PPTX](docs/Neo-SmartAccount-Protocol-Design-zh-CN.pptx) · [讲稿](docs/Neo-SmartAccount-Protocol-Design-zh-CN.script.md) |
| **Post-quantum signatures** · 22 slides · 24 PDF pages | [PDF](docs/Neo-Post-Quantum-Whitepaper-en-US.pdf) · [PPTX](docs/Neo-Post-Quantum-Protocol-Design-en-US.pptx) · [Script](docs/Neo-Post-Quantum-Protocol-Design-en-US.script.md) | [PDF](docs/Neo-Post-Quantum-Whitepaper-zh-CN.pdf) · [PPTX](docs/Neo-Post-Quantum-Protocol-Design-zh-CN.pptx) · [讲稿](docs/Neo-Post-Quantum-Protocol-Design-zh-CN.script.md) |

Both protocols show account authorization on **slide 3** and **PDF page 4**. The [Paymaster draft](protocol/neps/nep-smartaccount-paymaster.md) covers calls from existing users as well as opening and migration. See [the plan rules](docs/engineering/PAYMASTER-SCOPES.md), SmartAccount pages 27–28 and slides 26–27. The [upstream draft](https://github.com/neo-project/proposals/pull/263) may differ from this local revision. The 12-chapter signature paper covers the registry separately.

Build separately with `python scripts/build_materials.py --protocol smartaccount` or `--protocol pq`. Run `python scripts/build_materials.py --check` to verify both families.

## Verify locally

From the repository root (Python 3.11+, .NET 10 SDK, Node.js 22.12+):

```sh
python protocol/verify_protocol.py
python scripts/check_native_smartaccount_abi.py
python scripts/check_requirement_ids.py
python scripts/native_purity.py
python scripts/native_source_budget.py
dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release --nologo
```

The [publication baseline](docs/engineering/VERIFICATION-AND-GATES.md) records the current 1,724 native tests, 74 unit tests for the SDK and 345 unit tests for the frontend. Run these checks again for Iara.
- **JavaScript SDK (`sdk/js`, 74 unit + 5 package tests):** `npm run build && npm test && npm run types:check && npm run test:package` (built-in Node 24+ `node:crypto` ML-DSA-65 / SLH-DSA-128s verification fallback)
- **Frontend & Localchain RPC (`frontend`, 11 localchain + 345 unit tests):** `node scripts/sync-frontend-docs.mjs --check`, `node --test tests/localchain/native-rpc-transport.test.mjs`, `cd frontend && npm test && npm run build` (consolidated local verifier: `scripts/verify_repo.sh`)
- **[Formal verification](docs/SA-FORMAL-VERIFICATION.zh-CN.md)** covers 103 protocol proofs, 65 core model mutation checks and 11 separate CIL proofs. The same report records the BoundCall session model (`scopeMode = 3`) with 42 research proofs and 12 rejected mutations. Run `python -m unittest discover -s formal -p 'test_*.py'` and `python formal/verify.py --model-only`. Check the Release overlay separately with `python formal/check_cil.py contracts/native/bin/Release/net10.0/Neo.dll`. Full implementation refinement remains an [open gate](docs/SA-NATIVE-OPEN-BOUNDARIES.json).

There is no public activation claim. [Native source and build](contracts/native/README.md) · [Operations](docs/OPERATIONS.md) · [Open acceptance gates](docs/SA-NATIVE-OPEN-BOUNDARIES.json). Local conformance passes do not establish public hardfork activation, external maintainer acceptance, or hardware-signer integration.
