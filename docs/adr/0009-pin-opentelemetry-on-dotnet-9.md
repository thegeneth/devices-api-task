# 9. Pin OpenTelemetry 1.12 while on .NET 9

Date: 2026-12-04 · Status: Accepted (revisit with the .NET 10 upgrade)

## Context

OpenTelemetry .NET 1.12.0 has two moderate advisories (GHSA-4625-4j76-fww9, GHSA-g94r-2vxg-569j). The fixed
versions (>= 1.15.3) depend on `System.Diagnostics.DiagnosticSource` 10. On the .NET 9 runtime this caused
`MissingMethodException` in `NameResolutionMetrics` (the migrator crashed at startup). The build treats NuGet
audit warnings as errors.

## Decision

- Stay on 1.12.0 and mitigate both issues in code: refuse to start with OTLP disk retry enabled, and install a
  W3C trace-context-only propagator so the vulnerable baggage parser never sees request input.
- Suppress exactly these two advisories by URL in `Directory.Packages.props`, with the justification next to them.
  Any new advisory still fails the build (`NuGetAuditMode=all`).

## Consequences

- Telemetry works on .NET 9 with the risk documented in `docs/security/report.md`.
- The suppressions must be removed when moving to .NET 10 LTS (replacing the 18-month .NET 9 STS track), which is the
  first item on the roadmap.
