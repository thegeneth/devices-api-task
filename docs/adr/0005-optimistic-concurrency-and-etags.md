# 5. Optimistic concurrency with xmin, exposed as ETags

Date: 2026-12-04 · Status: Accepted

## Context

Without concurrency control, two writers interleave and break the domain rules (ADR 3) or silently overwrite each
other (lost update). Pessimistic locks (`SELECT ... FOR UPDATE`) hold connections and do not help across a
client's read-modify-write cycle.

## Decision

- PostgreSQL's `xmin` system column is the row version (EF Core concurrency token). A write that lost a race fails
  with `DbUpdateConcurrencyException`, mapped to 409.
- The version is exposed as a strong `ETag` (`"<xmin>"`) on every read and write. Clients send `If-Match` on `PUT`, `PATCH`,
  `DELETE` (412 when stale) and `If-None-Match` on `GET` (304 when unchanged).
- `Concurrency:RequireIfMatch=true` makes `If-Match` mandatory (428 without it) for deployments that want to forbid
  blind writes. It is off by default to keep the API easy to try.

## Consequences

- No extra column or trigger to maintain; `xmin` changes on every update.
- `xmin` is not stable across `VACUUM FULL` or logical restore, so ETags are only meaningful for the lifetime of a
  row version, which is exactly their purpose.
- The consistency load test (`tests/load/consistency.js`) verifies the rules hold under heavy contention.
