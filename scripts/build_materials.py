#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""Single-source-of-truth generator and verifier for SmartAccount Witness-First
bilingual presentation decks (.pptx + .script.md) and A4 technical whitepapers (.pdf).

Reads protocol data, the release evidence ledger, Coq declarations and native source.
The check compares published contents with the reviewed bilingual templates.
The Iara release includes both ordinary payer signatures and standing fee plans.
Appendix A includes all four plan methods. Appendix D records the NEP hashes.

Usage:
    python scripts/build_materials.py          # build both protocols in English and Chinese
    python scripts/build_materials.py --check  # verify invariants & zero legacy drift
"""
import argparse
from contextlib import contextmanager
import base64
import html
import json
import re
import subprocess
import sys
import tempfile
from zipfile import ZIP_DEFLATED, BadZipFile, ZipFile
from zlib import error as CompressionError
from pathlib import Path

import pymupdf
from pptx import Presentation

ROOT = Path(__file__).resolve().parents[1]
if __package__:
    from . import pq_materials
else:
    import pq_materials
PROTO = ROOT / "protocol"
DOCS = ROOT / "docs"
COVER_ART = ROOT / "frontend" / "public" / "protocol-links.jpg"
RENDER_JS = ROOT / "scripts" / "render_whitepaper_pdf.mjs"

DECK_ZH = DOCS / "Neo-SmartAccount-Protocol-Design-zh-CN.pptx"
SCRIPT_ZH = DOCS / "Neo-SmartAccount-Protocol-Design-zh-CN.script.md"
DECK_EN = DOCS / "Neo-SmartAccount-Protocol-Design-en-US.pptx"
SCRIPT_EN = DOCS / "Neo-SmartAccount-Protocol-Design-en-US.script.md"
WP_ZH = DOCS / "Neo-SmartAccount-Whitepaper-zh-CN.pdf"
WP_EN = DOCS / "Neo-SmartAccount-Whitepaper-en-US.pdf"

FORBIDDEN_LEGACY = [
    "UserOperation",
    "executeUserOp",
    "validateUserOp",
    "Hscope5",
    "conformance-v5",
    "GovernanceModule",
    "RecoveryModule",
    "ThresholdPolicyModule",
    "DailyLimitHook",
    "WhitelistHook",
    "getNonceSequence",
    "getOperationDigest",
    "registerRekey",
    "66.610",
    "StorageKey.PrefixLength",
    "07cdbe33",
    "AccountBootstrapped",
    "getVersion",
    "getContractHash",
    "XChaCha20-Poly1305",
    "200a7ee103489028",
    "SmartAccount v6",
    "protocol-v6",
    "V6WitnessFirst",
    "ProfileV6",
    "NeoSA/TxV6",
    "REQ-V6",
    "controlSchemaVersion",
    "discoverV6",
    "assertManifestV6",
    "DsaTx (103)",
    "DsaTx(103)",
    "DsaAdmin (107)",
    "DsaAdmin(107)",
    "DsaMsg (136)",
    "DsaMsg(136)",
    "63,109",
    "NVQkQTNQBQTrJbpSLKrXWYAjLiVtqznSzS",
    "Ne5aAep9Ywq4c6PxdV1Jn4QNJsg8fqM6kL",
    "Nb6rnfHGUx9dTn8m1KMkor9tyhFogVNqag",
    "fa952e80d62a5dfc",
    "NTpyeWYFFJF7pdJPTVjW1pffHRuZWuLgmg",
    "NT5wgyo1tSajuBomfuMbC4NRz9i8njdFck",
    "NcudmDBUUhVK6pB9d57XbXzUo4L1d9Yocb",
]

PQ_TEMPLATE = ROOT / "scripts/templates/post-quantum.pptx"
PQ_ART = ROOT / "scripts/templates/pq-lattice.jpg"
DECK_TEMPLATE = ROOT / "scripts" / "templates" / "witness-first.pptx"


def test_counts(text):
    """Read one recorded result per lane and reject inconsistent pass totals."""
    patterns = {
        "native": r"Full NeoVM & consensus overlay tests \(`([\d,]+)/\1`",
        "sdk": r"`([\d,]+)/\1` unit tests",
        "package": r"`([\d,]+)/\1` package consumer tests",
        "rpc": r"`([\d,]+)/\1` localchain RPC tests",
        "frontend": r"`([\d,]+)` passed unit tests",
    }
    result = {}
    for key, pattern in patterns.items():
        values = re.findall(pattern, text)
        if len(values) != 1 or int(values[0].replace(",", "")) <= 0:
            raise ValueError(f"Missing or ambiguous {key} results in the verification ledger")
        result[key] = int(values[0].replace(",", ""))
    return result


def check_layout(codec, profile):
    """Bind the illustrated Schema 1 widths and time examples to their inputs."""
    fields = {"ControlSize": 67, "RosterHeader": 3, "ProposalHeader": 61,
              "SessionSize": 58, "RevokedSessionSize": 25, "PendingRecoverySize": 90}
    for name, expected in fields.items():
        if re.findall(rf"(?m)^\s*private const int {name}\s*=\s*(\d+);", codec) != [str(expected)]:
            raise ValueError(f"Review Schema 1 illustration for {name}")
    for name in ("builtinThresholdChangeDelayBlocks", "builtinThresholdChangeWindowBlocks",
                 "recoveryMinDelayBlocks", "recoveryWindowBlocks"):
        if profile[name] != 40320:
            raise ValueError(f"Review 15 s and 3 s examples for {name}")


def load_truth():
    profile = json.loads((PROTO / "profile.json").read_text(encoding="utf-8"))
    check_layout((ROOT / "contracts/native/SmartAccount/SmartAccountRecords.cs").read_text(encoding="utf-8"), profile)
    vectors = json.loads((PROTO / "vectors.json").read_text(encoding="utf-8"))
    abi = json.loads((PROTO / "smartaccount-native.abi.json").read_text(encoding="utf-8"))
    reqs = json.loads((PROTO / "requirements.json").read_text(encoding="utf-8"))
    boundaries = json.loads((DOCS / "SA-NATIVE-OPEN-BOUNDARIES.json").read_text(encoding="utf-8"))
    neps_readme = (PROTO / "neps" / "README.md").read_text(encoding="utf-8")
    nep_rows = []
    for m in re.finditer(
        r"\|\s*\d+\s*\|\s*\[`([^`]+)`\]\([^)]+\)\s*\|\s*([^|]+?)\s*\|\s*([^|]+?)\s*\|\s*([^|]+?)\s*\|\s*([^|]+?)\s*\|\s*([^|]+?)\s*\|\s*(\d+)\s*\|\s*([\d,]+)\s*\|\s*`([0-9a-f]{64})`\s*\|",
        neps_readme,
    ):
        nep_rows.append(
            {
                "file": m.group(1),
                "title": m.group(2).strip(),
                "type": m.group(3).strip(),
                "status": m.group(4).strip(),
                "requires": m.group(6).strip(),
                "lines": int(m.group(7)),
                "bytes": m.group(8).strip(),
                "sha256": m.group(9),
            }
        )
    # The same audit that gates the proofs supplies the publication counts.
    if str(ROOT) not in sys.path:
        sys.path.insert(0, str(ROOT))
    from formal import verify
    inputs = verify.snapshot(ROOT)
    if vectors["profileDigest"] != verify.PROFILE_DIGEST or boundaries["profileDigest"] != verify.PROFILE_DIGEST:
        raise ValueError("Profile digest differs between evidence and the formal model")
    modules = [inputs[f"formal/{path}"].decode("utf-8") for path in (verify.MODEL, verify.JOINT, verify.SESSION)]
    modules.append((ROOT / "formal/coq/SmartAccountCil.v").read_text(encoding="utf-8"))
    proof_counts = tuple(len(verify.assumptions_to_audit(code)) for code in modules)
    tests = test_counts((DOCS / "engineering/VERIFICATION-AND-GATES.md").read_text(encoding="utf-8"))
    coq_mutations = len(verify.MUTATIONS)
    native_sa_lines = sum(
        len(p.read_text(encoding="utf-8").splitlines())
        for p in sorted((ROOT / "contracts" / "native" / "SmartAccount").glob("*.cs"))
        if p.name != "NativeContract.cs"
    )
    return {
        "profile": profile,
        "vectors": vectors,
        "abi": abi,
        "reqs": reqs,
        "boundaries": boundaries,
        "neps": nep_rows,
        "proof_counts": proof_counts,
        "tests": tests,
        "coq_mutations": coq_mutations,
        "native_sa_lines": native_sa_lines,
        "replay": json.loads((DOCS / "engineering/NEO-EXPRESS-GAS-PAYMENT.json").read_text("utf8"))["combined"],
    }


def account_requirements(truth):
    # Scope the shared traceability register to account and client requirements.
    return [r for r in truth["reqs"]["requirements"]
            if r["domain"] not in {"NATIVE", "SCHEME"}
            and r["id"] not in {"REQ-SA-IDENT-004", "REQ-SA-WALLET-001", "REQ-SA-ACT-002"}]


def check_examples(truth, slides):
    """Recompute the worked examples independently of the bilingual copy."""
    scheme = next(item for item in truth["vectors"]["schemeMetrics"] if item["id"] == 4)
    pk, sig = scheme["keyBytes"], scheme["signatureBytes"]
    # Compare one serialized ML-DSA-65 witness. The transaction witness count is separate.
    fx = truth["vectors"]["fixtures"]
    daily = 3 + 1 + sig
    opening = daily + 1 + pk
    proxy_overhead = 3 + 1 + fx["smartAccountProxyScriptBytes"]
    expected = {"keyBytes": pk, "signatureBytes": sig,
                "openingWitness": opening + proxy_overhead, "dailyWitness": daily + proxy_overhead,
                "saving": opening - daily}
    if truth.get("protocol") == "pq":
        expected["smartAccountOpeningInvocationBytes"] = opening
        units = 1000 * (65536 + scheme["verificationCpuUnits"]) + 17381
        for factor in (300000, 300001):
            expected[f"F={factor}"] = (units * factor + 9999999) // 10000000
    else:
        expected["smartAccountSingleInvocationBytes"] = daily
        expected["opening"] = opening
        expected["dbKeyRowBytes"] = 37 + 1 + pk
        expected["maxThresholdInvocationBytes"] = 3 + 3 + 10 * sig
        delay = truth["profile"]["builtinThresholdChangeDelayBlocks"] * 5
        window = truth["profile"]["builtinThresholdChangeWindowBlocks"] * 5
        expected["readyHeight"] = 100 + delay
        expected["endHeight"] = 100 + delay + window
        snapshot = [(r["height"], r["epoch"], r["custodyScheme"], r["vmState"]) for r in truth["replay"]["results"]]
        if snapshot != [(18, 1, 4, "HALT"), (19, 2, 1, "HALT"), (20, 2, 1, "HALT")]:
            raise ValueError("Review the Neo Express payment replay")
        expected["native"] = truth["tests"]["native"]
        expected["model"] = sum(truth["proof_counts"][:3])
        expected["mutations"] = truth["coq_mutations"]
    # A correct caption must not conceal an outdated comparison in the speaker notes.
    chapter = 5 if truth.get("protocol") == "pq" else 3
    metric = next(s for s in slides if s["number"] == chapter and s["kind"] == "metric")
    comparison = f'{expected["saving"]:,}'
    for field in ("caption", "cues"):
        if not re.search(rf"(?<![0-9]){comparison}(?![0-9])", str(metric[field])):
            raise ValueError(f"Review saving in {field}, expected {comparison}")
    narrative = " ".join(str((s["lead"], s["rows"], s["cues"], s["caption"])) for s in slides)
    for name, value in expected.items():
        if scheme.get(name, value) != value or not re.search(rf"(?<![0-9]){value:,}(?![0-9])", narrative):
            raise ValueError(f"Review publication example for {name}, expected {value:,}")


def verification_layout(vectors, pq, labels):
    """Reassemble the byte map independently of the published script fixture."""
    fx = vectors["fixtures"]
    script = fx["smartAccountProxyScriptHex"]
    chunks = ["0c14", fx["sampleAccountIdWireHex"], "12c015", "0c06" + b"verify".hex(),
              "0c14" + vectors["core"]["wireHex"], "41" + vectors["interop4"]["ContractCall"]]
    widths = [2, 20, 3, 8, 22, 5]
    display = {1: "accountId[20]", 4: "0C 14 ‖ coreHash[20]"}
    if (len(labels) != len(widths) or any(len(row) != 1 for row in labels)
            or "".join(chunks) != script or [len(bytes.fromhex(c)) for c in chunks] != widths):
        raise ValueError("VerificationScript fields do not match the protocol fixture")
    rows = []
    offset = 0
    for i, (chunk, size, label) in enumerate(zip(chunks, widths, labels)):
        span = str(offset) if size == 1 else f"{offset}–{offset + size - 1}"
        rows.append([f"{chr(65+i)}   {span}   ·   {size} B", label[0],
                     display.get(i, bytes.fromhex(chunk).hex(" ").upper())])
        offset += size
    return rows, widths, script


AUTHORITY_LABELS = (
    "统一账户地址~Unified account address",
    "60 B VerificationScript",
    "SmartAccount.verify",
    "链上账户授权记录~On-chain authorization record",
    "单钥授权~Single key",
    "多人门限~Threshold",
    "会话委托~Session delegation",
    "统一密码算法注册表~Shared signature registry",
    "ECDSA", "ML-DSA-65", "未来签名算法~Future schemes",
    "原址换钥与社会恢复~Key rotation and social recovery",
)
AUTHORITY_EDGES = "AB BC CD DE DF DG EH FH GH HI HJ HK DL".split()


def build_slides_data(truth, lang):
    """Read one bilingual chapter source. Each exhibit has two speaking paragraphs."""
    zh = lang == "zh-CN"
    pq = truth.get("protocol") == "pq"
    vectors = truth["vectors"]
    spec = pq_materials.SPEC if pq else "protocol/NEO_SmartAccount_Protocol.md"
    source = ROOT / "scripts/publications" / ("pq.txt" if pq else "smartaccount.txt")
    values = {"@address": vectors["fixtures"]["smartAccountProxyAddressBase58"],
              "@hash": vectors["fixtures"]["txHashWireHex"],
              "@digest": vectors["signingDomains"]["DsaTx"]["digestHex"]}

    if not pq:
        values["@proxy"] = truth["replay"]["proxy"]

    def localized(line):
        parts = line.split("~")
        if len(parts) > 2 or any(not part.strip() for part in parts):
            raise ValueError(f"Invalid bilingual line in {source.name}: {line}")
        text = parts[0 if zh else -1]
        for token, value in values.items():
            text = text.replace(token, value)
        return text

    def entry(kind, title, lead, chapter, rows, caption, cues, sources, number):
        return dict(kind=kind, title=title, lead=lead, chapter=chapter, rows=rows,
                    caption=caption, cues=cues, sources=sources, number=number,
                    note="\n".join(["Notes", *cues, "", "", "Sources", *sources]))

    data = []
    for index, block in enumerate(source.read_text("utf8").split("## ")[1:], 1):
        chapter, *topics = block.strip().split("\n# ")
        for topic in topics:
            header, *lines = topic.splitlines()
            kind, reference = header.split(" ", 1)
            kind, _, diagram = kind.partition(".")
            title, lead, *matrix, caption, first, second = map(localized, lines)
            rows = [row.split("|") for row in matrix]
            if kind == "authority":
                if rows or diagram:
                    raise ValueError("The shared authority map defines its own nodes")
                diagram = kind
                rows = [[localized(label)] for label in AUTHORITY_LABELS]
            if not rows or any(len(row) != len(rows[0]) for row in rows):
                raise ValueError(f"Uneven exhibit in {title}")
            sources = [f"{spec} {reference}" if reference.startswith("§") else reference]
            if not pq and index == 11:
                for group in ("methods", "events"):
                    names = ", ".join(m["name"] for m in truth["abi"][group])
                    sources.append(f"protocol/smartaccount-native.abi.json · {group} · {names}")
            data.append(entry(kind, title, lead, localized(chapter), rows, caption,
                              [first, second], sources, index))
            if kind == "wire":
                fields, widths, script = verification_layout(vectors, pq, rows)
                data[-1].update(rows=fields, widths=widths, wire=script)
            if diagram:
                data[-1]["diagram"] = diagram
    title = paper_title(truth, lang)[0]
    lead = (("后量子签名与钱包互操作" if zh else "Post-quantum signatures and wallet interoperability") if pq else
            ("稳定地址、密钥轮换与多人授权" if zh else "Stable addresses, key rotation and shared authority"))
    status = "协议草案 · 公共网络尚未激活" if zh else "Draft proposal · Public activation pending"
    intro = (("从一笔普通交易出发，复算账户标识、签名消息和完整见证，最后核对钱包与设备如何完成迁移。" if zh else
              "Follow an ordinary payment from the account ID to the signed digest and the serialized witness, then through wallet migration.") if pq else
             ("沿一笔付款追踪身份与权限的区别，再看换钥、门限和恢复如何改变下一笔交易的授权条件。" if zh else
              "Follow a payment through a key change and examine how quorum rules, delegation and recovery affect the next transaction."))
    cover = entry("cover", title, lead, "", [], status, [intro],
                  [spec, "profileDigest " + vectors["profileDigest"]], 0)
    check_examples(truth, data)
    return [cover, *data]


def presentation_fields(slide):
    fields = {key: slide[key] for key in ("title", "lead", "caption")}
    if slide["kind"] != "cover":
        fields.update(chapter=slide["chapter"], rows=slide["rows"])
    fields["lead"] = fields["lead"].rstrip("。.")
    return fields


def bind_fields(xml, fields):
    """Fill one template part and require complete coverage of its data."""
    values = {}

    def collect(key, value):
        if isinstance(value, (tuple, list)):
            for idx, item in enumerate(value):
                collect(f"{key}.{idx}", item)
        else:
            values[key] = html.escape(str(value))

    for key, value in fields.items():
        collect(key, value)

    def substitute(match):
        key = match[1]
        if key not in values:
            raise ValueError(f"missing or duplicate presentation field: {key}")
        return values.pop(key)

    result = re.sub(r"{{([a-z_0-9.]+)}}", substitute, xml)
    if values:
        raise ValueError(f"unused presentation fields: {', '.join(values)}")
    return result


def render_pptx(truth, lang: str, deck_path: Path, script_path: Path):
    digest = truth["vectors"]["profileDigest"]
    slides_data = build_slides_data(truth, lang)
    pq = truth.get("protocol") == "pq"
    spec = pq_materials.SPEC if pq else "protocol/NEO_SmartAccount_Protocol.md"
    title = slides_data[0]["title"].replace("\n", " ")
    total = len(slides_data)
    zh = lang == "zh-CN"

    script_lines = [
        f"# {title} {'逐页讲稿' if zh else 'Speaker Script'}",
        "",
        f"- Deck: `{deck_path.name}`",
        f"- Normative baseline: `{spec}` (`profileDigest = {digest}`)",
        f"- Slides: {total} (16:9 widescreen, zero hidden slides)",
        "",
    ]

    # Validate every binding before replacing an existing publication.
    parts = {}
    with ZipFile(PQ_TEMPLATE if pq else DECK_TEMPLATE) as template:
        for idx, sd in enumerate(slides_data, start=1):
            part = f"ppt/slides/slide{idx}.xml"
            notes = f"ppt/notesSlides/notesSlide{idx}.xml"
            parts[part] = bind_fields(template.read(part).decode(), presentation_fields(sd))
            parts[notes] = bind_fields(template.read(notes).decode(), {k: sd[k] for k in ("cues", "sources")})
            script_lines.extend([f"## Slide {idx}: {sd['title']}", "", sd["lead"], ""])
            if sd["kind"] == "authority":
                script_lines.extend(["```mermaid", "flowchart TD"])
                for i, (label,) in enumerate(sd["rows"]):
                    script_lines.append(f'    {chr(65 + i)}["{label}"]')
                script_lines.extend(f"    {a} --> {b}" for a, b in AUTHORITY_EDGES)
                script_lines.extend(["```", ""])
            elif sd["rows"]:
                for row in sd["rows"]:
                    script_lines.append("- " + " · ".join(row))
                script_lines.append("")
            if "wire" in sd:
                script_lines.extend(["```text", sd["wire"], "```", ""])
            script_lines.extend([sd["caption"], "", "### " + ("讲解" if zh else "Narration"), ""])
            for paragraph in sd["cues"]:
                script_lines.extend([paragraph, ""])
            script_lines.extend(["**" + ("依据" if zh else "Sources") + "**", ""])
            script_lines.extend("- " + ref for ref in sd["sources"])
            script_lines.append("")
        with ZipFile(deck_path, "w", compression=ZIP_DEFLATED) as deck:
            for name in template.namelist():
                item = parts.get(name)
                if name.startswith("ppt/media/"):
                    item = (PQ_ART if pq else COVER_ART).read_bytes()
                if item is None:
                    item = template.read(name)
                if zh and name.endswith(".xml"):
                    if isinstance(item, bytes):
                        item = item.decode()
                    item = item.replace('typeface="Segoe UI"', 'typeface="Microsoft YaHei"')
                deck.writestr(name, item)
    script_path.write_text("\n".join(script_lines), encoding="utf-8", newline="\n")


def exhibit(rows, header=False):
    if not rows or not rows[0] or any(len(row) != len(rows[0]) for row in rows):
        raise ValueError("A publication table must have a consistent, positive column count")

    def row(values, cell):
        return "<tr>" + "".join(f"<{cell}>{html.escape(str(v))}</{cell}>" for v in values) + "</tr>"
    headings = f"<thead>{row(rows[0], 'th')}</thead>" if header else ""
    body = "".join(row(r, "td") for r in rows[int(header):])
    return f"<table>{headings}<tbody>{body}</tbody></table>"


def technical_detail(truth, slide, zh):
    """Expand exhibits with paper-only wire layouts and measured results."""
    vectors = truth["vectors"]
    fx = vectors["fixtures"]
    topic = (slide["number"], slide["kind"])
    details = []
    if truth.get("protocol") == "pq":
        if topic == (1, "rows"):
            details = [["Wallet", "DsaTx  →  ML-DSA-65  →  proof  →  InvocationScript"],
                       ["Node", "proxyScript  →  SmartAccount.verify  →  Boolean"]]
        elif topic == (3, "rows"):
            details = [["ID", fx["sampleAccountIdWireHex"]],
                       ["Script", fx["smartAccountProxyScriptHex"]],
                       ["Hash160", fx["smartAccountProxyAddressWireHex"]]]
        elif topic == (4, "vector"):
            details = [["Preimage", vectors["signingDomains"]["DsaTx"]["preimageHex"]]]
        elif topic == (5, "metric"):
            details = [["Opening", "FD 92 14 ‖ InvocationScript[5266] ‖ 3C ‖ VerificationScript[60]"],
                       ["Payment", "FD F1 0C ‖ InvocationScript[3313] ‖ 3C ‖ VerificationScript[60]"]]
        elif topic == (6, "flow"):
            details = [["R", "min(NetworkFee − Size × FeePerByte − attributeFees, 3,000,000,000)"],
                       ["04 + 04", "R ≥ 66,847,764 datoshi   (F = 300,000)"]]
        elif topic == (11, "table"):
            details = [["introduced", "Null  →  0  " + ("或直接进入 1" if zh else "or directly to 1")],
                       ["activation", "1   Active"],
                       ["retiring", "2   Retiring"],
                       ["retired", "0   " + ("保留编号与历史规则" if zh else "ID and historical rules retained")]]
        elif topic == (8, "flow"):
            details = [["0–15", '0E ‖ UTF8("neo-pq-seed/v1") ‖ 04'],
                       ["16–23", "BE32(account) ‖ BE32(index)"], ["24–87", "rootSeed[64]"]]
        elif topic == (9, "rows"):
            details = [["AAD", 'UTF8("neo-pq-keystore") ‖ version ‖ schemeId ‖ JCS({m,p,t}) ‖ UTF8(addressHint)'],
                       ["Argon2id", "m ≥ 19,456 KiB, t ≥ 2, p ≥ 1  /  m ≥ 2,097,152 KiB, t ≥ 1, p ≥ 4"]]
        elif topic == (10, "flow"):
            size = int(next(r[1] for r in truth["tc4"] if r[0] == "04").replace(",", ""))
            for interface, payload in (("USB HID", 48), ("APDU", 239), ("BLE ATT", 228), ("QR", 224)):
                frames = (size + payload - 1) // payload
                details.append([interface, f"ceil({size:,} B / {payload} B) = {frames} " + ("帧" if zh else "frames")])
    elif topic == (1, "rows"):
        details = [["Identity", "accountId20  →  proxyScript60  →  Hash160  →  receivingAddress"],
                   ["Authority", "accountId20  →  control  →  keyHash32  →  schemeId + publicKey"]]
    elif topic == (1, "table"):
        sample = fx["thresholdGenesis2of3"]
        details = [["2 / 3", "SHA256(0x02 || M || N || sortedMemberKeyHashes)[0:20]"],
                   ["accountId", sample["accountIdWireHex"]], ["Address", sample["proxyAddressBase58"]]]
    elif topic == (2, "flow") and "NEO-EXPRESS" in slide["sources"][0]:
        record = truth["replay"]
        details = [["Proxy", record["proxy"]]]
        for r in record["results"]:
            details.append([f"h = {r['height']}", f"{r['vmState']}   ·   epoch {r['epoch']}   ·   "
                            f"tx {r['txBytes']:,} B   ·   NetworkFee {int(r['networkFee']):,} datoshi"])
    elif topic == (2, "flow"):
        details = [["0–21", "0C 14 ‖ accountId20"], ["22–32", '12 C0 15 ‖ 0C 06 ‖ UTF8("verify")'],
                   ["33–59", "0C 14 ‖ core20 ‖ 41 62 7D 5B 52"]]
    elif topic == (3, "metric"):
        details = [["0x01", "01 ‖ 04 ‖ publicKey[1952] ‖ signature[3309]"],
                   ["0x00", "00 ‖ signature[3309]"]]
    elif topic == (4, "table"):
        details = [["DsaTx", vectors["signingDomains"]["DsaTx"]["digestHex"]],
                   ["epoch / gen", "1 / 0"], ["tx.Hash", fx["txHashWireHex"]]]
    elif topic == (4, "rows"):
        details = [["Signers[0]", "payer   ·   Scope = None   →   Witness[0]"],
                   ["Signers[1]", "proxy   ·   DsaTx   →   Witness[1]"]]
    elif topic == (5, "flow"):
        details = [["Mode 0", "K₀  →  rotateCustody  →  K₁   ·   epoch + 1"],
                   ["Mode 1", "M / N  →  rotateCustody  →  M / N   ·   epoch + 1"]]
    elif topic == (6, "rows"):
        details = [["offset 0", "02"], ["1–2", "05 00"], ["3–66", "sig[0]   ·   64 B"],
                   ["67–3375", "sig[2]   ·   3,309 B"]]
    elif topic == (7, "table") and len(slide["rows"]) == 5:
        details = [["delay", "max(base, ceil(base × 15,000 / msPerBlock))"],
                   ["next block", "h < endHeight  &&  h + 1 ≥ readyHeight"]]
    elif topic == (7, "table"):
        exit_row = vectors["signingDomains"]["DsaAdminReturnToSingle"]
        details = [["0x58", "61 B + 32 B = 93 B     M=0, N=1"],
                   ["action 02", "SHA256(LE32(expiryBlock) ‖ 00 ‖ 01 ‖ custodyKeyHash)"],
                   ["epoch / gen", "2 / 1     expiryBlock = 1234567"],
                   ["rid", exit_row["ridHex"]]]
    elif topic == (8, "flow"):
        details = [["Direct", "ScriptHash = allowedContract"], ["Guard", "CallingScriptHash = allowedContract"],
                   ["Bound", "script = the one constrained call, every push minimal"]]
    elif topic == (9, "flow"):
        details = [["Mode 1", "Threshold  →  finalizeRecovery  →  SingleKey"],
                   ["Mode 0", "SingleKey  →  finalizeRecovery  →  SingleKey"],
                   ["Control", "epoch + 1   ·   rosterGen + 1"]]
    elif topic == (10, "rows"):
        m = next(x for x in vectors["schemeMetrics"] if x["id"] == 4)
        details = [["10 / 10", "3 B + 10 × 3,309 B + 3 B = 33,096 B"],
                   ["F = 300,000", f'{m["maxThresholdGasAtF300k"]:,} datoshi']]
    elif topic == (13, "flow"):
        details = [["03 / 0–34", "0C 20 ‖ planId[32] ‖ 45"],
                   ["35–60", "0C 02 07 01 ‖ 0C 14 ‖ actor20"],
                   ["61–92", '12 C0 1B ‖ 0C 05 "claim" ‖ 0C 14 ‖ target20'],
                   ["93–98", "41 62 7D 5B 52 ‖ 39   (ASSERT)"],
                   ["开户 0–69" if zh else "Open 0–69", "bootstrapAccount(accountId)"],
                   ["70–104", "0C 20 ‖ planId[32] ‖ 45"],
                   ["65 B", "03 ‖ 0C 01 05 ‖ 3C ‖ proxyScript[60]"]]
    if not details:
        return ""
    return '<div class="detail">' + exhibit(details) + '</div>'


def authority_html(rows):
    """Print the same twelve labels as the editable slide, with one path per directed edge."""
    if len(rows) != len(AUTHORITY_LABELS) or any(len(row) != 1 for row in rows):
        raise ValueError("Invalid account authority diagram")
    # Centers and widths in a 660 by 452 print area. Leave room beside D for the management branch.
    layout = {
        "A": (330, 0, 246), "B": (330, 66, 246), "C": (330, 132, 246),
        "D": (330, 198, 246), "L": (570, 198, 180),
        "E": (95, 270, 190), "F": (330, 270, 190), "G": (565, 270, 190),
        "H": (330, 342, 246), "I": (95, 414, 190), "J": (330, 414, 190), "K": (565, 414, 190),
    }
    nodes = []
    for index, (label,) in enumerate(rows):
        key = chr(65 + index)
        x, y, width = layout[key]
        role = "primary" if key in "ADH" else "management" if key == "L" else "standard"
        nodes.append(f'<p class="{role}" style="left:{(x-width/2)/6.6:.3f}%;top:{y/4.52:.3f}%;'
                     f'width:{width/6.6:.3f}%">{html.escape(label)}</p>')
    links = []
    for a, b in AUTHORITY_EDGES:
        x1, y1, _ = layout[a]
        x2, y2, _ = layout[b]
        if b == "L":
            path = "M453 217 H478"
        elif x1 == x2:
            path = f"M{x1} {y1 + 38} V{y2 - 2}"
        else:
            path = f"M{x1} {y1 + 38} V{(y1 + 38 + y2) // 2} H{x2} V{y2 - 2}"
        links.append(f'<path data-edge="{a}{b}" d="{path}" marker-end="url(#arrow)"/>')
    return ('<div class="authority-map"><svg viewBox="0 0 660 452" aria-hidden="true">'
            '<defs><marker id="arrow" viewBox="0 0 8 8" markerWidth="5" markerHeight="5" '
            'refX="8" refY="4" orient="auto"><path fill="#00664f" d="M0 0 L8 4 L0 8 Z"/></marker></defs>'
            f'<g stroke="#00664f" fill="none" stroke-width="1.7">{"".join(links)}</g></svg>{"".join(nodes)}</div>')


def diagram_html(slide):
    """Keep each row's heading and detail together in the printed diagram."""
    kind = slide["diagram"]
    rows = slide["rows"]
    if kind == "authority":
        return authority_html(rows)
    layouts = {
        "join": (0, "→", 1, "↘", 4, 2, "→", 3, "↗"),
        "choice": (0, "↗", 1, "→", 2, "↘", 3, "→", 4),
        "handoff": (0, "→", 1, "↓", 3, "←", 2),
        "timeline": (0, 1, "→", 2, "→", 3),
        "parts": (0, 1, 2, "↘", "↓", "↙", 3),
    }
    order = layouts.get(kind, ())
    if not order or len(rows) != sum(isinstance(i, int) for i in order):
        raise ValueError(f"Invalid diagram layout or node count for {kind}")
    nodes = []
    for step in order:
        if isinstance(step, str):
            nodes.append(f'<i aria-hidden="true">{step}</i>')
        else:
            heading, detail = map(html.escape, rows[step])
            nodes.append(f'<div><b>{heading}</b><span>{detail}</span></div>')
    return f'<div class="diagram {kind}">{"".join(nodes)}</div>'


