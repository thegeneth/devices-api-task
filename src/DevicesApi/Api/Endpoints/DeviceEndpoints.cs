using DevicesApi.Application;
using DevicesApi.Application.Contracts;
using DevicesApi.Domain;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;

namespace DevicesApi.Api.Endpoints;

/// <summary>HTTP surface of the Devices API (minimal APIs).</summary>
public static class DeviceEndpoints
{
    public const string BasePath = "/api/v1/devices";
    private const string GetByIdRouteName = "GetDeviceById";

    public static IEndpointRouteBuilder MapDeviceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(BasePath).WithTags("Devices");

        group.MapPost("/", CreateAsync)
            .WithName("CreateDevice")
            .WithSummary("Create a device")
            .WithDescription("Creates a device. `state` is optional and defaults to `available`. The creation time is set by the server.")
            .WithValidation<CreateDeviceRequest>();

        group.MapGet("/", ListAsync)
            .WithName("ListDevices")
            .WithSummary("List devices")
            .WithDescription(
                "Returns a page of devices ordered by creation time (newest first). " +
                "Filter by `brand` (case-insensitive exact match) and/or `state` (`available`, `in-use`, `inactive`).");

        group.MapGet("/{id:guid}", GetByIdAsync)
            .WithName(GetByIdRouteName)
            .WithSummary("Get a device by id")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{id:guid}", UpdateAsync)
            .WithName("UpdateDevice")
            .WithSummary("Fully update a device")
            .WithDescription(
                "Replaces name, brand and state (all required). The creation time is immutable. " +
                "Name and brand cannot change while the device is `in-use` (409).")
            .WithValidation<UpdateDeviceRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPatch("/{id:guid}", PatchAsync)
            .WithName("PatchDevice")
            .WithSummary("Partially update a device")
            .WithDescription(
                "Updates only the supplied fields (null/omitted fields are unchanged). " +
                "Name and brand cannot change while the device is `in-use` (409).")
            .WithValidation<PatchDeviceRequest>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", DeleteAsync)
            .WithName("DeleteDevice")
            .WithSummary("Delete a device")
            .WithDescription("Deletes a device. Devices that are `in-use` cannot be deleted (409).")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return app;
    }

    private static async Task<CreatedAtRoute<DeviceResponse>> CreateAsync(
        CreateDeviceRequest request,
        IDeviceService service,
        CancellationToken cancellationToken)
    {
        var device = await service.CreateAsync(request, cancellationToken);
        return TypedResults.CreatedAtRoute(device, GetByIdRouteName, new { id = device.Id });
    }

    private static async Task<Results<Ok<PagedResult<DeviceResponse>>, ValidationProblem>> ListAsync(
        IDeviceService service,
        IValidator<DeviceQuery> validator,
        CancellationToken cancellationToken,
        string? brand = null,
        string? state = null,
        int page = 1,
        int pageSize = DeviceQuery.DefaultPageSize)
    {
        DeviceState? parsedState = null;
        if (state is not null)
        {
            if (!DeviceStateNames.TryParse(state, out var value))
            {
                return TypedResults.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["state"] = [$"'{state}' is not a valid state. Allowed values: {string.Join(", ", DeviceStateNames.All)}."],
                });
            }

            parsedState = value;
        }

        var query = new DeviceQuery(brand, parsedState, page, pageSize);
        var validation = await validator.ValidateAsync(query, cancellationToken);
        if (!validation.IsValid)
        {
            return TypedResults.ValidationProblem(validation.ToDictionary());
        }

        return TypedResults.Ok(await service.ListAsync(query, cancellationToken));
    }

    private static async Task<Ok<DeviceResponse>> GetByIdAsync(Guid id, IDeviceService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.GetByIdAsync(id, cancellationToken));

    private static async Task<Ok<DeviceResponse>> UpdateAsync(
        Guid id,
        UpdateDeviceRequest request,
        IDeviceService service,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.UpdateAsync(id, request, cancellationToken));

    private static async Task<Ok<DeviceResponse>> PatchAsync(
        Guid id,
        PatchDeviceRequest request,
        IDeviceService service,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.PatchAsync(id, request, cancellationToken));

    private static async Task<NoContent> DeleteAsync(Guid id, IDeviceService service, CancellationToken cancellationToken)
    {
        await service.DeleteAsync(id, cancellationToken);
        return TypedResults.NoContent();
    }
}
