# Neo N3 SmartAccount Speaker Script

- Deck: `Neo-SmartAccount-Protocol-Design-en-US.pptx`
- Normative baseline: `protocol/NEO_SmartAccount_Protocol.md` (`profileDigest = 7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e`)
- Slides: 27 (16:9 widescreen, zero hidden slides)

## Slide 1: Neo N3 SmartAccount

Stable addresses, key rotation and shared authority

Draft proposal · Public activation pending

### Narration

Follow a payment through a key change and examine how quorum rules, delegation and recovery affect the next transaction.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md
- profileDigest 7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e

## Slide 2: Which account keeps its address after rotation?

Traditional signatures keep their original rules. A new account keeps one 60 B verification script from its first post-quantum payment through shared control.

- Traditional account · The 40 B single-signature script embeds a P-256 key. A new key changes the address.
- Single-key opening · Use a 60 B proxy. Wallets suggest Falcon-padded-1024 for new accounts.
- Key rotation · Update authority on the same account. Keep the original script and QR code.

Moving from a traditional account requires a transfer. Rotating a SmartAccount key keeps funds in place.

### Narration

A merchant wants to print one payment code on a five-year contract. A traditional single-signature script includes a public key, so replacing it changes the script hash and requires notifying every payer. The SmartAccount script instead refers to a permanent account ID and a native service.

On a supporting network, a merchant who needs both properties can start with a single-key ML-DSA-65 SmartAccount. The first payment can register its scheme and public key. Later payments resolve current authority by the original ID. The merchant signs and can pay GAS as Signers[0]. Sponsorship is optional.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §1, §4

## Slide 3: One address, three ways to authorize a transaction

The address stays fixed. The on-chain record determines who can sign.

```mermaid
flowchart TD
    A["Unified account address"]
    B["60 B VerificationScript"]
    C["SmartAccount.verify"]
    D["On-chain authorization record"]
    E["Single key"]
    F["Threshold"]
    G["Session delegation"]
    H["Shared signature registry"]
    I["ECDSA"]
    J["ML-DSA-65"]
    K["Future schemes"]
    L["Key rotation and social recovery"]
    A --> B
    B --> C
    C --> D
    D --> E
    D --> F
    D --> G
    E --> H
    F --> H
    G --> H
    H --> I
    H --> J
    H --> K
    D --> L
```

Key rotation and social recovery update the record while preserving the address.

### Narration

A shop owner can start with one key, switch to a quorum and delegate a limited action to a payment terminal. Customers keep using the same receiving address through each change.

For a registered account, verification reads the record and uses one scheme registry for all three paths. Rotation and recovery require separate authorization and update the record during Application. Future schemes require network activation.

**Sources**

- protocol/neps/nep-smartaccount.md

## Slide 4: The opening proof fixes the account ID

The initial commitment identifies the account. The control record determines who may spend today.

- Input · Derivation · Purpose
- One key · SHA256(schemeId ‖ pk) · 32 B key hash
- Single 0x01 · keyHash[0:20] · 20 B account ID
- Quorum 0x04 · SHA256(0x02 ‖ M ‖ N ‖ hashes)[0:20] · 20 B account ID
- Receipt · Hash160(proxyScript) · 20 B script hash

Sort distinct member hashes in ascending byte order before deriving a quorum ID.

### Narration

For a single key, prefix the public key with one scheme byte, hash the result and take the first 20 bytes. An all-zero identifier is invalid. A quorum commits to both one-byte counts and the entire ordered roster. The 0x02 inside this hash is a domain prefix. The opening proof carries tag 0x04.

Applying that formula to a replacement key would derive a different candidate account. Back up the opening ID alongside receivingAddress. On restore, reconstruct the original proxy and compare its address before looking up current authority. A replacement signing key alone cannot reconstruct the original commitment.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §1, §4.2

## Slide 5: Two payments span a change of signer

In the single-node Neo Express trace, both 1 GAS payments originate from the same 60 B proxy.

