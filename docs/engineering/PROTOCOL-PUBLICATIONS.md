# Separate publications for two Neo N3 protocols

## Account terminology and illustrations

Open both editions with three concrete examples. A traditional Neo N3 single-signature account uses a 40 B CheckSig script. A native post-quantum account uses the 39 B generic commitment with a post-quantum scheme. A SmartAccount uses a 60 B proxy and may itself use a post-quantum key. These lengths describe verification scripts. Label generic ECDSA separately when the reader switches schemes. Keep the byte comparison limited to generic and SmartAccount witnesses.

Explain direct payment, fee sponsorship, address changes and registration separately. Show witness selection per signer, then one application script after successful verification. A wallet can offer ML-DSA-65 with a rotatable SmartAccount from the outset on supporting networks. This is a UX recommendation. It does not change consensus, availability or the wallet defaults. Check both languages, printed opening sections and slide 2, including narrow screens and a change of scheme.

Each protocol has its own bilingual paper, deck, speaker script, layout and acceptance checks. Either can be regenerated without touching the other's files.

| Build selector | Output prefix in docs | Design owner and scope |
| --- | --- | --- |
| `smartaccount` | `Neo-SmartAccount-` | The SmartAccount specification and the proxy script, account and client interoperability NEPs. Stable account identity, the 60 B proxy, authorization, lifecycle, native ABI, wallet integration and the scope of the account proofs. |
| `pq` | `Neo-Post-Quantum-` | The native witness, derivation, encrypted key, NEP-6 wallet and hardware signer NEPs. Scheme descriptors, the 39 B verification script, Dnative, witness size, signing devices and independent activation. |

The common profile fingerprint identifies a shared parameter file. The two publication tasks have separate entry points and activation criteria. Keep evidence attributed to its originating task. Never count account model proofs as proofs of a signature algorithm. The post-quantum edition can be built using the shared profile and vectors and its own specifications without the SmartAccount ABI or Coq model.

The account edition labels the eight-item project register as shared. Hardware wallet PQ signing and candidate scheme activation belong to the signature workstream. The signature edition distinguishes the 37-byte preimage from the 32-byte Dnative digest and displays the full test vector on a single line per field.

## Reading the diagrams

Each edition contains four illustrated walkthroughs. SmartAccount slides 4, 5 and 7 follow one address through a change of signer, show how a proof meets the current key and compare opening with a registered payment. Slide 18 traces a guarded call. Native signature slides 3 and 9 show verification inputs and the ordered invocation fields. Slides 18 and 20 trace a device round trip and distinguish restoring a device from moving funds. The corresponding paper figures use the slide number minus one.

Slide 6 and Exhibit 05 in both editions show the VerificationScript byte layout. Each lettered segment occupies its exact share of the script. Read inclusive decimal offsets from zero and hexadecimal bytes in wire order. The account example contains 60 bytes and the native signature example contains 39. The leading VarBytes length and the InvocationScript are outside both bands. Compare the grouped fields and the complete paper example to `protocol/vectors.json`. A gap, a changed opcode, a missing byte or a mismatched fixture must fail the build. Keep the presentation script files in LF so the same source and ZIP compare byte for byte after a Windows checkout.

The optional suffix in a chapter header such as `flow.join` selects the diagram. A join reads across two input lanes into one result. A choice starts with one question and follows either row. A timeline keeps the fixed address above the events. A parts diagram combines three ordered fields. A handoff reads across the upper row and returns along the lower row. Each node has a heading and detail in both languages. Keep the diagram text in the chapter source, the editable PowerPoint connections in the template and the corresponding print layout in the builder. Check both endpoints of each connection and all printed labels after a template edit. A missing field or unknown layout must stop publication. These static diagrams require no network calls or changes to transaction handling.

## Build and check

From the repository root use the existing material dependencies and frontend Chromium installation.

```sh
python -X utf8 -B scripts/build_materials.py --protocol smartaccount
python -X utf8 -B scripts/build_materials.py --protocol pq
python -X utf8 -B scripts/build_materials.py --protocol pq --check
python -X utf8 -B scripts/build_materials.py --check
python -X utf8 -B -m unittest scripts.test_materials
```

