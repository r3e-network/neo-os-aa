# Neo N3 Post-Quantum Speaker Script

- Deck: `Neo-Post-Quantum-Protocol-Design-en-US.pptx`
- Normative baseline: `protocol/neps/nep-pq-native-witness.md` (`profileDigest = 66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6`)
- Slides: 21 (16:9 widescreen, zero hidden slides)

## Slide 1: Neo N3 Post-Quantum

Native witnesses and wallet interoperability

Draft proposal · Public activation pending

### Narration

Follow an ordinary payment from the address commitment to the signed digest and the serialized witness, then through wallet migration.

**Sources**

- protocol/neps/nep-pq-native-witness.md
- profileDigest 66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6

## Slide 2: How can one key yield two addresses?

The 39 B script binds the scheme and key. The 60 B proxy binds the account ID

- Traditional account · The 40 B single-signature script embeds a P-256 key. A new key changes the address.
- Native PQ account · The 39 B script commits to a scheme and key. Each witness supplies both and a signature.
- SmartAccount · The 60 B proxy binds an account ID. Register an ML-DSA-65 key and rotate in place.
- Direct payment · All three can send funds themselves. The first signer pays GAS.

Post-quantum signatures authenticate payments. Recipients, amounts and fees remain public.

### Narration

A native post-quantum account can sign a Neo N3 v0 transfer directly. It needs neither prior public key registration nor an intermediary. The node uses System.Crypto.CheckSigGeneric to check the witness against the address commitment. Replacing the public key or the scheme changes that commitment and the address.

The 39 B generic template also works with ECDSA. Its length alone says nothing about post-quantum protection. For address continuity, choose an ML-DSA-65 SmartAccount from the outset on a supporting network. Existing balances need an explicit transfer. We follow a native post-quantum payment through witness construction, fees and device requirements.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3

## Slide 3: How a self-contained witness is verified

A native PQ account needs no prior key registration. Each spend supplies the material matching its address commitment.

- Scheme ID and key · Compute a 32 B commitment
- 39 B verification script · Carry commitment and syscall
- Network, tx hash and ID · Sign the Dnative digest
- Invocation script · Push ID, public key and signature
- CheckSigGeneric · Recompute commitment and verify signature

CheckSigGeneric needs no account key registry. Height, scheme status and budget still matter.

### Narration

Embedding an entire public key would make verification script length depend on the algorithm. The proposal embeds a fixed 32-byte commitment. The invocation provides the scheme and key from which that commitment was made. A node checks the commitment before verifying the transaction signature.

This choice has a recurring cost. Each ML-DSA-65 spend includes a 1,952-byte public key. Replacing that key also changes the commitment. A service that needs rotation at a fixed address should evaluate the separate SmartAccount proxy design when choosing an address type.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3

## Slide 4: The scheme ID determines how to parse a witness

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

Scheme 03 illustrates another trade-off. Its signature is just 96 bytes, but its public key takes 66,576 bytes and the invocation reaches 66,680. Most of the bytes in 07 come from the signature instead. Evaluate key size, signature size and verification cost together.

**Sources**

- protocol/neps/nep-pq-native-witness.md §2

## Slide 5: A 39-byte script binds a particular key

For scheme 04 the commitment covers the scheme byte and key. A different scheme changes the commitment.

- Commitment C · SHA256(U8(schemeId) ‖ publicKey)
- Script · 0C 20 ‖ C32 ‖ 41 ‖ 2D 9C 41 32
- Script hash · RIPEMD160(SHA256(VerificationScript))
- Example address · Ng1qqttnacsrrihgAQ1ZUNETZDcGUATtLK

Two push bytes, 32 commitment bytes, one syscall opcode and four interop bytes.

### Narration

Encode 04 as a single binary byte and append the raw public key. Apply SHA-256 once. The leading 0C 20 instructs the VM to push the following 32 bytes. The trailing 41 invokes the system service identified by the last four bytes.

Hash160 of the complete script gives the 20-byte script hash. The wallet encodes it with the N3 address version using Base58Check. For interoperability compare the commitment first, then the script bytes, and finally the displayed address. Each comparison isolates one transformation.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3

## Slide 6: The 39-byte native VerificationScript

B holds the commitment. The invocation supplies the scheme, key and signature.

- A   0–1   ·   2 B · Push 32 bytes · 0C 20
- B   2–33   ·   32 B · Scheme and key commitment · SHA256(schemeId ‖ pk)
- C   34   ·   1 B · SYSCALL · 41
- D   35–38   ·   4 B · CheckSigGeneric ID · 2D 9C 41 32