- One sender address · NTNydoQToxkhMH9CrUHPhsfRGtnyh9mHLh
- Block 18 · First payment · ML-DSA-65 signs for 1 GAS
- Block 19 · Rotation · P-256 takes over at epoch 2
- Block 20 · Next payment · P-256 signs for 1 GAS

Epoch advances from 1 to 2. The move from ML-DSA-65 to P-256 is a test case.

### Narration

Start with the recipient’s view. The sender on the two transfer events is identical. The wallet sees another dimension. Before block 18 there is no control record, so the first payment proves the opening material. At block 19 the existing authority approves the change and the incoming key proves acceptance.

At block 20 the wallet signs with the new key and epoch. This trace tests address continuity. It ends with a classical algorithm and provides no evidence of stronger cryptography. Compare the proxy, execution outcome, transferred amount and epoch read back at each height.

**Sources**

- docs/engineering/NEO-EXPRESS-GAS-PAYMENT.json

## Slide 6: How a node finds the current public key

The proxy stays fixed. The node reads signing authority from the current snapshot.

- Wallet witness · 0x00 and signature
- 60 B proxy · Pass accountId and proof
- Control row 0x51 · Read the current key hash
- Key row 0x60 · Get scheme and public key
- Native verify · Check the signature with the current key

A registered single signer submits 0x00 and a signature. The scheme and public key stay on chain.

### Narration

The wallet reads mode and generations with getAccount. The 60 B script embeds the account ID, packs it with the supplied proof and calls SmartAccount.verify with read-only flags. The ID and native contract address embedded in the script stay fixed when the signing scheme changes.

For single custody the control record points to one key. A quorum also needs the roster at 0x57, while a session needs its grant at 0x59. All three resolve key material by hash. A getKey result establishes registration. The applicable control record or grant establishes what that key can do.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §4, §5

## Slide 7: The 60-byte proxy VerificationScript

B holds the account ID. Rotation preserves the native target, call convention and all 60 bytes.

- A   0–1   ·   2 B · Push 20 bytes · 0C 14
- B   2–21   ·   20 B · Account ID · accountId[20]
- C   22–24   ·   3 B · Pack arguments, read only · 12 C0 15
- D   25–32   ·   8 B · Push method verify · 0C 06 76 65 72 69 66 79
- E   33–54   ·   22 B · Push native target · 0C 14 ‖ coreHash[20]
- F   55–59   ·   5 B · System.Contract.Call · 41 62 7D 5B 52

```text
0c14304ff3eefb36ed085b8f785dca5dc3afd7fcfe2c12c0150c067665726966790c148480150c393799ced53e53c5fa7e7d22f0c38d3941627d5b52
```

Offsets are inclusive from zero. The script hash excludes the 0x3C prefix and proof.

### Narration

Read the verification script from left to right. In A, 0C is PUSHDATA1 and 14 encodes a length of 20. B holds the original accountId. In C, PUSH2 and PACK combine that identifier with the proof already on the stack. PUSH5 selects read-only call flags.

Bytes 27–32 spell verify. Bytes 35–54 hold the service hash. F invokes System.Contract.Call. Future releases must retain this target, method, argument order, read-only flags and Boolean return to keep the address usable. This separate test vector gives address NcPhtxey1bKhrn31BFPXd8xnpFFQhuavov.

**Sources**

- protocol/neps/nep-smartaccount-verification-script.md

## Slide 8: One transaction can open and pay

Supply initialPublicKey once. Fund the address with GAS or use a funded sponsor at Signers[0].

- Read getAccount · Is the single-key account registered?
- First use · 0x01 · Send scheme, key and signature
- Open and pay · Run bootstrapAccount before transfer
- Registered · 0x00 · Send tag and signature
- Pay directly · Verify with the stored key

Check execution with confirmGasPayment. Look up the original transaction before retrying.

### Narration

The wallet builds a plan with prepareSingleKeyGasPayment and checks fees with checkBudget. Suppose it finds no control record. It first checks for a pending opening and places bootstrapAccount at the start of the script. Verification checks identity, signature and absence of an existing account. Multiple nodes can repeat that step without creating an account.

