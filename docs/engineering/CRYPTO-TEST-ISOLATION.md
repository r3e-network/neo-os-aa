# Keeping scheme test hooks out of nodes

The native overlay builds SmartAccount, the signature registry and Paymaster
into one production `Neo.dll`. The network configuration sets the `HF_Iara`
activation height.
Neither Debug nor Release includes methods to override that status or register synthetic schemes.

The native test project builds this production assembly first, then requests a second
compilation with `SMARTACCOUNT_TEST_HOOKS`. Only the latter exposes the three registry
hooks used by the lifecycle fixtures. Both compilations use the same packages and
core sources. The hook build uses separate `test-hooks` intermediate and output
directories. An additional compilation is required when the native sources change.
A regular node build does not build the fixtures.

The source ABI check removes test-only sections of `CryptoLib.PostQuantum.cs`.
It rejects guards elsewhere, nested guards and unexpected directives.
The compiled arithmetic check reads the production assembly.

## Verify the artifacts

Run these commands from the repository root with the integrated core and native
prerequisites described in [the Neo Express guide](../../tests/localchain/README.md#neo-express-integration).

```powershell
$project = 'tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj'
dotnet test $project -c Release --artifacts-path tmp/native-iara --filter 'FullyQualifiedName~UT_CryptoLib_Build'
```

The test inspects the CLR metadata for the production and fixture assemblies.
It checks that registration and both status overrides exist only in the fixture,
and that both contain the Paymaster candidate checker. The command above
produces these files.

| File | Purpose |
| --- | --- |
| `tmp/native-iara/bin/Neo/release/Neo.dll` | Node library to deploy |
| `tmp/native-iara/bin/SmartAccount.Tests/release/node/Neo.dll` | Exact copy of the node library built with the tests |
| `tmp/native-iara/bin/SmartAccount.Tests/release/Neo.dll` | Test library loaded by MSTest |

Neo Express checks the node copy against the overlay by SHA-256 and refuses a
fixture assembly. Rebuild the tests if the copy is missing or stale. Deploy only
the node library and its matching dependencies. The test output directory as a
whole is unsuitable for deployment. Keeping test hooks separate does not
change the network's activation height or migrate chain state.
