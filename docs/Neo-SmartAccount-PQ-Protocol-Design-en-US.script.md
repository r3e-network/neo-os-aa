# Neo N3 Accounts in the Post-Quantum Era | Speaker notes

Lin is an illustrative account holder. The targeted transfer on slide 8, app calls on slides 9 and 10, and the first transfer on slides 11 and 12 use three separate four-node networks. The change of algorithm uses independent interoperability samples. Each slide lists its supporting material.

## 1. Neo N3 Accounts in the Post-Quantum Era

Notes

Think about the last time you replaced a phone. What if you also had to tell everyone who pays you to use a different address? Follow one account holder as she changes the key she uses to sign payments.

Sources

protocol/NEO_SmartAccount_Protocol.md §§1, 4. The cover illustrates a fixed address with changing signing authority.

## 2. Lin wants to move her last 1 GAS

Notes

Lin wants the full balance to arrive in a new account. She needs someone else to pay the fees on that transfer.

A traditional single-signature script embeds a public key. SmartAccount puts the current signing authority in a record on the ledger. That distinction explains why the first move changes the address and the next key change does not.

Sources

protocol/NEO_SmartAccount_Protocol.md §§1.1, 4.1, 4.6.

docs/engineering/NEO-EXPRESS-PAYMASTER.json (initial source balance).

## 3. One address can support different signing rules

Notes

Start at the receiving address. When Lin opens an account, the node checks the initial public key against the account identifier. Afterwards the node reads the current authority or delegation.

A threshold tells the node whose approval it needs. Each participant has an algorithm of their own. Rotation and recovery change the authorization record and leave the address intact.

Sources

protocol/NEO_SmartAccount_Protocol.md §§2, 4.1–4.5.

protocol/neps/nep-pq-native-witness.md (signature registry).

## 4. The wallet can calculate the address offline

Notes

A public key alone does not identify its algorithm. The wallet hashes the scheme byte with the key so that Lin does not need to remember the scheme number.

The account ID and the script hash are both 20 bytes long. They play different roles. A new threshold account derives its ID from the threshold and an ordered list of member key hashes.

The address below comes from a separate interoperability sample. Slide 16 compares its four serialized transactions.

Sources

protocol/NEO_SmartAccount_Protocol.md §§1.1, 4.2.

tests/fixtures/sa-registered-key.json (accountId and receivingAddress).

## 5. Only the account ID varies across 60 B scripts

Notes

Follow the zero-based offsets from the left. Each 0C 14 pushes the next 20 bytes. PUSH2 and PACK combine the account ID with the proof that the invocation script left on the stack.

Opcode 15 pushes the value 5 for a read-only call. The next instruction pushes six ASCII bytes spelling verify. The final five bytes select System.Contract.Call.

Sources

protocol/NEO_SmartAccount_Protocol.md §4.1.

protocol/neps/nep-smartaccount-verification-script.md (script template).

## 6. Before Lin signs, the wallet checks the network

Notes

Check the network, genesis block and trusted contract manifest. HF_Iara activates the registry, SmartAccount and Paymaster together at H. On first deployment, H+1 permits opening or approving a plan. H+2 permits its first use.

The candidate block must reach that height and the parent state must already contain the service with the expected version and interface. If installation happens at activation, the next block is normally the first eligible one.

Save the original ID and encrypted signing material before opening. Keep that same ID after rotation.

Sources

protocol/NEO_SmartAccount_Protocol.md §7.

protocol/neps/nep-smartaccount-client-interop.md (network discovery and identity backup).

## 7. Lin registers her public key once at opening

Notes

Compare the proof payloads for a single key. Registering a replacement key or adding a member may require a new public key.

The opening proof begins with a one-byte mode and a one-byte scheme ID. A later payment needs only a single mode byte before the signature. The minimal push adds three bytes, giving invocation scripts of 5,266 B and 3,313 B respectively.

Sources

protocol/NEO_SmartAccount_Protocol.md §§2, 4.2.

protocol/neps/nep-pq-native-witness.md (ML-DSA-65 encoding).

## 8. Who authorizes each part of the transfer?

Notes

Lin signs the same transaction twice. Her old key authorizes the transfer. Her new key proves that she controls the new account. Paymaster requires version 0, no attributes and three distinct signers for a migration.

