# SA fee-scenario receipt — 2026-12-01

Committed evidence for the measured-cost table in
[SA-MODULE-PROTOCOL §11.2](../../SA-MODULE-PROTOCOL.md) (and its
[Chinese counterpart](../../SA-MODULE-PROTOCOL.zh-CN.md)).

`receipt.json` records every table row, the `HF_Huyao`-off variants and the signed
transaction byte sizes, each with the measuring test name and the test's own console
output captured verbatim. Provenance: the `neo-native-core` fork, branch
`native-account-core`, commit `305fc97b` plus the uncommitted comment-only header
regeneration and the fee tests themselves; the exact `Neo.dll` measured is pinned by
its SHA-256.

To reproduce, run in the core checkout:

```
dotnet test tests/Neo.UnitTests/Neo.UnitTests.csproj --filter "FullyQualifiedName~AnOrdinaryNeoTransferIsTheFeeTableBaseline|FullyQualifiedName~ACustodialTransferIsChargedItsConsumedGasWithNoBudgetMargin|FullyQualifiedName~AModuleRoutedAccountPassesTheProxyWitnessUnderThePlatformCapAndExecutes"
```

Units are datoshi (1 GAS = 100,000,000 datoshi); ExecFeeFactor 30, default Policy,
`HF_Huyao` enabled unless a row says otherwise. The wallet total is the declared
system fee (the execution engine's consumption) plus the quoted network fee.
