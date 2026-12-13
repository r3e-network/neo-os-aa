# SmartAccount Witness-First documentation

[中文](INDEX.zh-CN.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md) · [Parameters](../protocol/profile.json) · [Native ABI](../protocol/smartaccount-native.abi.json)

Protocol/ABI **1** · Record schema **1** · Signing domains **5** (`Dnative`, `DsaTx`, `DsaAdmin`, `DsaGuardian`, `DsaMsg`) · Built-in M-of-N threshold changes (Policy delay and window, each `40,320` blocks at 15 s or `201,600` at 3 s). `protocol/NEO_SmartAccount_Protocol.md` is the canonical normative specification.

## Start by role

| Reader | English | 中文 |
| --- | --- | --- |
| User, presenter or wallet operator | [Guide](GUIDE.md) · [One address across key changes](SA-WALLET-EXPERIENCE.md) | [使用指南](GUIDE.zh-CN.md) · [同址换钥时序图](SA-WALLET-EXPERIENCE.zh-CN.md) |
| SDK and application developer | [SDK](SDK.md) | [SDK](SDK.zh-CN.md) |
| Architect / Layer-2 extension boundary | [Architecture](ARCHITECTURE.md) · [Policy extension boundary](SA-MODULE-PROTOCOL.md) · [Security](SECURITY.md) | [架构](ARCHITECTURE.zh-CN.md) · [扩展策略边界](SA-MODULE-PROTOCOL.zh-CN.md) · [安全](SECURITY.zh-CN.md) |
| Node or local validation operator | [Operations](OPERATIONS.md) | [运行与验证](OPERATIONS.zh-CN.md) |
| Cryptography and pricing reviewer | [Post-quantum design](SA-POST-QUANTUM.md) | [抗量子设计](SA-POST-QUANTUM.zh-CN.md) |
| Rollout planner or reviewer of open decisions | [Post-quantum roadmap](SA-PQ-ROADMAP.md) | [抗量子路线图](SA-PQ-ROADMAP.zh-CN.md) |

## Whitepapers and presentations by protocol

SmartAccount covers account identity, thresholds, delegated sessions and recovery. The post-quantum signature protocol covers the scheme registry, native witnesses and signing devices for Track A accounts. Each has its own activation conditions.

| Protocol | English | 中文 |
| --- | --- | --- |
| **SmartAccount** · 24 slides | [PDF](Neo-SmartAccount-Whitepaper-en-US.pdf) · [PPTX](Neo-SmartAccount-Protocol-Design-en-US.pptx) · [Script](Neo-SmartAccount-Protocol-Design-en-US.script.md) | [PDF](Neo-SmartAccount-Whitepaper-zh-CN.pdf) · [PPTX](Neo-SmartAccount-Protocol-Design-zh-CN.pptx) · [讲稿](Neo-SmartAccount-Protocol-Design-zh-CN.script.md) |
| **Post-quantum signatures** · 21 slides | [PDF](Neo-Post-Quantum-Whitepaper-en-US.pdf) · [PPTX](Neo-Post-Quantum-Protocol-Design-en-US.pptx) · [Script](Neo-Post-Quantum-Protocol-Design-en-US.script.md) | [PDF](Neo-Post-Quantum-Whitepaper-zh-CN.pdf) · [PPTX](Neo-Post-Quantum-Protocol-Design-zh-CN.pptx) · [讲稿](Neo-Post-Quantum-Protocol-Design-zh-CN.script.md) |

Build separately with `python scripts/build_materials.py --protocol smartaccount` or `--protocol pq`. Run `python scripts/build_materials.py --check` to verify both families.

## Evidence and adjacent standards

- [Consistency audit in Chinese](SA-CONSISTENCY-AUDIT.zh-CN.md) records the cross-checks and the boundaries of this release snapshot.
- [Stable account identity](engineering/SMARTACCOUNT-STABLE-ADDRESS.zh-CN.md) covers registration, rotation and mnemonic discovery (Chinese).
- [Verification and gates](engineering/VERIFICATION-AND-GATES.md) summarizes the Witness-First verification lanes (1,576 C# tests, 44 JS SDK unit tests, [Rocq 9.0.1 joint proofs](SA-FORMAL-VERIFICATION.zh-CN.md) with 76 protocol proofs, 11 compiled arithmetic proofs, 52 rejected core model mutations, 119 SDK size checks and 6 session encoding examples, loopback RPC transport, Playwright browser suites) and distinguishes them from the 8 open release gates in [open-boundaries ledger](SA-NATIVE-OPEN-BOUNDARIES.json).
- [Eight draft NEPs](../protocol/neps/README.md) · [#245](https://github.com/neo-project/proposals/issues/245)

  [Ordinary verification script](../protocol/neps/nep-pq-native-witness.md) · [SmartAccount verification script](../protocol/neps/nep-smartaccount-verification-script.md) · [Native account service](../protocol/neps/nep-smartaccount.md) · [Key derivation](../protocol/neps/nep-pq-key-derivation.md) · [Private key encryption](../protocol/neps/nep-pq-keystore.md) · [NEP-6 wallets](../protocol/neps/nep-pq-wallet.md) · [Client interoperability](../protocol/neps/nep-smartaccount-client-interop.md) · [Hardware signer](../protocol/neps/nep-pq-hardware-signer.md)
- [Specification entry](SA-SPEC.md) · [Wallet experience](SA-WALLET-EXPERIENCE.md) · [Witness diagnostics](SA-WITNESS-DIAGNOSTICS.md) · [Indexer discovery](SA-INDEXER-DISCOVERY.md).
- [External Morpheus registry](engineering/MORPHEUS-REGISTRY.md) is independent service metadata, not SmartAccount activation evidence.

## Maintenance and review

[Changelog](../CHANGELOG.md) · [Design decisions (中文)](SA-DESIGN-REVIEW.zh-CN.md) · [Benchmarks (中文)](SA-ITERATION.zh-CN.md) · [Neo Express replay (中文)](engineering/NEO-EXPRESS-VERIFICATION.zh-CN.md) · [Formal checks](../formal/README.md)
