# SmartAccount verification and gates

## Iara checks

The [Iara profile](IARA.md) activates SmartAccount, the registry and Paymaster
at the same height. Verify the 27-method, 13-event ABI against the manifest.
Check the block before activation, the deployment block, then the first block
with the service in committed parent state. A newly installed plan requires
one more block before it can pay.

The JS SDK suite ran 74 tests with the new profile. It checks the nine
descriptors, [Falcon-padded-1024](FALCON1024.md) derivation, real opening and
payment signatures, and [SQIsign](SQISIGN.md) backup restrictions. Repeat
`npm test`, `npm run types:check` and `npm run test:package` under `sdk/js`.
Keep the publication counts and previously recorded chain receipts below
separate from Iara release evidence.

## Iara build evidence

Both Release builds passed 1,697 tests, including all twelve directed
rotations between the four PQ schemes. The final wallet case compares the
draft and fully sized fees for a Falcon account with a deployed contract
in either signer order. Both builds reject a partial witness array.

| Build | SDK | Overlay lines | SmartAccount lines | Runtime lines | Entire Neo assembly |
| --- | --- | ---: | ---: | ---: | ---: |
| Integrated | 10.0.116 | 4,662/4,994 (93.35%) | 2,383/2,508 (95.02%) | 2,279/2,486 (91.67%) | 90.02% |
| [Public core export with patches](../../contracts/native/core-compat/README.md) | 10.0.400 | 4,661/4,994 (93.33%) | 2,382/2,508 (94.98%) | 2,279/2,486 (91.67%) | 90.18% |

The table reports Cobertura line coverage. The overlay counts each file
and line once. The assembly includes upstream code. The managed SQIsign
adapter reached 37/44 lines. Coverage does not extend to Rust or C native
libraries. Provider error handling and signing side channels still need
independent review.

The public export passed 81 selected tests against the production DLL
without test hooks, including the [512-transaction workload](PAYMASTER-LOAD.md).
The timing report identifies the binary and records three separate runs
of the workload. These are local results. Hosted CI has not run this revision.

Check the [formal model](iara/MODEL.json) and compiled arithmetic for the
[integrated build](iara/CIL.json), [public export](iara/CIL-PUBLIC-EXPORT.json)
and [wallet revision](iara/CIL-PUBLIC-WALLET.json). The Neo Express reports
for the [integrated node](IARA-EXPRESS.zh-CN.md) and
[public export](IARA-EXPRESS-PUBLIC.zh-CN.md) identify the tested builds.
The model does not certify provider cryptography, signer security or the whole node.

## Earlier Paymaster draft

See the [verification report](PAYMASTER-VERIFICATION.zh-CN.md) for the v1 ledger controls, independent four-validator trials and Coq results. Verify the [application](NEO-EXPRESS-PAYMASTER-APPLICATION.json), [targeted migration](NEO-EXPRESS-PAYMASTER-TARGETED.json) and [optional migration](NEO-EXPRESS-PAYMASTER.json) records offline with `node --test tests/localchain/paymaster-receipts.test.cjs`. Keep the three plan budgets and node builds separate. The protocol corpus job runs `python -B -m unittest discover -s formal/research -p test_fee_sponsorship.py` and `python -B -m unittest formal.test_paymaster_research`. Use a Node.js runtime for the transaction builder and Coq 8.18 with `coqchk` for the proofs. Run the [Iara node suite](../../tests/localchain/PAYMASTER.md) separately. It compiles the experimental overlay and consensus plugin and tests activation and settlement on disposable chains.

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

### Opening witnesses during Application

The [single-key and threshold opening tests](../../tests/SmartAccount.Native.Tests/UT_SmartAccount_BootstrapAndVerify.cs)
exercise the live check for tags `0x01` and `0x04` before and after registration.
An ordinary opening can use an unoccupied identity before the first write.
An Oracle callback requires an existing control record. Once registered, the
record must still match the opening key or roster and its initial counters.
The live check reads the current state before consulting the engine's slot
cache. Repeating it incurs no additional signature fee. Transaction verification
and the explicit Application proof keep their own checks and charges.

Run the native test project with `--filter FullyQualifiedName~UT_SmartAccount_BootstrapAndVerify`.
The tests use the callback flag at the native liveness boundary. They do not
simulate the Oracle network or share cached results between engines.

## Final draft checks on 2026-12-13

