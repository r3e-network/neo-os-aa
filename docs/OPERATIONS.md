# SmartAccount operations

[中文](OPERATIONS.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

## Local validation

Run these checks from the repository root with Python 3.11+, .NET 10 SDK, and Node.js 22.12+:

```sh
python protocol/verify_protocol.py
python scripts/check_native_smartaccount_abi.py
python scripts/check_requirement_ids.py
python scripts/native_purity.py
python scripts/native_source_budget.py
dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release -p:WarningsNotAsErrors=NU1903 --nologo
node scripts/sync-frontend-docs.mjs --check
node --test tests/localchain/native-rpc-transport.test.mjs
```

Also run `npm run build && npm test && npm run types:check && npm run test:package` inside `sdk/js/`, `npm test && npm run build` inside `frontend/`, and `python -m unittest discover -s formal -p 'test_*.py'`. With `coqc` and `coqchk` installed, run `python formal/verify.py --model-only`. Follow the [formal checks](../formal/README.md) to compare compiled instructions separately.

## Generated and pinned files

For this prelaunch revision, check the release and the `DsaAdminReturnToSingle` vector as well as the profile digest. The digest covers parameters only. Upgrade nodes, wallets and signers together. Rebuild prelaunch fixtures on a fresh network. Discard empty-target proposals, their request IDs and their cancellation signatures. An existing network requires a separate activation rule and replay plan.

Keep `protocol/NEO_SmartAccount_Protocol.md`, `protocol/profile.json`, `protocol/smartaccount-native.abi.json`, and `tests/fixtures/native-smartaccount.manifest.json` aligned. Regenerate frontend help pages with `node scripts/sync-frontend-docs.mjs` and verify zero drift via `--check`.

## Scheme transitions

`Retiring` permits eligible existing signatures. During a loss of trust, distinguish historical origin keys from credentials with live authority. Record the network, height, status and affected roles. Suspend new openings and grants relying on an untrusted scheme. See [origin keys and scheme trust](SECURITY.md).

## Evidence rules

`HF_PostQuantum` enables the scheme registry. When `SmartAccountEnabled` is true, `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`. The explicit height must be at least the fork height. Omit it when the service is disabled. Before activation only the original transaction rules apply. At H_SA and later, eligible SmartAccount transactions may use the extended invocation limit. Use the next block height for mempool checks and the block's own height for replay. Check `getversion`, `getblockhash(0)` and `getcontractstate` before calling `getProtocolInfo()`. The v1 result has nine fields. Read `schemeStatuses` (7 to 255 pairs) at index 6, `storagePrice` at index 7 and `baseCpuUnits` at index 8. Refresh the price for every quote. If discovery fails or a gateway reports `activationHeight = -1`, stop account operations.