```text
0c20304ff3eefb36ed085b8f785dca5dc3afd7fcfe2cc80f7b1bbe2dfd4ccb7c5690412d9c4132
```

Offsets are inclusive from zero. The outer length byte 0x27 stays outside the script hash.

### Narration

A contains PUSHDATA1 and its length byte. Hex 20 means 32 bytes. B spans offsets 2 through 33 and holds the complete SHA256 of the scheme byte followed by the public key. A 1,952-byte ML-DSA-65 public key still occupies just 32 commitment bytes here.

The byte 41 in C is SYSCALL. The next four bytes select System.Crypto.CheckSigGeneric in wire order. A replacement key changes the commitment in B, so the wallet must recompute the script hash and receiving address.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3

## Slide 7: How the signed message binds the transaction

Dnative hashes a 37-byte preimage containing network, transaction hash and scheme in that order.

- Offset · Width · Content · Encoding
- 0–3 · 4 B · Network magic · LE32(networkMagic)
- 4–35 · 32 B · Transaction hash · raw32(tx.Hash)
- 36 · 1 B · Scheme identifier · U8(schemeId)

Dnative · 32 B. Scheme 04 signs those bytes with pure ML-DSA-65 and an empty context.

### Narration

Network magic distinguishes identical transactions on different networks. The transaction hash covers the unsigned transaction. Signatures travel in witnesses. The final byte binds the scheme selection to the signed message. Both signing and verification should reconstruct the preimage from structured inputs.

Scheme 04 treats the 32 bytes as the message for the pure signing interface. Choosing HashML-DSA changes the semantics. Keep RPC display order separate from raw wire order. A hex string shown to a user is a representation of bytes, not the message supplied to the algorithm.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3

## Slide 8: Reproducing Dnative from a fixed vector

Compare the three inputs before comparing the digest. Consecutive byte values stand in for the transaction hash.

- networkMagic · 860833102   /   4e454f33
- tx.Hash · 000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f
- schemeId · 04
- Dnative · 86df9afbf6324756d84b457c1d1d48156694b8d4206361b76e1229abac2cc708

This fixture tests encoding and hashing. It does not represent a confirmed transaction.

### Narration

Serialize decimal 860833102 as four little-endian bytes to obtain 4e454f33. Append the 32 raw bytes from 00 through 1f, then the byte 04. A preimage longer than 37 bytes often means the implementation included hex text or extra length prefixes.

Comparing only a final signature obscures differences in address encoding, transaction hashing and signing mode. Compare the preimage, Dnative and signature verification separately to locate a disagreement. Equal digests show agreement on this calculation for the given inputs.

**Sources**

- protocol/vectors.json

## Slide 9: Encoding the three invocation items

The ML-DSA-65 scheme ID, public key and signature each use the minimal NeoVM push for their type.

- Scheme ID · 1 B · 14 pushes integer 4
- Public key · 1,955 B · 0D A0 07 ‖ publicKey
- Signature · 3,312 B · 0D ED 0C ‖ signature
- Invocation script · 1 + 1,955 + 3,312 = 5,268 B

The preimage contains byte 04. The VM instruction that pushes integer 4 is 14.

### Narration

Both fields exceed 255 bytes and use PUSHDATA2. Two bytes after each opcode give the little-endian length. A0 07 represents decimal 1,952, while ED 0C represents 3,309. Supply the raw signature bytes directly.

Minimal encoding gives the node predictable field boundaries from the descriptor. A wallet can estimate byte charges using the fixed signature size before signing and confirm the returned size afterward. Extra wrapping or an extra stack item would change the specified layout.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3, TC-4

## Slide 10: A serialized witness adds 43 bytes

Both length prefixes count toward the byte fee for a native ML-DSA-65 witness.

- 5,311 B · per serialized witness
- Invocation · 3 B length + 5,268 B script
- Verification · 1 B length + 39 B script
- Total · 3 + 5,268 + 1 + 39 = 5,311 B

A routine ML-DSA-65 SmartAccount witness uses 3,377 B, a difference of 1,934 B.

### Narration

The VM executes 5,268 bytes of invocation script. In N3 VarBytes this length exceeds the direct single-byte range and requires a marker plus two length bytes. The 39-byte verification script needs only a one-byte length.

With ML-DSA-65 a single-key SmartAccount uses 5,330 B at opening and 3,377 B later, saving 1,953 B. A 5,311 B native witness exceeds a routine proxy witness by 1,934 B. Count the transaction body, witness count and other signers separately. Check device limits for both invocation and witness sizes. Execution and storage also affect fees.

