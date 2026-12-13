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
        raise ValueError("PQ profile fingerprint differs from native witness specification")
    fx = vectors["fixtures"]
    native = vectors["signingDomains"]["Dnative"]
    preimage = (fx["networkMagicMainnet"].to_bytes(4, "little")
                + bytes.fromhex(fx["txHashWireHex"]) + bytes([profile["preferredPqcSchemeId"]]))
    if native["preimageHex"] != preimage.hex() or sha256(preimage).hexdigest() != native["digestHex"]:
        raise ValueError("Dnative fixture disagrees with the network, transaction hash or scheme")
    interop = sha256(b"System.Crypto.CheckSigGeneric").hexdigest()[:8]
    script = "0c20" + fx["sampleKeyHash04Hex"] + "41" + interop
    if script != fx["nativeUnifiedVerifScriptHex"] or interop != vectors["interop4"]["CheckSigGeneric"]:
        raise ValueError("Native verification script differs from the commitment and syscall")
    metrics = {m["id"]: m for m in vectors["schemeMetrics"]}
    for scheme in profile["scheme"]:
        m = metrics[scheme["id"]]
        if any(m.get(k) != scheme[k] for k in ("name", "keyBytes", "signatureBytes", "launchStatus", "verificationCpuUnits")):
            raise ValueError(f"Descriptor mismatch for {scheme['name']}")
        if scheme["keyBytes"] is not None:
            total = 1 + sum(n + (2 if n < 256 else 3 if n < 65536 else 5)
                            for n in (scheme["keyBytes"], scheme["signatureBytes"]))
            if total != m["nativeUnifiedInvocationBytes"]:
                raise ValueError(f"Invocation size mismatch for {scheme['name']}")
    # TC-4 tabulates the actual push prefixes and the two fee factors.
    rows = []
    for line in specs[0].split("### TC-4:", 1)[1].split("### TC-5:", 1)[0].splitlines():
        cells = re.findall(r"`([^`]+)`", line)
        if len(cells) == 7 and cells[0].isdigit():
            m = metrics[int(cells[0])]
            if [int(x.replace(",", "")) for x in cells[3:6]] != [
                m["nativeUnifiedInvocationBytes"], m["verificationCpuUnits"], m["nativeUnifiedGasAtF300k"]
            ]:
                raise ValueError(f"TC-4 measurement drift for {cells[0]}")
            rows.append(cells)
    if [r[0] for r in rows] != ["01", "02", "03", "04", "06", "07"]:
        raise ValueError("Incomplete native witness TC-4 matrix")
    return {"protocol": "pq", "profile": profile, "vectors": vectors, "tc4": rows,
            "sources": [(name, sha256(text.replace("\r\n", "\n").encode()).hexdigest())
                        for name, text in zip(NEPS, specs)]}
