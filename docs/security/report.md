# Security assessment report

Date: 2026-12-04. Target: the full stack from `docker-compose.yml` + `docker-compose.scale.yml`
(3 API replicas behind nginx), rate limiting disabled for the run (`RATE_LIMIT_PERMITS=0`) so scanners were not
throttled. Every tool runs in a container; nothing needs to be installed locally.

## Tools

| Area | Tool | What it checks |
|------|------|----------------|
| Dependencies | `dotnet list package --vulnerable --include-transitive`, NuGet audit at build (`NuGetAuditMode=all`) | Known CVEs in NuGet packages, including transitive ones |
| Secrets | gitleaks v8.28.0 (`git` history and working tree) | Committed credentials |
| Images | Trivy 0.65.0 `image` | OS and .NET packages in `devices-api` and `devices-api-migrator` |
| IaC | Trivy 0.65.0 `config` | Dockerfile and compose misconfigurations |
| DAST | OWASP ZAP `zap-api-scan.py` (OpenAPI import) | Active scan of every operation: injection, headers, errors, information leaks |
| Contract fuzzing | Schemathesis (exploratory `--checks all`; CI/script checks `not_a_server_error`, `response_schema_conformance`, `content_type_conformance`) | Responses that break the OpenAPI contract, 5xx, accepted invalid input |

## Findings and resolution

| # | Source | Finding | Severity | Resolution |
|---|--------|---------|----------|------------|
| 1 | ZAP | `GET /api/v1/devices?brand=%00` returned **500**: PostgreSQL rejects NUL in text | Medium (error path, potential log noise / DoS) | Fixed. Control characters are rejected in filters and in `name`/`brand` (validator and domain). Regression tests added |
| 2 | Schemathesis | Problem-details schema forbade extension members (`traceId`, `errors`, `rule`) | Low (contract) | Fixed in the OpenAPI transformer |
| 3 | Schemathesis | `page`/`pageSize` limits, text lengths and patterns, `Idempotency-Key` format were not in the contract | Low (contract) | Fixed. The document now declares min/max, lengths, patterns, read-only members, nullable optional `state`, 413/415 |
| 4 | Schemathesis | Gateway 405 for `TRACE` had no `Allow` header; gateway 413/5xx were HTML | Low | Fixed in `deploy/nginx/nginx.conf` (problem+json bodies, `Allow`, `Retry-After`) |
| 5 | ZAP | `Cross-Origin-Resource-Policy` missing | Low | Fixed (`same-origin`) |
| 6 | NuGet audit | GHSA-g94r-2vxg-569j, `OpenTelemetry.Api` < 1.15.3: excessive allocation parsing baggage/B3/Jaeger headers | Moderate | Mitigated and accepted, see below |
| 7 | NuGet audit | GHSA-4625-4j76-fww9, OTLP exporter <= 1.15.2: issue in the experimental disk-retry mode | Moderate | Mitigated and accepted, see below |
| 8 | Trivy image | Ubuntu 24.04 `libc6` and `openssl` CVEs (all Medium) in the Microsoft chiseled base image | Medium | Accepted until the next base-image refresh, see below |
| 9 | Trivy config | `HEALTHCHECK` missing in Dockerfile | Low | Accepted: the chiseled image has no shell or curl; orchestrators probe `/health/live` and `/health/ready` |
| 10 | gitleaks | Test fixture key in `SecurityTests.cs` | False positive | Allowlisted in `.gitleaks.toml` (test files, `test-key-*` pattern only) |

After the fixes: ZAP 0 failures, 1 low-risk warning (Unexpected Content-Type on the Scalar HTML docs page, by
design) plus 3 informational notices; Schemathesis passed 1,301 / 1,301 cases with 0 server errors on the contract
checks. Under `--checks all`, the remaining reports are expected behaviour that OpenAPI 3.0 cannot express: 412 for
made-up ETags, 422 for a reused `Idempotency-Key` with a different body, and 400 for a `PATCH` whose fields are all
`null`.

## Accepted risks

### OpenTelemetry 1.12.0 (findings 6 and 7)

Patched OpenTelemetry versions (>= 1.15.3) depend on `System.Diagnostics.DiagnosticSource` 10, which is
binary-incompatible with the .NET 9 runtime: the migrator crashed with `MissingMethodException` in
`NameResolutionMetrics` when we tried. Mitigations in place:

- **GHSA-g94r**: the API installs a W3C trace-context-only propagator (`ObservabilityExtensions`), so the baggage
  parser never processes request headers; the B3/Jaeger propagators are not referenced. Kestrel caps total header
  size at 32 KiB. Covered by `SecurityTests.Telemetry_propagates_only_w3c_trace_context`.
- **GHSA-4625**: disk retry is never enabled; when telemetry is enabled, the API refuses to start if
  `OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY=disk` (covered by `SecurityTests.Otlp_disk_retry_fails_at_startup`).
- Telemetry is off unless `OTEL_EXPORTER_OTLP_ENDPOINT` is set.

Both advisories are suppressed by URL in `Directory.Packages.props` with this justification, so any *new* advisory
still fails the build. Exit plan: upgrade to .NET 10 LTS and OpenTelemetry >= 1.15.3, then remove the suppressions
(tracked in the roadmap).

### Base image OS packages (finding 8)

The fixed Ubuntu packages exist, but chiseled images cannot be patched in place (no package manager by design);
the fix arrives when Microsoft republishes `aspnet:9.0-noble-chiseled`. The affected code paths (CMS/PKCS#7, PEM
parsing, DANE) are not used by the API: TLS terminates upstream and the API parses no certificates. Process: build
with `--pull`, scan images in CI, and let Dependabot propose base-image digest updates.

## How to reproduce

```bash
docker compose -f docker-compose.yml -f docker-compose.scale.yml up -d --build   # RATE_LIMIT_PERMITS=0 in .env
scripts/security-scan.sh
```

Reports are written to `artifacts/security/` (ignored by git).
