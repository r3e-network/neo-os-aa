# Neo Smart Account Protocol Design · English speaker script

Companion deck: `Neo-Smart-Account-Protocol-Design-en-US.pptx` (49 slides, 16:9). The script for each slide is also in the PowerPoint notes.

## How to use this script

- **Full version, about 62 minutes**: for the Neo coredev team, covering the whole protocol.
- **Short version, about 44 minutes**: skip the slides marked "optional" and keep to the main line.
- The script is organized by slide, and slide numbers match the deck footer; the suggested time is in brackets.
- **Click cues**: a line marked ▶ is an animation trigger. Click once (mouse, Space or →) before speaking that paragraph, and the picture appears. Slides without ▶ lines need only the normal page turn.
- Specification baseline: SA-SPEC v4.1, SA-MODULE-PROTOCOL and `smartaccount-v4.1.idl.json`. Every number in this script comes from these three files, the IDL or the three NEP drafts; where they conflict with other documents, the IDL and SA-SPEC win.

## Three sentences to remember before you start

1. The core keeps only the decisions needed to guard assets; every other policy moves down into modules.
2. verify is only a ticket; authorization happens exactly once, inside executeUserOp.
3. The address is an identity, not an authorization rule: the proxy script is a fixed 60 bytes and does not change with new credentials, new modules, a freeze or a reset.

## Slide-by-slide script

### Slide 1 · Cover (about 40 s)

Good morning, everyone. Today I am presenting the Smart Account protocol design to the coredev team. This report covers the protocol itself: the problem it solves, why it is designed this way, what the protocol specifies, and which NEPs Neo needs.

The specification baseline is SA-SPEC v4.1 together with the machine-readable IDL. They are the single source of truth, and every clause mentioned today can be looked up in them.

Let me scope the report with four numbers: the native ABI is a closed set of 26 methods, there are 15 events, 34 native error codes, and three NEP drafts that the coredev team needs to review.

### Slide 2 · Agenda (about 50 s)

The report has four parts. Part one is the problem and the goals: where the Neo N3 account model falls short, and the three things a Smart Account has to satisfy at the same time.

Part two is the overall design and its trade-offs: first one slide on what the design looks like, a native core that can send and receive on its own with optional modules; then the architecture, four key trade-offs and six verifiable advantages.

Part three is the protocol content, and it is the longest: identity, transaction structure, operation encoding, signing digest, then the witness rules, nonce channels, the module protocol, execution order, permissions and recovery.

Part four is the consensus changes and the NEPs: the six requirements the protocol places on Neo nodes, the three new NEPs, and finally seven decisions for the coredev team to confirm.

There is one through-line: the core keeps only the decisions needed to guard assets; every other policy moves down into modules that are installable, auditable and readable by wallets.

### Slide 3 · Section 01 (about 10 s)

Part one: the problem and the goals.

### Slide 4 · Problem: an account is a verification script (about 90 s)

> This slide has 3 animation steps and needs 3 clicks. Each ▶ line means: click once before speaking that paragraph.

**▶ Click 1/3**: show the three boxes: signer = verification script = address (at the start)

**▶ Click 2/3**: show the derivation formulas (at the middle)

**▶ Click 3/3**: show the consequence callout (at the middle)

In Neo N3 the signer, the verification script and the address are three ways of writing the same hash: the address is the hash of the verification script. So an account has no identity of its own, only a script.

That leads to four problems. First, authorization logic cannot go into the witness. Neo caps the fee of a single witness at 1.5 GAS, and verification such as multi-sig, limits or session keys does not fit in that stage.

Second, the rules cannot be upgraded. The address is derived from the verification script, so changing the authorization logic means deploying a new script, which gives a new address, and assets and history have to migrate.

Third, there is no common operation format. Every wallet defines its own payload, replay domain and nonce, so modules, relayers and audit tools cannot interoperate.

Fourth, multi-sig, recovery and limits have no standard. Before installing a piece of code, a wallet has no way to know what it can do.

### Slide 5 · Goals: three things must hold at once (about 80 s)

The goal is three things holding at the same time. Drop any one of them and the design is just an ordinary account with a new coat of paint.

First, stable identity: the address does not change when credentials change, when modules are installed, after freeze and recovery, or after a reset. Second, programmable authorization: permissions are installable, auditable modules, and a new credential type needs no consensus change. Third, bounded cost at the core: a minimal consensus-layer change, bounded fees, and failures that roll back.

There is tension between every pair, and the table shows the three tensions with their three resolutions. Identity must be stable but authorization must be changeable, so a fixed proxy script separates the address from the authorization rules. Authorization is changeable but the core must stay small, so all policy goes into modules. The core is small but assets must be safe, so four decisions stay in the core: admission, code binding, target-frame witness, and freeze with revocation.

Every trade-off that follows comes from these three tensions.

### Slide 6 · Section 02 (about 10 s)

Part two: the overall design and its trade-offs. First what the design looks like, then why.

### Slide 7 · Design overview: the native core works on its own, modules are optional (about 120 s)

Let me make one thing clear in a single slide: the native contract supports receiving and transferring on its own, and the module layer is not required.

On the left is the basic account, with zero modules. Receiving: anyone transfers to the proxy address, which is the hash of a fixed 60-byte script and never changes. Transferring: the custodian key, custody, signs an operation; the transaction carries the fixed proxy witness and this one operation; the core admits it, verifies the signature and checks the nonce, then makes the call with NEO, GAS or an NEP-17 contract as the target. The account is usable right after registration, with no module to install and no module-discovery call to make.

On the right is the module layer. It is an optional extension surface for policy problems: multi-sig, session keys, spending limits, social recovery, governance. Install the module for the policy you need; without any, a single custody signature is enough to transfer.

There is one exception to remember: once a mandatory multi-sig is enabled, custody can no longer spend on its own and cannot remove that policy; the only way out is the pre-configured time-delayed recovery flow.

So these 26 native methods are a closed, self-sufficient core. The module layer is not a precondition for an account to work; it is the account's extension surface.

### Slide 8 · Overall design: minimal native core plus module layer (about 100 s)

> This slide has 5 animation steps and needs 5 clicks. Each ▶ line means: click once before speaking that paragraph.

**▶ Click 1/5**: show the asset layer 

The design has three layers. At the bottom is the Neo N3 asset layer: NEO, GAS, NEP-17 and business contracts. They only know CheckWitness and do not need to know that Smart Account exists.

**▶ Click 2/5**: show the native core and its six duties 

In the middle is the native contract SmartAccount, gated by the hard fork HF_SmartAccountV1. It does six things: identity and proxy address, operation encoding and digest, nonce and epochs, single-route execution, module registration and code binding, and freeze, revocation and reset. That is 26 methods in total, and the set is closed.

**▶ Click 3/5**: show the module layer and its seats 

On top is the module layer. Any deployed contract can be a module, in one of three roles: a validator authorizes, a hook constrains before and after execution, and a recovery seat is a time-delayed reset seat; there are also two additional seats, governance and hookPlanner. Note that the basic account uses only the middle layer; the module layer is optional.

**▶ Click 4/5**: show the off-chain row and the three boundaries A, B, C (at the start)

**▶ Click 5/5**: show the summary callout (at the end)

There are three trust boundaries on the diagram: A is transaction bytes entering the core, B is the core calling back into a module, C is the core calling the target contract. The rest of the design exists to defend these three.

### Slide 9 · Four key trade-offs (about 100 s)

The first trade-off: a native contract rather than a wallet contract deployed by every user. The benefit is that identity and execution semantics are guaranteed by consensus, the address can be derived on chain, and wallets do not have to trust a deployer. The cost is that upgrading needs a hard fork, so the core surface must stay small.

The second: all policy moves down into modules. The core only does identity, encoding, nonce and single-route execution. Threshold lists, guardians, governance delays and hook order are not in the core. A new credential type is just one deployed contract.