def build_whitepaper_sections(truth, lang):
    zh = lang == "zh-CN"
    pq = truth.get("protocol") == "pq"
    sections = []
    for idx, slide in enumerate(build_slides_data(truth, lang)[1:], 1):
        number = slide["number"]
        marker = ""
        if number > len(sections):
            sections.append(dict(id=f"sec-{number:02}", title=f"{number:02} {slide['chapter']}", body=""))
            marker = f"[SEC-{number:02}]"
        kind = slide["kind"]
        first, second = map(html.escape, slide["cues"])
        rows = slide["rows"]
        if kind == "wire":
            spans = "".join(f'<b style="flex:{size}">{chr(65+i)}</b>' for i, size in enumerate(slide["widths"]))
            figure = f'<div class="band">{spans}</div>' + exhibit(rows)
            figure += f'<p class="hex">{slide["wire"]}</p>'
        elif "diagram" in slide:
            figure = diagram_html(slide)
        elif kind == "flow":
            figure = '<ol class="process">' + "".join(
                f"<li><b>{html.escape(a)}</b><span>{html.escape(b)}</span></li>" for a, b in rows) + "</ol>"
        else:
            figure = exhibit(rows, kind == "table")
        chapter = html.escape(slide["chapter"])
        ref = html.escape(slide["sources"][0])
        sections[-1]["body"] += f"""
        <article class="{kind}">
          <div class="eyebrow">{number:02}　{chapter}<span>{marker}</span></div>
          <h2>{html.escape(slide['title'])}</h2>
          <p class="lead">{html.escape(slide['lead'])}</p>
          <p>{first}</p>
          <figure>{figure}<figcaption><b>{'图表' if zh else 'Exhibit'} {idx:02}</b>　{html.escape(slide['caption'])}</figcaption></figure>
          <p>{second}</p>
          {technical_detail(truth, slide, zh)}
          <div class="ref">{ref}</div>
        </article>"""

    def appendix(label, table, description=""):
        sections[-1]["body"] += f'<article class="appendix"><h2>{label}</h2>{description}{table}</article>'

    if pq:
        head = (["编号", "开户调用 B", "后续单签调用 B", "F 300,000", "F 300,001"] if zh else
                ["ID", "Opening invocation B", "Later invocation B", "F 300,000", "F 300,001"])
        appendix("附录　编码与验证费" if zh else "Appendix   Encoding and verification fees",
                 exhibit([head, *truth["tc4"]], True),
                 "<p>" + ("表中费用为单个见证的验证费，单位为 datoshi。预留算法的数据仅供容量规划。" if zh else
                          "Verification fees in datoshi for a single witness. Reserved schemes are shown for capacity planning.") + "</p>")
        sections[-1]["body"] += exhibit([["NEP", "SHA-256"], *truth["sources"]], True)
    else:
        abi = truth["abi"]
        for group, title in (("methods", "附录 A　原生方法" if zh else "Appendix A   Native methods"),
                             ("events", "附录 B　事件与存储" if zh else "Appendix B   Events and storage")):
            methods = group == "methods"
            rows = [["Method", "Parameters", "Return", "Access"] if methods else ["Event", "Parameters"]]
            for obj in abi[group]:
                params = ", ".join(par["name"] + " " + par["type"] for par in obj["parameters"])
                tail = [obj["returntype"], "Read" if obj["safe"] else "Write"] if methods else []
                rows.append([obj["name"], params or "()", *tail])
            if methods:
                for safe, suffix in (("Read", "只读" if zh else "Read"), ("Write", "写入" if zh else "Write")):
                    part = [rows[0]] + [r for r in rows[1:] if r[-1] == safe]
                    if safe == "Read":
                        note = ("只读方法按同一快照返回账户、算法和授权信息。下表的参数按调用顺序排列。"
                                "例如，先用 getAccount 确定当前模式，再按其中的密钥哈希调用 getKey。" if zh else
                                "Read methods expose account, scheme and authorization data at a snapshot. "
                                "Arguments appear in call order. Resolve the mode with getAccount before querying the referenced key with getKey.")
                    else:
                        note = ("写方法仅在应用阶段执行。返回 Void 的操作也要核对执行状态和对应事件。"
                                "提案或恢复请求返回的标识可用于跟踪和取消该次请求。" if zh else
                                "Writes run during Application. Check execution status and events even when a method returns Void. "
                                "Keep the returned identifier for tracking or cancelling a proposal or recovery request.")
                    appendix(f"{title} · {suffix}", exhibit(part, True), f"<p>{note}</p>")
            else:
                appendix(title, exhibit(rows, True))
        layout = [["Prefix", "Record", "Value"], ["0x11", "Address index", "20 B"], ["0x51", "Control", "67 B"],
                  ["0x57", "Roster", "3 + 32N B"], ["0x58", "Proposal", "61 + 32N B · U16(0)"],
                  ["0x59", "Session", "58 B / 25 B"], ["0x5A", "Guardians", "3 + 32N B"],
                  ["0x5B", "Recovery", "90 B"], ["0x5C", "Fee plan", "60 B + terms"],
                  ["0x5D", "Fee usage", "32 B / 36 B"], ["0x60", "Key", "1 B + publicKey"]]
        sections[-1]["body"] += exhibit(layout, True)
        reqs = account_requirements(truth)
        for start in range(0, len(reqs), 22):
            rows = [["ID", "Requirement"]] + [[r["id"], r["title"]] for r in reqs[start:start+22]]
            appendix(("附录 C　需求索引" if zh else "Appendix C   Requirements") + f"   {start+1}–{start+len(rows)-1}", exhibit(rows, True))
        rows = [["ID", "Owner", "Status", "Scope"]] + [[r[k] for k in ("id", "owner", "status", "scope")]
                    for r in truth["boundaries"]["boundaries"]]
        appendix("附录 D　项目共用台账" if zh else "Appendix D   Shared project register", exhibit(rows, True),
                 "<p>" + ("HF_Iara 同时启用账户和代付。27 个原生方法中有 4 个管理或查询计划。"
                          "代付交易要求父区块状态中已有生效计划。" if zh else
                          "HF_Iara activates all 27 account methods, including the four fee methods below. "
                          "A sponsored action requires an eligible plan in the committed parent state.") +
                 "</p><p>setFeePlan · revokeFeePlan · getFeePlan · hasUsedFeePlan</p>")
        sections[-1]["body"] += exhibit([["NEP", "SHA-256"]] + [[n["file"], n["sha256"]] for n in truth["neps"]
                                                            if n["file"].startswith("nep-smartaccount")], True)
    return sections


