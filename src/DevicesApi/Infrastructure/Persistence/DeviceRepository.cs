using DevicesApi.Application;
using DevicesApi.Application.Exceptions;
using DevicesApi.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevicesApi.Infrastructure.Persistence;

internal sealed class DeviceRepository(AppDbContext context) : IDeviceRepository
{
    public Task<Device?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken) =>
        context.Devices.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public Task<Device?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        context.Devices.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public async Task<(IReadOnlyList<Device> Items, int TotalCount)> ListAsync(
        string? brand,
        DeviceState? state,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = context.Devices.AsNoTracking();

        if (brand is not null)
        {
            // Case-insensitive thanks to the column collation; still uses ix_devices_brand.
            query = query.Where(d => d.Brand == brand);
        }

        if (state is not null)
        {
            query = query.Where(d => d.State == state);
        }

        var total = await query.CountAsync(cancellationToken);

        // 64-bit arithmetic: (page - 1) * pageSize must never overflow into a negative OFFSET.
        var offset = (long)(page - 1) * pageSize;
        if (total == 0 || offset >= total)
        {
            return ([], total);
        }

        var items = await query
            .OrderByDescending(d => d.CreationTime)
            .ThenByDescending(d => d.Id)
            .Skip((int)offset)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public async Task<IReadOnlyList<DeviceStateChanged>> GetStateHistoryAsync(Guid id, CancellationToken cancellationToken) =>
        await context.DeviceStateHistory
            .AsNoTracking()
            .Where(h => h.DeviceId == id)
            .OrderBy(h => h.ChangedAt)
            .ThenBy(h => h.Id)
            .Select(h => new DeviceStateChanged(h.DeviceId, h.FromState, h.ToState, h.ChangedAt))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<DeviceState, int>> CountByStateAsync(CancellationToken cancellationToken)
    {
        var counts = await context.Devices.AsNoTracking()
            .GroupBy(d => d.State)
            .Select(g => new { State = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.State, x => x.Count, cancellationToken);

        return Enum.GetValues<DeviceState>().ToDictionary(s => s, s => counts.GetValueOrDefault(s));
    }

    public void Add(Device device) => context.Devices.Add(device);

    public void Remove(Device device) => context.Devices.Remove(device);

    public async Task SaveChangesAsync(CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            // Keep EF Core types out of the application/API layers.
            throw new ConcurrencyConflictException(ex);
        }
    }
}
