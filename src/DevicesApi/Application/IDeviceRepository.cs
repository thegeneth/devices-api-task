using DevicesApi.Domain;

namespace DevicesApi.Application;

/// <summary>Persistence abstraction for the <see cref="Device"/> aggregate.</summary>
public interface IDeviceRepository
{
    /// <summary>Loads a tracked device so it can be modified and saved.</summary>
    Task<Device?> GetForUpdateAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Loads a device for reading only (not tracked).</summary>
    Task<Device?> FindAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Returns one page of devices (read-only), newest first, plus the total match count.</summary>
    Task<(IReadOnlyList<Device> Items, int TotalCount)> ListAsync(
        string? brand,
        DeviceState? state,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    /// <summary>Returns the state transitions of a device, oldest first.</summary>
    Task<IReadOnlyList<DeviceStateChanged>> GetStateHistoryAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Number of devices in each state (states with no devices are reported as 0).</summary>
    Task<IReadOnlyDictionary<DeviceState, int>> CountByStateAsync(CancellationToken cancellationToken);

    void Add(Device device);

    void Remove(Device device);

    /// <summary>Commits pending changes (unit of work).</summary>
    /// <exception cref="Exceptions.ConcurrencyConflictException">The row changed since it was loaded.</exception>
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
