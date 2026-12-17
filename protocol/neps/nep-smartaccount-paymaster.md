```text
NEP: <to be assigned>
Title: SmartAccount Fee Sponsorship (Paymaster)
Author: Jimmy Liao
Discussions-To: https://github.com/neo-project/proposals/issues/262
Status: Draft
Type: Standard
Created: 2026-12-13
```

## Abstract

A SmartAccount owner can pay the Neo N3 fees for users of an application. The sponsor approves a revocable plan that names a contract revision, a method and its arguments. Users can sign with their existing accounts. The plan limits the fee per transaction, total spending, the number of transactions and the number of uses per signer. A sponsor can also fund account openings, with or without a transfer to the new address.

This proposal adds a fee witness and a block validity rule. A sponsored transaction can enter a block only if the specified operation succeeds. A failed attempt consumes no GAS, budget or use under the plan. A user can therefore participate with zero GAS and no fee advance.

## Motivation

An application may want to pay for a particular action, such as a user claiming a campaign benefit. On Neo N3 the first signer pays the system and network fees. Scope `None` withholds application authority from that signer, but a conventional payer still signs each transaction. A standing plan lets the operator approve the campaign once while each user retains control of their own actions.

N3 charges fees before application execution. A claim may stop being available between a wallet simulation and inclusion, or a migration source may spend its balance first. A sponsor that agrees to pay for completed operations needs the result checked in the actual block order before validators accept the block.

## Specification

