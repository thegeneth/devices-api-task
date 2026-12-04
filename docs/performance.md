# Performance and resilience

All scenarios are [k6](https://k6.io) scripts in `tests/load`, run from a container on the Compose
network with `scripts/k6.sh` (no local install). Rate limiting is disabled for these runs
(`RATE_LIMIT_PERMITS=0`), otherwise a single load generator IP is throttled by design.

> **Environment.** One developer workstation, Docker Engine in WSL2, everything on the same host: 3 API
> replicas behind nginx, PostgreSQL 17, the k6 generator, and (for the load run) the observability stack.
> Absolute numbers are indicative only; what matters is that budgets are met with large margins and that
> correctness holds under contention and failures.

```bash
docker compose -f docker-compose.yml -f docker-compose.scale.yml up -d --build
scripts/k6.sh smoke.js
RATE=300 DURATION=1m scripts/k6.sh load.js
DURATION=30s scripts/k6.sh consistency.js
scripts/chaos.sh
```

## Results (2026-12-04)

### Smoke

5 virtual users for 15 s creating, reading, listing and patching devices, with checks on status codes and bodies.
**100% of checks passed**, p95 13.5 ms.

### Load: mixed workload at a constant arrival rate

300 requests/s for 1 minute (18,500 requests): list with filters, get by id, create, patch.

| Route | p95 | Budget (threshold) |
|-------|-----|--------------------|
| `GET /devices/{id}` | 2.0 ms | < 100 ms |
| `GET /devices?filter` | 3.3 ms | < 150 ms |
| `PATCH /devices/{id}` | 5.1 ms | < 200 ms |
| `POST /devices` | 6.5 ms | < 200 ms |
| All requests | p95 4.9 ms, p99 6.8 ms | |

**0 failed requests** (budget: < 1%).

### Consistency under contention

50 virtual users fight over a handful of devices for 30 s, each acting on what it just read and sending
`If-Match`. A rename or delete of a device that was seen `in-use` must never succeed, and no request may
return 5xx.

**95,523 requests (~3,170 requests/s), 0 rule violations, 0 server errors.** Losers of a race get 412 (stale ETag)
or 409 (domain rule), which is the intended behaviour.

### Resilience drill (`scripts/chaos.sh`)

Load at 150 requests/s for 60 s while one replica is stopped gracefully (SIGTERM) and another is killed
(SIGKILL), then both are restarted.

**1 failed request out of 8,001** (a `GET` that was in flight on the killed replica). The graceful stop
lost nothing: the readiness probe turns unhealthy on shutdown, in-flight requests drain, and nginx retries
idempotent requests on another replica (`proxy_next_upstream`). Non-idempotent requests are not retried by the
gateway; clients retry `POST` safely with `Idempotency-Key`.

## Query plan verification (`EXPLAIN ANALYZE`)

Because `brand` uses the non-deterministic ICU collation `case_insensitive` (`und-u-ks-level2`), exact
case-insensitive equality (`WHERE brand = 'apple'`) uses the regular B-tree index `ix_devices_brand` rather than
falling back to a sequential scan (`ILIKE` / `LOWER(brand)`). This is verified automatically against PostgreSQL 17
in `DatabaseTests.Brand_filter_uses_case_insensitive_btree_index` (2,000 rows, `ANALYZE devices`, `EXPLAIN ANALYZE`
asserting `ix_devices_brand` in the execution plan).

## What the observability stack showed

With `docker-compose.observability.yml`, the Grafana dashboard tracks the same runs: request rate and latency
per route and replica, error ratio against the SLO, business metrics (`devices_rule_violations_total`,
`devices_concurrency_conflicts_total`, `devices_idempotent_replays_total`, inventory per state), and database
spans per request in Tempo. During the contention run the `DevicesApiConcurrencyConflictsSpike` alert went to *pending*, as
designed.

## Next steps

- Keyset pagination on `(creation_time, id)` for deep pages (offset pagination is the remaining O(n) path).
- Run the load profile in CI against an ephemeral environment and compare with a stored baseline.
- Distributed rate limiting (Redis or gateway-level) once there is more than one gateway instance.
