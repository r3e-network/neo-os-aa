# Paymaster candidate and pool measurements

The [native candidate tests](../../tests/SmartAccount.Native.Tests/UT_PaymasterCandidate.cs)
check that a migration loses its verified pool slot after another block spends
the source balance. Its signature and plan remain valid. Only a fresh trial can
distinguish the stale transfer from a smaller one that still fits. Neither
trial may debit the plan.

The [load test](../../tests/SmartAccount.Native.Tests/UT_PaymasterLoad.cs) compares self-paid, half-sponsored and fully sponsored blocks.
Each transaction calls the same deployed `claim(user)` method, which checks
the P-256 actor's witness. Each sponsor has a distinct plan. Measure admission,
post-persistence revalidation, the Paymaster proposal check, and relay through
the local blockchain actor. Verify that trials preserve balances, usage and
budgets, and that persistence settles each successful action once.

Use the [Release test setup](../../tests/localchain/PAYMASTER.md). Set
`SA_PAYMASTER_LOAD=full` for the full transaction count and select
`FullyQualifiedName~PaymasterBlockLoad` with `--logger "console;verbosity=detailed"`.
The default run uses a smaller batch for continuous integration. Elapsed times
are observations, never pass criteria or consensus rules.

## Iara measurements

The [three Release runs](iara/MEASUREMENTS.json) use the same 512-transaction
workload and the patched public-source Windows build recorded in the file. Times are
independent column medians in milliseconds. All transactions completed pool
revalidation in the first pass in these runs. The call workload uses P-256,
so it cannot predict the throughput of a block of SQIsign transactions.

| Sponsored calls | Active sponsors | Block bytes | Admission | Pool recheck | Proposal check | Local relay |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 0 | 111,839 | 105.33 | 6.15 | 0.35 | 36.07 |
| 256 | 16 | 142,815 | 322.97 | 199.12 | 124.75 | 139.09 |
| 512 | 32 | 173,791 | 420.50 | 280.62 | 204.28 | 215.32 |

## Historical baseline at `c26cfa4`

This measurement predates the Iara activation change. It uses the second review's
constant-name edit and the new test harness, a local integrated core and the
production Release assembly (SHA-256
`f0b19db64c4bb208d97d8e5ec4b4c7af7935bc46247f761ef23172b9f84aed41`).
The table reports independent column medians in milliseconds over three fresh
test hosts on an Intel Core Ultra 9 285K running .NET 10 on Windows. Each
host ran the rows in table order with the same initial balances and contracts.

| Sponsored calls | Active sponsors | Block bytes | Admission | Pool recheck | Proposal check | Local relay |
| ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 0 | 0 | 111,839 | 122.76 | 7.26 | 0.47 | 48.38 |
| 256 | 16 | 142,815 | 307.71 | 205.95 | 134.40 | 185.47 |
| 512 | 32 | 173,791 | 458.63 | 303.40 | 245.78 | 254.25 |

Each block reached the 512-transaction count and the 20 GAS declared system
fee limit. All fit under the 2 MiB limit in `DBFTPlugin.json` at `neo-node`
revision `7313f808`. The 1 GAS network fee per transaction was a test input.
Each active sponsor paid for 16 calls by the same actor. Fixtures seeded
the contract, balances and sponsor accounts. Signed plan installations
preceded the measured batch.

Admission includes signature verification and pool insertion. A separate pool
processed the committed empty block through the post-persistence hook
in `MemoryPool.cs` (UpdatePoolForBlockPersisted)
without racing the blockchain actor. Every row requalified all 512 transactions
on the first pass. Longer workloads can leave pending entries for idle passes.
Proposal time measures the Paymaster pre-vote check, which exits early on
self-paid blocks. Replacing the final sponsored call with a signed transaction
declaring only one datoshi of system fee resulted in rejection in 222.86 ms
(median). This deliberately invalid candidate bypassed pool admission.

Local relay includes block construction, verification, persistence and ledger
assertions. These timings overlap in the work they measure and should not be
summed. The fixture exercises one in-memory node and a small application.
It does not measure distributed consensus, heavyweight application execution,
ML-DSA openings or disk-backed storage.
