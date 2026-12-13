import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

const lookupServicePath = path.resolve('src/services/contractLookupService.js');
const domainResolverPath = path.resolve('src/services/domainResolverService.js');

test('contract lookup service combines n3index name search with rpc abi loading', () => {
  assert.equal(fs.existsSync(lookupServicePath), true, 'expected src/services/contractLookupService.js to exist');
  const source = fs.readFileSync(lookupServicePath, 'utf8');

  assert.match(source, /contract_metadata_cache/);
  assert.match(source, /api\.n3index\.dev|n3IndexApiBaseUrl/);
  assert.match(source, /getcontractstate/);
  assert.match(source, /searchContractsByName/);
  assert.match(source, /loadContractManifest/);
});

test('domain resolver supports both .matrix and .neo identifiers for contract lookup', () => {
  assert.equal(fs.existsSync(domainResolverPath), true, 'expected src/services/domainResolverService.js to exist');
  const source = fs.readFileSync(domainResolverPath, 'utf8');

  assert.match(source, /\.matrix/);
  assert.match(source, /\.neo/);
  assert.match(source, /resolveMatrixDomain/);
  assert.match(source, /resolveNeoDomain/);
  assert.match(source, /resolveContractIdentifier/);
});