Omit the selector to build or check both. Each successful task reports its slide and page counts. Missing files, inconsistent vectors, invalid bindings, misplaced subject matter, changed script text and invalid page destinations fail validation. The PDF and presentation assets are local and the check uses the published files without starting a browser. Publish the six artifacts of each task together. Existing SmartAccount links remain valid. The new post-quantum family has its own filename prefix. These publication changes require no network or contract migration.

## Technical edition and reader contract

Each chapter opens with a design question or decision, explains its mechanism and works through a consequence. The paper has a linked contents page, numbered exhibits, text references and a technical appendix. The talks take 24 slides for SmartAccount and 21 for native signatures, including covers. Each slide includes an editable exhibit and a speaking narrative with local sources. The same bilingual chapter files in `scripts/publications/` supply the body, figure captions and presenter notes. The layout templates keep offline builds independent of a slide editor.

The account walkthrough follows the Neo Express receipt across heights 18–20. It separates opening from payment, identity from authority and logical revocation from storage reclamation. It derives the 2-of-3 mask and inclusive time window, then distinguishes local proof coverage from network adoption. The signature walkthrough reconstructs a digest, measures the serialized witness including length prefixes, explains wallet and device boundaries and separates migration from recovery. Numeric examples are conditional on their stated inputs. Changes to the exhibit structure require matching template slots. Rebuild and check both languages before distributing a replacement.

### Comparing payment sizes and governance results

Use the same ML-DSA-65 parameters in both editions. Include both VarBytes prefixes in a single witness. Native payment, proxy opening and routine proxy payment occupy 5,311 B, 5,330 B and 3,377 B respectively. Keep the 1,934 B comparison between payment paths separate from the 1,953 B difference between opening and later payments. The local four-validator governance run at heights 4 through 8 uses a different chain from the payment example at heights 18 through 20. The [verification register](VERIFICATION-AND-GATES.md) preserves the original publication counts alongside later results.

## Browser distribution

Open `/docs?doc=publications` from the documentation sidebar, the overview or the footer. The guide stays the default chapter.

Each protocol has its own reading path and uses the current interface language. Changing languages keeps the reader on this chapter. PDF opens in a separate tab. The presentation and Markdown script download with their original filenames. The draft status applies to both protocols.

The static build references the two editions of each of the six documents directly from `docs/`. Build the frontend from the checkout after regenerating the publications. Missing files must stop the build. The site serves these files locally, without fetching a PDF or a deck on page load. No wallet, RPC endpoint or new backend is required. Run `npm --prefix frontend run test:e2e:browser` to compare the published bytes with all twelve source files, check the language switch and exercise mobile navigation.

## Download packages

Run `python scripts/build_materials.py --pack dist/publications` after producing the final papers and decks. This verifies the existing files and packages each protocol separately. It never runs the editor or rebuilds the papers. Add `--protocol pq` or `--protocol smartaccount` to update just one package. The output directory is local. Distribution remains a separate step.

Each of `Neo-SmartAccount.zip` and `Neo-Post-Quantum.zip` contains the PDF, PPTX and script under both `zh-CN/` and `en-US/`. Packaging reads only the six named files for that protocol. It checks their uncompressed bytes in a temporary archive before replacing that protocol’s previous download. Validation or write errors leave its previous download in place. Peak working space is one temporary package plus the current file being checked.

Run `python scripts/build_materials.py --check --pack dist/publications` before sharing. This read-only check rejects missing or damaged packages, unexpected or duplicate entries and stale content, even when the number of slides has stayed the same. To migrate an existing download directory, use it as the pack destination, then run the read-only check. No network access or wallet data is needed for packaging.

### SmartAccount source identifiers

The final appendix keeps each ownership label and each SHA-256 digest on one line. Use the full 64-character digest from the NEP index. The extra width comes from the adjacent columns. Recheck the last page in both languages after refreshing the NEP index. Content-only changes to the checksums require regenerating the two SmartAccount PDFs and refreshing the bilingual ZIP. When PQ wallet or native witness drafts change, refresh the PQ appendix and archive as well.
