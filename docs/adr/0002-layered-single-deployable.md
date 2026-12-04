# 2. One deployable, organized in layers

Date: 2026-12-04 · Status: Accepted

## Context

The service manages a single aggregate (Device) with a handful of operations. Splitting it into several
projects (Domain, Application, Infrastructure, Api) is common in .NET, but adds ceremony that a service of this
size does not need. Not splitting it at all lets EF Core and HTTP concerns leak into the business rules.

## Decision

One project, `src/DevicesApi`, with four namespaces whose dependencies point inwards:

- `Domain`: the `Device` aggregate and its rules. No framework dependencies.
- `Application`: use cases (`DeviceService`), contracts, validation, repository and idempotency abstractions.
- `Infrastructure`: EF Core, PostgreSQL, migrations, repository and idempotency store implementations.
- `Api`: minimal API endpoints, HTTP concerns (ETags, problem details, rate limiting, security, OpenAPI).

The boundaries are enforced by architecture tests (`tests/DevicesApi.UnitTests/Architecture`), not by project
references.

## Consequences

- Simple build and deployment; one image.
- Splitting into projects later is mechanical, because the dependency rules already hold.
- Contracts in `Application` use ASP.NET Core binding attributes (`[FromQuery]`) for the list query. This is a
  deliberate, small leak, allowed by the architecture tests, that avoids a duplicate query type.
