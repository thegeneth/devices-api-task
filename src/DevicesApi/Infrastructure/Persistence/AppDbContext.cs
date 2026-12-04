using DevicesApi.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevicesApi.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    /// <summary>ICU collation used for case-insensitive (yet index-friendly) brand comparisons.</summary>
    public const string CaseInsensitiveCollation = "case_insensitive";

    public DbSet<Device> Devices => Set<Device>();

    internal DbSet<DeviceStateHistoryEntry> DeviceStateHistory => Set<DeviceStateHistoryEntry>();

    internal DbSet<IdempotencyRecord> IdempotencyKeys => Set<IdempotencyRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasCollation(CaseInsensitiveCollation, locale: "und-u-ks-level2", provider: "icu", deterministic: false);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
    }

    /// <summary>
    /// Persists pending device state transitions as history rows. Because they are added to the same
    /// <c>SaveChanges</c> call, the device change and its audit entry are committed atomically.
    /// </summary>
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        var devices = ChangeTracker.Entries<Device>()
            .Where(e => e.State is EntityState.Added or EntityState.Modified)
            .Select(e => e.Entity)
            .Where(d => d.PendingStateChanges.Count > 0)
            .ToList();

        foreach (var change in devices.SelectMany(d => d.PendingStateChanges))
        {
            DeviceStateHistory.Add(new DeviceStateHistoryEntry
            {
                DeviceId = change.DeviceId,
                FromState = change.FromState,
                ToState = change.ToState,
                ChangedAt = change.OccurredAt,
            });
        }

        var result = await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        devices.ForEach(d => d.ClearPendingStateChanges());
        return result;
    }
}
