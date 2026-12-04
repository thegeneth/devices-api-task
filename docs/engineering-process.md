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

This project was developed with an AI coding assistant (Claude Code) as a pair programmer: drafting code, tests
and documentation, running the tools and proposing fixes. Commits it contributed to carry a `Co-Authored-By`
trailer.

The engineering decisions, their review and the responsibility for the result are the author's. Every claim in
this repository is backed by something that can be re-run: tests, scan scripts, load scripts and the observability
stack. Measured numbers (coverage, latency, scan results) come from those runs, not from estimates.
