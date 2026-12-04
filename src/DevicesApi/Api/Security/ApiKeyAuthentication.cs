using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace DevicesApi.Api.Security;

public sealed class ApiKeyOptions
{
    public const string SectionName = "Authentication";

    /// <summary>When false (default) the API is open, as the challenge does not define consumers.</summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Accepted keys, stored as lowercase hex SHA-256 hashes (never the keys themselves), keyed by client name.
    /// Generate with: <c>printf %s "$KEY" | sha256sum</c>.
    /// </summary>
    public Dictionary<string, string> KeyHashes { get; set; } = [];
}

/// <summary>Authenticates clients with an <c>X-Api-Key</c> header compared in constant time against stored hashes.</summary>
internal sealed partial class ApiKeyAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptionsMonitor<ApiKeyOptions> apiKeys) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";
    public const string HeaderName = "X-Api-Key";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue(HeaderName, out var values) || string.IsNullOrEmpty(values.ToString()))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var presented = SHA256.HashData(Encoding.UTF8.GetBytes(values.ToString()));
        foreach (var (client, hash) in apiKeys.CurrentValue.KeyHashes)
        {
            if (TryParseHash(hash, out var expected) && CryptographicOperations.FixedTimeEquals(presented, expected))
            {
                var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, client)], SchemeName);
                return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
            }
        }

        LogInvalidApiKey(Logger, Context.Connection.RemoteIpAddress?.ToString() ?? "unknown", Request.Path.Value ?? "/");
        return Task.FromResult(AuthenticateResult.Fail("Invalid API key."));
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Rejected invalid API key from {RemoteIp} on {Path}")]
    private static partial void LogInvalidApiKey(ILogger logger, string remoteIp, string path);

    protected override async Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = $"{SchemeName} header=\"{HeaderName}\"";
        await Context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = Context,
            ProblemDetails = { Status = StatusCodes.Status401Unauthorized, Title = "Authentication required.", Detail = $"Send a valid API key in the {HeaderName} header." },
        });
    }

    internal static bool TryParseHash(string hex, out byte[] hash)
    {
        try
        {
            hash = Convert.FromHexString(hex);
            return hash.Length == SHA256.HashSizeInBytes;
        }
        catch (FormatException)
        {
            hash = [];
            return false;
        }
    }
}

internal static class ApiKeyAuthenticationExtensions
{
    public const string PolicyName = "ApiClient";

    public static WebApplicationBuilder AddApiKeyAuthentication(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<ApiKeyOptions>()
            .BindConfiguration(ApiKeyOptions.SectionName)
            .Validate(o => !o.Enabled || o.KeyHashes.Count > 0, "Authentication is enabled but no API key hashes are configured.")
            .Validate(
                o => !o.Enabled || o.KeyHashes.Values.All(h => !string.IsNullOrWhiteSpace(h) && ApiKeyAuthenticationHandler.TryParseHash(h, out _)),
                "Every entry in Authentication:KeyHashes must be a 64-character hex SHA-256 hash.")
            .ValidateOnStart();

        builder.Services.AddAuthentication(ApiKeyAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthenticationHandler>(ApiKeyAuthenticationHandler.SchemeName, null);

        var enabled = builder.Configuration.GetValue($"{ApiKeyOptions.SectionName}:Enabled", defaultValue: false);
        builder.Services.AddAuthorizationBuilder().AddPolicy(PolicyName, policy =>
        {
            if (enabled)
            {
                policy.RequireAuthenticatedUser();
            }
            else
            {
                policy.RequireAssertion(_ => true);
            }
        });

        return builder;
    }
}
