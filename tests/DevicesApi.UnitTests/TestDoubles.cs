using DevicesApi.Application;
using DevicesApi.Application.Exceptions;

namespace DevicesApi.UnitTests;

internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

/// <summary>In-memory idempotency store with the same observable semantics as the PostgreSQL one.</summary>
internal sealed class InMemoryIdempotencyStore : IIdempotencyStore
{
    private readonly Dictionary<(string Scope, string Key), (string Hash, object Result)> _entries = [];

    public int Executions { get; private set; }

    public async Task<(T Result, bool Replayed)> ExecuteAsync<T>(
        string scope,
        string key,
        string requestHash,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        if (_entries.TryGetValue((scope, key), out var entry))
        {
            return entry.Hash == requestHash ? ((T)entry.Result, true) : throw new IdempotencyKeyReusedException(key);
        }

        Executions++;
        var result = await operation(cancellationToken);
        _entries[(scope, key)] = (requestHash, result!);
        return (result, false);
    }
}