def paper_title(truth, lang):
    zh = lang == "zh-CN"
    if truth.get("protocol") == "pq":
        name = "Neo N3 后量子签名" if zh else "Neo N3 Post-Quantum"
        subtitle = "算法与互操作技术白皮书" if zh else "Signature Protocol Whitepaper"
    else:
        name = "Neo N3 SmartAccount"
        subtitle = "原生智能账户技术白皮书" if zh else "Witness-First Technical Whitepaper"
    return name, subtitle, name + " " + subtitle


def evidence_label(truth):
    if truth.get("protocol") == "pq":
        return "SmartAccount.verify"
    models = sum(truth["proof_counts"][:3])
    tests = truth["tests"]
    return f"Coq {models} · CIL {truth['proof_counts'][3]} · C# {tests['native']:,} · SDK {tests['sdk']}"


def render_whitepaper_html(truth, lang: str, page_map: dict[str, int] | None) -> str:
    zh = lang == "zh-CN"
    v = truth["vectors"]
    p = truth["profile"]
    pq = truth.get("protocol") == "pq"
    digest = v["profileDigest"]
    sections = build_whitepaper_sections(truth, lang)

    toc_items = []
    for sec in sections:
        pg = str(page_map[sec["id"]]) if page_map and sec["id"] in page_map else "00"
        toc_items.append(
            f"<div class='toc-row'><span class='toc-title'>{html.escape(sec['title'])}</span>"
            f"<span class='toc-dots'></span><span class='toc-page'>{pg}</span></div>"
        )

    sec_html = "".join(sec["body"] for sec in sections)

    product, edition, doc_title = paper_title(truth, lang)
    artwork = base64.b64encode((PQ_ART if pq else COVER_ART).read_bytes()).decode("ascii")
    if pq:
        banner = "POST-QUANTUM SIGNATURES"
        revision = "PQ   /   N3"
        subtitle = ("签名算法 · 链上登记 · 钱包与设备互操作" if zh else
                    "Signature registry · Key registration · Wallet and device interoperability")
        caption = "SmartAccount.verify   ·   DsaTx preimage  101 B   ·   VerificationScript  60 B"
        summary = [
            ("验证入口" if zh else "Verification", "SmartAccount.verify"),
            ("建议新账户使用" if zh else "Preferred signer", "09 · Falcon-padded-1024"),
            ("验证脚本" if zh else "Verification script", "60 B"),
            ("签名摘要" if zh else "Signing digest", "DsaTx · 32 B"),
            ("调用脚本上限" if zh else "Invocation ceiling", f"{p['witnessInvocationMaxBytes']:,} B"),
            ("交易上限" if zh else "Transaction ceiling", f"{p['transactionMaxBytes']:,} B"),
        ]
    else:
        abi = truth["abi"]
        banner = "SMARTACCOUNT"
        revision = truth["boundaries"]["lastReviewed"]
        subtitle = (f"原生 ABI v{abi['abiVersion']} · {len(abi['methods'])} 个方法 · {len(abi['events'])} 个事件" if zh else
                    f"Native ABI v{abi['abiVersion']} · {len(abi['methods'])} methods · {len(abi['events'])} events")
        caption = f"coreHash  {v['core']['displayHex']}  ·  DsaTx {v['signingDomains']['DsaTx']['preimageBytes']} B"
        summary = [
            ("原生合约" if zh else "Native contract", v['core']['displayHex']),
            ("账户代理" if zh else "Account proxy", "proxyScript · 60 B"),
            ("记录版本" if zh else "Record schema", str(p['recordSchemaVersion'])),
            ("门限延迟和窗口（15 秒）" if zh else "Delay and window at 15 s",
             f"{p['builtinThresholdChangeDelayBlocks']:,} / {p['builtinThresholdChangeWindowBlocks']:,}"),
            ("会话记录" if zh else "Session records", "58 B / 25 B"),
            ("验证记录" if zh else "Verification", evidence_label(truth)),
        ]
    highlights = "".join(f"<div><strong>{html.escape(key)}</strong><code>{html.escape(value)}</code></div>"
                         for key, value in summary)
    if pq:
        abstract = ("本文说明 Neo N3 如何为同一账户引入后量子签名。钱包在首次付款中登记算法与公钥，后续由节点读取当前权限。以 ML-DSA-65 为例，单签见证从 5,330 字节降至 3,377 字节。文中逐字节核对验证脚本、摘要和费用，并给出密钥备份、设备签名与算法退役的操作顺序。" if zh else
                    "A Neo N3 account can use a post-quantum signature from its first payment. The opening transaction registers the scheme and public key. Later payments resolve the current authority on chain. For ML-DSA-65, the serialized single-key witness falls from 5,330 to 3,377 bytes. This paper derives the script, digest and fees and traces backup, device signing and algorithm retirement.")
    else:
        abstract = ("SmartAccount 让 Neo N3 账户在更换密钥、引入多人授权和恢复控制权时沿用原收款地址。固定代理脚本引用链上权限，用户仍发送标准交易。本文以两笔实测付款说明权限如何交接，并量化公钥登记、门限签名和延迟治理的成本与限制。" if zh else
                    "SmartAccount preserves a Neo N3 receiving address across rotation, quorum changes and recovery. A fixed proxy resolves current authority on chain. Two recorded payments illustrate the handover. We derive the costs and limits of key registration, quorum signatures and delayed governance.")
    toc_heading = "目录" if zh else "Table of Contents"

    document = f"""<!doctype html>
<html lang="{lang}">
<head>
<meta charset="utf-8"/>
<title>{html.escape(doc_title)}</title>
<style>
  @page {{ size: A4; margin: 18mm 15mm; }}
  @page :first {{ margin: 0; }}
  * {{ box-sizing: border-box; }}
  body {{
    font-family: "Segoe UI", "Microsoft YaHei", system-ui, sans-serif;
    font-size: 10pt;
    line-height: 1.55;
    color: #092621;
    margin: 0;
  }}
  code {{
    font-family: "Consolas", monospace;
    font-size: 8.8pt;
    background: #f0f7f4;
    padding: 1px 4px;
    border-radius: 3px;
    color: #065f46;
  }}
  .cover {{
    width: 210mm;
    height: 297mm;
    color: #092621;
    padding: 18mm 18mm 15mm;
    display: flex;
    flex-direction: column;
    justify-content: space-between;
    page-break-after: always;
  }}
  .cover-tag {{ display: flex; justify-content: space-between; font-size: 10pt; color: #00664f; letter-spacing: .06em; font-weight: 700; border-bottom: 1pt solid #b5d5ce; padding-bottom: 4mm; }}
  .cover h1 {{ font-size: 44pt; line-height: 1.15; margin: 8mm 0 2mm; letter-spacing: -.045em; }}
  .cover-edition {{ font-size: 23pt; line-height: 1.3; font-weight: 600; color: #00664f; letter-spacing: -.02em; }}
  .cover img {{ width: 143mm; height: 143mm; align-self: center; }}
  .cover-sub {{ font-size: 11pt; color: #163c36; font-weight: 600; line-height: 1.65; }}
  .cover-box {{ border-top: 1pt solid #b5d5ce; padding-top: 4mm; font-family: Consolas, monospace; font-size: 9.5pt; line-height: 1.65; color: #34554e; }}
  .toc-page-wrap {{ page-break-after: always; }}
  .abstract {{ font-size:11pt; line-height:1.62; margin-bottom:5mm; }}
  .abstract strong {{ color:#00664f; }}
  .toc-page-wrap h2 {{ font-size: 20pt; color: #092621; border-bottom: 2px solid #00664f; padding-bottom: 10px; margin: 6px 0; letter-spacing: -.03em; }}
  .toc-row {{ display: flex; align-items: baseline; padding: 6px 0; font-size: 11pt; border-bottom: 1px solid #dae6e2; }}
  .toc-title {{ font-weight: 600; color: #183932; }}
  .toc-dots {{ flex: 1; }}
  .toc-page {{ font-family: Consolas, monospace; font-size: 12pt; font-weight: 700; color: #00664f; min-width: 22px; text-align: right; }}
  article {{ break-before: page; font-size: 12.5pt; line-height: 1.68; overflow-wrap:anywhere; }}
  html:lang(zh-CN) article {{ font-size: 12.5pt; line-height: 1.9; text-align: justify; }}
  article h2 {{ font-size: 23pt; line-height: 1.2; letter-spacing:-.025em; margin: 7mm 0 4mm; text-align:left; }}
  article .eyebrow {{ font-weight: 600; font-size:10pt; color:#00664f; padding-bottom:3mm; border-bottom:1pt solid #b5d5ce; }}
  .eyebrow span {{ float:right; font:9pt Consolas; color:#577675; }}
  article .lead {{ font-size:14pt; color:#00664f; line-height:1.5; text-align:left; }}
  article p {{ margin: 4.8mm 0; }}
  article figure {{ margin: 7mm 0; text-align:left; }}
  article table {{ width:100%; border-collapse: collapse; font-size:10.5pt; text-align:left; line-height:1.5; }}
  html:lang(zh-CN) figure table {{ font-size:11pt; }}
  th {{ text-align:left; background:#08493d; color:white; }}
  td, th {{ padding: 2.6mm 3mm; border-bottom:.6pt solid #b5d5ce; }}
  tr, figure {{ break-inside:avoid; }}
  td:first-child {{ font-weight:600; color:#00664f; }}
  tbody tr:nth-child(odd) {{ background:#f2f8f6; }}
  .rows td:first-child, .vector td:first-child, .metric td:first-child {{ width:25%; }}
  .metric tr:first-child td {{ color:#00664f; font-size:14pt; font-weight:bold; }}
  .vector td:last-child {{ font:9pt Consolas; }}
  .band {{ display:flex; text-align:center; margin-bottom:2mm; font: bold 10pt "Segoe UI",sans-serif; }}
  .band b {{ box-shadow:inset .5pt 0 white; background:#08493d; color:white; padding:2.5mm 0; min-width:0; }}
  .band b:nth-child(even) {{ background:#b5d5ce; color:#092621; }}
  .band b:nth-child(2) {{ background:#00664f; color:white; }}
  .wire td {{ padding:2mm 1.4mm; font-size:10pt; }}
  .wire td:first-child {{ white-space:pre; }}
  .wire > p:last-of-type {{ text-align:left; }}
  .authority figure {{ margin:4mm 0; }}
  .authority-map {{ position:relative; aspect-ratio:660/452; width:100%; }}
  .authority-map svg {{ display:block; width:100%; }}
  .authority-map p {{ position:absolute; height:8.407%; margin:0; display:grid; place-items:center;
      font-size:11pt; line-height:1.15; font-weight:600; text-align:center; box-sizing:border-box;
      border:.7pt solid #b5d5ce; background:#f2f8f6; color:#092621; }}
  .authority-map p.primary {{ color:white; border-color:#08493d; background:#08493d; }}
  .authority-map p.management {{ color:#78440f; border-color:#c59846; background:#fff6e6; font-size:10pt; }}
  .wire td:last-child, .wire p.hex {{ font:10pt/1.5 Consolas,monospace; text-align:left; }}
  .wire p.hex {{ word-break:break-all; margin:2mm 0 0; }}
  .diagram {{ display:grid; grid-template-columns:1fr 6mm 1fr 6mm 1fr; align-items:center;
              row-gap:3mm; text-align:center; line-height:1.35; color:#183932; }}
  .diagram div {{ background:#f2f8f6; padding:4mm 1.5mm; align-self:stretch; display:grid; align-content:center; }}
  .diagram b {{ font-size:11pt; margin-bottom:1mm; }}
  .diagram span {{ font-size:10.5pt; }}
  .diagram i {{ font: bold 15pt "Segoe UI Symbol",sans-serif; color:#00664f; }}
  .join div:nth-child(5), .choice div:first-child {{ grid-row:1 / 3; align-self:center; padding-block:5mm; }}
  .join div:nth-child(5) {{ grid-column:5; }}
  .choice div:first-child {{ grid-column:1; }}
  .timeline div:first-child, .parts div:last-child {{ grid-column:1 / -1; }}
  .parts {{ grid-template-columns:repeat(3,1fr); gap:1mm; }}
  .handoff {{ grid-template-columns:1fr 12mm 1fr; gap:1mm; }}
  .handoff i:nth-child(4) {{ grid-column:3; }}
  .join div:nth-child(5), .choice div:first-child, .parts div:last-child,
  .handoff div:nth-child(5), .timeline div:first-child {{ background:#08493d; color:white; }}
  .process {{ display:grid; grid-template-columns: repeat(4,1fr); margin:0; padding:0; counter-reset:stage; }}
  .process li {{ position:relative; list-style:none; padding:4mm 3mm; counter-increment:stage; background:#f2f8f6; text-align:left; }}
  .process li::before {{ content:counter(stage,decimal-leading-zero); display:block; color:#00664f; font: bold 16pt 'Segoe UI'; }}
  .process li:not(:last-child)::after {{ content:'→'; position:absolute; right:3mm; top:3mm; font-size:16pt; color:#00664f; }}
  .process b {{ display:block; margin:3mm 0 1mm; font-size:10.5pt; }}
  .process span {{ display:block; font-size:9.3pt; line-height:1.45; }}
  figcaption, .ref {{ color:#466460; font-size:9.8pt; margin-top:3mm; line-height:1.5; }}
  figcaption b {{ color:#00664f; }}
  .ref {{ font-size:9pt; border-top: .6pt solid #b5d5ce; margin-top:7mm; padding-top:3mm; text-align:left; }}
  .detail table {{ font:9.3pt/1.35 Consolas, 'Microsoft YaHei'; }}
  .detail td {{ padding:1.8mm; }}
  .detail td:first-child {{ width:17%; }}
  .appendix h2 {{ margin:0 0 5mm; font-size:18pt; }}
  .appendix table {{ margin:0 0 6mm; font:9pt/1.28 'Segoe UI','Microsoft YaHei'; }}
  .appendix td,.appendix th {{ padding:1.5mm 2mm; }}
  .appendix td:first-child {{ white-space:nowrap; }}
  .appendix th {{ white-space:nowrap; }}
  .appendix td:nth-child(3):last-child, .appendix td:nth-child(4):last-child {{ min-width:14mm; }}
  .appendix td:nth-child(3):not(:last-child) {{ min-width:24mm; }}
  .appendix + table {{ width:100%; border-collapse:collapse; font:8.5pt Consolas; overflow-wrap:anywhere; }}
  .appendix:has(+ table:last-child) td:nth-child(2) {{ white-space:nowrap; }}
  .appendix:has(+ table:last-child) td:nth-child(3) {{ min-width:14mm; }}
  .appendix + table:last-child {{ table-layout:fixed; }}
  .appendix + table:last-child th:first-child {{ width:32%; }}
  .appendix + table:last-child td:last-child {{ white-space:nowrap; }}
  .toc-summary-card {{ margin-top:7mm; border-top:2pt solid #00664f; padding-top:4mm; }}
  .toc-summary-title {{ font-size:14pt; font-weight:bold; margin-bottom:3mm; }}
  .toc-summary-grid {{ display:grid; grid-template-columns:1fr 1fr; gap:3mm 7mm; }}
  .toc-summary-grid strong {{ display:block; }}
  .toc-summary-grid code {{ overflow-wrap:anywhere; }}
</style>
</head>
<body>
  <div class="cover">
    <div>
      <div class="cover-tag"><span>NEO N3 &nbsp; / &nbsp; {banner}</span><span>{revision}</span></div>
      <h1>{product}</h1>
      <div class="cover-edition">{edition}</div>
    </div>
    <img src="data:image/jpeg;base64,{artwork}" alt="" />
    <div class="cover-sub">{html.escape(subtitle)}</div>
    <div class="cover-box">
      <strong>{"协议草案 · 公共网络尚未激活" if zh else "Draft · Unactivated on Public Networks"}</strong>{" " if pq else " (implementationVerified = false)"}<br/>
      profileDigest &nbsp;{digest}<br/>
      {caption}
    </div>
  </div>
  <div class="toc-page-wrap">
    <div class="abstract"><strong>{"摘要" if zh else "Abstract"}</strong>　{abstract}</div>
    <h2>{html.escape(toc_heading)}</h2>
    {"".join(toc_items)}
    <div class="toc-summary-card">
      <div class="toc-summary-title">{"协议速览" if zh else "Protocol at a glance"}</div>
      <div class="toc-summary-grid">{highlights}</div>
    </div>
  </div>
  {sec_html}
</body>
</html>
"""


    if pq:
        for original, accent in (("#092621", "#0a2151"), ("#00664f", "#134ac0"),
                                 ("#08493d", "#0d3984"), ("#047857", "#134ac0"),
                                 ("#ecfdf5", "#edf5ff"), ("#f2f8f6", "#eff5ff"),
                                 ("#183932", "#0a2151"), ("#065f46", "#113e94"),
                                 ("#b5d5ce", "#b1cdf3"), ("#163c36", "#163f78")):
            document = document.replace(original, accent)
    return document