An Active single key under 03, 04, 08 or 09 qualifies subject to size and fee limits. A sponsor can cover opening alone, allow a transfer or require one. Mode 0x01 allows an opening without a transfer. Mode 0xC2 requires a transfer from a named source to a listed new proxy. Nodes check the proxy script hash against the list and record one use under the opening account ID.

On a separate local network, four nodes confirmed a 0xC2 plan in block 9. The 173 B terms include the first 113 B with the asset and amount bounds, a 20 B source and two 20 B proxy hashes. The plan accepts 1 to 2 GAS inclusive. Nodes rejected an unlisted proxy, a different source and an opening without a transfer. Two eligible users each received 1 GAS in blocks 10 and 11. The sponsor paid 12 GAS in total.

Sources

protocol/neps/nep-smartaccount-paymaster.md (Opening and migration, Transaction and witness).

docs/engineering/NEO-EXPRESS-PAYMASTER-TARGETED.json (targeted.terms and five requests).

protocol/NEO_SmartAccount_Protocol.md §4.6.

## 9. Existing accounts can use Paymaster for app calls

Notes

The user signs the claim from an existing account without opening another account, moving assets or holding GAS. The sponsor supplies a fee witness in slot 0. The user signs in slot 1 with CalledByEntry. Standard signatures, multisignatures and a registered SmartAccount owner or quorum qualify. Session keys do not.

Each sponsor can have one current plan. Nodes require the service and plan in the committed parent state. Installing it does not lock GAS. After a common 29 B header, the plan fixes the target hash, deploymentId, updateCounter, perUser limit, method and optional argument. Nodes check the version and interface at installation, in the committed parent and immediately before execution. A contract upgrade requires a new plan.

The claim(Hash160, ByteArray) method receives the signer’s script hash and a campaign argument. The public plan specifies 07 00 and takes 68 B. The replacement specifies 07 01 and takes 108 B with two addresses. A list contains 1 to 64 script hashes in strictly increasing wire order. The user signs a script that commits to the plan ID. Changing plans or switching to self-payment requires fresh consent.

The invocation script is 0C 01 05. The two lengths and 60 B proxy script bring the fee witness to 65 B. For opening alone, a 70 B prefix and 35 B plan commitment give 105 B. The application script starts with the commitment and skips the opening prefix.

Sources

protocol/neps/nep-smartaccount-paymaster.md (Application action, Application script and Fee plans).

docs/engineering/PAYMASTER-SCOPES.md (Encoding and integration).

docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json (application.plans).

## 10. Can B use the last slot after A reaches its limit?

Notes

This run used existing single-signature accounts on a separate Neo Express network. Block 15 installed a public plan. The method wrote a count and returned false, so the trial discarded the write. Block 16 installed the list. The nodes rejected C, who was absent from the list, and an attempt from A with the wrong argument. The table starts with the next four requests.

A succeeded in blocks 17 and 18. A third request exceeded the limit. B succeeded in block 19. The sponsor balance fell from 52.57859234 to 34.57859234 GAS, a difference of 18 GAS. Plan management fees are separate. The hasUsedFeePlan query returns true after the first success. One person may control multiple addresses.

The app runs with flags 0x0B and must return Boolean true to pass ASSERT. Integer 1 does not qualify. The execution rules prohibit external calls, CALLT, Runtime.LoadScript, callbacks and reentry. Internal functions are allowed. Separate native VM tests check these restrictions.

The proposer and validators run the entire candidate block in order on an isolated copy of the parent state. Every sponsored transaction must HALT. Opening also requires a matching AccountCreated. A transfer must return true, pass ASSERT and emit a matching Transfer. Any failed sponsored operation invalidates the proposal. The proposer rebuilds and rechecks it. Only the accepted block settles fees and usage. An ordinary v1 transaction can still incur fees if it enters a block with a FAULT.

Sources

docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json (observations and blocks 15 to 19).

tests/localchain/PaymasterClaimProbe.cs (Claim).

protocol/neps/nep-smartaccount-paymaster.md (Admission and settlement).

docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md (application and migration results).

## 11. The sponsor pays only when Lin’s 1 GAS arrives

Notes

Back to Lin’s transfer on a separate local chain. In block 7 the sponsor set up an 18 GAS plan for two openings with optional transfers under mode 0x01. The first row starts after another user opened an account. The plan had 12 GAS of budget and a single opening left. All four nodes rejected the first request from Lin. No new account, public key or application log appeared.

