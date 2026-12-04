using System.ComponentModel;
using DevicesApi.Api.Http;
using DevicesApi.Application;
using DevicesApi.Application.Contracts;
using FluentValidation;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace DevicesApi.Api.Endpoints;

/// <summary>HTTP surface of the Devices API (minimal APIs).</summary>
public static class DeviceEndpoints
{
    public const string BasePath = "/api/v1/devices";
    private const string GetByIdRouteName = "GetDeviceById";

    public static IEndpointRouteBuilder MapDeviceEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup(BasePath)
            .WithTags("Devices")
            .RequireAuthorization(Security.ApiKeyAuthenticationExtensions.PolicyName)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/", CreateAsync)
            .WithName("CreateDevice")
            .WithSummary("Create a device")
            .WithDescription(
                "Creates a device. `state` is optional and defaults to `available`; `id` and `creationTime` are set by the server. " +
                "Send an `Idempotency-Key` header to make retries safe: repeating the request with the same key and body returns " +
                "the original response (with `Idempotent-Replayed: true`) instead of creating a duplicate; reusing a key with a " +
                "different body returns 422. Keys are kept for 24 hours.")
            .WithValidation<CreateDeviceRequest>()
            .WithJsonBodyLimits()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

        group.MapGet("/", ListAsync)
            .WithName("ListDevices")
            .WithSummary("List devices")
            .WithDescription(
                "Returns a page of devices ordered by creation time (newest first). " +
                "Filter by `brand` (case-insensitive exact match) and/or `state` (`available`, `in-use`, `inactive`). " +
                "Without filters this returns all devices, page by page.")
            .WithValidation<DeviceListRequest>();

        group.MapGet("/{id:guid}", GetByIdAsync)
            .WithName(GetByIdRouteName)
            .WithSummary("Get a device by id")
            .WithDescription("Returns the device with an `ETag` header. Send it back in `If-None-Match` to get `304 Not Modified` when unchanged.")
            .Produces(StatusCodes.Status304NotModified)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{id:guid}/history", GetHistoryAsync)
            .WithName("GetDeviceStateHistory")
            .WithSummary("Get the state history of a device")
            .WithDescription("Every state the device has been in, oldest first, starting with its initial state.")
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPut("/{id:guid}", UpdateAsync)
            .WithName("UpdateDevice")
            .WithSummary("Fully update a device")
            .WithDescription(
                "Replaces name, brand and state (all required). The creation time is immutable: it may be sent back unchanged, " +
                "any other value is rejected (400). Name and brand cannot change while the device is `in-use` (409). " +
                "Send `If-Match` with the device's ETag to avoid overwriting someone else's change (412 on mismatch).")
            .WithValidation<UpdateDeviceRequest>()
            .WithJsonBodyLimits()
            .WithConditionalResponses();

        group.MapPatch("/{id:guid}", PatchAsync)
            .WithName("PatchDevice")
            .WithSummary("Partially update a device")
            .WithDescription(
                "Updates only the supplied fields (null/omitted fields are unchanged). " +
                "Name and brand cannot change while the device is `in-use` (409); the rule is evaluated against the state " +
                "before the request, so release the device first, then rename it. Supports `If-Match` (412 on mismatch).")
            .WithValidation<PatchDeviceRequest>()
            .WithJsonBodyLimits()
            .WithConditionalResponses();

        group.MapDelete("/{id:guid}", DeleteAsync)
            .WithName("DeleteDevice")
            .WithSummary("Delete a device")
            .WithDescription("Deletes a device. Devices that are `in-use` cannot be deleted (409). Supports `If-Match` (412 on mismatch).")
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .WithConditionalResponses();