Application verifies again before writing control and address records. A FAULT rolls back state changes. Even when AccountCreated is present, match sender, recipient and amount on the GAS Transfer. Track submission, creation and settlement separately so an RPC timeout does not prompt a second payment.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §4, §5

## Slide 9: A later payment saves 1,953 invocation bytes

For ML-DSA-65 a single minimal push adds three bytes around the proof.

- 1,953 B · saved on each later invocation
- Open 0x01 · 3 + 1 + 1 + 1,952 + 3,309 = 5,266 B
- Pay 0x00 · 3 + 1 + 3,309 = 3,313 B
- Difference · 1 B scheme + 1,952 B key

The serialized witness also shrinks by 1,953 B after opening.

### Narration

Hold the signature at 3,309 bytes. Both proofs have a one-byte tag. Opening must also demonstrate which scheme and public key produce the initial ID. Once these are registered, a node can resolve both locally. Later invocations save 1,953 B.

With both scripts and their length prefixes, opening takes 5,330 B and later payments take 3,377 B. Both witnesses use the same verification script and prefix widths. A full transaction estimate also includes the opening call, account record and key registration.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §4, §6

## Slide 10: What a signature can authorize

Each domain binds the network, contract and account. SHA-256 yields a 32-byte digest.

- Domain · Preimage · Additional commitment
- DsaTx · 101 B · Transaction hash and account generations
- DsaAdmin · 105 B · Administrative action and payload digest
- DsaGuardian · 108 B · Guardian generation and recovery target
- DsaMsg · 134 B · Application domain hash and message digest

A login uses DsaMsg. Show the application identity and requested purpose.

### Narration

For DsaTx start with the eight bytes of NeoSA/Tx and a version byte. Add the four-byte little-endian network magic, two 20-byte identities, two eight-byte big-endian counters and the 32-byte transaction hash. The total is 101 bytes. Compare field encodings before comparing digests.

For login, verifyMessage takes an appDomain of 1 to 256 bytes and a 32-byte payload hash. The application should include a fresh challenge and expiry in that payload and read current authority from getAccount. A successful check yesterday says nothing about authority after a rotation today.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §4.3

## Slide 11: Direct calls can reuse a transaction witness

A wallet calling directly and a third party forwarding an instruction present different evidence.

- Direct call · An empty authProof needs a live primary witness and CheckWitness.
- Forwarding · Supply a DsaAdmin proof covering the action and its parameters.
- Acceptance · rotateCustody always requires newSig from the incoming key.
- v1 sponsorship · Signers[0] uses None. Sponsor and user sign each transaction.

Changing fees or expiry changes the transaction hash. Collect fresh transaction signatures.

### Narration

A wallet can combine opening with setGuardians. For the eight eligible actions the native contract checks the entry frame, container, current mode and live witness. Session proofs and Oracle callbacks cannot stand in for the primary signer. An empty argument removes a duplicate proof.

Sponsorship addresses a separate question of who pays. Fix payer, signer order, fees and expiry before collecting signatures. The payer covers network and execution costs, while the proxy authorizes the business operation in its own scope. Evaluate sponsorship independently from forwarding.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §4, §5

## Slide 12: Which requests does rotation cancel?

Rotation cancels the pending threshold proposal and the recovery request

- Review · Mode and both IDs
- Approve · Current authority
- Accept · Produce newSig
- Confirm · Events and authority

The address stays the same. In threshold mode, the active quorum still signs payments.

### Narration

The incoming key signs the DsaAdmin rotation digest to produce newSig. A single-key rotation increments epoch and the next payment uses the new signer. In threshold mode the active quorum must approve. The new key replaces the fallback credential only. A wallet that switches to single signing on a change of custody fields would prepare the next payment incorrectly.

In a local four-node run the account opened at height 4, set a guardian at 5, proposed a quorum at 6 and initiated recovery at 7. Block 8 registered a different key and rotated custody. All four nodes reported ThresholdCancelled, RecoveryCancelled and CustodyRotated in order. Both cancellation IDs matched the original requests. Rotation also invalidates old sessions.

