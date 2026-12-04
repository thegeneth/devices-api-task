# 10. Offset pagination now, keyset later

Date: 2026-12-04 · Status: Accepted

## Context

"Fetch all devices" must not return an unbounded result. Offset pagination (`page`, `pageSize`) is the simplest
contract for clients and supports a total count; keyset (cursor) pagination scales better on large tables but
changes the contract.

## Decision

- Every list is paged: `page` (1 to 1,000,000), `pageSize` (1 to 100, default 20), ordered by
  `(creation_time DESC, id DESC)` for a stable order. The response includes `totalCount` and `totalPages`.
- Pages past the end short-circuit without querying rows.
- The `(creation_time, id)` index already supports a future keyset cursor.

## Consequences

- Deep pages cost O(offset). At the expected inventory sizes this is irrelevant; keyset pagination is on the
  roadmap as an additive `cursor` parameter.
