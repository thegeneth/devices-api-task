namespace DevicesApi.Application.Exceptions;

/// <summary>Raised when a requested resource does not exist.</summary>
public sealed class NotFoundException(string resource, object key)
    : Exception($"{resource} '{key}' was not found.")
{
    public string Resource { get; } = resource;

    public object Key { get; } = key;
}

/// <summary>Raised when the resource was changed by someone else between read and write.</summary>
public sealed class ConcurrencyConflictException(Exception? innerException = null)
    : Exception("The resource was modified or deleted by another request.", innerException);

/// <summary>Raised when an <c>If-Match</c> precondition does not hold (HTTP 412).</summary>
public sealed class PreconditionFailedException()
    : Exception("The resource has changed since it was fetched (ETag mismatch). Reload it and try again.");

/// <summary>Raised when an idempotency key is reused with a different payload (HTTP 422).</summary>
public sealed class IdempotencyKeyReusedException(string key)
    : Exception($"Idempotency key '{key}' was already used with a different request payload.")
{
    public string Key { get; } = key;
}
