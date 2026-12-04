using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevicesApi.Api;
using DevicesApi.Api.Endpoints;
using DevicesApi.Api.ErrorHandling;
using DevicesApi.Api.Hosting;
using DevicesApi.Api.Http;
using DevicesApi.Api.OpenApi;
using DevicesApi.Api.Security;
using DevicesApi.Application;
using DevicesApi.Application.Validation;
using DevicesApi.Infrastructure;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

// --- Serialization: states as canonical strings ("in-use"); numbers and unknown properties rejected.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new DeviceStateJsonConverter());
    options.SerializerOptions.UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow;
});

// Always surface binding errors (malformed JSON, bad enum values) as problem details.
builder.Services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);

// Validation errors are keyed by the JSON (camelCase) property name the client actually sent.
ValidatorOptions.Global.PropertyNameResolver = (_, member, _) =>
    member is null ? null : JsonNamingPolicy.CamelCase.ConvertName(member.Name);

// --- Error handling (RFC 9457 problem details).
// traceId is the W3C trace id, so a client-reported error leads straight to its trace and logs.
builder.Services.AddProblemDetails(options =>
    options.CustomizeProblemDetails = context =>
        context.ProblemDetails.Extensions["traceId"] =
            Activity.Current?.TraceId.ToHexString() ?? context.HttpContext.TraceIdentifier);
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// --- Application & infrastructure.
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ApiMetrics>();
builder.Services.AddScoped<IDeviceService, DeviceService>();
builder.Services.AddValidatorsFromAssemblyContaining<CreateDeviceRequestValidator>(includeInternalTypes: true);
builder.Services.AddOptions<ConcurrencyOptions>().BindConfiguration(ConcurrencyOptions.SectionName);
builder.Services.AddPersistence(builder.Configuration);

// --- Telemetry (OpenTelemetry over OTLP when OTEL_EXPORTER_OTLP_ENDPOINT is set).
builder.AddObservability();

// --- Running as one of many replicas: limits, timeouts, proxy headers, graceful shutdown.
builder.AddTrafficManagement();

// --- Security: optional API-key authentication (off by default).
builder.AddApiKeyAuthentication();

// --- API documentation.
builder.Services.AddDevicesOpenApi();

var app = builder.Build();

app.UseTrustedForwardedHeaders();
app.UseSecurityHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseTrafficManagement();
app.UseAuthentication();
app.UseAuthorization();

if (app.Configuration.GetValue("OpenApi:Enabled", defaultValue: false))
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
