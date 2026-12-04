namespace DevicesApi.Domain;

/// <summary>
/// Lifecycle state of a device. Serialized over the API as <c>available</c>, <c>in-use</c> and <c>inactive</c>.
/// </summary>
public enum DeviceState
{
    Available = 0,
    InUse = 1,
    Inactive = 2,
}