        return app;
    }

    private static async Task<Results<Created<DeviceResponse>, ProblemHttpResult>> CreateAsync(
        CreateDeviceRequest request,
        [FromHeader(Name = IdempotencyKeys.HeaderName), Description("Optional client-generated key (e.g. a UUID) that makes the request safe to retry.")] string? idempotencyKey,
        IDeviceService service,
        ApiMetrics metrics,
        LinkGenerator links,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (http.Request.Headers[IdempotencyKeys.HeaderName].Count > 1)
        {
            return BadHeader(IdempotencyKeys.HeaderName, "Only one Idempotency-Key header may be sent.");
        }

        if (idempotencyKey is not null && !IdempotencyKeys.IsValid(idempotencyKey))
        {
            return BadHeader(IdempotencyKeys.HeaderName, $"Must be 1-{IdempotencyKeys.MaxLength} printable ASCII characters.");
        }

        var clientId = http.User.Identity?.IsAuthenticated == true ? http.User.Identity.Name : null;
        var (device, replayed) = await service.CreateAsync(request, idempotencyKey, cancellationToken, clientId);

        ETags.Set(http.Response, device.Version);
        if (replayed)
        {
            http.Response.Headers[IdempotencyKeys.ReplayedHeaderName] = "true";
            metrics.IdempotentReplay();
        }

        var location = links.GetPathByName(GetByIdRouteName, new { id = device.Id });
        return TypedResults.Created(location, device);
    }

    private static async Task<Ok<PagedResult<DeviceResponse>>> ListAsync(
        [AsParameters] DeviceListRequest request,
        IDeviceService service,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ListAsync(request.ToQuery(), cancellationToken));

    private static async Task<Results<Ok<DeviceResponse>, StatusCodeHttpResult>> GetByIdAsync(
        Guid id,
        [FromHeader(Name = "If-None-Match"), Description("ETag from a previous response; 304 is returned if the device is unchanged.")] string? ifNoneMatch,
        IDeviceService service,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        var device = await service.GetByIdAsync(id, cancellationToken);
        ETags.Set(http.Response, device.Version);

        return ETags.IfNoneMatchHits(ifNoneMatch, device.Version)
            ? TypedResults.StatusCode(StatusCodes.Status304NotModified)
            : TypedResults.Ok(device);
    }

    private static async Task<Ok<IReadOnlyList<DeviceStateChangeResponse>>> GetHistoryAsync(
        Guid id,
        IDeviceService service,
        CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.GetStateHistoryAsync(id, cancellationToken));

    private static async Task<Results<Ok<DeviceResponse>, ProblemHttpResult>> UpdateAsync(
        Guid id,
        UpdateDeviceRequest request,
        [FromHeader(Name = "If-Match"), Description("ETag of the version being replaced.")] string? ifMatch,
        IDeviceService service,
        IOptions<ConcurrencyOptions> concurrency,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!TryGetPrecondition(ifMatch, concurrency.Value, out var precondition, out var problem))
        {
            return problem;
        }

        var device = await service.UpdateAsync(id, request, precondition, cancellationToken);
        ETags.Set(http.Response, device.Version);
        return TypedResults.Ok(device);
    }

    private static async Task<Results<Ok<DeviceResponse>, ProblemHttpResult>> PatchAsync(
        Guid id,
        PatchDeviceRequest request,
        [FromHeader(Name = "If-Match"), Description("ETag of the version being modified.")] string? ifMatch,
        IDeviceService service,
        IOptions<ConcurrencyOptions> concurrency,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!TryGetPrecondition(ifMatch, concurrency.Value, out var precondition, out var problem))
        {
            return problem;
        }

        var device = await service.PatchAsync(id, request, precondition, cancellationToken);
        ETags.Set(http.Response, device.Version);
        return TypedResults.Ok(device);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        Guid id,
        [FromHeader(Name = "If-Match"), Description("ETag of the version being deleted.")] string? ifMatch,
        IDeviceService service,
        IOptions<ConcurrencyOptions> concurrency,
        CancellationToken cancellationToken)
    {
        if (!TryGetPrecondition(ifMatch, concurrency.Value, out var precondition, out var problem))
        {
            return problem;
        }

        await service.DeleteAsync(id, precondition, cancellationToken);
        return TypedResults.NoContent();
    }

    private static bool TryGetPrecondition(
        string? ifMatch,
        ConcurrencyOptions options,
        out VersionPrecondition? precondition,
        out ProblemHttpResult problem)
    {
        problem = null!;
        if (string.IsNullOrWhiteSpace(ifMatch) && options.RequireIfMatch)
        {
            precondition = null;
            problem = TypedResults.Problem(
                statusCode: StatusCodes.Status428PreconditionRequired,
                title: "Precondition required.",
                detail: "Send the device's current ETag in the If-Match header.");
            return false;
        }

        if (!ETags.TryParseIfMatch(ifMatch, out precondition))
        {
            problem = BadHeader("If-Match", "Must be '*' or a list of entity tags, e.g. \"42\".");
            return false;
        }

        return true;
    }

    private static ProblemHttpResult BadHeader(string header, string message) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "Invalid request header.",
            detail: $"{header}: {message}");

    // Bodies larger than the configured limit (413) or not JSON (415) are rejected before validation.
    private static RouteHandlerBuilder WithJsonBodyLimits(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status413PayloadTooLarge)
            .ProducesProblem(StatusCodes.Status415UnsupportedMediaType);

    private static RouteHandlerBuilder WithConditionalResponses(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .ProducesProblem(StatusCodes.Status428PreconditionRequired);
}