The third: verify is admission only, with no signature check. The reason is the 1.5 GAS cap on a single witness; complex verification does not fit. Authorization happens exactly once, inside executeUserOp. The cost is that a transaction with a bad signature still passes the witness check and only fails at execution, with the fee still paid.

The fourth: no separate GAS limit per call. The protocol no longer uses CallWithGasLimit or MinimumRequiredFee. The system fee declared by the transaction is the only cap, and the fee model matches the rest of Neo. The worst case is bounded by protocol constants instead.

### Slide 10 · Six verifiable advantages (about 90 s)

These four trade-offs give six results, and each one can be checked against a spec clause or a measurement. The first is the one I just mentioned: the native core is self-sufficient, with zero modules it can already receive and transfer.

Cost is quantifiable: per the measurements in the module protocol, a single-key custody transfer costs 0.164 GAS, an ordinary transfer 0.111, and a 2-of-3 threshold 0.301. The address is stable: the receiving address comes from a fixed 60-byte proxy script, unchanged by new credentials, new modules, freeze and recovery, or a reset.

Wallets can read it: 20 named profiles, so you know what a module can do before installing it. The core surface is small: 26 methods, closed, and the core stores no policy list of any kind.

The digest binds context: a 106-byte domain pins the network, the core, the account and four routing parameters. Three roles are enough to compose: type codes 1, 4 and 5, numbered to align with ERC-7579, but compatibility is not claimed.

### Slide 11 · Identity: accountId is not the asset address (about 90 s)

> This slide has 3 animation steps and needs 3 clicks. Each ▶ line means: click once before speaking that paragraph.

**▶ Click 1/3**: show layer 1: accountId 

Identity has three layers. The first is accountId, 20 bytes, equal to RIPEMD160(SHA256(the version prefix AA 52 47 04 concatenated with custody and salt)), reversed. custody is the 20-byte custodian address and salt is 1 to 128 bytes; the core recomputes it at creation and does not trust the arguments.

**▶ Click 2/3**: show layer 2: the proxy verification script 

The second layer is the proxy verification script, exactly 60 bytes. Only the accountId and the core hash are written into it, and the structure is identical for every account.

**▶ Click 3/3**: show layer 3: the asset address 

The third layer is the asset address. The script hash of the proxy is RIPEMD160(SHA256(proxy script)), the same algorithm as every Neo N3 address, with a single SHA-256; prepend version byte 0x35, append the 4-byte checksum from a double SHA-256, then Base58-encode to get an address starting with N. It does not change after freeze, recovery or reset.

Remember this sentence: the wallet's receiving address is the proxy address; the accountId is an identity, not an address.

### Slide 12 · Two fixed scripts: the proxy witness and the transaction entry (about 90 s)

These are the bytes of the two scripts. On the left is the proxy verification script, 60 bytes: push the accountId, PACK it into an array, set CallFlags to ReadOnly, push the method name verify, push the core hash, then SYSCALL. It does one thing: call SmartAccount.verify.

On the right is the transaction entry script: push the operation literal, push the accountId, PACK into an array, set CallFlags to All, then exactly one executeUserOp.

The key point is that the core never executes either script. It first compares the fixed tail and the accountId byte by byte, then decodes only the operation literal. Any control flow, a second call or an extra byte is rejected outright.

### Slide 13 · Diagram: what one transaction contains (about 80 s  · optional)

> This slide has 7 animation steps and needs 7 clicks. Each ▶ line means: click once before speaking that paragraph.

**▶ Click 1/7**: show the transaction frame: Sender and SystemFee 

This diagram takes a transaction apart. The sender is the user or a relayer; the proxy address never appears as the sender, only in the witness. The system fee is the only GAS cap, and Neo burns all of it.

**▶ Click 2/7**: show the script field (at the start)

**▶ Click 3/7**: show the witness[0] field (at the start)

**▶ Click 4/7**: show the proxy script bytes (at the start)

**▶ Click 5/7**: show the Verification engine (at the start)

**▶ Click 6/7**: show the Application engine (at the middle)

The transaction has two scripts, script and witness, executed by two engines. The Verification stage runs first and executes the 60-byte proxy script, which only yields a ticket. The Application stage runs second and executes the one executeUserOp in the transaction script; authorization, nonce, hooks, the target call and the commit all happen there.

**▶ Click 7/7**: show the callout at the bottom 

The last point matters: if the proxy were the sender it could witness for itself under the signer rules, so the protocol forbids it explicitly.

### Slide 14 · Account state: what the protocol records per account (about 80 s  · optional)

The protocol records nine fields per account, all readable through getAccount. The highlights: status is only Active or Frozen; custody is the custodian address and owns the freeze entry and the built-in signing route; defaultOperationAuthorization is the switch for the built-in route, and when it is off only a validator can authorize; when requiredValidatorId is non-zero, operations route only to that validator.

Each module instance records 15 fields in three groups: identity, code binding, and epochs with capabilities. The capability flags are read from the profile, not declared by the installer.

The three counters at the bottom each govern one thing: authorityEpoch governs whose signatures are still valid, configurationNonce governs whether the configuration at signing time is still the current configuration, and credentialGeneration governs whether an instance's credentials have been revoked. A module's own policy is not stored here.

Now field by field, so you can answer if asked.

First, exists: whether the account is registered. Why it is a separate field: getAccount does not FAULT for an unknown account but returns an all-zero descriptor, so a wallet need not run an error-prone probe first. Note that exists is not part of the stored account control record; the nine stored fields start at status, and exists is decided at read time from whether the account is registered.

Second, status: only two values, 0 is Active and 1 is Frozen; any other status code is simply illegal in the spec and is rejected on read. There is no third state. Why only two: the protocol only distinguishes "may execute operations" from "may not"; freezing is the custodian's emergency switch.

Third, custody: the custodian address, 20 bytes. It owns two things: the freeze entry and the built-in custody signing route. It holds no assets; assets sit on the proxy address. Why it is in the account record: changing credentials changes only this field, and the address stays.

Fourth, authorityEpoch: the authorization epoch, UInt64. It advances once on freeze, unfreeze and reset, and its job is to invalidate every operation signature made before the advance. Why it exists: without it, signatures that leaked or were captured during a freeze would become valid again once the account is unfrozen.

Fifth, configurationNonce: the configuration nonce. It advances once per successful configuration commit, and also on credential revocation, freeze and unfreeze. It stops old signatures from changing a new configuration: an operation signed before a configuration change cannot be used against the configuration after it. It is not the operation nonce and plays no part in replay protection.

Sixth, defaultOperationAuthorization: the switch for the built-in custody route, true at registration. Once it is false, operations can only be authorized by an installed validator, and the core never falls back to custody automatically. Its purpose is to switch off single-key spending once a mandatory multi-sig is enabled.

Seventh, defaultMessageAuthorization: the message authorization switch. This is the only field that is "layout only" in the current version: section 16 of the spec states that it exists only in the record layout and that the native core has no entry that reads it. The reason is that message signing in v4.1 belongs entirely to SigningModule and the core no longer defines a message entry. The field is kept because the record schema must stay stable: once active, the state format cannot be downgraded. setBuiltinAuthorization still requires it as an argument.

Eighth, requiredValidatorId: forced routing. When it is 0, any installed validator instance may be routed; when it is non-zero, operations route only to that one validator and every other route is rejected. It is set only on the governance path, that is, action code 7.

Ninth, controlRevision: the control revision. It advances whenever the account control record is rewritten: a configuration landing, freeze, unfreeze or reset. Why it exists separately: authorityEpoch and configurationNonce are in the signing digest and serve signature validation; controlRevision is for off-chain observers to tell that the control record has changed version, and it is not in the signing domain. The three counters have different jobs and cannot replace each other.

