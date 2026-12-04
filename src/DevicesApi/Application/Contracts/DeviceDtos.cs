using DevicesApi.Domain;

namespace DevicesApi.Application.Contracts;

/// <summary>Payload to create a device.</summary>
/// <param name="Name">Device name (required, max 200 characters).</param>
/// <param name="Brand">Device brand (required, max 100 characters).</param>
/// <param name="State">Initial state; defaults to <c>available</c> when omitted.</param>
public sealed record CreateDeviceRequest(string? Name, string? Brand, DeviceState? State);

/// <summary>Payload for a full update (PUT). Every field is required.</summary>
public sealed record UpdateDeviceRequest(string? Name, string? Brand, DeviceState? State);

/// <summary>Payload for a partial update (PATCH). Omitted (or null) fields are left unchanged.</summary>
public sealed record PatchDeviceRequest(string? Name, string? Brand, DeviceState? State);

/// <summary>Device representation returned by the API.</summary>
public sealed record DeviceResponse(Guid Id, string Name, string Brand, DeviceState State, DateTimeOffset CreationTime)
{
    public static DeviceResponse FromDomain(Device device) =>
        new(device.Id, device.Name, device.Brand, device.State, device.CreationTime);
}

/// <summary>Filters and paging options for listing devices.</summary>
public sealed record DeviceQuery(string? Brand, DeviceState? State, int Page, int PageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
}
