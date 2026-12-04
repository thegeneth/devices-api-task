namespace DevicesApi.Domain;

/// <summary>
/// Domain event raised whenever a device enters a state, including its initial state on creation
/// (<see cref="FromState"/> is <c>null</c> in that case). Persisted to the state history in the same
/// transaction as the device change.
/// </summary>
public sealed record DeviceStateChanged(Guid DeviceId, DeviceState? FromState, DeviceState ToState, DateTimeOffset OccurredAt);
