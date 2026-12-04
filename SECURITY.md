# Security policy

## Reporting a vulnerability

Please report vulnerabilities privately through GitHub's **"Report a vulnerability"** button
(Security tab of this repository). Do not open a public issue.

Include the affected endpoint or file, steps to reproduce and the impact you expect. You will get an
acknowledgement within 3 business days and a fix or mitigation plan within 14 days for confirmed issues.

## Supported versions

Only the latest release on `main` receives security fixes.

## What is already in place

- Threat model: [docs/security/threat-model.md](docs/security/threat-model.md)
- Latest assessment, accepted risks and how to reproduce the scans:
  [docs/security/report.md](docs/security/report.md) (`scripts/security-scan.sh`)
- Dependency auditing on every build (`NuGetAuditMode=all`, warnings are errors), with documented,
  per-advisory suppressions only.
