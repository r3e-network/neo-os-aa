# SLH-DSA startup check

The SmartAccount native constructor runs `CryptoLib.ValidateStartupCryptoModules` once during native initialization. Its SLH-DSA-SHA2-128s check exercises the registered key decoder and signature verifier on a known valid signature, then flips the low bit of the first signature byte and requires rejection. Missing or incorrectly sized input, rejection of the known answer, or acceptance of the damaged signature aborts initialization with an `InvalidOperationException` naming SLH-DSA. This check requires no network access, SLH-DSA key generation, or SLH-DSA signing.

The check uses the existing SHA-256 digest of the UTF-8 string `NeoSmartAccount/StartupSelfCheck` as the 32-byte message, in pure mode with an empty context. The native project embeds `SmartAccount/SlhDsaSha2128s.kat` as `Neo.SlhDsaSha2128s.kat`. The resource holds a 32-byte raw public key followed immediately by the 7,856-byte signature. It contains no private material. Ship the rebuilt Neo assembly with its embedded resource. No separate file is read at runtime.

The self-check is independent of the network activation schedule. Scheme `0x07` stays invisible before the registry fork and reserved from that fork onward. The check grants no account authority and changes no witness bytes, storage, or gas prices.

## Reproducing the public vector

Run the independent check from the repository root with Python 3.10+ and OpenSSL 3.5+ on PATH. Set `OPENSSL` to the executable path if needed, for example `$env:OPENSSL = 'C:\Program Files\Git\usr\bin\openssl.exe'` in PowerShell. The release vector was generated with OpenSSL 3.5.9.

```sh
python -B scripts/verify_slh_kat.py
python -B -m unittest discover -s scripts -p test_verify_slh_kat.py
```

The script runs offline using Python's standard library and OpenSSL alone. It derives a disposable test key from the 48 consecutive bytes `00` through `2f`, signs the binary digest deterministically, then compares the raw public key and signature byte for byte. It verifies the stored signature and requires an explicit verification failure after flipping the low bit of its first byte. A pass prints the vector checksum and exits zero. Missing dependencies, command errors and mismatches exit nonzero. Run the script even when running unit tests, since the test suite skips its two OpenSSL integration cases if no compatible executable is configured or found.

The system temporary directory must be outside the checkout. The script removes its scratch directory on exit and never rewrites the vector. The public seed must never secure funds. Running this check adds no dependency to node startup.

| Item | Hex |
| --- | --- |
| Message | `6f1effc50da686de4d2eb5bfcd5b0231399f485f8582700af0e248b7ae75ea5f` |
| Public key | `202122232425262728292a2b2c2d2e2f990ce6298792b128846a8e4a3a68954c` |
| SHA-256 over the 7,888 bytes | `133db3eb9b20a447e47f46062d19f70b62787e2572844fe7f0318219963e564f` |

Run `dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release --filter FullyQualifiedName~UT_CryptoLib_Startup` in a configured native overlay checkout. The tests also substitute verifiers which always accept or always reject and check that both faults stop initialization.
