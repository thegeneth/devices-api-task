#!/usr/bin/env bash
# Local security scan of the running stack. Every tool runs in a container.
#   docker compose -f docker-compose.yml -f docker-compose.scale.yml up -d --build   (RATE_LIMIT_PERMITS=0)
#   scripts/security-scan.sh
# Reports go to artifacts/security/. Exit code is non-zero if any scanner reports a blocking finding.
set -uo pipefail
cd "$(dirname "$0")/.."

out="$PWD/artifacts/security"
mkdir -p "$out" && chmod 777 "$out"
target="${BASE_URL:-}"
if [[ -z "$target" ]]; then
  if docker ps --filter "label=com.docker.compose.project=devices" --filter "label=com.docker.compose.service=gateway" --filter "status=running" -q | grep -q .; then
    target=http://gateway:8080
  else
    target=http://api:8080
  fi
fi
status=0

echo "== Secrets (gitleaks: history and working tree)"
docker run --rm -v "$PWD:/repo" zricethezav/gitleaks:v8.28.0 git /repo --no-banner --redact || status=1
docker run --rm -v "$PWD:/repo" zricethezav/gitleaks:v8.28.0 dir /repo --no-banner --redact || status=1

echo "== Images and configuration (Trivy)"
for image in devices-api:local devices-api-migrator:local; do
  docker run --rm -v /var/run/docker.sock:/var/run/docker.sock -v trivy-cache:/root/.cache \
    aquasec/trivy:0.65.0 image --quiet --severity HIGH,CRITICAL --ignore-unfixed --exit-code 1 "$image" || status=1
done
docker run --rm -v "$PWD:/repo" -v trivy-cache:/root/.cache \
  aquasec/trivy:0.65.0 config --quiet --severity MEDIUM,HIGH,CRITICAL --exit-code 1 /repo || status=1

echo "== API contract fuzzing (Schemathesis) against $target"
docker run --rm --network devices_default -v "$out:/out" schemathesis/schemathesis:stable \
  run "$target/openapi/v1.json" --checks not_a_server_error,response_schema_conformance,content_type_conformance \
  --max-examples 100 --workers 4 --report junit --report-dir /out || status=1

echo "== DAST (OWASP ZAP API scan) against $target"
docker run --rm --network devices_default -v "$out:/zap/wrk:rw" ghcr.io/zaproxy/zaproxy:stable \
  zap-api-scan.py -t "$target/openapi/v1.json" -f openapi -r zap.html -J zap.json -I || status=1

echo "Reports: $out"
exit $status
