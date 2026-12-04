# 3. Enforce domain rules in the aggregate, and invariants again in the database

Date: 2026-12-04 · Status: Accepted

## Context

The specification has three rules: creation time cannot change; name and brand cannot change while a device is
`in-use`; `in-use` devices cannot be deleted. Rules that live only in a service method are easy to bypass from a
new endpoint, a batch job or a manual SQL fix, and they break under concurrency (two requests can both see
`available` and then one marks the device `in-use` while the other renames it).

## Decision

- The `Device` aggregate owns the rules. Every write path (`PUT`, `PATCH`, `DELETE`) goes through
  `Device.Update` or `Device.EnsureCanBeDeleted`, which throw `DeviceInUseException` (409 with a machine-readable
  `rule`).
- The rule is evaluated against the state **before** the request. A single request cannot release a device and
  rename it; this keeps the rule simple to reason about and impossible to bypass with one call.
- Concurrency is handled with optimistic locking (ADR 5), so the state a rule was checked against is the state
  that is written over.
- The database enforces what it can cheaply: a trigger rejects any change to `creation_time` (even from raw
  SQL), and a `CHECK` constraint restricts `state` to the canonical names.

## Consequences

- Rules are unit-tested without I/O and cannot diverge between `PUT` and `PATCH`.
- Integration tests prove the database guards with raw SQL.
- The "in-use" rule is not expressed in SQL (it depends on the previous row version); it relies on the aggregate
  plus optimistic concurrency.
