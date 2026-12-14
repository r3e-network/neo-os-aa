# Neo N3 SmartAccount Witness-First

**[Normative specification: SmartAccount Witness-First Protocol](protocol/NEO_SmartAccount_Protocol.md)** · **[中文](README.zh-CN.md)** · [Protocol parameters](protocol/profile.json) · [Native ABI (23 methods / 13 events)](protocol/smartaccount-native.abi.json) · [Golden vectors](protocol/vectors.json) · [NEP drafts](protocol/neps/README.md)

## One address from the first payment through rotation

On a network with SmartAccount and ML-DSA-65 enabled, a new account can use post-quantum signatures from the first payment. The wallet uses the same 60 B verification script from the first receiving QR code onward. The address stays the same through rotation, threshold changes, sessions and recovery.

The first payment registers the scheme and key. Subsequent single-key proofs carry only a tag and signature. The first signer, `Signers[0]`, pays GAS.

### [Changes in the v1 draft](docs/engineering/SA-PQ-V1-DECISIONS.zh-CN.md)

- To return from threshold control to one key, propose `M=0, N=1, members=[custodyKeyHash]`. Both proposal and execution check that this sole target matches the current custody key and remains usable. The active single-key account has no threshold roster.
- Scheme discovery uses the candidate block height. A future ID is absent before introduction. After full retirement it remains visible with status 0.
- The first payment requires the account service in the committed parent snapshot. If the service first deploys during `OnPersist` at `H_SA`, the earliest eligible payment block is normally `H_SA + 1`.

## Recognizing existing addresses

Both accounts can pay directly. Sponsorship is optional. The lengths below refer to verification scripts.

| Account | Verification script | After rotation |
|---|---|---|
| Traditional account (single key) | 40 B, embeds a P-256 public key | New address |
| SmartAccount | 60 B, binds an account ID. After registration the node reads current authority on chain. | Same address |

Traditional accounts retain their original addresses. Moving their assets into SmartAccount requires an explicit transfer. Replacing a registered key never requires moving assets.

SmartAccount is a **Neo N3-native Witness-First** protocol for programmable accounts and post-quantum authentication. It uses `TriggerType.Verification` and `Signers[].Scopes` (`WitnessScope`). In v1, `Signers[0]` pays GAS and signs each transaction. The protocol reuses `Transaction.Nonce`, `ValidUntilBlock` and dBFT finality for replay protection without a separate account nonce.

The [Paymaster draft](protocol/neps/nep-smartaccount-paymaster.md) requires separate activation at `HF_Paymaster`. A sponsor approves a spending plan once. An existing user signs an eligible application call with their own address. Opening and migration use separate plan types. The sponsor pays only for a successful operation included in an accepted block.

- **Signature registry and account service** `HF_PostQuantum` enables the scheme registry. When `SmartAccountEnabled` is true, `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`. The explicit height must be at least the fork height. Omit it when the service is disabled. Before activation only the original transaction rules apply. At H_SA and later, eligible SmartAccount transactions may use the extended invocation limit. Use the next block height for mempool checks and the block's own height for replay.
  - **SmartAccount Native Singleton** Deterministic 60-byte `proxyScript(accountId)` calling `SmartAccount.verify(accountId, proof)` (`SmartAccountEnabled` / `SmartAccountActivationHeight >= HF_PostQuantum`) with tagged `proofBlob` (`0x00` single-key, `0x01` single-key bootstrap, `0x02` compact bitmask M-of-N threshold, `0x03` dual-mode scoped delegation / `PolicyGuard` with `DirectContract`/`CalledByGuard` + sound Neo N3 boolean `WitnessRules` sub-scoping inside max nesting depth `3` (`Deny`/`And`/`Or`/`ScriptHash`/`CalledByContract`/`CalledByEntry`/`Group`) + `maxFeePerTx` + Layer-2 `getTxSessionKey` + `revokeAllSessions`, `0x04` direct M-of-N threshold genesis without initial delay), Witness-First `authProof == []` direct entry-frame master self-authentication alongside live `Runtime.CheckWitness` snapshot liveness across all five proof tags (`0x00`–`0x04`), atomic multi-call batching (`batchContractCallsScript`), native `Signers[0]` fee sponsorship (`buildSponsoredSigners`), native non-reentrant Social Recovery (`setGuardians` / `initiateRecovery` / `cancelRecovery` / `finalizeRecovery` / `getRecovery`), separated 4-timelock `40,320`-block 15 s floor (`201,600` blocks at 3 s MainNet block time via Neo Policy), `hybridCoAuth` 5-level PQ taxonomy, 16-feature Neo N3 interop matrix, and `verifyMessage` (ERC-1271 read-only `DsaMsg` verification). Custody rotation (`rotateCustody`), scoped delegation (`grantSessionKey`), social recovery, and built-in M-of-N key threshold upgrades (`proposeThreshold` / `applyThreshold` / `cancelThreshold` using unified Mode 1 quorum authority) never change the receiving address.
