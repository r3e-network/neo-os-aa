import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

import {
  isBlockedNodeName,
  shouldStripAttribute,
} from "../src/features/docs/rendering.js";
import { MORPHEUS_PUBLIC_REGISTRY } from "../src/config/generatedMorpheusRegistry.js";

const frontendRoot = fileURLToPath(new URL("..", import.meta.url));
const read = (relativePath) =>
  fs.readFileSync(path.join(frontendRoot, relativePath), "utf8");
const readRepo = (relativePath) =>
  fs.readFileSync(path.join(frontendRoot, "..", relativePath), "utf8");
const readFrontendPackage = () => JSON.parse(read("package.json"));

test("isBlockedNodeName blocks executable embedded tags", () => {
  assert.equal(isBlockedNodeName("script"), true);
  assert.equal(isBlockedNodeName("IFRAME"), true);
  assert.equal(isBlockedNodeName("object"), true);
  assert.equal(isBlockedNodeName("div"), false);
});

test("shouldStripAttribute removes inline handlers and javascript urls", () => {
  assert.equal(shouldStripAttribute("onclick", "alert(1)"), true);
  assert.equal(shouldStripAttribute("href", "javascript:alert(1)"), true);
  assert.equal(shouldStripAttribute("src", " JAVASCRIPT:alert(1)"), true);
  assert.equal(shouldStripAttribute("href", "https://example.com"), false);
  assert.equal(shouldStripAttribute("class", "safe-class"), false);
});

