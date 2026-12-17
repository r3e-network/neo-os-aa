"""Editorial source for the Neo N3 post-quantum signature protocol."""
from hashlib import sha256
import json
import re

import rfc8785

SPEC = "protocol/neps/nep-pq-native-witness.md"
NEPS = ("nep-pq-native-witness.md", "nep-pq-key-derivation.md", "nep-pq-keystore.md",
        "nep-pq-wallet.md", "nep-pq-hardware-signer.md")


def load(proto):
    """Read only the common wire profile, fixtures and PQ specifications."""
    profile = json.loads((proto / "profile.json").read_text(encoding="utf-8"))
    vectors = json.loads((proto / "vectors.json").read_text(encoding="utf-8"))
    specs = [(proto / "neps" / name).read_text(encoding="utf-8") for name in NEPS]
    digest = sha256(b"NeoSmartAccount/Profile" + rfc8785.dumps(profile)).hexdigest()
    if digest != vectors["profileDigest"] or digest not in specs[0]:
        raise ValueError("PQ profile fingerprint differs from signature registry specification")
    fx = vectors["fixtures"]
    tx = vectors["signingDomains"]["DsaTx"]
    preimage = (b"NeoSA/Tx" + bytes([1]) + fx["networkMagicMainnet"].to_bytes(4, "little")
                + bytes.fromhex(vectors["core"]["wireHex"] + fx["sampleAccountIdWireHex"])
                + (1).to_bytes(8, "big") + bytes(8) + bytes.fromhex(fx["txHashWireHex"]))
    if tx["preimageHex"] != preimage.hex() or sha256(preimage).hexdigest() != tx["digestHex"]:
        raise ValueError("DsaTx fixture disagrees with network, account, counters or transaction hash")
    script = ("0c14" + fx["sampleAccountIdWireHex"] + "12c0150c067665726966790c14"
              + vectors["core"]["wireHex"] + "41627d5b52")
    if script != fx["smartAccountProxyScriptHex"]:
        raise ValueError("The verification script does not match the account and service")
    metrics = {m["id"]: m for m in vectors["schemeMetrics"]}
    for scheme in profile["scheme"]:
        m = metrics[scheme["id"]]
        if any(m.get(k) != scheme[k] for k in ("name", "keyBytes", "signatureBytes", "launchStatus", "verificationCpuUnits")):
            raise ValueError(f"Descriptor mismatch for {scheme['name']}")
        if scheme["keyBytes"] is not None:
            proof = 2 + scheme["keyBytes"] + scheme["signatureBytes"]
            total = proof + (2 if proof < 256 else 3 if proof < 65536 else 5)
            if total != m["smartAccountOpeningInvocationBytes"]:
                raise ValueError(f"Invocation size mismatch for {scheme['name']}")
    # Compare single-push sizes and the two fee factors independently.
    rows = []
    for line in specs[0].split("### TC-4:", 1)[1].split("### TC-5:", 1)[0].splitlines():
        cells = re.findall(r"`([^`]+)`", line)
        if len(cells) == 5 and cells[0].isdigit():
            m = metrics[int(cells[0])]
            units = (65536 + m["verificationCpuUnits"]) * 1000 + 17381
            if [int(x.replace(",", "")) for x in cells[1:]] != [
                m["smartAccountOpeningInvocationBytes"], m["smartAccountSingleInvocationBytes"],
                m["smartAccountSingleGasAtF300k"], (units * 300001 + 9999999) // 10000000
            ]:
                raise ValueError(f"TC-4 measurement drift for {cells[0]}")
            rows.append(cells)
    if [r[0] for r in rows] != [f"{s['id']:02}" for s in profile["scheme"] if s["keyBytes"] is not None]:
        raise ValueError("Incomplete signature registry TC-4 matrix")
    return {"protocol": "pq", "profile": profile, "vectors": vectors, "tc4": rows,
            "sources": [(name, sha256(text.replace("\r\n", "\n").encode()).hexdigest())
                        for name, text in zip(NEPS, specs)]}
