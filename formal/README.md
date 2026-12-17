# SmartAccount Witness-First Formal Checks

Run from the repository root with Python 3, Node.js and Coq (`coqc` and `coqchk`):

```sh
python3 -m unittest discover -s formal -p 'test_*.py'
python3 formal/verify.py --model-only
```

`--model-only` checks three Coq models and a generated example module for protocol version 1, record
schema 1 and the reviewed `7c9cab47…` profile. It checks the profile hash,
the four active post-quantum key and signature widths, the roster limit and the invocation budget. It audits
all 103 proofs and 6 session examples for closure under the global context and checks that the 65
core model mutations typecheck but cannot complete the proofs.

The default command (`python3 formal/verify.py` without `--model-only`) remains **fail-closed** (`FORMAL-NEOVM-COMPILER-REFINEMENT` OPEN) because an abstract Coq model does not establish NeoVM/C# refinement correspondence.

## Atomic sponsorship proposal

The independent [Paymaster draft](../protocol/neps/nep-smartaccount-paymaster.md) has its
own proof checks. Run `python -B -m unittest formal.test_paymaster_research` with Coq
8.18 and `coqchk` available. The check compiles [the model](research/PaymasterAtomicity.v)
in a temporary directory, checks that each theorem is closed and runs the kernel checker.
The same command checks changes to activation, receipt matching, fees and usage tracking.
For each change, the modified definitions must still compile and a proof must fail.
The protocol corpus workflow also runs the Python settlement tests with the shared
JavaScript transaction builder. Run those locally with
`python -B -m unittest discover -s formal/research -p test_fee_sponsorship.py`.

The opening model follows a single sponsor and plan over one ordered block. Inputs are the
activation height, certified parent readiness, height window and receipt facts from
trial execution. A failed sponsored row anywhere must discard every tentative debit.
Ordinary faults still cost the payer. A successful candidate must reconcile the GAS
balance, budget and quota with independent sums. The final usage list must contain
every sponsored ID in reverse processing order followed by the old list, with no
duplicates. The single-row rule covers both acceptance and rejection, including
equality at the fee cap, budget, activation height and window boundaries.

For applications, the same actor may use the plan more than once. The additional
model counts successful actions per signer and proves how consecutive requests
share the budget, fee balance, total slots and each signer's allowance.
If any request fails, settlement restores the entire parent state. The model
takes eligibility and execution results as inputs. Tests of the interpreter
and [four-validator network](../tests/localchain/PAYMASTER.md) check those inputs separately.

The model uses exact natural numbers. It assumes valid transaction encodings, witnesses
and fee amounts. It does not implement NeoVM, verify token balances, simulate consensus
or prove the C# implementation. These theorems are separate from the v1 counts.

## BoundCall invocation scripts (scope mode 3)

Scope mode 3 stores one call constraint after the 58 B session record and requires the
transaction script to be exactly that one call. [The model](research/BoundCall.v) proves that the
matcher accepts one encoding per call. Bytes are `list N` with every element below 256. It is a
research model and is excluded from the v1 proof counts.

Run `python3 -B -m unittest formal.test_bound_call_research` with Coq 8.18 and Node.js on PATH
(`NODE=node.exe` to use Windows Node from WSL). The test compiles the model in a temporary
directory, checks that each of the 42 theorems is closed under the global context, re-checks the
compiled module with `coqchk`, runs `formal/bound-call.test.mjs` and checks that
`tests/fixtures/bound-call-corpus.json` is current. It then applies 12 mutations. Each one drops a
single normative condition; the mutated model must still typecheck with every proof admitted, and
at least one proof must fail.

| Proof | What it establishes |
| --- | --- |
| `read_int_encodes`, `push_int_decodes` | An accepted integer push is the shortest push of the value it read, and the shortest push reads back to the same value |
| `read_data_sound`, `read_data_push` | An accepted data push is the minimal `PUSHDATA` of the expected bytes and respects the field maximum |
| `parse_constraint_canonical` | One constraint has exactly one accepted encoding, because the terms consume the record exactly |
| `take_data_sound`, `take_amount_sound`, `take_count_sound`, `take_target_sound` | Every field the matcher reads is the encoded value, with the amount inside the cap and the target tail fixed |
| `recognize_sound` | An accepted script is exactly the template of the call it read: nothing before the first argument, nothing between the fields, no padding and no other opcode |

The model does not prove that the C# matcher, the NeoVM instruction set or the deployed contract
manifest agree with it, and it does not state the zero-target rejection as a theorem.
[The native fuzz suite](../tests/SmartAccount.Native.Tests/UT_SmartAccount_BoundCallFuzz.cs)
compares the contract with an independent forward model over randomized and mutated scripts, with
`SA_FUZZ_SEED` and `SA_FUZZ_ITERATIONS` selecting the run. [The corpus](bound-call-corpus.mjs)
records 283 deterministic cases that the shared JavaScript builder, the native matcher and an
independent recognizer must agree on.

## Activation of the 60-byte proxy

The core model checks one transaction entry point for a recognized
`proxyScript(accountId)`. One optional HF_Iara height controls the
registry, proxy and fee program. A missing height disables entry. The model
requires a committed service at the immediate parent, at or after the fork.
Thus a fresh deployment at H permits the first opening or plan installation
at H + 1. A committed plan written then is first usable at H + 2. Genesis is
the explicit height zero. This timing proof assumes the parent state really
contains the service and that the plan was installed by an authorized call.
It does not establish cryptographic correctness or model VM persistence.

