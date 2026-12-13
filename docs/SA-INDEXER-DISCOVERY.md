# SmartAccount indexer and state discovery (Witness-First, non-consensus)

[中文](SA-INDEXER-DISCOVERY.zh-CN.md) · [Index](INDEX.md) · [Normative protocol spec](../protocol/NEO_SmartAccount_Protocol.md)

This document defines indexer state-reconstruction and client accounting rules outside consensus validation.

## Indexer state reconstruction

Indexers SHOULD reconstruct authoritative account state via read-only ABI calls `getAccount(accountId)`, `getRecovery(accountId)`, `getSessionKey(accountId, sessionKeyHash)`, `getAccountAddress(accountId)`, `getKey(keyHash)`, and `getProtocolInfo()`, rather than inferring current authority from isolated historical events.

For custody rotation, M-of-N threshold transitions, AI-agent session keys, and social recovery discovery, indexers MAY subscribe to all 13 native events (`KeyRegistered`, `AccountCreated`, `CustodyRotated`, `ThresholdProposed`, `ThresholdApplied`, `ThresholdCancelled`, `SessionKeyGranted`, `SessionKeyRevoked`, `AllSessionsRevoked`, `GuardiansUpdated`, `RecoveryInitiated`, `RecoveryFinalized`, `RecoveryCancelled`) as candidate hints; however, every wallet or backend MUST cross-check live on-chain storage via `getAccount(accountId)` and `getKey(keyHash)` before trusting any event-derived state.

## Client accounting principles

Clients MUST credit asset balances and account mutations strictly from finalized blocks (`VMState == HALT`) and actual NEP-17/NEP-11 balance state, never treating mempool admission, `FAULT` execution receipts, or unverified notifications as finalized settlement proof.
