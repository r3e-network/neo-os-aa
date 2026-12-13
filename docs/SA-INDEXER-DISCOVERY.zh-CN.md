# 智能账户索引器与状态发现（Witness-First，非共识）

[English](SA-INDEXER-DISCOVERY.md) · [索引](INDEX.zh-CN.md) · [协议规范正文](../protocol/NEO_SmartAccount_Protocol.md)

本文件收录索引器状态重建与客户端记账原则，不属于共识规则。

## 索引器重建原则

索引器应通过只读 ABI 调用 `getAccount(accountId)`、`getRecovery(accountId)`、`getSessionKey(accountId, sessionKeyHash)`、`getAccountAddress(accountId)` 以及 `getKey(keyHash)` / `getProtocolInfo()` 重建账户状态，不从单个事件猜测当前授权。

针对换钥、门限、会话与社交恢复发现场景，索引器可监听全部 13 个原生事件（`KeyRegistered`、`AccountCreated`、`CustodyRotated`、`ThresholdProposed`、`ThresholdApplied`、`ThresholdCancelled`、`SessionKeyGranted`、`SessionKeyRevoked`、`AllSessionsRevoked`、`GuardiansUpdated`、`RecoveryInitiated`、`RecoveryFinalized`、`RecoveryCancelled`）构建候选提示；但任何钱包或后端在使用该提示前必须回查 `getAccount(accountId)` 与 `getKey(keyHash)` 实时比对链上存储，绝不单信事件历史。

## 客户端记账原则

客户端只根据终局区块内实际执行的业务事件与余额变更入账，不将内存池接收、`FAULT` 回执或未经验证的事件作为终局转账证明。