@contextmanager
def pdf_renderer():
    """Keep a single Chromium instance across the two passes and both languages."""
    with subprocess.Popen(["node", str(RENDER_JS), "--stream"], stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, encoding="utf-8") as proc:
        def render(source, destination, title, headers=True):
            request = dict(html=str(source), pdf=str(destination), title=title, headerFooter=headers)
            proc.stdin.write(json.dumps(request) + "\n")
            proc.stdin.flush()
            if proc.stdout.readline().strip() != "printed":
                raise RuntimeError(f"Chromium failed to print {destination.name}")

        try:
            yield render
        finally:
            proc.stdin.close()
        if proc.wait() != 0:
            raise RuntimeError("Whitepaper renderer exited unsuccessfully")


def build_pdf_two_pass(truth, lang: str, out_pdf: Path, render):
    title = paper_title(truth, lang)[2]
    with tempfile.TemporaryDirectory() as td:
        td_path = Path(td)
        html1 = td_path / "pass1.html"
        pdf1 = td_path / "pass1.pdf"
        html1.write_text(render_whitepaper_html(truth, lang, None), encoding="utf-8")
        render(html1, pdf1, title)

        # Resolve real 1-based section page numbers using [SEC-NN] markers (skipping cover & TOC pages 1..2)
        doc = pymupdf.open(str(pdf1))
        page_map = {}
        for pno in range(2, len(doc)):
            txt = doc[pno].get_text("text")
            for m in re.finditer(r"\[(SEC-\d{2})\]", txt):
                key = m.group(1).lower()
                if key not in page_map:
                    page_map[key] = pno + 1
        doc.close()

        html2 = td_path / "pass2.html"
        pdf_body = td_path / "pass2_body.pdf"
        pdf_cover = td_path / "pass2_cover.pdf"
        html2.write_text(render_whitepaper_html(truth, lang, page_map), encoding="utf-8")
        render(html2, pdf_body, title)
        render(html2, pdf_cover, title, False)

        # Compose clean full-bleed cover page 1 (without running header/footer stamp) + numbered body pages 2..N
        cover_doc = pymupdf.open(str(pdf_cover))
        body_doc = pymupdf.open(str(pdf_body))
        merged = pymupdf.open()
        merged.insert_pdf(cover_doc, from_page=0, to_page=0)
        if len(body_doc) > 1:
            merged.insert_pdf(body_doc, from_page=1, to_page=len(body_doc) - 1)
        # Insert links after merging. Named browser destinations can be lost
        # when the unnumbered cover replaces the first page of the body.
        contents = merged[1]
        numbers = sorted((w for w in contents.get_text("words")
                          if w[0] > contents.rect.width - 70 and 40 < w[1] < 790
                          and w[4].isdigit()), key=lambda w: w[1])
        chapters = build_whitepaper_sections(truth, lang)
        if len(numbers) != len(chapters):
            raise ValueError(f"{lang}: expected {len(chapters)} contents rows, found {len(numbers)}")
        bookmarks = []
        for section, number in zip(chapters, numbers):
            target = page_map[section["id"]] - 1
            marker = merged[target].search_for(f"[{section['id'].upper()}]")[0]
            row = pymupdf.Rect(42, number[1] - 4, 553, number[3] + 4)
            contents.insert_link(dict(kind=pymupdf.LINK_GOTO, **{"from": row}, page=target,
                                      to=pymupdf.Point(0, max(0, marker.y0 - 30))))
            bookmarks.append([1, section["title"], target + 1, max(0, marker.y0 - 30)])
        merged.set_toc(bookmarks)
        merged.set_metadata({"title": title, "subject": title})
        merged.save(str(out_pdf), garbage=3, deflate=True)
        merged.close()
        cover_doc.close()
        body_doc.close()


