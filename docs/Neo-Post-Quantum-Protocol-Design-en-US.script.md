# Neo N3 Post-Quantum Speaker Script

- Deck: `Neo-Post-Quantum-Protocol-Design-en-US.pptx`
- Normative baseline: `protocol/neps/nep-pq-native-witness.md` (`profileDigest = 66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6`)
- Slides: 22 (16:9 widescreen, zero hidden slides)

## Slide 1: Neo N3 Post-Quantum

Post-quantum signatures and wallet interoperability

Draft proposal · Public activation pending

### Narration

Follow an ordinary payment from the account ID to the signed digest and the serialized witness, then through wallet migration.

**Sources**

- protocol/neps/nep-pq-native-witness.md
- profileDigest 66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6

## Slide 2: How a post-quantum account pays

Register ML-DSA-65 in the first payment. The same address can receive funds after rotation or a change to shared control.

- Traditional · The 40 B single-signature script still embeds a P-256 public key.
- New account · The 60 B script passes the account ID to SmartAccount.verify.
- First payment · The opening proof supplies the scheme, key and signature. The wallet includes registration.
- Later payments · Nodes load the key. A single-key proof contains a tag and signature.

Post-quantum signatures authorize transactions. Recipients, amounts and fees remain public.

### Narration

A user can send an ordinary Neo N3 transaction directly. For self-payment the wallet puts the account in Signers[0] and reserves enough GAS. It places registration before the transfer and checks execution, the transfer event and current authority after confirmation.

The registry specifies encodings, signature lengths and verification costs. SmartAccount determines who can sign at this height. Both specifications apply to the same transaction. A user can replace a key without moving to another account.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3

## Slide 3: How one account can change signature schemes

All three paths share a registry. The chain stores the scheme and public key.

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

Moving from ECDSA to ML-DSA-65 leaves all 60 bytes of the script unchanged.

### Narration

The first payment can register the scheme and public key. This diagram follows a later transaction. The script identifies the account and the node reads its current authority to decide which signatures to check.

The registry defines each scheme’s encoding, cost and availability by height. Future schemes must be activated first. Rotation and social recovery change the record through separate management actions. Routine verification is read-only.

**Sources**

- protocol/neps/nep-pq-native-witness.md

## Slide 4: How a node checks identity and authority

The script identifies the account. The transaction and current authority determine the signed message. The native service checks both.

- Account ID · Fixed 20 B
- Proxy script · Select the service
- Transaction and counters · Derive DsaTx
- Single-key proof · Tag and signature
- SmartAccount.verify · Use the registered scheme

Opening supplies the scheme and public key. Application persists the registration.

### Narration

The node matches the verification script hash to the signer. At opening it derives the initial ID from the supplied scheme and key and compares it with the script. Verification is read-only. The transaction calls bootstrapAccount during Application to persist the account.

On later payments the account record selects the authorized key. The node checks the signature length against the descriptor and passes the account digest to the selected verifier. The proof omits the key and the receiving code is independent of the current algorithm.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3

## Slide 5: The scheme ID determines how to parse a witness

The launch set has two classical ECDSA schemes and one post-quantum scheme. Reserved IDs describe candidates.

- ID · Scheme · Key B · Signature B · Launch status
- 01 · secp256r1 · 33 · 64 · Active
- 02 · secp256k1 · 33 · 64 · Active
- 04 · ML-DSA-65 · 1,952 · 3,309 · Active
- 03 · UOV-Is-pkc · 66,576 · 96 · Reserved
- 06 · Falcon-padded-512 · 897 · 666 · Reserved
- 07 · SLH-DSA-SHA2-128s · 32 · 7,856 · Reserved

05 is permanently reserved. Wallets offer new addresses only for active schemes.

### Narration

Key length cannot identify the algorithm. Both 01 and 02 use 33-byte compressed public keys and 64-byte signatures on different curves. A node resolves the one-byte identifier to a descriptor containing widths, verifier and computational price, and checks eligibility at the current height.

