#!/usr/bin/env bash
# Runs a k6 scenario from tests/load inside Docker, on the Compose network.
#   scripts/k6.sh smoke.js | load.js | consistency.js  [extra k6 args...]
# Targets the gateway when the scale overlay is running, otherwise the single API container.
set -euo pipefail
cd "$(dirname "$0")/.."

script="$1"; shift
target="${BASE_URL:-}"
if [[ -z "$target" ]]; then
  if docker ps --filter "label=com.docker.compose.project=devices" --filter "label=com.docker.compose.service=gateway" --filter "status=running" -q | grep -q .; then
    target=http://gateway:8080
  else
    target=http://api:8080
  fi
fi

docker run --rm -i --network devices_default \
  -v "$PWD/tests/load:/scripts:ro" \
  -e BASE_URL="$target" -e RATE -e DURATION -e VUS \
  grafana/k6:1.3.0 run --quiet "$@" "/scripts/$script"