In one sentence: status, custody and the two built-in switches decide who may act on the account; the three counters decide which signatures are still valid; exists and requiredValidatorId help a reader decide what to do. Only defaultMessageAuthorization has no reader in the current version; all the others are in use.

### Slide 15 · Section 03 (about 10 s)

Part three: the protocol in detail.

### Slide 16 · Lifecycle: three stages (about 90 s)

> This slide has 4 animation steps and needs 4 clicks. Each ▶ line means: click once before speaking that paragraph.

**▶ Click 1/4**: show the off-chain stage 

An operation goes through three stages. Off-chain: assemble the 13-field array, compute the digest, sign on the route, build the transaction.

**▶ Click 2/4**: show the Verification stage 

The Verification stage checks that the caller is this account's proxy script, that the proxy is not the sender, that the account exists and is Active, that the transaction script has exactly one executeUserOp, that the deadline and epochs are current, and that the nonce channel is open.

**▶ Click 3/4**: show the Application stage 

The Application stage: executeUserOp rejects re-entry, validates the operation, re-checks the admission conditions, authorizes, consumes the nonce, runs the pre-hooks, calls the target, runs the post-hooks, calls the completion callback and commits.

**▶ Click 4/4**: show the callout at the bottom 

Two points. A transaction with a bad signature passes the second stage but fails in the third, with state unchanged and the fee still paid. Every check of the Verification stage is repeated in the Application stage; nothing from the witness stage is trusted.

### Slide 17 · Admission for the entry script: compare first, then decode (about 80 s)

> This slide has 4 animation steps and needs 4 clicks. Each ▶ line means: click once before speaking that paragraph.

**▶ Click 1/4**: show step 1: compare the fixed tail (at the start)

**▶ Click 2/4**: show step 2: compare the account (at the start)

**▶ Click 3/4**: show step 3: decode the operation literal (at the middle)

**▶ Click 4/4**: show step 4: validate against the spec (at the end)

The core never executes the transaction script. Admission has four steps: first compare the fixed tail, at the byte level; then compare the account, which must be the 20 bytes of the accountId; then decode only the bytes before the account push to get the operation literal; finally validate the resulting 13-field array against the spec.

Decoding is strict; the whitelist is on the right: push instructions and two array constructors only. Any jump, call or control-flow instruction, a second executeUserOp, a different account, core or flag, or an extra byte is rejected.

The literal length is capped first at twice the operation limit. An over-long input cannot be a valid operation, so it is rejected before parsing.

### Slide 18 · Operation: a strict 13-field array (about 100 s)

An operation is a strict 13-field array; the field count, order, types and integer ranges are all normative. A few examples: version must equal 4; args holds at most 64 items to a depth of 8 and 4096 bytes serialized; the nonce is the 191-bit channel concatenated with a 64-bit sequence; nonceSubkey is exactly 32 bytes.

validatorId 0 takes the built-in signature, otherwise it is the id of an installed validator; credentialGeneration must equal the instance's current generation; authorityEpoch and configurationNonce are UInt64; signature is opaque to the core and only bounded in length; hookProofs holds at most 8 items with strictly increasing, non-repeating hook ids.

The three constraints at the bottom: the encoded operation is capped at 16384 bytes, the sum of the three caps on args, signature and hookProofs; there is exactly one operation per transaction and no batch entry; the canonical encoding is NeoVM stack-item binary serialization, pinned by golden vectors.

### Slide 19 · Signing domain: sign where and as whom first (about 90 s)

Before the byte layout, let me make the idea of a signing domain clear.

What it is: a domain separator is a fixed 106-byte prefix. The signature is not over the operation alone but over this prefix concatenated with the operation. The prefix states the environment of the operation: which network, which core contract, which account, which authorization route, and which credential generation is current.

Why bind the context: if you sign only the operation content, the same operation stays valid on another network, for another account, or after its credentials have been revoked. With the environment signed, a signature is valid only under one network, core, account and generation. Section 7 of the spec says explicitly that coreHash must be the hash of the core that actually executes, never a value declared by the caller, so that the signature is pinned to the contract that really runs it.

Where it is used: wallets and signers build and sign the digest off chain; the core recomputes the same digest inside executeUserOp from the values it reads on chain, then verifies; validateUserOp previews the same digest; the threshold-member digest wraps its own domain around it.

How it is used: version, validatorId, credentialGeneration, authorityEpoch and configurationNonce each appear both in the operation array and in the domain. The signature binds the copy in the domain; the copy in the array is used only for execution routing. So when a generation does not match, the failure is an error such as SA_CREDENTIAL_STALE, not a retryable nonce mismatch.

The next page shows how these 106 bytes are laid out.

### Slide 20 · Signing digest: bind the context first, then the operation (about 90 s)

> This slide has 4 animation steps and needs 4 clicks. Each ▶ line means: click once before speaking that paragraph.

**▶ Click 1/4**: show the 106-byte strip (at the start)

**▶ Click 2/4**: show the segment labels (at the middle)

The previous page explained why the context is bound; this one shows the bytes. The digest binds the context first, then the operation. The domain separator is a fixed 106 bytes: a 29-byte domain tag, a 1-byte version, a 4-byte little-endian network magic, a 20-byte core hash, a 20-byte accountId, and four 8-byte big-endian fields on the right: validatorId, credentialGeneration, authorityEpoch and configurationNonce.

**▶ Click 3/4**: show the digest construction code 

The digest is SHA256(domain concatenated with the unsigned canonical operation). When signing, only signature is replaced with an empty byte string; hookProofs are kept.

**▶ Click 4/4**: show the three cards at the bottom 

Three points: the domain covers every unsigned field, including hookProofs, so changing any byte changes the digest; coreHash is taken from the core that actually executes, never from what the caller declares; so an operation cannot be moved to another core, another account or another network.

### Slide 21 · signature: a data object encoded by the validator (DTO) (about 80 s  · optional)

First, the term DTO. It stands for data transfer object. Here it means this: what goes into the signature slot of the operation array is defined by each validator itself; for P-256 it is the 64-byte r concatenated with s, for the session-key validator it is a credential id plus a signature. The core never opens or parses it; it only checks that the length is between 1 and 8192 bytes. Why this design: the built-in custody signature is only one format; multi-sig, sessions, TEE and Web3Auth each have their own encoding. If the core had to parse every one of them it would no longer be minimal. Let each validator interpret its own signature, and the core only orchestrates the verification step.

But that freedom has a condition: the core does not interpret the internal layout of signature, yet every format must bind the same context: protocol version, network, core hash, account, validatorId with credential generation, the two epoch counters, and every unsigned operation field.

On the left are the DTOs of several validators: the built-in route is a canonical P-256 custody script plus a signature; P256Validator is a bare 64-byte r concatenated with s; TeeKeyValidator is a 32-byte key id plus a signature, with no remote attestation verified on chain; Web3Auth is EIP-712 style; SessionKey and MultiSig each have their own format.

On the right, the generation is resolved by the core per route: the built-in route is fixed at 1, an installed instance uses that instance's credentialGeneration, and rebinding module code advances moduleRevision. Revoking credentials also advances the configuration nonce, so an operation signed before revocation usually hits the configuration-nonce staleness check first and never reaches the credential check.

### Slide 22 · verify is only a ticket; authorization happens once (about 90 s)

This slide separates three things: verify is only a ticket; authorization happens exactly once, inside executeUserOp; the target call relies on CheckWitness.

verify does not verify signatures, does not call back into modules and does not write state, because Neo caps the fee of a single witness at 1.5 GAS.

Inside executeUserOp, validatorId 0 uses the built-in custody P-256 verification, otherwise the installed validator's validateUserOp is called. A composite-layer validator verifies its members one by one, and the core handles leaf-member verification through validateMember. Only Boolean true counts as approval.

At the target call, only the direct target frame of the proxy passes CheckWitness. Business contracts do not need to know that Smart Account exists.

### Slide 23 · Witness authorization: three rules that protect the proxy address (about 90 s)

