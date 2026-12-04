namespace DevicesApi.Domain;

/// <summary>Base type for violations of domain rules.</summary>
public abstract class DomainException(string message) : Exception(message);

/// <summary>Raised when a device invariant (e.g. a required name) is not satisfied.</summary>
public sealed class DomainValidationException(string propertyName, string message) : DomainException(message)
{
    public string PropertyName { get; } = propertyName;
}

/// <summary>Raised when an operation is not allowed because the device is currently in use.</summary>
public sealed class DeviceInUseException(Guid deviceId, string message) : DomainException(message)
{
    public Guid DeviceId { get; } = deviceId;
}
