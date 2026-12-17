"""Publication checks exercise the shipped files as well as temporary edits."""
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile

from scripts import build_materials as bm


class PublicationArchives(unittest.TestCase):
    def test_iara_signer_comparison(self):
        truth = bm.pq_materials.load(bm.PROTO)
        active = {f"{row['id']:02}": row for row in truth["profile"]["scheme"] if row["launchStatus"] == "Active"}
        for lang in ("zh-CN", "en-US"):
            slides = bm.build_slides_data(truth, lang)
            rows = next(s["rows"] for s in slides if any("Falcon-padded-1024" in row for row in s["rows"]))
            self.assertEqual([r[0] for r in rows[1:]], list(active))
            for scheme, name, key, sig, status in rows[1:]:
                self.assertIn(name, active[scheme]["name"])
                self.assertEqual([key, sig, status], [f"{active[scheme]['keyBytes']:,}",
                                                       f"{active[scheme]['signatureBytes']:,}", "Active"])
            self.assertIn("270", str(slides))
            self.assertIn("HF_Iara", str(slides))
            self.assertNotIn("HF_PostQuantum", str(slides))

    def test_fee_appendix_matches_invocations_and_fee_columns(self):
        truth = bm.pq_materials.load(bm.PROTO)
        for lang, labels in [("zh-CN", ["编号", "开户调用 B", "后续单签调用 B"]),
                             ("en-US", ["ID", "Opening invocation B", "Later invocation B"])]:
            appendix = bm.build_whitepaper_sections(truth, lang)[-1]["body"]
            table = bm.exhibit([[*labels, "F 300,000", "F 300,001"], *truth["tc4"]], True)
            self.assertTrue(table in appendix, lang)

    def test_tables_reject_inconsistent_row_widths(self):
        for rows in ([], [[]], [["ID", "Fee"], ["04"]], [["ID"], ["04", "Fee"]]):
            with self.assertRaisesRegex(ValueError, "column"):
                bm.exhibit(rows, True)

    def test_account_appendix_keeps_each_digest_and_owner_whole(self):
        from hashlib import sha256
        truth = bm.load_truth()
        draft = "nep-smartaccount-paymaster.md"
        self.assertNotIn(draft, dict(bm.pq_materials.load(bm.PROTO)["sources"]))
        expected = sha256((bm.PROTO / "neps" / draft).read_text("utf8").encode("utf8")).hexdigest()
        self.assertIn((draft, expected), [(item["file"], item["sha256"]) for item in truth["neps"]])
        for _, _, pdf, lang in bm.outputs(truth):
            with bm.pymupdf.open(pdf) as document:
                lines = [line.strip() for line in document[-1].get_text().splitlines()]
            for term in ("HF_Iara", "setFeePlan", "revokeFeePlan", "getFeePlan", "hasUsedFeePlan"):
                self.assertIn(term, " ".join(lines), lang)
            for item in truth['neps']:
                if item['file'].startswith('nep-smartaccount'):
                    self.assertIn(item['sha256'], lines, lang)
            for row in truth['boundaries']['boundaries']:
                self.assertIn(row['owner'], lines, lang)

    def test_account_examples_in_both_opening_exhibits(self):
        for lang, terms in (("zh-CN", ["传统", "单签"]),
                            ("en-US", ["Traditional", "single"])):
            for family in ({}, {"protocol": "pq"}):
                for deck, script, paper, language in bm.outputs(family):
                    if language != lang:
                        continue
                    exhibit = bm.Presentation(deck).slides[1]
                    with bm.pymupdf.open(paper) as pdf:
                        for section in (str(list(bm.slide_content(exhibit))), script.read_text(encoding="utf-8"),
                                        "".join(p.get_text() for p in list(pdf)[:5])):
                            for term in (*terms, "SmartAccount", "40 B", "60 B"):
                                self.assertIn(bm.compact(term), bm.compact(section), deck.name)

    def test_pack_and_verify_separate_bilingual_downloads(self):
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp) / "downloads"
            self.assertTrue(bm.package_materials({}, directory, check=True))
            self.assertFalse(directory.exists())
            for truth, name in [({}, "Neo-SmartAccount.zip"), ({"protocol": "pq"}, "Neo-Post-Quantum.zip")]:
                archive = directory / name
                self.assertTrue(bm.package_materials(truth, directory, check=True))
                self.assertFalse(archive.exists())
                self.assertEqual(bm.package_materials(truth, directory, check=False), [])
                original = archive.read_bytes()
                self.assertEqual(bm.package_materials(truth, directory, check=True), [])
                self.assertEqual(archive.read_bytes(), original)
                with ZipFile(archive) as package:
                    self.assertEqual(len(package.namelist()), 6)
                    for deck, script, paper, lang in bm.outputs(truth):
                        for path in (deck, script, paper):
                            self.assertEqual(package.read(f"{lang}/{path.name}"), path.read_bytes())
            self.assertEqual(len(list(directory.iterdir())), 2)

    def test_read_only_check_detects_drift_and_failed_refresh_preserves_download(self):
        with tempfile.TemporaryDirectory() as tmp:
            directory = Path(tmp)
            path = directory / "Neo-SmartAccount.zip"
            path.write_bytes(b"damaged")
            self.assertTrue(bm.package_materials({}, directory, check=True))
            with ZipFile(path, "w") as package:
                for deck, script, paper, lang in bm.outputs({}):
                    for source in (deck, script, paper):
                        package.writestr(f"{lang}/{source.name}", b"old" if source == script else source.read_bytes())
            self.assertIn("script.md", str(bm.package_materials({}, directory, check=True)))
            with ZipFile(path, "a") as package:
                package.writestr("extra.md", b"extra")
            self.assertIn("entries", str(bm.package_materials({}, directory, check=True)))
            previous = path.read_bytes()
            with patch.object(ZipFile, "write", side_effect=OSError("write failed")):
                self.assertIn("write failed", str(bm.package_materials({}, directory, check=False)))
            with patch.object(ZipFile, "read", return_value=b"wrong bytes"):
                self.assertIn("stale", str(bm.package_materials({}, directory, check=False)))
            self.assertEqual(path.read_bytes(), previous)
            self.assertEqual(list(directory.iterdir()), [path])

    def test_failed_document_check_never_refreshes_packages(self):
        with patch.object(bm.sys, "argv", ["build_materials.py", "--pack", "dist", "--protocol", "smartaccount"]), \
                patch.object(bm, "check_materials", return_value=["stale"]), \
                patch.object(bm, "package_materials") as pack, patch("builtins.print"):
            with self.assertRaises(SystemExit) as failure:
                bm.main()
            self.assertEqual(failure.exception.code, 1)
            pack.assert_not_called()