Lin signed again for 1 GAS. Block 9 opened her account and transferred the funds. The sponsor paid 6 GAS. With no openings left, the plan cannot spend the remaining 6 GAS.

Sources

docs/engineering/NEO-EXPRESS-PAYMASTER.json (opening, insufficient-source and retry observations).

docs/engineering/PAYMASTER-VERIFICATION.zh-CN.md (four-node test).

## 12. Two transfers pass alone. Can they settle together?

Notes

These requests belong to a separate plan on the same local chain. Both entered one memory pool. Simulating each request independently missed their combined effect on the source balance.

The proposer rebuilt block 18 from the parent state. A separate run included the larger transfer first. The protocol sets no preference for smaller transfers.

Sources

docs/engineering/NEO-EXPRESS-PAYMASTER.json (rebuild and block 18 receipts).

protocol/neps/nep-smartaccount-paymaster.md (Admission and settlement).

## 13. Lin can pay directly from her new address

Notes

Lin does not need to switch between a post-quantum account and a smart account. This example uses one signing key and a standard NEP-17 transfer. Lin pays the fees herself.

The proxy address is both the transaction signer and the source of the transfer. First the node verifies the witness. During execution the token contract calls CheckWitness to test whether the current call falls within the signer’s scope.

The wallet must show any shortfall if the balance will not cover the amount plus both fees. The opening plan cannot cover her next payment. She can sign a separate eligible app call using her existing account. The wallet must ask before switching to self-payment.

Sources

protocol/NEO_SmartAccount_Protocol.md §§4.2, 4.6.

protocol/neps/nep-smartaccount-client-interop.md (transaction preparation and fees).

protocol/neps/nep-smartaccount-paymaster.md (Admission and settlement).

## 14. Could a login signature authorize a payment?

Notes

Each signature domain has a different tag. Transaction, administration and application messages use epoch and rosterGen. Recovery requests use epoch and guardianGen. The preimage is the complete input to SHA-256.

A login should use a fresh challenge with an expiry. The verifyMessage method accepts the current single key or quorum. It rejects session proofs. A login signature cannot satisfy the transaction domain.

Some management actions allow an eligible transaction witness in place of a separate approval. Key rotation still requires proof that the new key accepts control.

Sources

protocol/NEO_SmartAccount_Protocol.md §§4.3, 5.1.

protocol/neps/nep-smartaccount-client-interop.md (application messages and sign-in).

## 15. Lin can replace her key and keep her address

Notes

This is a separate Neo Express network with a funded account. The first block shown here contains the opening and payment. The next block updates authority and the third records another payment.

For rotateCustody, the current authority approves the change and the new key signs an acceptance. The replacement must already be registered under an Active scheme. Moving epoch from 1 to 2 invalidates existing sessions and clears pending threshold and recovery requests.

The same signature algorithm appears in all three transactions. A separate set of samples on the next slide illustrates a change of algorithm.

Sources

docs/engineering/NEO-EXPRESS-PQ-ROTATION.json (height, epoch and custodyKeyHash in results).

protocol/NEO_SmartAccount_Protocol.md §§4.5, 5.1.

## 16. Does changing algorithms change the address?

Notes

Read the final 60 bytes of each serialized transaction. The scripts match byte for byte. Hashing the script gives the address beginning with NXqu from slide 4. These are separate samples, independent of the four-node chain on slide 15.

The old ML-DSA-65 key approves the change. The new secp256r1 key signs an acceptance. The final payment uses a classical signature. The example demonstrates interoperability and does not recommend lowering the level of protection.

Sources

tests/fixtures/sa-registered-key.json (opening, payment, rotation and rotatedPayment).

protocol/NEO_SmartAccount_Protocol.md §§1, 4.2, 5.1.

## 17. When should Lin switch algorithms?

Notes

Iara enables two ECDSA curves (01 and 02), UOV-Is-pkc (03), ML-DSA-65 (04), SQIsign-I-p324-3 (08) and Falcon-padded-1024 (09). Wallets prefer 09 for new accounts. Lin uses 04. IDs 05, 06 and 07 remain reserved. A scheme ID and its registry status are separate fields.

A retiring algorithm lets holders migrate using existing authority. It does not freeze those keys. Full retirement requires a coordinated change.

