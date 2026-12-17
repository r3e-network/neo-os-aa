# Iara account release

The Iara profile uses one node binary and one network height. Configure
`Hardforks.HF_Iara` for the implicit header witness, signature registry,
SmartAccount and its four fee methods. Remove the experimental account height,
account enable switch and separate fee and registry heights before deployment.
The first deployment at H installs 27 methods and 13 events. Verification
requires the committed parent. H + 1 is the earliest opening or plan installation,
and H + 2 the earliest use of that newly installed plan. A sponsor still needs
authority and funds. Use a fresh development network when replacing a split
activation experiment. Replaying that experiment under this schedule changes
its rules. Existing N3 signature and multisignature addresses retain their scripts.

## Choosing a transaction signer

| ID | Account signature | Public key | Signature | Single-key invocation after opening | Main constraint |
| --- | --- | ---: | ---: | ---: | --- |
| 03 | UOV-Is-pkc | 66,576 B | 96 B | 99 B | Large first transaction and persistent key |
| 04 | ML-DSA-65 | 1,952 B | 3,309 B | 3,313 B | Larger recurring witnesses |
| 08 | SQIsign-I p324_3 | 83 B | 200 B | 203 B | Verification cost on every validator |
| 09 | Falcon-padded-1024 | 1,793 B | 1,280 B | 1,284 B | Signing implementation and key protection |

The preferred new-account scheme is 09. This is a wallet recommendation.
The user must select a supported signer and explicitly approve any change.
An existing ML-DSA-65 account needs no migration. IDs 01 and 02 retain
their ECDSA rules. IDs 05, 06 and 07 stay reserved. No account signer in
this release changes the block consensus key format.

For example, register an 09 key with a single-key opening proof, then send
`00 || signature1280` in a minimal push. The public key and scheme are read
from current authority. The same 60-byte verification script continues to
work after rotation. A sponsored opening accepts an active post-quantum
scheme and must match that exact scheme and key in the creation event.
Application sponsorship retains its existing signer rules.

## Rotation compatibility

After opening, a holder can move between any two active account schemes.
Register the receiving key, sign the domain-separated rotation with both
the current authority and the new key, and reread the epoch. Keep the
original account ID and proxy for payments. Each of the twelve directed
pairs of distinct PQ schemes must reject the old key at the new epoch,
reject the new key at the old epoch and accept the new key at the new
epoch. A VM test with a larger execution allowance can exercise these
rules for UOV without implying it fits a public block.

## Wallet signature boundaries

Both the key-pair signer and the public UOV-Is-pkc, ML-DSA-65 and
SLH-DSA-SHA2-128s wallet helpers accept exactly a 32-byte protocol digest,
for the four active post-quantum schemes as well as ECDSA. Reject a mismatched seed,
expanded key or digest before calling the provider. An application signing
arbitrary data must first use the protocol message domain. Provider-level
known answers can use a different message length without changing the wallet
or witness contract. Declaring an algorithm active does not convert private
material from another scheme.

When a registered Falcon signer shares a transaction with a deployed
contract, estimate both witnesses. For example, a contract whose verification
arguments use the wallet's standard widths should give the same network
fee before signing and after both witness slots are populated. Changing
the signer order must preserve that quote. A partial witness array must
be rejected. For arguments of variable size, supply their actual encodings.

## Startup and measurement

At startup every active verifier is checked through the signature registry,
so the published key validator and verifier wiring are exercised, not only
the provider. The check covers both ECDSA curves, ML-DSA-65, the embedded
SLH-DSA-SHA2-128s known answer, the Falcon-padded-1024 PQClean known answer,
the SQIsign-I nist-v3 known answer and UOV-Is-pkc. Each known answer must
verify and a one-bit-flipped copy must be rejected; any mismatch stops
startup. The UOV check also requires the Rust ABI sizes and the SHA-256
fingerprint of the public key for the all-zero test seed and a valid detached
signature for SHA-256 of `NeoSmartAccount/StartupSelfCheck` with zero salt.
These public test inputs check provider stability. They are never used for
user keys. The vectors come from the pinned providers and do not constitute
independent validation.

Use the Release test `AccountVerificationTimings` to compare the same 32-byte
digest across providers. Only successful, warmed-up verification is timed.
Run this test in isolation. It does not include VM costs, mempool rechecks,
storage, startup or signing. A slow provider still affects every validator.

## Cost of a repeated payment

Each of three fresh Release test hosts warmed up ten times and verified
the same valid message and signature 100 times per scheme. The table gives
the median of the three measured medians and the median of the three p95s.
Results are in microseconds on Windows x64, Intel Core Ultra 9 285K, .NET 10.
The [measurement file](iara/MEASUREMENTS.json) identifies the assembly.
The [block trial](PAYMASTER-LOAD.md) measured a different application workload.

| Scheme | Median µs | p95 µs | Opening invocation | Key row at 100,000 datoshi/B |
| --- | ---: | ---: | ---: | ---: |
| UOV-Is-pkc | 385.0 | 499.0 | 66,679 B | 66.614 GAS |
| ML-DSA-65 | 543.5 | 656.3 | 5,266 B | 1.990 GAS |
| SQIsign-I | 6,903.5 | 9,623.0 | 288 B | 0.121 GAS |
| Falcon-padded-1024 | 118.1 | 180.4 | 3,078 B | 1.831 GAS |

[Four validators](IARA-EXPRESS.zh-CN.md) rejected the UOV opening with
a 70 GAS allowance on the 20 GAS policy. At 10,000 datoshi/B on a separate
private chain the same scheme could open and pay. Pre-registration or a
different payer cannot split the cost of one key row. SQIsign minimizes the
combined key and signature size but takes the longest to verify here.
Transactions still run on every validator. Neither the signature size nor
the network fee alone caps the CPU time of a block.

Prefer [Falcon-padded-1024](https://openquantumsafe.org/liboqs/algorithms/sig/falcon.html)
for this candidate because of its verification cost, predictable witness
size and category 5 security target. This is the padded Falcon encoding,
not an assertion of FN-DSA interoperability. A target category does not
certify an implementation. Where a published NIST signature standard is
required, select [ML-DSA-65](https://csrc.nist.gov/pubs/fips/204/final).
[UOV](https://openquantumsafe.org/liboqs/algorithms/sig/uov.html) and
[SQIsign](https://sqisign.org/) are additional signature candidates under
[NIST evaluation](https://csrc.nist.gov/pubs/ir/8610/final).

## Deployment checks

Pin providers, verify their startup tests and compare assembly hashes on all
validators. The UOV provider stays in the independent Rust crate. SQIsign
uses the round-three reference provider. Missing providers or failed known
answers must stop startup. A malformed key, signature, or unsupported scheme
must fail verification. Never fall back to a different verifier.

The CPU charges in the research profile are provisional. A transaction is
verified during admission and again by validators. Assess repeated verification,
full blocks and the size of stored keys before proposing public activation.
Do not extrapolate from signature size to throughput or security. The assigned
CPU units are also not proportional to the medians above: Falcon-padded-1024
is fastest yet equals UOV-Is-pkc, ML-DSA-65 is slower than UOV-Is-pkc at half
its charge, and SQIsign-I costs four times UOV-Is-pkc while taking the longest
to verify. Recalibrate them from repeated verification and full-block
measurements before public activation; changing them alters the profile digest
and every published descriptor.
