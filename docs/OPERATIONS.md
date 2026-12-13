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

Keep `protocol/NEO_SmartAccount_Protocol.md`, `protocol/profile.json`, `protocol/smartaccount-native.abi.json`, and `tests/fixtures/native-smartaccount.manifest.json` aligned. Regenerate frontend help pages with `node scripts/sync-frontend-docs.mjs` and verify zero drift via `--check`.

## Scheme transitions

`Retiring` permits eligible existing signatures. During a loss of trust, distinguish historical origin keys from credentials with live authority. Record the network, height, status and affected roles. Suspend new openings and grants relying on an untrusted scheme. See [origin keys and scheme trust](SECURITY.md).

## Evidence rules

`HF_PostQuantum` enables the shared scheme registry. Track A requires `PostQuantumWitnessHeight >= HF_PostQuantum`. Track B is enabled by default with `H_SA = SmartAccountActivationHeight ?? HF_PostQuantum`. The explicit height cannot precede the hardfork. If `SmartAccountEnabled` is false, omit the height. The two tracks may start in either order or at the same height. Before activation, `getProtocolInfo()` may be unavailable. If the call fails or a gateway reports `activationHeight = -1`, stop SmartAccount operations. Check Track A independently. The v1 response has ten fields. Its `schemeStatuses` list holds 7 to 255 entries. Refresh `storagePrice` for each quote. See [Verification and gates](engineering/VERIFICATION-AND-GATES.md) for current scope vs open gates.
