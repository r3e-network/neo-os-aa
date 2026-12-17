# Paymaster sponsorship rules

`HF_Iara` introduces the signature registry, SmartAccount and [Paymaster](../../protocol/neps/nep-smartaccount-paymaster.md) at one configured height H. Four of the 27 native methods manage or query fee plans. All validators use the same activation height and implementation. Omitting the height keeps the historical rules.

Authorization reads the committed parent state. When the account service first deploys at H, the earliest opening or plan approval is H + 1. The new plan can first sponsor an eligible transaction at H + 2. Its own start and end heights, budget, fee limits and remaining uses still apply. For an opening, check the exact account and signature scheme in the `AccountCreated` event against the signed request.

## What the sponsor authorizes

A sponsor signs one plan for an application action or an account operation. An existing user can call an application without opening a new account, adopting a particular signature scheme or holding GAS. Each user signs the actual transaction. All restrictions apply together. A list entry alone never buys permission to run arbitrary code.

| Use | Mode byte | Additional terms after the common 29 bytes | Successful result |
| --- | --- | --- | --- |
| Public opening | 00 | None | New active post-quantum account (03, 04, 08 or 09) |
| Invited opening | 80 | Sorted new proxy addresses | Listed proxy opens |
| Opening with optional migration | 01 | Token and inclusive amount range | Opening alone or successful migration |
| Migration from a named source to an invited proxy | C2 | Token, amount range, source address, new proxy addresses | Opening and specified transfer both succeed |
| Public application action | 03 | Deployed target, version, method, optional fixed argument | The approved method returns Boolean true |
| Invited application action | 83 | Same application fields, then signer addresses | A listed signer completes that action |

The base modes are 0 through 3. Mode 2 always requires migration. Bit 6 selects a single source and is valid only for mode 2. Bit 7 requires an address list. All other bits are reserved. Omission of bit 7 explicitly makes the plan public within the other conditions. A wallet should require a deliberate choice before submitting a public plan. Show the actual user, full target and revision, method, fixed data, source, token limits, expiry, total fee, sponsor and remaining budget. Changing the signed plan requires new consent.

## Encoding and integration

Use the standard plan installation call with an empty expected ID for creation or the current ID for replacement. A successful call returns the new plan ID. Requests commit to it in the signed script. Counters, expiry, replacement and revocation retain the [plan lifecycle](PAYMASTER-PLAN-API.md).

* The base fields, token fields and amount bounds follow the existing wire order. After byte 112, bit 6 adds a nonzero source script hash of 20 bytes.
* Mode 3 replaces all token fields with `target20 || LE32(deploymentId) || LE16(updateCounter) || LE32(perUser) || methodLength8 || method || dataLength8 || data`. The target must be deployed with a positive ID. The public method is 1 to 32 ASCII bytes matching `[A-Za-z][A-Za-z0-9_]*`. Data is 0 to 64 bytes. Zero selects one argument. Otherwise the exact bytes are the second argument. Check the deployment and ABI at installation, in the committed parent and immediately before executing the transaction. Replacement or update requires a new plan.
* If bit 7 is set, append 1 to 64 distinct nonzero script hashes in strictly increasing lexicographic wire-byte order. Each occupies 20 bytes. There is no count or padding. Opening eligibility uses the new proxy address, never its account ID. Mode 3 uses signer 1's script hash. The usage query takes the opening ID in modes 0–2 and the signer hash in mode 3. Openings are single-use. For applications, perUser is 1 through the plan count inclusive. Store the current plan ID and the cumulative LE32 successful count for that signer in the same usage slot. The Boolean query indicates at least one use. Within a block, each debit checks both the remaining plan allowance and the updated count for that signer. A replacement starts fresh.
* A mode 3 transaction has exactly two signers. Slot 0 is fee-only. Slot 1 signs with CalledByEntry using a standard signature, multisignature or a registered SmartAccount owner or quorum. The same signer forms apply to a migration source. Applications take `(Hash160)` or `(Hash160, ByteArray)` and return Boolean. The script pushes and drops the plan ID, optionally pushes the fixed bytes, pushes signer 1's hash, packs the arguments, invokes the named method with flags 0x0B and ends in ASSERT. Each push is minimal. No user-supplied code or extra calls are accepted.