**Sources**

- tests/localchain/neo-express-governance.integration.cjs

## Slide 13: A backup needs identity and signing capability

Recover the original address first. Then check whether the device can meet the current signing rule.

- Backup · What it recovers · Remaining check
- accountId · Original 60 B proxy · Match receivingAddress
- Origin child · Initial single-key ID · Original scheme and path
- Live signer · Ability to sign with one key · Read mode and roster
- Guardian data · A route to recovery · Check quorum and request

Open in watch-only mode when the wallet can locate the account but cannot authorize it.

### Narration

A wallet supporting neo-sa-origin/v1 can recreate the original single-key ID from the origin child. A successor key on an independent hardware device has its own backup requirements. Quorum genesis also depends on the initial roster. One member cannot derive the whole identity from their key.

Compare getAccountAddress with the backup, then read account and guardian state. If only a retired credential is available, show the recovery paths already configured. Opening history cannot demonstrate current authority or appoint guardians retroactively for an account that never configured them.

**Sources**

- protocol/neps/nep-smartaccount-client-interop.md

## Slide 14: How a treasury encodes two of three signatures

The roster is sorted by key hash and indexed 0, 1, 2. Members 0 and 2 approve a payment.

- Selection · 2⁰ + 2² = 5, giving mask 0x0005
- Encoding · LE16(5) = 05 00
- Proof · 02 ‖ 05 00 ‖ sig[0] ‖ sig[2]
- Resolution · Read each selected scheme and signature width in index order.

Select exactly M members. Assemble signatures in roster order, regardless of arrival time.

### Narration

The 0x04 genesis proof carries all N public keys. Routine 0x02 authorization references the committed roster. A two-byte mask covers up to ten members. Member 2 might reply first, but the coordinating wallet must place that signature after member 0.

The node checks that unused high bits are zero and exactly M bits are set. In a mixed roster the selected descriptors determine signature boundaries. If member 0 signs with 64 bytes and member 2 with 3,309, the proof occupies 3 + 64 + 3,309 = 3,376 bytes before the outer push.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §4.2

## Slide 15: When must a quorum include a PQ signer?

All members in these examples can sign. Every quorum needs a PQ signature only when the classical count C is below M.

- Quorum · Classical · Post-quantum · Minimum PQ signatures
- 2 / 3 · 2 · 1 · 0
- 2 / 3 · 1 · 2 · 1
- 3 / 5 · 2 · 3 · 1
- 3 / 5 · 1 · 4 · 2

The minimum number of PQ signatures is max(0, M − C).

### Narration

Fill as many of the M seats as possible with classical keys. If there are at least M classical members, one entire quorum can be classical. Replacing a classical member with a PQ signer changes the guarantee only once the classical count falls below the threshold.

Report an unavailable quorum if too few members remain eligible. Assess control and recovery separately. Do not count retiring or unknown keys as active PQ. List delegation scope, algorithms and pending changes separately. Account policy alone says nothing about validator signatures.

**Sources**

- protocol/neps/nep-smartaccount-client-interop.md

## Slide 16: A mature proposal still needs execution

A proposal lands at height 100 with a three-second block interval. Delay and window each span 201,600 blocks.

- Height · Timing · Action
- 201,699 · Last waiting block · Wait
- 201,700 · At readyHeight · May call applyThreshold
- 403,300 · At endHeight · Final eligible block
- 403,301 · Past window · Propose again

Both endpoints count, giving 201,601 eligible heights.

### Narration

proposeThreshold records a candidate roster. The baseline is 40,320 blocks for each interval at 15 seconds. At creation take the larger of that baseline and the ceiling of 40,320 × 15,000 divided by milliseconds per block. Both height additions must fit UInt32. Later policy changes leave stored heights intact.

Read proposal version and current height h from one snapshot. Evaluate the next block, h + 1. Once block 403,300 is confirmed, a new submission is too late. Show both the height range and a time estimate. Eligibility alone cannot promise inclusion.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §6

