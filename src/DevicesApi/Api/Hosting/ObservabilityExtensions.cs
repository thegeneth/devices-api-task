using DevicesApi.Application;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Context.Propagation;
using OpenTelemetry.Logs;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace DevicesApi.Api.Hosting;

/// <summary>
/// OpenTelemetry traces, metrics and logs, exported over OTLP. Enabled only when
/// <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set, so local runs and tests have no exporter overhead.
/// </summary>
internal static class ObservabilityExtensions
{
    public static WebApplicationBuilder AddObservability(this WebApplicationBuilder builder)
    {
        // Console logs carry the trace id too, so they can be correlated even without OTLP.
        builder.Logging.Configure(o => o.ActivityTrackingOptions = ActivityTrackingOptions.TraceId | ActivityTrackingOptions.SpanId);

        if (string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            return builder;
        }

        // GHSA-4625-4j76-fww9 affects the exporter's experimental disk retry; never allow it (see Directory.Packages.props).
        if (string.Equals(builder.Configuration["OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY"], "disk", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("OTLP disk retry is not supported (GHSA-4625-4j76-fww9). Unset OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY.");
        }

        // W3C trace context only. The SDK default also parses the `baggage` header, whose parser allocates
        // excessively on hostile input in OpenTelemetry.Api < 1.15.3 (GHSA-g94r-2vxg-569j). Baggage is not used.
        Sdk.SetDefaultTextMapPropagator(new TraceContextPropagator());

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(
                serviceName: builder.Configuration["OTEL_SERVICE_NAME"] ?? "devices-api",
                serviceVersion: typeof(Program).Assembly.GetName().Version?.ToString(),
                serviceInstanceId: Environment.MachineName))
            .WithTracing(tracing => tracing
                .SetSampler(new DropBackgroundDatabaseRootsSampler())
                .AddAspNetCoreInstrumentation(o => o.Filter = context => !context.Request.Path.StartsWithSegments("/health"))
                .AddNpgsql()
                .AddOtlpExporter())
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddRuntimeInstrumentation()
                .AddMeter(ApiMetrics.MeterName, "Npgsql")
                .AddOtlpExporter())
            .WithLogging(logging => logging.AddOtlpExporter(), options =>
            {
                options.IncludeFormattedMessage = true;
                options.IncludeScopes = true;
            });

        builder.Services.AddHostedService<InventoryMetricsService>();
        return builder;
    }
}

/// <summary>
/// Keeps every request trace but drops database spans that have no parent (background jobs) or
/// whose local parent was intentionally not recorded (such as <c>/health/ready</c> probes).
/// </summary>
internal sealed class DropBackgroundDatabaseRootsSampler : Sampler
{
    public override SamplingResult ShouldSample(in SamplingParameters samplingParameters)
    {
        if (samplingParameters.Kind == System.Diagnostics.ActivityKind.Client)
        {
            var parent = samplingParameters.ParentContext;
            if (parent.TraceId == default
                || (!parent.IsRemote && (parent.TraceFlags & System.Diagnostics.ActivityTraceFlags.Recorded) == 0))
            {
                return new SamplingResult(SamplingDecision.Drop);
            }
        }

        return new SamplingResult(SamplingDecision.RecordAndSample);
    }
}

/// <summary>Refreshes the <c>devices.inventory</c> gauge from the database every 15 seconds.</summary>
internal sealed partial class InventoryMetricsService(
    IServiceScopeFactory scopeFactory,
    ApiMetrics metrics,
    ILogger<InventoryMetricsService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var repository = scope.ServiceProvider.GetRequiredService<IDeviceRepository>();
                metrics.SetInventory(await repository.CountByStateAsync(stoppingToken));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogRefreshFailed(logger, ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not refresh the device inventory metric")]
    private static partial void LogRefreshFailed(ILogger logger, Exception exception);
}
