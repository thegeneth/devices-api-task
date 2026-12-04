# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [1.0.0] - 2026-12-04

First release.

### Added

- Device resource: create, full and partial update, fetch one, list with brand/state filters and paging, delete,
  and state history.
- Domain rules: immutable creation time; name and brand locked while `in-use`; `in-use` devices cannot be deleted.
  Enforced in the aggregate, with database guards (trigger on `creation_time`, `CHECK` on `state`).
- Optimistic concurrency on `xmin` with `ETag`, `If-Match` (412), `If-None-Match` (304) and optional
  `RequireIfMatch` (428).
- Idempotent creates with `Idempotency-Key` (replay, 422 on reuse with a different body, 24-hour retention).
- RFC 9457 problem details with the W3C trace id; strict JSON and validation; OpenAPI document with Scalar UI,
  kept in sync by a snapshot test.
- PostgreSQL schema through reversible EF Core migrations, shipped as a migration-bundle image; least-privilege
  database roles.
- Rate limiting, request timeouts, body limits, forwarded-headers handling, graceful shutdown; nginx load balancing
  across replicas.
- Optional API-key authentication; security headers.
- OpenTelemetry traces, metrics and logs; Grafana dashboard, SLO burn-rate alerts and runbook.
- Unit, integration, architecture, load (k6), contention and failure-injection tests; local security scan
  (gitleaks, Trivy, OWASP ZAP, Schemathesis).
- CI (build, tests with coverage, container smoke test, scans), CodeQL, Dependabot, documentation site, release
  workflow publishing images to GHCR with SBOM and provenance.

### Security

- Accepted, mitigated advisories in OpenTelemetry 1.12.0 (GHSA-4625-4j76-fww9, GHSA-g94r-2vxg-569j) until the
  .NET 10 upgrade. See `docs/security/report.md`.

[Unreleased]: https://github.com/thegeneth/devices-api-task/compare/v1.0.0...HEAD
[1.0.0]: https://github.com/thegeneth/devices-api-task/releases/tag/v1.0.0

