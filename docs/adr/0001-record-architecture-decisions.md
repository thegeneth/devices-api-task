# 1. Record architecture decisions

Date: 2026-12-04 · Status: Accepted

## Context

Several choices in this service are not obvious from the code alone (where rules are enforced, why a dependency
is pinned, why migrations run in a separate container). Reviewers and future maintainers need the reasoning, not
only the result.

## Decision

Keep lightweight Architecture Decision Records (Michael Nygard's format: context, decision, consequences) in
`docs/adr`, one file per decision, numbered in order. A superseded ADR is kept and marked as such.

## Consequences

- Decisions are reviewable in pull requests together with the code that implements them.
- Writing an ADR is part of the definition of done for any change that is hard to reverse.
