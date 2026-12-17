# Local native RPC transport checks

From the repository root, with Node.js 22 or later and the frontend's dependencies installed:

```sh
node --test tests/localchain/native-rpc-transport.test.mjs
```

`scripts/verify_repo.sh --profile native` and `--frontend-only` run this loopback check before the frontend unit suite. `--skip-e2e` skips browser suites but keeps this transport check enabled.

The test runs the native account inspector against a disposable IPv4 loopback JSON-RPC fixture. It asserts a valid `getProtocolInfo` / `getAccount` / balance lookup, verifies that HTTP `307` and `308` do not replay POST bodies to a second listener, rejects endpoints with embedded credentials, query strings, or fragments before sending requests, and checks that shared browser and server HTTP helpers refuse redirect POST replays. It uses no wallet keys, live RPC services, or deployed contracts.

## Four-validator verification

The [Iara records](../../docs/engineering/IARA-EXPRESS.zh-CN.md) and [public-source rerun](../../docs/engineering/IARA-EXPRESS-PUBLIC.zh-CN.md) label a public signing-key commitment as `SHA256(U8(schemeId) || publicKey)`. Each digest is 32 bytes in lowercase hexadecimal. `initialPublicDigest` and `rotatedPublicDigest` identify the two public keys. `signingPublicDigest` identifies the key used for this transaction, and `custodyPublicDigest` identifies the key registered after execution. During a rotation the old key signs and the new key becomes current. The next payment must use the new key at the original address.

These labels apply to the rotation reports under `docs/engineering/iara/` and to new runs. Older archives retain their original field names. The RPC state field `custodyKeyHash`, transaction bytes, signing digest and consensus rules stay the same. The runner records comparisons made during execution. Offline checks verify block signatures and transaction IDs, while the transaction witness itself is checked by the live validators.

For Paymaster on Iara, follow the [four-validator instructions](PAYMASTER.md).
They cover a live plan, activation at genesis, a delayed Iara fork and a sponsor without a plan.
All networks use the same production node and dBFT build.

On four-node networks the runner waits for a common block at height 1 before
funding. A responsive RPC endpoint at genesis does not establish that the
validators are relaying transactions. A missing or inconsistent first block
fails startup. Funding is sent once, with the ordinary inclusion deadline.

