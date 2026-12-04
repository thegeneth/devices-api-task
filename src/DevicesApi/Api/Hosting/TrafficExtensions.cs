using System.Globalization;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace DevicesApi.Api.Hosting;

/// <summary>Everything needed to run several stateless replicas behind a load balancer.</summary>
internal static class TrafficExtensions
{
    public static WebApplicationBuilder AddTrafficManagement(this WebApplicationBuilder builder)
    {
        var options = builder.Configuration.GetSection(TrafficOptions.SectionName).Get<TrafficOptions>() ?? new TrafficOptions();
        builder.Services.AddOptions<TrafficOptions>().BindConfiguration(TrafficOptions.SectionName);

        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.Limits.MaxRequestBodySize = options.MaxRequestBodyBytes;
            kestrel.AddServerHeader = false;
        });

        // Behind a proxy the client address arrives in X-Forwarded-For; the proxy runs on a private network.
        builder.Services.Configure<ForwardedHeadersOptions>(o =>
        {
            o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            o.KnownNetworks.Clear();
            o.KnownProxies.Clear();
            o.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse("10.0.0.0"), 8));
            o.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse("172.16.0.0"), 12));
            o.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Parse("192.168.0.0"), 16));
        });

        builder.Services.AddRequestTimeouts(o => o.DefaultPolicy = new Microsoft.AspNetCore.Http.Timeouts.RequestTimeoutPolicy
        {
            Timeout = options.RequestTimeout,
            TimeoutStatusCode = StatusCodes.Status503ServiceUnavailable,
        });

        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.OnRejected = WriteRateLimitedAsync;
            if (options.RateLimitPermits > 0)
            {
                // Per instance and per client IP. A shared (e.g. Redis-backed) limiter would be needed for a global quota.
                o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                    RateLimitPartition.GetFixedWindowLimiter(
                        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = options.RateLimitPermits,
                            Window = options.RateLimitWindow,
                            QueueLimit = 0,
                        }));
            }
        });

        // Graceful shutdown: report "not ready" as soon as shutdown starts so the load balancer stops
        // routing new requests, then let in-flight requests finish.
        builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(25));
        builder.Services.AddHealthChecks().AddCheck<ShutdownHealthCheck>("shutdown", tags: ["ready"]);

        return builder;
    }

    public static WebApplication UseTrafficManagement(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<IOptions<TrafficOptions>>().Value;

        if (options.TrustForwardedHeaders)
        {
            app.UseForwardedHeaders();
        }

        if (options.ExposeInstanceId)
        {
            var instance = Environment.MachineName;
            app.Use((context, next) =>
            {
                context.Response.Headers["X-Instance-Id"] = instance;
                return next(context);
            });
        }

        // Kestrel enforces MaxRequestBodySize while streaming; rejecting a declared oversize body up front
        // also covers other servers and avoids reading it at all.
        app.Use(async (context, next) =>
        {
            if (context.Request.ContentLength > options.MaxRequestBodyBytes)
            {
                throw new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge);
            }

            await next(context);
        });

        app.UseRateLimiter();
        app.UseRequestTimeouts();
        return app;
    }

    private static async ValueTask WriteRateLimitedAsync(OnRejectedContext context, CancellationToken cancellationToken)
    {
        var http = context.HttpContext;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            http.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        }

        var problems = http.RequestServices.GetRequiredService<IProblemDetailsService>();
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = http,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status429TooManyRequests,
                Title = "Too many requests.",
                Detail = "Rate limit exceeded. Retry after the number of seconds in the Retry-After header.",
            },
        });
    }
}

/// <summary>Unhealthy once the host starts stopping, so readiness probes drain traffic first.</summary>
internal sealed class ShutdownHealthCheck(IHostApplicationLifetime lifetime) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(lifetime.ApplicationStopping.IsCancellationRequested
            ? HealthCheckResult.Unhealthy("Shutting down.")
            : HealthCheckResult.Healthy());
}