Scheme 03 illustrates another trade-off. Its signature is just 96 bytes, but its public key takes 66,576 bytes and the invocation reaches 66,679. Most of the bytes in 07 come from the signature instead. Evaluate key size, signature size and verification cost together.

**Sources**

- protocol/neps/nep-pq-native-witness.md §2

## Slide 6: From opening key to receiving address

Derive the ID once from the opening key. Preserve it across rotations.

- Key hash · SHA256(U8(schemeId) ‖ publicKey)
- Opening script · proxyScript(keyHash[0:20])
- Script hash · RIPEMD160(SHA256(VerificationScript))
- Example address · NcPhtxey1bKhrn31BFPXd8xnpFFQhuavov

Encode Hash160 of the complete script. Back up the original ID and address together.

### Narration

Encode scheme 04 as one byte, append the raw public key and hash once with SHA-256. Take the first 20 bytes in wire order as the initial single-key ID. Insert these bytes into the proxy. A hexadecimal display string uses a different byte order.

Hash the full script with Hash160 and apply the address version and checksum. After rotation, derive the address from the saved ID and check current authority on chain. Repeating the opening derivation with the new key would yield a different identity.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3

## Slide 7: The 60-byte proxy VerificationScript

Band widths follow byte counts. B identifies the account. Rotation preserves all 60 bytes.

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

Bytes 27–32 in D spell verify in ASCII. Bytes 35–54 in E contain the service hash in wire order. F is SYSCALL followed by a four-byte service ID. The vector in Exhibit 06 of the whitepaper expands all 60 bytes so a wallet can check the original account ID and service hash independently.

**Sources**

- protocol/neps/nep-smartaccount-verification-script.md

## Slide 8: How the signed message binds the transaction

The DsaTx preimage is 101 B. Account authority selects the scheme. Every signer checks the same transaction.

- Offset · Width · Field · Encoding
- 0–12 · 13 B · Domain, version, network · NeoSA/Tx ‖ 01 ‖ LE32
- 13–52 · 40 B · Service and account · core20 ‖ accountId
- 53–68 · 16 B · Authority counters · BE64(epoch) ‖ BE64(rosterGen)
- 69–100 · 32 B · Unsigned transaction hash · raw32(tx.Hash)

DsaTx = SHA256(preimage). Scheme 04 signs the 32 B digest in pure ML-DSA-65 mode.

### Narration

Hash the standard unsigned transaction serialization. Encode the network magic in four little-endian bytes, the two hashes in wire order and both eight-byte counters in big-endian order. A device and wallet can compare these regions before signing.

Opening uses zero counters. For a registered account read epoch and rosterGen from one snapshot. Refresh them and the authority after rotation or a roster change. Scheme 04 uses the digest as a message with empty context. HashML-DSA is a distinct algorithm.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3

## Slide 9: Reproducing the DsaTx digest

Read the account ID and service hash from protocol/vectors.json. Use wire order.

- networkMagic · 860833102   /   4e454f33
- tx.Hash · 000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f
- epoch / rosterGen · 1 / 0
- DsaTx · fcb6fa2769529fbcdf2e41871d012df19555de275f35236f9091e7a9b4240376

This fixture tests encoding and hashing. It does not represent a confirmed transaction.

### Narration

Encode 860833102 in little-endian order as 4e454f33. Append the native service hash, original ID and the two big-endian counters. Finish with the sequential transaction hash from 00 through 1f. Hash all 101 bytes once with SHA-256.

Comparing only a final signature obscures differences in address encoding, transaction hashing and signing mode. Compare the preimage, DsaTx and signature verification separately to locate a disagreement. Equal digests show agreement on this calculation for the given inputs.

**Sources**

- protocol/vectors.json

## Slide 10: Encoding the opening proof in one push

At opening, assemble a 5,263 B ML-DSA-65 proof and push it as one byte string.

