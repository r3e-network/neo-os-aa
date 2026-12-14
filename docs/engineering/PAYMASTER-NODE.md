# Paymaster on a disposable Neo Express network

An application sponsor can pay the fees of existing users without opening
accounts for them. The user signs a call to a specific contract revision
and the sponsor signs the plan. [Sponsorship rules](PAYMASTER-SCOPES.md)
cover the allowed signer types, method, argument, address list and usage limits.
An opening or a migration is a separate action under the same fee service.

This build exercises the [fee sponsorship draft](../../protocol/neps/nep-smartaccount-paymaster.md).
Build the native overlay and tests with `-p:EnablePaymaster=true` in a separate
artifacts directory. The default build retains the v1 ABI. An enabled binary
still needs an explicit `HF_Paymaster` height at or after SmartAccount deployment.
Use only fresh, private test chains. Existing networks keep their settings.

The four additional methods occupy the end of the native dispatch table.
Every base method retains its offset while the fork block is being prepared.
RPC simulation may execute with the next height and the parent's native
script. Discovery must still return the same nine fields. During installation,
even a call against the new manifest must wait for the committed extension
before it can read, change or spend a plan.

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
The tests require a v1 comparison, an inactive extension, and a live opted-in
network with four validators. A successful migration moves the specified amount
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