The key words MUST, MUST NOT, SHOULD and MAY follow RFC 2119. This proposal extends the [SmartAccount service](https://github.com/neo-project/proposals/pull/252) and its [verification script](https://github.com/neo-project/proposals/pull/259). Scheme identifiers and status follow the [signature registry](https://github.com/neo-project/proposals/pull/251).

### Activation

The network MUST configure one height `H` for `HF_Iara`. The registry and the 27 SmartAccount methods, including the four fee-plan methods, activate together. With no configured height, or below it, the service is unavailable and the sponsor proof tag `0x05` MUST be rejected.

Nodes MUST find the service in the committed parent state. After first deployment at H, the earliest eligible opening or plan installation is at `H + 1`, including block 1 for a genesis deployment. A plan must itself be committed before use. A plan installed at that first opportunity can pay for an eligible transaction from `H + 2`. Sponsor authority, funding and plan restrictions apply independently.

The underlying account profile has digest `7c9cab4742361dbffa002121bef8d42fd58c760a329276038f58ce4980d6159e`. The digest alone does not signal support. Wallets MUST check the network's activation rules and the native manifest at the parent block.

### Fee plans

Each sponsor has at most one current plan. A plan covers one application action or one form of account opening. The following methods belong to the extension.

| Method | Result | Effect |
| --- | --- | --- |
| `setFeePlan(sponsorId, expectedId, terms)` | ByteArray | Install or replace the plan and return its 32-byte ID. |
| `revokeFeePlan(sponsorId, expectedId)` | Void | Remove the matching current plan. |
| `getFeePlan(sponsorId)` | Array | Return `[planId, terms, epoch, rosterGen, remainingFee, remainingCount]` or an empty array. |
| `hasUsedFeePlan(sponsorId, planId, accountId)` | Boolean | Return true if this current plan has paid for the subject at least once. |

The arguments `sponsorId` and `accountId` are nonzero Hash160 values. The former identifies the sponsor's SmartAccount. The latter names the usage subject defined below. Other arguments have type ByteArray. The two queries are safe and require `ReadStates`. The two management calls require `All`. A mismatched or absent plan yields false for the usage query. For an application plan a true result does not establish that the signer has exhausted its allowance.

A management transaction MUST use version 0, no attributes and exactly one direct call to the requested method with call flags `All`. The sponsor signs with scope `CalledByEntry`. The sponsor MUST authorize it with its current single key or threshold quorum using the account service's transaction witness. Session and fee witnesses cannot manage a plan. The service checks authority again at execution. Invalid arguments, a stale plan ID or a failed authorization check MUST fault the call without changing the plan.

`expectedId` MUST match the current plan ID. Only creation accepts an empty value and requires no current plan. A plan expires when the block height exceeds `end`. Expired plans and plans whose recorded `epoch` or `rosterGen` differs from the sponsor's current record are absent. A future start height does not prevent revocation. An exhausted plan remains queryable until expiry, revocation or replacement. A replacement starts with its own budget and usage records.

### Plan encoding

The first 29 bytes of `terms` are common to all plans. The fields below use zero-based offsets. Integers in `terms` are unsigned and little-endian. One GAS equals 100,000,000 datoshi. Hashes use wire order throughout.

| Offset | Bytes | Field | Constraint |
| ---: | ---: | --- | --- |
| 0 | 1 | mode | Base mode and restrictions as defined below |
| 1 | 4 | start | First eligible height, inclusive |
| 5 | 4 | end | Last eligible height, at least start and later than the management block |
| 9 | 8 | cap | Maximum total fee per transaction |
| 17 | 8 | budget | Maximum total fees for the plan |
| 25 | 4 | count | Maximum number of successful sponsored transactions |

Require `1 <= cap, budget <= 2^63 - 1` and `count >= 1`. On installation set `remainingFee` to `budget` and `remainingCount` to `count`. Fees come directly from the sponsor's existing GAS balance. Installation does not lock GAS.

Bits 0 and 1 select the base mode. Bit 6 binds a single transfer source and is valid only with base mode 2. Bit 7 requires an address list. Bits 2 through 5 MUST be zero. These are the only valid mode bytes. A public plan admits any address that satisfies the remaining conditions.

| Mode byte | Sponsored operation | Transfer source | Eligible address |
| --- | --- | --- | --- |
| `0x00` | Opening alone | None | Any new proxy |
| `0x80` | Opening alone | None | Listed new proxy |
| `0x01` | Opening with optional transfer | Any if used | Any new proxy |
| `0x81` | Opening with optional transfer | Any if used | Listed new proxy |
| `0x02` | Opening with required transfer | Any | Any new proxy |
| `0x42` | Opening with required transfer | Specified | Any new proxy |
| `0x82` | Opening with required transfer | Any | Listed new proxy |
| `0xC2` | Opening with required transfer | Specified | Listed new proxy |
| `0x03` | Application action | None | Any actor |
| `0x83` | Application action | None | Listed actor |

#### Opening and migration

Base mode 0 has no additional fields before the address list. Base modes 1 and 2 append the following fields. The range is inclusive and MUST satisfy `1 <= minimum <= maximum <= 2^255 - 1`.

| Offset | Bytes | Field | Constraint |
| ---: | ---: | --- | --- |
| 29 | 20 | token | Nonzero NEP-17 contract hash |
| 49 | 32 | minimum | Minimum transfer in the token's smallest unit |
| 81 | 32 | maximum | Maximum transfer in the same unit |
| 113 | 20 | source | Nonzero source script hash, present only if bit 6 is set |

#### Application action

Base mode 3 appends the following fields directly to the common header. It has no opening or transfer fields.

| Offset | Bytes | Field | Constraint |
| ---: | ---: | --- | --- |
| 29 | 20 | target | Script hash of the deployed application |
| 49 | 4 | deploymentId | Positive deployment ID |
| 53 | 2 | updateCounter | Contract update counter |
| 55 | 4 | perUser | Maximum successful actions for each signer, `1 <= perUser <= count` |
| 59 | 1 | methodLength | Method length `m` from 1 to 32 |
| 60 | m | method | ASCII matching `[A-Za-z][A-Za-z0-9_]*` in full |
| 60 + m | 1 | dataLength | Fixed argument length `d` from 0 to 64 |
| 61 + m | d | data | Exact argument bytes, absent when `d = 0` |

The target MUST resolve to the specified deployment ID and update counter. Its public ABI MUST declare the named method with parameters `(Hash160)` for `d = 0` or `(Hash160, ByteArray)` for `d > 0` and return type Boolean. A zero length omits the second argument entirely.

Check the deployment, revision and ABI when executing `setFeePlan`, against the committed parent for each use, and again immediately before executing the sponsored transaction in block order. An invalid installation MUST fault without replacing the current plan. A change of deployment or revision requires a new plan for the changed target.

#### Address list and usage

If bit 7 is set, append 1 to 64 distinct nonzero 20-byte script hashes in strictly increasing lexicographic order of their wire bytes. The list occupies the entire suffix, with no count or padding. The address in the following table MUST appear in the list. If bit 7 is clear, the suffix MUST be empty. The service MUST reject malformed terms, including unsupported modes, out-of-range fields, incomplete entries and trailing bytes.

| Base mode | Address tested against the list | Usage subject passed as `accountId` | Limit per plan |
| --- | --- | --- | --- |
| 0, 1, 2 | New proxy script hash | Opening account ID | One successful opening |
| 3 | Actor's script hash at signer index 1 | Same actor script hash | `perUser` successful actions |

Keep one record per `sponsorId20 || subject20`. For an application, store `planId32 || LE32(successfulCount)`. The count is zero for an absent record or a different plan ID. For openings the matching plan ID alone establishes a single successful use. A replacement begins with zero uses for each subject, even if its terms are identical.

#### Plan identifier

Compute the plan ID once on creation or replacement. The input to SHA-256 is 106 bytes. The two authority counters use the account service's big-endian convention. `adminTxHash` is the N3 hash of the management transaction, which commits to the full terms.

```text
planId = SHA256(
    ASCII("NeoSA/FeePlan") || 01 || LE32(networkMagic) ||
    core20 || sponsorId20 || BE64(epoch) || BE64(rosterGen) || adminTxHash32
)
```

### Transaction and witness

A sponsored transaction MUST use version 0 and have no attributes. Signers MUST be distinct and appear in the following order. Select exactly one row at index 1. Index 2 is present if and only if the opening includes a transfer.

| Index | Account | Scope | Witness |
| ---: | --- | --- | --- |
| 0 | Sponsor's SmartAccount script hash | None | Fee witness |
| 1 | New proxy in modes 0, 1 and 2 | CalledByEntry | Single-key opening proof `0x01` with an Active post-quantum scheme (`03`, `04`, `08` or `09` at Iara) |
| 1 | Actor in mode 3 | CalledByEntry | Actor authorization |
| 2 | Token source when transferring | CalledByEntry | Source authorization |

The actor and transfer source MUST each use a standard N3 signature or multisignature, or an existing SmartAccount's owner or threshold quorum proof. Session proofs, opening proofs and arbitrary contract witnesses are ineligible for these roles. Nodes MUST validate all witnesses under the applicable N3 and SmartAccount rules.

For an opening, resolve the exact scheme in the proof and require its registered key and signature lengths. Recompute `keyHash = SHA256(U8(schemeId) || publicKey)` and verify the opening signature using that scheme. The opening, fee witness and any migration source share the transaction size, verification and fee limits. A plan does not waive these checks.

The sponsor uses its existing 60-byte verification script. Its invocation script is exactly `0C 01 05`, a minimal push of the single byte `05`. The serialized witness is `03 0C 01 05 3C` followed by the verification script, 65 bytes in all. The verifier MUST reject this proof in every other position and context. It conveys no application authority, including through `CheckWitness`, and cannot authorize a message or an account change.

The signed entry script MUST match the applicable template below exactly. Each push MUST use its minimal encoding. No additional instructions or user-supplied scripts are allowed. Offsets start at zero. Quoted names are ASCII. `core20` is the native SmartAccount hash in wire order.

#### Opening script

```text
  0  0C 14 <accountId20> 11 C0 1F 0C 10 "bootstrapAccount" 0C 14 <core20> 41 62 7D 5B 52
 70  0C 20 <planId32> 45
105  [0B <amount> 0C 14 <newProxy20> 0C 14 <source20> 14 C0 1F
      0C 08 "transfer" 0C 14 <token20> 41 62 7D 5B 52 39]
```

The brackets enclose `transfer(source, newProxy, amount, null)` followed by `ASSERT`. This suffix is forbidden in mode 0, optional in mode 1 and mandatory in mode 2. Encode the amount using `PUSH1` through `PUSH16` where possible, otherwise the shortest signed little-endian NeoVM integer push. The contract and amount MUST match the plan's token and inclusive range. The destination MUST equal signer 1's script hash. The source MUST equal signer 2's script hash and, when bit 6 is set, the source in the plan.

The 35 bytes at offset 70 push the plan ID and drop it. This commits the signed transaction to the plan without changing the opening call or its stack result. The opening ID MUST match the witness and MUST be unregistered in the parent state.

#### Application script

Mode 3 requires exactly two signers. The script commits to the plan first, then invokes the approved method once with signer 1's script hash as its first argument.

```text
0C 20 <planId32> 45
[0C <dataLength> <data>]
0C 14 <actor20> <arity> C0 1B 0C <methodLength> <method>
0C 14 <target20> 41 62 7D 5B 52 39
```

For one argument omit the bracketed push and use `11` (`PUSH1`) for `<arity>`. For two arguments push the plan's exact data before the actor and use `12` (`PUSH2`). Both length fields occupy one byte. The target and method MUST match the plan. After `PACK`, opcode `1B` (`PUSH11`) supplies call flags `0x0B`, enabling state reads, state writes and notifications without `AllowCall`. The final opcode is `ASSERT`.

#### Execution boundary

For both the application method and the migration transfer, validators MUST enforce the execution boundary from target initialization through return. The migration template retains its original call flags. Execution within the target may branch and invoke internal functions of the same script. External contract calls, tokenized calls (`CALLT`), dynamic script loading, callbacks and reentry are forbidden. An attempted forbidden operation invalidates the trial even if the contract catches an exception. Checking the entry script alone is insufficient.

A deployed application or token MUST NOT execute `System.Contract.CallNative` directly. Validators MUST reject that attempt before dispatch. The native implementation of a call already specified by the template, such as SmartAccount bootstrap or a native GAS transfer, may use its own dispatch stub. Neo N3 resolves the stub by the executing script hash. The version argument does not select a contract.

### Admission and settlement

For each candidate block, use its height `h` and committed parent state. Management actions in the candidate cannot authorize or cancel sponsorship for that same block.

1. Check the sponsor, plan ID, authority counters, applicable restrictions and signed script. Require `start <= h <= ValidUntilBlock <= end`. Compute `fee = SystemFee + NetworkFee` with nonnegative operands and require `1 <= fee <= cap`. Reject overflow.
2. Sum all requests for each plan in the candidate. The fee sum MUST fit `remainingFee` and the number of requests MUST fit `remainingCount`. For each subject, committed uses plus requests in this block MUST fit that subject's limit. For each sponsor, its parent GAS balance MUST cover all fees payable from that balance in the block, including ordinary transactions. Incoming transfers in the candidate cannot fund this check.
3. Before approval the proposer and each validator MUST execute the entire candidate on an isolated copy of the parent state. Use the actual block context, ordinary N3 fee processing, transaction order, execution limits and state transitions. Each trial debit MUST check the plan and individual limits against the updated trial state, charge the fee, reduce `remainingFee` by that amount, decrement `remainingCount` and increment the subject's usage by one. Management calls check the current authority and expected plan ID at execution, taking preceding calls into account.
4. Every sponsored transaction MUST finish in `HALT`. In modes 0 through 2 the requested account MUST be created and the native service MUST emit `AccountCreated(accountId, newProxy, schemeId, keyHash)` matching the exact scheme and key in the opening proof in that transaction. For a transfer or application action the selected call MUST return the NeoVM Boolean `true` before `ASSERT` consumes it. The assertion MUST pass. A transfer additionally requires at least one `Transfer(source, newProxy, amount)` notification from the selected NEP-17 contract in that call matching all three arguments exactly.
5. A failed check invalidates the entire candidate. Discard its state and notifications. A proposer removing a transaction MUST validate the rebuilt candidate from the parent. A node MUST NOT silently omit a transaction from a received block.
6. Commit only the accepted block. Committing the trial state MUST NOT repeat the GAS debit or any plan update. A trial result may be reused only for the identical parent state and full candidate, including witnesses. Block import and replay MUST enforce the same rules.

Rejection leaves balances, registrations, plan counters and usage unchanged. Users may sign a corrected request. Mempool reservations and quotes are provisional. Nodes SHOULD release reservations on eviction and recheck them when the parent changes.

Wallets SHOULD require an explicit choice to make a plan public. Before signing, wallets MUST show the sponsor, user, total fee, remaining budget and expiry, as well as any source, asset movement and amount bounds. For application actions show the target, deployment ID, update counter, method, fixed data and per-signer limit. A wallet MUST obtain new consent before changing the payer or plan, including a switch to self-payment.

## Rationale

The transaction hash excludes witnesses. A plan reference carried only in the fee witness would leave the user unable to sign for a particular plan. The script commitment also distinguishes two plans with identical terms.

An application assertion can roll back state changes. It cannot undo the ordinary fee debit. Making success a block validity condition allows a user to start with zero GAS and requires no party to advance a fee. A wallet simulation alone cannot account for earlier transactions in the same block.

Binding a target revision and fixed arguments lets a sponsor select a specific application action such as `claim(user, campaign)`. A change to the campaign or deployment requires renewed sponsor approval. The sponsor still relies on the chosen method's business logic and the token's accounting. A true result cannot establish delivery of an off-chain service. An address limit cannot establish that applicants are distinct people.

The address list bounds the number of comparisons at 64. Each successful action updates one subject's usage. The execution boundary excludes applications that require downstream calls. Trial execution adds work before consensus, and invalid candidates consume execution time without paying fees.

## Backwards Compatibility

Activation changes block validity and requires a coordinated node upgrade. The account ABI includes four fee methods and one fee-only proof tag. It preserves existing account IDs, verification scripts, signing domains and the original discovery tuple. Existing payer witnesses retain their behavior. An ordinary transaction that faults after inclusion still pays its fees, even in a block containing sponsored actions.

The public opening and optional migration encodings retain their original 29-byte and 113-byte terms. Earlier experimental nodes do not implement the additional modes, signer restrictions or execution boundary. Networks running those builds must coordinate an upgrade before accepting this revision. Applications requiring downstream calls cannot use this profile.

## Test Cases

Use wire-order hex. The following mode 0 terms authorize heights 1,000,001 through 1,100,000, a 6 GAS cap, a 600 GAS budget and 100 openings.

```text
terms = 0041420f00e0c810000046c32300000000005847f80d00000064000000
```

For the following independent serialization vector, repeat the indicated byte to obtain the sponsor ID and management hash. The example management hash is a fixed input, independent of the preceding terms. Use one SHA-256 pass for each digest.

```text
networkMagic = 860833102
core20       = 8480150c393799ced53e53c5fa7e7d22f0c38d39
sponsorId20  = 53 repeated 20 times
epoch        = 2
rosterGen    = 1
adminTxHash  = 67 repeated 32 times
accountId20  = 5164dfb10849d7e275b05be7e4babec47c9f5cbb
planId       = 9e25c3d7c26a8e6aa0ab73b967a43e45d7b0243e4b14b51caf102d836c06a593
SHA256(script without transfer) = a549f6a04b221b0cdd4ed5e02a65b85f102bc127253d3a09ef5c4acfa6224d20
SHA256(serialized fee witness)  = a1eb29cc28c15acb23059d126ff8e756dc764f2a24a79a519bf249e1d0bce1bf
```

For the transfer form, append a transfer of one datoshi to the preceding script using the following wire values. In this example, `token20` is the GAS contract hash `gasHash20`. The resulting script is 192 bytes. For comparison, amounts 16, 17 and 128 have the respective NeoVM encodings `20`, `00 11` and `01 80 00` in hex.

```text
gasHash20  = cf76e28bd0062c4a478ee35561011319f3cfa4d2
source20   = 11b7272a59582d7ef17124d67e55b6b6e9e4a01b
newProxy20 = 82dca65891695c1d0681c76091a18ecfc4ab6382
SHA256(script with transfer) = 606294079a5158ff14f84eb66fa3c7a431918ed8fd0023f6d7812f8cc28836b7
```

For the following scope vectors retain bytes 1 through 28 of `terms` above. Use mode byte `0xC2` for a mandatory migration with `gasHash20`, minimum 1 and maximum 128 in the token's smallest unit, source `source20` and sole invitee `newProxy20`. The result is 153 bytes.

For both application vectors use `target20` consisting of byte `54` repeated 20 times, deployment ID `0x01020304`, update counter `0x0506`, method `claim` and actor `source20`. The public vector uses mode byte `0x03`, `perUser = 3` and one argument. The invited vector uses `0x83`, `perUser = 1`, data `07 01` and the actor as its sole invitee. Terms are 66 and 88 bytes respectively. For script serialization only, reuse the fixed `planId` above. The scripts are 95 and 99 bytes respectively. A live installation derives its own ID from the actual management transaction.

```text
SHA256(migration terms)       = 404f22b8b0737b3669852b8b4a19619432372c03a46728d11e45c1701c34252a
SHA256(public action terms)   = 8ffa4f2aad7d498d63c2e999a2bc247b763bb76e95aac8870833fdcde1311800
SHA256(public action script)  = 9a1e22c863593931babe7b72385f1fe5f7869c2f713fd09a17689dec99e0a959
SHA256(invited action terms)  = 8ed5e838f7083d389cec3cb93acae3c657b4fcb6cbab34e738fc47fdccbd4328
SHA256(invited action script) = eb79919c22579e86118241af68c46665ce9d2a2f6c01bdcfe60a6ce41611e300
```

Unless stated otherwise, assume valid signatures, a current plan, sufficient funds and an eligible user.

| Case | Expected result |
| --- | --- |
| Extension absent from the parent at activation | Reject the fee witness. |
| Plan creation and first use in the same block | Reject use of the new plan. |
| Source bit on mode 1, any reserved bit or extra terms bytes | Fault installation. Keep the previous plan. |
| List bit set with 0 or 65 entries, a zero hash, a duplicate or unsorted hashes | Fault installation. A strictly ordered list of 64 nonzero entries fits. |
| Opening ID listed in place of the distinct new proxy hash | Reject the opening. |
| Opening alone under mode 1 or mode 2 | Accept under mode 1. Reject under mode 2. |
| Mode `0xC2` with a listed proxy but a different source | Reject. |
| Missing target, mismatched ABI or revision at installation | Fault installation. |
| Empty method, initial underscore, 33-byte method or 65-byte data | Fault installation. A valid 32-byte name and 64-byte argument fit. |
| Target updated before the candidate or earlier in the same block | Reject the sponsored use in the parent check or the pre-execution check respectively. |
| Mode 3 with a third signer, an unlisted actor on an invited plan, changed method, different fixed bytes or substituted actor argument | Reject. |
| Application uses `PUSH15` for call flags or supplies an empty second argument for `d = 0` | Reject. |
| Target attempts a downstream call during initialization and catches the error | Reject the candidate. |
| Method returns Boolean false, integer 1 or faults | Reject the candidate. No charge or usage. |
| `perUser` zero or above `count` | Fault installation. Equality with `count` is valid. |
| `perUser = 3` and one prior use by the actor | Usage query is true. Two more successful actions fit in one block. A third in that block invalidates the candidate. |
| Opening at the last eligible height, fee equal to the cap | Accept if the transaction expires at that height. |
| Extra proof byte, different plan ID, unexpected signer or trailing instruction | Reject. |
| Application or deployed token attempts direct native dispatch | Reject the trial. A native GAS transfer through the migration template remains eligible. |
| Two fees of 6 GAS each against 10 GAS remaining | Reject the candidate. Fees of 6 and 4 GAS fit. |
| Duplicate opening account ID, or reuse after a committed opening | Reject. |
| Opening faults, transfer returns false or the matching event is absent | Reject the candidate. No charge or quota use. |
| A valid revocation and an opening under the old plan in the same block | Evaluate sponsorship against the parent. The next block cannot use that plan. |
| Ordinary application fault alongside a successful sponsored opening | Apply ordinary fault accounting and charge the plan for the opening only. |

For an ordering test, give one source 2 GAS and no other debits. Use two distinct new accounts and a mode 1 plan allowing GAS transfers of 1 and 2 GAS. Both transfers would pass individually. In that order, the second fails. Neither transaction may be committed from this candidate. Rebuild with the first alone at a fee of 4 GAS. On acceptance, the source has 1 GAS, the first new account has 1 GAS, the other remains unopened and a 600 GAS plan with 100 openings has 596 GAS and 99 openings left.

## Implementations

The experimental implementation uses the Iara schedule. Earlier local four-validator trials used an independently activated prototype. Those trials do not establish conformance to this revision. Before deployment, measure candidate execution under consensus limits and agree on pricing and the retention of usage records.
