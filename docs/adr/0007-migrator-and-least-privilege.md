# 7. Migrations in a one-shot migrator, API with least privilege

Date: 2026-12-04 · Status: Accepted

## Context

Applying EF Core migrations at application startup is convenient, but with several replicas starting together
they race, and it forces the API's database account to own the schema. A compromised API could then drop tables.

## Decision

- Migrations are compiled into an EF Core **migration bundle** and shipped as a separate `migrator` image
  (Dockerfile target). It runs once per deployment as `devices_owner` and exits; the API containers start only
  after it completes.
- The API connects as `devices_app`, which can only `SELECT/INSERT/UPDATE/DELETE` (default privileges granted by
  `deploy/postgres/01-roles.sh`). DDL fails with "must be owner".
- `Database:MigrateOnStartup` remains for local development only.
- Every migration is reversible (`Down` implemented) and tested: the integration suite rolls all migrations back
  and re-applies them, and converts legacy rows.

## Consequences

- Safe rolling deployments: schema changes must stay backward compatible with the previous API version
  (expand/contract), which the migrations already follow (for example `updated_at` is added nullable, backfilled,
  then made required).
- One more image to build and publish.
