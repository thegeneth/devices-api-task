using DevicesApi.Domain;

namespace DevicesApi.Application;

/// <summary>Persistence abstraction for the <see cref="Device"/> aggregate.</summary>
public interface IDeviceRepository
{
    /// <summary>Loads a tracked device so it can be modified and saved.</summary>
    Task<Device?> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Returns one page of devices (read-only), newest first, plus the total match count.</summary>
    Task<(IReadOnlyList<Device> Items, int TotalCount)> ListAsync(
        string? brand,
        DeviceState? state,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    void Add(Device device);

    void Remove(Device device);

    /// <summary>Commits pending changes (unit of work).</summary>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