- Tag and scheme · 2 B · 01 ‖ 04
- Public key · 1,952 B · publicKey[1952]
- Signature · 3,309 B · signature[3309]
- Invocation script · 0D 8F 14 ‖ proof[5263] = 5,266 B

Later payments push 00 ‖ signature. The invocation occupies 3,313 B.

### Narration

The opening proof length is 2 plus 1,952 plus 3,309. It exceeds 255, so the wallet uses PUSHDATA2 and writes the little-endian length 8F 14. A later proof contains one tag and a signature, giving a 3,310-byte payload with length bytes EE 0C.

Minimal encoding gives the node predictable field boundaries from the descriptor. A wallet can estimate byte charges using the fixed signature size before signing and confirm the returned size afterward. Extra wrapping or an extra stack item would change the specified layout.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3, TC-4

## Slide 11: How much smaller is the next payment?

Each script has a length prefix. The 60 B verification script stays the same.

- 1,953 B · saved per later single-key witness
- Opening · 3 + 5,266 + 1 + 60 = 5,330 B
- Payment · 3 + 3,313 + 1 + 60 = 3,377 B
- Difference · 1 B scheme ID + 1,952 B public key

The 1,953 B saving is per witness. Add the transaction body and witness count separately.

### Narration

Serialize the 5,266-byte opening invocation as N3 VarBytes. Write FD and the two-byte little-endian length before the script. The verification script takes a single length byte, 3C. Both prefixes retain the same widths on later payments.

The drop from 5,330 to 3,377 bytes saves 1,953 bytes. This saving equals the scheme ID and public key. The verification script, tag width and signature length stay fixed. Quote account and key storage separately at opening. The witness saving alone does not determine the total fee.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3, §4

## Slide 12: Why fee rounding comes last

For 04 combine CPU and opcode costs, multiply by factor F and round up once. Results are in datoshi.

- Weighted units U · 327,680 × 1,000 + 17,381 = 327,697,381
- Fee rule · ceil(U × F ÷ 10,000,000)
- F = 300,000 · 9,830,921.43 → 9,830,922
- F = 300,001 · 9,830,954.1997381 → 9,830,955

CPU units total 32,768 + 32,768 + 262,144. Raising F by one adds 33 datoshi.

### Narration

The example uses Huyao opcode pricing and the Faun fee factor. Pricing only algorithm CPU omits VM pushes. Rounding each term separately can change a boundary result. Use integer arithmetic and a single ceiling division after combining the terms.

This price covers verification of one witness. The wallet must also price all transaction bytes, include attribute fees and estimate the system fee for execution. For historical blocks apply the schedule in force at the relevant height. The example factor is conditional.

**Sources**

- protocol/neps/nep-pq-native-witness.md §4, TC-4

## Slide 13: All signers share one verification budget

After byte and attribute fees, the verification budget is capped at 1.5 GAS.

- Structure · Lengths and template
- Read authority · Resolve key and scheme
- Budget · Sum witness costs
- Verification · Dispatch by scheme

The 67,072 B invocation limit and the 102,400 B transaction limit both apply.

### Narration

The node matches the signer and script hash, checks the single proof push, resolves authority and prices verification for each signer. The transaction must meet the total size limit, invocation ceiling and remaining verification budget together.

Two separate 04 single-key witnesses at a factor of 300,000 cost 19,661,844 datoshi to verify. Other accounts can add witnesses. Ask for a quote on the complete transaction and separately simulate account opening and payment to estimate system fees.

**Sources**

- protocol/neps/nep-pq-native-witness.md §4

## Slide 14: When do accounts become available?

HF_PostQuantum starts the registry. For an enabled service, H denotes H_SA. It defaults to that height or can be set later.

- Height · Account service · Invocation limit
- Disabled · Unavailable · Baseline 1,024 B
- H − 1 · Before activation · Baseline 1,024 B
- H · First deployment in this block · Eligible form 67,072 B
- H + 1 · Parent contains the service · Eligible form 67,072 B

This example deploys at H. Headers and extensible payloads retain the 1,024 B limit.

