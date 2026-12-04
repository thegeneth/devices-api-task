using DevicesApi.Domain;

namespace DevicesApi.Infrastructure.Persistence;

/// <summary>Audit row: one per device state transition (kept after the device is deleted).</summary>
internal sealed class DeviceStateHistoryEntry
{
    public long Id { get; set; }

    public Guid DeviceId { get; set; }

    public DeviceState? FromState { get; set; }

    public DeviceState ToState { get; set; }

    public DateTimeOffset ChangedAt { get; set; }
}

/// <summary>A processed idempotency key and the response it produced.</summary>
internal sealed class IdempotencyRecord
{
    public required string Scope { get; set; }

    public required string Key { get; set; }

    public required string RequestHash { get; set; }

    public string? ResponseBody { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }
}