## Slide 17: Who takes control and which requests expire?

M=0, N=1 names the current custody key. The quorum stays in force until execution.

- Operation · Counters advanced · Effect on pending requests
- rotateCustody · epoch · Cancel both and keep the current mode
- applyThreshold · epoch, rosterGen · Apply the proposal and cancel recovery
- finalizeRecovery · epoch, rosterGen · Return to one key and cancel the proposal
- cancelThreshold · rosterGen · Keep recovery and invalidate old sessions
- cancelRecovery · guardianGen · Keep the proposal and current sessions

Both steps check custodyKeyHash. Rotate custody first to select a different key.

### Narration

At group opening the first sorted key fills the custody slot. Only a quorum can approve a return to single control. The pending record carries a 61-byte header and a 32-byte target. Both steps require the same registered Active or Retiring custody key. The key need not sign again, so the proposal does not prove current possession.

To name someone else, first rotate custody with the quorum and the new key, then propose under the new epoch. Cancellation leaves the rotation intact. If recovery and a roster change are both ready, the first successful change cancels the other. Check events and final state.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §4.5, §5

## Slide 18: A session fee cap does not cap transfers

A delegated operator needs a target, an expiry and a per-transaction fee ceiling. Business limits need their own policy.

- Grant · grantSessionKey records a target, expiry, maxFeePerTx and an optional BoundCall call constraint.
- Proof · 0x03 ‖ sessionKeyHash32 ‖ rawSig
- Fees · NetworkFee + SystemFee ≤ maxFeePerTx
- Expiry · Both verification height and transaction expiry must fit the grant.

A business contract or guard must enforce recipient and daily spending limits. Use a BoundCall session when a fixed argument, an amount cap or a fixed recipient is required.

### Narration

Suppose a user permits 0.1 GAS in fees per transaction. A network fee of 0.03 GAS and a system fee of 0.07 GAS meet that boundary exactly. The transfer amount never enters this equation. A daily limit of 10 GAS requires a separate business rule.

A session references its 0x59 grant by key hash. The owner can call revokeSessionKey for one key or retire a generation of sessions together. A session signature covers transactions within the grant. It cannot authorize account governance or satisfy verifyMessage. A bound session's transaction script must be exactly that one call, with every push minimal.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §4.2, §5, §8

## Slide 19: The guard checks limits before the business call

For a recurring payment, CalledByGuard limits the authorized business call to the immediate hop from a named guard.

- 1   Session signer · Name the guard
- 2   Guard reads the session · Call getTxSessionKey
- 3   Guard enforces limits · Check the payee and remaining quota
- 4   Token contract · Check authority with CheckWitness

Use DirectContract when the target itself enforces all required business limits.

### Narration

DirectContract narrows authorization to a target. CalledByGuard requires every allowing WitnessRules condition to imply that the named guard is the caller. The guard reads the verified session for the transaction, accounts for usage per account and session, then calls the asset contract.

An asynchronous operation can span many blocks. By the time an Oracle response arrives, the grant may have expired, been revoked or been superseded by rotation. Recheck authorization using the original transaction link and current state. Surface an expired authorization as a distinct task outcome.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §8

## Slide 20: Guardian approval starts a recovery delay

Guardians authorize a particular successor credential. The current primary authority may cancel while the request is pending.

- Configure · setGuardians
- Request · initiateRecovery
- Monitor · getRecovery
- Finalize · finalizeRecovery

Finalization restores single custody at the same address and retires the old quorum and sessions.

### Narration

Recovery requires a guardian quorum configured in advance. The wallet checks whether guardianThresholdM is positive. Even an unconfigured account may return a structured getRecovery response with an empty roster. DsaGuardian binds the target, expiry and relevant generations.

Anyone can submit finalization inside the window. The contract still checks the recorded target and versions. The current authority can cancel with cancelRecovery. Once recovery succeeds, refresh mode, grants and pending operations before asking which delegations to establish again.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §4, §5

## Slide 21: What remains possible when a scheme retires