**Sources**

- protocol/neps/nep-pq-native-witness.md §3, §4

## Slide 11: Why fee rounding comes last

For 04 combine CPU and opcode costs, multiply by factor F and round up once. Results are in datoshi.

- Units U · 262,144 × 1,000 + 7,242 = 262,151,242
- Fee rule · ceil(U × F ÷ 10,000,000)
- F = 300,000 · 7,864,537.26 → 7,864,538
- F = 300,001 · 7,864,563.4751242 → 7,864,564

A one-unit factor increase adds 26 datoshi for this witness.

### Narration

The example uses Huyao opcode pricing and the Faun fee factor. Pricing only algorithm CPU omits VM pushes. Rounding each term separately can change a boundary result. Use integer arithmetic and a single ceiling division after combining the terms.

This price covers verification of one witness. The wallet must also price all transaction bytes, include attribute fees and estimate the system fee for execution. For historical blocks apply the schedule in force at the relevant height. The example factor is conditional.

**Sources**

- protocol/neps/nep-pq-native-witness.md §4, TC-4

## Slide 12: All signers share one verification budget

Subtract byte and attribute fees from NetworkFee and cap the remaining verification budget at 1.5 GAS.

- Structure · Lengths and template
- Commitment · Check scheme and key
- Budget · Sum witness costs
- Verification · Dispatch by scheme

The 67,072 B invocation limit and the 102,400 B transaction limit both apply.

### Narration

A node first checks structure without running the signature algorithm. It compares the script hash with the signer, validates the three pushes and reconstructs the commitment. It then compares aggregate verification cost with the available budget before dispatching cryptographic work.

Two Track A 04 witnesses at F = 300,000 require 15,729,076 datoshi together. Each can fit individually while their sum exceeds the remaining allowance. If the budget falls short by a single datoshi, recalculate fees and obtain fresh signatures over the revised transaction.

**Sources**

- protocol/neps/nep-pq-native-witness.md §4

## Slide 13: Scheme support and witness activation are separate

HF_PostQuantum enables the registry. Track A witnesses also need PostQuantumWitnessHeight, denoted H.

- Height · Track A witness · Invocation ceiling
- H absent · Path unavailable · Baseline 1,024 B
- H − 1 · Before activation · Baseline 1,024 B
- H · Check template and scheme · Eligible form 67,072 B
- H + 1 · Apply current rules · Eligible form 67,072 B

H cannot precede HF_PostQuantum. Headers and extensible payloads retain the 1,024 B limit.

### Narration

At a confirmed tip of H − 1 the transaction pool evaluates the next block H. Import and replay use the height of the block itself. Applying the current tip’s rules to every historical block would project later rules onto older transactions.

At startup verify the libraries, artifact hashes and widths needed at any configured Active or Retiring height. A missing verifier is a deployment failure requiring a startup stop. Treating it as a normal invalid signature would confuse a node’s configuration with a transaction result.

**Sources**

- protocol/neps/nep-pq-native-witness.md §4

## Slide 14: Reproducing an address from a mnemonic

Use the same passphrase, scheme, account and index. The original receiving address is the final check.

- Root · 64 B from BIP39
- Derive · 32 B via SHAKE256
- Key generation · Deterministic 04
- Address · Rebuild 39 B script

Recover the original key to reproduce the address. A replacement key requires migration.

### Narration

The derivation preimage is exactly 88 bytes. It starts with length 0E and the 14 bytes of neo-pq-seed/v1, followed by a scheme byte, two big-endian four-byte indices and the 64-byte root seed. SHAKE256 produces 32 bytes of scheme-specific material.

On a second device recreate the public key at the original coordinates, rebuild the script and compare addresses. Swapping account and index can yield a well-formed key for a different address. Preserve these coordinates and check whether the selected scheme supports seed-only recovery.

**Sources**

- protocol/neps/nep-pq-key-derivation.md

## Slide 15: The backup format follows the key material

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

## Slide 16: Checking a decrypted key against the address

The keystore uses Argon2id for password derivation and AES-256-GCM for authenticated encryption.

- Derivation · Validate the m, t, p profile and derive with the stored salt.
- AAD · Bind format, version, scheme, canonical parameters and address hint.
- Encryption · Use a unique random 12 B nonce under each encryption key.
- Restore · Rebuild the script from the key and compare the wallet address.

