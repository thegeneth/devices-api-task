using System.Text.Json;
using System.Text.Json.Serialization;
using DevicesApi.Api;
using DevicesApi.Api.Endpoints;
using DevicesApi.Api.ErrorHandling;
using DevicesApi.Application;
using DevicesApi.Application.Validation;
using DevicesApi.Infrastructure;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// --- Serialization: enums as kebab-case strings ("in-use"), numbers rejected.
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(
        new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower, allowIntegerValues: false)));

// Always surface binding errors (malformed JSON, bad enum values) as problem details.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

// --- Error handling (RFC 9457 problem details).
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// --- Application & infrastructure.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<IDeviceService, DeviceService>();
builder.Services.AddValidatorsFromAssemblyContaining<CreateDeviceRequestValidator>(includeInternalTypes: true);
builder.Services.AddPersistence(builder.Configuration);

// --- API documentation.
builder.Services.AddOpenApi(options => options.AddDocumentTransformer((document, _, _) =>
{
    document.Info.Title = "Devices API";
    document.Info.Version = "v1";
    document.Info.Description =
        "REST API to persist and manage device resources. " +
        "Business rules: creation time is immutable; name and brand cannot be updated while a device is in use; " +
        "in-use devices cannot be deleted. Errors are returned as RFC 9457 problem details.";
    return Task.CompletedTask;
}));

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Configuration.GetValue("OpenApi:Enabled", defaultValue: true))
{
    app.MapOpenApi();                       // /openapi/v1.json
    app.MapScalarApiReference(options =>    // /scalar/v1
        options.WithTitle("Devices API"));
    app.MapGet("/", () => Results.Redirect("/scalar/v1")).ExcludeFromDescription();
}

app.MapDeviceEndpoints();

// Liveness: process is up. Readiness: database is reachable.
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });

await app.ApplyMigrationsAsync();
await app.RunAsync();

/// <summary>Entry point; partial so integration tests can reference it via WebApplicationFactory.</summary>
public partial class Program;
