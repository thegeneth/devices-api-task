using System.Text.Json;
using System.Text.Json.Serialization;
using DevicesApi.Application;
using DevicesApi.Application.Exceptions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace DevicesApi.Infrastructure.Persistence;

public sealed class IdempotencyOptions
{
    public const string SectionName = "Idempotency";

    /// <summary>How long a key is remembered.</summary>
    public TimeSpan Retention { get; set; } = TimeSpan.FromHours(24);

    /// <summary>How often expired keys are purged.</summary>
    public TimeSpan CleanupInterval { get; set; } = TimeSpan.FromHours(1);
}

/// <summary>
/// PostgreSQL implementation of <see cref="IIdempotencyStore"/>.
/// </summary>
/// <remarks>
/// Everything happens in one transaction: claim the key with <c>INSERT ... ON CONFLICT DO NOTHING</c>, run the
/// operation (which saves through the same scoped <see cref="AppDbContext"/>), store the response, commit.
/// A concurrent request with the same key blocks on the unique index until the first transaction finishes:
/// if it committed, the second request replays the stored response; if it rolled back, the second request
/// claims the key and executes. The operation therefore runs at most once per key.
/// </remarks>
internal sealed class IdempotencyStore(
    AppDbContext context,
    TimeProvider timeProvider,
    IOptions<IdempotencyOptions> options,
    IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> jsonOptions) : IIdempotencyStore
{
    public const int MaxKeyLength = 255;

    private readonly JsonSerializerOptions _json = new(jsonOptions.Value.SerializerOptions)
    {
        // Persisted payloads must remain readable across rolling upgrades if a newer replica adds a field.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
    };

    public async Task<(T Result, bool Replayed)> ExecuteAsync<T>(
        string scope,
        string key,
        string requestHash,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        var now = timeProvider.GetUtcNow();
        var expiresAt = now + options.Value.Retention;

        for (var attempt = 0; attempt < 2; attempt++)
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            // An expired key behaves as if it was never used.
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM idempotency_keys WHERE scope = {scope} AND key = {key} AND expires_at < {now}",
                cancellationToken);

            var claimed = await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                INSERT INTO idempotency_keys (scope, key, request_hash, created_at, expires_at)
                VALUES ({scope}, {key}, {requestHash}, {now}, {expiresAt})
                ON CONFLICT (scope, key) DO NOTHING
                """,
                cancellationToken);

            if (claimed == 0)
            {
                var existing = await context.IdempotencyKeys.AsNoTracking()
                    .SingleOrDefaultAsync(k => k.Scope == scope && k.Key == key, cancellationToken);
                await transaction.RollbackAsync(cancellationToken);

                if (existing is null)
                {
                    // The key expired and was purged between INSERT and SELECT; retry claiming it.
                    continue;
                }

                if (!string.Equals(existing.RequestHash, requestHash, StringComparison.Ordinal))
                {
                    throw new IdempotencyKeyReusedException(key);
                }

                // Rows only become visible once committed together with their response, so this is always set.
                var replay = JsonSerializer.Deserialize<T>(existing.ResponseBody!, _json)
                    ?? throw new InvalidOperationException($"Stored response for idempotency key '{key}' is empty.");
                return (replay, true);
            }

            var result = await operation(cancellationToken);
            var body = JsonSerializer.Serialize(result, _json);

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE idempotency_keys
                SET response_body = CAST({body} AS jsonb), completed_at = {timeProvider.GetUtcNow()}
                WHERE scope = {scope} AND key = {key}
                """,
                cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return (result, false);
        }

        throw new InvalidOperationException($"Could not claim or replay idempotency key '{key}'.");
    }
}

/// <summary>Periodically deletes expired idempotency keys.</summary>
internal sealed partial class IdempotencyCleanupService(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    IOptions<IdempotencyOptions> options,
    ILogger<IdempotencyCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.CleanupInterval, timeProvider);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var now = timeProvider.GetUtcNow();
                var deleted = await db.IdempotencyKeys.Where(k => k.ExpiresAt < now).ExecuteDeleteAsync(stoppingToken);
                if (deleted > 0)
                {
                    LogPurged(logger, deleted);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Purged {Count} expired idempotency keys")]
    private static partial void LogPurged(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Idempotency key cleanup failed; will retry on the next tick")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
