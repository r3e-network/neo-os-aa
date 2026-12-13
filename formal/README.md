# SmartAccount Witness-First Formal Checks

Run from the repository root with Python 3, Node.js and Coq (`coqc` and `coqchk`):

```sh
python3 -m unittest discover -s formal -p 'test_*.py'
python3 formal/verify.py --model-only
```

`--model-only` checks three Coq models and a generated example module for protocol version 1, record
schema 1 and the reviewed `66d442ce…` profile. It checks the profile hash,
the ML-DSA-65 widths, the roster limit and the invocation budget. It audits
all 76 proofs and 6 session examples for closure under the global context and checks that the 52
core model mutations typecheck but cannot complete the proofs.

The default command (`python3 formal/verify.py` without `--model-only`) remains **fail-closed** (`FORMAL-NEOVM-COMPILER-REFINEMENT` OPEN) because an abstract Coq model does not establish NeoVM/C# refinement correspondence.

## Registered single-key payments

The joint model resolves a compact signature by looking up the current custody commitment in a partial map from key hashes to scheme and public key pairs. It checks the scheme against the control record, the key commitment, status, Mode 0, epoch and roster generation. The three registered-payment proofs establish the acceptance conditions, independence from all unrelated registry rows and rejection of a pre-rotation epoch even if the old row remains. Hashing, eligibility and the signature predicate are abstract inputs. The model makes no cryptographic hardness or RPC trust claim. See `tests/fixtures/sa-registered-key.json` for the separate JS and native transaction check.

## Joint account and post-quantum proofs

`coq/SmartAccountPostQuantum.v` imports the core model. It checks arbitrary
finite sequences of successful control transitions, exact-size signer masks,
the policy clock, signing preimage lengths and ML-DSA-65 witness sizes.
The roster proofs generalize over a Boolean classification function. Their
effective-PQ instance counts only active PQ entries. Structural selection
of M positions is separate from the ability of those positions to sign.

The core model contains 47 proofs. The joint module adds 19 and the session record module adds 10.
Run `python3 formal/verify.py --model-only --output formal/.runs/session` with
Rocq 9.0.1, including `coqc` and `coqchk` on PATH. All four modules are built
in temporary storage. The runner checks the assumption reports, independently
rechecks all four compiled modules with `coqchk` and runs the existing mutation
suite against the core model. A missing tool, failed proof, unexpected
assumption or changing source aborts verification. The JSON receipt in
`model-result.json` lists proof names, source hashes and module checks. The six computed
examples are listed separately under `sessionWireExamples`.
This offline job requires no network access, migrations or node deployment.

The model treats signatures and key classifications as inputs. It does not
prove cryptographic hardness, hash collision resistance, extraction of the
classification from a device or correct C# and NeoVM execution. In the core trace, counters are
unbounded naturals. The trace excludes failed operations, overflow and
account reinitialization. See [the verification report](../docs/SA-FORMAL-VERIFICATION.zh-CN.md).

### Concrete size comparisons

With Node.js and Coq on PATH, the Python test suite also runs
`wire_examples.mjs` and checks the resulting Coq examples in a clean
temporary directory. Set `NODE=node.exe` to use Windows Node from WSL.
The examples compare five preimage lengths from the checked-in vectors,
four ML-DSA-65 invocation forms and two threshold forms for each of 55
valid M/N pairs. They use fixed-width test inputs for serialization only.
They are separate from the general theorems and require no private keys.
When either tool is missing the unit test reports a skip. The model runner
still requires both Coq executables.

## Session record refinement

`coq/SmartAccountSessionWire.v` relates canonical Schema 1 bytes to the
abstract session slots. The projection interprets contract bytes in their
stored order. Only canonical, representable inputs are covered. The model
checks the UInt64 boundary for bulk revocation separately from the
unbounded trace proof.

The model runner also checks the shared session vectors in
`tests/fixtures/session-slot-refinement.json`. The native test
`SessionWireRefinementMatchesSharedVectors` reads the same file. Run
`dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release --filter FullyQualifiedName~SessionWireRefinement`
with the native overlay dependencies available. Run both checks after
changing the layout. A model success alone does not certify the C# branch.

## Compiled native arithmetic

From the repository root, use Python 3, PowerShell 7 with PEReader and Rocq
9.0.1 after building the Release overlay. Under WSL set `PWSH=pwsh.exe`.

```sh
python3 -B formal/check_cil.py contracts/native/bin/Release/net10.0/Neo.dll --output formal/.runs/cil
```

The check reads a single PE image without executing it. It records SHA-256,
method signatures, local signatures, bytecode and resolved framework calls.
The input is the compiled image, with no assumption about its source revision.
The three methods are SmartAccountProtocol.MatchesQuorum, DataPushSize and
ComputeEffectiveTimelockBlocks. The proofs cover UInt16 masks for up to ten
positions, including both directions of the PQ selection criterion for
every such roster, nonnegative payload sizes through the invocation limit, and all
UInt32 pairs including the checked narrowing exception. A small forward-only
CIL interpreter uses a bounded step count. Framework PopCount and Max are
modeled by their mathematical meanings. The PE reader, metadata resolution,
well-typed CLR stack, framework calls, Coq and the runner are trusted.

A successful run writes `cil-result.json` with `cilChecksPassed` true,
`implementationVerified` false and the checked method list. The compiler
and independent kernel must accept the extracted code and all proofs.
Missing tools, unexpected method bodies, signatures or calls fail the command
and leave no success receipt. Rebuild and repeat after compiler changes.
The check runs offline with no deployment or storage migration. It does not
cover other methods, JIT lowering, node dispatch, NeoVM or crypto primitives.

The native profile workflow checks the Release image immediately after
the native build and VM tests. The standalone protocol job does not need
an image. For local integration tests, run `python3 -B -m unittest formal.test_cil`
with the same tools and image. Set `SA_CIL_IMAGE` for another build path.