For 03, 04, 08 and 09 the byte proof checks minimal pushes for each opening
and subsequent payment against the reviewed profile. The fee oracle also
checks that a sponsored opening uses an active post-quantum ID and that the
creation receipt reports that same ID. A smaller payload does not imply the
transaction fits the block system fee.

The byte model fixes the prefix, the 20-byte nonzero ID at offset 2 and
the 38-byte call at offset 22. Recognition and reconstruction preserve
the script across any finite control history. The rotation corollary
combines unchanged bytes with rejection of the previous payment epoch.

## Registered single-key payments

The joint model resolves a compact signature by looking up the current custody commitment in a partial map from key hashes to scheme and public key pairs. The payment entry takes neither a public key nor a scheme number. It derives both from the registered row and checks the commitment, status, Mode 0, epoch and roster generation. The three registered-payment proofs establish the acceptance conditions, independence from all unrelated registry rows and rejection of a pre-rotation epoch even if the old row remains. The height-aware entry checks the supplied schedule, distinguishing invalid configurations, hidden rows, visible inactive rows, active algorithms and retiring algorithms. Full retirement disables existing credentials at and after the cutoff. Commitment and signature checks remain abstract. The model makes no cryptographic hardness or RPC trust claim. See `tests/fixtures/sa-registered-key.json` for the separate JS and native transaction check.

## Explicit return to single-key control

The core model separates the pending target from the active roster. For an
exit from threshold mode, `M=0` requires exactly one target equal to the
current custody key hash. Clearing guardians still uses an empty list.

* `explicit_custody_target_iff` characterizes the mode and the single target.
* `propose_single_key_exit_iff` checks custody eligibility at proposal time
  and proves that the pending record preserves the target, versions and window.
* `apply_single_key_exit_iff` checks the target and eligibility again, together
  with both inclusive height bounds and the current epoch and roster generation.
  Success keeps the custody key and its PQ classification, clears the roster
  and increments the epoch and roster generation.

The model represents a key hash by a natural number. Custody eligibility
comes from a separate Boolean input at each stage. These theorems describe
the transition after authorization. They do not prove that the holder can
still sign. The [native regression](research/ExplicitCustody.cs) exercises
direct threshold genesis and a prior rotation to a key outside the roster.
See the [experiment](../docs/engineering/EXPLICIT-CUSTODY-EXPERIMENT.zh-CN.md)
for the command and measured fees.

The joint model also computes both stored endpoints at the proposal
interval. At 3,000 ms each duration is 201,600 blocks. At 15,000 ms or
zero it is 40,320 blocks. The checked adapter rejects UInt32 overflow,
agrees with the baseline where it fits and retains the inclusive bounds,
target, eligibility and generation checks during a return to one key.

## Joint account and post-quantum proofs

`coq/SmartAccountPostQuantum.v` imports the core model. It checks arbitrary
finite sequences of successful control transitions, exact-size signer masks,
the policy clock, signing preimage lengths and the four active post-quantum witness sizes.
The roster proofs generalize over a Boolean classification function. Their
effective-PQ instance counts only active PQ entries. Structural selection
of M positions is separate from the ability of those positions to sign.

The core model contains 54 proofs. The joint module adds 38 and the session record module adds 10.
Run `python3 formal/verify.py --model-only --output formal/.runs/session` with
Coq 8.18.0, including `coqc` and `coqchk` on PATH. All four modules are built
in temporary storage. The runner checks the assumption reports, independently
rechecks all four compiled modules with `coqchk` and runs the existing mutation
suite against the core model. A missing tool, failed proof, unexpected
assumption or changing source aborts verification. The JSON receipt in
`model-result.json` lists proof names, source hashes and module checks. The six computed
examples are listed separately under `sessionWireExamples`.
The inventory test compares the saved model and CIL reports under
`docs/engineering/SA-PQ-V1-*.json` with the checked-out proof inputs.
These files use LF on every platform. A changed specification, profile,
model, session vector or mutation list requires a new model run. For a
changed CIL model or its imported models, also repeat the compiled check
below against the intended Release image. Review the results before
replacing the corresponding `SA-PQ-V1-MODEL.json` or `SA-PQ-V1-CIL.json`.
The saved CIL result covers only the recorded image digest.
This offline job requires no network access, migrations or node deployment.

The model treats signatures and key classifications as inputs. It does not
prove cryptographic hardness, hash collision resistance, extraction of the
classification from a device or correct C# and NeoVM execution. In the core trace, counters are
unbounded naturals. The trace excludes failed operations, overflow and
account reinitialization. See [the verification report](../docs/SA-FORMAL-VERIFICATION.zh-CN.md).

### Concrete wire comparisons

With Node.js and Coq on PATH, the Python test suite also runs
`wire_examples.mjs` and checks the resulting Coq examples in a clean
temporary directory. Set `NODE=node.exe` to use Windows Node from WSL.
The examples compare four preimage lengths from the checked-in vectors,
three ML-DSA-65 invocation forms and two threshold forms for each of 55
valid M/N pairs. Two more examples compare the full 60-byte single-key
and threshold scripts with the SDK and protocol vectors, then recover the
exact account IDs through the model recognizer.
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