Rotation depends on the current authority, an eligible replacement scheme and the recovery options configured earlier.

- Account state · Available path · Wallet guidance
- Signer available · Rotate to an Active key · Verify key acceptance
- Signer lost · Configured guardians · Show the execution window
- Origin data only · Locate and inspect · Identity alone cannot sign
- No valid path · Keep records and watch · No guaranteed restoration

A migration must complete while a valid authorization path remains.

### Narration

A Retiring key may still verify under the applicable rules. New accounts and incoming custody keys require an Active scheme. If a scheme abruptly loses trust, the chain cannot infer authorship from two signatures that both verify. A persistent address supplies no additional evidence of identity.

Guardians using the same scheme or custody device may become unavailable alongside the primary key. Review these dependencies ahead of time. An emergency freeze would require separate network coordination. Routine retirement, social recovery and a wallet warning each have narrower effects.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §2, §7

## Slide 22: What it costs to register a large key

At 100,000 datoshi per byte a new ML-DSA-65 public key row costs 1.990 GAS.

- 1,990 B · billable bytes per new key row
- Storage key · 4 B contract ID + 1 B prefix + 32 B hash
- Value · 1 B scheme + 1,952 B public key
- Session extra · 57 B key + 58 B active value

Bulk revocation invalidates grants immediately. Registered public keys still occupy storage.

### Narration

Accounts can reference the same registered key without paying for another new key row. A fresh ML-DSA-65 session key every day would add roughly 2,105 raw bytes each time, or 768,325 bytes per year before indexes and write amplification.

Individual revocation reduces a session value to 25 B while retaining its generations. Expiry, rotation and bulk revocation avoid scanning the grants but leave old rows in storage. Estimate node capacity from the rate of new keys as well as the active session count.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §5, §6

## Slide 23: Why a ten-member treasury may stage registration

Opening with ten new ML-DSA-65 keys can exceed a network’s example block budget on storage alone.

- Key rows · 10 × 1.990 = 19.900 GAS
- Other records · 92 + 45 + 348 = 485 B, adding 0.485 GAS
- Opening · 20.385 GAS in storage before execution
- Staging · Use registerKey first, confirm it and estimate opening again.

Staging shifts costs. The 0x04 proof still carries every key and the required signatures.

### Narration

At the same storage price the control row, reverse index and ten-member roster occupy 92, 45 and 348 bytes respectively. If the system fee cap is 20 GAS per block, reducing the quorum cannot lower the cost of registering ten new keys. This cap is illustrative.

The wallet may register some members in advance and reprice system fees against confirmed state. A routine ten-of-ten invocation is 33,096 B. The whole transaction must still fit 102,400 B and the shared verification budget. Advance registration grants no spending rights.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §6

## Slide 24: What the formal evidence covers

Counts refer to Coq 8.18.0 proof declarations for models and selected instructions.

- Evidence · Count · Coverage
- Protocol models · 54 + 39 + 10 = 103 · Core, joint and session models; plus 42 BoundCall research proofs
- CIL proofs · 11 · Properties of selected methods
- Mutation checks · 65 · Planned deviations from the model
- Native tests · 1,724 · Current Release test results

Full compiler, runtime, NeoVM and worst-case resource coverage remain open. The BoundCall model is checked alongside 5 native fuzz tests and a 283-case differential corpus.

### Narration

The models establish state transitions under explicit assumptions. Applying a result to a running node requires a link to compiled methods, an account of runtime semantics and evidence that the node runs the inspected build. The three method comparisons cover quorum masks, push lengths and the policy clock.

Earlier models covered stable script bytes, activation, scheme retirement and the window for restoring single-key control. The 17 December 2026 run covered 1,724 native, 345 frontend and 74 SDK unit tests. Three CIL comparisons passed for the tested build. Four nodes on one host confirmed opening at height 4 and the proposal at 5. Native snapshots verified the switch at maturity.

**Sources**