### Narration

H cannot precede HF_PostQuantum. If the service first deploys during H, that block’s parent lacks it. Opening must wait even when witness length fits. Check the actual parent for genesis deployments. Replay uses the original height and its parent state.

At startup verify the libraries, artifact hashes and widths needed at any configured Active or Retiring height. A missing verifier is a deployment failure requiring a startup stop. Treating it as a normal invalid signature would confuse a node’s configuration with a transaction result.

**Sources**

- protocol/neps/nep-pq-native-witness.md §2.1–2.2, §4 · SmartAccount §7

## Slide 15: Restoring the account and its current key

For 04, use the mnemonic, optional passphrase and key indices. The original ID restores the address.

- Root · 64 B from BIP39
- Derive · 32 B via SHAKE256
- Key generation · Deterministic 04
- Check address · Use the original ID

After rotation, the original coordinates recover the opening key. Back up the current key and the original ID.

### Narration

The derivation preimage is exactly 88 bytes. It starts with length 0E and the 14 bytes of neo-pq-seed/v1, followed by a scheme byte, two big-endian four-byte indices and the 64-byte root seed. SHAKE256 produces 32 bytes of scheme-specific material.

On a second device, rebuild the script from the saved ID and compare the address. Derive the current key using the saved coordinates and compare it with chain state. Swapping account and index can yield a well-formed key with no current authority.

**Sources**

- protocol/neps/nep-pq-key-derivation.md

## Slide 16: The backup format follows the key material

The neo-pq-keystore v1 format distinguishes seed, expanded key, external reference and watch-only records.

- Form · Stored material · Restore check
- seed · Encrypted 32 B seed · Deterministic key generation
- sk · Encrypted expanded secret · Scheme width and public key
- ref · Location and hash of sk record · Canonical bytes and bindings
- Watch only · Public key and identity · No local signing capability

04 supports seed backup. Reserved 06 requires the expanded secret key.

### Narration

Start with whether the exact public key can be recreated. Scheme 04 supports deterministic generation from the correct seed. A scheme that depends on additional unreproducible material needs the expanded secret. Support in a backup format is independent of chain activation.

A ref can keep a large record outside the wallet. Check the canonical digest and matching metadata of the referenced sk record and include that file in the backup. A watch-only entry can reproduce an address from its public key. Mark its lack of local signing capability clearly.

**Sources**

- protocol/neps/nep-pq-keystore.md

## Slide 17: Checking a decrypted key against the address

The keystore uses Argon2id for password derivation and AES-256-GCM for authenticated encryption.

- Derivation · Validate the m, t, p profile and derive with the stored salt.
- AAD · Bind format, version, scheme, canonical parameters and address hint.
- Encryption · Use a unique random 12 B nonce under each encryption key.
- Restore check · Rebuild the address from the ID. Check the live key.

For 04 a 32 B seed and 16 B authentication tag give 48 B of ciphertext.

### Narration

Additional authenticated data includes the neo-pq-keystore label, version and scheme bytes, JCS-encoded parameters and addressHint. Rebuild the same sequence on import. Changes to those fields affect authentication, while an ordinary display label can be edited independently.

After authentication, reconstruct the key and script. Authentication checks the record’s internal binding. Recomputing the address checks which account the wallet is importing. On a mismatch stop the import, preserve the original file and identify the failed check to the user.

**Sources**

- protocol/neps/nep-pq-keystore.md

## Slide 18: How a PQ account fits into NEP-6

Process accounts independently. Classical entries retain their format and PQ entries carry an encrypted extension.

- Field · Written form · Import semantics
- address · N3 Base58Check · Match nonempty addressHint
- key · null · No PQ material in NEP-2
- extra.pqKeystore · Encrypted or watch-only · Resolve signing capability
- contract.script · Standard Base64 · Recompute script hash

Preserve unknown extensions and flag them. An address alone cannot prove signing capability.

### Narration

