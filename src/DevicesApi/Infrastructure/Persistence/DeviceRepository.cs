using DevicesApi.Application;
using DevicesApi.Domain;
using Microsoft.EntityFrameworkCore;

namespace DevicesApi.Infrastructure.Persistence;

internal sealed class DeviceRepository(AppDbContext context) : IDeviceRepository
{
    public Task<Device?> GetByIdAsync(Guid id, CancellationToken cancellationToken) =>
        context.Devices.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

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
        if (total == 0)
        {
            return ([], 0);
        }

        var items = await query
            .OrderByDescending(d => d.CreationTime)
            .ThenByDescending(d => d.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, total);
    }

    public void Add(Device device) => context.Devices.Add(device);

    public void Remove(Device device) => context.Devices.Remove(device);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => context.SaveChangesAsync(cancellationToken);
}
