# External Morpheus service registry

The SmartAccount frontend imports a generated projection of the upstream `neo-os-services` registry and runtime catalog. It uses these records for independent Morpheus and Neo N3 services, not for native SmartAccount discovery, authorization, or activation. To inspect SmartAccount state, configure and verify a trusted endpoint separately in `/native`.

## Canonical Morpheus Network Anchors

| Item | Mainnet | Testnet |
| --- | --- | --- |
| Morpheus Oracle | `0xf54d8584ef82315c1800373272ab08ae0db2d5ef` | `0xf54d8584ef82315c1800373272ab08ae0db2d5ef` |
| Morpheus DataFeed | `0x03013f49c42a14546c8bbe58f9d434c3517fccab` | `0x9bea75cf702f6afc09125aa6d22f082bfd2ee064` |
| Oracle callback consumer | `0xe1226268f2fe08bea67fb29e1c8fda0d7c8e9844` | `0x0ac1fa9cdcb66c1672f0642f62d767902f460f2b` |
| NeoDIDRegistry | `0xb81f31ea81e279793b30411b82c2e82078b63105` | unpublished in the shared registry |

- Mainnet NeoDID domain: `neodid.morpheus.neo`
- Testnet currently has no shared NeoDID NNS alias.
- Mainnet oracle domain: `oracle.morpheus.neo`

The registry lists Oracle CVM `oracle-morpheus-neo-r3e` (`ddff154546fe22d15b65667156dd4b7c611e6093`) and DataFeed CVM `datafeed-morpheus-neo-r3e` (`ac5b6886a2832df36e479294206611652400178f`). A NeoDID identity or action ticket is not a native SmartAccount recovery credential.

## Sync and migration

Generation omits the retired SmartAccount core, verifier, address-market and paymaster entries from the `contracts` and `domains` maps on all networks in both projections. It also omits the retired standalone sponsorship workflow. The rest of each upstream record is preserved exactly, including non-SmartAccount workflow policies. This changes the generated catalog only; it does not modify upstream services or ship replacement network anchors. The old paymaster endpoint and app ID environment variables are no longer used by this frontend. Oracle deployments use the existing `MORPHEUS_<NETWORK>_ORACLE_CVM_ID` or `MORPHEUS_ORACLE_CVM_ID` override instead.

From the repository root, run `node scripts/sync_morpheus_registry.mjs --check` against a sibling `neo-os-services` checkout (or set `MORPHEUS_ORACLE_ROOT` to a reviewed checkout). The check compares generated file bytes and returns exit 1 on differences without writing. After reviewing a canonical change, run `node scripts/sync_morpheus_registry.mjs` to regenerate; the next check should report that all three files match. The confidential-envelope module remains independently pinned by source hash. An absent upstream checkout fails the sync command and fails the test gate when `NEOOS_REQUIRE_SERVICES_ARTIFACTS=1` is set. The deployment loads the generated files locally and does not contact upstream to assemble them at runtime.
