## What and why

<!-- The problem this solves and the approach. Link the issue if there is one. -->

## How it was verified

<!-- Tests added or changed, manual checks, load or scan runs. -->

## Checklist

- [ ] Tests cover the change (unit for rules, integration for HTTP/database behaviour)
- [ ] `docs/openapi.json` regenerated if the contract changed (`UPDATE_OPENAPI_SNAPSHOT=1 dotnet test --filter OpenApiSnapshot`)
- [ ] Migrations are reversible and backward compatible with the previous release
- [ ] ADR added or updated for decisions that are hard to reverse
- [ ] README / runbook updated if behaviour or operations changed