> This slide has 4 animation steps and needs 4 clicks. Each ▶ line means: click once before speaking that paragraph.

For the proxy address to represent the account, nobody else may be able to impersonate it. The protocol gives CheckWitness three rules.

**▶ Click 1/4**: show the Verification frame 

First, the core itself cannot be a witness. Any contract that calls CheckWitness on the core only gets false; a caller identity produced by native dispatch cannot become an authorizing party.

**▶ Click 2/4**: show the Application target frame (at the start)

**▶ Click 3/4**: show one level deeper (at the start)

**▶ Click 4/4**: show the callout at the bottom (at the end)

Second, only the direct target frame of the proxy counts. Nested frames of the target call are not the target, so the proxy cannot move assets out through a target contract that calls NEO.transfer; to move NEO or GAS, the native contract must be the direct target.

Third, the proxy is not the sender and does not obtain witness status through the transaction's signer rules; only its own verified dispatch can represent the account.

These three rules are gated by HF_SmartAccountV1; when it is not active, node behaviour is exactly the same as Neo today. Business contracts need no change.

### Slide 24 · nonce: a derived 191-bit channel plus a 64-bit sequence (about 90 s)

> This slide has 6 animation steps and needs 6 clicks. Each ▶ line means: click once before speaking that paragraph.

**▶ Click 1/6**: show the channel derivation code (at the start)

**▶ Click 2/6**: show the nonce bit layout (at the start)

The nonce is a derived 191-bit channel plus a 64-bit sequence. The channel is the low 191 bits of a SHA-256 whose input is the version, core hash, accountId, authorityEpoch, validatorId, credentialGeneration and nonceSubkey, 97 bytes in total.

**▶ Click 3/6**: show the four bullets on the left 

Because the channel is derived, the wallet cannot choose it: change the epoch or the credential generation and you are automatically in a new channel, so old signatures simply stop working. If truncation to 191 bits hits a channel already in use, the operation is rejected rather than silently sharing the channel.

The sequence must equal the stored cursor and the cursor increments on use, with no skipping. Different subkeys are different channels, so signing can run in parallel and reach the chain out of order.

**▶ Click 4/6**: show the query table on the right (at the start)

**▶ Click 5/6**: show the comparison with ERC-4337 (at the start)

**▶ Click 6/6**: show the exhaustion sentinel callout (at the middle)

The difference from ERC-4337 is that there the nonce key is chosen by the user, while here it is derived, so a wallet cannot bypass the sequence by switching keys. The exhaustion sentinel is 2 to the 64; the channel is dead and never wraps around.

Why is this different from ERC-4337? Part of it is the platform and part is a design choice, and the benefits can be stated precisely.

The platform part: the spec states that one Neo transaction carries exactly one operation, not a bundle. Ethereum's batch execution and mempool rules have no counterpart here, so the nonce does not need to serve the purpose of spreading many operations over different sequences.

The design part: the spec states that the channel is derived, not chosen, from the account, authorityEpoch, validatorId, credentialGeneration and nonceSubkey. That brings three benefits. First, a wallet cannot skip the sequence by switching keys; the sequence is the only replay protection. Second, changing the epoch or the credential generation automatically moves into a new channel, so old signatures stop working without each validator implementing its own revocation logic. Third, no parallelism is lost: different nonceSubkeys are different channels, so signing can still run in parallel and land out of order.

So the accurate statement is: the split into a high-bit channel plus a 64-bit sequence aligns with ERC-4337; what differs is where the channel comes from, derived instead of chosen.

### Slide 25 · Module protocol: how a contract becomes part of an account (about 90 s)

How does a contract become part of an account? The role is set by the type code: 1 is validator, 4 is hook, 5 is recovery; 2 and 3 are unsupported and rejected at install.

Instances are named by moduleId: monotonically increasing per account, starting at 1, never reused. After an uninstall, old signatures cannot attach to a new instance. One contract can be installed several times only if the profile declares instanceIsolation.

The profile is discovered in one call and returns canonical JSON. The code binding is re-checked around every callback and before commit; any drift fails with SA_MODULE_CODE_BINDING_MISMATCH, and a redeployment at the same address inherits no authorization.

In one sentence: an instance's identity is accountId plus moduleId, not a contract address.

### Slide 26 · Profile binding order and the capability matrix (about 80 s  · optional)

The order in which a profile is checked is itself a fail-closed chain. First, does the getter exist and is it declared safe; next, does the SHA-256 of the returned bytes equal the digest declared at install;

then the version, type, contract name and four capability keys; hooks and recovery must not declare message capability, threshold membership, governance or the planner seat; only now is the callback ABI checked and the instance written.

On the right is the capability matrix of the standard modules. Note that thresholdMemberEligible is only a necessary condition for membership: the core also requires an installed validator instance of the same account, no composite layer, a contract different from the parent, at most 10 members and no duplicates. The core pins no member code, so a new validator with these flags can be a leaf too.

### Slide 27 · Diagram: the order of one executeUserOp (about 90 s)

> This slide has 10 animation steps and needs 10 clicks. Each ▶ line means: click once before speaking that paragraph.

**▶ Click 1/10**: show the five participant lanes (at the start)

**▶ Click 2/10**: show message 1 (at the start)

**▶ Click 3/10**: show message 2 (at the middle)

**▶ Click 4/10**: show message 3 (at the end)

This is the sequence of the core calling back into modules. The transaction script calls executeUserOp on the core; the core validates the operation, confirms the account is Active and rejects re-entry; it calls the validator's validateUserOp, which is phase 1;

**▶ Click 5/10**: show message 4 (at the start)

**▶ Click 6/10**: show message 5 (at the start)

**▶ Click 7/10**: show message 6 (at the start)

**▶ Click 8/10**: show message 7 (at the middle)

**▶ Click 9/10**: show message 8 (at the end)

then it consumes the nonce; calls the hook's preCheck, phase 2; calls the target contract, phase 3, and a target failure rolls back the whole transaction; calls postCheck, phase 4; finally calls the validator's onUserOpComplete, phase 5; re-checks the code binding, emits the event and commits.

**▶ Click 10/10**: show the two notes at the bottom 

Two points to stress. The order cannot be swapped: authorize, consume the nonce, execute; a rejected operation consumes no nonce. Pre-hooks run in plan order and post-hooks run in reverse over the same frozen set, and hookData returns only to its own instance.

If a re-entrant configuration change happens during execution, the hook sequence in flight does not change; the code binding is re-checked around every module callback and before commit.

### Slide 28 · Callback phases: how a module knows it is the one authorized (about 70 s  · optional)

The core uses one phase table for two jobs: bounding what a callback may do, and answering a module's identity query. Phases 1 to 9 are valid, 0 means no authorization, an unauthorized query returns -1, and 7 is reserved and never granted.

A module uses getAuthorizedModuleId to answer whether it is the one being called now; the resolution order is on the right: check that the caller is the core; look up the id authorized in that phase; a lifecycle callback is authorized only if that id equals the moduleId it received;

the read-only preview has no write phase, so validateUserOp uses item 7 of the operation array as the instance id; then the credential generation in the getModule descriptor binds the signature to that instance.

### Slide 29 · Who may call what: five callers, three timings (about 90 s  · optional)

> This slide has 4 animation steps and needs 4 clicks. Each ▶ line means: click once before speaking that paragraph.

Five callers and three timings. executeUserOp is immediate, called by the proxy's target frame with an authorization. freezeAccount is immediate, custody witness only; it is the emergency path and never goes through governance.

revokeModuleCredentials is immediate, open to the custody witness or the governance caller, with no callback. unfreezeAccount, install, remove, configure module, the built-in authorization switch and batch configuration actions all accept the governance caller only; these changes go through the GovernanceModule's 24-hour delay, but the delay is module state and the core only checks the caller.

