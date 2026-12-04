# Engineering process

How this service was built and how changes are expected to flow.

## Workflow

- Small commits with a conventional prefix (`feat`, `fix`, `test`, `docs`, `ci`, `chore`) and a body that explains
  *why*. The history is meant to be read: domain first, then persistence, HTTP contract, tests, delivery,
  operability and security.
- Every behaviour change comes with tests in the same commit. Contract changes also update
  `docs/openapi.json` (a snapshot test fails otherwise) and, when hard to reverse, an [ADR](adr/index.md).
- The build is strict: nullable reference types, analyzers at `latest-recommended`, code style enforced in the
  build, warnings as errors, NuGet audit of transitive packages.

## Quality gates

| Gate | Where |
|------|-------|
| Unit tests (domain, service, validators, architecture rules) | `dotnet test`, CI |
| Integration tests (real HTTP pipeline, real PostgreSQL, migrations up/down) | `dotnet test`, CI |
| Coverage report (line and branch) | CI artifact |
| OpenAPI snapshot | `OpenApiSnapshotTests` |
| Container build and boot smoke test | CI |
| Load smoke (k6) | CI |
| Secret scan, image and IaC scan, SAST (CodeQL) | CI / `scripts/security-scan.sh` |
| DAST (ZAP) and contract fuzzing (Schemathesis) | `scripts/security-scan.sh` before a release |

## Use of AI assistance

This project was developed using a multi-agent AI workflow — coordinating **Claude**, **Antigravity (AGY)**,
**Codex** and **Grok** across iterative drafting, independent code/security/infrastructure audits, test-gap
reviews and documentation refinement, without coupling individual milestones to a single model.

The architecture choices, task delegation, final review and responsibility for every line shipped are the
author's. Every claim in this repository is backed by something that can be re-run: unit, integration and
architecture tests, `EXPLAIN ANALYZE` query-plan checks, scan scripts, load scripts and the observability
stack. Measured numbers (coverage, latency, scan results) come from those runs, not from estimates.