For example, a sponsor can pay for a contract's `claim(user, campaign)` with campaign bytes `07 01`. A different campaign, a different signer outside the list, a new contract revision, a failed claim or a use above the signing address’s allowance is ineligible. To pay only for a transfer, select mode 2. A plan in mode 1 deliberately covers an opening without a transfer.

## Execution boundary

The transaction grammar controls the entry script. The candidate trial also checks actual execution of the application or migration target, including initialization. The application receives state and notification flags without AllowCall. Migration keeps the original transfer script. Both reject external calls, tokenized calls, dynamically loaded scripts, callbacks and reentry. Internal branches and functions of the same deployed script are allowed. An attempted forbidden instruction fails the trial even if a contract would handle an error. A true result must be a NeoVM Boolean. Migration retains the opening, amount and event checks.

The target cannot select a native service through `System.Contract.CallNative`. N3 resolves it by the current script hash. The trial rejects a direct attempt by a deployed contract before dispatch while preserving the native stubs for the template's bootstrap and native token transfer. This rule applies only to a sponsored trial. Ordinary application execution keeps the existing VM checks.

A malformed plan (0x5C) or usage marker (0x5D) that fails the fee record checks makes the fee proof return false and the quote unavailable. No plan or allowance is created, repaired or consumed. Direct plan reads, administration and settlement retain strict failure handling. In particular a malformed record must never be treated as a vacant slot. The verifier has a Boolean ABI. Diagnostic reads retain `SA_FEE_PLAN_INVALID`. The match path distinguishes a truncated header from invalid terms, counters and usage markers by their fee-specific exception types. A store failure with the same text still propagates. No decision depends on the diagnostic string.

Eligibility and fee quotes are provisional. Validators replay the whole ordered candidate on an isolated snapshot. A failure discards the candidate, including its fee debits and usage marks. An accepted block records each fee once. Ordinary transactions keep ordinary fault accounting. Wallets must never fall back to self-payment without consent.

A bounded list needs no new per-beneficiary storage beyond the existing usage marker. Its scan is linear in at most 64 addresses. The execution check runs during the existing trial. No arbitrary policy contract, history scan or second execution is added to the quote path. Pricing and production throughput still require measurement. The sponsor trusts the chosen method's business meaning and the token's accounting. A true result alone cannot prove delivery of an off-chain service. A public plan limits addresses, not people. A contract that needs downstream calls is ineligible under this profile.

## Resource limits

The verified pool shares the existing proxy quota across a sponsor's payments and fee witnesses. With the current limit of 16, an otherwise valid seventeenth request waits until a slot becomes available. Pool eviction and revalidation can change the result. This is local admission policy. Validators cannot use a local pool count to decide whether a block is valid.

A sponsored admission runs an isolated single-transaction trial. A candidate trial runs the ordered block once, pausing the same VM before the last assertion to inspect the result. The child snapshot isolates each transaction's writes. Revalidation, consensus checks and persistence perform separate work. Before setting a network limit, measure these stages separately for ordinary, mixed and fully sponsored blocks, including a failure at the end of a block and plans spread over several sponsors.

Each distinct sponsor and subject pair can retain a usage slot after expiry. The stored plan ID prevents stale usage from charging a new plan. The next success for that pair overwrites its slot. Revocation does not scan past subjects. Any cleanup rule needs a bounded workload and a retention policy agreed by validators.

## Verification

Use [the native and Neo Express setup](../../tests/localchain/PAYMASTER.md) with the Iara overlay. Use the same binary for omitted, genesis and delayed activation tests. The four-validator trials use separate disposable networks. Compare the [application claims](iara/NEO-EXPRESS-PAYMASTER-APPLICATION.json) against the signing address limits and the [targeted migration](iara/NEO-EXPRESS-PAYMASTER-TARGETED.json) against the source and recipient lists. Keep the reviewed plan, network and activation height together when interpreting receipts.