resetAccount accepts only the currently bound recovery instance with matching code. The definition of the governance caller is at the bottom left: a validator instance that is installed, has a valid code binding, and whose profile declares governance.

**▶ Click 1/4**: show timeline t0: propose (at the start)

**▶ Click 2/4**: show t0 + 24 h: mature (at the middle)

**▶ Click 3/4**: show 7-day window: expiry (at the middle)

**▶ Click 4/4**: show confirm (at the end)

On the right is the timeline of a governance change: propose, mature after 24 hours, confirm within the 7-day window, re-submit the action bytes verbatim.

### Slide 30 · Configuration actions: five kinds, landed atomically (about 80 s)

Five action codes: 1 install, 2 remove, 3 configure, 5 built-in authorization switch, 7 required validator. Codes 4, 6, 8, 9 and 10 are retired and never reused.

applyConfigurationActions runs 1 to 16 actions in order: if all succeed, the configuration nonce advances exactly once; if any fails, the whole group has no effect. While the built-in operation authorization is off, the last validator cannot be removed on its own; it can be re-enabled in the same group.

configurationNonce is in the digest to stop old signatures from changing a new configuration. Revoking module credentials also advances it, so an operation signed before revocation hits SA_CONFIGURATION_NONCE_STALE first. It is not the operation nonce: the operation nonce governs replay of each execution, while this one governs whether the configuration at signing time is still the current configuration.

### Slide 31 · Freeze, unfreeze and reset: how state moves (about 80 s)

> This slide has 12 animation steps and needs 12 clicks. Each ▶ line means: click once before speaking that paragraph.

**▶ Click 1/12**: show the Active and Frozen states (at the start)

**▶ Click 2/12**: show the freeze arrow and its notes (at the start)

**▶ Click 3/12**: show the unfreeze arrow and its notes (at the start)

**▶ Click 4/12**: show the two bullets on the left (at the middle)

An account has only two states, Active and Frozen. Freezing is immediate, custody witness only. Unfreezing goes only through the governance caller and lands after the governance delay. Both advance authorityEpoch, so all old signatures become invalid.

**▶ Click 5/12**: show the reset arrow and its notes (at the start)

**▶ Click 6/12**: show after reset: remove (at the start)

**▶ Click 7/12**: show after reset: write (at the middle)

**▶ Click 8/12**: show after reset: restore (at the middle)

**▶ Click 9/12**: show after reset: advance (at the middle)

**▶ Click 10/12**: show after reset: keep (at the end)

**▶ Click 11/12**: show after reset: emit (at the end)

A reset is called by the recovery seat once mature. On the right are the six things that happen atomically after a successful reset: remove all module instances and nonces, write the new custody, restore Active and the built-in authorization, advance the three counters once each, keep the moduleId allocator and the proxy address, and emit AccountReset.

**▶ Click 12/12**: show the callout on the right 

A reset and a re-installation belong to the same transaction. At the end of the transaction the core checks that a validator with governance capability and valid code remains; otherwise the whole transaction rolls back.

### Slide 32 · Standard modules: 20 named profiles (about 80 s  · optional)

20 named profiles in four groups. The first group implements the validator ABI but never approves spending: governance, hook orchestration, message signing and threshold policy.

The second group is credential validators, one instance per key: multi-sig member, witness threshold, P-256, TEE key, delegated identity, Web3Auth, session key, subscription and action session.

The third group is hooks: whitelist, daily limit and token restriction. There is only one recovery module. The grey ones are disabled: ZKEmailVerifier and MultiHook.

The reminder at the bottom right: a module contract's own write entries are not part of the core's governance promise.

### Slide 33 · Native ABI: a closed set of 26 methods (about 70 s)

26 methods. No renaming, no aliases, no new entry points, and every method's CPU fee is 1 shifted left by 15. Read methods use CallFlags ReadStates, verify uses ReadOnly, and the protocol-info methods use None. safe only means the call can be previewed safely; it does not mean authorization.

Highlighted in green is the only execution entry point, executeUserOp; in red is resetAccount; in blue are the two protocol-info methods. executeUserOps has been removed; there is no multi-operation entry point.

### Slide 34 · Events: 15 live ids, 3 never reused (about 50 s  · optional)

15 live events. The gaps in the ids are deliberate: 11, 14 and 15 are retired and their numbers are never reused. Events 1 and 2 are the legacy index sources, emitted alongside the instance events 4 and 5.

17 is only a routing pointer and carries no list, weight or quorum. All events carry generic metadata only, with no policy payload at all.

### Slide 35 · Error codes: 34 native, 7 module-only (about 50 s  · optional)

The 34 native error codes fall into five groups: 4 for structure and protocol, 12 for modules, 5 for validation, 7 for nonce and timeliness, and 6 for account and permission.

The 7 on the right appear only in modules; governance and recovery errors are never thrown by the core. Six have been removed, and the removal of SA_GAS_BUDGET_EXCEEDED says the most about the design: the core has no per-call budget, so it needs no budget error.

### Slide 36 · P-256: signature format and two verification rules (about 80 s  · optional)

The signature is 64 bytes, r concatenated with s, and the public key is a 33-byte compressed point. The problem is that CryptoLib in Neo 3.10.1 has no entry point that verifies a 32-byte digest directly; it only hashes first and then verifies.

So the way to write both paths is fixed in the spec and they are not interchangeable: on the contract side the preimage is handed to CryptoLib and the platform does exactly one SHA-256 internally, and that one hash is the digest;

on the native side the already-computed 32-byte digest is verified without a second hash, and the length is asserted to be exactly 32. Handing the digest to CryptoLib again would hash twice and reject every valid signature, which is locked by a fixed negative vector.

### Slide 37 · Post-quantum: the protocol binds no algorithm, credentials can change (about 70 s  · optional)

P-256 is today's credential, not a premise of the protocol. What a quantum computer breaks is the elliptic-curve signature, and the protocol uses it in four places, listed one by one in the table: the signature field of the validator route is opaque to the core, so a post-quantum account installs PQValidator and leaves verification to a new platform primitive; the built-in custody route accepts only a P-256 signature contract, and a post-quantum account's custody is not one, so the built-in route rejects it and the spec does not change; the custody witness, governance members and the recovery seat are addresses, CheckWitness accepts any script hash, so every key gets one PQ signature script, a verification script that needs no deployment but does need the platform to raise the witness capacity; the proxy address is a hash function, Grover only halves the security bits, nothing to change.

Why the platform must change in two places: measured, one 32-byte SHA-256 costs 0.0203 GAS, about two CheckSig calls, all witnesses of a transaction share 1.5 GAS, and a witness script holds only 1024 bytes. A hash-based signature needs hundreds of hashes, so pure-VM verification is impossible; and a 3309-byte signature does not fit a witness. The route has three steps: the platform adds two native verify methods to CryptoLib, ML-DSA-65 and SLH-DSA, and raises the transaction witness capacity to 8192 and 4096 bytes, gated by the HF_PQ1 hard fork, at 0.0393 GAS per verification; on the account side PQValidator verifies with one native call, during the transition a ThresholdPolicy set as the required validator runs P-256 AND PQ, and custody then moves to a PQ signature script through a recovery reset; a hash-based module is an emergency bridge only, at 10 to 14 GAS per operation on the validator route, and it cannot protect witnesses. The full scheme is in SA-POST-QUANTUM, design stage today.

### Slide 38 · Protocol limits: the numbers that decide the worst case (about 60 s  · optional)

These numbers decide the worst case: 32 validators, 8 hooks, 1 recovery; args 64 items, depth 8, 4096 bytes; hookProofs 8 items and 4096 bytes, hookData 512 bytes; signature 8192, operation 16384; profile 2048.

Please read the last line: these are protocol limits, not performance guarantees. The legal worst case, with 10 threshold members, 8 hooks and maximum proofs, must be measured against the declared system fee before any release claim is made.

### Slide 39 · Section 04 (about 10 s)

