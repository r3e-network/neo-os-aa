# Paymaster fee witness admission

Paymaster lets users sign their own application calls while a sponsor covers the fees. Account opening and migration use the same payer proof. The payer never authorizes an asset transfer through that proof.

The [local sponsorship rules](PAYMASTER-SCOPES.md) extend the [fee sponsorship draft](../../protocol/neps/nep-smartaccount-paymaster.md). The experimental overlay uses `-p:EnablePaymaster=true` and `SMARTACCOUNT_PAYMASTER`. Networks must separately configure `HF_Paymaster`. The v1 ABI, ordinary payment rules, 60-byte proxy, account identity, signing digest and key registry stay unchanged. Use the matching node version throughout an isolated network.

## Admission checks

| Check | Expected result |
| --- | --- |
| Default v1 build, no activation configured or transaction expiry before activation | Reject the fee tag statically |
| Candidate before activation, or service absent in the committed parent | Reject, including a block that first installs the service |
| Plan created in the candidate itself | Reject its use until the plan is visible in the parent |
| Current plan and matching script | Check every witness, authority counter, limit and ordinary N3 rule |
| Wrong beneficiary, source, target version, method, arguments, scope or plan commitment | Reject with no fee or usage change |
| Application signer has already used the plan | Check the actual successful count against `perUser`. The Boolean usage query only means the signer has used it at least once |
| Opening ID already used under this plan | Reject a second use |
| All admission checks pass | Require a successful ordered block trial before settlement |

Use version 0 without attributes. Signers must be distinct. Slot 0 is the sponsor's existing SmartAccount with scope `None`. The invocation is exactly `0C 01 05`. The witness occupies 65 serialized bytes including both length fields and the original proxy. Only its Verification entry may accept this proof. It grants no authority for messages, sessions, governance or application transfers.

## Application calls

Mode 3 has exactly two signers. Slot 1 uses `CalledByEntry` with a traditional signature, multisignature or a registered SmartAccount's current owner or quorum. Session delegation is ineligible. The signer can use an existing address with no opening operation or mandatory change of signature scheme.

The signed script starts with `0C 20 <planId32> 45`, a 35-byte push and drop. Push the fixed data first if present, then the 20-byte script hash of signer 1. Pack the arguments in call order with that signer first. Invoke the specified deployed non-native contract and method once with `0x0B` and end with `ASSERT`. Use minimal pushes and no trailing instructions. The target receives state and notification permissions without `AllowCall`. The method accepts a Hash160 and, if specified, an exact ByteArray of 1 to 64 bytes. Zero data length selects the one-argument method.

For example, calling **claim** with fixed campaign bytes `07 01` gives the following 99-byte script. The call flags have value `0x0B`. NeoVM uses opcode `0x1B` (PUSH11) to push that value. Without the second argument omit `0C 02 07 01` and use `11 C0 1B` for a one-element array.

```text
0C 20 <planId32> 45
0C 02 07 01
0C 14 <actor20>
12 C0 1B
0C 05 63 6C 61 69 6D
0C 14 <target20>
41 62 7D 5B 52 39
```

Check target hash, positive deployment ID, update counter and ABI at plan installation, in the committed parent and immediately before execution. The method must return NeoVM Boolean `true` before the assertion consumes it. Integer 1 is insufficient. A successful return cannot establish the business value of an action or the delivery of an off-chain service.

## Opening and migration

For modes 0 through 2, slot 1 is the new proxy with `CalledByEntry`, single-key opening proof `0x01` and Active ML-DSA-65. The canonical 70-byte opening prefix precedes `0C 20 <planId32> 45`, giving a 105-byte script for opening alone. Mode 0 forbids migration, mode 1 allows it and mode 2 requires it. Only a migration adds a third signer. Slot 2 uses `CalledByEntry` and the same permitted signing forms as an application user.

Migration keeps the original transfer script. Append exactly one canonical transfer from slot 2 to the new proxy with null data and `ASSERT`. One unit adds 87 bytes. Amounts 16, 17 and 128 use `20`, `00 11` and `01 80 00`. Enforce the token and inclusive range. Only mode 2 may add `0x40` to require a particular source. Match the native account creation event. A migration also requires a Boolean true result, a passing assertion and a matching Transfer event from the specified token for this source, proxy and amount.

## Shared execution and charging rules

Any mode can add `0x80` to select 1 to 64 distinct beneficiary addresses. For openings match the new proxy hash against the list and use the account ID for the single-use record. For applications use signer 1's address for both checks. The [plan interface](PAYMASTER-PLAN-API.md) defines the wire format and limits.

During application and migration execution, check the target from initialization onward. Allow branches and internal functions in that script. Reject external calls, tokenized calls, dynamic script loading, callbacks and reentry, even if the contract catches an error. Entry script matching alone cannot establish this boundary.

The [node's C# witness helpers](../../contracts/native/SmartAccount/SmartAccount.FeeWitness.cs) are internal and have no v1 ABI entries. **IsFeeWitness(tx)** routes the payer tag without approving it. **TryGetSponsorship(settings, snapshot, height, tx, out claim)** checks the signed template, eligibility, plan and transaction limits against the parent snapshot. The claim identifies the sponsor, plan and beneficiary. An [application claim](../../contracts/native/SmartAccount/SmartAccount.FeeScopes.cs) carries the target, method and fixed data. Opening claims include the opening key hash and any token, source and amount. A plain opening omits the token and source and uses zero amount. The standard transaction path still verifies witnesses, policy, validity window, balances and charges.

Check arithmetic bounds before addition. A 6 GAS fee fits a 6 GAS cap and a remaining budget of 6 GAS on the last eligible block when expiry equals that height and all counts allow it. One additional datoshi or a later expiry fails. Quotes and read-only checks reserve nothing. The fee witness pays for proxy dispatch and the proof push without an additional sponsor signature check. Pricing remains experimental.

Aggregate all fees payable by the sponsor, including ordinary transactions. The isolated trial checks the plan's remaining budget and total count, then each subject's allowance as the block progresses. Every sponsored transaction must halt successfully and satisfy its result checks. Failure invalidates the candidate. Discard all trial writes, charges, usage and notifications. Rebuild and revalidate from the parent before proposing a different block. A committed block charges each fee once. Ordinary fault accounting stays unchanged. Wallets must obtain fresh consent before changing the plan, payer or signed transaction, including a switch to self-payment.

## Reproduction

Use the [verification setup](VERIFICATION-AND-GATES.md) with an isolated candidate core and artifact directory. Run `dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release -p:EnablePaymaster=true --filter FullyQualifiedName~UT_FeeWitness`. Repeat the existing `UT_SmartAccount_BootstrapAndVerify` tests without the build option for the inactive v1 control. These local commands do not activate any public network.
