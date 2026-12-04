using DevicesApi.Application.Contracts;
using DevicesApi.Application.Exceptions;
using DevicesApi.Domain;

namespace DevicesApi.Application;

/// <summary>
/// Orchestrates device use cases. Business rules live in the <see cref="Device"/> aggregate;
/// this class loads/saves aggregates and maps them to contracts.
/// </summary>
public sealed partial class DeviceService(
    IDeviceRepository repository,
    TimeProvider timeProvider,
    ILogger<DeviceService> logger) : IDeviceService
{
    public async Task<DeviceResponse> CreateAsync(CreateDeviceRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var device = Device.Create(
            request.Name!,
            request.Brand!,
            request.State ?? DeviceState.Available,
            timeProvider.GetUtcNow());

        repository.Add(device);
        await repository.SaveChangesAsync(cancellationToken);

        LogDeviceCreated(logger, device.Id);
        return DeviceResponse.FromDomain(device);
    }

    public async Task<DeviceResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var device = await GetExistingAsync(id, cancellationToken);
        return DeviceResponse.FromDomain(device);
    }

    public async Task<PagedResult<DeviceResponse>> ListAsync(DeviceQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, DeviceQuery.MaxPageSize);
        var brand = string.IsNullOrWhiteSpace(query.Brand) ? null : query.Brand.Trim();

        var (items, total) = await repository.ListAsync(brand, query.State, page, pageSize, cancellationToken);

        return new PagedResult<DeviceResponse>(
            items.Select(DeviceResponse.FromDomain).ToList(),
            page,
            pageSize,
            total);
    }

    public async Task<DeviceResponse> UpdateAsync(Guid id, UpdateDeviceRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var device = await GetExistingAsync(id, cancellationToken);
        device.Update(request.Name!, request.Brand!, request.State ?? device.State);
        await repository.SaveChangesAsync(cancellationToken);

        LogDeviceUpdated(logger, device.Id);
        return DeviceResponse.FromDomain(device);
    }

    public async Task<DeviceResponse> PatchAsync(Guid id, PatchDeviceRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var device = await GetExistingAsync(id, cancellationToken);
        device.Update(
            request.Name ?? device.Name,
            request.Brand ?? device.Brand,
            request.State ?? device.State);
        await repository.SaveChangesAsync(cancellationToken);

        LogDeviceUpdated(logger, device.Id);
        return DeviceResponse.FromDomain(device);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var device = await GetExistingAsync(id, cancellationToken);
        device.EnsureCanBeDeleted();

        repository.Remove(device);
        await repository.SaveChangesAsync(cancellationToken);

        LogDeviceDeleted(logger, id);
    }

    private async Task<Device> GetExistingAsync(Guid id, CancellationToken cancellationToken) =>
        await repository.GetByIdAsync(id, cancellationToken) ?? throw new NotFoundException(nameof(Device), id);

    [LoggerMessage(Level = LogLevel.Information, Message = "Device {DeviceId} created")]
    private static partial void LogDeviceCreated(ILogger logger, Guid deviceId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Device {DeviceId} updated")]
    private static partial void LogDeviceUpdated(ILogger logger, Guid deviceId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Device {DeviceId} deleted")]
    private static partial void LogDeviceDeleted(ILogger logger, Guid deviceId);
}