Part four: consensus changes and NEPs.

### Slide 40 · Six requirements on the Neo consensus layer (about 120 s)

This is the slide the coredev team most needs to see. The protocol places six requirements on the Neo consensus layer, all gated by the single hard fork HF_SmartAccountV1; with no activation height configured nothing is active and node behaviour is exactly the same as Neo today.

First, a new native contract SmartAccount with 26 methods and 15 events; the native id and the native hash are invariants. Second, a single activation gate with no default height for production networks, and a state format that cannot be downgraded once active.

Third, the three new CheckWitness rules you saw earlier. Fourth, the core may call back into deployed contracts within the system fee declared by the transaction, with no per-call or aggregate GAS cap.

Fifth, an end-of-transaction check: a reset and its re-installation complete in the same transaction, and at the end a usable route must remain, otherwise the whole transaction rolls back. Sixth, CallWithGasLimit, MinimumRequiredFee and the batch execution entry are no longer used.

Four invariants: the native id, the native hash, the accountId derivation and the proxy address derivation. The protocol is not yet active on any public network.

### Slide 41 · Three new NEPs: one for consensus, two for the ecosystem (about 90 s)

Three NEP drafts, all currently unnumbered local drafts. The first, the SmartAccount Core Protocol, covers what every node must agree on: identity, operation, digest, nonce, execution order, permissions and recovery; changing it takes a hard fork.

The second, the Module Interface, defines how a module declares its role and what the callback ABI is, and binds module authors and wallets. The third, Module Profiles, defines what each of the 20 standard modules may do, so that a wallet can tell a user before installing what permissions a module gets. Changing the last two needs no hard fork.

Where they conflict with the IDL and SA-SPEC, the IDL and SA-SPEC win.

### Slide 42 · Diagram: which layer each NEP constrains (about 70 s  · optional)

Read this diagram from the bottom up. At the very bottom is the Neo N3 node; changing it means every node upgrades. Above it is the native core, which corresponds to NEP 1; above that are the module contracts and module authors, which correspond to NEP 2 and NEP 3; at the top are wallets and users, who read the profiles of NEP 3.

The lower a layer is, the harder it is to change; the higher, the easier. That is exactly what the design wants: policy changes stay in the upper layers and are just a deployed contract. The single source of truth is the IDL and SA-SPEC; every other document yields to them in case of conflict.

### Slide 43 · NEP 1: SmartAccount Core Protocol (about 90 s)

NEP 1 has three blocks. Identity and execution: a wallet must receive at the derived account address; an operation is an array of exactly 13 items and any other field count must be rejected; types, widths, lengths and canonical encoding are validated before execution; when signing, only signature is replaced with an empty byte string and hookProofs are kept.

Authorization and recovery: the core must check the nonce channel, the credential generation, both epoch counters and the deadline; validators authorize and hooks constrain; pre-checks run forward and post-checks run in reverse; the core has no per-call or aggregate GAS budget; a failed required callback must not leave a partially committed operation.

Once a mandatory threshold is enabled: custody cannot spend on its own, cannot remove the policy and cannot restore the built-in route; a failing or unreadable validator must never fall back to custody authorization. The test vectors are at the bottom.

### Slide 44 · NEP 2: SmartAccount Module Interface (about 90 s  · optional)

The profile is a module's identity card and the digest is its fingerprint. Six required fields: profileVersion, contractName, moduleType, lifecycle, callbacks and capabilities, plus two optional seats, governance and hookPlanner, which only a validator may declare.

The canonical form: sorted keys, no whitespace, no trailing newline, 1 to 2048 bytes, and the digest is the SHA-256 of the returned UTF-8 bytes.

On the right is the callback ABI: method names, argument order, arity and return types are all normative. Only Boolean true counts as approval, a preview consumes no nonce, and a module must not treat a wallet-supplied id or generation as proof of authorization.

### Slide 45 · NEP 3: SmartAccount Module Profiles (about 80 s  · optional)

What each standard module may do. The catalogue holds moduleType, capabilities, lifecycle, extra required methods, the configuration command array, the install-data shape, and a disabled flag. The argument positions of the configuration commands are part of the wire format.

One thing must be clear: the catalogue and the names prove that the interface shape is consistent; they cannot prove that behaviour is compliant, for example that a spending limit really takes effect. ZKEmailVerifier and MultiHook are disabled, and wallets must not show them as available features.

### Slide 46 · What goes into the core and what stays in modules (about 70 s)

There is one criterion: decisions needed to guard assets stay in the core, everything else moves down. The four green rows in the table are the core; every row below is a module owning the policy while the core only provides a narrow landing.

The three narrow landings are validateMember, configureModule and applyConfigurationActions. They only carry out the verification or the write and store no policy state. The bottom row is a reminder: the core holds no asset ledger.

### Slide 47 · Seven protocol decisions for the coredev team (about 150 s)

This slide is not a conclusion already in the spec; it is a set of trade-offs that need your confirmation.

First, the activation method: HF_SmartAccountV1 with no default height, requiring explicit configuration; do the networks accept that. Second, are the three witness rules accepted as long-term consensus rules.

Third, the four invariants: the allocation of the native id and hash, and whether the accountId and proxy address derivations are frozen. Fourth, the fee model: verify does not verify signatures, so a transaction with a bad signature passes the witness, fails at execution and still pays the fee; is that accepted.

Fifth, the core calling deployed module contracts within the system fee declared by the transaction: is that a general node capability. Sixth, a reset landing must leave a governance validator or the whole transaction rolls back; does that rule live in the consensus layer.

Seventh, are the three NEPs submitted separately or merged, and is the core protocol frozen ahead of the two module NEPs. Please find the holes.

### Slide 48 · Back to the through-line (about 50 s)

To recap: the problem is that an account equals a verification script; the design is a minimal native core plus a module layer; the result is stable identity, programmable authorization and bounded cost at the core.

There are two things for the coredev team: confirm the six requirements on the consensus layer, and decide the form and activation method of the three NEPs. The next page is the reference index.

### Slide 49 · Back cover (about 20 s)

The references are all on this page: the specifications, the IDL, the three NEP drafts and the standard module catalogue. Thank you.

## Appendix A · Numbers at a glance

| Item | Value |
| --- | --- |
| Native ABI | 26 methods · 15 events · 34 native error codes · 7 module-only error codes |
| Native hash | 0x398dc3f0227d7efac5533ed5ce9937390c158084 |
| accountId | RIPEMD160(SHA256(0xAA524704 ‖ custody ‖ salt)) reversed; salt 1–128 bytes |
| Proxy script | 60 bytes, calls only verify(accountId) |
| Operation | 13-field array; encoding cap 16384 bytes = 4096 + 8192 + 4096 |
| Signing domain | 106 bytes = 29 + 1 + 4 + 20 + 20 + 8 × 4 |
| nonce | low 191 bits of the SHA-256 = channel, 64 bits = sequence; sentinel 2^64 |
| Three counters | authorityEpoch · configurationNonce · credentialGeneration |
| Per-account limits | validators 32 · hooks 8 · recovery 1 · threshold members 10 · actions 16 · pending intents 16 |
| Timings | governance delay 24 h · confirmation window 7 d · recovery time lock 7–90 days |
| Callback phases | phase 1–9; 7 reserved and never granted |
| Action codes | 1 install · 2 remove · 3 configure · 5 built-in authorization · 7 required validator |
| Standard modules | 20 named profiles; ZKEmailVerifier and MultiHook are disabled |
| Measured cost | 0.111 / 0.164 / 0.217 / 0.301 / 0.593 GAS |
| Activation gate | HF_SmartAccountV1, no default height |
| NEP drafts | Core Protocol · Module Interface · Module Profiles |

## Appendix B · Questions the audience may ask

Grouped by topic. Each answer uses only conclusions that already exist in the spec. When asked about something the spec does not define, say plainly "the protocol does not define that" rather than improvising.

