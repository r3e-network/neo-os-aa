import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const repoRoot = path.resolve(fileURLToPath(new URL('..', import.meta.url)));
const profileDirectory = 'contracts/native';

function readProfile() {
  const profilePath = path.join(repoRoot, profileDirectory, 'profile.json');
  assert.ok(fs.existsSync(profilePath), `missing implementation profile: ${profilePath}`);
  return {
    path: profilePath,
    data: JSON.parse(fs.readFileSync(profilePath, 'utf8')),
  };
}

function assertLocalPaths(profile, field) {
  for (const relativePath of profile.data[field] ?? []) {
    assert.equal(typeof relativePath, 'string', `${field} entries must be strings`);
    assert.ok(!path.isAbsolute(relativePath), `${field} must use repository-relative paths: ${relativePath}`);
    const resolved = path.join(repoRoot, relativePath);
    assert.ok(fs.existsSync(resolved), `${profile.path} points at a missing ${field} path: ${relativePath}`);
  }
}

test('the native candidate tracks the Witness-First specification and closed ABI', () => {
  const native = readProfile().data;

  assert.equal(native.id, 'native-smart-account');
  assert.equal(native.verification.profile, 'native');
  assert.equal(native.status, 'draft-unactivated');
  assert.equal(native.protocolVersion, 1);
  assert.equal(native.abiVersion, 1);
  assert.equal(native.recordSchemaVersion, 1);
  assert.equal(
    native.profileDigest,
    '66d442ce4b7a4ed554b69515413a15adbdc30da6840215094b4bc864777e36d6',
  );
  assert.equal(native.protocolParameters, 'protocol/profile.json');
  assert.equal(native.normativeSpec, 'protocol/NEO_SmartAccount_Protocol.md');
  assert.equal(native.normativeParameters, 'protocol/profile.json');

  const parameters = JSON.parse(fs.readFileSync(path.join(repoRoot, native.protocolParameters), 'utf8'));
  assert.equal(parameters.protocolVersion, 1);
  assert.equal(parameters.recordSchemaVersion, 1);
  assert.equal(parameters.preferredPqcSchemeId, 4);
  assert.equal(native.targetGeneration.preferredPqcSchemeId, parameters.preferredPqcSchemeId);

  const abi = JSON.parse(fs.readFileSync(path.join(repoRoot, 'protocol/smartaccount-native.abi.json'), 'utf8'));
  assert.equal(abi.name, 'SmartAccount');
  assert.equal(abi.abiVersion, 1);
  assert.equal(abi.methods.length, 23);
  assert.equal(abi.events.length, 13);
  assert.equal(abi.profileParameterDigest, native.profileDigest);
});

test('every root, entrypoint and artifact root the native profile names exists', () => {
  const profile = readProfile();
  for (const field of ['canonicalSourceRoots', 'excludedSourceRoots', 'compatibilityPaths', 'entrypoints', 'artifactRoots']) {
    assertLocalPaths(profile, field);
  }
});

test('the native profile covers canonical source roots and excludes only non-contract client roots', () => {
  const native = readProfile().data;

  for (const requiredRoot of [
    'protocol',
    'contracts/native',
    'frontend/src/features/native',
    'sdk/js/src/native',
    'shared/nativeSmartAccount.mjs',
    'shared/nativeDiscovery.mjs',
    'shared/nativeManifest.mjs',
    'shared/pqKeystore.mjs',
  ]) {
    assert.ok(native.canonicalSourceRoots.includes(requiredRoot), `canonicalSourceRoots missing ${requiredRoot}`);
  }

  for (const excluded of native.excludedSourceRoots) {
    assert.ok(
      !excluded.startsWith('contracts/'),
      `native profile excludes a contract source root: ${excluded}`,
    );
    assert.doesNotMatch(excluded, /contracts\/native|native-profile/i, `native profile excludes a native root: ${excluded}`);
  }
});

