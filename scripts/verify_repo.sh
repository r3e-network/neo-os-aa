#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT_DIR"

# Consolidated local+CI validation entrypoint for SmartAccount Witness-First.
verification_profile=native
run_contracts=1
run_frontend=1
run_sdk=1
run_formal=0
skip_e2e=0
not_run=()

usage() {
  cat <<'EOF'
Usage: scripts/verify_repo.sh [--profile native] [--contracts-only|--frontend-only|--sdk-only] [--skip-e2e] [--formal]

Validates the SmartAccount Witness-First repository lanes:
  - Script hygiene and profile gates (`repo_hygiene`, `implementation_profiles`, `source_map_js_pin`, `verify_repo`)
  - protocol normative checks (`verify_protocol.py`, requirement IDs, ABI/manifest pin, purity, line budget)
  - Layer-1 C# build & full .NET unit/VM suite (`SmartAccount.sln` / `SmartAccount.Tests.csproj`)
  - JavaScript SDK build, unit tests (ECDSA + ML-DSA-65 + SLH-DSA-SHA2-128s), TypeScript checks, tarball consumer test & prod audit
  - Frontend docs-sync check, localchain native RPC transport tests, frontend unit tests, audit allowlist, Vite build & Playwright suites
  - Optional `--formal`: SmartAccount, post-quantum and session model checks with coqc and coqchk, plus verifier tests
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --profile)
      if [[ $# -lt 2 || -z "${2:-}" ]]; then
        echo "--profile requires a value (native)" >&2
        exit 1
      fi
      if [[ "$2" != "native" ]]; then
        echo "Unsupported verification profile: $2 (only 'native' is supported)" >&2
        exit 1
      fi
      verification_profile="$2"
      shift 2 ;;
    --profile=*)
      value="${1#--profile=}"
      if [[ "$value" != "native" ]]; then
        echo "Unsupported verification profile: $value (only 'native' is supported)" >&2
        exit 1
      fi
      verification_profile="$value"
      shift ;;
    --neoexpress)
      echo "--neoexpress is retired and no longer supported" >&2
      exit 1 ;;
    --contracts-only)
      run_contracts=1; run_frontend=0; run_sdk=0; shift ;;
    --frontend-only)
      run_contracts=0; run_frontend=1; run_sdk=0; shift ;;
    --sdk-only)
      run_contracts=0; run_frontend=0; run_sdk=1; shift ;;
    --skip-e2e)
      skip_e2e=1; shift ;;
    --formal)
      run_formal=1; shift ;;
    -h|--help)
      usage; exit 0 ;;
    *)
      echo "Unknown argument: $1" >&2
      usage >&2
      exit 1 ;;
  esac
done

python_cmd=()
addr_export="${TMPDIR:-/tmp}/sa-native-addresses-$$.json"
trap 'rm -f "$addr_export"' EXIT

if [[ $run_contracts -eq 1 || $run_formal -eq 1 ]]; then
  for candidate in python3 python; do
    if command -v "$candidate" >/dev/null 2>&1 && "$candidate" --version >/dev/null 2>&1; then
      python_cmd=("$candidate"); break
    fi
  done
  if [[ ${#python_cmd[@]} -eq 0 ]]; then
    echo "python3 or python not found" >&2
    exit 2
  fi
fi

if [[ $run_contracts -eq 1 ]]; then
  NATIVE_CORE_SOURCE="${NEOOS_NATIVE_CORE_SOURCE:-$ROOT_DIR/../neo-native-core}"
  if [[ ! -f "$NATIVE_CORE_SOURCE/src/Neo/Neo.csproj" ]]; then
    echo "required pinned core checkout missing: $NATIVE_CORE_SOURCE" >&2
    exit 2
  fi

  echo "=== Script Hygiene & Profile Gates ==="
  node --test scripts/repo_hygiene.test.mjs scripts/implementation_profiles.test.mjs scripts/source_map_js_pin.test.mjs scripts/verify_repo.test.mjs

  echo "=== Protocol & Native Gates ==="
  "${python_cmd[@]}" protocol/verify_protocol.py
  "${python_cmd[@]}" -m unittest protocol.test_nep_publication
  "${python_cmd[@]}" scripts/check_native_smartaccount_abi.py
  "${python_cmd[@]}" scripts/check_requirement_ids.py
  "${python_cmd[@]}" scripts/native_purity.py
  "${python_cmd[@]}" scripts/native_source_budget.py
  "${python_cmd[@]}" scripts/build_materials.py --check
  "${python_cmd[@]}" -m unittest scripts/test_native_smartaccount_abi.py scripts/test_native_purity.py scripts/test_native_source_budget.py

  echo "=== Native .NET Build & Tests ==="
  dotnet build SmartAccount.sln -c Release -p:CandidateCoreRoot="$NATIVE_CORE_SOURCE" --nologo
  EXPORT_SMARTACCOUNT_ADDRESSES_PATH="$addr_export" dotnet test tests/SmartAccount.Native.Tests/SmartAccount.Tests.csproj -c Release -p:CandidateCoreRoot="$NATIVE_CORE_SOURCE" --no-build --nologo
fi

if [[ $run_formal -eq 1 ]]; then
  echo "=== Formal Coq Model Gates ==="
  if ! command -v coqc >/dev/null 2>&1; then
    echo "required Coq compiler (coqc) missing for --formal" >&2
    exit 2
  fi
  "${python_cmd[@]}" -m unittest discover -s formal -p 'test_*.py'
  "${python_cmd[@]}" formal/verify.py --model-only
elif [[ $run_contracts -eq 1 ]]; then
  echo "formal gate: NOT RUN"
  not_run+=(formal)
fi

if [[ $run_sdk -eq 1 ]]; then
  echo "=== JavaScript SDK Gates ==="
  if [[ ! -f "sdk/js/tests/native-smartaccount.unit.test.js" ]]; then
    echo "native SDK compatibility tests are missing: sdk/js/tests/native-smartaccount.unit.test.js" >&2
    exit 2
  fi
  if [[ $run_contracts -eq 1 ]]; then
    node scripts/check_native_receiving_addresses.cjs "$addr_export"
  fi
  node --test scripts/witness_encoding.test.mjs
  node --test tests/localchain/validator-agreement.test.cjs tests/localchain/registration-result.test.cjs
  pushd sdk/js >/dev/null
  npm run build
  npm test
  npm run types:check
  npm run test:package
  npm run audit:prod
  popd >/dev/null
fi

if [[ $run_frontend -eq 1 ]]; then
  echo "=== Frontend & Localchain Gates ==="
  node scripts/sync-frontend-docs.mjs --check
  node --test tests/localchain/native-rpc-transport.test.mjs
  pushd frontend >/dev/null
  npm test
  npm run audit:prod
  npm run audit:all
  npm run build
  if [[ $skip_e2e -eq 0 ]]; then
    npm run test:docs-security:browser
    npm run test:bundle:browser
    npm run test:native:browser
    npm run test:e2e:browser:built
  fi
  popd >/dev/null
fi

if [[ ${#not_run[@]} -gt 0 ]]; then
  joined="$(IFS=,; echo "${not_run[*]}")"
  if [[ "${NEOOS_REQUIRE_COMPLETE:-0}" == "1" ]]; then
    echo "required complete gate unavailable: ${not_run[*]}" >&2
    exit 2
  fi
  echo "status=PARTIAL; notRun=${joined}."
else
  echo "status=PASS"
fi
