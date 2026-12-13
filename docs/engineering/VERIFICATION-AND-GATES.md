# SmartAccount verification and gates

## Publication checks for the joint drafts

The account NEP has two rotation rows. Check the arguments and signing domains in the closed ABI table and the event order in the pending request table. In a clean checkout run `python -B -m unittest protocol.test_nep_publication` before packaging the papers.

For commit `40f5a8d45537c4330178ec69efa633cb62abbe43`, the generic key detector reported 25 public values. Nine locations describe a Neo Express storage index or key hashes, two identify the GAS contract, five are examples in the draft NEPs, five are protocol vector hashes and four are public key hashes in payment fixtures. The historical inventory binds each reviewed location to that commit, path, rule and line. The frontend tests pin the inventory digest and per-file counts. New commits at the same locations remain subject to scanning. Check the full range with `gitleaks git --redact --log-opts="origin/main..HEAD"`.

## Publication consistency

The protocol, profile, vectors and ABI define the wire format. The tables below
record measured test counts. The material builder reads those counts, the native
source line count and the audited Coq declarations. Counts describe a recorded
run. Recheck the suites before changing them. The [design review](../SA-DESIGN-REVIEW.zh-CN.md) explains current decisions.
The [benchmark notes](../SA-ITERATION.zh-CN.md) preserve measurements for specific workloads.

For a lookup by account ID with the baseline registry, protocol discovery uses
one read-only script. The following script batches account state, receiving
address, NEO and GAS balances, recovery state and `LedgerContract.currentIndex()` in that order. The loopback
test compares both scripts with independently encoded neon-js calls, including
the request that receives a redirect. Extra registry discovery and address
resolution are separate paths.

Run `python scripts/build_materials.py` with the frontend's Chromium installed
to refresh both [protocol families](PROTOCOL-PUBLICATIONS.md) in English and Chinese. Use `--protocol smartaccount` or `--protocol pq` for one family. Run
`python scripts/build_materials.py --check` and
`python -m unittest scripts.test_materials` to check visible content, speaker
notes, profile and release evidence. A mismatch exits nonzero. Generation is
offline and leaves the ABI, deployment, storage and network configuration intact.

[Documentation index](../INDEX.md) · [Normative protocol spec](../../protocol/NEO_SmartAccount_Protocol.md)

## Pending governance checks on 2026-12-13

