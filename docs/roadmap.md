# Roadmap and known limitations

Ordered by value for a production rollout.

## Next

1. **Upgrade to .NET 10 LTS** (moving off the 18-month .NET 9 STS track). Then move OpenTelemetry to >= 1.15.3 and
   remove the two advisory suppressions ([ADR 9](adr/0009-pin-opentelemetry-on-dotnet-9.md)).
2. **Mandatory authentication with identity.** Replace the optional API key with OAuth2 client credentials (JWT
   bearer) and scopes (`devices:read`, `devices:write`), and record the actor in the state history (threat model R1;
   per-client idempotency scoping for I5 is already in place whenever authentication is enabled).
3. **Transactional outbox** for `DeviceStateChanged` events, so other services (billing, provisioning) can react
   to state transitions without polling. The history table already captures the transitions in the same
   transaction.
4. **Keyset pagination** (`cursor` parameter) on `(creation_time, id)` ([ADR 10](adr/0010-offset-pagination.md)).

## Later

- Distributed or gateway-level rate limiting ([ADR 8](adr/0008-per-instance-rate-limiting.md)).
- Output caching / CDN for list endpoints, keyed by ETag.
- JSON Merge Patch (`application/merge-patch+json`, RFC 7396) if nullable fields are ever added.
- `Result<T>` instead of exceptions for expected failures on hot paths.
- Read replicas for list queries if read traffic dominates.
- Mutation testing (Stryker.NET) in a nightly job.
- Kubernetes manifests (Helm chart) with probes, `PodDisruptionBudget` and resource limits; the container
  contract (non-root, health endpoints, graceful shutdown, config through environment) is already in place.

## Known limitations

- The "in-use" rule is evaluated against the state before the request: a single request cannot release a device
  and rename it. This is deliberate ([ADR 3](adr/0003-domain-rules-in-aggregate-and-database.md)).
- `PATCH` treats `null` as "leave unchanged" and requires at least one non-null field.
- Rate limits are per replica.
- No multi-tenancy: every client sees every device.
- The chiseled base image is patched only when Microsoft republishes it (see the security report).