- docs/engineering/VERIFICATION-AND-GATES.md
- protocol/smartaccount-native.abi.json · methods · applyThreshold, bootstrapAccount, cancelRecovery, cancelThreshold, finalizeRecovery, getAccount, getAccountAddress, getFeePlan, getKey, getProtocolInfo, getRecovery, getSchemeInfo, getSessionKey, getTxSessionKey, grantSessionKey, hasUsedFeePlan, initiateRecovery, proposeThreshold, registerKey, revokeAllSessions, revokeFeePlan, revokeSessionKey, rotateCustody, setFeePlan, setGuardians, verify, verifyMessage
- protocol/smartaccount-native.abi.json · events · KeyRegistered, AccountCreated, CustodyRotated, ThresholdProposed, ThresholdApplied, ThresholdCancelled, SessionKeyGranted, SessionKeyRevoked, AllSessionsRevoked, GuardiansUpdated, RecoveryInitiated, RecoveryFinalized, RecoveryCancelled

## Slide 25: When a wallet may offer account creation

A node that returns protocol parameters gives the wallet a starting point for network checks.

- Network · Check network magic, genesis hash and profile digest.
- Activation · HF_Iara activates the registry, accounts and fee plans at H.
- Parent state · Open or set a plan at H + 1. Use that plan from H + 2.
- Settlement · Check creation, current authority and the business result.

With genesis deployment, opening and plan installation can start in block 1. Plan use starts in block 2.

### Narration

A service first deployed during H is present in the parent of the next block. A network without HF_Iara cannot open an account. Check getProtocolInfo and getSchemeInfo, then plan dates, remaining budget and the sponsor balance.

Explain the proxy and registration cost when a long-lived receiving address is created. Later algorithm changes, quorum adoption and recovery can all preserve that identity. After each operation, read the resulting state before offering the next action.

**Sources**

- protocol/NEO_SmartAccount_Protocol.md §7, §9

## Slide 26: Users sign with their existing accounts

Sponsors select addresses, contract version, method, data and uses per address.

- 1   Sponsor · Sets terms and budget
- 2   Wallet · Shows action and fee
- 3   User · Signs the transaction
- 4   Validators · Check execution

0x05 pays fees only. No forwarding or script loading. Openings under 03, 04, 08 and 09 qualify.

### Narration

Four of Iara’s 27 methods manage or query Paymaster plans. A plan may be public or list up to 64 addresses. Traditional accounts and SmartAccounts can sign. Plans pin the deployment ID, revision and data. The perUser limit counts successes by address.

Signers[0] uses scope None and a 65 B witness with invocation 0C 01 05. The signed transaction binds planId and calls claim with flags 0x0B. A contract update needs a new plan. The first 105 B of an opening bind bootstrapAccount and planId. Mandatory migration requires the source signature.

**Sources**

- protocol/neps/nep-smartaccount-paymaster.md

## Slide 27: Only successful actions consume the budget

Each case starts with 600 GAS. The fee is 4 GAS. The approved method must return Boolean true.

- Trial result · Candidate block · Sponsor settlement
- Eligible user succeeds · Eligible for inclusion · 596 GAS left, one use recorded
- Call forwarding · Invalid candidate block · 0 GAS, budget and quota unchanged
- Opening and transfer pass · Eligible for inclusion · 596 GAS left, one use recorded
- Failed transfer or FAULT · Invalid candidate block · 0 GAS, budget and quota unchanged

Validators reject the full candidate. The proposer must check the rebuilt block from its parent.

### Narration

Validators execute the ordered block on an isolated snapshot. Local functions may run. Forwarding and dynamic script loading invalidate the trial. Each sponsored action must reach HALT. Check the exact opening scheme and key hash in AccountCreated. Migration requires true, ASSERT and a matching Transfer event.

An earlier four-node trial budgeted 18 GAS at 6 GAS per claim. A succeeded twice. A third claim failed and B used the final slot. Plans distinguish opening alone, optional transfer and mandatory migration. An ordinary included fault still costs fees. Get consent before switching payers.

**Sources**

- protocol/neps/nep-smartaccount-paymaster.md
