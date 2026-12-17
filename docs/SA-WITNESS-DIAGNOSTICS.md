# SmartAccount witness diagnostics (Witness-First, non-consensus)

[中文](SA-WITNESS-DIAGNOSTICS.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

This document defines wallet pre-flight and witness diagnostic messaging rules; it introduces zero consensus rules or on-chain error codes.

## Witness diagnostic rules

Check `getversion`, `getblockhash(0)` and `getcontractstate` before calling `getProtocolInfo()`. The v1 result has nine fields. Read `schemeStatuses` (7 to 255 pairs) at index 6, `storagePrice` at index 7 and `baseCpuUnits` at index 8. Refresh the price for every quote. If discovery fails or a gateway reports `activationHeight = -1`, stop account operations.
- **60 B SmartAccount proxy** Check canonical single-push `proofBlob` (`parseSmartAccountInvocation`: `0x00` single-key, `0x01` bootstrap, `0x02` bitmask threshold, `0x03` scoped session key) and confirm remaining verification budget (`NetworkFee - byte/attribute fees`) covers `estimateProxyWitnessFee` (`System.Contract.Call` + `BaseCpuUnits` + `verificationCpuUnits` + `17,381` Huyao femto-units, bounded by `MaxVerificationGas = 30 GAS` (`3,000,000,000` datoshi)).

Whenever a node rejects a transaction without matching same-height `getProtocolInfo()` / `getSchemeInfo(schemeId)` evidence, wallets MUST preserve the raw RPC rejection message as `"Rejected by node (specific cause unverified)"` and MUST NEVER auto-downgrade or re-sign under an alternate cryptographic scheme.
