using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using DevicesApi.Domain;
using Microsoft.AspNetCore.Mvc;

namespace DevicesApi.Application.Contracts;

/// <summary>Payload to create a device.</summary>
/// <param name="Name">Device name (max 200 characters).</param>
/// <param name="Brand">Device brand (max 100 characters).</param>
/// <param name="State">Initial state; defaults to <c>available</c> when omitted.</param>
public sealed record CreateDeviceRequest(
    [property: Required, Description("Device name (max 200 characters).")] string? Name,
    [property: Required, Description("Device brand (max 100 characters).")] string? Brand,
    [property: Description("Initial state. Defaults to `available`.")] DeviceState? State = null);

/// <summary>Payload for a full update (PUT). Name, brand and state are required.</summary>
public sealed record UpdateDeviceRequest(
    [property: Required, Description("Device name (max 200 characters).")] string? Name,
    [property: Required, Description("Device brand (max 100 characters).")] string? Brand,
    [property: Required, Description("Device state.")] DeviceState? State,
    [property: Description("Read-only. Accepted so a client can send back a fetched representation; must match the stored value.")] Guid? Id = null,
    [property: Description("Read-only. Accepted so a client can send back a fetched representation; must match the stored value.")] DateTimeOffset? CreationTime = null,
    [property: Description("Read-only and ignored (maintained by the server).")] DateTimeOffset? UpdatedAt = null);

/// <summary>Payload for a partial update (PATCH). Omitted (or null) fields are left unchanged.</summary>
public sealed record PatchDeviceRequest(
    [property: Description("New name (max 200 characters).")] string? Name = null,
    [property: Description("New brand (max 100 characters).")] string? Brand = null,
    [property: Description("New state.")] DeviceState? State = null,
    [property: Description("Read-only. Must match the stored value when sent.")] Guid? Id = null,
    [property: Description("Read-only. Must match the stored value when sent.")] DateTimeOffset? CreationTime = null,
    [property: Description("Read-only and ignored (maintained by the server).")] DateTimeOffset? UpdatedAt = null);

/// <summary>Device representation returned by the API.</summary>
public sealed record DeviceResponse(
    Guid Id,
    string Name,
    string Brand,
    DeviceState State,
    DateTimeOffset CreationTime,
    DateTimeOffset UpdatedAt)
{
    /// <summary>Concurrency version, exposed as the <c>ETag</c> header rather than in the body.</summary>
    [JsonIgnore]
    public uint Version { get; init; }

    public static DeviceResponse FromDomain(Device device) =>
        new(device.Id, device.Name, device.Brand, device.State, device.CreationTime, device.UpdatedAt)
        {
            Version = device.Version,
        };
}

/// <summary>An entry of a device's state history.</summary>
public sealed record DeviceStateChangeResponse(DeviceState? FromState, DeviceState ToState, DateTimeOffset ChangedAt);

/// <summary>Raw query string of the list endpoint (validated before it is turned into a <see cref="DeviceQuery"/>).</summary>
public sealed record DeviceListRequest(
    [property: FromQuery(Name = "brand"), Description("Case-insensitive exact brand match.")] string? Brand = null,
    [property: FromQuery(Name = "state"), Description("One of `available`, `in-use`, `inactive`.")] string? State = null,
    [property: FromQuery(Name = "page"), Description("1-based page number.")] int Page = 1,
    [property: FromQuery(Name = "pageSize"), Description("Page size (1-100).")] int PageSize = DeviceQuery.DefaultPageSize)
{
    public DeviceQuery ToQuery() => new(
        string.IsNullOrWhiteSpace(Brand) ? null : Brand.Trim(),
        State is null ? null : DeviceStateNames.Parse(State),
        Page,
        PageSize);
}

/// <summary>Validated filters and paging options for listing devices.</summary>
public sealed record DeviceQuery(string? Brand, DeviceState? State, int Page, int PageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const int MaxPage = 1_000_000;
}

/// <summary>Outcome of a create request, telling whether it was replayed from an idempotency key.</summary>
public sealed record CreateDeviceResult(DeviceResponse Device, bool Replayed);