For 04 a 32 B seed and 16 B authentication tag give 48 B of ciphertext.

### Narration

Additional authenticated data includes the neo-pq-keystore label, version and scheme bytes, JCS-encoded parameters and addressHint. Rebuild the same sequence on import. Changes to those fields affect authentication, while an ordinary display label can be edited independently.

After authentication, reconstruct the key and script. Authentication checks the record’s internal binding. Recomputing the address checks which account the wallet is importing. On a mismatch stop the import, preserve the original file and identify the failed check to the user.

**Sources**

- protocol/neps/nep-pq-keystore.md

## Slide 17: How a PQ account fits into NEP-6

Process accounts independently. Classical entries retain their format and PQ entries carry an encrypted extension.

- Field · Written form · Import semantics
- address · N3 Base58Check · Match nonempty addressHint
- key · null · No PQ material in NEP-2
- extra.pqKeystore · Encrypted or watch-only · Resolve signing capability
- contract.script · Standard Base64 · Recompute script hash

Preserve unknown extensions and flag them. An address alone cannot prove signing capability.

### Narration

A wallet file may hold classical and PQ accounts together. An older reader may see a label and address even when it cannot interpret the extension. Warn about fields a conversion may lose, particularly when a watch-only record could be mistaken for a signing backup.

The script descriptor uses standard Base64. Binary fields inside the keystore use unpadded base64url. Select the codec per field. Even with the same key a native PQ address and a SmartAccount address have different scripts. Keep them distinct during import.

**Sources**

- protocol/neps/nep-pq-wallet.md

## Slide 18: The device reconstructs the signing message

The host sends structured inputs. The device rebuilds Dnative and presents the request on its trusted display.

- 1   Wallet checks support · Confirm scheme and size limits
- 2   Device receives chunks · Reassemble inputs in order
- 3   Owner confirms on device · Check network and intent before signing
- 4   Wallet checks the result · Verify the signature with the original key

If the script cannot be decoded, the device must flag hash-only confirmation.

### Narration

The host checks support for the selected scheme, domain and message sizes. Chunked transport must preserve order and integrity for large keys and signatures. The device assembles the preimage from network, transaction hash and scheme. It cannot authorize an arbitrary digest supplied by the host.

When the device parses the full transaction it shows the recipient and amount. If only a hash can be displayed, disclose that limitation. After physical confirmation the wallet checks the result against the original public key and inputs. Actual firmware still needs device-level validation.

**Sources**

- protocol/neps/nep-pq-hardware-signer.md

## Slide 19: Retirement leaves a migration window

Creating a new address and spending from an existing one are separate decisions at each network height.

- Status · Create address · Spend from an existing address
- Reserved · Unavailable · Verification unavailable
- Active · Allowed · Normal verification
- Retiring · Stop creation · Warn and permit eligible exits
- Full retirement · Unavailable · Requires a coordinated fork boundary

Routine retirement preserves migration. An emergency freeze needs a separate network decision.

### Narration

Retiring stops new address creation while preserving an opportunity for existing holders to move funds. Status alone says little about cryptographic confidence. If confidence in a scheme falls suddenly, verification cannot identify the authors of two equally valid signatures.

An emergency freeze requires a separate network decision. Ending spend support needs an explicit coordinated boundary and historical replay rules. Holders need to know the exit window, destination scheme and possibility of late deposits. Prompt migration while signing remains available. A future transfer cannot be guaranteed after authority is lost.

**Sources**

- protocol/neps/nep-pq-native-witness.md §2

## Slide 20: When must a native PQ user move funds?

Keep the same key and scheme to retain the native address

- Changing devices · Keep both scheme and key?
- Same credentials · Restore the original key
- Same address · Match the address. No transfer needed.
- New key or scheme · Test backup and old key access
- New address · Transfer funds, confirm and update payment details

A SmartAccount can rotate in place. These transfer steps apply to native key replacement.

### Narration

A device change can mean either restoring an existing key or replacing it. If restoration yields the same public key and scheme, the original address still works. To adopt a new scheme, create an eligible credential, check its backup and authorize outgoing transfers with the old key.

After settlement, update payment codes and invoices and retain the old history. For a SmartAccount backup, check the saved ID and address against live authority. Offline, display the saved address and mark signing authority as unconfirmed. Keep balances separate even if both accounts use the same public key.

**Sources**

- protocol/neps/nep-pq-wallet.md

## Slide 21: Evidence required before enabling a scheme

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

- protocol/neps/nep-pq-native-witness.md §2, §4, TC-5