def slide_content(slide):
    """Compare ordered text and cells independently of Office object IDs."""
    for shape in slide.shapes:
        if shape.has_text_frame:
            yield shape.text_frame.text
        if shape.has_table:
            for row in shape.table.rows:
                yield tuple(cell.text for cell in row.cells)


def reference_text(truth, lang, name):
    with tempfile.TemporaryDirectory() as tmp:
        deck = Path(tmp) / name
        script = deck.with_suffix(".script.md")
        render_pptx(truth, lang, deck, script)
        return ([list(slide_content(slide)) for slide in Presentation(str(deck)).slides],
                script.read_text(encoding="utf-8"))


def compact(text):
    import unicodedata
    return "".join(unicodedata.normalize("NFKC", text).replace("\u00ad", "").split())


def outputs(truth):
    if truth.get("protocol") == "pq":
        for lang in ("zh-CN", "en-US"):
            base = DOCS / f"Neo-Post-Quantum-Protocol-Design-{lang}"
            yield base.with_suffix(".pptx"), base.with_suffix(".script.md"), DOCS / f"Neo-Post-Quantum-Whitepaper-{lang}.pdf", lang
    else:
        yield DECK_ZH, SCRIPT_ZH, WP_ZH, "zh-CN"
        yield DECK_EN, SCRIPT_EN, WP_EN, "en-US"


