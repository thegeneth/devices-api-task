# Threat model

Scope: the Devices API as deployed by `docker-compose.yml` (+ the `scale` overlay): nginx gateway, stateless API
replicas, a one-shot migrator, PostgreSQL. Method: data-flow diagram + STRIDE per trust boundary.
Last reviewed: 2026-12-04.

## Assets

| Asset | Why it matters |
|-------|----------------|
| Device records and their state history | Business data; integrity matters more than confidentiality (an `in-use` device must not be renamed or deleted) |
| Idempotency records | Replay correctness of `POST` (a forged or stolen key could return another client's response) |
| Database credentials (`devices_owner`, `devices_app`) | Owner credentials allow schema changes |
| API keys (when enabled) | Identify and authorize clients |
| Availability of the API | Inventory reads/writes for other services |

## Data flow and trust boundaries

```mermaid
flowchart LR
    C[Client] -- "TB1: untrusted network (HTTPS terminated upstream)" --> G[nginx gateway]
    G -- "TB2: private network" --> A1[API replica]
    G --> A2[API replica]
    A1 -- "TB3: devices_app (DML only)" --> DB[(PostgreSQL)]
    A2 --> DB
    M[Migrator, one-shot] -- "devices_owner (DDL)" --> DB
    A1 -. OTLP .-> O[Collector]
```

- **TB1** Internet / consumer network to gateway: everything here is attacker-controlled.
- **TB2** Gateway to API: private network; the API only trusts `X-Forwarded-*` from private ranges and only when
  `Traffic__TrustForwardedHeaders=true`.
- **TB3** API to database: least-privilege role, no DDL.

## STRIDE analysis

| # | Threat | Boundary | Mitigation | Status |
|---|--------|----------|-----------|--------|
| S1 | Spoofing a client | TB1 | Optional API-key scheme (`X-Api-Key`, SHA-256 hashes in config, constant-time compare). Off by default for the challenge; production would use OAuth2 client credentials / mTLS at the gateway | Mitigated (opt-in) |
| S2 | Spoofing the client IP to evade rate limits | TB1/TB2 | Forwarded headers honored only from private networks and only when enabled | Mitigated |
| T1 | Renaming or deleting an in-use device | API | Domain aggregate guards; 409 with a machine-readable `rule` | Mitigated |
| T2 | Lost update between concurrent writers | API/DB | `xmin` optimistic concurrency, `If-Match` (412), optional `RequireIfMatch` (428) | Mitigated |
| T3 | Changing `creationTime` | API/DB | Not settable in the domain; EF throws on modification; a database trigger rejects it even for raw SQL | Mitigated |
| T4 | SQL injection | TB3 | EF Core parameterized queries only; no raw SQL built from input | Mitigated |
| T5 | Invalid data reaching the database (control characters, NUL, oversize, unknown states) | API | FluentValidation + domain checks; strict JSON (unknown members and numeric enums rejected); `CHECK` constraint on state | Mitigated (NUL bug found by ZAP and fixed, see report) |
| T6 | Schema tampering through the API account | TB3 | API runs as `devices_app` (DML only); `devices_owner` used only by the migrator | Mitigated |
| R1 | Unattributed changes | API | State transitions recorded in `device_state_history`; structured logs with trace ids | Partial: no actor identity yet (see roadmap) |
| I1 | Stack traces / internals in errors | TB1 | Central exception handler returns RFC 9457 problem details without exception details; generic messages for framework 4xx | Mitigated |
| I2 | Server fingerprinting | TB1 | `Server` header removed (Kestrel), `server_tokens off` (nginx) | Mitigated |
| I3 | Browser-side leaks (sniffing, framing, referrer) | TB1 | `nosniff`, `X-Frame-Options: DENY`, CSP `default-src 'none'`, `Referrer-Policy: no-referrer`, COOP/CORP | Mitigated |
| I4 | Secrets in the repository | Repo | `.env` ignored; only `.env.example` committed; gitleaks clean | Mitigated |
| I5 | Idempotent replay disclosing another client's response | API | Keys are bound to a SHA-256 of the body (different body returns 422), duplicate headers are rejected (400), and keys are scoped per authenticated client (`devices.create:<client>`) when authentication is enabled | Mitigated (when auth is enabled) |
| D1 | Request flooding | TB1 | Per-IP fixed-window rate limit (429 + `Retry-After`), request timeouts | Mitigated per instance (see ADR on rate limiting) |
| D2 | Large or slow bodies | TB1 | 32 KiB body limit at nginx and Kestrel (+ `Content-Length` guard), Kestrel header limits, request timeout | Mitigated |
| D3 | Unbounded queries | API | Mandatory paging (max 100 per page, max page 1,000,000; offsets beyond the total short-circuit) | Mitigated |
| D4 | Header-parsing amplification in telemetry (GHSA-g94r-2vxg-569j) | TB1 | W3C trace-context-only propagator: the vulnerable baggage parser never sees request input | Mitigated, accepted residual (see report) |
| D5 | Connection-pool exhaustion | TB3 | Bounded pool (50/replica), role `CONNECTION LIMIT`, timeouts | Mitigated |
| E1 | Container breakout / privilege | Host | Chiseled base image (no shell or package manager), non-root user | Mitigated |

## Out of scope / assumptions

- TLS is terminated in front of the gateway (load balancer or ingress). The compose files bind to `127.0.0.1` only.
- Database backups, encryption at rest and network policies belong to the platform.
- Multi-tenancy does not exist: every authenticated client can see every device.
