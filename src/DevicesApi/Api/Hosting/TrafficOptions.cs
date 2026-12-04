namespace DevicesApi.Api.Hosting;

/// <summary>Limits that protect the service from abusive or runaway clients.</summary>
public sealed class TrafficOptions
{
    public const string SectionName = "Traffic";

    /// <summary>Requests allowed per client IP per window (0 disables rate limiting).</summary>
    public int RateLimitPermits { get; set; } = 300;

    public TimeSpan RateLimitWindow { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Upper bound for the time spent handling a request.</summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Maximum request body size in bytes. Device payloads are tiny.</summary>
    public long MaxRequestBodyBytes { get; set; } = 32 * 1024;

    /// <summary>Trust X-Forwarded-For/Proto from the reverse proxy (enable only behind one).</summary>
    public bool TrustForwardedHeaders { get; set; }

    /// <summary>Add an X-Instance-Id response header (useful to observe load balancing; off by default).</summary>
    public bool ExposeInstanceId { get; set; }
}
