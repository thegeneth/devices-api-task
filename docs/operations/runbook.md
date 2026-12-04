# Runbook

Each alert in `deploy/observability/alerts.yml` links to a section here. Commands assume the Compose deployment;
replace `docker compose` with your orchestrator's equivalent.

Useful entry points:

- Grafana dashboard **Devices API** (http://localhost:3000): traffic, latency and errors per route and replica,
  business metrics, logs and traces side by side.
- Logs exported to Loki carry `trace_id`, so a log line leads to its trace in Tempo and back. Error responses include the same id as `traceId`.
- Health: `/health/live` (process up) and `/health/ready` (database reachable and not shutting down).

## High 5xx rate

Alert: `DevicesApiErrorBudgetFastBurn` (page). More than 1.44% of requests failed with 5xx over both the last
5 minutes and the last hour; at this rate 2% of the monthly error budget is gone in an hour.

1. **Scope it.** Dashboard: which route, which replica? One replica only points to that instance (restart it);
   all replicas point to a shared dependency (database) or a bad deployment.
2. **Find the cause.** In Loki: `{service_name="devices-api"} | severity_text="Error"`. Open the trace of a failing
   request in Tempo to see whether the time or the exception is in the database span.
3. **Database?** `docker compose exec postgres pg_isready`; check connections
   (`select count(*) from pg_stat_activity where usename='devices_app'`) against the pool size (50 per replica).
4. **Recent deployment?** Roll back to the previous image tag. Migrations are backward compatible (ADR 7), so the
   previous API version runs on the new schema.
5. Write a postmortem if the budget burn was real ([template](postmortem-template.md)).

## High latency

Alert: `DevicesApiHighLatency` (ticket). p95 above 250 ms for 10 minutes.

1. Dashboard: is it one route? Large `page` values on the list endpoint are the known O(offset) path (ADR 10).
2. Traces: compare the HTTP span with its database spans. Database time dominating points to missing indexes,
   bloat or lock waits (`select * from pg_stat_activity where wait_event_type = 'Lock'`).
3. CPU-bound replicas: scale out (`docker compose up -d --scale api=N` with the scale overlay).
4. Check for a burst of 429s: a client may be retrying aggressively.

## API down

Alert: `DevicesApiNoTraffic` (ticket). No request metrics for 10 minutes.

1. Is the API up? `curl -f http://localhost:8080/health/ready`. If not: `docker compose ps`, then
   `docker compose logs api --tail 100`.
2. API up but no metrics: check the collector (`docker compose logs otel-collector`) and that
   `OTEL_EXPORTER_OTLP_ENDPOINT` is set on the API.
3. Startup failing on configuration: the API fails fast with a clear message when the connection string is
   missing, when API-key authentication is enabled without keys, or when OTLP disk retry is enabled.
4. Migrator failed: the API does not start until the migrator succeeds. `docker compose logs migrator`.

## Conflict spike

Alert: `DevicesApiConcurrencyConflictsSpike` (info). More than 5 concurrency conflicts (409 concurrent
modification or 412 stale ETag) per second for 10 minutes.

This is the system working as designed: concurrent writers are rejected instead of overwriting each other.
Investigate only if it is unexpected:

1. Dashboard: which route and which devices? A single hot device usually means a client polling and writing in a
   loop.
2. Clients should re-read the device (new ETag) and retry; tight retry loops without backoff amplify conflicts.
3. Check `devices_rule_violations_total` too: many 409s for in-use devices usually mean a client ignores state.