class PublishedEvidence(unittest.TestCase):
    def test_paymaster_is_a_separate_proposal_in_account_publications(self):
        for deck, script, paper, lang in bm.outputs(bm.load_truth()):
            with self.subTest(lang=lang):
                pages = bm.Presentation(deck).slides
                self.assertEqual(len(pages), 27)
                visible = [bm.compact(str(list(bm.slide_content(s)))) for s in pages]
                self.assertIn("v1", visible[10])
                self.assertNotIn("0x05", visible[10])
                with bm.pymupdf.open(paper) as pdf:
                    self.assertEqual(pdf.get_toc()[-1][2], 27)
                    chapter = bm.compact(pdf[26].get_text() + pdf[27].get_text())
                    for value in ("0C 01 05", "65 B", "planId", "bootstrapAccount", "actor20", "1B", "target20"):
                        self.assertIn(bm.compact(value), chapter)
                text = bm.compact(script.read_text("utf8"))
                for content in ("".join(visible[25:]), text, chapter):
                    for value in ("Paymaster", "0x05", "03", "04", "08", "09", "FAULT", "596 GAS",
                                  "合约" if lang == "zh-CN" else "contract",
                                  "每个地址" if lang == "zh-CN" else "per address",
                                  "转调" if lang == "zh-CN" else "forwarding",
                                  "候选块无效" if lang == "zh-CN" else "Invalid candidate block",
                                  "名额不变" if lang == "zh-CN" else "quota unchanged",
                                  "Iara"):
                        self.assertIn(bm.compact(value), content)
                    self.assertNotIn(bm.compact("转出方支付" if lang == "zh-CN" else "source account pays"), content)
                for content in (text, chapter):
                    for value in ("nep-smartaccount-paymaster.md", "HALT", "AccountCreated", "Transfer", "ASSERT",
                                  "105 B", "65 B", "0C 01 05", "planId", "0x0B", "perUser",
                                  "强制迁入" if lang == "zh-CN" else "mandatory migration",
                                  "隔离快照" if lang == "zh-CN" else "isolated snapshot"):
                        self.assertIn(bm.compact(value), content)

    def test_account_activation_default(self):
        for suffix in (".md", ".zh-CN.md"):
            for name in ("OPERATIONS", "SA-POST-QUANTUM", "SA-PQ-ROADMAP"):
                with self.subTest(name=name, suffix=suffix):
                    content = (bm.DOCS / (name + suffix)).read_text(encoding="utf-8")
                    self.assertIn("HF_Iara", content)
                    self.assertNotIn("SmartAccountActivationHeight", content)
            wallet = (bm.DOCS / ("SA-WALLET-EXPERIENCE" + suffix)).read_text(encoding="utf-8")
            self.assertIn("`HF_Iara`", wallet)
        for path in (bm.SCRIPT_ZH, bm.SCRIPT_EN):
            text = path.read_text(encoding="utf-8")
            for term in ("HF_Iara", "H + 1", "H + 2"):
                self.assertIn(term, text)
            self.assertNotIn("SmartAccountActivationHeight", text)

    def test_account_continuity_diagrams(self):
        from zipfile import ZipFile
        from xml.etree import ElementTree
        import json
        replay = json.loads((bm.DOCS / "engineering/NEO-EXPRESS-GAS-PAYMENT.json").read_text("utf8"))["combined"]
        self.assertEqual([(r["stage"], r["height"], r["epoch"], r["custodyScheme"]) for r in replay["results"]],
                         [("openingPayment", 18, 1, 4), ("rotation", 19, 2, 1), ("rotatedPayment", 20, 2, 1)])
        for draft in ("nep-smartaccount", "nep-smartaccount-client-interop"):
            text = (bm.PROTO / "neps" / (draft + ".md")).read_text("utf8")
            self.assertIn("```mermaid\nflowchart", text)
        for lang, suffix in (("zh-CN", ".zh-CN.md"), ("en-US", ".md")):
            wallet = (bm.DOCS / ("SA-WALLET-EXPERIENCE" + suffix)).read_text("utf8")
            for label in ("sequenceDiagram", "flowchart", replay["proxy"], "initialPublicKey", "accountId"):
                self.assertIn(label, wallet)
            chain = [(0, 1), (1, 2), (2, 3)]
            join = [(0, 1), (2, 3), (1, 4), (3, 4)]
            choice = [(0, 1), (0, 3), (1, 2), (3, 4)]
            for name, diagrams in (
                ("SmartAccount", {5: [(1, 2), (2, 3)], 6: join, 8: choice, 12: chain, 19: chain, 20: chain, 26: chain}),
                ("Post-Quantum", {4: join, 10: [(0, 3), (1, 3), (2, 3)], 13: chain, 15: chain, 19: chain, 21: choice}),
            ):
                with self.subTest(lang=lang, protocol=name):
                    with ZipFile(bm.DOCS / f"Neo-{name}-Protocol-Design-{lang}.pptx") as deck:
                        for page in diagrams:
                            part = deck.read(f"ppt/slides/slide{page}.xml")
                            tree = ElementTree.fromstring(part)
                            steps = {n.get("name"): n.get("id") for n in tree.findall(".//{*}cNvPr")}
                            links = [(c.find(".//{*}stCxn").get("id"), c.find(".//{*}endCxn").get("id"))
                                     for c in tree.findall(".//{*}cxnSp")]
                            self.assertCountEqual(links, [(steps[f"Flow step {i}"], steps[f"Flow step {j}"])
                                                          for i, j in diagrams[page]])
                    with bm.pymupdf.open(bm.DOCS / f"Neo-{name}-Whitepaper-{lang}.pdf") as pdf:
                        text = bm.compact("".join(page.get_text() for page in pdf))
                        if name == "SmartAccount":
                            for term in [replay["proxy"], "initialPublicKey", "accountId", "confirmGasPayment"]:
                                self.assertIn(term, text)
                        else:
                            self.assertIn("SmartAccount", text)

    def test_independent_publications(self):
        import subprocess
        import sys
        for task in ("smartaccount", "pq"):
            with self.subTest(task=task):
                result = subprocess.run([sys.executable, "-X", "utf8", "-B", bm.__file__,
                                         "--protocol", task, "--check"], capture_output=True, text=True)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
                self.assertIn(f"PASS: {task}", result.stdout)
        for lang in ("zh-CN", "en-US"):
            for name, size, chapters in (("SmartAccount", 27, 13), ("Post-Quantum", 22, 12)):
                stem = bm.DOCS / f"Neo-{name}-Protocol-Design-{lang}"
                deck = bm.Presentation(stem.with_suffix(".pptx"))
                self.assertEqual(len(deck.slides), size)
                with bm.pymupdf.open(bm.DOCS / f"Neo-{name}-Whitepaper-{lang}.pdf") as pdf:
                    self.assertEqual(len(pdf.get_toc()), chapters)
                    paper = "".join(page.get_text() for page in pdf)
                    self.assertEqual(len(pdf[1].get_links()), chapters)
                visible = str([list(bm.slide_content(s)) for s in deck.slides])
                if name == "Post-Quantum":
                    self.assertIn("DsaTx · 32 B", paper)
                    self.assertEqual(next(s for s in deck.slides[0].shapes if hasattr(s, "image")).image.blob,
                                     (bm.ROOT / "scripts/templates/pq-lattice.jpg").read_bytes())
                    for shape in deck.slides[8].shapes:
                        if shape.has_text_frame and len(shape.text) == 64:
                            self.assertGreaterEqual(shape.width, 800 * 9525, shape.text)
                script = stem.with_suffix(".script.md").read_text(encoding="utf-8")
                for text in (paper, visible, script):
                    if name == "SmartAccount":
                        self.assertNotIn("CheckSigGeneric", text)
                        for key in ("rotateCustody", "grantSessionKey", "initiateRecovery"):
                            self.assertIn(key, text)
                    else:
                        payer = "更换付款人" if lang == "zh-CN" else "changing the payer"
                        self.assertIn(bm.compact(payer), bm.compact(text).lower())
                        for key in ("SmartAccount.verify", "DsaTx", "HF_Iara", "ML-DSA-65", "SQIsign", "Falcon-padded-1024"):
                            self.assertIn(key, text)
                        for key in ("CheckSigGeneric", "PostQuantumWitnessHeight", "Dnative"):
                            self.assertNotIn(key, text)

    def test_template_binding(self):
        self.assertEqual(bm.bind_fields("{{row.0}}", {"row": ["< & >"]}), "&lt; &amp; &gt;")
        with self.assertRaisesRegex(ValueError, "missing"):
            bm.bind_fields("{{unknown}}", {"row": ["value"]})
        with self.assertRaisesRegex(ValueError, "unused"):
            bm.bind_fields("{{row.0}}", {"row": ["one", "two"]})

    def test_publication_layout(self):
        for deck, paper in ((bm.DECK_EN, bm.WP_EN), (bm.DECK_ZH, bm.WP_ZH)):
            with self.subTest(language=deck.name):
                slides = bm.Presentation(deck).slides
                images = [s for s in slides[0].shapes if hasattr(s, "image")]
                self.assertEqual(len(images), 1)
                self.assertEqual(images[0].image.blob, (bm.ROOT / "frontend/public/protocol-links.jpg").read_bytes())
                for slide in slides:
                    for shape in slide.shapes:
                        if shape.has_table:
                            for cell in shape.table.iter_cells():
                                for paragraph in cell.text_frame.paragraphs:
                                    for run in paragraph.runs:
                                        self.assertGreaterEqual(run.font.size.pt, 12, cell.text)
                with bm.pymupdf.open(paper) as pdf:
                    self.assertTrue(pdf[0].get_images())
                    destinations = [link.get("page") for link in pdf[1].get_links()]
                    for i in range(1, 14):
                        page = next(p.number for p in pdf if f"[SEC-{i:02}]" in p.get_text())
                        self.assertIn(page, destinations)
                        destinations.remove(page)

    def test_current_reader_contracts(self):
        spec = (bm.PROTO / "NEO_SmartAccount_Protocol.md").read_text(encoding="utf-8")
        self.assertIn("Mode 1 = `0x02`/`0x04`", spec)
        for suffix in (".md", ".zh-CN.md"):
            operations = (bm.DOCS / ("OPERATIONS" + suffix)).read_text(encoding="utf-8")
            self.assertIn("HF_Iara", operations)
            self.assertNotIn("PostQuantumWitnessHeight", operations)
            self.assertNotIn("SmartAccountActivationHeight", operations)
            pq = (bm.DOCS / ("SA-POST-QUANTUM" + suffix)).read_text(encoding="utf-8")
            self.assertIn("05", pq)
            self.assertRegex(pq, "permanently reserved|永久保留")
            self.assertIn("HF_Iara", (bm.DOCS / ("SA-PQ-ROADMAP" + suffix)).read_text(encoding="utf-8"))
            arch = (bm.DOCS / ("ARCHITECTURE" + suffix)).read_text(encoding="utf-8")
            self.assertIn("0x04", next(line for line in arch.splitlines() if line.startswith("| `DsaTx`")))
            self.assertNotIn("`0x00`–`0x03`", arch)
            self.assertIn("0x02 || U8(M) || U8(N)", arch)
            readme = (bm.ROOT / ("README" + suffix)).read_text(encoding="utf-8")
            self.assertIn("formal/check_cil.py", readme)
            self.assertIn("201,600", (bm.DOCS / ("SECURITY" + suffix)).read_text(encoding="utf-8"))
            wallet = (bm.DOCS / ("SA-WALLET-EXPERIENCE" + suffix)).read_text(encoding="utf-8")
            self.assertIn("[0, guardianGen, [], Null]", wallet)
            self.assertIn("guardianThresholdM > 0", wallet)
            self.assertNotRegex(wallet, r"getRecovery\(accountId\) [!=]= null")
        nep = (bm.PROTO / "neps/nep-smartaccount.md").read_text(encoding="utf-8")
        self.assertNotIn("readyHeight = h + 40,320", nep)
        self.assertNotIn("1,560 .NET tests", nep)

    def test_verification_script_byte_maps(self):
        from copy import deepcopy
        for truth, key, lengths in (
            (bm.load_truth(), "smartAccountProxyScriptHex", [2, 20, 3, 8, 22, 5]),
                (bm.pq_materials.load(bm.PROTO), "smartAccountProxyScriptHex", [2, 20, 3, 8, 22, 5]),
        ):
            for deck, script, paper, lang in bm.outputs(truth):
                layout = bm.build_slides_data(truth, lang)[6]
                self.assertEqual(layout["kind"], "wire")
                literal = truth["vectors"]["fixtures"][key]
                self.assertEqual(layout["widths"], lengths)
                self.assertEqual(layout["wire"], literal)
                band, = [s.table for s in bm.Presentation(deck).slides[6].shapes if s.has_table]
                self.assertEqual(len(band.columns), len(lengths))
                unit = sum(col.width for col in band.columns) / sum(lengths)
                for i, size in enumerate(lengths):
                    self.assertAlmostEqual(band.columns[i].width / unit, size, places=3)
                    self.assertEqual(band.cell(0, i).text, chr(65 + i))
                with bm.pymupdf.open(paper) as pdf:
                    self.assertIn(literal, bm.compact(pdf[7].get_text()))
                self.assertIn(literal, script.read_text("utf8"))
            for offset in (0, 2, sum(lengths) - 1, None):
                bad = deepcopy(truth)
                payload = bytearray.fromhex(literal)
                if offset is None:
                    payload.pop()
                else:
                    payload[offset] ^= 1
                bad["vectors"]["fixtures"][key] = payload.hex()
                with self.assertRaisesRegex(ValueError, "VerificationScript"):
                    bm.build_slides_data(bad, "en-US")

    def test_registered_authority_map_is_editable_and_matches_both_papers(self):
        from xml.etree import ElementTree as ET
        expected = "AB BC CD DE DF DG EH FH GH HI HJ HK DL".split()
        self.assertCountEqual(bm.AUTHORITY_EDGES, expected)
        labels = {}
        for truth in (bm.load_truth(), bm.pq_materials.load(bm.PROTO)):
            for deck, script, paper, lang in bm.outputs(truth):
                slide = bm.build_slides_data(truth, lang)[2]
                names = [row[0] for row in slide["rows"]]
                self.assertEqual(len(set(names)), 12)
                self.assertEqual(names, labels.setdefault(lang, names))
                with ZipFile(deck) as z:
                    tree = ET.fromstring(z.read("ppt/slides/slide3.xml"))
                nodes = {s.find(".//{*}cNvPr").get("id"): "".join(s.itertext())
                         for s in tree.findall(".//{*}sp")}
                codes = {key: chr(65 + names.index(text)) for key, text in nodes.items() if text in names}
                self.assertEqual(len(codes), 12)
                links = []
                for edge in tree.findall(".//{*}cxnSp"):
                    links.append("".join(codes[edge.find(".//{*}" + end).get("id")] for end in ("stCxn", "endCxn")))
                    self.assertEqual(edge.find(".//{*}tailEnd").get("type"), "triangle")
                self.assertCountEqual(links, expected)
                html = bm.diagram_html(slide)
                for edge in expected:
                    self.assertEqual(html.count(f'data-edge="{edge}"'), 1)
                with bm.pymupdf.open(paper) as pdf:
                    self.assertEqual(len(pdf), 24 if truth.get("protocol") == "pq" else 34)
                    visible = bm.compact(pdf[3].get_text())
                for name in names:
                    self.assertIn(bm.compact(name), visible)
                    self.assertIn(name, script.read_text("utf8"))
        self.assertEqual(labels["zh-CN"], ["统一账户地址", "60 B VerificationScript", "SmartAccount.verify",
            "链上账户授权记录", "单钥授权", "多人门限", "会话委托", "统一密码算法注册表",
            "ECDSA", "ML-DSA-65", "未来签名算法", "原址换钥与社会恢复"])

    def test_diagram_sources_and_printed_nodes(self):
        for truth, layouts in (
            (bm.load_truth(), {3: "authority", 5: "timeline", 6: "join", 8: "choice", 19: "handoff", 26: "handoff"}),
            (bm.pq_materials.load(bm.PROTO), {3: "authority", 4: "join", 10: "parts", 19: "handoff", 21: "choice"}),
        ):
            for deck, script, paper, lang in bm.outputs(truth):
                slides = bm.build_slides_data(truth, lang)
                with bm.pymupdf.open(paper) as pdf:
                    pages = [bm.compact(page.get_text()) for page in pdf]
                saved = bm.Presentation(deck)
                for number, layout in layouts.items():
                    slide = slides[number - 1]
                    self.assertEqual(slide.get("diagram"), layout)
                    fields = [bm.compact(cell) for row in slide["rows"] for cell in row]
                    visible = bm.compact("".join(bm.slide_content(saved.slides[number - 1])))
                    self.assertTrue(all(field in visible for field in fields), (deck, number))
                    self.assertTrue(any(all(field in page for field in fields) for page in pages), (paper, number))
                    for invalid in (dict(slide, rows=slide["rows"][:-1]), dict(slide, diagram="unknown")):
                        with self.assertRaises(ValueError):
                            bm.diagram_html(invalid)

    def test_technical_edition(self):
        for lang in ("zh-CN", "en-US"):
            for name, terms in (("SmartAccount", ["0x0005", "20.385", "403,300", "3,313", "DsaGuardian"]),
                                ("Post-Quantum", ["5,330", "4e454f33", "33,423,993", "SHAKE256", "Argon2id"])):
                with self.subTest(lang=lang, protocol=name):
                    slides = bm.Presentation(bm.DOCS / f"Neo-{name}-Protocol-Design-{lang}.pptx").slides
                    visible = bm.compact(str([list(bm.slide_content(s)) for s in slides]))
                    with bm.pymupdf.open(bm.DOCS / f"Neo-{name}-Whitepaper-{lang}.pdf") as paper:
                        self.assertGreaterEqual(len(paper), len(slides) + 1)
                        body = bm.compact("".join(p.get_text() for p in paper))
                        for term in terms:
                            self.assertIn(term, visible)
                            self.assertIn(term, body)
                    for slide in list(slides)[1:]:
                        notes = slide.notes_slide.notes_text_frame.text
                        self.assertIn("Sources", notes)
                        self.assertGreater(len(notes.split("Sources")[0]), 120 if lang == "zh-CN" else 310)

    def test_native_witness_fixtures_are_checked_before_publication(self):
        import json
        import shutil

        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "neps").mkdir()
            shutil.copyfile(bm.PROTO / "profile.json", root / "profile.json")
            for name in bm.pq_materials.NEPS:
                shutil.copyfile(bm.PROTO / "neps" / name, root / "neps" / name)
            for path, error in [
                (("profileDigest",), "fingerprint"),
                (("signingDomains", "DsaTx", "digestHex"), "DsaTx"),
                (("fixtures", "smartAccountProxyScriptHex"), "verification script"),
                (("schemeMetrics", 0, "signatureBytes"), "Descriptor mismatch"),
                (("schemeMetrics", 0, "smartAccountOpeningInvocationBytes"), "Invocation size"),
                (("schemeMetrics", 0, "smartAccountSingleGasAtF300k"), "TC-4"),
            ]:
                with self.subTest(field=path):
                    vectors = json.loads((bm.PROTO / "vectors.json").read_text("utf8"))
                    field = vectors
                    for key in path[:-1]:
                        field = field[key]
                    field[path[-1]] = 0
                    (root / "vectors.json").write_text(json.dumps(vectors), encoding="utf8")
                    with self.assertRaisesRegex(ValueError, error):
                        bm.pq_materials.load(root)

    def test_payment_comparison_and_concurrent_requests(self):
        for truth in (bm.load_truth(), bm.pq_materials.load(bm.PROTO)):
            for lang in ("zh-CN", "en-US"):
                with self.subTest(protocol=truth.get("protocol"), lang=lang):
                    slides = bm.build_slides_data(truth, lang)
                    narrative = " ".join(" ".join(slide["cues"]) for slide in slides)
                    for value in ("5,330", "3,377", "1,953"):
                        self.assertIn(value, narrative)
                    metric = next(s for s in slides if "1,953" in s["caption"])
                    for field in ("caption", "cues"):
                        altered = metric.copy()
                        if field == "caption":
                            altered[field] = metric[field].replace("1,953", "1,934")
                        else:
                            altered[field] = [s.replace("1,953", "1,934") for s in metric[field]]
                        with self.assertRaisesRegex(ValueError, "saving"):
                            bm.check_examples(truth, [altered if s is metric else s for s in slides])
                    if truth.get("protocol") != "pq":
                        self.assertEqual([r[0] for r in slides[16]["rows"][1:]],
                                         ["rotateCustody", "applyThreshold", "finalizeRecovery",
                                          "cancelThreshold", "cancelRecovery"])
                        events = ["ThresholdCancelled", "RecoveryCancelled", "CustodyRotated"]
                        offsets = [slides[11]["note"].index(name) for name in events]
                        self.assertEqual(offsets, sorted(offsets))
                        self.assertIn(f"{truth['tests']['native']:,}", str(slides[23]["rows"]))

    def test_technical_examples_follow_inputs(self):
        for family, field in [("pq", "smartAccountOpeningInvocationBytes"),
                              ("smartaccount", "smartAccountSingleInvocationBytes")]:
            with self.subTest(family=family):
                truth = bm.pq_materials.load(bm.PROTO) if family == "pq" else bm.load_truth()
                scheme = next(m for m in truth["vectors"]["schemeMetrics"] if m["id"] == 4)
                scheme[field] += 1
                with self.assertRaisesRegex(ValueError, field):
                    bm.build_slides_data(truth, "en-US")
        truth = bm.load_truth()
        truth["replay"]["results"][2]["epoch"] += 1
        with self.assertRaisesRegex(ValueError, "replay"):
            bm.build_slides_data(truth, "zh-CN")

    def test_baseline(self):
        truth = bm.load_truth()
        self.assertEqual(truth["proof_counts"], (54, 39, 10, 11))
        self.assertEqual(truth["tests"], dict(native=1724, sdk=74, package=5, rpc=11, frontend=345))
        self.assertEqual(bm.check_materials(truth), [])

    def test_protocol_distinctions(self):
        truth = bm.load_truth()
        for lang in ("zh-CN", "en-US"):
            slides = bm.build_slides_data(truth, lang)
            for token in ("0x60", "5,266", "3,313", "0x04", "201,600", "maxFeePerTx"):
                self.assertIn(token, str(slides))
            paper = str(bm.build_whitepaper_sections(truth, lang))
            self.assertIn("共用台账" if lang == "zh-CN" else "Shared project register", paper)
            self.assertEqual(len(truth["boundaries"]["boundaries"]), 8)
            for item in truth["boundaries"]["boundaries"]:
                self.assertIn(bm.html.escape(item["scope"]), paper)
                self.assertFalse(item["scope"].endswith("..."))
            pq = bm.build_slides_data(bm.pq_materials.load(bm.PROTO), lang)
            self.assertIn("M=0, N=1", str(slides))
            self.assertIn("custodyKeyHash", str(slides))
            self.assertIn(truth["vectors"]["signingDomains"]["DsaAdminReturnToSingle"]["ridHex"], paper)
            for marker in ("introduced", "retired", "H + 1"):
                self.assertIn(marker, str(pq))
            for deck in (slides, pq):
                notes = " ".join(s.get("note", "") for s in deck)
                self.assertIn("紧急冻结" if lang == "zh-CN" else "emergency freeze", notes)
            for token in ("66,576", "66,679"):
                self.assertIn(token, " ".join(s["note"] for s in pq))
            for token in ("54 + 39 + 10 = 103", "11", "65", "CIL"):
                self.assertIn(token, str(slides[23]))
            self.assertNotIn("HF_PostQuantum</code> (<code>H_SA", paper)
            self.assertIn("HF_Iara", paper)
            self.assertNotIn("SmartAccountActivationHeight", paper)
            self.assertIn("DsaMsg", paper)
            self.assertIn("开户子密钥" if lang == "zh-CN" else "origin child", paper)
            self.assertIn("0x02 || M || N", paper)
            self.assertIn("neo-sa-origin/v1", str(slides))
            for token in ("Coq 8.18.0", "0x04", "U16(0)", "25 B", "CIL", "1,724", "345", "201,600", "neo-sa-origin/v1"):
                self.assertIn(token, paper)

    def test_editorial_drift_is_rejected(self):
        truth = bm.load_truth()
        with tempfile.TemporaryDirectory() as tmp:
            deck = Path(tmp) / bm.DECK_EN.name
            script = Path(tmp) / bm.SCRIPT_EN.name
            pdf = Path(tmp) / bm.WP_EN.name
            slides = bm.Presentation(str(bm.DECK_EN))
            node = next(shape for shape in slides.slides[7].shapes if shape.name == "Flow step 0")
            node.text = "Stale registration status"
            slides.save(deck)
            script.write_bytes(bm.SCRIPT_EN.read_bytes() + b"\nUnreviewed text\n")
            with bm.pymupdf.open(bm.WP_EN) as doc:
                page = next(p for p in doc if p.search_for("1,724"))
                page.add_redact_annot(page.search_for("1,724")[0])
                page.apply_redactions()
                doc.save(pdf)
            with patch.multiple(bm, DECK_EN=deck, SCRIPT_EN=script, WP_EN=pdf):
                errors = bm.check_materials(truth)
            for name in (deck.name, script.name, pdf.name):
                self.assertTrue(any(name in error for error in errors), (name, errors))

    def test_missing_or_ambiguous_results_fail(self):
        doc = (bm.DOCS / "engineering/VERIFICATION-AND-GATES.md").read_text(encoding="utf-8")
        for bad in ("", doc + doc, doc.replace("1,724/1,724", "1,717/1,724")):
            with self.assertRaisesRegex(ValueError, "native"):
                bm.test_counts(bad)

    def test_record_layout_follows_native_codec(self):
        truth = bm.load_truth()
        codec = (bm.ROOT / "contracts/native/SmartAccount/SmartAccountRecords.cs").read_text(encoding="utf-8")
        bm.check_layout(codec, truth["profile"])
        with self.assertRaisesRegex(ValueError, "RevokedSessionSize"):
            bm.check_layout(codec.replace("RevokedSessionSize = 25", "RevokedSessionSize = 26"), truth["profile"])
        with self.assertRaisesRegex(ValueError, "recoveryWindowBlocks"):
            bm.check_layout(codec, dict(truth["profile"], recoveryWindowBlocks=1))
