# SmartAccount Witness-First documentation

[中文](INDEX.zh-CN.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md) · [Parameters](../protocol/profile.json) · [Native ABI](../protocol/smartaccount-native.abi.json)

Protocol/ABI **1** · Record schema **1** · Signing domains **4** (`DsaTx`, `DsaAdmin`, `DsaGuardian`, `DsaMsg`) · Built-in M-of-N threshold changes (Policy delay and window, each `40,320` blocks at 15 s or `201,600` at 3 s). `protocol/NEO_SmartAccount_Protocol.md` is the canonical normative specification.

## Start by role

| Reader | English | 中文 |
| --- | --- | --- |
| User, presenter or wallet operator | [Guide](GUIDE.md) · [One address across key changes](SA-WALLET-EXPERIENCE.md) | [使用指南](GUIDE.zh-CN.md) · [同址换钥时序图](SA-WALLET-EXPERIENCE.zh-CN.md) |
| SDK and application developer | [SDK](SDK.md) | [SDK](SDK.zh-CN.md) |
| Architect / Layer-2 extension boundary | [Architecture](ARCHITECTURE.md) · [Policy extension boundary](SA-MODULE-PROTOCOL.md) · [Security](SECURITY.md) | [架构](ARCHITECTURE.zh-CN.md) · [扩展策略边界](SA-MODULE-PROTOCOL.zh-CN.md) · [安全](SECURITY.zh-CN.md) |
| Node or local validation operator | [Operations](OPERATIONS.md) | [运行与验证](OPERATIONS.zh-CN.md) |
| Cryptography and pricing reviewer | [Post-quantum design](SA-POST-QUANTUM.md) | [抗量子设计](SA-POST-QUANTUM.zh-CN.md) |
| Rollout planner or reviewer of open decisions | [Post-quantum roadmap](SA-PQ-ROADMAP.md) | [抗量子路线图](SA-PQ-ROADMAP.zh-CN.md) |

## SmartAccount and post-quantum signatures in one account

The [Chinese whitepaper](Neo-SmartAccount-PQ-Whitepaper-zh-CN.pdf) (19 pages), [editable presentation](Neo-SmartAccount-PQ-Protocol-Design-zh-CN.pptx) (20 slides) and [speaker notes](Neo-SmartAccount-PQ-Protocol-Design-zh-CN.script.md) trace four transactions at one address. They connect the 60-byte verification script to key registration, fee sponsorship, rotation, quorum policy and recovery.

## Whitepapers and presentations by protocol

SmartAccount covers account identity, thresholds, delegated sessions and recovery. The post-quantum signature protocol covers the scheme registry, registered keys and signing devices for post-quantum accounts. Each has its own activation conditions.

| Protocol | English | 中文 |
| --- | --- | --- |
| **SmartAccount** · 27 slides · 34 PDF pages | [PDF](Neo-SmartAccount-Whitepaper-en-US.pdf) · [PPTX](Neo-SmartAccount-Protocol-Design-en-US.pptx) · [Script](Neo-SmartAccount-Protocol-Design-en-US.script.md) | [PDF](Neo-SmartAccount-Whitepaper-zh-CN.pdf) · [PPTX](Neo-SmartAccount-Protocol-Design-zh-CN.pptx) · [讲稿](Neo-SmartAccount-Protocol-Design-zh-CN.script.md) |
| **Post-quantum signatures** · 22 slides · 24 PDF pages | [PDF](Neo-Post-Quantum-Whitepaper-en-US.pdf) · [PPTX](Neo-Post-Quantum-Protocol-Design-en-US.pptx) · [Script](Neo-Post-Quantum-Protocol-Design-en-US.script.md) | [PDF](Neo-Post-Quantum-Whitepaper-zh-CN.pdf) · [PPTX](Neo-Post-Quantum-Protocol-Design-zh-CN.pptx) · [讲稿](Neo-Post-Quantum-Protocol-Design-zh-CN.script.md) |

Both protocols show account authorization on **slide 3** and **PDF page 4**. See SmartAccount chapter 13 (pages 27–28, slides 26–27) for the [local Paymaster draft](../protocol/neps/nep-smartaccount-paymaster.md). The [upstream proposal](https://github.com/neo-project/proposals/pull/263) may differ. Page 9 of the signature paper and slide 8 explain why changing the payer or a plan ID in the script requires a fresh signature.

Build separately with `python scripts/build_materials.py --protocol smartaccount` or `--protocol pq`. Run `python scripts/build_materials.py --check` to verify both families.

## Evidence and adjacent standards

- [Consistency audit in Chinese](SA-CONSISTENCY-AUDIT.zh-CN.md) records the cross-checks and the boundaries of this release snapshot.
- [Stable account identity](engineering/SMARTACCOUNT-STABLE-ADDRESS.zh-CN.md) covers registration, rotation and mnemonic discovery (Chinese).
- [Verification and gates](engineering/VERIFICATION-AND-GATES.md) records the publication baseline of 1,605 C# tests, 70 JS SDK unit tests, 345 frontend unit tests, loopback RPC checks and Playwright suites. The [formal verification report](SA-FORMAL-VERIFICATION.zh-CN.md) distinguishes 102 protocol proofs, 11 compiled arithmetic proofs, 65 core model mutation checks, 117 SDK size checks, 2 complete script comparisons and 6 session encoding examples. The [release ledger](SA-NATIVE-OPEN-BOUNDARIES.json) lists 8 open gates.
- The [implementation review](engineering/IMPLEMENTATION-CONFORMANCE.zh-CN.md) records the later 1,609-test integration run, the core source inputs and the outstanding build mismatch in CI.
- [Nine draft NEPs](../protocol/neps/README.md) · [#245](https://github.com/neo-project/proposals/issues/245)

  [Post-quantum signature registry](../protocol/neps/nep-pq-native-witness.md) · [SmartAccount verification script](../protocol/neps/nep-smartaccount-verification-script.md) · [Native account service](../protocol/neps/nep-smartaccount.md) · [Key derivation](../protocol/neps/nep-pq-key-derivation.md) · [Private key encryption](../protocol/neps/nep-pq-keystore.md) · [NEP-6 wallets](../protocol/neps/nep-pq-wallet.md) · [Client interoperability](../protocol/neps/nep-smartaccount-client-interop.md) · [Hardware signer](../protocol/neps/nep-pq-hardware-signer.md)
- [SmartAccount Fee Sponsorship (Paymaster)](../protocol/neps/nep-smartaccount-paymaster.md) · [Application actions, openings and migration](engineering/PAYMASTER-SCOPES.md) · [Discussion #262](https://github.com/neo-project/proposals/issues/262) · [Draft PR #263](https://github.com/neo-project/proposals/pull/263) · [Verification report in Chinese](engineering/PAYMASTER-VERIFICATION.zh-CN.md)
- [Specification entry](SA-SPEC.md) · [Wallet experience](SA-WALLET-EXPERIENCE.md) · [Witness diagnostics](SA-WITNESS-DIAGNOSTICS.md) · [Indexer discovery](SA-INDEXER-DISCOVERY.md).
- [External Morpheus registry](engineering/MORPHEUS-REGISTRY.md) is independent service metadata, not SmartAccount activation evidence.

## Maintenance and review

[Changelog](../CHANGELOG.md) · [Design decisions (中文)](SA-DESIGN-REVIEW.zh-CN.md) · [Benchmarks (中文)](SA-ITERATION.zh-CN.md) · [Neo Express replay (中文)](engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md) · [Formal checks](../formal/README.md)
