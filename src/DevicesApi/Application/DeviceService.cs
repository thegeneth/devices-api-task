using System.Security.Cryptography;
using System.Text.Json;
using DevicesApi.Application.Contracts;
using DevicesApi.Application.Exceptions;
using DevicesApi.Domain;

namespace DevicesApi.Application;

/// <summary>
/// Orchestrates device use cases. Business rules live in the <see cref="Device"/> aggregate;
/// this class loads/saves aggregates, checks preconditions and maps to contracts.
/// </summary>
public sealed partial class DeviceService(
    IDeviceRepository repository,
    IIdempotencyStore idempotencyStore,
    TimeProvider timeProvider,
    ILogger<DeviceService> logger) : IDeviceService
{
    internal const string CreateIdempotencyScope = "devices.create";

    public async Task<CreateDeviceResult> CreateAsync(
        CreateDeviceRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken,
        string? clientId = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (idempotencyKey is null)
        {
            return new CreateDeviceResult(await CreateCoreAsync(request, cancellationToken), Replayed: false);
        }

        // Isolate idempotency keys per authenticated client so one client cannot probe or replay another's keys.
        var scope = string.IsNullOrWhiteSpace(clientId)
            ? CreateIdempotencyScope
            : $"{CreateIdempotencyScope}:{clientId}";

        var (stored, replayed) = await idempotencyStore.ExecuteAsync(
            scope,
            idempotencyKey,
            HashRequest(request),
            async ct =>
            {
                var device = await CreateCoreAsync(request, ct);
                return new StoredCreateResponse(device, device.Version);
            },
            cancellationToken);

        if (replayed)
        {
            LogIdempotentReplay(logger, stored.Device.Id);
        }

        return new CreateDeviceResult(stored.Device with { Version = stored.Version }, replayed);
    }

    public async Task<DeviceResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken)
    {
        var device = await repository.FindAsync(id, cancellationToken) ?? throw new NotFoundException(nameof(Device), id);
        return DeviceResponse.FromDomain(device);
    }

    public async Task<PagedResult<DeviceResponse>> ListAsync(DeviceQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var page = Math.Clamp(query.Page, 1, DeviceQuery.MaxPage);
        var pageSize = Math.Clamp(query.PageSize, 1, DeviceQuery.MaxPageSize);
        var brand = string.IsNullOrWhiteSpace(query.Brand) ? null : query.Brand.Trim();

        var (items, total) = await repository.ListAsync(brand, query.State, page, pageSize, cancellationToken);

        return new PagedResult<DeviceResponse>(
            items.Select(DeviceResponse.FromDomain).ToList(),
            page,
            pageSize,
            total);
    }

    public async Task<IReadOnlyList<DeviceStateChangeResponse>> GetStateHistoryAsync(Guid id, CancellationToken cancellationToken)
    {
        _ = await repository.FindAsync(id, cancellationToken) ?? throw new NotFoundException(nameof(Device), id);
        var history = await repository.GetStateHistoryAsync(id, cancellationToken);
        return history.Select(h => new DeviceStateChangeResponse(h.FromState, h.ToState, h.OccurredAt)).ToList();
    }

    public async Task<DeviceResponse> UpdateAsync(
        Guid id,
        UpdateDeviceRequest request,
        VersionPrecondition? precondition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Full-update semantics hold even if a caller bypasses the HTTP validator.
        var state = request.State ?? throw new DomainValidationException(nameof(Device.State), "State is required for a full update.");

        var device = await LoadForUpdateAsync(id, precondition, cancellationToken);
        EnsureReadOnlyFieldsUnchanged(device, request.Id, request.CreationTime);

        var changed = device.Update(request.Name!, request.Brand!, state, timeProvider.GetUtcNow());
        await SaveAsync(precondition, cancellationToken);

        if (changed)
        {
            LogDeviceUpdated(logger, device.Id);
        }

        return DeviceResponse.FromDomain(device);
    }

    public async Task<DeviceResponse> PatchAsync(
        Guid id,
        PatchDeviceRequest request,
        VersionPrecondition? precondition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var device = await LoadForUpdateAsync(id, precondition, cancellationToken);
        EnsureReadOnlyFieldsUnchanged(device, request.Id, request.CreationTime);

        var changed = device.Update(
            request.Name ?? device.Name,
            request.Brand ?? device.Brand,
            request.State ?? device.State,
            timeProvider.GetUtcNow());
        await SaveAsync(precondition, cancellationToken);

        if (changed)
        {
            LogDeviceUpdated(logger, device.Id);
        }

        return DeviceResponse.FromDomain(device);
    }

    public async Task DeleteAsync(Guid id, VersionPrecondition? precondition, CancellationToken cancellationToken)
    {
        var device = await LoadForUpdateAsync(id, precondition, cancellationToken);
        device.EnsureCanBeDeleted();

        repository.Remove(device);
        await SaveAsync(precondition, cancellationToken);

        LogDeviceDeleted(logger, id);
    }

    private async Task<DeviceResponse> CreateCoreAsync(CreateDeviceRequest request, CancellationToken cancellationToken)
    {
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

    private async Task<Device> LoadForUpdateAsync(Guid id, VersionPrecondition? precondition, CancellationToken cancellationToken)
    {
        var device = await repository.GetForUpdateAsync(id, cancellationToken) ?? throw new NotFoundException(nameof(Device), id);
        if (precondition is not null && !precondition.IsSatisfiedBy(device.Version))
        {
            throw new PreconditionFailedException();
        }

        return device;
    }

    private async Task SaveAsync(VersionPrecondition? precondition, CancellationToken cancellationToken)
    {
        try
        {
            await repository.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException) when (precondition is not null)
        {
            // The client sent If-Match and the row changed between our read and write: report it as a failed precondition.
            throw new PreconditionFailedException();
        }
    }

    private static void EnsureReadOnlyFieldsUnchanged(Device device, Guid? id, DateTimeOffset? creationTime)
    {
        if (id is not null && id != device.Id)
        {
            throw new DomainValidationException(nameof(Device.Id), "Id is read-only and must match the resource being updated.");
        }

        if (creationTime is not null && creationTime.Value.ToUniversalTime() != device.CreationTime)
        {
            throw new DomainValidationException(nameof(Device.CreationTime), "CreationTime is read-only and cannot be updated.");
        }
    }

    private static string HashRequest(CreateDeviceRequest request) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(request)));

    /// <summary>What is persisted for an idempotent create, so a replay can return the same body and ETag.</summary>
    internal sealed record StoredCreateResponse(DeviceResponse Device, uint Version);

    [LoggerMessage(Level = LogLevel.Information, Message = "Device {DeviceId} created")]
    private static partial void LogDeviceCreated(ILogger logger, Guid deviceId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Device {DeviceId} updated")]
    private static partial void LogDeviceUpdated(ILogger logger, Guid deviceId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Device {DeviceId} deleted")]
    private static partial void LogDeviceDeleted(ILogger logger, Guid deviceId);

    [LoggerMessage(Level = LogLevel.Information, Message = "Create request for device {DeviceId} replayed from idempotency key")]
    private static partial void LogIdempotentReplay(ILogger logger, Guid deviceId);
}
