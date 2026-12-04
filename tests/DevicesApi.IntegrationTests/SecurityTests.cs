using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DevicesApi.Application;
using DevicesApi.Application.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpenTelemetry.Context.Propagation;

namespace DevicesApi.IntegrationTests;

[Collection(ApiTestGroup.Name)]
public class SecurityTests(DevicesApiFactory factory) : ApiTestBase(factory)
{
    private const string Key = "test-key-0123456789"; // gitleaks:allow (test fixture, not a credential)

    private WebApplicationFactory<Program> WithApiKeys() =>
        Factory.WithWebHostBuilder(b => b
            .UseSetting("Authentication:Enabled", "true")
            .UseSetting("Authentication:KeyHashes:integration-tests",
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Key)))));

    [Fact]
    public async Task Responses_carry_defensive_headers()
    {
        var response = await Client.GetAsync($"{Url}?pageSize=1");

        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.GetValues("X-Frame-Options").ShouldBe(["DENY"]);
        response.Headers.GetValues("Referrer-Policy").ShouldBe(["no-referrer"]);
        response.Headers.GetValues("Cross-Origin-Opener-Policy").ShouldBe(["same-origin"]);
        response.Headers.GetValues("Cross-Origin-Resource-Policy").ShouldBe(["same-origin"]);
        response.Headers.GetValues("Permissions-Policy").Single().ShouldContain("camera=()");
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("default-src 'none'");
        response.Headers.CacheControl!.NoCache.ShouldBeTrue();
        response.Headers.CacheControl.Private.ShouldBeTrue();
    }

    [Fact]
    public async Task Scalar_ui_omits_strict_csp_but_keeps_other_security_headers()
    {
        var response = await Client.GetAsync("/scalar/v1");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains("Content-Security-Policy").ShouldBeFalse();
        response.Headers.GetValues("X-Content-Type-Options").ShouldBe(["nosniff"]);
        response.Headers.GetValues("X-Frame-Options").ShouldBe(["DENY"]);
        response.Headers.GetValues("Cross-Origin-Resource-Policy").ShouldBe(["same-origin"]);
    }

    [Theory]
    [InlineData("?brand=%00")]
    [InlineData("?brand=a%1Bb")]
    public async Task Control_characters_in_filters_are_rejected_not_500(string query)
    {
        (await Client.GetAsync(Url + query)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("""{ "name": "a\u0000b", "brand": "B" }""")]
    [InlineData("""{ "name": "A", "brand": "\u001b[31m" }""")]
    public async Task Control_characters_in_text_fields_are_rejected(string body)
    {
        var response = await Client.PostAsync(Url, new StringContent(body, Encoding.UTF8, "application/json"));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Api_is_open_when_authentication_is_disabled()
    {
        (await Client.GetAsync(Url)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Missing_or_wrong_api_key_returns_401_problem()
    {
        using var secured = WithApiKeys();
        var client = secured.CreateClient();

        var missing = await client.GetAsync(Url);
        var wrong = await SendWith(client, "wrong-key");

        missing.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        missing.Headers.WwwAuthenticate.ToString().ShouldContain("ApiKey");
        missing.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        wrong.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Valid_api_key_is_accepted_and_health_stays_anonymous()
    {
        using var secured = WithApiKeys();
        var client = secured.CreateClient();

        (await SendWith(client, Key)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync("/health/ready")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task OpenApi_declares_the_api_key_scheme_when_enabled()
    {
        using var secured = WithApiKeys();

        var json = await secured.CreateClient().GetStringAsync("/openapi/v1.json");

        json.ShouldContain("X-Api-Key");
    }

    [Fact]
    public void Enabling_authentication_without_keys_fails_at_startup()
    {
        using var misconfigured = Factory.WithWebHostBuilder(b => b.UseSetting("Authentication:Enabled", "true"));

        Should.Throw<Exception>(() => misconfigured.CreateClient()).ToString().ShouldContain("no API key hashes");
    }

    [Theory]
    [InlineData("not-a-sha256-hash")]
    [InlineData("deadbeef")]
    public void Malformed_api_key_hash_fails_at_startup(string badHash)
    {
        using var misconfigured = Factory.WithWebHostBuilder(b => b
            .UseSetting("Authentication:Enabled", "true")
            .UseSetting("Authentication:KeyHashes:bad-client", badHash));

        Should.Throw<Exception>(() => misconfigured.CreateClient()).ToString().ShouldContain("SHA-256");
    }

    [Fact]
    public async Task Multiple_api_keys_support_key_rotation_and_empty_key_is_rejected()
    {
        const string secondaryKey = "test-key-9876543210"; // gitleaks:allow
        using var secured = Factory.WithWebHostBuilder(b => b
            .UseSetting("Authentication:Enabled", "true")
            .UseSetting("Authentication:KeyHashes:primary", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Key))))
            .UseSetting("Authentication:KeyHashes:secondary", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secondaryKey)))));
        var client = secured.CreateClient();

        (await SendWith(client, Key)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await SendWith(client, secondaryKey)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await SendWith(client, string.Empty)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Unhandled_exception_returns_opaque_500_without_leaking_details()
    {
        using var broken = Factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<IDeviceService>();
            services.AddScoped<IDeviceService, ThrowingDeviceService>();
        }));

        var response = await broken.CreateClient().GetAsync(Url);
        var raw = await response.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<JsonElement>(raw);

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        problem.GetProperty("title").GetString().ShouldBe("An unexpected error occurred.");
        problem.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();
        raw.ShouldNotContain("sensitive-secret");
        raw.ShouldNotContain("InvalidOperationException");
    }

    [Fact]
    public void Otlp_disk_retry_fails_at_startup()
    {
        using var misconfigured = Factory.WithWebHostBuilder(b => b
            .UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:9")
            .UseSetting("OTEL_DOTNET_EXPERIMENTAL_OTLP_RETRY", "disk"));

        Should.Throw<Exception>(() => misconfigured.CreateClient()).ToString().ShouldContain("GHSA-4625-4j76-fww9");
    }

    [Fact]
    public async Task Telemetry_propagates_only_w3c_trace_context()
    {
        // The exporter endpoint is unreachable on purpose; exports fail silently in the background.
        using var traced = Factory.WithWebHostBuilder(b => b.UseSetting("OTEL_EXPORTER_OTLP_ENDPOINT", "http://127.0.0.1:9"));
        var client = traced.CreateClient();
        var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.Add("baggage", string.Join(',', Enumerable.Repeat("k=v", 2000)));

        (await client.SendAsync(request)).StatusCode.ShouldBe(HttpStatusCode.OK);
        Propagators.DefaultTextMapPropagator.ShouldBeOfType<TraceContextPropagator>();
    }

    private static Task<HttpResponseMessage> SendWith(HttpClient client, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Url);
        request.Headers.TryAddWithoutValidation("X-Api-Key", key);
        return client.SendAsync(request);
    }

    private sealed class ThrowingDeviceService : IDeviceService
    {
        public Task<PagedResult<DeviceResponse>> ListAsync(DeviceQuery query, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("sensitive-secret-connection-info");

        public Task<CreateDeviceResult> CreateAsync(CreateDeviceRequest request, string? idempotencyKey, CancellationToken cancellationToken, string? clientId = null) => throw new NotSupportedException();
        public Task<DeviceResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<DeviceStateChangeResponse>> GetStateHistoryAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DeviceResponse> UpdateAsync(Guid id, UpdateDeviceRequest request, VersionPrecondition? precondition, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DeviceResponse> PatchAsync(Guid id, PatchDeviceRequest request, VersionPrecondition? precondition, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(Guid id, VersionPrecondition? precondition, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
