# SmartAccount publication and interface design

Multi-line flowchart labels must fit their SVG boxes after insertion into the article. Keep the renderer’s own text metrics for diagram content. Check the final line as well as the overall diagram width.

The home page leads to a read-only inspector. The [two protocols](PROTOCOL-PUBLICATIONS.md) have separate publications for reading and projection. Keep the public activation warning, verification scope, ABI, examples and notes tied to the material generator.

## Shared artwork and type

Use a white canvas, ink (#092621), jade (#00664f) and a pale mint wash (#edf9f4). Keep warning labels in words. SmartAccount uses jade. The two glass links in `frontend/public/protocol-links.jpg` are decorative. The signature protocol uses cobalt (#134ac0) and a glass lattice from `scripts/templates/pq-lattice.jpg`. Preserve each image’s proportions and embed it in the corresponding paper and deck so files can be read offline. Never rasterize protocol text. The web title wraps between the network and product names. Keep both actions, keyboard focus and language controls visible on narrow screens.

## Reading and projection

The A4 edition includes a linked contents page with twelve destinations, running page numbers, repeated table heads and unbroken rows. Check both language editions after pagination. Keep the slides wide, with sentence-level titles, editable tables, a prominent topic and consistent page navigation. Use at least 12 pt for table content. Long code and reference identifiers need a separate line or a wider column. Preserve 23 notes for SmartAccount and 20 for the signature protocol, with matching script headings.

## Reproduction

The editable Office layouts live in `scripts/templates/witness-first.pptx` and `scripts/templates/post-quantum.pptx`. Each double-braced field occupies a single text run. A path such as `{{rows.1.1}}` means the second cell in the first data row on this slide. Both editions use the same slots. Change layout in the template and copy in `scripts/publications/smartaccount.txt` or `scripts/publications/pq.txt`. Keep one slot for every field, including notes. The renderer escapes XML and rejects missing or extra fields before writing the output. The cover picture is refreshed from the matching local asset at build time.

From the repository root with the material and frontend dependencies installed, run

```sh
python -X utf8 -B scripts/build_materials.py
python -X utf8 -B scripts/build_materials.py --check
python -X utf8 -B -m unittest scripts.test_materials
npm --prefix frontend run test:e2e:browser
```

Each task reads its own JPEG and the relevant repository evidence. Missing artwork or mismatched evidence must fail the build. Inspect the exported pages and slides at presentation size. Check both languages at desktop and phone widths, including long account labels. Publish each protocol’s two language editions together through the existing release process. No RPC changes, external image requests or data migration are required.

## Reading protocol tables

Keep semantic table headers and rows together. At a 390 px viewport the three columns of the payment example fit side by side. At 320 px preserve the text size and scroll the table. When a table is wider than the article, readers must be able to reach the last column by touch or keyboard without moving the whole page sideways. The focus ring should identify the scroll area. Keep headings and paragraphs aligned with the article, including when the chapter sidebar is visible on a tablet. The two protocol editions use their existing cover art in the documentation library. Reading the guide does not fetch the publication files. Inline code may break across lines but must stay within the text column.

The guide starts with the payment decision and keeps the derivation formulas and algorithm registry below the example. Follow the sequence link to `/docs?doc=payments` for two diagrams taken from the wallet book. The first traces the three local transactions, the second explains address derivation and key lookup. Keep labels legible at phone width, allow diagram scrolling by keyboard, and leave the accompanying text and table available if a diagram fails to render. Load the diagram engine only for illustrated chapters. Link the overview to the same example and the architecture chapter. Keep source paths for material without a corresponding web chapter. Regenerate the bilingual chapters with `node scripts/sync-frontend-docs.mjs` before building the site. The verification diagram reads from top to bottom. Include both opening proofs and both session scopes, and distinguish the verification trigger from the application calls. Fit it inside the desktop article at 1440 px. Leave clearance between sequence labels and the lifelines. No protocol or network migration is needed.

## Comparing address types

Link the address benefit on the home page and the account inspector to `/docs?doc=compare`. Show the native address in cobalt and the two steps of a single SmartAccount in jade. Keep the choice of address separate from choosing a signing algorithm. Identify the 39 B and 60 B sizes as verification scripts so readers can distinguish them from address lengths. Provide a word label and exact byte count for every bar. Switching between launch algorithms or languages must preserve the route and selection, recompute all three rows without fetching account data, and keep the numeric breakdown legible at 320 px. Explain the key row separately from full fees. Keep live fee estimates under the inspector's verified network. Use the installed SDK and existing site build, with no new service, background RPC or stored preference.

## Transaction references and historical records

Keep three tasks distinct. The console offers an account lookup and a secondary transaction hash link alongside the reading list. Opening `/transaction-info` shows a local format check. Paste a 32-byte transaction hash in display order, with optional `0x` or `0X` and surrounding whitespace. For example, 64 lowercase a characters become `0x` followed by those same characters. A successful submission opens `/transaction-info/:txid` and preserves any explicit network selection. A malformed link or entry keeps the editor available with a localized explanation. Never shorten the input to make it fit. An empty route has no error until the first submission. A valid reference shows the entire hash, copy control, and an optional external link to the configured explorer. It neither consults a node nor implies confirmation. The external page opens only on user action.

The `/tx/:draftId` route alone loads the historical draft store and collaboration UI. Keep the original read, collaborator and operator actions. Separate the recorded fields and unverified signature count from links, and show the latest recorded broadcast hash only when one exists. The persisted status is historical, not a receipt. Keep a missing record actionable with a way back to the console. A hash reference must never load an archive by accident. Do not add a wallet, transaction submission or background network request to either page.

Apply the same type scale, jade controls and keyboard outlines as account lookup. Render long identifiers in full, allow selection and wrapping, and give copy buttons a visible label and a 44 px target. A rejected clipboard operation must offer manual copying. Changing languages must update notices, including existing errors, without losing the current value. Keep the fallback route short, with one way home and relevant alternatives. Use the system type stack even offline. Remove the legacy remote font dependency. Preserve the console illustration inside its own clipped area.

Deploy through the usual frontend build with SPA route fallback. No database, on-chain or link migration is required. Verify both languages on the built app, including 320 px and 1440 px, valid and malformed links, missing records and clipboard errors. Compare the sum of decoded script sizes on a cold reference route with the same browser, viewport and test hash before and after splitting the bundle.

### One verification script

Lead the comparison page with the single SmartAccount lifecycle and the fixed 60 B script. Mark opening, regular signing and key rotation in order. Keep the 39 B and traditional formats in an optional comparison for existing addresses. Use the same size calculator for the opening and later payments. A change of algorithm in this calculator updates the estimates only. Keep scheme and optional comparison state when switching languages. Narrow layouts should read in the same order with no horizontal page scroll.