To run the base Neo Express integration suite in PowerShell, prepare the
dependencies in [Neo Express integration](#neo-express-integration), including
the compiler used for the storage probes. From the repository root run

```powershell
$suite = Get-ChildItem tests/localchain/neo-express*.integration.cjs -File | Sort-Object Name
node --test --test-concurrency=1 @($suite.FullName)
if ($LASTEXITCODE) { throw 'Neo Express integration failed.' }
```

### Sponsored opening and migration

Run `node --test tests/localchain/neo-express-sponsorship.integration.cjs` using the
integration prerequisites below. The test starts a private four-validator network.
It opens a funded ML-DSA-65 sponsor and gives a separate N3 source 2 GAS. New users
start at zero. With no plan installed each validator must reject the fee witness for opening alone
and opening with a transfer. The test checks the mempool, ledger, user record, key
and balances before submitting the same transaction hash with an explicitly signed payer.

For the ordinary payment controls, the sponsor signs each transaction. Opening without a transfer
and migration of 1 GAS must halt. Requesting 2 GAS with just 1 GAS left must fault
after inclusion, charge both fees and leave the user unregistered. A fresh signature
for the same user and a corrected amount must succeed. Only this explicit control
may expect FAULT. Other scenarios continue to require HALT. Each observer checks
the signed header, transaction bytes, execution and balances. The runner writes
public evidence to `out/neo-express-sponsorship.json`. Never use a funded wallet
or public RPC for this test. The [active test](neo-express-paymaster.active.cjs)
installs a matching plan on a different private network.

The four validators also run the two GAS transfers against the same starting
balances with `invokescript`. Independently each returns true. In either order
the second call returns false, and appending its assertion faults the script.
The calls run in one application snapshot per script, with no submitted transaction
or plan charge. They test token execution only. The archived [control evidence](../../docs/engineering/NEO-EXPRESS-SPONSORSHIP.json)
can be checked with `node --test tests/localchain/validator-agreement.test.cjs`.

### Delayed activation

Run `node --test tests/localchain/neo-express-activation.integration.cjs` to check
an explicitly scheduled `HF_Iara` on four validators. The host accepts
`startExpress(4, { activationHeight })` with a UInt32 height. The default is still
zero. Before deployment, all nodes must reject the same signed ML-DSA-65 opening
and preserve the pre-funded balance. The candidate at the fork height still lacks
the service in its parent. After that block commits, the opening can use the
deployed service. The test checks the block sequence, version, actual transaction
bytes and final registration independently on every validator. It fails if it
misses a required height. A startup failure retains its original error even if
shutting down the other validators also fails.

### SQIsign and UOV account signatures

Run `node --test tests/localchain/neo-express-signers.integration.cjs` on Windows.
The test builds a disposable .NET signer against the production node. It creates
one fresh key in memory, writes only public bytes and signatures to a local
pipe, signs at most two 32-byte transaction digests and clears the secret before
exit. The four validators check the signed opening, stored key and subsequent
1 GAS payment under the same 60-byte proxy. Only the opening carries the key.

For SQIsign-I the network uses the default policy. At that price the 66,614
billable bytes of a new UOV key alone cost 66.614 GAS. A separate negative
control submits a signed 70 GAS opening to the default 20 GAS dBFT policy
and checks rejection without a debit or registration. A disposable network
with `policy.StorageFeeFactor = 10000` tests UOV execution under that same
20 GAS block limit. This changes the storage price for the whole test chain.
It does not establish UOV registration under default economics.

### Governance and threshold controls

Run `node --test tests/localchain/neo-express-governance.integration.cjs` to check overlapping governance requests on a fresh four-node network. One ML-DSA-65 account sets a guardian, proposes a threshold, initiates recovery to one key, then rotates to a different key. Every node must report identical transaction bytes, block hashes and execution results. The test checks both request IDs before rotation and in the cancellation events, then reads the account, address and guardians on every node. All five calls must halt successfully. This check prints the event sequence and does not replace the payment or threshold reports.

Run `node --test tests/localchain/validator-agreement.test.cjs` for the offline checks. They use four in-memory observations and locally signed headers. They check that a missing observer, a repeated node identity, a mismatched transaction or state, or a block without a valid three-of-four witness fails verification. The observer count and the consensus signature threshold have different meanings.

Run `node --test tests/localchain/neo-express-validators.integration.cjs` with the integration prerequisites below. The harness allows four minutes for the temporary host build, uses the tested overlay, creates a fresh four-node network and runs four Neo Express processes with separate loopback TCP and RPC ports and disposable storage. Every node must report the same network, genesis and validator set. The harness broadcasts each transaction once. Before advancing to the next transaction it waits for inclusion on all four nodes, checks the signed block, reads back the original bytes, and compares execution, current account, registered key and balances. A node still catching up may report no transaction yet. Other errors, timeouts and mismatches fail the test.

The same run opens 4-of-5 and 10-of-10 ML-DSA-65 accounts with proof tag `0x04`. Each four-member subset pays once from the five-member account. The ten-member account makes one payment with all ten signatures. The checks include signature order, `0x02` proof sizes, the node's fee quote, actual balances and the full live roster on all four nodes. Test gas budgets are for these disposable accounts only. This is a functional check at two quorum sizes, with no throughput claim.

Keep the dBFT plugin's 20 GAS block system-fee limit. With the test storage price of 100,000 datoshi per byte, ten previously unregistered ML-DSA-65 keys alone cost 19.9 GAS. Before the 10-of-10 opening, the funded 4-of-5 test account pays for a separate batch of five public registrations. No member or account key is shared between the rosters. The ten-member opening still commits to all ten keys and requires all ten signatures. Check the registration events, the first five registry entries and the absence of an account before opening. Storage prices and block limits vary by deployment.

The evidence file is `out/neo-express-validators.json`. The runner records public observations only and stops the disposable network on exit. Runtime and storage are bounded by the number of validators and transactions. The standard one-validator command stays available. Neither command requires a production deployment, database change or existing wallet. Four processes on one machine do not establish independence of operator, host, network or implementation.

The SDK verification lane also runs the offline observer checks against the archived [four-node evidence](../../docs/engineering/NEO-EXPRESS-VALIDATORS.json). It recomputes each header hash and checks the height, single-transaction Merkle root and all reported consensus signatures. Execution and account digests describe comparisons made during the live run. The archive does not independently reconstruct those states.

## Session layout VM experiment

This is an opt-in test on isolated snapshots. The probe measures storage and call costs only. Never deploy it as an account or a wallet service. The native v1 control uses the existing SmartAccount contract. The other three layouts use one temporary test contract. See the [results and build inputs](../../docs/engineering/SESSION-STORAGE-RESEARCH.zh-CN.md#研究十二把交易读取和清理放在同一组实验里).

Use .NET 10, Node 24 and nccs 3.9.1. Set `NEOOS_NATIVE_CORE_SOURCE` to an isolated build copy matching the source hashes in study eleven, with the pinned UOV release library already built. From the repository root in PowerShell, run

```powershell
if (-not $env:NEOOS_NATIVE_CORE_SOURCE) { throw 'Set the isolated core source path first.' }
$env:SA_LAYOUT_DIR = Join-Path ([IO.Path]::GetTempPath()) ("sa-layout-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $env:SA_LAYOUT_DIR | Out-Null
$env:SA_LAYOUT_SOURCE = (Resolve-Path tests/localchain/LeaseLayoutProbe.cs).Path
$addon = (Resolve-Path tests/localchain/LeaseLayout.targets).Path
$artifacts = Join-Path $env:SA_LAYOUT_DIR 'artifacts'
$project = 'tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj'
Push-Location $env:SA_LAYOUT_DIR
try {
    nccs $env:SA_LAYOUT_SOURCE -o $env:SA_LAYOUT_DIR
    if ($LASTEXITCODE) { throw 'Probe compilation failed.' }
} finally { Pop-Location }
dotnet restore $project --locked-mode --artifacts-path $artifacts
if ($LASTEXITCODE) { throw 'Locked restore failed.' }
dotnet test $project -c Release --artifacts-path $artifacts --no-restore -p:UovIsPkcAutoBuild=false -p:UovIsPkcFetch=false "-p:CustomAfterMicrosoftCommonTargets=$addon" --filter FullyQualifiedName~LeaseLayoutExperiment
if ($LASTEXITCODE) { throw 'Layout measurement failed.' }
node --test formal/session-layouts-native.test.mjs
if ($LASTEXITCODE) { throw 'Archive checks failed.' }
Get-FileHash (Join-Path $env:SA_LAYOUT_DIR 'layouts.json'), docs/engineering/NATIVE-SESSION-LAYOUTS.json
```

The test-only MSBuild import includes the experiment in this invocation. It does not change the production build. Compare the output with the [archived measurements](../../docs/engineering/NATIVE-SESSION-LAYOUTS.json) before drawing conclusions. Different compiler versions, policy inputs and source revisions can change prices. The report stores the normalized probe source hash and public fee measurements. No signing material is written.

## Native temporary storage experiment

With the prerequisites under Neo Express integration, run `node --test tests/localchain/neo-express-temporary.integration.cjs`. The runner deploys a minimal relay for `TemporaryStorage.put` on one fresh loopback chain. This disposable contract accepts only a key, value and deadline and has permission to call only that method. Never deploy the test contract on a shared network. It has no account logic. Compare fresh writes using equally wide NeoVM pushes and different value lengths. Check the public value through `get` and read both storage keys directly before and after a block past the deadline. Missing policy support, unexpected fees or incorrect expiration fail the run.

The runner writes only public measurements to `out/neo-express-temporary.json`. Run `node --test formal/session-economics.test.mjs` to compare the [archived lease observations](../../docs/engineering/NEO-EXPRESS-TEMPORARY.json) with the cost model offline. No SmartAccount code, account schema or network setting changes are required. See the [experimental comparison](../../docs/engineering/SESSION-STORAGE-RESEARCH.zh-CN.md) for interpretation.

### Temporary storage across generations

Run `node --test tests/localchain/neo-express-lease-epochs.integration.cjs` to exercise a fresh four-validator chain. It writes two 61-byte keys with the same account ID and public-key digest and adjacent generation sums. The shorter lease belongs to the older generation. A 52-byte key with an equal payload controls for storage and network fees. Read each node's block hash, application receipt, native value, raw record and expiry index before and after expiry. Archive only public measurements in `out/neo-express-lease-epochs.json`. The experiment measures storage behavior, without adding a new SmartAccount method. Run `node --test formal/session-economics.test.mjs` to check the offline model and the [four-node archive](../../docs/engineering/NEO-EXPRESS-LEASE-EPOCHS.json).

### Cost of reclaiming obsolete session markers

Run `node --test tests/localchain/neo-express-marker-sweep.integration.cjs` with the same prerequisites and `Neo.Compiler.CSharp` 3.9.1 on PATH. The runner compiles a disposable contract in the private four-node runtime. Never deploy this fixture to a shared chain. It takes only synthetic IDs and fixed generations 255 and 256. There is no wallet or account authorization in this storage benchmark. No migration is needed.

The fixture writes matching compact and indexed rows via `seed(owner, packedHashes, current)`. The compact path `named(owner, packedHashes)` reads each value and removes only generation 255. The indexed path `range(owner, limit)` iterates the exact generation-255 prefix. Both return the number removed. A batch of 8 old hashes must return 8. A repeat after exhaustion must return 0. Owners are 20 bytes, hashes are 32 bytes and cleanup accepts 1 to 32 entries. Invalid shapes fault. Calls share one owner and one obsolete generation for all measured batches. Check current and neighboring records and per-node transaction execution, then save public receipts in `out/neo-express-marker-sweep.json`. A fee quote mismatch, wrong row or divergence fails the run. Quoted system fees must equal consumed fees for cleanup. The experiment excludes discovery of hashes or generations, generation changes, deployment and setup from cleanup totals.

Before the first removal, simulate every batch size from 1 through 32 on the same 54-row snapshot. Quote the signed wire size and network fee through the local node. Compare simulation against the four nonempty confirmed sizes. Only the two final exhausted calls and the eight nonempty transactions are broadcast for cleanup. The offline planner treats each nonempty quote as a repeatable cost within a single obsolete generation, excludes empty attempts, and minimizes the sum of system and network fees over exact partitions. Costs are integer datoshi. Missing sizes, malformed costs and unsafe counts are errors. A count of zero needs no transactions.

For the 365-key study, `sweepPlan(count, costs)` takes 0–365 obsolete keys and a dense array of 32 positive BigInt prices for sizes 1–32. It returns `{fee, sizes}`. Split disjoint generations before planning, since one range call covers only one generation. The cost model assumes known counts and unchanged pricing. Time is O(32 × count) and memory O(count).

### Sharing a session marker header

Run `node --test tests/localchain/neo-express-marker-pack.integration.cjs` with the same environment as the marker sweep. A private contract compares `plain(owner, digest)` and `group(owner, digest)` under identical transaction inputs. Both return 1 for a new marker in this generation and 0 for a repeat. A fixture-only `advance()` moves the test from generation 255 to 256. No live account data or credentials are used. Submit paired writes, compare all four validators' execution, check raw values and isolate a second owner. Reject malformed inputs in simulation. Write public measurements to `out/neo-express-marker-pack.json`. The fixture measures ordinary VM execution, including its storage fees. The native cost model separately includes a four-byte contract ID on insert. Do not deploy these fixtures on a shared network.

### Resolving single-key GAS payments

The payment workload compares the original explicit stages with a plan addressed by `accountId`. Only a new account eligible for combined opening gets the optional tagged `openIfMissing` key. Compare the script, signer, fee invocation and confirmed payment with the explicit baseline. A combined plan and a rotated payment each use one batched signing read. The resolved payment is saved before submission and verified after inclusion. Run `node --test tests/localchain/neo-express.integration.cjs` with the prerequisites below.

## Composed key registration

Run `node --test tests/localchain/registration-result.test.cjs` for byte-level checks. With the Neo Express prerequisites below, run `node --test tests/localchain/neo-express-registration.integration.cjs`. Compare separate registration-and-grant transactions, one batch with explicit hashes, and a batch using the registration results on the stack. Each arm opens an independent account and rotates to a fresh key after the grants. Check the live registered public keys, session parameters, authority, balances, fees and transaction sizes. The report in `out/neo-express-registration.json` contains public observations only. The addresses and signatures change on each run.

Each arm also makes a direct 1 GAS transfer with an ML-DSA-65 session before custody rotation. It uses the original proxy and the target GAS contract as the only allowed contract. Price a correctly sized witness, set the system fee so the network and system fees together equal the session cap, and compare the signed quote, included wire, event and both balances. This deliberate boundary budget is for the disposable chain only. It is not a recommended wallet fee. The three grants must be absent from the current-session query after rotation. The payment has its own result field and is excluded from grant-cost comparisons.

## Threshold opening costs

Run `node --test tests/localchain/neo-express-threshold-cost.integration.cjs` with the same prerequisites as the four-validator run. The local experiment uses `runThresholds(host, observe, 1)` to register one new ML-DSA-65 key ahead of the 10-of-10 opening. The default remains five. Both variants require all ten keys and signatures at opening. The test compares the registration and opening receipts against a fresh five-key control on the same four nodes, following the [previous run](../../docs/engineering/NEO-EXPRESS-VALIDATORS.json). It checks quorum and fee conditions, and writes public evidence to `out/neo-express-threshold-cost.json`. Unexpected record counts, inconsistent nodes, budget overflow or a changed payment size fail the comparison. These are local test budgets for a fixed storage price and a 20 GAS block limit. No protocol migration, new proof tag or deployment is involved.

## Neo Express integration

Run `node --test tests/localchain/neo-express.integration.cjs` from the repository root on Windows with Neo Express 3.10.1, .NET 10, Node 22.12 or later, the SDK test dependencies and a Release build of `tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj`. This integration check uses a new one-validator Neo Express chain, the Neo Express host, DBFT and RPC plugins, and the repository's native overlay in a private runtime directory. The standard distribution does not contain this proposed native contract. The integration check never targets an existing chain or modifies the installed tool.

The build also needs PowerShell 7.3+, Git and two source histories. Set `NEO_EXPRESS_SOURCE` to a local neo-project/neo-express checkout containing `3373db93ddc7c3e7abb52cdec73fad89103f4208` and `183f2a4d95655c041423b56f3a6cba0f53cb5dfe`. Set `NEO_NODE_SOURCE` to a neo-project/neo-node checkout containing `7313f8087724e1de4caa88edd2ada58c1fe54abc`. By default these folders are `../../neo-express` and `../../neo-node` relative to the repository root. Install Neo.Express 3.10.1 as a global .NET tool. The runner uses `git archive` and a temporary build to recompile the 3.10.1 host, toolkit and RPC client against the overlay. It applies only the upstream toolkit storage and VM interface changes from `183f2a4d`. The host always rebuilds the dBFT plugin with the sponsorship patch and keeps the installed RPC server. It copies the production UOV and [SQIsign](../../docs/engineering/SQISIGN.md) libraries and records their hashes.

Activate `HF_Iara` at genesis, pin the network, genesis hash, native ABI and profile, then fund a new test proxy from the private chain's genesis account. Use three distinct funded proxies and recipients on that chain. Each run uses fresh keys and signs with the live network magic, block height and custody state. Check inclusion, application logs, the current public key, proxy, counters, matching GAS transfer events and balances. The first payment uses ML-DSA-65, the rotation carries a new P-256 acceptance signature, and the second payment uses the same business script under P-256. This switch is an interoperability check only. No public assets or production wallet files are involved.

For each transaction, size its exact invocation for `calculatenetworkfee`, put the quote into the transaction before signing, and check the final signed bytes against a second quote. Compare three workflows. The control uses the original 3 GAS opening budget and 0.25 GAS per later transaction. The second run keeps the same four transactions. The third includes payment in the opening script with `ASSERT` and keeps rotation and the second payment separate. A combined transaction must produce both opening and payment events. The standalone payment path remains covered.

Run `node --test tests/localchain/neo-express-fees.test.cjs` for the fee arithmetic. The local harness derives a budget from successful control receipts in memory on the same chain. It adds 5% rounded up to the next datoshi to each measured cost, capped by the original budget. For a combined opening it sums the two measured costs before rounding. Missing, failed or out-of-budget measurements stop the run. This policy applies only to these fixed scripts, key sizes and fresh accounts under unchanged private-chain policy. Do not reuse the values for arbitrary wallet transactions. The RPC server constructs a new transaction with a random nonce for `invokescript`, so it cannot reproduce the signed transaction digest for this flow.

The report retains the control fields at the top level and adds `optimized` and `combined` runs plus a `comparison` of fees and transaction bytes. For each GAS payment compare the SDK payment script with the independent neon-js encoder. Check the projected debit against actual balances and confirm the native transfer through the SDK, sharing the opening log for the combined transaction. Each variant must deliver 2 GAS, end with P-256 custody at epoch 2 and reconcile its payer balance. Reject higher or unchanged aggregate fees and require the combined workflow to use fewer bytes. All fees in the report are in datoshi. Compare balances to the declared fees and the transfers. The `gasConsumed` field is an execution measurement, not the amount deducted for the declared system fee.

The check fails on timeouts, failed inclusion, RPC faults, wrong network or unexpected state. A successful run records only public transaction identifiers, chain and assembly identities, sizes, fees and balance observations under `tests/localchain/out/` and stops the test node. The test checks the full transaction retrieved by RPC, including witness bytes. Closing the host removes the generated private configuration and temporary runtime. Do not distribute a generated Neo Express configuration, which contains throwaway chain keys. This single-node test does not cover multi-validator finality.

## Single-execution signing reads

Run `node --test sdk/js/tests/registered-key.unit.test.js` for offline replay and the Neo Express integration command above for the live check. The harness prepares the same intent with both transports and compares the resulting sender, scripts, key, digest and fee template before broadcasting just once. No node or database migration is required.

`discoverAccount(rpc, trust, { batchSigningReads: true })` enables `chain.getSigningSnapshot(accountId)`. It uses [Neo N3 invokescript](https://github.com/neo-project/neo-node/blob/7313f8087724e1de4caa88edd2ada58c1fe54abc/plugins/RpcServer/RpcServer.SmartContract.cs#L329) with read-only flags. The stack in call order contains the [ledger index](https://github.com/neo-project/neo/blob/master/src/Neo/SmartContract/Native/LedgerContract.cs), protocol tuple, proxy, account tuple and, only for an existing Mode 0 account, its registered key. The SDK returns `{height, info, address, state, key}`. Height is the ledger index, so activation is evaluated at height plus one. Payments use `plan.height` as the base for their validity window. The rotation example obtains a separate expiry before it builds the authorization script. A missing account or threshold account yields a null key. A missing registered Mode 0 key is an error.

The fixed script does bounded work plus decoding O(public key bytes + roster size). It does not send the public key as an RPC argument. The response includes the live key for local checks. Invalid result counts, VM faults and inconsistent records abort the request. There is no automatic retry using independent reads or cached authority. Turning the option off restores the original RPC path. The node must support the same SmartAccount overlay. Planning is off chain and does not change transaction size or fees.

### Key registration quotes

The payment workload compares quotes for the same ML-DSA-65 key before and after opening. It checks the entire result and the RPC method sequence for the normal and batched discovery options. A new key costs the live storage price times 1,990 bytes. Reuse adds zero key-row storage. These reads are outside the signing-read counters. Run the offline SDK quote tests and then the Neo Express integration test above to compare the two paths against a live node.

### Same-algorithm rotation on Neo Express

The single-validator integration command also writes an independent `pqRotation` run. Both endpoints use 60-byte SmartAccount scripts derived from distinct initial ML-DSA-65 keys. The recipient can receive without opening. The sender opens and pays 1 GAS, registers a different ML-DSA-65 key and rotates custody with its acceptance signature, then pays 1 GAS again. The SDK must use the same original account ID, address and verification bytes throughout. Check both registered keys, the selected key hash before and after rotation, the included transaction bytes, the epoch transition from 1 to 2, the two transfers and the final balances. A different signing key must work without changing the signature scheme. Record public commitments only.

Abort on any mismatch or failed inclusion. This run uses a separate system fee allowance for the second large key. It is excluded from the three-way fee comparison. No wallet settings or network activation parameters change. Run on the disposable network only.

The four-validator command repeats this case on a separate account. It writes `out/neo-express-pq-rotation.json` alongside the original 13-block evidence. The additional three blocks have their own observer list. The live test compares included bytes, state and balances on each node before submitting the next transaction. The offline test rechecks archived signed headers, transaction IDs, public key commitments and address derivation. Digests alone cannot replay the full VM execution or recover the private keys. Keep these local measurements separate from public network claims.
