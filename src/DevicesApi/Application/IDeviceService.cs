using DevicesApi.Application.Contracts;

namespace DevicesApi.Application;

/// <summary>
/// Use cases exposed by the Devices API. <c>precondition</c> parameters carry an optional
/// <c>If-Match</c> precondition; when supplied and stale, <see cref="Exceptions.PreconditionFailedException"/> is thrown.
/// </summary>
public interface IDeviceService
{
    Task<CreateDeviceResult> CreateAsync(
        CreateDeviceRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken,
        string? clientId = null);

    Task<DeviceResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken);

    Task<PagedResult<DeviceResponse>> ListAsync(DeviceQuery query, CancellationToken cancellationToken);

    Task<IReadOnlyList<DeviceStateChangeResponse>> GetStateHistoryAsync(Guid id, CancellationToken cancellationToken);

    Task<DeviceResponse> UpdateAsync(Guid id, UpdateDeviceRequest request, VersionPrecondition? precondition, CancellationToken cancellationToken);

    Task<DeviceResponse> PatchAsync(Guid id, PatchDeviceRequest request, VersionPrecondition? precondition, CancellationToken cancellationToken);

    Task DeleteAsync(Guid id, VersionPrecondition? precondition, CancellationToken cancellationToken);
}
