# Native Witness-First account lookup

`/native` is a read-only inspector for SmartAccount Witness-First accounts.
Enter a trusted RPC URL along with the expected network magic, genesis hash, and
Iara activation height (`HF_Iara`). Loopback HTTP RPC is only allowed when
the app itself is served from loopback; hosted deployments accept HTTPS endpoints
permitted by Content Security Policy and CORS.

## UOV registration budget

The scheme list shows the key-row price calculated from verified network data.
For a new UOV key, the session planner and witness comparison also show the
policy example. At 100,000 datoshi/B, one 66,614 B record costs 66.614 GAS.
A 20 GAS block system fee limit prevents that first registration, including
sponsored openings. The example is conditional. Confirm the actual limit
before signing. The session planner omits this warning for a registered key.

## Local identity preview

The header shortcut focuses the lookup field without making a request, including on phones where the network form comes first. A full display ID should remain readable in the field without sideways scrolling. Enter retains the lookup action when network verification has succeeded.

A complete nonzero 20-byte account ID in display order (with or without the 0x prefix) previews the receiving address and 60-byte verification script before any RPC. The preview uses only public data. It cannot confirm registration, control, balances or network activation. Users compare the result with the address in their backup. Partial input, an overlong paste, a zero ID or an N3 address clears the preview. Address-to-ID resolution still needs the network index. Keep the complete input for validation instead of truncating to a valid-looking prefix.

A completed lookup replaces the preview with the snapshot. Derive the proxy once through the same script builder for local preview, indexed lookup and session inspection. Show raw verification bytes in technical details. Warnings about a failed copy should offer manual selection. Remove transient copy feedback when switching accounts.

## Network lookup

Endpoint verification checks `getversion`, `getblockhash(0)`, `getblockcount`,
the native SmartAccount manifest (27 methods, 13 events, `abiVersion = 1`,
`profileParameterDigest = 7c9cab47...`), and the 9-element `getProtocolInfo()`
tuple (9 to 255 scheme statuses starting with `01..09`, height-bound
`storagePrice`, and `baseCpuUnits = 32768`).

The local comparison starts with Falcon-padded-1024, the preferred daily
scheme. It also shows the two ECDSA schemes, UOV, ML-DSA-65 and SQIsign.
The inspector uses the connected node's current status for every fee quote.
Iara includes Paymaster. The explanation for an unopened account distinguishes
ordinary payment from a qualifying plan, which must already be committed.
The inspector does not confirm eligibility or sign a transaction.

Account lookup derives the 60-byte `proxyScript(accountId)` via `shared/nativeSmartAccount.mjs`,
asserts that `getAccountAddress(accountId)` matches it, exposes the `0x`-prefixed
`proxyScriptHash` and `sessionEpoch`, reads single-call `getAccount(accountId)`,
`getRecovery(accountId)`, NEO/GAS `balanceOf` and `LedgerContract.currentIndex()`, resolves custody, M-of-N member,
and guardian key schemes via SHA-256-verified `getKey`, and reports
`checkPqQuorumCompleteness` plus next-block window and stale-record badges on
pending threshold and social recovery transitions (`readyHeight` / `endHeight`).
Full English and `zh-CN` localization is wired via `useI18n()`.

## New key registration quotes

Keep the fee list below both forms so expanding it cannot push the address input down on a phone. After successful discovery at or above the expected SmartAccount activation height, show all reported schemes in ID order. Under `REQ-SA-SCHEME-002`, only a status of Active with a known key length qualifies for a new key quote. Use that same eligibility for the session planner. Reserved and Retiring rows must show their status without a new registration quote. This says nothing about the continued use of an existing registered key.

For each eligible row return `registrationBytes` and `registerKeyFeeGas` for one new entry. For all other rows set both to `null`. For example, at 100,000 datoshi per byte ML-DSA-65 uses 1,990 B and costs 1.99 GAS. Account creation, any other writes and transaction charges are separate. The standalone address comparison is a draft sizing illustration and needs no endpoint. The inspector uses only the live storage price, refreshed with the existing network read. It makes no additional calls and persists no fee estimates. A failed discovery produces no quote. Rebuild the frontend normally. No chain upgrade is involved.

## Signing roles and timing

Show the current authorization requirement first. For threshold mode, only the active roster counts toward the displayed quorum. Custody is the fallback role, even when the same key is also in the roster. Guardians initiate delayed recovery. No signing role is inferred from an unregistered address or a pending change. Keep raw counters and the proxy hash available under account details.

The account read and each session batch append `LedgerContract.currentIndex()` to the same read-only script. Use this UInt32 result (`ledgerHeight`) for proposal, recovery and session timing. `network.height` still describes discovery. For example, if discovery sees 110 and the session read sees 111, a session valid through 110 has expired. Discard a malformed height or a snapshot behind discovery and retry with a fresh lookup. Other RPCs such as key resolution are still independent snapshots. This change adds one integer per data script and no network round trip.

The inspector uses the SDK's `timelockStatus` with the observed ledger height. Threshold proposals compare epoch and roster generation. Pending recovery compares epoch and guardian generation and requires configured guardians. Preserve the confirmed-height flags for callers. In the UI label the window for the *next* block because a new transaction cannot enter a confirmed block. At the inclusive end height the last eligible block has already passed. Show stale records before interpreting timing. This is a read-only indication and cannot guarantee eligibility or inclusion. Refresh with a new lookup before acting. No extra RPC calls or state migration are required.

## Lookup by ID or receiving address

The SDK and inspector use the SmartAccount activation height. A disabled
or inactive service cannot serve an account lookup. Scheme registration
alone does not enable payments. Refresh discovery before estimating fees.

