#!/usr/bin/env bash
# Run the Witness-First formal harness in a container. Default invocation is
# the implementation gate, and fails closed until a reviewed refinement is available.
# To run just the abstract checks: formal/verify-in-docker.sh --model-only
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
IMAGE="${SA_FORMAL_IMAGE:-neo-os-sa-formal:local}"

build_args=()
if [[ -n "${SA_FORMAL_HTTP_PROXY:-}" ]]; then
  build_args+=(--build-arg "HTTP_PROXY=$SA_FORMAL_HTTP_PROXY"
               --build-arg "http_proxy=$SA_FORMAL_HTTP_PROXY")
fi
if [[ -n "${SA_FORMAL_HTTPS_PROXY:-${SA_FORMAL_HTTP_PROXY:-}}" ]]; then
  build_args+=(--build-arg "HTTPS_PROXY=${SA_FORMAL_HTTPS_PROXY:-$SA_FORMAL_HTTP_PROXY}"
               --build-arg "https_proxy=${SA_FORMAL_HTTPS_PROXY:-$SA_FORMAL_HTTP_PROXY}")
fi
if [[ -n "${SA_FORMAL_NO_PROXY:-}" ]]; then
  build_args+=(--build-arg "NO_PROXY=$SA_FORMAL_NO_PROXY"
               --build-arg "no_proxy=$SA_FORMAL_NO_PROXY")
fi

docker build ${build_args[@]+"${build_args[@]}"} -f "$ROOT_DIR/formal/Dockerfile" -t "$IMAGE" "$ROOT_DIR/formal"
docker run --rm --network none -v "$ROOT_DIR:/work" -w /work -e HOME=/tmp "$IMAGE" \
  --output /tmp/sa-formal-docker "$@"
docker run --rm --network none -v "$ROOT_DIR:/work" -w /work -e HOME=/tmp --entrypoint python3 "$IMAGE" \
  -m unittest discover -s formal -p 'test_*.py'
