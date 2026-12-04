namespace DevicesApi.Application;

/// <summary>
/// Executes an operation at most once per idempotency key. The operation, the key and the stored
/// response are committed atomically, so concurrent duplicates wait and then replay the first response.
/// </summary>
public interface IIdempotencyStore
{
    /// <returns>The operation result and whether it was replayed from a previous execution.</returns>
    /// <exception cref="Exceptions.IdempotencyKeyReusedException">Same key, different payload.</exception>
    Task<(T Result, bool Replayed)> ExecuteAsync<T>(
        string scope,
        string key,
        string requestHash,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken);
}
