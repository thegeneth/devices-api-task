# Devices API

A REST service to persist and manage **device** resources (name, brand, state, creation time), built with
.NET 9 / C# 13, ASP.NET Core minimal APIs, EF Core and PostgreSQL.

## Start here

- **[API reference](reference/index.html)**: interactive documentation generated from the
  [OpenAPI document](openapi.json).
- **[Architecture](architecture.md)**: context, containers, components, a request end to end, data model.
- **[Decisions](adr/index.md)**: why the service looks the way it does.
- **[Operations](operations/runbook.md)**: runbook, [SLOs](operations/slo.md), postmortem template.
- **[Security](security/threat-model.md)**: threat model and the latest [assessment](security/report.md).
- **[Performance](performance.md)**: load, contention and failure-injection results.
- **[Engineering process](engineering-process.md)** and **[roadmap](roadmap.md)**.

## The rules in one minute

| Rule | Enforced by | HTTP |
|------|-------------|------|
| Creation time cannot change | Domain (no setter), EF Core (throws), database trigger | 400 if sent on create or changed on update |
| Name and brand cannot change while `in-use` | `Device.Update` | 409 `rule: name-locked-while-in-use` / `brand-locked-while-in-use` |
| `in-use` devices cannot be deleted | `Device.EnsureCanBeDeleted` | 409 `rule: delete-blocked-while-in-use` |
| Concurrent writers cannot overwrite each other | `xmin` row version, `If-Match` | 409 / 412 |
| Retried creates do not duplicate | `Idempotency-Key` | replayed 201 |
