import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import path from 'node:path';

import { MORPHEUS_PUBLIC_REGISTRY } from '../src/config/generatedMorpheusRegistry.js';

// External service addresses belong to the registry, not the SmartAccount release surface.
const frontendRoot = path.resolve(import.meta.dirname, '..');
const DOCUMENTS = [
  path.join(frontendRoot, '..', 'docs', 'engineering', 'MORPHEUS-REGISTRY.md'),
];

const TABLE_ROWS = {
  'Morpheus Oracle': 'morpheusOracle',
  'Morpheus DataFeed': 'morpheusDatafeed',
  'Oracle callback consumer': 'oracleCallbackConsumer',
  NeoDIDRegistry: 'morpheusNeoDid',
};

const HASH = /`(0x[0-9a-fA-F]{40})`/;

function anchorSection(markdown, file) {
  const start = markdown.indexOf('## Canonical Morpheus Network Anchors');
  assert.notEqual(start, -1, `${file} has no Canonical Morpheus Network Anchors section`);
  const rest = markdown.slice(start + 1);
  const end = rest.search(/\n#/);
  return end === -1 ? rest : rest.slice(0, end);
}

function literal(value) {
  return value.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}

function relative(file) {
  return path.relative(path.join(frontendRoot, '..'), file);
}

for (const file of DOCUMENTS) {
  const markdown = fs.readFileSync(file, 'utf8');
  const name = relative(file);

  test(`${name} anchor table matches the generated Morpheus registry`, () => {
    const rows = anchorSection(markdown, name)
      .split('\n')
      .filter((line) => line.startsWith('| ') && !line.startsWith('| Item') && !line.startsWith('| ---'))
      .map((line) => line.split('|').slice(1, -1).map((cell) => cell.trim()));
    const checked = new Set();
    for (const [label, mainnetCell, testnetCell] of rows) {
      const key = TABLE_ROWS[label];
      if (!key) {
        assert.ok(!HASH.test(mainnetCell) && !HASH.test(testnetCell), `${name}: add the row "${label}" to TABLE_ROWS`);
        continue;
      }
      checked.add(label);
      for (const [network, cell] of [['mainnet', mainnetCell], ['testnet', testnetCell]]) {
        const canonical = MORPHEUS_PUBLIC_REGISTRY[network].contracts[key];
        const stated = cell.match(HASH)?.[1];
        if (canonical) {
          assert.equal(stated?.toLowerCase(), canonical.toLowerCase(), `${name}: ${label} (${network})`);
        } else {
          assert.equal(stated, undefined, `${name}: ${label} (${network}) is unpublished in the registry`);
        }
      }
    }
    assert.deepEqual([...checked].sort(), Object.keys(TABLE_ROWS).sort(), `${name}: anchor rows`);
  });

  test(`${name} domain rules and status notes match the generated Morpheus registry`, () => {
    const { mainnet, testnet } = MORPHEUS_PUBLIC_REGISTRY;
    const section = anchorSection(markdown, name);
    assert.match(section, new RegExp(`- Mainnet NeoDID domain: \`${literal(mainnet.domains.neodid)}\``));
    assert.match(section, /- Testnet currently has no shared NeoDID NNS alias/);
    assert.equal(testnet.domains.neodid, '');
    assert.match(section, new RegExp(`- Mainnet oracle domain: \`${literal(mainnet.domains.oracle)}\``));
    for (const kind of ['oracle', 'datafeed']) {
      const label = mainnet.morpheus[`${kind}CvmName`];
      const id = mainnet.morpheus[`${kind}CvmId`];
      assert.ok(section.includes(`\`${label}\` (\`${id}\`)`), `${name}: ${kind} CVM anchor`);
    }
    assert.doesNotMatch(section, /smartwallet\.neo|sa\.morpheus\.neo|Verifier|Address Market|Paymaster/i);
  });
}


test('wallet landing pages do not advertise external accounts as a SmartAccount release', () => {
  for (const file of ['../README.md', 'src/assets/docs/repo-readme.md']) {
    const text = fs.readFileSync(path.join(frontendRoot, file), 'utf8');
    assert.match(text, /no public activation claim/i);
    assert.match(text, /protocol\/profile\.json/);
    assert.doesNotMatch(text, /smartwallet\.neo|sa\.morpheus\.neo|SmartAccountV3/i);
  }
});
