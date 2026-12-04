# 6. Server-side idempotency keys for create

Date: 2026-12-04 · Status: Accepted

## Context

`POST` is not idempotent. When a client times out, it cannot tell whether the device was created; retrying blindly
creates duplicates. `PUT`, `PATCH` and `DELETE` are already safe to retry with `If-Match`.

## Decision

- `POST /api/v1/devices` accepts an optional `Idempotency-Key` header (printable ASCII, up to 255 characters).
- Keys are stored in PostgreSQL (`idempotency_keys`) with a SHA-256 of the request and the original response.
- The key is claimed with `INSERT ... ON CONFLICT DO NOTHING` inside the same transaction that creates the device.
  Concurrent duplicates block on the unique key until the first transaction commits, then replay its response
  (`Idempotent-Replayed: true`). No duplicate can be created, even across replicas.
- Same key with a different body returns 422. Keys expire after 24 hours (background cleanup).

## Consequences

- Works across any number of stateless replicas without Redis.
- One extra indexed write per keyed `POST`.
- Keys are scoped per authenticated client (`devices.create:<client>`) when API key authentication is enabled,
  preventing cross-client replay or key probing (threat model I5). When authentication is off, keys share the
  global `devices.create` scope.