def check_scope(truth, path, text, errors):
    pq = truth.get("protocol") == "pq"
    required = (("DsaTx", "SmartAccount.verify", "HF_Iara", "ML-DSA-65", "SQIsign", "Falcon-padded-1024") if pq
                else ("rotateCustody", "grantSessionKey", "initiateRecovery", "HF_Iara", "Paymaster"))
    excluded = ("CheckSigGeneric", "nativeUnifiedVerifScriptHex", "Dnative", "PostQuantumWitnessHeight",
                "HF_PostQuantum", "HF_Paymaster", "SmartAccountEnabled", "SmartAccountActivationHeight", "H_fee")
    for term in required:
        if term not in compact(text):
            errors.append(f"{path.name}: missing protocol topic {term}")
    for term in excluded:
        if term in compact(text):
            errors.append(f"{path.name}: out-of-scope topic {term}")


def check_materials(truth) -> list[str]:
    errors = []
    digest = truth["vectors"]["profileDigest"]
    for path in (path for entry in outputs(truth) for path in entry[:3]):
        if not path.exists():
            errors.append(f"missing deliverable: {path.relative_to(ROOT)}")
    if errors:
        return errors

    for deck_path, script_path, _, lang_tag in outputs(truth):
        expected_slides = build_slides_data(truth, lang_tag)
        visible, script_expected = reference_text(truth, lang_tag, deck_path.name)
        if script_path.read_text(encoding="utf-8") != script_expected:
            errors.append(f"{script_path.name}: speaker script text or order drifted")
        prs = Presentation(str(deck_path))
        if abs(prs.slide_width.inches - 13.333) > 0.05 or abs(prs.slide_height.inches - 7.5) > 0.05:
            errors.append(f"{deck_path.name}: not 16:9 widescreen")
        if len(prs.slides) != len(expected_slides):
            errors.append(f"{deck_path.name}: expected {len(expected_slides)} slides, got {len(prs.slides)}")
        all_text = []
        for idx, slide in enumerate(prs.slides, start=1):
            if idx <= len(visible) and list(slide_content(slide)) != visible[idx - 1]:
                errors.append(f"{deck_path.name}: slide {idx} visible content drifted")
            if slide._element.get("show") == "0":
                errors.append(f"{deck_path.name}: slide {idx} is hidden")
            note = slide.notes_slide.notes_text_frame.text.strip() if slide.has_notes_slide else ""
            if len(note) < 20:
                errors.append(f"{deck_path.name}: slide {idx} speaker note too short")
            if idx <= len(expected_slides) and note != expected_slides[idx - 1]["note"].strip():
                errors.append(f"{deck_path.name}: slide {idx} speaker note drifted from live truth")
            all_text.append(note)
            for shp in slide.shapes:
                if shp.has_text_frame:
                    all_text.append(shp.text_frame.text)
                if shp.has_table:
                    for row in shp.table.rows:
                        for cell in row.cells:
                            all_text.append(cell.text)
        joined = "\n".join(all_text)
        if lang_tag == "en-US" and any("\u4e00" <= ch <= "\u9fff" for ch in joined):
            errors.append(f"{deck_path.name}: contains CJK characters in English deck")
        if digest not in joined:
            errors.append(f"{deck_path.name}: missing profileDigest {digest}")
        check_scope(truth, deck_path, joined, errors)
        for m in truth.get("abi", {}).get("methods", []):
            if m["name"] not in joined:
                errors.append(f"{deck_path.name}: missing ABI method {m['name']}")
        for ev in truth.get("abi", {}).get("events", []):
            if ev["name"] not in joined:
                errors.append(f"{deck_path.name}: missing ABI event {ev['name']}")

        for tok in FORBIDDEN_LEGACY:
            if tok in joined:
                errors.append(f"{deck_path.name}: contains forbidden legacy token {tok}")

        script_txt = script_path.read_text(encoding="utf-8")
        if lang_tag == "en-US" and any("\u4e00" <= ch <= "\u9fff" for ch in script_txt):
            errors.append(f"{script_path.name}: contains CJK characters in English speaker script")
        check_scope(truth, script_path, script_txt, errors)
        if digest not in script_txt:
            errors.append(f"{script_path.name}: missing profileDigest")
        if len(re.findall(r"^## Slide \d+:", script_txt, re.M)) != len(expected_slides):
            errors.append(f"{script_path.name}: expected {len(expected_slides)} Slide sections")
        for idx, sd_exp in enumerate(expected_slides, start=1):
            exp_heading = f"## Slide {idx}: {sd_exp['title'].replace(chr(10), ' — ')}"
            if exp_heading not in script_txt or any(part not in script_txt for part in sd_exp["cues"] + sd_exp["sources"]):
                errors.append(f"{script_path.name}: slide {idx} content drifted from live truth")
        for tok in FORBIDDEN_LEGACY:
            if tok in script_txt:
                errors.append(f"{script_path.name}: contains forbidden legacy token {tok}")

    for _, _, wp_path, lang_tag in outputs(truth):
        secs = build_whitepaper_sections(truth, lang_tag)
        doc = pymupdf.open(str(wp_path))
        if len(doc) < 6:
            errors.append(f"{wp_path.name}: unexpectedly short ({len(doc)} pages)")
        full_text = []
        body_text = []
        actual_sec_page = {}
        for pno in range(len(doc)):
            page = doc[pno]
            rect = page.rect
            if abs(rect.width - 595.28) > 3.5 or abs(rect.height - 841.89) > 3.5:
                errors.append(f"{wp_path.name}: page {pno+1} not A4 ({rect.width:.1f}x{rect.height:.1f})")
            txt = page.get_text("text")
            if len(txt.strip()) < 30:
                errors.append(f"{wp_path.name}: page {pno+1} is blank or near-blank")
            full_text.append(txt)
            if pno >= 2:
                body_text.append(page.get_text("text", clip=pymupdf.Rect(0, 35, rect.width, rect.height - 35)))
                for m in re.finditer(r"\[(SEC-\d{2})\]", txt):
                    k = m.group(1).lower()
                    if k not in actual_sec_page:
                        actual_sec_page[k] = pno + 1
        if doc.metadata["title"] != paper_title(truth, lang_tag)[2]:
            errors.append(f"{wp_path.name}: incorrect protocol title")
        expected_pages = [actual_sec_page.get(sec["id"], 0) for sec in secs]
        links = sorted(doc[1].get_links(), key=lambda item: item["from"].y0)
        if [link.get("page", -1) + 1 for link in links] != expected_pages:
            errors.append(f"{wp_path.name}: wrong chapter links")
        if doc.get_toc() != [[1, sec["title"], pg] for sec, pg in zip(secs, expected_pages)]:
            errors.append(f"{wp_path.name}: chapter bookmarks drifted")
        toc_txt = doc[1].get_text("text")
        doc.close()
        joined = "\n".join(full_text)
        label = evidence_label(truth)
        if compact(label) not in compact(toc_txt):
            errors.append(f"{wp_path.name}: verification summary drifted")
        # Chromium appends the header and footer to the extracted text.
        # Restrict comparisons to the body inside the 18 mm page margins,
        # so a paragraph split across pages remains one sequence.
        flattened = compact("".join(body_text))
        for sec in secs:
            # Check each paragraph and table cell. PDF page furniture can
            # separate rows and lines, so compare text within each field.
            fields = re.findall(r"<(p|td|th|li)\b[^>]*>(.*?)</\1>", sec["body"], re.S)
            for _, fragment in fields:
                expected = compact(html.unescape(re.sub(r"<[^>]+>", "", fragment)))
                if expected and expected not in flattened:
                    errors.append(f"{wp_path.name}: {sec['id']} content drifted near {expected[:46]}")
                    break
        check_scope(truth, wp_path, joined, errors)
        if lang_tag == "en-US" and any("\u4e00" <= ch <= "\u9fff" for ch in joined):
            errors.append(f"{wp_path.name}: contains CJK characters in English whitepaper")
        if digest not in joined:
            errors.append(f"{wp_path.name}: missing profileDigest {digest}")
        for tok in FORBIDDEN_LEGACY:
            if tok in joined:
                errors.append(f"{wp_path.name}: contains forbidden legacy token {tok}")
        for sec in secs:
            if sec["id"] not in actual_sec_page:
                errors.append(f"{wp_path.name}: missing section marker {sec['id']}")
            else:
                expected_pg = str(actual_sec_page[sec["id"]])
                # Check TOC line ends with the resolved page number for that section
                first_word = sec["title"].split(" ", 1)[1]
                if not re.search(rf"{re.escape(first_word)}[\s\S]{{0,140}}\b{expected_pg}\b", toc_txt):
                    errors.append(f"{wp_path.name}: TOC mismatch for {sec['id']} (expected page {expected_pg})")

    return errors


