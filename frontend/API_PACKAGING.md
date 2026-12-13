# Frontend API deployment boundary

Deploy `frontend` as the application root. Bundled routes use dependencies from
`frontend/package.json` and must not import runtime code from a sibling checkout.

`/api/relay-transaction` returns `410 Gone` for POST. No browser or server
environment setting can enable SmartAccount simulation, sponsorship, signing or
forwarding. `/api/account-metadata` can read existing metadata but refuses
writes; the retired backup-owner proof is not a SmartAccount authorization mechanism.
`/api/draft-operator` supports claims and signed rotation of archive links only.
Archive link keys are not wallet credentials and never authorize transactions.

The `/native` browser workspace does not select a public RPC endpoint or proxy
RPC requests. Under the hosted `vercel.json` `connect-src` policy, arbitrary RPC
origins and HTTP loopback are blocked. Only use trusted RPC origins permitted by
that policy and whose server permits requests from the app origin by CORS. For
HTTP loopback, serve the app locally and permit that app origin at the node. Do
not widen the hosted policy to debug a connection. A generic fetch failure
cannot distinguish CSP, CORS and endpoint reachability.

The inspector checks the expected SmartAccount protocol identity and activation before
account queries. It derives addresses locally, including the registered
account's current custody script hash from the returned key hash, and rejects
inconsistent custody records without another RPC. A working browser connection
is not proof of protocol activation, and consistent fields do not authenticate
the RPC server.

`node --test tests/apiPackaging.test.js` loads each real API module inside an
isolated frontend-only tree. A loopback fixture verifies that metadata reads
still work and that both retired data paths exit without an outbound request.
No live credentials, disclosure, or blockchain transactions are involved.
