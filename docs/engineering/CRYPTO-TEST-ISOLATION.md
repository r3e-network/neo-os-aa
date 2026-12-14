# Keeping scheme test hooks out of nodes

The native overlay has one production build for each network configuration. The production
`Neo.dll` derives scheme status from the registry and the configured fork heights.
Neither Debug nor Release includes methods to override that status or register synthetic schemes.
The Paymaster profile selects the same production rules for the signature registry.

The native test project builds this production assembly first, then requests a second
compilation with `SMARTACCOUNT_TEST_HOOKS`. Only the latter exposes the three registry
hooks used by the lifecycle fixtures. Both compilations use the same packages and
core sources. The hook build uses separate `test-hooks` intermediate and output
directories. An additional compilation is required when the native sources change.
A regular node build does not build the fixtures.

The source ABI check removes test-only sections of `CryptoLib.PostQuantum.cs` in both node profiles. Guards elsewhere, nested guards and unexpected directives are rejected. The native workflow runs the base suite and a separate Paymaster Release build with a distinct artifacts directory. The compiled arithmetic check always reads the base assembly.

## Verify the artifacts

Run these commands from the repository root with the integrated core and UOV
prerequisites described in [the Neo Express guide](../../tests/localchain/README.md#neo-express-integration).
Keep separate artifact roots for the two profiles.

```powershell
$project = 'tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj'
dotnet test $project -c Release --artifacts-path tmp/native-base --filter 'FullyQualifiedName~UT_CryptoLib_Build'
dotnet test $project -c Release --artifacts-path tmp/native-fees -p:EnablePaymaster=true --filter 'FullyQualifiedName~UT_CryptoLib_Build'
```

The test inspects the CLR metadata for the production and fixture assemblies.
It checks that registration and both status overrides exist only in the fixture,
and that the Paymaster feature agrees across the pair. The artifact roots contain
the following files for a Release build.

| File | Purpose |
| --- | --- |
| `bin/Neo/release/Neo.dll` | Node library to deploy |
| `bin/SmartAccount.Tests/release/node/Neo.dll` | Exact copy of the node library built with the tests |
| `bin/SmartAccount.Tests/release/Neo.dll` | Test library loaded by MSTest |

Neo Express checks the node copy against the overlay by SHA-256 and refuses a
fixture assembly. Rebuild the tests if the copy is missing or stale. Deploy only
the node library and its matching dependencies. The test output directory as a
whole is unsuitable for deployment. No protocol activation or state migration
is required for this build change.