- **Extensible Cross-Family Scheme Space (`0x01..0xFF` / `1..255`):** Pluggable O(1) 256-slot `CryptoLib` descriptor table with declarative `Retiring` hardfork lifecycle (`01`–`07` defined in the baseline profile). Active at `HF_PostQuantum`: `01` (`secp256r1`), `02` (`secp256k1`), `04` (`ML-DSA-65` FIPS 204). Reserved at launch: `03` (`UOV-Is-pkc`), `05` (`FN-DSA-512`), `06` (`Falcon-padded-512`), `07` (`SLH-DSA-SHA2-128s` FIPS 205, hash-based diversity candidate). An independent fee payer cannot authorize spending account funds.

| ID | Scheme | Family | `pk` / `sig` (B) | Verify CPU | Opening Inv (B) | Max Threshold | Baseline (`HF_PostQuantum`) |
| ---: | --- | --- | ---: | ---: | ---: | --- | --- |
| `01` | `secp256r1-SHA256-prehashed` (low-S) | ECDSA | `33 / 64` | `32,768` | `101` | `10-of-10` (`646 B`) | **Active** |
| `02` | `secp256k1-SHA256-prehashed` (low-S) | ECDSA | `33 / 64` | `32,768` | `101` | `10-of-10` (`646 B`) | **Active** |
| `03` | `UOV-Is-pkc-OV16-160-64` | MQ | `66,576 / 96` | `524,288` | `66,679` | `9-of-10` (`870 B`) | Reserved |
| `04` | `ML-DSA-65-pure` (FIPS 204) | Lattice | `1,952 / 3,309` | `262,144` | `5,266` | `10-of-10` (`33,096 B`) | **Active** |
| `05` | `FN-DSA-512-reserved` | Lattice | — | — | — | — | Reserved |
| `06` | `Falcon-padded-512` | Lattice | `897 / 666` | `524,288` | `1,568` | `9-of-10` (`6,000 B`) | Reserved |
| `07` | `SLH-DSA-SHA2-128s-pure` (FIPS 205) | Hash | `32 / 7,856` | `524,288` | `7,893` | `8-of-10` (`62,854 B`) | Reserved |

## Does changing keys require another account?

**A SmartAccount keeps its receiving address and QR code.** The first payment can open the account. The wallet then uses the original ID to look up who can sign. The user approves a key change. Threshold rules, guardian recovery and limited sessions all keep the same address.

[Follow three transactions](docs/SA-WALLET-EXPERIENCE.md#three-transactions-from-one-address) · [See the verification architecture](docs/ARCHITECTURE.md) · [Integrate GAS payments](docs/SDK.md#pay-gas-from-a-single-key-account)

## Account identity and daily signing

A traditional account embeds a P-256 key in its 40 B single-signature script. A post-quantum account uses the 60 B SmartAccount script from its first payment. Its original account ID and receiving address stay fixed through key and algorithm changes.

New accounts use `proxyScript(accountId)`. The first `0x01` witness supplies a scheme ID, public key and signature. Verification is read-only. During Application the `bootstrapAccount` prefix registers the key and account. Confirm both execution and payment before reusing the account. Later single-key payments push `0x00 || rawSig`. The node resolves the scheme and key from current state. For ML-DSA-65 the invocation falls from 5,266 B to 3,313 B.

New single-key accounts can opt into `neo-sa-origin/v1`. A dedicated ML-DSA-65 child opens the account. The same transaction rotates to a distinct daily key. Confirm execution and current authority before accepting funds. A mnemonic and passphrase can locate the identity but cannot replace an independent signer. Changing keys within one algorithm does not remove dependence on that algorithm.

[Wallet and recovery](docs/SA-WALLET-EXPERIENCE.md) · [Review the nine draft NEPs](https://github.com/neo-project/proposals/issues/245)

## Whitepapers and presentations by protocol

SmartAccount covers account identity, thresholds, delegated sessions and recovery. The post-quantum signature protocol covers the scheme registry, registered keys and signing devices for post-quantum accounts. Each has its own activation conditions.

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

The [publication baseline](docs/engineering/VERIFICATION-AND-GATES.md) covers 1,605 native tests. Run these additional checks separately.
- **JavaScript SDK (`sdk/js`, 70 unit + 5 package tests):** `npm run build && npm test && npm run types:check && npm run test:package` (built-in Node 24+ `node:crypto` ML-DSA-65 / SLH-DSA-128s verification fallback)
- **Frontend & Localchain RPC (`frontend`, 11 localchain + 345 unit tests):** `node scripts/sync-frontend-docs.mjs --check`, `node --test tests/localchain/native-rpc-transport.test.mjs`, `cd frontend && npm test && npm run build` (consolidated local verifier: `scripts/verify_repo.sh`)
- **[Formal verification](docs/SA-FORMAL-VERIFICATION.zh-CN.md)** covers 102 protocol proofs, 65 core model mutation checks and 11 separate CIL proofs. Run `python -m unittest discover -s formal -p 'test_*.py'` and `python formal/verify.py --model-only`. Check the Release overlay separately with `python formal/check_cil.py contracts/native/bin/Release/net10.0/Neo.dll`. Full implementation refinement remains an [open gate](docs/SA-NATIVE-OPEN-BOUNDARIES.json).

There is no public activation claim. [Native source and build](contracts/native/README.md) · [Operations](docs/OPERATIONS.md) · [Open acceptance gates](docs/SA-NATIVE-OPEN-BOUNDARIES.json). Local conformance passes do not establish public hardfork activation, external maintainer acceptance, or hardware-signer integration.