### A. Design motivation and scope

**Q: Why make the account a native contract instead of letting each wallet deploy its own contract account?**

A: Identity and execution semantics need to be guaranteed by consensus. The receiving address can be derived on chain from custody and salt, so wallets do not have to trust a deployer, and every account shares the same proxy script, operation encoding and signing domain, which is what lets modules, relayers and audit tools interoperate. The cost is that upgrading takes a hard fork, so the core surface is kept to 26 methods and every policy goes into modules.

**Q: How does this relate to ERC-4337 and ERC-7579?**

A: Names and responsibilities are aligned: module type codes, validateUserOp, executeUserOp and isValidSignature. But the protocol does not claim compatibility. A Neo transaction carries exactly one operation, not a bundle; the nonce is a derived 191-bit channel plus a 64-bit sequence, not a user-chosen key; and the declared Neo system fee is not a conversion of Ethereum gas. ERC-1271 semantics are respected as a Neo profile.

**Q: Does the account work without any modules?**

A: Yes, and that is a premise of the design. Once an account is registered, a custody P-256 signature is enough to receive and transfer. No module needs to be installed and no module-discovery call is needed. Modules are an optional policy extension: multi-sig, session keys, spending limits, social recovery, governance. The only exception is that once a mandatory multi-sig is enabled, custody can no longer spend on its own. So the 26 native methods are a closed, self-sufficient core, and the module layer is an extension surface, not a precondition for running.

**Q: Can the native contract itself receive and transfer?**

A: Yes. Receiving: assets are booked on the proxy address by NEO, GAS and NEP-17 contracts; the core keeps no ledger. Transferring: custody signs a 13-field operation, the core verifies the signature and checks the nonce inside executeUserOp, then makes one call with the asset contract as the target, passing CheckWitness through the proxy's direct target frame. No module is involved anywhere in the process.

**Q: Is the module layer mandatory?**

A: No. The module layer solves policy problems that a basic account does not have. Install modules when you need multi-sig, limits, sessions or recovery; once installed, validators authorize and hooks constrain. Note that once a mandatory multi-sig is enabled, custody cannot spend on its own and cannot remove that policy.

**Q: Why does the core not do per-call GAS budgeting?**

A: CallWithGasLimit and MinimumRequiredFee from earlier versions were both removed in v4.1. The system fee declared by the transaction is the only cap, so the fee model matches the rest of Neo. The worst case is bounded by protocol constants: 64 args, 8 hooks, 4096-byte proofs and a 16384-byte operation. The protocol also requires that the legal worst case be measured against the declared system fee before any release claim is made.

**Q: Is the protocol active on any public network?**

A: No. All three NEPs are unnumbered local drafts; the hard-fork gate has no default height and needs explicit configuration. The NEPs also state clearly that passing local tests or matching a manifest does not mean the protocol is active on a public network.

### B. Identity and transaction structure

**Q: How do accountId, the proxy address and custody relate?**

A: The accountId is the identity: 20 bytes, equal to RIPEMD160(SHA256(0xAA524704 concatenated with custody and salt)) reversed. The proxy address is the asset address: the hash of the fixed 60-byte proxy script, with a version byte and checksum, Base58-encoded. custody is the custodian address; it owns the freeze entry and the built-in signing route and holds no assets itself.

**Q: How is a Neo N3 address computed? Is it RIPEMD160 with a double SHA-256?**

A: No. The script hash is RIPEMD160(SHA256(script)) with a single SHA-256; the double SHA-256 is used only for the 4-byte checksum at the end of the address string. The full process: compute the script hash, prepend version byte 0x35, append the first 4 bytes of SHA256(SHA256(those 21 bytes)), then Base58-encode. The Smart Account accountId and the proxy address use the same hash; the former adds a 4-byte domain prefix.

**Q: What is the salt for?**

A: It lets one custody derive several unrelated accounts. The salt is 1 to 128 bytes; the core recomputes the accountId at creation and does not trust the value passed in by the caller.

**Q: Why does the witness stage not verify the signature directly?**

A: Neo caps the fee of a single witness at 1.5 GAS, and verification such as multi-sig, sessions and limits does not fit. So verify is admission only, and authorization happens exactly once, inside executeUserOp.

**Q: What happens to a transaction with an invalid signature? Who pays the fee?**

A: It passes the witness check, is rejected inside executeUserOp, the transaction FAULTs, state is unchanged and the fee is still paid. Relayers should simulate before submitting. This is a known cost of the trade-off that verify does not verify signatures.

**Q: Why only one operation per transaction?**

A: One operation means one authorization, one nonce consumption and one target call; the semantics are clear and the rollback boundary is well defined. The batch entry point executeUserOps has been removed; if you need several operations, split them into several transactions.

**Q: Why are coreHash and the network magic in the signing domain?**

A: coreHash is taken from the native contract that actually executes, never from what the caller declares. Together with the network magic, an operation cannot be moved to another core, another account or another network and replayed.

**Q: Can the transaction script contain other logic?**

A: No. The core accepts exactly one shape: one executeUserOp. It first compares the fixed tail and the accountId byte by byte, then decodes only the operation literal. The literal allows only push instructions and two array constructors; any control flow, a second call or an extra byte is rejected.

**Q: What is a signing domain (domain separator), and why bind the context before signing?**

A: A signing domain is a fixed 106-byte prefix defined by the protocol. The signature is not over the operation alone but over SHA256(domain ‖ unsigned operation). The domain states the environment of the operation: network magic, the hash of the core that actually executes, accountId, validatorId, credentialGeneration, authorityEpoch and configurationNonce. The context is bound because signing the operation content alone leaves the same operation valid on another network, for another account, or after a credential revocation; with the environment signed, a signature is valid only under one network, core, account and generation. Where it is used: the wallet builds and signs off chain, the core recomputes from on-chain truth and verifies inside executeUserOp, and validateUserOp previews the same digest.

**Q: What is a DTO, and why is the signature format defined by the validator?**

A: DTO stands for data transfer object. The bytes in the signature slot of the operation array are encoded by each validator itself: P256Validator uses a 64-byte r concatenated with s, TeeKeyValidator a 32-byte key id plus a 64-byte signature. The core does not parse it and only requires a length between 1 and 8192 bytes. That keeps the core minimal, since it needs no parser for every signature format; the price is that every format must bind the same context: protocol version, network, core hash, account, validatorId with credential generation, the two epoch counters and every unsigned operation field.

**Q: What does each of the nine getAccount fields govern?**

A: exists: whether the account is registered; an unknown account returns zeros instead of FAULTing. status: 0 is Active, 1 is Frozen, and nothing else. custody: the custodian address; it owns the freeze entry and the built-in signing route and holds no assets. authorityEpoch: the authorization epoch; advances on freeze, unfreeze and reset and invalidates earlier signatures. configurationNonce: the configuration nonce; advances on every successful configuration commit and stops old signatures from changing a new configuration. defaultOperationAuthorization: the built-in custody route switch; when off only a validator can authorize. defaultMessageAuthorization: the message authorization switch; currently layout only. requiredValidatorId: forced routing; when non-zero, operations route only to that validator. controlRevision: the control revision; advances whenever the account control record is rewritten, so an observer can tell that the record changed.

**Q: Is defaultMessageAuthorization still needed in the latest design?**

A: It is layout only today. Section 16 of the spec says it exists only in the record layout and that the native core has no entry that reads it, because message signing in v4.1 belongs entirely to SigningModule. The field cannot be removed: once active, the state format cannot be downgraded and the record schema must stay stable, and setBuiltinAuthorization still requires it as an argument.

**Q: What is the difference between controlRevision, authorityEpoch and configurationNonce?**

A: All three advance on a configuration landing and on a reset, but they serve different purposes. authorityEpoch and configurationNonce are in the signing domain and decide which signatures are still valid. controlRevision is not in the signing domain; it is simply a count of how many times the account control record has been rewritten (configuration landing, freeze, unfreeze, reset), so that an off-chain observer can tell the record changed version.

