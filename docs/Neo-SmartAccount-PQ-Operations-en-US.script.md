# Neo N3 Accounts in the Post-Quantum Era

Operations Guide speaker notes

Lin is an example user. App sponsorship and account migration come from separate local trials with four nodes each. Fees are examples only.

## 1  Neo N3 Accounts in the Post-Quantum Era

Lin wants to join a campaign. Can she keep her account? Yes, if the plan covers her address and the action. She can sign without opening an account or buying GAS first.

Lin also wants to move her last 1 GAS to a new address. We will use two local trials with four nodes to practice explaining fees, limits and outcomes.

**Sources**

- docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md
- Cover artwork from scripts/templates/account-lattice.png

## 2  Does Lin need a new address?

Ask Lin whether she wants to use an app or move 1 GAS from a traditional account into a new SmartAccount. The app can accept her existing address. Migration needs a new one, which she can keep when changing keys.

A signature lets the network check that someone with permission approved a transaction. A post-quantum signature aims to make that approval hard to forge even with future quantum computers. Both the wallet and network must support it.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §§1.1, 2, 4.1
- protocol/neps/nep-smartaccount-client-interop.md §3
- docs/engineering/PAYMASTER-SCOPES.md § What the sponsor authorizes

## 3  Who approves the opening and the transfer?

Ask Lin to read each approval in her own wallet. Her new account approves the opening. Her old account approves the transfer. A fee sponsor only pays eligible charges.

If the payer or amount looks wrong, ask Lin to stop before signing. Opening an account without moving funds requires no approval from the old account.

**Sources**

- protocol/neps/nep-smartaccount-paymaster.md § Transaction and witness
- protocol/NEO_SmartAccount_Protocol.md §§4.2, 4.6

## 4  Who pays if the transaction fails?

A regular transaction still costs the payer a fee if it enters a block and execution fails. Check the final result before interpreting a wallet error.

A Paymaster plan may cover a specific app action or a new account with an optional or required transfer. The sponsor approves the plan once. Users sign each transaction. Failed requests cost no fee and use no slots.

**Sources**

- docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 开户与迁入对照
- protocol/neps/nep-smartaccount-paymaster.md § Admission and settlement
- docs/engineering/NEO-EXPRESS-SPONSORSHIP.json observations[2]

## 5  Can Lin use an app with her existing account?

Choose who can participate. The campaign can be public or list up to 64 addresses. People can keep their existing accounts and sign in the usual way. A shared account still needs the required approvals.

Check the app version, claim action and campaign ID. If the app changes, stop using the old quote and confirm a new plan. Separate node tests rejected calls to other contracts and scripts loaded during execution.

In this trial, A and B shared three slots, with two uses per address. A quote does not reserve a slot. The sponsor still needs a sufficient balance.

**Sources**

- docs/engineering/PAYMASTER-SCOPES.md §§ What the sponsor authorizes, Execution boundary
- docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 应用代付与定向迁入
- protocol/neps/nep-smartaccount-paymaster.md §§ Application action, Address list and usage

## 6  The sponsor paid only when the transfer succeeded

Switch to a separate opening plan. It also began with 18 GAS, but had only two slots and one use per new account. An earlier opening used one slot and 6 GAS. Lin can open with zero GAS in the new account.

Her old address holds 1 GAS. The request to transfer 2 GAS failed, leaving both balances, the budget and slots unchanged. No account opened. Lin signed again for 1 GAS and received it all. The sponsor paid a 5 GAS system fee and a 1 GAS network fee.

Some plans let Lin open an account without a transfer. A plan requiring migration also checks the source, asset, amount and destination. Ask her to sign again if the amount changes.

**Sources**

- docs/engineering/NEO-EXPRESS-PAYMASTER.json observations[0..2]
- docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 初版开户与迁入的四节点存档
- tests/localchain/neo-express-paymaster.active.cjs · terms
- docs/engineering/PAYMASTER-SCOPES.md § What the sponsor authorizes

## 7  How to handle a missing transfer

Try this reply. “Please hold off on sending again. Which network did you use, and what is the transaction ID? I can help check whether it went through.”

If the result is unclear, record the submission time and wallet status for technical support. Confirm rejection or expiry before suggesting another attempt. Escalate if a receipt and the balance disagree.

**Sources**

- docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 开户与迁入对照
- protocol/neps/nep-smartaccount-paymaster.md § Admission and settlement
- docs/engineering/NEO-EXPRESS-SPONSORSHIP.json observations

## 8  Can B still claim after A hits the limit?

Return to the app plan on slide 5. Check the list and the campaign ID. C was outside the list and A once submitted a different campaign ID. Neither request incurred a fee. The table starts when A first used the correct campaign ID.

After the first claim, the status says A has used the plan. That only confirms a prior success. A still had one use left. The second successful claim reached the limit.

Try this reply. “Your address has used the plan twice. The third request cost nothing. The remaining slot is still available to another eligible address.” B later used it. Always show the fee and get consent before switching to self-payment.

**Sources**

- docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json observations[1..6]
- docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 应用代付与定向迁入
- docs/engineering/PAYMASTER-SCOPES.md § Encoding and integration

## 9  Does Lin need to notify payers after a key change?

Distinguish a key change from moving funds into a new account. In a separate four-node test, an account sent 1 GAS, replaced its key using the same signature method and sent another 1 GAS from the same address.

A shared account may still need several people to approve a payment. Check current permissions after changing keys. Review any service that needs renewed access.

**Sources**

- docs/engineering/NEO-EXPRESS-PQ-ROTATION.json results[0..2]
- protocol/NEO_SmartAccount_Protocol.md §5.1
- protocol/neps/nep-smartaccount-client-interop.md §3

## 10  How can support help if Lin loses her phone?

Ask whether Lin has a backup. Never ask her to send it. She should restore it privately in a trusted wallet and check that the key still has permission. An old backup can point to a retired key.

If Lin set up guardians, the required number must approve a recovery request. After the waiting period someone must complete it within the allowed window. Support cannot guarantee recovery.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §§4.5, 5.1
- protocol/neps/nep-smartaccount-client-interop.md §3
- protocol/neps/nep-pq-wallet.md

## 11  What must the team verify before launch?

Ask each team to confirm the network, funding and support process. Rehearse two cases. A user hits an individual limit while the plan has a slot left. A transfer fails after the user signs.

If the app changes or the sponsor revokes a plan, stop using the old quote. Verify the payer and fee again. Hold the announcement if the network has yet to enable the service.

**Sources**

- protocol/neps/nep-smartaccount-paymaster.md §§ Activation, Admission and settlement
- docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md § 执行边界
- docs/engineering/PAYMASTER-SCOPES.md § Verification
- docs/engineering/PAYMASTER-NODE.md