def package_materials(truth, directory: Path, *, check: bool) -> list[str]:
    """Compare six named files or atomically refresh one checked download."""
    name = "Neo-Post-Quantum.zip" if truth.get("protocol") == "pq" else "Neo-SmartAccount.zip"
    target = directory / name
    entries = {f"{lang}/{path.name}": path for deck, script, paper, lang in outputs(truth)
               for path in (deck, script, paper)}

    def compare(path):
        with ZipFile(path) as archive:
            if sorted(archive.namelist()) != sorted(entries):
                return [f"{name}: expected exactly the six bilingual entries"]
            for key, source in entries.items():
                if archive.getinfo(key).file_size != source.stat().st_size or archive.read(key) != source.read_bytes():
                    return [f"{name}: stale {key}"]
        return []

    try:
        if check:
            return compare(target)
        directory.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryDirectory(dir=directory) as tmp:
            staged = Path(tmp) / name
            with ZipFile(staged, "w", compression=ZIP_DEFLATED) as archive:
                for key, source in entries.items():
                    archive.write(source, key)
            issues = compare(staged)
            if issues:
                return issues
            staged.replace(target)
        return []
    except (OSError, BadZipFile, CompressionError, RuntimeError, EOFError) as exc:
        return [f"{name}: {exc}"]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--check", action="store_true", help="Verify deliverables without regenerating")
    parser.add_argument("--protocol", choices=("smartaccount", "pq", "all"), default="all")
    parser.add_argument("--pack", type=Path, metavar="DIR",
                        help="Package verified publications without rebuilding, or verify ZIPs with --check")
    args = parser.parse_args()
    tasks = ("smartaccount", "pq") if args.protocol == "all" else (args.protocol,)
    errors = []
    for task in tasks:
        truth = load_truth() if task == "smartaccount" else pq_materials.load(PROTO)
        if not args.check and args.pack is None:
            with pdf_renderer() as render:
                for deck, script, paper, lang in outputs(truth):
                    render_pptx(truth, lang, deck, script)
                    build_pdf_two_pass(truth, lang, paper, render)
        issues = check_materials(truth)
        if not issues and args.pack is not None:
            issues = package_materials(truth, args.pack, check=args.check)
            if not issues:
                print(f"PASS: {task} · verified bilingual ZIP in {args.pack}")
        if issues:
            errors.extend(issues)
            continue
        for deck, _, paper, lang in outputs(truth):
            with pymupdf.open(paper) as pdf:
                print(f"PASS: {task} {lang} · {len(Presentation(deck).slides)} slides + script · {len(pdf)} A4 pages · {len(pdf.get_toc())} chapters")
    if errors:
        for error in errors:
            print("FAIL:", error)
        sys.exit(1)


if __name__ == "__main__":
    main()