A wallet file may hold classical and PQ accounts together. An older reader may see a label and address even when it cannot interpret the extension. Warn about fields a conversion may lose, particularly when a watch-only record could be mistaken for a signing backup.

The script descriptor uses standard Base64. Binary fields inside the keystore use unpadded base64url. Select the codec per field. On import, rebuild the script from the original ID and compare the address. Check current authority against the registered key.

**Sources**

- protocol/neps/nep-pq-wallet.md

## Slide 19: The device reconstructs the signing message

The host supplies structured inputs. The device reconstructs DsaTx and displays the network and transaction for confirmation.

- 1   Wallet checks support · Confirm scheme and size limits
- 2   Device receives chunks · Reassemble inputs in order
- 3   Owner confirms on device · Check network and intent before signing
- 4   Wallet checks the result · Verify the signature with the original key

If the script cannot be decoded, the device must flag hash-only confirmation.

### Narration

Check the device’s schemes, domains and size limits. Check order and completeness when streaming a large key or signature. The device reconstructs the preimage from the network, service, account, counters and transaction hash and rejects requests containing only a digest.

When the device parses the full transaction it shows the recipient and amount. If only a hash can be displayed, disclose that limitation. After physical confirmation the wallet checks the result against the original public key and inputs. Actual firmware still needs device-level validation.

**Sources**

- protocol/neps/nep-pq-hardware-signer.md

## Slide 20: When a signature scheme enters and leaves use

New registration and existing signatures follow different rules at each height.

- Stage · New keys · Existing credentials
- Reserved 0 · No · No verification
- Active 1 · Yes · Normal verification
- Retiring 2 · No · Existing keys remain valid under the rules
- Retired 0 · No · Keep metadata for historical replay

The ID is absent before introduction. It remains assigned after retirement.

### Narration

Before the introduced height, lookups return Null and lists omit the ID. Introduction and activation may coincide. Both retirement stages must start at successively later heights. At the retired height the ID remains visible with status 0. Replay follows the original height.

Retiring preserves a migration window. An emergency freeze requires a separate decision. Confirm registration, handover, payment and recovery under the new scheme. Migrate control, guardians and delegations separately. Reserved schemes cannot yet replace an active key.

**Sources**

- protocol/neps/nep-pq-native-witness.md §2

## Slide 21: Restoring a device or replacing a key

Both operations preserve the address. Only a change of authority needs an on-chain update.

- Restore account · Keep the current key?
- Keep the key · Restore and check the key
- Check authority · Verify state and address
- Replace the key · Check backup and authority
- Rotate · Check new key and address

A traditional script fixes its key. Entering SmartAccount from that address requires a transfer.

### Narration

To restore the same key, rebuild the script from the original account ID and check the address and live authority. No transaction is needed if authority is unchanged. Recovering only the opening key after a rotation does not restore control.

Before switching algorithms, confirm eligibility, back up the new key and test recovery. Single-key rotation requires current authorization and proof of the new key. After execution, reload authority, verify the same address and pay with the new key.

**Sources**

- protocol/neps/nep-pq-wallet.md

## Slide 22: Evidence required before enabling a scheme

A fixed script gives future algorithms the same entry point. Each candidate still needs its own review.

- Builds · Pin source, binary hashes, field widths and supported platforms.
- Interop · Compare known answers and rejection cases across two implementations.
- Resources · Measure verification time and transaction and block budgets.
- Activation · Complete independent review and coordinate heights and replay rules.

Public activation is pending. Descriptors specify formats and vectors illustrate behavior.

### Narration

The invocation for 03 approaches the 67,072-byte ceiling. Other signers, application script and attributes also consume space. Known answers can demonstrate behavior for particular inputs. Cryptographic assessment and measurements across independent nodes require their own evidence.

Wallets need network activation, a capable signer, a recoverable backup and adequate transaction budget. If a condition is missing, explain the limitation and retain access to existing records and export so that holders can plan their migration.

**Sources**

- protocol/neps/nep-pq-native-witness.md §2, §4, TC-3
