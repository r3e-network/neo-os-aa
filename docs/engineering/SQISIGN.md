# SQIsign-I-p324-3 native provider

The Neo experimental scheme `0x08` uses the SQIsign third-round submission
[`nist-v3`](https://github.com/SQISign/the-sqisign/tree/6d017708db403bf83977fa70770fc4f7f9e9ff21),
parameter set `p324_3`. This candidate has no final NIST standard. The
[submission team](https://sqisign.org/) publishes earlier incompatible
encodings. The older 65-byte key and 148-byte signature are not accepted.

## Wire format and acceptance

Offsets start at zero. The provider signs the caller's exact byte sequence.
Neo supplies its domain-separated digest. There is no extra prehash or
algorithm byte inside a signature.

| Object | Offsets, inclusive | Encoding |
|---|---|---|
| Public key | 0–81, 82 | Montgomery A, basis hint |
| Detached signature | 0–81 | Auxiliary A |
| | 82–181 | Four 25-byte matrix coefficients in reference order |
| | 182–197 | 16-byte challenge |
| | 198, 199 | Auxiliary and challenge basis hints |
| Local secret key | 0–82, 83–269 | Public key prefix, private signing material |

Each A is two 41-byte little-endian field elements strictly below
`p = 3 × 2^324 − 1`. All three hints must be at least 2. The reference
[basis routine](https://github.com/SQISign/the-sqisign/blob/6d017708db403bf83977fa70770fc4f7f9e9ff21/src/ec/ref/lvlx/basis.c)
uses the upper seven bits as a point index. A zero index can start a search
without a fixed iteration bound. Neo accepts only direct indices. This is a
restriction on accepted inputs, including rare fallback outputs of a generic
signer. A wallet must check the result before publishing it.

The public A must be nonzero and nonsingular, and the low bit of the hint
must match whether A is a square. With the supplied hint, the points P, Q
and P−Q must each have exact order `2^130` (128 challenge bits plus two).
The reference verifier checks the signature equations and matrix encoding.
Key validation does not establish possession. Proof verification still runs
on the original message, key and signature.

## Operations and failure handling

The [C# provider](../../contracts/native/SmartAccount/SqiSignI.cs) exposes
these internal methods for node verification and local wallet tests.

| C# method and return type | Result |
|---|---|
| `bool ValidatePublicKey(pk)` | Checks the supplied public key |
| `bool Verify(message, pk, signature)` | Checks the signature over the supplied message |
| `(byte[] PublicKey, byte[] SecretKey) GenerateKeyPair()` | Generates both keys for a test wallet |
| `byte[] GetPublicKey(secretKey)` | Reads and validates the public prefix |
| `byte[] Sign(message, secretKey)` | Returns the detached signature |

Both verification methods return false for malformed encodings or failed
checks. Library load errors propagate to the host. The startup test verifies the official response file
`KAT/PQCsignKAT_270_SQIsign_p324_3.rsp` case 0 and rejects a bit flip.
Changing the message must also invalidate the signature.

Keep the entire 270-byte secret in authenticated private storage. A 32-byte seed
cannot restore these keys. The upstream signer assumes trusted key material,
and a valid public prefix does not authenticate the private suffix. Do not
feed unauthenticated private bytes into the signer. Upstream documents
variable-time signing operations. Use this provider for interoperability
testing only, away from production secrets. A signing error or an
out-of-profile output throws. Callers must clear discarded secret buffers.

## Reproducible build and deployment

The build uses Python 3, a 64-bit little-endian host and a C11 compiler
with 128-bit integer support (LLVM-MinGW on Windows, GCC or Clang on Linux).
Set `CC` to select the compiler. The first build downloads the pinned source
ZIP and checks SHA-256
`95308dd39f618e19ff8c9334989426f958a56e3dd64b829906e35c089865d07f`.
For offline builds set `SQISIGN_ARCHIVE` to that ZIP file. A mismatch
stops the build. The build stages the native library and upstream license
and notices with the application. Ship them together with the node.

Run `dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release --filter FullyQualifiedName~UT_SqiSign`
against the integrated core. The test covers the official vector, fresh
signed messages, rejection of damaged inputs and boundary encodings.
Measure the cost of both key validation and signature verification on the
intended validators before setting network fees. Independent review and
cross-platform measurements are release prerequisites.