`lookup(input)` accepts the display ID as before, or an N3 Base58Check
receiving address. After endpoint checks the address path requests
`getstorage(core, base64(0x11 || addressWire20))`. The result is a base64
wire-order account ID. The inspector derives the proxy locally and checks
both addresses before showing balances. An invalid address, missing index
or unavailable storage RPC prompts the user to try the backed-up account ID.
The session form uses the resolved ID. No wallet or signing request is needed.

Each action refreshes endpoint identity, manifest and protocol data. No
account state or fees are cached across actions. Read account, address,
recovery and both balances in one script, then request each distinct key
once across all roles. A standard seven-scheme account with separate
guardians needs three invokescript requests including protocol discovery.
Bound large key batches to fit the existing response budget.

Run `npm test`, `npm run test:native:browser` and `npm run build` in
`frontend/`. Deploy the resulting static bundle with the existing RPC
policy. The SDK mirror is refreshed by prebuild. No data migration is needed.

### Editing while reading

Each session result belongs to the account and key hash submitted together.
Editing the session hash invalidates the pending session read immediately.
The account summary stays visible, and the next hash can be checked without
waiting for the old response. A late response or error cannot replace the
new result. No extra request is made until the user submits again.

Recoverable input errors carry an inspector translation key and the original
English diagnostic for non-UI consumers. Show a session input error beside
its field. On a missing address index or unavailable address lookup, keep the
verified endpoint so the user can retry with a backed-up account ID. A
network or protocol mismatch still invalidates verification.

The Chinese account view uses the existing quorum result and proposal
fields to explain the current signing requirement and proposed change.
Keep algorithm identifiers intact. When protection cannot be confirmed,
include the SDK diagnostic with the summary so a reviewer can check why.

After verification the session storage planner uses the inspected block's
price and active algorithm descriptors. Changing the count, scheme or global
registration assumption must make no RPC or wallet calls. Hide the planner
when trust inputs change and discard stale quotes on invalid counts. For
registered keys, allow a manual choice between unused slots and the two
older-generation records. Default to unused and reset when unchecked.
Never infer a slot type from a missing session. Expiry alone does not
change the generation. Show
the write charge per step and retained logical bytes since before the first
grant, with negative changes indicating shrinkage without a refund.
Individual revocation and account-wide invalidation are alternatives.
The latter affects every session on the account. Neither operation deletes
the global public key. See the [storage measurements](../../../../docs/SA-ITERATION.zh-CN.md)
for assumptions, arithmetic and examples.

## Inspect known sessions together

Use `reader.inspectSessionKeys(accountId, [hashA, hashB, hashA])` for one
account. Expect two results in first-seen order, each in the existing
`inspectSessionKey` format. Case and an optional 0x prefix do not affect
uniqueness. The UI accepts one hash per line and ignores blank lines.
Rows include the normalized hash and the data snapshot height (`ledgerHeight`). A missing
session does not establish that a slot was never written. Only hashes
supplied by the caller can be queried. There is no account-wide key scan.

Validate the full list locally before discovery. Reject empty lists,
malformed hashes and more than ten distinct hashes without sending RPC.
Use the current registry to estimate the base64 key and metadata budget
under the 1 MiB response limit. For unusually large descriptors, advertise
a lower `network.sessionBatchLimit` and ask for a smaller group. The limit
is a client policy, independent of threshold roster size.

Perform discovery once per submission, then read one account and all
session/key pairs in a single read-only invocation. Reject the whole result
on a failed call, wrong stack length or invalid record. Never combine
partial results across invocations. Discovery itself is separate from the
data read and does not pin an RPC block. Editing any input invalidates
pending results. Rebuild the frontend to deploy. No ABI, schema, SDK or
node migration is required.

## Navigation and responsive layout

The home page introduces the stable receiving address, signing options and delayed recovery. Its main action opens the inspector. The console gives account lookup visual priority and deep-links to the guide, SDK integration and architecture in the existing documentation reader. These are local routes. No account data is passed in a URL. Keep the wallet controls available on home and console only.

Use a shared 76rem content width, a compact white navigation bar, ink headings, jade actions and mint highlights. The two numbered steps share a row on wide screens. At narrow widths keep verification first, lookup second and auxiliary storage estimates after both. Both actions remain visible before verification. Editing trust parameters must still invalidate verified results. Keep the four trust inputs, no default public network, error messages and read-only limits. The layout adds no data requests or persistence.

On phones the docs reader keeps search beside the chapter selector. Focusing search opens the list. Selecting a chapter closes the selector and presents the article at its start. Preserve keyboard access and the existing query links. Tables and code may scroll inside the reader. The page itself must fit a 375px viewport. Switching locale must retain the current page.

Run `npm --prefix frontend run test:native:browser` for the Chromium walkthrough. Set `NATIVE_WORKSPACE_EVIDENCE_DIR` to a directory outside the checkout for optional screenshots. Build and deploy through the existing Vite static site pipeline. There are no new runtime settings, assets fetched from third parties, RPC methods or migrations.

### Reading execution windows

The two panels use the SDK's `remainingWindowBlocks` to count only unconfirmed heights inside the stored window. The current tip comes from the ledger read in the same invocation as both pending records. Display both endpoints and the number of future candidates. A stale row keeps its historical endpoints but shows no future opportunities.

For an active pending record, the node's optional `getversion.protocol.msperblock` is a duration hint only. Estimate the time to the first and last heights from the confirmed tip. For example, a 3,000 ms hint and two blocks until opening give about six seconds. Label the interval and the estimate. A missing, zero or invalid hint leaves exact heights visible. A changed interval never moves a stored endpoint. The estimate is relative to the read and cannot promise inclusion. Reuse discovery without additional RPC calls. Run the SDK, frontend and native browser tests before rebuilding the static bundle. No chain migration is required.
