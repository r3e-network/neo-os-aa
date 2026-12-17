# Falcon-padded-1024 provider

The native verifier uses BouncyCastle.Cryptography 2.6.2 for Falcon-1024.
The wire format follows [PQClean's padded variant](https://github.com/PQClean/PQClean/blob/1eacfdafc15ddc5d5759d0b85b4cef26627df181/crypto_sign/falcon-padded-1024/clean/pqclean.c)
and the [liboqs parameter table](https://openquantumsafe.org/liboqs/algorithms/sig/falcon.html).
Other Falcon encodings and FN-DSA have separate identities.

| Value | Length | Encoding |
| --- | ---: | --- |
| Message | 32 B | The protocol digest passed directly to Falcon |
| Public key | 1,793 B | `0a` followed by 1,024 big-endian 14-bit coefficients, each below 12,289 |
| Detached signature | 1,280 B | `3a`, 40-byte nonce, 1,024 compressed signed coefficients, zero padding |

The last coefficient ends in a unary terminator bit set to one. The last
compressed byte therefore cannot be zero. After checking the fixed width, the
verifier removes only whole trailing zero bytes. The provider must consume the
entire remaining encoding, reject negative zero and check unused bits. Invalid
encodings and incorrect signatures return false. Provider initialization failures
propagate. The startup check requires the independent known answer below to pass
and the same signature with a changed nonce to fail.

## Wallet reconstruction

Use a distinct 32-byte wallet seed `xi` for this scheme. Supply the Falcon key
generator with exactly 48 bytes from
`SHAKE256(0x14 || UTF8("neo-pq-falcon1024/v1") || xi, 48 bytes)`.
Key generation and signing run in the wallet. Each signature uses fresh randomness.
An encoding longer than 1,280 bytes requires a new signature. A short encoding is
right-padded with zeros. The wallet raises `CryptographicException` after 16
overlong results. A malformed seed or digest raises `ArgumentException`.
Callers must protect wallet seeds, and must never use the public test seed below
for a funded account.

Nodes only need the embedded verification vector and the managed package.
Changing signature support requires the matching registry and activation rules
across validators. The known answer checks interoperability. It does not
establish constant-time signing, cross-platform key-generation stability or a
worst-case verification fee. Recheck those properties before deployment.

## Reproduce the known answer

The [test driver](../../tests/fixtures/generate-falcon1024-kat.c) uses the pinned
PQClean C implementation independently of the managed provider. Its public test
seed is `00..1f` and the digest is `1f..00`. For signing only, the nonce is
`00..27` and the sampler seed is `28..57`. The driver verifies the signature
and rejects a changed nonce before writing the file.

From the repository root with a C99 compiler and a clean PQClean checkout at
`1eacfdafc15ddc5d5759d0b85b4cef26627df181` in `$PQCLEAN`, run

```sh
src="$PQCLEAN/crypto_sign/falcon-padded-1024/clean"
out="$(mktemp -d)"
cc -std=c99 -O2 -I"$src" -I"$PQCLEAN/common" tests/fixtures/generate-falcon1024-kat.c \
  "$src"/*.c "$PQCLEAN/common/fips202.c" -o "$out/falcon-kat"
"$out/falcon-kat" "$out/Falcon1024.kat"
cmp "$out/Falcon1024.kat" contracts/native/SmartAccount/Falcon1024.kat
```

The expected result is a byte-for-byte match. The 3,105-byte file contains
the digest, public key and padded signature in that order. Its SHA-256 is
`34776dd7502040b1aee77ee8dc7a5c28c7f6bb9eb28c3ce946fbeb3a001ff840`.
The compressed signature ends at byte 1,268 (zero-based) with three unused
bits. Changing an unused bit or the sign of coefficient 312 (zero) must fail.
Run the native tests
with `--filter FullyQualifiedName~UT_Falcon1024` to check the wire format,
wallet derivation and verification errors against the embedded resource.
