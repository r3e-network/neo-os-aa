# Neo N3 SmartAccount Witness-First

**[Normative specification: SmartAccount Witness-First Protocol](protocol/NEO_SmartAccount_Protocol.md)** · **[中文](README.zh-CN.md)** · [Protocol parameters](protocol/profile.json) · [Native ABI (23 methods / 13 events)](protocol/smartaccount-native.abi.json) · [Golden vectors](protocol/vectors.json) · [NEP drafts](protocol/neps/README.md)

## One address from the first payment through rotation

On a network with SmartAccount and ML-DSA-65 enabled, a new account can use post-quantum signatures from the first payment. The wallet uses the same 60 B verification script from the first receiving QR code onward. The address stays the same through rotation, threshold changes, sessions and recovery.

The first payment registers the scheme and key. Subsequent single-key proofs carry only a tag and signature. The first signer, `Signers[0]`, pays GAS.

## Recognizing existing addresses

All three formats support direct payment. Sponsorship is optional. The lengths below refer to verification scripts.

| Account | Verification script | After rotation |
|---|---|---|
| Traditional account (single key) | 40 B, embeds a P-256 public key | New address |
| Native post-quantum account (Track A) | 39 B, commits to the scheme and public key. Each witness supplies both and a signature. | New address |
| SmartAccount (Track B) | 60 B, binds an account ID. After registration the node reads current authority on chain. | Same address |

The 39 B registration-free path requires separate network activation and also supports ECDSA. Its length alone cannot identify the scheme. Traditional multisignature scripts have a separate format. Existing fixed-key addresses retain their balances until the owner explicitly transfers funds to a SmartAccount.

SmartAccount is a **Neo N3-native Witness-First** protocol for programmable smart accounts and post-quantum authentication: authentication lives natively in `TriggerType.Verification` + `Signers[].Scopes` (`WitnessScope`), native `Signers[0]` pays fees without a paymaster or `EntryPoint`, and native `Transaction.Nonce` + `ValidUntilBlock` + dBFT finality provide zero-storage replay protection.

- **Three-Layer Decoupled Architecture (`HF_PostQuantum` / `Track A` / `Track B`):**
  - **Layer 0 & Track A (Stateless Native PQ Witness):** 39-byte unified `VerificationScript` calling `System.Crypto.CheckSigGeneric` (`0x2d9c4132`) over unified commitment `C = keyHash = SHA256(U8(schemeId) || pk)`, `Dnative` (37 B), and a canonical minimal-push 3-item `InvocationScript` (`PUSH1..16` / `PUSHINT8` / `PUSHINT16` for `schemeId` across `0x01..0xFF` (`1..255`), `P(pk)`, `P(sig)`). Stateless — reads no registry (`PostQuantumWitnessHeight >= HF_PostQuantum`, independent of `SmartAccountEnabled`).
  - **Track B (SmartAccount Native Singleton):** Deterministic 60-byte `proxyScript(accountId)` calling `SmartAccount.verify(accountId, proof)` (`SmartAccountEnabled` / `SmartAccountActivationHeight >= HF_PostQuantum`) with tagged `proofBlob` (`0x00` single-key, `0x01` single-key bootstrap, `0x02` compact bitmask M-of-N threshold, `0x03` dual-mode scoped delegation / `PolicyGuard` with `DirectContract`/`CalledByGuard` + sound Neo N3 boolean `WitnessRules` sub-scoping inside max nesting depth `3` (`Deny`/`And`/`Or`/`ScriptHash`/`CalledByContract`/`CalledByEntry`/`Group`) + `maxFeePerTx` + Layer-2 `getTxSessionKey` + `revokeAllSessions`, `0x04` direct M-of-N threshold genesis without initial delay), Witness-First `authProof == []` direct entry-frame master self-authentication alongside live `Runtime.CheckWitness` snapshot liveness across all five proof tags (`0x00`–`0x04`), atomic multi-call batching (`batchContractCallsScript`), native `Signers[0]` fee sponsorship (`buildSponsoredSigners`), native non-reentrant Social Recovery (`setGuardians` / `initiateRecovery` / `cancelRecovery` / `finalizeRecovery` / `getRecovery`), separated 4-timelock `40,320`-block 15 s floor (`201,600` blocks at 3 s MainNet block time via Neo Policy), `hybridCoAuth` 5-level PQ taxonomy, 16-feature Neo N3 interop matrix, and `verifyMessage` (ERC-1271 read-only `DsaMsg` verification). Custody rotation (`rotateCustody`), scoped delegation (`grantSessionKey`), social recovery, and built-in M-of-N key threshold upgrades (`proposeThreshold` / `applyThreshold` / `cancelThreshold` using unified Mode 1 quorum authority) never change the receiving address.
- **Extensible Cross-Family Scheme Space (`0x01..0xFF` / `1..255`):** Pluggable O(1) 256-slot `CryptoLib` descriptor table with declarative `Retiring` hardfork lifecycle (`01`–`07` defined in the baseline profile). Active at `HF_PostQuantum`: `01` (`secp256r1`), `02` (`secp256k1`), `04` (`ML-DSA-65` FIPS 204). Reserved at launch: `03` (`UOV-Is-pkc`), `05` (`FN-DSA-512`), `06` (`Falcon-padded-512`), `07` (`SLH-DSA-SHA2-128s` FIPS 205, hash-based diversity candidate). An independent fee payer cannot authorize spending account funds.

