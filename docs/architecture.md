# Architecture

## System context

```mermaid
flowchart LR
    client["API client<br/>(inventory tools, other services)"]
    api["Devices API<br/>manages device resources"]
    ops["Operator"]
    client -- "HTTPS / JSON" --> api
    ops -- "dashboards, alerts" --> api
```

## Containers

```mermaid
flowchart LR
    client[Client] --> gw["nginx gateway<br/>round robin, retries, body limit"]
    gw --> a1["API replica"]
    gw --> a2["API replica"]
    gw --> a3["API replica"]
    a1 & a2 & a3 -- "devices_app (DML)" --> db[("PostgreSQL 17")]
    mig["Migrator (one-shot)<br/>EF Core bundle"] -- "devices_owner (DDL)" --> db
    a1 & a2 & a3 -. "OTLP" .-> col["OpenTelemetry Collector"]
    col --> prom["Prometheus"] & tempo["Tempo"] & loki["Loki"]
    prom & tempo & loki --> graf["Grafana"]
```

Compose files: `docker-compose.yml` (database, migrator, one API), `docker-compose.scale.yml` (three replicas +
nginx), `docker-compose.observability.yml` (collector, Prometheus, Tempo, Loki, Grafana).

## Components (inside one API replica)

```mermaid
flowchart TB
    subgraph Api
        ep["DeviceEndpoints<br/>routes, ETags, headers"]
        vf["ValidationFilter<br/>FluentValidation"]
        eh["GlobalExceptionHandler<br/>RFC 9457"]
        mw["Traffic / security middleware<br/>rate limit, timeouts, headers, API key"]
    end
    subgraph Application
        svc["DeviceService<br/>use cases"]
        repo["IDeviceRepository"]
        idem["IIdempotencyStore"]
    end
    subgraph Domain
        dev["Device aggregate<br/>rules + state transitions"]
    end
    subgraph Infrastructure
        efrepo["DeviceRepository"]
        efidem["IdempotencyStore"]
        ctx["AppDbContext<br/>xmin, history rows"]
    end
    mw --> ep --> vf --> svc
    svc --> dev
    svc --> repo & idem
    efrepo -. implements .-> repo
    efidem -. implements .-> idem
    efrepo & efidem --> ctx
```

Dependency rules are enforced by tests (`tests/DevicesApi.UnitTests/Architecture`); see [ADR 2](adr/0002-layered-single-deployable.md).

## A write, end to end

`PATCH /api/v1/devices/{id}` with `If-Match: "812"`:

1. Middleware: security headers, exception handler, forwarded headers (if trusted), body size guard (413),
   rate limit (429), request timeout (503), and API key authentication (401) if enabled.
2. The JSON body is deserialized strictly (unknown members and numeric states are rejected) and validated (400).
3. `DeviceService` loads the device with tracking (404 if missing) and checks the precondition against the current
   `xmin` (412 if stale).
4. `Device.Update` applies the change. If the device was `in-use` and the name or brand changes, it throws
   (409 with `rule: name-locked-while-in-use`). A state change records a transition.
5. `SaveChanges` writes the device and, in the same transaction, a `device_state_history` row. A concurrent writer
   that committed first makes the `xmin` check fail (409/412).
6. The response carries the new representation and its new `ETag`. Metrics, a trace (HTTP span and database
   spans) and structured logs share one trace id.

## Data model

```mermaid
erDiagram
    devices {
        uuid id PK "UUIDv7"
        varchar name "max 200"
        varchar brand "max 100, case_insensitive collation, indexed"
        varchar state "CHECK in (available, in-use, inactive), indexed"
        timestamptz creation_time "trigger-protected"
        timestamptz updated_at
        xid xmin "row version / ETag"
    }
    device_state_history {
        bigint id PK
        uuid device_id "indexed with changed_at"
        varchar from_state "null on creation"
        varchar to_state
        timestamptz changed_at
    }
    idempotency_keys {
        varchar scope PK
        varchar key PK
        char request_hash "SHA-256 hex"
        jsonb response_body
        timestamptz created_at
        timestamptz completed_at
        timestamptz expires_at "indexed for cleanup"
    }
    devices ||--o{ device_state_history : "transitions (kept after delete)"
```
