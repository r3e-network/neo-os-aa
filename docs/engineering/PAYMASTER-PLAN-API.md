# Paymaster plans in the experimental native build

A sponsor can cover a user's calls to a specified application, or pay for account opening with or without asset migration. An application user can keep an existing address and signing method. The sponsor authorizes a plan once. Users sign each transaction. The sponsor's GAS stays spendable until settlement.

The [local sponsorship rules](PAYMASTER-SCOPES.md) extend the [fee sponsorship draft](../../protocol/neps/nep-smartaccount-paymaster.md). Use an isolated network with the matching overlay, `-p:EnablePaymaster=true` and a separately configured `HF_Paymaster`. The [v1 ABI](../../protocol/smartaccount-native.abi.json) contains none of the four methods below. Management requires the extension in the committed parent. Installation in block H permits the first management transaction in H + 1. A plan created then can first sponsor a transaction in H + 2, subject to its start height. Coordinate upgrades of earlier experimental nodes before use.

## Extension interface

These signatures belong to the [experimental native service](../../contracts/native/SmartAccount/SmartAccount.FeePlans.cs). Check the active manifest on the selected network.

| Paymaster method and arguments | Flags | Result |
| --- | --- | --- |
| **setFeePlan(sponsorId, expectedId, terms)** | All | New 32-byte plan ID |
| **revokeFeePlan(sponsorId, expectedId)** | All | Void |
| **getFeePlan(sponsorId)** | ReadStates | `[id, terms, epoch, rosterGen, remainingFee, remainingCount]` or `[]` |
| **hasUsedFeePlan(sponsorId, planId, accountId)** | ReadStates | True if this plan has paid for the subject at least once. False for an absent or different plan. |

The sponsor ID and the last argument of the usage query are nonzero Hash160 values. Other inputs are byte arrays. For applications, query the user's signer script hash. For openings, query the account ID even though an invitation list contains the new proxy's script hash. With a multi-use application plan, true does **not** mean the signer has exhausted the allowance. The Boolean result gives no remaining count.

A management transaction uses version 0, no attributes and exactly one direct `System.Contract.Call` with `All` and standard Neo script encoding. The sponsor signs with `CalledByEntry`. The native service checks the current single key or quorum again at execution. Session and fee witnesses cannot manage plans.

Pass empty bytes for `expectedId` on creation and the current ID on replacement or revocation. Stale IDs and invalid management inputs fault without updating state. Expired plans and plans with stale owner counters are absent. A future plan is queryable and revocable. An exhausted plan remains queryable until expiry, revocation or replacement. Each sponsor has at most one current plan. Replacement starts with a fresh budget, count, usage history and ID. The ID is SHA-256 of the 106-byte preimage in the draft, including network, core, sponsor, authority counters and management transaction hash.

## Terms

All plans begin with 29 bytes. These encode the mode byte, inclusive start and end heights, fee cap, budget and total successful transaction count. The low two bits encode the base mode. Only bits 6 and 7 may add restrictions. Reject reserved bits, invalid combinations and trailing data.

| Base mode | Fields after the common prefix | Limit per beneficiary |
| --- | --- | --- |
| 3, application | Target, deployment ID, update counter, per-address limit, method and optional fixed data | `1 <= perUser <= count` |
| 0, opening | None | One opening per account ID |
| 1, opening with optional migration | Token and inclusive amount bounds | One opening per account ID |
| 2, opening with required migration | Same token and bounds as mode 1 | One opening per account ID |

Mode 3 uses `target20 ‖ LE32(deploymentId) ‖ LE16(updateCounter) ‖ LE32(perUser) ‖ methodLength8 ‖ method ‖ dataLength8 ‖ data`. Before any address list, the terms occupy 61 bytes plus the method and data lengths. Pin a deployed non-native contract with a positive ID. Check the deployment, revision and ABI at installation, in the parent and immediately before execution. A new revision requires a new plan. The public method name is 1 to 32 ASCII bytes matching `[A-Za-z][A-Za-z0-9_]*`. With zero data bytes the method takes one Hash160. With 1 to 64 fixed bytes it takes a Hash160 and a ByteArray. Both return Boolean.

Modes 1 and 2 occupy 113 bytes before restrictions. Only mode 2 accepts `0x40`, which appends one nonzero 20-byte source hash. Any mode can add `0x80` to append 1 to 64 distinct nonzero 20-byte beneficiary script hashes in strictly increasing wire-byte order, without a count or padding. For openings use proxy addresses. For applications use signer addresses. Without this flag the plan is public within its other limits. Confirm public access explicitly.

## Examples

A mode 3 plan with ten calls in total and `perUser = 2` can cover two calls by Lin, each separately signed. After the first accepted call, the usage query returns true and nine calls remain across the plan. Lin may still qualify once more. A third call by Lin fails even with budget left. Two calls from the same signer in one block must fit both the individual and total limits in execution order.

For a mode 0 opening plan at height 1,000,000, call **setFeePlan** with the sponsor ID, empty expected ID and the following 29 bytes.

```text
0041420f00e0c810000046c32300000000005847f80d00000064000000
```

The plan query returns the ID, identical terms, owner counters, 60,000,000,000 datoshi and 100 openings. A successful debit of 400,000,000 datoshi in block 1,000,001 leaves 59,600,000,000 and 99.

## Experimental storage and internal helpers

The prefixes below are local to the experiment.

| Key after native contract ID | Value |
| --- | --- |
| `5C ‖ sponsorId20` | `planId32 ‖ BE64(epoch) ‖ BE64(rosterGen) ‖ LE64(remainingFee) ‖ LE32(remainingCount) ‖ terms` |
| `5D ‖ sponsorId20 ‖ subject20` | `planId32` for an opening ID, or `planId32 ‖ LE32(successCount)` for an application signer. |

The following C# helpers are internal to the node. **ReadFeePlan(snapshot, sponsorId, height)** resolves the current plan. **IsFeePlanUsed(snapshot, sponsorId, planId, accountId)** tests prior use against that plan ID. **DebitFeePlan(snapshot, sponsorId, planId, accountId, fee, height)** checks the ID, authority counters, height, positive fee, cap, budget, remaining count and applicable subject limit before updating the isolated trial cache. The block coordinator checks the sponsor's total GAS obligations and requires the operation to succeed. Discard a failed trial with all debits, usage records and notifications. Commit each charge once.

Terms are stored once per sponsor. Address matching scans at most 64 entries. A subject uses the same slot across plans and a replacement ignores older usage. Management never scans past beneficiaries. Native storage charges apply to management writes. Persistent record growth, pricing of trial debits and cleanup require measurement before deployment.

Run `dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release -p:EnablePaymaster=true --filter FullyQualifiedName~UT_FeePlans` from the repository root against an isolated compatible core. Check manifest exposure, management authorization, wire vectors, stale plans, lifetime, repeated debits and snapshot isolation. Repeat the v1 checks with the extension disabled. No v1 records require migration.
