using System.Text.Json;
using DevicesApi.Application.Exceptions;
using DevicesApi.Domain;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace DevicesApi.Api.ErrorHandling;

/// <summary>
/// Translates exceptions into RFC 9457 problem details responses.
/// Known business errors map to 4xx; anything else is logged and returned as an opaque 500.
/// </summary>
internal sealed partial class GlobalExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ApiMetrics metrics,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    /// <summary>Non-standard but widely used status for "client closed request".</summary>
    public const int ClientClosedRequest = 499;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            // The client went away: nobody will read a response and it is not a server error.
            httpContext.Response.StatusCode = ClientClosedRequest;
            return true;
        }

        var problem = Map(exception);
        if (problem is null)
        {
            LogUnhandled(logger, exception);
            problem = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "An unexpected error occurred.",
            };
        }

        Record(exception);
        httpContext.Response.StatusCode = problem.Status!.Value;
        return await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            ProblemDetails = problem,
            Exception = exception,
        });
    }

    private static ProblemDetails? Map(Exception exception) => exception switch
    {
        DomainValidationException e => new ValidationProblemDetails(
            new Dictionary<string, string[]> { [JsonNamingPolicy.CamelCase.ConvertName(e.PropertyName)] = [e.Message] })
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "One or more validation errors occurred.",
        },
        BadHttpRequestException e => FromBadRequest(e),
        NotFoundException e => Problem(StatusCodes.Status404NotFound, "Resource not found.", e.Message),
        DeviceInUseException e => WithRule(Problem(StatusCodes.Status409Conflict, "The device is in use.", e.Message), e.Rule),
        ConcurrencyConflictException e => Problem(
            StatusCodes.Status409Conflict,
            "Concurrent modification.",
            $"{e.Message} Reload it and try again, or use If-Match to make the update conditional."),
        PreconditionFailedException e => Problem(StatusCodes.Status412PreconditionFailed, "Precondition failed.", e.Message),
        IdempotencyKeyReusedException e => Problem(StatusCodes.Status422UnprocessableEntity, "Idempotency key reused.", e.Message),
        _ => null,
    };

    private static ProblemDetails FromBadRequest(BadHttpRequestException exception)
    {
        // Never echo framework messages: they can contain CLR type and parameter names.
        var (title, detail) = exception.StatusCode switch
        {
            StatusCodes.Status413PayloadTooLarge => ("Payload too large.", "The request body exceeds the allowed size."),
            StatusCodes.Status415UnsupportedMediaType => ("Unsupported media type.", "Send the body as application/json."),
            _ when exception.InnerException is JsonException => (
                "The request body is invalid.",
                "The body is not valid JSON, contains unknown properties, or has values of the wrong type (states must be 'available', 'in-use' or 'inactive')."),
            _ => ("The request is invalid.", "One or more request values could not be read. Check the route, query string and headers."),
        };

        return Problem(exception.StatusCode, title, detail);
    }

    private static ProblemDetails Problem(int status, string title, string detail) =>
        new() { Status = status, Title = title, Detail = detail };

    private static ProblemDetails WithRule(ProblemDetails problem, DomainRule rule)
    {
        problem.Extensions["rule"] = JsonNamingPolicy.KebabCaseLower.ConvertName(rule.ToString());
        return problem;
    }

    private void Record(Exception exception)
    {
        switch (exception)
        {
            case DeviceInUseException e:
                metrics.RuleViolation(e.Rule);
                break;
            case ConcurrencyConflictException or PreconditionFailedException:
                metrics.ConcurrencyConflict();
                break;
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled exception while processing the request")]
    private static partial void LogUnhandled(ILogger logger, Exception exception);
}