The [v1 decisions](SA-PQ-V1-DECISIONS.zh-CN.md) select the [explicit custody record](EXPLICIT-CUSTODY-EXPERIMENT.zh-CN.md). In the [four-validator run](NEO-EXPRESS-CUSTODY-TARGET.zh-CN.md), all four local nodes observed opening at height 4 and the pending request at 5. The two signing members deliberately excluded the custody key. Native snapshots cover the actual switch and both inclusive endpoints. The live network did not wait through this window.

The [integrated Release build](IMPLEMENTATION-CONFORMANCE.zh-CN.md) passed 1,609 tests. This result requires the documented core inputs. The clean CI pin still lacks the UOV build target. Counting each source path and physical line once in the Neo.dll Cobertura report, the 22 files under `contracts/native` covered 4,017 of 4,418 executable lines (90.92%). The SmartAccount folder covered 1,917 of 2,047 (93.65%). The collector's full assembly figure, including upstream code and generated sources, was 88.85%. The four shared JavaScript modules recorded 92.36% line coverage with the SDK and registration tests. These are scoped measurements. They do not establish full client equivalence.

## Pending governance checks on 2026-12-13

The [native lifecycle tests](../../tests/SmartAccount.Native.Tests/UT_SmartAccount_PendingGovernance.cs) compare independent cancellations with custody rotation, threshold application and social recovery while both requests are pending. The .NET 10 Release run passed 1,599 tests. The Cobertura report covers 4,021/4,467 source lines (90.02%) across the tracked overlay files, including 1,914/2,071 in SmartAccount (92.42%) and 44/44 executable lines added or modified in the production overlay. Including generated regex source, the overlay total is 4,169/4,679 (89.10%). See [allocation measurements](../SA-ITERATION.zh-CN.md#同时清理门限提案与恢复请求) for the isolated cleanup comparison.

Run `node --test tests/localchain/neo-express-governance.integration.cjs` with the same local host prerequisites as the validator suite. The fixture funds a new ML-DSA-65 proxy and records a threshold proposal and a recovery request. Each of four nodes must see both request IDs before rotation, the exact cancellation order at rotation, and the original receiving address afterwards. It uses the existing request format and a local chain with SmartAccount active from genesis. Window endpoints are tested separately in the native suite.

The five governance transactions passed on four local validators at heights 4 through 8. The last transaction registered the new key, cancelled the threshold proposal, cancelled recovery and emitted CustodyRotated. The standalone payment, registration and session runs also passed, along with the separate 16-block validator suite. The Release library had SHA-256 `4a35ad0ffff2220ebca8fa110e04e3b3869c48750413462f32afb8dea8efb5ed`. The three compiled arithmetic comparisons passed for this binary. They do not establish full implementation refinement or close the release gate.

## Session checks on 2026-12-13

The local Release run passed 1,588 tests. The five edited overlay files reached 1,355 of 1,495 executable lines and 966 of 1,282 branches under Microsoft Code Coverage. The session quote used 1,096 allocated bytes per estimate after the change versus 1,216 before it. Both runs charged 9,830,922 datoshi for the same ML-DSA-65 witness verification under the earlier CPU price; at the current measured price the single-key ML-DSA-65 witness verification is 33,423,882 datoshi. See the [single-validator session payments](NEO-EXPRESS-SESSION-CAP.json) for transaction fees and [the session review](../SA-DESIGN-REVIEW.zh-CN.md#会话授权的三种判断) for the conditions. The publication baseline below predates this supplemental run.

## BoundCall session checks on 2026-12-17

Scope mode 3 narrows a session to one exact call. Three independent lanes check it.

The [native fuzz suite](../../tests/SmartAccount.Native.Tests/UT_SmartAccount_BoundCallFuzz.cs) passed 5 tests on the Release build. Each property compares the contract with a forward model written in the test, because the contract reads an invocation script backwards as a byte pattern while the model reads it forwards over symbolic values. `SA_FUZZ_SEED` selects the seed and `SA_FUZZ_ITERATIONS` multiplies the rounds. Run it with `dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release --filter FullyQualifiedName~BoundCallFuzz`.

The [differential corpus](../../formal/bound-call-corpus.mjs) holds 283 deterministic cases in `tests/fixtures/bound-call-corpus.json`. The shared JavaScript builder, the native matcher and an independent recognizer must reach the recorded verdict for every case. `node --test formal/bound-call.test.mjs` passed 5 tests and `node formal/bound-call-corpus.mjs --check` reports the corpus as current.

The [Coq model](../../formal/research/BoundCall.v) proves that the matcher accepts one encoding per call. The 2026-12-17 run closed all 42 theorems and lemmas, `coqchk` reported no axioms, and [the test](../../formal/test_bound_call_research.py) rejected all 12 mutations. Run `python3 -B -m unittest formal.test_bound_call_research` with Coq 8.18 and Node.js on PATH. See the [formal report](../SA-FORMAL-VERIFICATION.zh-CN.md#boundcall-调用脚本scopemode--3) for the proved properties and the open boundary.

## Threshold fee quotes across scheme retirement

For an existing threshold account, compare `CalculateNetworkFee` with an empty invocation and with a selected `0x02` proof. The [account specification](../../protocol/NEO_SmartAccount_Protocol.md) requires each selected member to be Active or Retiring at the candidate block. An empty template must check every registered key record, then take the largest M signature sizes and largest M verification costs independently among eligible members. A missing or malformed registration remains an error. Fewer than M eligible members means no quote.

The `DirectThresholdGenesis0x04InitializesMode1AtomicallyAndEnforcesRules` regression uses a 2-of-3 roster with ML-DSA-65, P-256 and secp256k1. While ML-DSA-65 is Retiring it can still contribute to the upper bound. After full retirement, the empty template must cost exactly as much as the two remaining signatures. A proof selecting the retired member remains ineligible. This wallet estimate leaves registration, roster membership, activation heights and transaction verification unchanged.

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

### Formal verification of the v1 draft

The Coq 8.18.0 run checked 54 core proofs, 38 joint account and signature proofs and 10 session record proofs. The kernel rechecked four modules, including a generated module with six session examples. All 65 core mutations typechecked and failed their proof checks. The 117 wire-size comparisons, two exact script comparisons and 11 compiled arithmetic proofs are counted separately.

The formal test runner passed 26 of its 27 checks. These comprised 16 protocol model tests, three compiled instruction tests and eight research tests; the compiled-instruction overlay comparison was skipped because it needs a Release overlay and the Windows shell. The compiled checks used the Release image identified in the [formal report](../SA-FORMAL-VERIFICATION.zh-CN.md). A later build needs a separate comparison.

Three [core theorems](../../formal/coq/SmartAccountWitnessFirst.v#L652) cover returning to a single key. The proposal must identify the current custody key as its sole target. Proposal and application each require a usable key. Application checks the inclusive window and both generations, retains the current key and its PQ classification, removes the threshold roster and increments `epoch` and `rosterGen`. Key availability is a model input. The proofs establish no possession of the private key.

The [joint retirement theorem](../../formal/coq/SmartAccountPostQuantum.v#L224) assumes a fixed activation and retirement transition without a final shutdown. [Native lifecycle tests](ALGORITHM-LIFECYCLE.zh-CN.md) separately check when an ID first becomes visible and when it becomes inactive again. The kernel result does not cover these extra stages or the deployment of the account service in a parent snapshot.

For packaging and maintenance, see the [frontend API](../../frontend/API_PACKAGING.md),
[publication layouts](VISUAL-DESIGN.md) and [manual database replay](../../supabase/README.md).
These checks require no changes to the protocol or deployment.

## Earlier evidence by layer

The publications cite the 1,724-test run of 17 December 2026. The [implementation review](IMPLEMENTATION-CONFORMANCE.zh-CN.md) used the integrated core and added three ledger cases and one fee precheck case; all 1,609 tests passed on that earlier build. The two counts describe separate runs. The newer ledger cases require the parent-state hooks listed in the review.

| Lane | What it verifies | Open boundary |
| --- | --- | --- |
| Normative `protocol/verify_protocol.py` + `scripts/check_requirement_ids.py` | JCS `profileDigest` (`7c9cab47...`, `1,917 B`), golden vectors (`DsaTx`, `DsaAdmin`, `DsaGuardian`, `DsaMsg`, `proxyScript`, `thresholdGenesis2of3`, plus Layer-2 BIP39, `neo-pq-seed/v1`, `neo-pq-slh128s/v1`, hardware chunking, and deterministic FIPS 204 firmware KATs), 27-method/13-event ABI, 56 `REQ-SA-*` IDs, 9 NEP submissions + SHA-256 table & open-boundaries parity | Maintainer specification acceptance (`EXTERNAL-PROTOCOL-ACCEPTANCE`) |
| Native C# publication baseline (`SmartAccount.Tests.csproj`) | Full NeoVM & consensus overlay tests (`1,724/1,724` tests including registry and service activation, unified `keyHash` commitment, direct `0x04` threshold genesis, unsigned `ModeThreshold` `CalculateNetworkFee`, Policy 3s -> `201,600` block timelock scaling & non-null cleared-account `getRecovery` `guardianGen`, `H_SA - 1` pre-activation RPC simulation offset stability, `Header`/`ExtensiblePayload` `1,024 B` pre-allocation cap & `MemoryPool` `16`-tx per-signer PQ quota, `KeyValidator` scheme validation, `Transaction` O(1) structural pre-filter, Witness-First `authProof == []` direct entry-frame self-authentication across all 8 `DsaAdmin` entrypoints & `0x03`/`OracleResponse` rejections, live `Runtime.CheckWitness` snapshot liveness across all 5 proof tags `0x00`–`0x04`, Mode-0 `newKeyHash != custodyKeyHash` recovery guard, fatal PQ verifier fail-stop + startup negative KATs, non-zero `HF_PostQuantum` activation height parity, `1..255` (`0x01..0xFF`) O(1) descriptor-table scheme agility + declarative `Retiring` lifecycle, sound Neo N3 boolean `WitnessRules` sub-scoping inside max nesting depth `3`, deployed NeoVM `StatefulAgentPolicyGuard` quotas, `OracleResponse` callback liveness, tombstones + anti-downgrade overwrite + caller-bound `getTxSessionKey`, `REQ-SA-GATE-001` Drills 1–3 & cold RocksDB/MemoryStore reload across all 8 storage prefixes, in-place `0x58`/`0x5B` storage delta billing, 4-of-5 & 10-of-10 ML-DSA-65, 8-of-10 SLH-DSA-SHA2-128s ceiling `62,854 B` + `9-of-10` FAULT, 320-pattern proxy script parity, NEP-2 PQ seed ban & buffer zeroization) | Multi-validator testnet drills (`MULTI-VALIDATOR-TESTNET-DRILLS`) & public hardfork (`PUBLIC-HARDFORK-ACTIVATION`) |
| Source architecture gates (`check_native_smartaccount_abi.py`, `native_purity.py`, `native_source_budget.py`) | Zero drift across C# source, `tests/fixtures/native-smartaccount.manifest.json`, `shared/nativeManifest.mjs`, `shared/nativeSmartAccount.mjs`, and `sdk/js/src/native/smartAccount.d.ts` (`55/55` JavaScript script tests and `80/80` Python script tests); 3 pinned purity exceptions (static-init call tail, BoundCall recognizer, canonical amount push); `4,630 / 4,700` lines (`0` module-ownership violations) | Hardware signer firmware verification (`HARDWARE-WALLET-PQ-SIGNING`) |
| JavaScript SDK (`sdk/js`) | CommonJS + ESM + 1:1 TypeScript export parity + isolated `--omit=dev` tarball consumer install + golden vector parity + `estimateSessionStorage` + wallet identity and script helpers (`nep-pq-keystore` v1 with future PQ scheme extensibility, `ref`-mode `meta` identity pinning, `keyBytes === null` rejection, `base64UrlDecode` char bounds, Base58Check NEP-6 validation, 2,048-word BIP-39 & `entropyToMnemonic`/`assessMnemonicEntropy`, extensible `createSchemeRegistry` / `pushSchemeId` / `verifyByKeyHashScript` / `batchContractCallsScript` (`102,400 B` ceiling) / `buildLegacyAccountMigrationScript` / `buildThresholdBootstrapProof` / `parseThresholdBootstrapProof` / `estimateTimelockWindow` / `buildSponsoredSigners` / `validateSessionSignerScope` / narrowed frozen `buildSessionSigner` + P-256 curve checks, Witness-First optional/empty `authProof` on all 8 `DsaAdmin` builders, `validUntilBlock >= 1`, `estimateRegisterKeyFee`/`quoteRegisterKeyFee`, live `getAccountWithPqStatus`, `verifyByKeyHash`, pinned `verifyOffchainLogin`, `verifySpareDeviceRebinding` (with `0x11` `resolveAccountIdFromReceivingAddress` + bounded mnemonic scan + `effectiveTimelockBlocks` + `estimateTransactionVerificationFee` + `Retiring` migration preflight + `allKeysPq` & `hybridCoAuth` checks), fail-closed `checkPqQuorumCompleteness` & `getSchemeInfo` `> 7`, `nep-pq-hardware-signer` bidi/control-safe clear signing, chunk frame bounds & `trustedVendorKeys` firmware verification) + real `@noble/curves`, `@noble/post-quantum` (`ml_dsa65`, `slh_dsa_sha2_128s`), and zero-dep Node 24+ `node:crypto` PQC verification (`74/74` unit tests, `5/5` package consumer tests, production dependency checks are a separate release gate) | Live mainnet/testnet RPC readback (`CURRENT-PROFILE-ARTIFACT-READBACK`) |
| Frontend inspector & localchain RPC (`frontend/`, `tests/localchain/native-rpc-transport.test.mjs`) | Bilingual read-only `/native` workspace (`NativeAccountWorkspace.vue`), extensible `7..255` `getProtocolInfo` + `PUSHINT16` `getSchemeInfo` discovery with per-scheme `registerKey` GAS fees and session storage projections, negative native `contract.id < 0`, generalized loopback-host checks (`localhost` / `*.localhost` / `127.0.0.0/8` / `::1`), `1 MB` RPC body cap, single-call `getAccount` + `getRecovery` + read-only `inspectSessionKey` and `inspectSessionKeys` (`0x59` inspector with `schemeInactive` check) + SHA-256-verified `getKey`, `proxyScriptHash` & `sessionEpoch`, `checkPqQuorumCompleteness`, next-block timing, stale and inactive-scheme badges, on-demand Mermaid chunk loading, CSP/loopback/redirect-refusal checks, Vite production bundle + Playwright browser suites (`11/11` localchain RPC tests, `345` passed unit tests + `13` browser tests) | End-to-end live wallet hardware signing |
| Presentations & whitepapers (`scripts/build_materials.py --check`) | English and Chinese editions of SmartAccount (27 slides, 34 PDF pages) and post-quantum signatures (22 slides, 24 PDF pages). Both protocols include the new account authorization diagram on slide 3 and PDF page 4. Check the 13 SmartAccount and 12 signature chapter links and bookmarks, and the matching script for each 16:9 deck. Check English editions for CJK characters and all editions for legacy terminology. | — |
| Compiled arithmetic (`formal/check_cil.py`, `SmartAccountCil.v`) | 11 proofs and 3 method body comparisons in the [CIL report](../SA-FORMAL-VERIFICATION.zh-CN.md) for Release `Neo.dll`, covering quorum masks, invocation push sizes and the Policy clock. The native CI job checks its own build. | Remaining method bodies, the CIL interpretation, CLR runtime and NeoVM correspondence (`FORMAL-NEOVM-COMPILER-REFINEMENT`) |
| BoundCall session scope (`scopeMode = 3`) | 5 native fuzz tests against a forward model, a 283-case differential corpus shared by the JavaScript builder, the native matcher and an independent recognizer, and 42 research Coq proofs with 12 rejected mutations ([report](../SA-FORMAL-VERIFICATION.zh-CN.md#boundcall-调用脚本scopemode--3)) | C#/NeoVM refinement of the matcher, the deployed contract manifest and the method ABI checks (`FORMAL-NEOVM-COMPILER-REFINEMENT`) |
| Formal abstract Coq 8.18.0 model (`formal/coq/SmartAccountWitnessFirst.v`, `formal/verify.py`) | [102 kernel-checked proofs](../SA-FORMAL-VERIFICATION.zh-CN.md) (54 core, 38 in `SmartAccountPostQuantum.v`, 10 in `SmartAccountSessionWire.v`, all `Closed under the global context`), 6 shared session examples, 117 concrete size comparisons, two complete proxy encodings and 65 rejected core model mutations. The models cover account transitions, single-key and threshold authority, PQ quorum conditions, recovery, session invalidation, witness scope, the 60-byte verification script, scheduled scheme retirement, proxy activation, checked timelocks and selected wire sizes. | Machine-checked C#/NeoVM refinement (`FORMAL-NEOVM-COMPILER-REFINEMENT`) |

### Opening and subsequent payment

The SDK and neon-js serialize four transactions in `tests/fixtures/sa-registered-key.json`. A local NeoVM snapshot verifies the transactions with a funded test proxy, executes each script and commits each halted Application. The first opens an ML-DSA-65 account. The second sends one simulated GAS from the proxy to a separate P-256 SmartAccount address. The third registers P-256 and rotates custody using the current witness and a signature by the new key. The last repeats the same transfer from the same proxy under P-256. This is a test of algorithm agility, with no recommendation to move from post-quantum protection to a classical key.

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
