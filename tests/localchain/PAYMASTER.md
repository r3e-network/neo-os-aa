# Four-validator Paymaster acceptance

## Build and run

Use a separate artifacts directory for each native build. Follow the [overlay
prerequisites](README.md#neo-express-integration). Set `NEOOS_NATIVE_CORE_SOURCE`
to the integrated Neo source tree and `UovIsPkcSourceDir` to its built UOV
source directory. The test build needs the existing native UOV library even
though the transactions below use ML-DSA-65 and P-256.

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$env:NEO_EXPRESS_ARTIFACTS = Join-Path $env:TEMP ('sa-pm-' + [guid]::NewGuid())
$project = 'tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj'
dotnet test $project -c Release --artifacts-path $env:NEO_EXPRESS_ARTIFACTS `
    -p:EnablePaymaster=true "-p:UovIsPkcSourceDir=$env:UovIsPkcSourceDir" `
    -p:UovIsPkcAutoBuild=false -p:UovIsPkcFetch=false `
    '-p:WarningsNotAsErrors=MSTEST0017%3BMSTEST0032%3BMSTEST0037'
node --test --test-concurrency=1 tests/localchain/neo-express-paymaster.active.cjs `
    tests/localchain/neo-express-paymaster.fork.cjs tests/localchain/neo-express-sponsorship.integration.cjs
node --test tests/localchain/paymaster-receipts.test.cjs
```

To repeat the complete run with the same assembly, use the following command
after the native build. The 12 base scenarios also require the storage probe
compiler described in the [integration instructions](README.md#four-validator-verification).

```powershell
$base = Get-ChildItem tests/localchain/neo-express*.integration.cjs -File | Sort-Object Name
node --test --test-concurrency=1 @($base.FullName) tests/localchain/neo-express-paymaster.active.cjs tests/localchain/neo-express-paymaster.fork.cjs
```

The warning list applies to the pinned integration tree's existing MSTest
assertions. The build keeps the analyzers enabled. The runner compares the overlay's
production `Neo.dll` with the `node/Neo.dll` copy staged by the test build.
It loads the production library and rejects the [instrumented test variant](../../docs/engineering/CRYPTO-TEST-ISOLATION.md). Each configured network uses the [dBFT patch](../../contracts/native/Runtime/DBFTPlugin.patch)
on a temporary archive of the pinned plugin source. The control uses the
installed plugin in the private runtime. The original checkouts and global
Neo Express installation stay unchanged.

For a reusable host, pass a newly created empty directory outside any Git worktree to
`pwsh -NoProfile -File tests/localchain/build-neo-express.ps1 -Work $dir -Paymaster`
with the same artifacts variable set. Inside a worktree, Git may skip patches to the archived plugin or host source. Run `dotnet "$dir/runtime/neoxp.dll" --version`.
Only the test host's plugin enables the rebuild diagnostic. Each test
creates and removes its own private network.

## Transactions

Run `node --test tests/localchain/neo-express-paymaster.active.cjs` from the repository root with the [Neo Express prerequisites](README.md#neo-express-integration) and an **extension-enabled local build**. Use this test only on the disposable four-validator network created by the runner. The network must activate SmartAccount and the [fee sponsorship draft](../../protocol/neps/nep-smartaccount-paymaster.md) at genesis. The runner checks the committed manifest on every node and fails on a v1-only build. The [v1 control](neo-express-sponsorship.integration.cjs) remains separate.

The sponsor first opens an ordinary ML-DSA-65 account and signs its plan management calls. User transactions contain only the sponsor's 65-byte fee witness in slot 0, with scope `None` and invocation `0C 01 05`. For opening, a new ML-DSA-65 user signs in slot 1. For migration, a separate GAS holder signs in slot 2. For an application call, an existing signer uses slot 1 and there is no third signer. The plan ID comes from the actual management transaction, network, native contract and sponsor authority. The test compares it to the management result and to `getFeePlan` on every node. It uses direct read-only RPC calls because the v1 SDK expects the base ABI.

To check the published wire vectors, both signed transactions and the targeted terms without starting a network, run `node --test --test-name-pattern="wire" tests/localchain/neo-express-paymaster.active.cjs`. The offline checks decode each transaction, verify the user and source signatures, compare the sponsor witness with the fixed fee-only encoding and check the lengths and byte order of the plan restrictions below.

## Targeted migration on a separate network

Use `node --test --test-name-pattern="targeted" tests/localchain/neo-express-paymaster.active.cjs` to run the targeted cases alone. The full active test file runs three four-validator scenarios. Each starts with a fresh chain. The original scenario and its archived receipt format stay unchanged. The targeted run requires a build that accepts restricted plans and writes a separate `out/neo-express-paymaster-targeted.json` report.

The first byte combines a mode with optional flags. Mode 0 permits only opening (29 bytes). Mode 1 permits an optional transfer and mode 2 requires a transfer (both 113 bytes before restrictions). Flag `0x40` is valid only in mode 2 and appends the required 20-byte source script hash. Flag `0x80` appends 1 to 64 distinct receiving script hashes to any mode, after the source when present. These are the new proxy addresses in strictly increasing wire-byte order. They are neither account IDs nor display-order hex. The remaining length determines the count. There is no count byte.

The test installs `0xC2` terms of 173 bytes (113 + 20 + 2 × 20). The source has 2 GAS and a separate, fully funded signer has 1 GAS. The sponsor authorizes two new proxy addresses and a 12 GAS budget for two openings. Each successful transfer moves 1 GAS. Management fees are accounted for separately.

| Request | Result | Remaining budget and openings |
| --- | --- | --- |
| An unlisted user signs with the selected source | Rejected | 12 GAS, 2 |
| A listed user submits a transfer signed by the other funded source | Rejected | 12 GAS, 2 |
| The same listed user requests opening without a transfer | Rejected | 12 GAS, 2 |
| The listed user signs again with the selected source | Opened, receives 1 GAS | 6 GAS, 1 |
| The other listed user signs with the selected source | Opened, receives 1 GAS | 0 GAS, 0 |

All four nodes must agree on refusals and confirm that no rejected request consumes an opening, registers a key or moves funds. The two accepted requests must debit exactly 12 GAS in fees in total, consume both slots and leave the original source empty. The other source keeps its 1 GAS. The report contains public receipts and observations only. These results describe the private test network.

## Application sponsorship for existing users

Run `node --test --test-name-pattern="application" tests/localchain/neo-express-paymaster.active.cjs` with the application-enabled build and the same `nccs` 3.9.1 compiler used by the storage tests. This scenario deploys the [claim probe](PaymasterClaimProbe.cs) on a separate disposable four-validator chain. It writes only its own public report to `out/neo-express-paymaster-application.json`. Use the `wire` filter above to check the serialization and signatures without running Neo Express.

The sponsor signs a plan for a deployed method named `claim(Hash160, ByteArray)`. Mode 3 appends the target script hash, little-endian deployment ID (4 bytes), update counter (2 bytes) and per-user limit (4 bytes) to the common prefix. A one-byte length precedes each of the method name and fixed data. Zero data length selects a one-argument method. The wire test checks both arities. The deployed example uses 68 bytes. Setting the address flag and adding two signer hashes produces 108 bytes. An existing P-256 account signs in slot 1 with `CalledByEntry`. Only the fee witness occupies slot 0. The script commits to the plan ID, calls the target once with flags `0x0B` and asserts a true result. It performs no SmartAccount opening or token transfer.

The probe checks the signer and writes a per-address counter before returning a Boolean. Its read-only query lets each validator check the persisted count. The method has no downstream contract calls or dynamically loaded scripts. The public plan binds data `07 00`, which makes the probe return false. The replacement binds `07 01` and lists two users. Each plan allows three calls at 6 GAS each and at most two calls per signer.

| Signed request | Outcome | Counts for A and B | Budget and slots left |
| --- | --- | --- | --- |
| A, public plan, false return | Rejected, no state committed | 0, 0 | 18 GAS, 3 |
| Unlisted signer, replacement plan | Rejected | 0, 0 | 18 GAS, 3 |
| A, different fixed data | Rejected | 0, 0 | 18 GAS, 3 |
| A, first matching claim | Accepted | 1, 0 | 12 GAS, 2 |
| A, second matching claim | Accepted | 2, 0 | 6 GAS, 1 |
| A, third matching claim | Rejected despite remaining budget | 2, 0 | 6 GAS, 1 |
| B, first matching claim | Accepted | 2, 1 | 0 GAS, 0 |

`hasUsedFeePlan` takes the user's script hash in mode 3 and returns true after the first accepted use. It does not report whether the limit has been reached. Verify the exact count independently through the deployed probe, budget and remaining slots. Rejected requests must leave all three unchanged. The sponsor pays 18 GAS for accepted claims plus separate setup and management fees. The users keep their initial GAS balances.

## Expected results for the original opening and migration scenario

Each accepted sponsored transaction costs 5 GAS in system fees and 1 GAS in network fees on this test network. Management and sponsor setup fees are separate. Each new account starts at zero. The source has 1 GAS and the migration plan permits 1 to 2 GAS.

| Step | Expected ledger result | Remaining budget and openings |
| --- | --- | --- |
| Install migration plan | No GAS locked | 18 GAS, 2 |
| Open A without a transfer | A registered, no transfer | 12 GAS, 1 |
| Open B and request 2 GAS | Rejected before inclusion, B and its key absent | 12 GAS, 1 |
| Retry B with 1 GAS | B registered and credited exactly once | 6 GAS, 0 |
| Try C | No slot left, no charge | 6 GAS, 0 |
| Replace with an opening-only plan and open C | C registered, no transfer | 0 GAS, 1 |
| Try D | Budget exhausted, no charge | 0 GAS, 1 |
| Renew and revoke before use | D cannot use the revoked plan | No current plan |
| Fund the source with 2 GAS and install a new plan | No automatic debit on install | 12 GAS, 2 |
| Submit requests for 1 and 2 GAS together | The primary rebuilds. One opening and one transfer commit | 6 GAS, 1 |

The runner compares canonical block headers, consensus signatures, transaction bytes, execution logs, account and key state, sponsor debits, transfer events and per-account plan use. A refusal must have an explicit RPC error, an empty lookup in the pool and ledger, and no application log. A timeout fails the test. The rejected migration must leave the payer, source, recipient and plan unchanged before the user signs again.

Both competing requests must reach the same pool at the same tip. The test
checks the primary's rebuild record, all four signed block observations and
each user's state after the next block. Either order is valid. Public results
go to `out/neo-express-paymaster.json`. The offline test reads the [archived
sample](../../docs/engineering/NEO-EXPRESS-PAYMASTER.json) independently.
[Native import tests](../SmartAccount.Native.Tests/UT_PaymasterCandidate.cs)
compare all stored values after rejecting a block and replaying its replacement.

## Delayed activation and omitted configuration

Run `node --test tests/localchain/neo-express-paymaster.fork.cjs` separately with the same extension-enabled Neo assembly. Both disposable four-validator networks start with SmartAccount at genesis. One configures Paymaster at block 12. The other omits the setting and keeps the host's default consensus plugin. The first transaction opens the owner account under the base ABI on each network.

| Committed block | Paymaster at 12 | Setting omitted |
| --- | --- | --- |
| 11 | 23 base methods | 23 base methods |
| 12 | Extension installed, 27 methods and no plan | 23 base methods |
| 13 | First management call commits and all nodes read the same plan | 23 base methods |

Each sample must finish at the requested tip. Missing the observation window fails the run. The test compares the full method signatures, 13 events, the nine-field discovery result and the linked version-zero headers across all four nodes. The owner signs a version-zero management transaction only for the configured network. Its plan must be in the parent state before any sponsored opening can use it. The separate active test covers sponsored transfers.