The [native lifecycle tests](../../tests/SmartAccount.Native.Tests/UT_SmartAccount_PendingGovernance.cs) compare independent cancellations with custody rotation, threshold application and social recovery while both requests are pending. The .NET 10 Release run passed 1,598 tests. The three edited overlay files covered 859 of 893 executable lines, including all 53 changed executable lines, and 330 of 426 branches. See [allocation measurements](../SA-ITERATION.zh-CN.md#同时清理门限提案与恢复请求) for the isolated cleanup comparison.

Run `node --test tests/localchain/neo-express-governance.integration.cjs` with the same local host prerequisites as the validator suite. The fixture funds a new ML-DSA-65 proxy and records a threshold proposal and a recovery request. Each of four nodes must see both request IDs before rotation, the exact cancellation order at rotation, and the original receiving address afterwards. It uses the existing request format and a local chain with SmartAccount active from genesis. Window endpoints are tested separately in the native suite.

The five governance transactions passed on four local validators at heights 4 through 8. The last transaction registered the new key, cancelled the threshold proposal, cancelled recovery and emitted CustodyRotated. The standalone payment, registration and session runs also passed, along with the separate 16-block validator suite. The Release library had SHA-256 `4a35ad0ffff2220ebca8fa110e04e3b3869c48750413462f32afb8dea8efb5ed`. The three compiled arithmetic comparisons passed for this binary. They do not establish full implementation refinement or close the release gate.

## Session checks on 2026-12-13

The local Release run passed 1,588 tests. The five edited overlay files reached 1,355 of 1,495 executable lines and 966 of 1,282 branches under Microsoft Code Coverage. The session quote used 1,096 allocated bytes per estimate after the change versus 1,216 before it. Both runs charged 9,830,922 datoshi for the same ML-DSA-65 witness verification. See the [single-validator session payments](NEO-EXPRESS-SESSION-CAP.json) for transaction fees and [the session review](../SA-DESIGN-REVIEW.zh-CN.md#会话授权的三种判断) for the conditions. The publication baseline below predates this supplemental run.

## Supplemental local run for ledger timing and navigation

This run is separate from the publication baseline below. The isolated .NET 10 Release build reused the existing UOV native DLL and passed 1,580 tests, including three proposal heights around `HF_Echidna`. The compiled arithmetic check passed for the three methods covered by `formal/check_cil.py`. It does not prove the entire governance call path. The JS SDK passed 51 unit tests, type checking and five package checks. The loopback transport passed ten tests. The frontend passed 337 unit tests and the built-site browser smoke test.

The native inspector compares the height appended to each account or session read with the earlier discovery height. It accepts a newer snapshot, rejects a backwards height and uses the data height for timing. A ten-key session batch still makes six RPC requests. Other calls, including registry and key reads, remain separate snapshots. These observations supply no public deployment or validator evidence.

## Which check to run

The native VM workflow watches the same inputs on pushes and pull requests.
All JSON files in `tests/fixtures` feed the native test suite, including opening,
registration and execution vectors. Changes to these fixtures or their SDK
producers should trigger the workflow. Run `node --test scripts/verify_repo.test.mjs`
to check the path filters and verification commands offline.

`scripts/verify_repo.sh --formal` runs the protocol models with `coqc` and `coqchk`.
The native VM job checks compiled arithmetic separately. Its log must distinguish
that step from the protocol model check and full implementation refinement.
See [formal reproduction](../../formal/README.md) for the commands and limits.
A skipped or failed step provides no passing evidence.

For packaging and maintenance, see the [frontend API](../../frontend/API_PACKAGING.md),
[publication layouts](VISUAL-DESIGN.md) and [manual database replay](../../supabase/README.md).
These checks require no changes to the protocol or deployment.

## Evidence by layer

| Lane | What it verifies | Open boundary |
| --- | --- | --- |
| Normative `protocol/verify_protocol.py` + `scripts/check_requirement_ids.py` | JCS `profileDigest` (`66d442ce...`, `1,627 B`), golden vectors (`Dnative`, `DsaTx`, `DsaAdmin`, `DsaGuardian`, `DsaMsg`, `proxyScript`, `nativeUnifiedScript`, `thresholdGenesis2of3`, plus Layer-2 BIP39, `neo-pq-seed/v1`, `neo-pq-slh128s/v1`, `Dmsg`, hardware chunking, and deterministic FIPS 204 firmware KATs), 23-method/13-event ABI, 55 `REQ-SA-*` IDs, 8 NEP submissions + SHA-256 table & open-boundaries parity | Maintainer specification acceptance (`EXTERNAL-PROTOCOL-ACCEPTANCE`) |
| Native C# build & test suite (`SmartAccount.Tests.csproj`) | Full NeoVM & consensus overlay tests (`1,576/1,576` tests including decoupled Layer-0/Track-A/Track-B gating, unified `keyHash` commitment, direct `0x04` threshold genesis, unsigned `ModeThreshold` `CalculateNetworkFee`, Policy 3s -> `201,600` block timelock scaling & non-null cleared-account `getRecovery` `guardianGen`, `H_SA - 1` pre-activation RPC simulation offset stability, `Header`/`ExtensiblePayload` `1,024 B` pre-allocation cap & `MemoryPool` `16`-tx per-signer PQ quota, `KeyValidator` Track A/B parity, Track A/B `Transaction` O(1) structural pre-filter, Witness-First `authProof == []` direct entry-frame self-authentication across all 8 `DsaAdmin` entrypoints & `0x03`/`OracleResponse` rejections, live `Runtime.CheckWitness` snapshot liveness across all 5 proof tags `0x00`–`0x04`, Mode-0 `newKeyHash != custodyKeyHash` recovery guard, fatal PQ verifier fail-stop + startup negative KATs, non-zero `HF_PostQuantum` activation height parity, `1..255` (`0x01..0xFF`) O(1) descriptor-table scheme agility + declarative `Retiring` lifecycle, sound Neo N3 boolean `WitnessRules` sub-scoping inside max nesting depth `3`, deployed NeoVM `StatefulAgentPolicyGuard` quotas, `OracleResponse` callback liveness, tombstones + anti-downgrade overwrite + caller-bound `getTxSessionKey`, `REQ-SA-GATE-001` Drills 1–3 & cold RocksDB/MemoryStore reload across all 8 storage prefixes, in-place `0x58`/`0x5B` storage delta billing, 4-of-5 & 10-of-10 ML-DSA-65, 8-of-10 SLH-DSA-SHA2-128s ceiling `62,854 B` + `9-of-10` FAULT, 320-pattern proxy script parity, NEP-2 PQ seed ban & buffer zeroization) | Multi-validator testnet drills (`MULTI-VALIDATOR-TESTNET-DRILLS`) & public hardfork (`PUBLIC-HARDFORK-ACTIVATION`) |
| Source architecture gates (`check_native_smartaccount_abi.py`, `native_purity.py`, `native_source_budget.py`) | Zero drift across C# source, `tests/fixtures/native-smartaccount.manifest.json`, `shared/nativeManifest.mjs`, `shared/nativeSmartAccount.mjs`, and `sdk/js/src/native/smartAccount.d.ts` (`42/42` script tests); 1 tight static-init tail helper purity pin; `3,611 / 4,373` lines (`0` module-ownership violations) | Hardware signer firmware verification (`HARDWARE-WALLET-PQ-SIGNING`) |
| JavaScript SDK (`sdk/js`) | CommonJS + ESM + 1:1 TypeScript export parity + isolated `--omit=dev` tarball consumer install + golden vector parity + `estimateSessionStorage` + wallet identity and script helpers (`nep-pq-keystore` v1 with future PQ scheme extensibility, `ref`-mode `meta` identity pinning, `keyBytes === null` rejection, `base64UrlDecode` char bounds, Base58Check NEP-6 validation, 2,048-word BIP-39 & `entropyToMnemonic`/`assessMnemonicEntropy`, extensible `createSchemeRegistry` / `pushSchemeId` / `verifyByKeyHashScript` / `batchContractCallsScript` (`102,400 B` ceiling) / `buildLegacyAccountMigrationScript` / `buildThresholdBootstrapProof` / `parseThresholdBootstrapProof` / `estimateTimelockWindow` / `buildSponsoredSigners` / `validateSessionSignerScope` / narrowed frozen `buildSessionSigner` + P-256 curve checks, Witness-First optional/empty `authProof` on all 8 `DsaAdmin` builders, `validUntilBlock >= 1`, `estimateRegisterKeyFee`/`quoteRegisterKeyFee`, live `getAccountWithPqStatus`, `verifyByKeyHash`, pinned `verifyOffchainLogin`, `verifySpareDeviceRebinding` (with `0x11` `resolveAccountIdFromReceivingAddress` + bounded mnemonic scan + `effectiveTimelockBlocks` + `estimateTransactionVerificationFee` + `Retiring` migration preflight + `allKeysPq` & `hybridCoAuth` checks), fail-closed `checkPqQuorumCompleteness` & `getSchemeInfo` `> 7`, `nep-pq-hardware-signer` bidi/control-safe clear signing, chunk frame bounds & `trustedVendorKeys` firmware verification) + real `@noble/curves`, `@noble/post-quantum` (`ml_dsa65`, `slh_dsa_sha2_128s`), and zero-dep Node 24+ `node:crypto` PQC verification (`44/44` unit tests, `5/5` package consumer tests, production dependency checks are a separate release gate) | Live mainnet/testnet RPC readback (`CURRENT-PROFILE-ARTIFACT-READBACK`) |
| Frontend inspector & localchain RPC (`frontend/`, `tests/localchain/native-rpc-transport.test.mjs`) | Bilingual read-only `/native` workspace (`NativeAccountWorkspace.vue`), extensible `7..255` `getProtocolInfo` + `PUSHINT16` `getSchemeInfo` discovery with per-scheme `registerKey` GAS fees and session storage projections, negative native `contract.id < 0`, generalized loopback-host checks (`localhost` / `*.localhost` / `127.0.0.0/8` / `::1`), `1 MB` RPC body cap, single-call `getAccount` + `getRecovery` + read-only `inspectSessionKey` and `inspectSessionKeys` (`0x59` inspector with `schemeInactive` check) + SHA-256-verified `getKey`, `proxyScriptHash` & `sessionEpoch`, `checkPqQuorumCompleteness`, next-block timing, stale and inactive-scheme badges, on-demand Mermaid chunk loading, CSP/loopback/redirect-refusal checks, Vite production bundle + Playwright browser suites (`10/10` localchain RPC tests, `335` passed unit tests + `6` browser tests) | End-to-end live wallet hardware signing |
| Presentations & whitepapers (`scripts/build_materials.py --check`) | Independent bilingual SmartAccount (24 slides) and post-quantum signature (21 slides) publications, each with an A4 PDF, a 16:9 deck and a matching script per language with verified TOC page mapping, English zero-CJK guard, and zero legacy tokens | — |
| Compiled arithmetic (`formal/check_cil.py`, `SmartAccountCil.v`) | 11 proofs and 3 method body comparisons in the [CIL report](../SA-FORMAL-VERIFICATION.zh-CN.md) for Release `Neo.dll`, covering quorum masks, invocation push sizes and the Policy clock. The native CI job checks its own build. | Remaining method bodies, the CIL interpretation, CLR runtime and NeoVM correspondence (`FORMAL-NEOVM-COMPILER-REFINEMENT`) |
| Formal abstract Rocq 9.0.1 model (`formal/coq/SmartAccountWitnessFirst.v`, `formal/verify.py`) | [76 kernel-checked theorems and lemmas](../SA-FORMAL-VERIFICATION.zh-CN.md) (47 core, 19 in `SmartAccountPostQuantum.v`, 10 in `SmartAccountSessionWire.v`, all `Closed under the global context`) + 6 shared session examples + 119 concrete size comparisons with Node.js and Coq + 52 rejected core model mutations across decoupled Layer-0/Track-A/Track-B activation, unified `keyHash`, `0x04` direct threshold genesis + `valid_mode_roster_pair`, Policy-calibrated `effective_timelock_blocks` (`3 s -> 201,600`) & `RECOVERY_WINDOW_BLOCKS` (`40,320`) & cleared `get_recovery_view` `guardianGen` visibility, 3-state + declarative `Retiring` scheme lifecycle & permanent scheme `05` ban, bootstrap triple anti-collision, self-rotation rejection, cross-purging of `0x5B` recovery, live `CheckWitness` snapshot liveness across all 5 tags `0x00`–`0x04`, Witness-First `authProof == []` admin authorization, full `applyThreshold` + Mode-0/Mode-1 `check_pq_quorum_complete` completeness, `WcCalledByGroup` + `MAX_CONDITION_DEPTH` sound Neo N3 boolean `WitnessRules` narrowing, `(ep, gen, se)` `SlotTombstone`, multi-witness `MaxVerificationGas` bound, mode exclusivity, epoch rotation, 40,320-block height floor, overwrite `rosterGen` advance, and `guardianGen` monotonicity | Machine-checked C#/NeoVM refinement (`FORMAL-NEOVM-COMPILER-REFINEMENT`) |

### Opening and subsequent payment

The SDK and neon-js serialize four transactions in `tests/fixtures/sa-registered-key.json`. A local NeoVM snapshot verifies the transactions with a funded test proxy, executes each script and commits each halted Application. The first opens an ML-DSA-65 account. The second sends one simulated GAS from the proxy to the distinct ordinary Track A address for the initial key. The third registers P-256 and rotates custody using the current witness and a signature by the new key. The last repeats the same transfer from the same proxy under P-256. This is a test of algorithm agility, with no recommendation to move from post-quantum protection to a classical key.

The native test captures actual stack items, notifications, hashes and VM states in `tests/fixtures/sa-registered-execution.json`. A test adapter supplies the RPC envelope for SDK discovery and confirmation. The SDK replays the opening log against the original and rotated controls, then reconstructs the last signature with the registered P-256 key. Both payments assert the return value from `GAS.transfer`. The native test checks the transfer event, both balances, and the absence of a payment on opening or rotation. It uses local test GAS and does not simulate block-level fee settlement or send transactions to any network. These checks do not run an RPC plugin or establish network finality.

Run `node --test sdk/js/tests/registered-key.unit.test.js` and `dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release --filter FullyQualifiedName~RegisteredSingleKey`. Both compare the checked-in fixtures offline. For intentional changes, regenerate the transactions with `node sdk/js/tests/registered-key-vector.cjs` and run the native test with `EXPORT_SMARTACCOUNT_EXECUTION_PATH` pointing to a new temporary JSON file. Inspect the exported values before updating the fixture and rerun both checks without the variable.

### Single-validator Neo Express

The [live local run](NEO-EXPRESS-VERIFICATION.json) used a disposable chain with the Release overlay and a rebuilt Neo Express host. RPC quotes before and after signing matched the block fees for all four transactions. It also checked the creation receipt against the real application log and reconciled both GAS balances. A [second chain](NEO-EXPRESS-FEE-COMPARISON.json) exercised three independent accounts. All 11 application transactions halted. The four-transaction control and adjusted budgets used identical execution gas. Combining opening and payment reduced wire bytes from 12,917 to 9,490. The measured budget rule applies only to the fixed private-chain workloads. The [wallet SDK replay](NEO-EXPRESS-GAS-PAYMENT.json) independently reproduced all three totals. All six payments matched the neon-js script bytes, projected balances and GAS transfer receipts. See the [runner and build prerequisites](../../tests/localchain/README.md#neo-express-integration). Multi-validator and public activation gates remain open.

The [signing snapshot run](NEO-EXPRESS-SIGNING-SNAPSHOT.json) compares individual calls with one read-only script per plan. The eleven plans used 52 individual calls or 11 scripts. All transactions halted and all three workload totals matched the preceding wallet replay. The comparison excludes the initial connection, fee quotes and receipt checks. The SDK gate also runs `node --test scripts/witness_encoding.test.mjs` to check push widths and large byte copies independently of wall-clock timing.

### Four-validator Neo Express

The [archived run](NEO-EXPRESS-VALIDATORS.json) contains 13 measured blocks and 52 matching observations across four local processes. Each block carries a 3-of-4 validator witness. The account tests cover same-address rotation, every 4-of-5 ML-DSA-65 payment subset and a 10-of-10 opening and payment. Five public keys were registered in an earlier block to distribute the storage cost under the local 20 GAS block system fee limit. All ten members signed the opening.

Run `node --test tests/localchain/validator-agreement.test.cjs` for offline header, inclusion and signature checks. See the [local runner](../../tests/localchain/README.md) to repeat the live state and execution comparisons. One host and a short sequence leave the independent testnet, sustained load and recovery drills open.

## Open acceptance gates

All eight open gates tracked in [SA-NATIVE-OPEN-BOUNDARIES.json](../SA-NATIVE-OPEN-BOUNDARIES.json) (matching `contracts/native/profile.json#openGates`) remain `OPEN` with `implementationVerified: false` until external acceptance, coordinated hardfork activation, multi-validator operational drills, hardware signer integration, and machine-checked compiler refinement are completed.