test('the native build and test entrypoints are native-only for SmartAccount', () => {
  const native = readProfile().data;
  const solution = fs.readFileSync(path.join(repoRoot, 'SmartAccount.sln'), 'utf8').replace(/\r\n?/g, '\n');

  for (const project of [
    'contracts\\native\\Neo.csproj',
    'tests\\SmartAccount.Native.Tests\\SmartAccount.Tests.csproj',
  ]) {
    assert.ok(solution.includes(project), `SmartAccount.sln does not include ${project}`);
  }
  for (const retired of [
    'contracts\\custom\\',
    'SmartAccount.Contracts.Tests',
    'GovernanceModule',
    'RecoveryModule',
    'ThresholdPolicyModule',
    'SigningModule',
    'HookOrchestratorModule',
  ]) {
    assert.ok(!solution.includes(retired), `SmartAccount.sln still references retired v5 project ${retired}`);
  }

  for (const entrypoint of ['SmartAccount.sln', 'tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj']) {
    assert.ok(native.entrypoints.includes(entrypoint), `the native profile does not name ${entrypoint}`);
  }
});

test('the native profile keeps its 8 open gates and unverified status aligned with the ledger', () => {
  const native = readProfile().data;

  assert.ok(native.externalBoundaries.length >= 2, 'native external boundary must be documented');
  assert.match(native.externalBoundaries.join('\n'), /contracts\/native\//);
  assert.equal(native.implementationVerified, false);

  const ids = native.openGates.map((gate) => gate.id);
  for (const required of ['CURRENT-PROFILE-ARTIFACT-READBACK', 'EXTERNAL-PROTOCOL-ACCEPTANCE', 'PUBLIC-HARDFORK-ACTIVATION']) {
    assert.ok(ids.includes(required), `the native profile dropped open gate ${required}`);
  }
  assert.equal(native.openGates.length, 8, 'the native profile names eight open gates');
  assert.equal(new Set(ids).size, ids.length, 'open gate ids are unique');
  for (const gate of native.openGates) {
    assert.deepEqual(Object.keys(gate).sort(), ['evidence', 'id', 'owner'], `${gate.id}: an open gate is id, owner and evidence`);
    assert.ok(['repo', 'external'].includes(gate.owner), `${gate.id}: owner must be repo or external`);
    assert.ok(gate.evidence.trim().length > 0, `${gate.id}: missing the evidence that would close it`);
  }

  const ledger = JSON.parse(fs.readFileSync(path.join(repoRoot, 'docs/SA-NATIVE-OPEN-BOUNDARIES.json'), 'utf8'));
  assert.equal(ledger.schema, 'aa-native-formal-open-boundaries/v2');
  assert.equal(ledger.status, 'OPEN_BOUNDARIES_RETAINED');
  assert.equal(ledger.implementationVerified, false);
  assert.equal(ledger.protocolVersion, native.protocolVersion);
  assert.equal(ledger.abiVersion, native.abiVersion);
  assert.equal(ledger.recordSchemaVersion, native.recordSchemaVersion);
  assert.equal(ledger.profileDigest, native.profileDigest);
  assert.deepEqual(
    ledger.boundaries.map(({ id, owner, evidence }) => ({ id, owner, evidence })),
    native.openGates,
    'the open-boundaries ledger and the native profile must name the same gates with the same owner and evidence',
  );
  assert.deepEqual(ledger.boundaries.map((boundary) => boundary.status), native.openGates.map(() => 'OPEN'));
});

test('the native implementation README entrypoint stays discoverable', () => {
  const directory = path.join(repoRoot, profileDirectory);
  const readme = fs.readFileSync(path.join(directory, 'README.md'), 'utf8');
  const profile = JSON.parse(fs.readFileSync(path.join(directory, 'profile.json'), 'utf8'));
  assert.match(readme, /profile\.json/);
  assert.match(readme, new RegExp(profile.verification.profile));
});