If confidence in a signature scheme changes, review signing keys, threshold members, guardians and sessions. Replacing one key with another under the same scheme leaves the dependency in place.

Sources

protocol/NEO_SmartAccount_Protocol.md §§2, 7.

protocol/neps/nep-pq-native-witness.md (scheme lifecycle).

## 18. Which two signatures can authorize a payment?

Notes

Consider a two-of-three threshold with all three keys active. If two classical keys can meet the threshold, a payment can go through without a post-quantum signature.

On an existing account, proposeThreshold starts the change. After the delay, applyThreshold can put it into effect during the execution window. A 0x02 proof selects exactly two members by bitmap and orders signatures by roster index. A new account can instead open directly under a threshold using 0x04.

The fallback key alone cannot spend in threshold mode. Returning to one key requires M=0, N=1 and the current custodyKeyHash. The key must be registered and Active or Retiring at proposal and execution. For a different key, rotate it with the existing quorum and the new key’s acceptance before proposing the return.

Sources

protocol/NEO_SmartAccount_Protocol.md §§4.2, 4.5, 6, 7.

protocol/neps/nep-smartaccount-client-interop.md (post-quantum quorum checks).

## 19. How much can a subscription service charge?

Notes

A delegated service uses proof 0x03. The node checks the signature, current versions, block expiry, call scope and fee ceiling. Account owners can revoke one session or use revokeAllSessions.

DirectContract restricts use to one target. In CalledByGuard mode, every allow rule must require a direct call from the specified guard. Lin uses the latter for the subscription.

The external PolicyGuard reads getTxSessionKey, checks the payee and monthly allowance for that session and calls the token contract. The guard implements the billing period and spending rules. The 0x03 session proof is distinct from Paymaster mode 0x03. An app plan excludes session proofs and does not allow a guard to call a token contract.

Sources

protocol/NEO_SmartAccount_Protocol.md §§4.2, 5.1, 8.

protocol/neps/nep-smartaccount-client-interop.md (delegation and external guards).

protocol/neps/nep-smartaccount-paymaster.md (Transaction and witness).

## 20. What if a lost device leaves only one signer?

Notes

The example uses a three-second block interval. The delay and execution window are separately configured at 201,600 blocks each. A 15-second interval gives 40,320 blocks each. The wallet must check the actual block height.

Two guardians authorize the target using DsaGuardian. Until recovery succeeds, the current account authority can cancel the request. Reaching the start height does not transfer control automatically.

Anyone can submit finalizeRecovery during the inclusive window. The node rechecks the request, versions, guardians and the Active status of the target key. Success restores single-key control, clears the old roster and pending threshold change, and invalidates old sessions. The guardian list remains.

Sources

protocol/NEO_SmartAccount_Protocol.md §§4.5, 5.1, 6.

protocol/profile.json (recovery delay and window).

## 21. How does a new phone find the right account?

Notes

An identity backup preserves the original account ID, receiving address, network and native contract. Generating an address from the current public key alone could point to a different account.

The NEP-6 extension stores encrypted key material in extra.pqKeystore with the account key field set to null. A post-quantum seed does not belong in NEP-2. The wallet decrypts the backup locally or contacts an external signer.

Restoring identity can leave the account read-only. The original mnemonic may not restore a separate signing device. Check current on-chain authority before using a fresh login challenge.

Sources

protocol/neps/nep-smartaccount-client-interop.md (identity backup and live sign-in).

protocol/neps/nep-pq-wallet.md and protocol/neps/nep-pq-keystore.md.

## 22. Does Lin have to move her funds again?

Notes

The first transfer establishes a new receiving address. Later changes update the authority behind it. How well the account resists a particular threat depends on its live signing and recovery rules.

The four-node tests ran locally in Neo Express. The lost-device and guardian examples illustrate the rules. The historical trials do not establish Iara readiness. The last page of the whitepaper links the eight base proposals and the fee sponsorship proposal.

Sources

protocol/NEO_SmartAccount_Protocol.md §§7, 9.

docs/engineering/NEO-EXPRESS-PAYMASTER.json

docs/engineering/NEO-EXPRESS-PAYMASTER-APPLICATION.json

docs/engineering/NEO-EXPRESS-PAYMASTER-TARGETED.json

docs/engineering/NEO-EXPRESS-PQ-ROTATION.json

tests/fixtures/sa-registered-key.json

protocol/neps/README.md (draft proposals).