test("reader books are indexed and open with their chapter table of contents", () => {
  const docsIndex = readRepo("docs/INDEX.md");
  // The v4.1 reader books: the former user-guide topics live in GUIDE.md, the
  // architecture topics in ARCHITECTURE.md and the post-deploy smoke test is a
  // chapter of the operations book. Each book opens with a `## Contents` list.
  const guide = readRepo("docs/GUIDE.md");
  const architectureBook = readRepo("docs/ARCHITECTURE.md");
  const operationsBook = readRepo("docs/OPERATIONS.md");
  const readmeZh = readRepo("README.zh-CN.md");

  assert.match(docsIndex, /GUIDE\.md/);
  assert.match(docsIndex, /OPERATIONS\.md/);
  assert.match(docsIndex, /ARCHITECTURE\.md/);
  assert.match(docsIndex, /SDK\.md/);
  assert.match(docsIndex, /SECURITY\.md/);

  assert.match(guide, /^## Contents$/m);
  assert.match(guide, /^## How It Works & Usage Guide$/m);
  assert.match(guide, /^## Smart Account Workflow Lifecycle$/m);
  assert.match(guide, /^## Native account workspace$/m);

  assert.match(architectureBook, /^## Contents$/m);
  assert.match(architectureBook, /^## Native system architecture$/m);
  assert.match(architectureBook, /^### Supported policy modules$/m);
  assert.match(architectureBook, /^### Fees and user experience$/m);
  assert.match(architectureBook, /^### Verification and activation$/m);

  assert.match(operationsBook, /^## Contents$/m);
  assert.match(operationsBook, /^## Local validation$/m);
  assert.match(operationsBook, /^## Generated and pinned files$/m);
  assert.match(operationsBook, /^## Evidence rules$/m);
  assert.match(operationsBook, /sync-frontend-docs\.mjs/);
  assert.match(readmeZh, /README\.md/);
});

test("the process documents merged into the verification book (docs reorganization phase 2)", () => {
  const docsIndex = readRepo("docs/INDEX.md");
  const verificationBook = readRepo("docs/engineering/VERIFICATION-AND-GATES.md");

  // The index routes engineers to the verification book instead of the seven
  // former standalone process documents, and those former files stay gone. The
  // former handoff book (docs/engineering/HANDOFF-RECORDS.md) was itself retired
  // with the custom delivery track it recorded.
  assert.match(docsIndex, /engineering\/VERIFICATION-AND-GATES\.md/);
  assert.doesNotMatch(docsIndex, /HANDOFF-RECORDS\.md/);
  const formerProcessDocs = [
    "SA-CLOSURE-GATE.md",
    "SA-ENTRYPOINT-CLOSURE.md",
    "SA-FORMAL-VERIFICATION.md",
    "SA-MIGRATION-MANIFEST.md",
    "SA-CONTRACT-HANDOFF.md",
    "SA-FRONTEND-CORRESPONDENCE.md",
    "SA-REPRODUCIBLE-BUILD.md",
    "engineering/HANDOFF-RECORDS.md",
  ];
  for (const former of formerProcessDocs) {
    assert.ok(!docsIndex.includes(`(${former})`), `INDEX.md still links the deleted ${former}`);
    assert.ok(
      !fs.existsSync(path.join(frontendRoot, "..", "docs", former)),
      `docs/${former} must not come back as a standalone file`,
    );
  }

  // The book opens with a chapter table of contents and carries the demoted
  // chapter headings of its former documents (heading levels follow the phase-1
  // appendix precedent: the former document title became a ## chapter).
  assert.match(verificationBook, /^## Contents$/m);
  assert.match(verificationBook, /^## SA Formal Verification$/m);
  assert.match(verificationBook, /^## SA contracts: reproducible build from published packages$/m);
});

test("docs registry uses the repo README as the overview source of truth", () => {
  const registrySource = read("src/features/docs/registry.js");
  assert.match(registrySource, /@\/assets\/docs\/repo-readme\.md\?raw/);
  assert.match(read("src/assets/docs/repo-readme.md"), /Smart Account|Neo N3/i);
});

test("workflow doc explains the v4 execution path: review, simulate, then submit", () => {
  const workflowDoc = read("src/assets/docs/workflow.md");
  // The workflow page is the GUIDE book's lifecycle chapter: every operation is
  // reviewed against its nonce, deadline and authority domain, simulated, and
  // only then submitted; a returned transaction ID is not a confirmation.
  assert.match(workflowDoc, /Build a typed operation with its nonce, deadline and current\s+authority domain/);
  assert.match(workflowDoc, /simulate,\s+then submit/);
  assert.match(workflowDoc, /submitted, not confirmed/);
  assert.match(workflowDoc, /revokeModuleCredentials/);
  assert.match(workflowDoc, /Freezing advances the authority epoch/);
});

test("sdk doc cites no deployed SA core: the protocol is unpublished", () => {
  const sdkDoc = read("src/assets/docs/sdk-usage.md");
  // The generated Morpheus registry publishes a testnet `saCore` anchor, but the
  // README states those addresses are not SmartAccount protocol deployments.
  // The SDK usage chapter must therefore not present one as the canonical core.
  const testnetCore = MORPHEUS_PUBLIC_REGISTRY.testnet.contracts.saCore;
  assert.ok(testnetCore, "the generated registry publishes no testnet SA core");
  assert.doesNotMatch(sdkDoc, new RegExp(testnetCore, "i"));
  assert.doesNotMatch(sdkDoc, /0x5be915aea3ce85e4752d522632f0a9520e377aaf/i);
  assert.match(sdkDoc, /Public activation is a separate gate/);
});

test("sdk doc tracks the native client surface and drops the retired paymaster wrapper", () => {
  const sdkDoc = read("src/assets/docs/sdk-usage.md");
  // v4 sponsorship is not a core feature: the client builds the account-creation and
  // execution envelopes itself, and the v3 paymaster helpers (`getSponsorDeposit`,
  // `querySponsorBalance`, `buildSponsoredExecutionScript`, `executeSponsoredUserOp`,
  // `validatePaymasterOp({...})`) do not exist on the client any more.
  const documentedCalls = [
    "client.buildCreateAccountScript(create)",
    "client.prepareTransaction(plan, {",
    "client.preflightTransaction(signed)",
    "client.exportSignedTransaction(signed)",
    "client.buildGovernanceModulePlan({ accountId, action, intentId })",
    "client.buildRecoveryModulePlan({ accountId, action, authority, newCustody })",
  ];
  for (const call of documentedCalls) assert.match(sdkDoc, new RegExp(call.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")));
  assert.match(sdkDoc, /`buildExecutionScript\(\{accountId, operation\}\)`/);
  assert.match(sdkDoc, /`getAccount\(accountId\)`/);
  assert.match(sdkDoc, /executeUserOp/);
  // Every client method the page documents must exist in the SDK source.
  const sdkSource = ["../shared/nativeSmartAccountClient.mjs", ...fs.readdirSync(path.join(frontendRoot, "..", "sdk", "js", "src"))
    .filter((name) => name.endsWith(".js")).map((name) => path.join("..", "sdk", "js", "src", name))]
    .map(read).join("\n");
  for (const method of ["buildCreateAccountScript", "buildExecutionScript", "prepareTransaction", "preflightTransaction",
    "exportSignedTransaction", "buildGovernanceModulePlan", "buildRecoveryModulePlan", "getTransactionReceipt",
    "deriveNonceRouting", "resolveCredentialGeneration", "validateNativeInvocationResult"]) {
    assert.match(sdkSource, new RegExp(`\\b${method}\\b`), `sdk-usage.md documents a client method the SDK does not define: ${method}`);
  }
  assert.doesNotMatch(
    sdkDoc,
    /getSponsorDeposit\(|querySponsorBalance\(|buildSponsoredExecutionScript\(|executeSponsoredUserOp\(|validatePaymasterOp\(/,
  );
});

test("repo docs describe a hardened policy-gated execution surface", () => {
  const readme = readRepo("README.md");
  const architectureDoc = readRepo("docs/ARCHITECTURE.md");

  assert.match(readme, /policy-gated/i);
  assert.match(architectureDoc, /small, explicit authorization boundary/);
  assert.match(architectureDoc, /executeUserOp\(accountId, operation\)/);
  assert.doesNotMatch(architectureDoc, /executeUnified/);
  assert.doesNotMatch(architectureDoc, /fully programmable logic gates/i);
});

test("production docs describe validation preview, module policy, and relay trust boundaries", () => {
  const readme = readRepo("README.md");
  const frontendArchitecture = read("src/assets/docs/architecture.md");

  assert.match(readme, /validation preview|previewUserOpValidation/i);
  assert.match(readme, /module lifecycle/i);
  assert.match(
    readme,
    /paymaster sponsorship does not replace|relay trust boundary|paymaster does not authorize/i,
  );

  assert.match(frontendArchitecture, /^## Supported policy modules$/m);
  assert.match(frontendArchitecture, /^## Verification and activation$/m);
  assert.match(frontendArchitecture, /simulate before\s+sending/);
  // The removed V1/V2 wrapper must be presented as removed; the deployed-ABI check itself lives in
  // docsTruth.test.js, which reads contracts/build. This assertion only keeps the doc from calling
  // the removed wrapper a supported path (DS-CU-163 section 4.5 T2).
  assert.doesNotMatch(frontendArchitecture, /compatibility-only/i);
  assert.match(frontendArchitecture, /executeUserOp/);
});

test("repo README keeps a single quickstart heading", () => {
  const readme = readRepo("README.md");
  const matches = readme.match(/^## Quickstart$/gm) || [];

  assert.equal(matches.length, 1);
});

test("repo README includes a quickstart covering install build and test workflows", () => {
  const readme = readRepo("README.md");

  assert.match(readme, /Quickstart/i);
  assert.match(readme, /dotnet test/i);
  assert.match(readme, /npm (ci|install)/i);
  assert.match(readme, /npm run build/i);
});

test("core explainer docs provide onboarding architecture workflow and boundary guidance", () => {
  const guideDoc = read("src/assets/docs/guide.md");
  const architectureDoc = read("src/assets/docs/architecture.md");
  const workflowDoc = read("src/assets/docs/workflow.md");
  const dataFlowDoc = read("src/assets/docs/data-flow.md");
  const readme = readRepo("README.md");

  assert.match(guideDoc, /^# How It Works & Usage Guide$/m);
  assert.match(guideDoc, /^## 1\. One contract, many accounts$/m);
  assert.match(guideDoc, /^## 2\. Custody, modules and governance$/m);
  assert.match(guideDoc, /^## 6\. Keep the right backups$/m);

  assert.match(architectureDoc, /^## Account identity and authority$/m);
  assert.match(architectureDoc, /^## Execution and revocation$/m);
  assert.match(architectureDoc, /^## Supported policy modules$/m);
  assert.match(architectureDoc, /^## Fees and user experience$/m);
  assert.match(architectureDoc, /^## Verification and activation$/m);

  assert.match(workflowDoc, /\*\*Connect\.\*\*/);
  assert.match(workflowDoc, /\*\*Operate\.\*\*/);
  assert.match(workflowDoc, /\*\*Recover\.\*\*/);

  assert.match(dataFlowDoc, /^# 7\. Storage layout plan$/m);
  assert.match(dataFlowDoc, /^## 7\.1 Shared 0x50–0x5F region/m);
  assert.match(dataFlowDoc, /^## 7\.2 0x51 account control metadata$/m);
  assert.match(dataFlowDoc, /^## 7\.3 0x52 code binding/m);

  assert.match(readme, /Documentation Map/i);
});

test("operations docs cover the deployment checklist, bounded draft retention and the native account workspace", () => {
  const workspaceDoc = read("src/assets/docs/workspace.md");
  const sdkDoc = read("src/assets/docs/sdk-usage.md");
  const readme = readRepo("README.md");

  // The workspace page is a generated slice of the GUIDE book's "Native account
  // workspace" chapter: it starts read-only, names the authority and timing matrix,
  // and exports exact scripts instead of disguising an export as an execution.
  assert.match(workspaceDoc, /^# Native account workspace$/m);
  assert.match(workspaceDoc, /^## Who can act, and when$/m);
  assert.match(workspaceDoc, /^## Emergency containment and guardian trust$/m);
  assert.match(workspaceDoc, /^## If a key or backup is lost$/m);
  assert.match(workspaceDoc, /^## Manual wallet hand-off$/m);
  assert.match(workspaceDoc, /^## Validation contract$/m);
  assert.match(workspaceDoc, /^## Consuming an exported request$/m);
  assert.match(workspaceDoc, /starts read-only/i);
  assert.match(workspaceDoc, /chain time in milliseconds/i);
  assert.match(workspaceDoc, /export a public recovery descriptor/i);
  assert.match(readme, /100 activity entries/i);
  assert.match(readme, /12 submission receipts/i);
  assert.match(readme, /Deployment Checklist/i);
  // The README documents the migration chain as "apply every file in
  // filename order" instead of enumerating each file; assert the chain
  // boundaries and the mandatory hardening migrations.
  assert.match(readme, /apply every file in `?supabase\/migrations\/`? in filename order/i);
  assert.match(readme, /20260308_home_operations_workspace\.sql/i);
  assert.match(readme, /20260327_security_hardening\.sql/i);
  assert.match(readme, /20260611_draft_metadata_hardening\.sql/i);
  assert.match(readme, /collaborator link/i);
  assert.match(readme, /operator link/i);
  assert.match(readme, /rotate collaborator link/i);
  assert.match(readme, /read-only/i);
  assert.match(readme, /SA_RELAY_WIF/i);
  assert.match(readme, /frontend\/\.env\.example/i);
  assert.match(readme, /SUPABASE_SERVICE_ROLE_KEY/i);
  assert.match(readme, /signed operator mutation/i);
  assert.match(readme, /draft-operator/i);
  assert.match(readme, /VITE_SA_EXPLORER_BASE_URL/i);
  assert.match(
    read("src/assets/docs/module-guide.md"),
    /Choose In Layers/i,
  );
  // The SDK page is the native client reference: the system fee is the only gas
  // limit, final preflight runs the exact signed bytes, and an imported artifact
  // never carries signing keys into the workspace.
  assert.match(sdkDoc, /`SystemFee` is the transaction's only gas limit/);
  assert.match(sdkDoc, /`preflightTransaction` calls `invoketransaction\(base64RawTx\)`/);
  assert.match(sdkDoc, /Broadcast repeats preflight on identical signed bytes/);
  assert.match(sdkDoc, /Import does not grant the workspace access to signing keys/);
  assert.match(sdkDoc, /Public activation is a separate gate/);
});

test("DocsView lazy-loads heavy markdown and diagram dependencies", () => {
  const docsViewSource = read("src/views/DocsView.vue");

  assert.match(docsViewSource, /await import\(["']marked["']\)/);
  assert.match(
    docsViewSource,
    /await import\(["']highlight\.js\/lib\/core["']\)/,
  );
  assert.match(
    docsViewSource,
    /await import\(["']highlight\.js\/lib\/languages\/bash["']\)/,
  );
  assert.match(
    docsViewSource,
    /await import\(["']highlight\.js\/lib\/languages\/javascript["']\)/,
  );
  assert.match(
    docsViewSource,
    /await import\(["']highlight\.js\/lib\/languages\/csharp["']\)/,
  );
  assert.match(docsViewSource, /await import\(["']mermaid["']\)/);
  assert.doesNotMatch(docsViewSource, /await import\(["']highlight\.js["']\)/);
  assert.doesNotMatch(docsViewSource, /import mermaid from ["']mermaid["'];/);
  assert.doesNotMatch(docsViewSource, /sanitizeRenderedHtml\(svg\)/);
});

test("DocsView supports deep-linking to a specific doc entry through the query string", () => {
  const docsViewSource = read("src/views/DocsView.vue");

  assert.match(docsViewSource, /useRoute, useRouter/);
  assert.match(docsViewSource, /route\.query\.doc/);
  assert.match(docsViewSource, /router\.replace/);
  assert.match(docsViewSource, /resolveDocKey/);
});

test("frontend verifier checks the actual built identity dependency boundary", () => {
  const frontendPackage = readFrontendPackage();
  assert.equal(
    frontendPackage.scripts["test:bundle:browser"],
    "node --test tests/deferredIdentityBundle.browser.mjs",
  );
  assert.match(read("../scripts/verify_repo.sh"), /npm run test:bundle:browser/);
});

test("vite config polyfills browser crypto dependencies pulled by web3auth wallet connectors", () => {
  const viteConfigSource = read("vite.config.js");
  const frontendPackage = readFrontendPackage();

  assert.ok(frontendPackage.devDependencies?.["vite-plugin-node-polyfills"]);
  assert.match(
    viteConfigSource,
    /import { nodePolyfills } from ["']vite-plugin-node-polyfills["'];/,
  );
  assert.match(viteConfigSource, /nodePolyfills\(\{/);
  assert.match(viteConfigSource, /include:\s*\[/);
  assert.match(viteConfigSource, /["']crypto["']/);
  assert.match(viteConfigSource, /["']buffer["']/);
  assert.match(viteConfigSource, /["']process["']/);
});

test("frontend pins a non-vulnerable vite release in both manifest and lockfile", () => {
  const frontendPackage = readFrontendPackage();
  const packageLock = JSON.parse(read("package-lock.json"));
  const viteEntry = packageLock.packages?.["node_modules/vite"];

  assert.equal(frontendPackage.devDependencies?.vite, "^6.4.4");
  assert.ok(viteEntry);
  assert.match(viteEntry.version, /^6\.4\.[4-9]|^[7-9]\./);
});

test("vite config aliases vm to a local browser shim instead of bundling vm-browserify", () => {
  const viteConfigSource = read("vite.config.js");

  assert.match(
    viteConfigSource,
    /vm:\s*fileURLToPath\(new URL\(["']\.\/src\/shims\/vm\.js["'], import\.meta\.url\)\)/,
  );
  assert.doesNotMatch(viteConfigSource, /include:\s*\[[^\]]*["']vm["']/);
  assert.match(read("src/shims/vm.js"), /runInThisContext/);
});

test("Neon is a declared server dependency and stays out of browser module imports", () => {
  const packageJson = readFrontendPackage();

  assert.equal(packageJson.dependencies["@cityofzion/neon-core"], undefined);
  assert.equal(packageJson.dependencies["@cityofzion/neon-js"], "5.9.0");
  const lock = JSON.parse(read("package-lock.json"));
  for (const name of ["neon-js", "neon-api", "neon-core"]) {
    const entries = Object.entries(lock.packages).filter(([key]) => key.endsWith(`/@cityofzion/${name}`));
    assert.ok(entries.length > 0, `${name} is locked`);
    for (const [, entry] of entries) {
      assert.equal(entry.version, "5.9.0", `${name} stays on the validated release`);
      assert.equal(Boolean(entry.dev), false, `${name} is a production dependency`);
    }
  }
  for (const relativePath of fs.readdirSync(path.join(frontendRoot, "src"), { recursive: true })) {
    if (!/\.(?:js|mjs|ts|vue)$/.test(relativePath)) continue;
    assert.doesNotMatch(read(path.join("src", relativePath)),
      /(?:from\s*|(?:import|require)\s*\(\s*)["']@cityofzion\/neon-(?:js|core)["']/,
      `server-only dependency imported by ${relativePath}`);
  }
});

test("HomeView keeps the first screen focused on SA operation entry", () => {
  const homeViewSource = read("src/views/HomeView.vue");

  assert.match(homeViewSource, /sa-home-focus/);
  assert.match(homeViewSource, /sa-home-step-link/);
  assert.match(homeViewSource, /Deployment reference/);
  assert.match(homeViewSource, /to="\/native" class="btn-primary/);
  assert.doesNotMatch(homeViewSource, /ArchitectureDiagram/);
  assert.doesNotMatch(homeViewSource, /defineAsyncComponent/);
});
