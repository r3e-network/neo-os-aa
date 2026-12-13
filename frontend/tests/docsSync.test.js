import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import path from "node:path";
import { test } from "node:test";
import { fileURLToPath } from "node:url";

// The help pages under src/assets/docs/ are generated slices of the authoritative
// docs/ books (see scripts/sync-frontend-docs.mjs). This test recomputes every
// page and fails when an on-disk copy no longer matches its source chapter, so a
// hand edit or a stale copy cannot ship: run `npm run sync:docs` to regenerate.
const frontendRoot = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
const repoRoot = path.resolve(frontendRoot, "..");
const syncScript = path.join(repoRoot, "scripts", "sync-frontend-docs.mjs");
const mappingFile = fs.readFileSync(syncScript, "utf8");

test("the frontend help pages declare their generation sources in the sync mapping", () => {
  assert.ok(mappingFile.includes("const MAPPING = ["), "the sync script lost its mapping table");
  // Every help page the registry loads is generated here: the English slices of
  // the GUIDE, ARCHITECTURE, SA-MODULE-PROTOCOL and SDK books, and their Chinese
  // counterparts. The retired EVM-integration and mixed-multisig pages and the
  // Morpheus private-actions pages left the mapping with the custom track.
  for (const target of [
    "repo-readme.md",
    "guide.md",
    "payments.md",
    "workflow.md",
    "workspace.md",
    "data-flow.md",
    "architecture.md",
    "sdk-usage.md",
    "module-guide.md",
    "overview.zh.md",
    "guide.zh.md",
    "payments.zh.md",
    "workflow.zh.md",
    "workspace.zh.md",
    "data-flow.zh.md",
    "architecture.zh.md",
    "sdk-usage.zh.md",
    "module-guide.zh.md",
  ]) {
    assert.ok(mappingFile.includes(`target: '${target}'`), `the sync mapping no longer generates ${target}`);
  }
  for (const target of [
    "evm-integration.md",
    "mixed-multisig.md",
    "MORPHEUS_PRIVATE_ACTIONS.md",
    "MORPHEUS_PRIVATE_ACTIONS.zh-CN.md",
  ]) {
    assert.ok(!mappingFile.includes(`target: '${target}'`), `the sync mapping regenerates the retired ${target}`);
    assert.ok(!fs.existsSync(path.join(frontendRoot, "src", "assets", "docs", target)), `the retired ${target} must not come back`);
  }
});

test("every generated help page matches the authoritative docs/ books byte for byte", () => {
  const result = spawnSync(process.execPath, [syncScript, "--check"], { encoding: "utf8" });
  if (result.status !== 0) {
    assert.fail(
      `docs drift detected between docs/ and src/assets/docs/:\n${result.stdout}${result.stderr}`,
    );
  }
});

test("the guide introduces the payment before key derivation and links to both wallet diagrams", () => {
  for (const edition of ["", ".zh"]) {
    const read = name => fs.readFileSync(path.join(frontendRoot, "src/assets/docs", name + edition + ".md"), "utf8");
    const guide = read("guide");
    const firstPayment = guide.indexOf(edition ? "| 首次付款 |" : "| First payment |");
    assert.ok(firstPayment > 0 && firstPayment < guide.indexOf("proxyScript(accountId)"));
    assert.ok(firstPayment < guide.indexOf("39 B"), "teach the default payment before the optional template");
    const sdk = read("sdk-usage");
    assert.ok(sdk.includes("resolveAccountIdentity({ initialPublicKey: taggedKey })"));
    assert.ok(sdk.includes("resolveAccountIdentity({ accountId: first.accountId })"));
    assert.match(guide, /\(\/docs\?doc=payments\)/);
    const payments = read("payments");
    assert.equal(payments.match(/```mermaid/g)?.length, 2);
    assert.match(payments, /CustodyRotated/);
    assert.match(payments, /0x60/);
  }
});

test("both guides and diagrams distinguish account templates from signature schemes", () => {
  for (const edition of ["", ".zh"]) {
    for (const book of ["guide", "architecture", "payments"]) {
      const body = fs.readFileSync(path.join(frontendRoot, "src/assets/docs", book + edition + ".md"), "utf8");
      const terms = edition ? ["传统账户", "原生后量子账户"] : ["traditional account", "native post-quantum account"];
      for (const term of [...terms, "SmartAccount", "40 B", "39 B", "60 B", "Signers[0]"]) {
        assert.ok(body.toLowerCase().includes(term.toLowerCase()), book + edition + " missing " + term);
      }
      if (book === "architecture") {
        const chart = body.split("```mermaid")[1].split("```")[0];
        for (const term of ["Signers[i]", "CheckSig", "CheckSigGeneric", "SmartAccount.verify", "Application"]) {
          assert.ok(chart.includes(term), "missing diagram label " + term);
        }
      }
    }
  }
});