### C. nonce and epochs

**Q: Why is the nonce different from ERC-4337? A different platform, or an advantage?**

A: Both. The bit split aligns with ERC-4337, a high-bit channel plus a 64-bit sequence; what differs is where the channel comes from. In ERC-4337 the key is chosen by the user; here it is derived from the account, authorityEpoch, validatorId, credentialGeneration and nonceSubkey. The platform difference is that the spec states one Neo transaction carries exactly one operation, not a bundle. The design brings three benefits: a wallet cannot skip the sequence by switching keys; changing the epoch or the credential generation moves automatically into a new channel and old signatures stop working; different nonceSubkeys are still different channels, so parallel signing and out-of-order landing are not lost.

**Q: Why derive the nonce instead of letting the user choose a key?**

A: The channel is derived from the account, authorityEpoch, validatorId, credentialGeneration and nonceSubkey. A wallet cannot bypass the sequence by switching keys; changing the epoch or the credential generation automatically moves into a new channel, so old signatures stop working on their own. Different subkeys can still be signed in parallel and land on chain out of order.

**Q: Can truncation to 191 bits collide?**

A: Each channel stores the full 256-bit derived digest. If a second derivation maps to a 191-bit channel already in use, it is rejected with SA_NONCE_CHANNEL_COLLISION rather than silently shared, so it fails closed.

**Q: What is the difference between authorityEpoch, configurationNonce and credentialGeneration?**

A: authorityEpoch governs whose signatures are still valid and advances on freeze, unfreeze and reset. configurationNonce governs whether the configuration at signing time is still the current configuration and advances on every successful configuration commit. credentialGeneration is the credential generation of each validator instance and advances only on revokeModuleCredentials. All three are in the signing domain.

**Q: What happens when a channel is exhausted?**

A: When the cursor reaches the 2^64 sentinel the channel is dead and never wraps; the query returns the sentinel as is, without wrapping. The wallet switches to another nonceSubkey to get a new channel.

**Q: How are replays handled for read-only previews and message signatures?**

A: validateUserOp is only a preview: it consumes no nonce and writes no state. Message signatures belong to SigningModule; they consume no operation nonce and cannot be satisfied by a transaction witness.

### D. Modules

**Q: How does a contract become a module of an account?**

A: It is installed through governance, action code 1, with moduleType, the module hash, the profile digest and initData. The core reads getModuleProfile, checks the digest, version, type, contract name and capability declarations, then checks the callback ABI, writes the instance and calls onInstall. Only three types exist: validator, hook and recovery.

**Q: What is a profile, and why does it need a canonical form?**

A: The profile is the module's self-description: UTF-8 JSON with sorted keys, no whitespace and no trailing newline, 1 to 2048 bytes. The digest is the SHA-256 of the returned bytes and is pinned at install, so a module cannot quietly change the capabilities it declares after it has been installed.

**Q: What if a module contract is upgraded?**

A: At install the core records the contract hash, contractId, updateCounter, NEF digest and profile digest, and re-checks them around every callback and before commit. Any drift fails with SA_MODULE_CODE_BINDING_MISMATCH; a redeployment at the same address inherits no authorization.

**Q: Can a module move assets on behalf of the account?**

A: Only the proxy's direct target frame passes CheckWitness. Nested frames below the target contract do not count, so the proxy cannot move assets out through a target contract that calls NEO.transfer; to move NEO or GAS, the native contract must be the direct target.

**Q: Can a hook reject an operation?**

A: Yes. A hook that throws inside preCheck or postCheck rejects the operation and the whole transaction rolls back; the core adds no rejection error code for hooks. Hook order is owned by HookOrchestratorModule; the core freezes the return value of planHooks and consumes it once, pre-hooks forward and post-hooks in reverse.

**Q: How does a wallet know what a module can do?**

A: Read the profile once, then compare it with the named profiles in NEP 3. Capability flags are declared by the profile, recorded by the core and readable by wallets. Note that sharing a name or being installable does not mean the behaviour is compliant; a profile marked disabled must not be shown as an available feature.

**Q: What can custody still do after a mandatory multi-sig is installed?**

A: It cannot spend on its own, cannot remove the policy, cannot restore the built-in route and cannot change the recovery settings. The only way out of the policy is the pre-configured time-delayed recovery flow. A failing or unreadable validator must never fall back to custody authorization.

### E. Governance, recovery and security

**Q: Can custody bypass the modules and change the configuration directly?**

A: No. Install, remove, configure, the built-in authorization switch, batch configuration and ordinary unfreeze accept only the governance caller, that is, a validator instance of this account that is installed, has a valid code binding and declares governance. A direct call by custody fails with SA_UNAUTHORIZED. custody keeps two immediate emergency entries: freezeAccount and revokeModuleCredentials.

**Q: Is the 24-hour delay written into the core?**

A: No. The delay, the 7-day confirmation window, intents and conflict detection are all state of GovernanceModule; the core stores no intent and only performs the landing. So that promise does not extend to a module's own write entries.

**Q: What does a reset do? Does the receiving address change?**

A: resetAccount is called by the bound recovery seat once mature. It atomically removes all module instances and nonce records, may replace custody, restores Active and the built-in authorization, advances the three counters once each, and keeps the moduleId allocator and the proxy address. The receiving address does not change; old signatures, old credential generations and all nonce channels become invalid.

**Q: Where is the rollback boundary of a transaction?**

A: The whole transaction. Authorization, nonce consumption, hooks and the target call all happen inside the same executeUserOp; if any required callback fails or the target FAULTs, the whole transaction rolls back and no partially committed operation is left behind. A reset and a configuration landing additionally require that a usable route remain at the end of the transaction.

**Q: What if no governance module remains after a reset?**

A: At the end of the transaction the core checks that a validator with governance capability and a valid code binding remains; otherwise the whole transaction fails with SA_UNAUTHORIZED and the reset rolls back together with every other write.

**Q: Do business contracts need to change for Smart Account?**

A: No. They call CheckWitness as usual; the only change is how the core decides about proxy frames.

**Q: How are message signatures handled?**

A: The native core defines no message entry. SigningModule is the only public message entry and owns the message domain, the subject list and the threshold. Message authorization grants no transfer permission.

### F. Consensus changes and NEPs

**Q: What does the protocol require Neo nodes to change?**

A: Six things: a new native contract SmartAccount with a frozen native id and native hash; a single hard-fork gate, HF_SmartAccountV1; three new CheckWitness rules; permission for the native core to call module contract callbacks within the system fee declared by the transaction; an end-of-transaction check; and no more use of CallWithGasLimit, MinimumRequiredFee and executeUserOps.

**Q: Why do the three witness rules need a hard-fork gate?**

A: They change the semantics of CheckWitness, and every node must agree at the same time. With no activation height configured they are not in effect and node behaviour is exactly the same as today; once active, the state format cannot be downgraded.

**Q: Why three NEPs instead of one?**

A: The three layers have different costs of change. The core protocol requires every node to agree, so changing it is a hard fork; the module interface binds module authors and wallets; the module profiles define the permission boundary of each standard module. Changing the last two is just deploying a contract. With them separated, the policy layer can evolve without being tied to a consensus upgrade.

**Q: How are the mandatory clauses in the NEPs verified?**

A: The spec ships golden vectors and discovery vectors, and the behavioural requirements are listed as test cases, for example: a wrong field count must be rejected, changing a signed hook proof must change the digest, and an expired credential generation must not authorize a new operation. The NEPs also state that passing tests does not mean the protocol is active on a public network.

**Q: Can the activation be rolled back?**

A: There is no downgrade. Once active, the state format cannot be downgraded, and later versions must stay compatible with the schema, the ABI, the native hash and the proxy address derivation.
