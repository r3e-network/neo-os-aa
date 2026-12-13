# SmartAccount witness diagnostics (Witness-First, non-consensus)

[中文](SA-WITNESS-DIAGNOSTICS.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

This document defines wallet pre-flight and witness diagnostic messaging rules; it introduces zero consensus rules or on-chain error codes.

## Witness diagnostic rules

Wallets MAY present structured budget or eligibility diagnostics only when the full `Transaction` container and target block height are known and the client has verified live chain parameters via `getProtocolInfo()` (the 10-tuple carrying `pqWitnessHeight`, `schemeStatuses`, and live `storagePrice`) and `getSchemeInfo(schemeId)`:
- **Track A (39 B stateless unified template):** Check `height >= pqWitnessHeight`, canonical 3-item `InvocationScript` byte length (`parseNativeUnifiedInvocation`: `01/02` = `102 B`, `04` = `5,268 B`, `07` = `7,894 B`, ceiling `67,072 B`), scheme status in `{Active, Retiring}` at target height, and fee coverage via `estimateUnifiedWitnessFee` (`verificationCpuUnits` + `7,242` Huyao femto-units).
- **Track B (60 B SmartAccount proxy):** Check canonical single-push `proofBlob` (`parseSmartAccountInvocation`: `0x00` single-key, `0x01` bootstrap, `0x02` bitmask threshold, `0x03` scoped session key) and confirm remaining verification budget (`NetworkFee - byte/attribute fees`) covers `estimateProxyWitnessFee` (`System.Contract.Call` + `BaseCpuUnits` + `verificationCpuUnits` + `17,381` Huyao femto-units, bounded by `MaxVerificationGas = 1.5 GAS`).

Whenever a node rejects a transaction without matching same-height `getProtocolInfo()` / `getSchemeInfo(schemeId)` evidence, wallets MUST preserve the raw RPC rejection message as `"Rejected by node (specific cause unverified)"` and MUST NEVER auto-downgrade or re-sign under an alternate cryptographic scheme.
