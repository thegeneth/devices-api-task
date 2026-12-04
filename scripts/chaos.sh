#!/usr/bin/env bash
# Resilience drill: run the load test while API replicas are stopped and killed.
# Requires the scale overlay with rate limiting disabled:
#   RATE_LIMIT_PERMITS=0 docker compose -f docker-compose.yml -f docker-compose.scale.yml up -d --build
set -euo pipefail
cd "$(dirname "$0")/.."

trap 'docker start devices-api-1 devices-api-2 >/dev/null 2>&1 || true' EXIT

DURATION="${DURATION:-60s}" RATE="${RATE:-150}" bash scripts/k6.sh load.js --summary-trend-stats "avg,p(95),p(99),max" &
k6_pid=$!

sleep 15
echo ">>> graceful stop of api-1 (SIGTERM, drains in-flight requests)"
docker stop devices-api-1 >/dev/null
sleep 10
echo ">>> hard kill of api-2 (SIGKILL, in-flight requests are lost)"
docker kill devices-api-2 >/dev/null
sleep 10
echo ">>> restarting both replicas"
docker start devices-api-1 devices-api-2 >/dev/null

wait "$k6_pid"
