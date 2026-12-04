# Devices API

A REST API to persist and manage **device** resources, built with **.NET 9 / C# 13**, ASP.NET Core minimal APIs,
EF Core 9 and PostgreSQL 17.

Beyond the required operations it is built to run in production: domain rules enforced in the aggregate *and* the
database, optimistic concurrency with ETags, idempotent creates, least-privilege database access, stateless
replicas behind a load balancer, OpenTelemetry with a Grafana stack, and a documented security assessment.

**Published documentation:** [thegeneth.github.io/devices-api-task](https://thegeneth.github.io/devices-api-task/) ·
**Interactive API reference:** [Scalar UI](https://thegeneth.github.io/devices-api-task/reference/)

- [Quick start](#quick-start)
- [Using the API](#using-the-api)
- [Domain rules](#domain-rules)
- [Architecture](#architecture)
- [Testing](#testing)
- [Running at scale and observability](#running-at-scale-and-observability)
- [Configuration](#configuration)
- [Documentation](#documentation)
- [Future improvements](#future-improvements)

## Quick start

Requirements: Docker with Compose v2.

```bash
docker compose up --build
```

| URL | What |
|-----|------|
| http://localhost:8080/scalar/v1 | Interactive API reference |
| http://localhost:8080/openapi/v1.json | OpenAPI document (also committed: [`docs/openapi.json`](docs/openapi.json)) |
| http://localhost:8080/health/ready | Readiness (database reachable) · `/health/live` for liveness |

Compose starts PostgreSQL, runs the **migrator** (applies the schema as the owner role, then exits) and starts the
API, which connects with a role that can only read and write rows. Ports are bound to `127.0.0.1`.
Stop with `docker compose down` (`-v` also deletes the database volume). Development passwords can be overridden
in a `.env` file (see [`.env.example`](.env.example)).

### Without Docker for the API

Requirements: .NET 9 SDK and PostgreSQL (with ICU, as in the official images and installers).

```bash
docker compose up -d postgres migrator     # or use your own server, see below
dotnet run --project src/DevicesApi        # http://localhost:8080, Development environment
```

`appsettings.Development.json` points to `localhost:5432` as `devices_owner` and applies migrations at startup.
Override with `ConnectionStrings__DevicesDb`.

## Using the API

Base path `/api/v1/devices`. Errors are [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) problem details with a
`traceId` (the W3C trace id of the request).

| Method | Path | Description | Success | Errors |
|--------|------|-------------|---------|--------|
| `POST` | `/api/v1/devices` | Create (optional `Idempotency-Key`) | `201` + `Location`, `ETag` | `400` `413` `415` `422` |
| `GET` | `/api/v1/devices` | List, filter by `brand` and/or `state`, paged | `200` | `400` |
| `GET` | `/api/v1/devices/{id}` | Fetch one (`If-None-Match` supported) | `200` / `304` | `404` |
| `PUT` | `/api/v1/devices/{id}` | Full update: `name`, `brand`, `state` required | `200` + `ETag` | `400` `404` `409` `412` `413` `415` `428` |
| `PATCH` | `/api/v1/devices/{id}` | Partial update: only fields sent change | `200` + `ETag` | `400` `404` `409` `412` `413` `415` `428` |
| `DELETE` | `/api/v1/devices/{id}` | Delete | `204` | `400` `404` `409` `412` `428` |
| `GET` | `/api/v1/devices/{id}/history` | State transitions of a device | `200` | `404` |

Every route can also return `429` (rate limit, with `Retry-After`) and, when API keys are enabled, `401`.

```bash
# Create (the key makes retries safe: same key + same body = same response, no duplicate)
curl -i -X POST localhost:8080/api/v1/devices \
  -H 'Content-Type: application/json' -H 'Idempotency-Key: 7d0c6c1e-create-1' \
  -d '{"name":"iPhone 16","brand":"Apple"}'

# Fetch by brand (case-insensitive) and state; paging with page/pageSize (max 100)
curl 'localhost:8080/api/v1/devices?brand=apple&state=available&page=1&pageSize=20'

# Mark it in use, only if nobody changed it since we read it
curl -i -X PATCH localhost:8080/api/v1/devices/{id} \
  -H 'Content-Type: application/json' -H 'If-Match: "<etag from the previous response>"' \
  -d '{"state":"in-use"}'

# Renaming it now is rejected: 409 with "rule": "name-locked-while-in-use"
curl -i -X PATCH localhost:8080/api/v1/devices/{id} -H 'Content-Type: application/json' -d '{"name":"x"}'
```

More examples: [`src/DevicesApi/DevicesApi.http`](src/DevicesApi/DevicesApi.http).

### Representation

```json
{
  "id": "01939a3c-7a4e-7b8a-9a51-2f0b6f0c1a2b",
  "name": "iPhone 16",
  "brand": "Apple",
  "state": "in-use",
  "creationTime": "2026-12-04T13:35:02.206478+00:00",
  "updatedAt": "2026-12-04T13:40:11.903114+00:00"
}
```

- `state` is `available`, `in-use` or `inactive` (exact strings; numbers and other spellings are rejected).
  Optional on create, defaults to `available`.
- `id`, `creationTime` and `updatedAt` are set by the server. So that a client can send back what it read,
  `PUT`/`PATCH` accept `id` and `creationTime` if unchanged (a different value is `400`) and ignore `updatedAt`.
  Unknown JSON members are rejected.
- Lists return `{ "items": [...], "page", "pageSize", "totalCount", "totalPages" }`, newest first.

## Domain rules

| Rule | Enforced by | Result |
|------|-------------|--------|
| Creation time cannot be updated | Domain (no setter), EF Core (throws on change), database trigger (even raw SQL) | `400` if a different value is sent |
| Name and brand cannot be updated while the device is in use | `Device.Update` | `409`, `rule: name-locked-while-in-use` / `brand-locked-while-in-use` |
| In-use devices cannot be deleted | `Device.EnsureCanBeDeleted` | `409`, `rule: delete-blocked-while-in-use` |
| Concurrent writes cannot overwrite each other | `xmin` row version, `If-Match` | `409` / `412` |

Interpretation choices, since the specification leaves them open:

- The in-use rule is checked against the state **before** the request: one request cannot release a device and
  rename it. Release it first (`PATCH {"state":"available"}`), then rename it.
- Sending the *current* name or brand of an in-use device is not a change, so a client can `PUT` back what it read
  while only changing the state.
- Moving a device *into* `in-use` and renaming it in the same request is allowed (it was not in use yet).

Reasoning: [ADR 3](docs/adr/0003-domain-rules-in-aggregate-and-database.md).

## Architecture

One deployable with four layers; dependencies point inwards and are enforced by architecture tests.

```
src/DevicesApi/
├── Domain/           Device aggregate, states, rules, domain exceptions (no framework dependencies)
├── Application/      DeviceService (use cases), contracts, validators, repository/idempotency abstractions
├── Infrastructure/   EF Core DbContext and mappings, repository, idempotency store, migrations
├── Api/              Endpoints, ETags, error handling, OpenAPI, traffic management, security, telemetry
└── Program.cs        Composition root
tests/
├── DevicesApi.UnitTests/         Domain, service, validators, architecture rules
├── DevicesApi.IntegrationTests/  Full HTTP pipeline against real PostgreSQL
└── load/                         k6 scenarios (smoke, load, consistency)
deploy/                           PostgreSQL roles, nginx, observability configuration
docs/                             Architecture, ADRs, operations, security, performance
```

Highlights (each has an [ADR](docs/adr/index.md)):

- **PostgreSQL** with a case-insensitive ICU collation on `brand` (index-friendly case-insensitive lookups), states
  stored as names with a `CHECK` constraint, UUIDv7 ids, a trigger that protects `creation_time`.
- **Optimistic concurrency** on PostgreSQL's `xmin`, exposed as `ETag` / `If-Match` / `If-None-Match`.
- **Idempotent creates**: `Idempotency-Key` stored in the same transaction as the device; concurrent duplicates
  wait and replay, a different body with the same key is `422`.
- **State history**: every transition is written to `device_state_history` in the same transaction.
- **Migrations** shipped as an EF Core bundle in a separate image; the API role has no DDL rights. All migrations
  are reversible and tested up and down.
- **Strict contract**: FluentValidation, strict JSON, generated OpenAPI kept in sync by a snapshot test.

More: [docs/architecture.md](docs/architecture.md).

## Testing

```bash
dotnet test
```

- **Unit tests** (105): domain rules, state parsing, service orchestration, validators, error handling, observability sampler, shutdown probe, architecture rules.
- **Integration tests** (129): the real application over HTTP against PostgreSQL: every endpoint and error
  contract, conditional requests (including parallel PATCH-vs-PATCH races), idempotency under 50 concurrent duplicates
  (plus expiration, background cleanup, rollback, rolling-upgrade replay and per-client isolation), database guards
  with raw SQL (including `EXPLAIN ANALYZE` index verification), migrations rolled back and re-applied, security
  headers and API keys, rate limiting (with health probes exempt), forwarded headers, timeouts and limits, the OpenAPI
  snapshot.

Integration tests start a disposable `postgres:17-alpine` with [Testcontainers](https://dotnet.testcontainers.org/)
(Docker required). Without Docker, point them to any server; a temporary database is created and dropped:

```bash
DEVICES_TEST_CONNECTION_STRING="Host=localhost;Port=5432;Username=postgres;Password=postgres" dotnet test
```

Coverage (generated code excluded) is **99.9% of lines and 95.6% of branches** (unit and integration combined, Release build):

```bash
dotnet test --configuration Release --settings coverlet.runsettings --collect:"XPlat Code Coverage" --results-directory artifacts/coverage
```

Beyond unit and integration tests:

| What | How | Result |
|------|-----|--------|
| Load | `RATE=300 scripts/k6.sh load.js` | 0 errors, p95 4.9 ms |
| Rules under contention | `scripts/k6.sh consistency.js` | 95,523 requests, 0 rule violations |
| Replica failures | `scripts/chaos.sh` | 1 failed request out of 8,001 |
| Security (ZAP, Schemathesis, Trivy, gitleaks) | `scripts/security-scan.sh` | see [report](docs/security/report.md) |

Details: [docs/performance.md](docs/performance.md). Load tests run from one machine, so start the stack with
`RATE_LIMIT_PERMITS=0` (the limit is per client IP).

## Running at scale and observability

```bash
# 3 API replicas behind nginx (round robin, retries, X-Instance-Id on responses)
docker compose -f docker-compose.yml -f docker-compose.scale.yml up --build

# + OpenTelemetry Collector, Prometheus, Tempo, Loki and Grafana (http://localhost:3000)
docker compose -f docker-compose.yml -f docker-compose.scale.yml -f docker-compose.observability.yml up --build
```

The Grafana dashboard is provisioned from code: traffic, latency and errors per route and replica, SLO burn rate,
business metrics (inventory per state, rule violations, concurrency conflicts, idempotent replays), logs and traces
correlated by trace id. Alert rules link to the [runbook](docs/operations/runbook.md);
objectives are in [slo.md](docs/operations/slo.md).

## Configuration

Settings use standard .NET configuration; in containers set them as environment variables (`__` for `:`).

| Key | Default | Description |
|-----|---------|-------------|
| `ConnectionStrings__DevicesDb` | none (startup fails without it) | PostgreSQL connection string |
| `Database__MigrateOnStartup` | `false` (`true` in Development) | Apply migrations at startup (development only; use the migrator image) |
| `OpenApi__Enabled` | `false` (`true` in Development and Compose) | Serve `/openapi/v1.json` and `/scalar/v1` |
| `Concurrency__RequireIfMatch` | `false` | Require `If-Match` on `PUT`/`PATCH`/`DELETE` (`428` without it) |
| `Traffic__RateLimitPermits` / `Traffic__RateLimitWindow` | `300` / `00:00:10` | Per client IP and replica; `0` disables |
| `Traffic__RequestTimeout` | `00:00:30` | Request timeout (`503`) |
| `Traffic__MaxRequestBodyBytes` | `32768` | Body limit (`413`) |
| `Traffic__TrustForwardedHeaders` | `false` | Honour `X-Forwarded-*` from private networks (behind a proxy) |
| `Traffic__ExposeInstanceId` | `false` | Add `X-Instance-Id` to responses |
| `Authentication__Enabled` | `false` | Require `X-Api-Key` on the API routes |
| `Authentication__KeyHashes__<client>` | none | SHA-256 (hex) of each client's key; startup fails if enabled without keys |
| `Idempotency__Retention` | `1.00:00:00` | How long idempotency keys are kept |
| `Idempotency__CleanupInterval` | `01:00:00` | How often expired idempotency keys are purged |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | unset (telemetry off) | Enables OpenTelemetry export over OTLP |

Database migrations: `dotnet tool restore`, then
`dotnet ef migrations add <Name> -p src/DevicesApi -o Infrastructure/Persistence/Migrations`.

## Documentation

Published at **[thegeneth.github.io/devices-api-task](https://thegeneth.github.io/devices-api-task/)** (including the
static [interactive API reference](https://thegeneth.github.io/devices-api-task/reference/)):

- [Architecture](docs/architecture.md) and [decision records](docs/adr/index.md)
- [Runbook](docs/operations/runbook.md), [SLOs](docs/operations/slo.md)
- [Threat model](docs/security/threat-model.md), [security assessment](docs/security/report.md), [SECURITY.md](SECURITY.md)
- [Performance](docs/performance.md), [engineering process](docs/engineering-process.md)

The same pages build into the MkDocs Material site (`mkdocs.yml`; preview locally with
`docker run --rm -p 8000:8000 -v "$PWD:/docs" squidfunk/mkdocs-material:9`).

## Future improvements

Full list with reasoning: [docs/roadmap.md](docs/roadmap.md). The most important:

1. Upgrade to .NET 10 LTS and lift the OpenTelemetry pin ([ADR 9](docs/adr/0009-pin-opentelemetry-on-dotnet-9.md)).
2. OAuth2 client credentials instead of optional API keys; record the actor in the history.
3. Transactional outbox to publish state-change events to other services.
4. Keyset pagination for very large inventories.
5. Rate limiting at the gateway or in a shared store instead of per replica.
