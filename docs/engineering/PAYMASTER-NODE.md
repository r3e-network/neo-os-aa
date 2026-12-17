# Paymaster on a disposable Neo Express network

An application sponsor can pay the fees of existing users without opening
accounts for them. The user signs a call to a specific contract revision
and the sponsor signs the plan. [Sponsorship rules](PAYMASTER-SCOPES.md)
cover the allowed signer types, method, argument, address list and usage limits.
An opening or a migration is a separate action under the same fee service.

This build exercises the [fee sponsorship draft](../../protocol/neps/nep-smartaccount-paymaster.md).
Build the full overlay once. Configure `Hardforks.HF_Iara` for the account,
registry and fee service on every validator. The first installation publishes
all 27 methods without an intermediate account-only manifest. Use a fresh
private test network and check the committed parent before managing plans.


If installation occurs at height H, an existing sponsor can first install a
plan at H + 1. The earliest use of that new plan is H + 2, subject to its
start height and the sponsor's funds. With installation at genesis these
lower bounds are blocks 1 and 2. A sponsor that still needs to open its
account may have to wait longer.

After persistence, the pool moves surviving verified transactions back to
the unverified queue. The next check uses the new parent. For example, a
migration of 2 GAS can still have valid signatures after the source spends
1 of its 2 GAS elsewhere. Replaying the transfer must remove the stale
request without charging the plan. A new signed request for 1 GAS can
then qualify. During header synchronization, or when the count or time
budget runs out, pending entries still occupy pool capacity but cannot
be proposed as verified transactions.

The host builds a matching dBFT plugin in its disposable directory. The patch is checked out with LF boundaries on all platforms. The primary
tests the proposed order before sending a prepare request. Backups check the
same ordered block before responding. Every validator checks before committing.
The block and import paths use the same predicate with the committed parent.
The proposer may rebuild an invalid proposal from the parent. A receiver must
reject it intact. No trial state or cached result may be reused by persistence.

The trial uses a cloned store for native fee collection, application execution
in order and post-persist processing. A sponsored opening needs HALT, a new
record and the matching creation event. Migration also requires Boolean true
before ASSERT and the matching token event. A failure discards the clone. Native
fee settlement decrements budgets and records claims on the same snapshot as
the GAS debit. For an application, check the deployed revision again in execution
order and require a Boolean true before the final assertion. Both migration and
application trials reject secondary contract calls, callbacks and script loading.
Calls between functions of the same deployed program remain possible. Each
application debit counts against the signer and the plan, including earlier
debits in the same candidate. Only accepted blocks persist these writes. Ordinary faults keep
their existing fee semantics. Replaying a transaction against an exhausted or
superseded plan must not reserve a second slot.

The admission check uses a proposed next block as a local estimate. The final
decision depends on the actual candidate, including preceding ordinary transactions.
Dry runs add execution cost to block production and validation. This experiment
does not establish production throughput, a fee schedule or deployment readiness.
The tests compare an omitted fork, a delayed deployment and activation at
genesis using the same node build on private networks. A successful migration moves the specified amount
and charges exactly the two declared fees. A failed migration leaves the payer,
source, new account, key registry, plan budget and claim set unchanged.

The contention case funds one source with 2 GAS and submits separate requests
for 1 GAS and 2 GAS to distinct new accounts. Both must enter the pool at
the same tip. The primary must encounter the pair, rebuild and obtain consensus
for just one. With no preference between the two users, either order is valid.
Check the exact amount received, the untouched second account, a single fee
and one consumed place on every validator. The isolated plugin reports only
the rejected candidate's height and public transaction hashes to the runner.
The runner stores public block receipts, build hashes and resulting balances
in `tests/localchain/out/neo-express-paymaster.json`. It never archives wallet
files or the disposable chain.
