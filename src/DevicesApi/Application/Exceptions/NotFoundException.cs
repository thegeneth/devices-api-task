namespace DevicesApi.Application.Exceptions;

/// <summary>Raised when a requested resource does not exist.</summary>
public sealed class NotFoundException(string resource, object key)
    : Exception($"{resource} '{key}' was not found.")
{
    public string Resource { get; } = resource;

    public object Key { get; } = key;
}
