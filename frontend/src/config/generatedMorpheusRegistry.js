/* eslint-disable */
// AA projection of neo-os-services/scripts/export-public-network-registry.mjs; excludes retired SmartAccount entries.
// Do not edit manually; run scripts/sync_morpheus_registry.mjs against the reviewed checkout.

export const MORPHEUS_PUBLIC_REGISTRY = {
  "mainnet": {
    "network": "mainnet",
    "rpcUrl": "https://api.n3index.dev/mainnet",
    "networkMagic": 860833102,
    "morpheus": {
      "publicApiUrl": "https://oracle.meshmini.app/mainnet",
      "publicApiUrls": [
        "https://oracle.meshmini.app/mainnet"
      ],
      "runtimeUrl": "https://oracle.meshmini.app/mainnet",
      "runtimeUrls": [
        "https://oracle.meshmini.app/mainnet",
        "https://edge.meshmini.app/mainnet"
      ],
      "edgeUrl": "https://edge.meshmini.app/mainnet",
      "controlPlaneBaseUrl": "https://control.meshmini.app",
      "controlPlaneUrl": "https://control.meshmini.app/mainnet",
      "oracleCvmId": "ddff154546fe22d15b65667156dd4b7c611e6093",
      "oracleCvmName": "oracle-morpheus-neo-r3e",
      "oracleAttestationExplorerUrl": "",
      "datafeedCvmId": "ac5b6886a2832df36e479294206611652400178f",
      "datafeedCvmName": "datafeed-morpheus-neo-r3e",
      "datafeedAttestationExplorerUrl": "",
      "neoDidServiceDid": "did:morpheus:neo_n3:service:neodid"
    },
    "contracts": {
      "morpheusOracle": "0xf54d8584ef82315c1800373272ab08ae0db2d5ef",
      "oracleCallbackConsumer": "0xe1226268f2fe08bea67fb29e1c8fda0d7c8e9844",
      "morpheusDatafeed": "0x03013f49c42a14546c8bbe58f9d434c3517fccab",
      "morpheusNeoDid": "0xb81f31ea81e279793b30411b82c2e82078b63105"
    },
    "domains": {
      "oracle": "oracle.morpheus.neo",
      "callbackConsumer": "callback.morpheus.neo",
      "datafeed": "pricefeed.morpheus.neo",
      "neodid": "neodid.morpheus.neo"
    }
  },
  "testnet": {
    "network": "testnet",
    "rpcUrl": "https://api.n3index.dev/testnet",
    "networkMagic": 894710606,
    "morpheus": {
      "publicApiUrl": "https://oracle.meshmini.app/testnet",
      "publicApiUrls": [
        "https://oracle.meshmini.app/testnet"
      ],
      "runtimeUrl": "https://oracle.meshmini.app/testnet",
      "runtimeUrls": [
        "https://oracle.meshmini.app/testnet",
        "https://edge.meshmini.app/testnet"
      ],
      "edgeUrl": "https://edge.meshmini.app/testnet",
      "controlPlaneBaseUrl": "https://control.meshmini.app",
      "controlPlaneUrl": "https://control.meshmini.app/testnet",
      "oracleCvmId": "ddff154546fe22d15b65667156dd4b7c611e6093",
      "oracleCvmName": "oracle-morpheus-neo-r3e",
      "oracleAttestationExplorerUrl": "",
      "datafeedCvmId": "ac5b6886a2832df36e479294206611652400178f",
      "datafeedCvmName": "datafeed-morpheus-neo-r3e",
      "datafeedAttestationExplorerUrl": "",
      "neoDidServiceDid": "did:morpheus:neo_n3:service:neodid"
    },
    "contracts": {
      "morpheusOracle": "0xf54d8584ef82315c1800373272ab08ae0db2d5ef",
      "oracleCallbackConsumer": "0x0ac1fa9cdcb66c1672f0642f62d767902f460f2b",
      "morpheusDatafeed": "0x9bea75cf702f6afc09125aa6d22f082bfd2ee064",
      "morpheusNeoDid": ""
    },
    "domains": {
      "oracle": "",
      "callbackConsumer": "",
      "datafeed": "",
      "neodid": ""
    }
  }
};