| ID | Scheme | Family | `pk` / `sig` (B) | Verify CPU | Track A Inv (B) | Max Track B Threshold | Baseline (`HF_PostQuantum`) |
| ---: | --- | --- | ---: | ---: | ---: | --- | --- |
| `01` | `secp256r1-SHA256-prehashed` (low-S) | ECDSA | `33 / 64` | `32,768` | `102` | `10-of-10` (`646 B`) | **Active** |
| `02` | `secp256k1-SHA256-prehashed` (low-S) | ECDSA | `33 / 64` | `32,768` | `102` | `10-of-10` (`646 B`) | **Active** |
| `03` | `UOV-Is-pkc-OV16-160-64` | MQ | `66,576 / 96` | `524,288` | `66,680` | `9-of-10` (`870 B`) | Reserved |
| `04` | `ML-DSA-65-pure` (FIPS 204) | Lattice | `1,952 / 3,309` | `262,144` | `5,268` | `10-of-10` (`33,096 B`) | **Active** |
| `05` | `FN-DSA-512-reserved` | Lattice | — | — | — | — | Reserved |
| `06` | `Falcon-padded-512` | Lattice | `897 / 666` | `524,288` | `1,570` | `9-of-10` (`6,000 B`) | Reserved |
| `07` | `SLH-DSA-SHA2-128s-pure` (FIPS 205) | Hash | `32 / 7,856` | `524,288` | `7,894` | `8-of-10` (`62,854 B`) | Reserved |

## Does changing keys require another account?

**A SmartAccount keeps its receiving address and QR code.** The first payment can open the account. The wallet then uses the original ID to look up who can sign. The user approves a key change. Threshold rules, guardian recovery and limited sessions all keep the same address. A 39 B Track A script commits to its own key. Moving from it to SmartAccount requires a different address and an explicit asset transfer.

[Follow three transactions](docs/SA-WALLET-EXPERIENCE.md#three-transactions-from-one-address) · [See the verification architecture](docs/ARCHITECTURE.md) · [Integrate GAS payments](docs/SDK.md#pay-gas-from-a-single-key-account)

## Account identity and daily signing

The Track A 39-byte script commits to the scheme and public key. Changing either produces a different address. The 60-byte SmartAccount proxy binds the original account ID and preserves the receiving address through rotation, threshold changes and recovery.

SmartAccount manages and verifies new accounts that need key rotation. The first `0x01` witness supplies the scheme, public key and signature. The entry call to `bootstrapAccount` registers the key. Later single-key witnesses push only `0x00 || rawSig`. Nodes resolve the scheme and public key from current account state and the contract registry. For ML-DSA-65 the invocation shrinks from 5,266 B to 3,313 B. Stateless Track A accounts keep their separate 39-byte verification script.

New single-key accounts can opt into `neo-sa-origin/v1`. A dedicated ML-DSA-65 child opens the account. The same transaction rotates to a distinct daily key. Confirm execution and current authority before accepting funds. A mnemonic and passphrase can locate the identity but cannot replace an independent signer. Changing keys within one algorithm does not remove dependence on that algorithm.

[Wallet and recovery](docs/SA-WALLET-EXPERIENCE.md) · [Review all eight NEPs](https://github.com/neo-project/proposals/issues/245)

## Whitepapers and presentations by protocol

SmartAccount covers account identity, thresholds, delegated sessions and recovery. The post-quantum signature protocol covers the scheme registry, native witnesses and signing devices for Track A accounts. Each has its own activation conditions.

| Protocol | English | 中文 |
| --- | --- | --- |
| **SmartAccount** · 24 slides | [PDF](docs/Neo-SmartAccount-Whitepaper-en-US.pdf) · [PPTX](docs/Neo-SmartAccount-Protocol-Design-en-US.pptx) · [Script](docs/Neo-SmartAccount-Protocol-Design-en-US.script.md) | [PDF](docs/Neo-SmartAccount-Whitepaper-zh-CN.pdf) · [PPTX](docs/Neo-SmartAccount-Protocol-Design-zh-CN.pptx) · [讲稿](docs/Neo-SmartAccount-Protocol-Design-zh-CN.script.md) |
| **Post-quantum signatures** · 21 slides | [PDF](docs/Neo-Post-Quantum-Whitepaper-en-US.pdf) · [PPTX](docs/Neo-Post-Quantum-Protocol-Design-en-US.pptx) · [Script](docs/Neo-Post-Quantum-Protocol-Design-en-US.script.md) | [PDF](docs/Neo-Post-Quantum-Whitepaper-zh-CN.pdf) · [PPTX](docs/Neo-Post-Quantum-Protocol-Design-zh-CN.pptx) · [讲稿](docs/Neo-Post-Quantum-Protocol-Design-zh-CN.script.md) |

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

Additional lanes:
- **JavaScript SDK (`sdk/js`, 44 unit + 5 package tests):** `npm run build && npm test && npm run types:check && npm run test:package` (built-in Node 24+ `node:crypto` ML-DSA-65 / SLH-DSA-128s verification fallback)
- **Frontend & Localchain RPC (`frontend`, 10 localchain + 335 unit tests):** `node scripts/sync-frontend-docs.mjs --check`, `node --test tests/localchain/native-rpc-transport.test.mjs`, `cd frontend && npm test && npm run build` (consolidated local verifier: `scripts/verify_repo.sh`)
- **Abstract Rocq 9.0.1 model (`formal/`, 76 model proofs, 11 CIL proofs, 52 rejected core mutations):** `python -m unittest discover -s formal -p 'test_*.py'` and `python formal/verify.py --model-only`. Check the Release overlay separately with `python formal/check_cil.py contracts/native/bin/Release/net10.0/Neo.dll` (see [open gates](docs/SA-NATIVE-OPEN-BOUNDARIES.json))

There is no public activation claim. [Native source and build](contracts/native/README.md) · [Operations](docs/OPERATIONS.md) · [Open acceptance gates](docs/SA-NATIVE-OPEN-BOUNDARIES.json). Local conformance passes do not establish public hardfork activation, external maintainer acceptance, or hardware-signer integration.
