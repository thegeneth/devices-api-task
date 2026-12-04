using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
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
        response.Headers.GetValues("Cross-Origin-Resource-Policy").ShouldBe(["same-origin"]);
        response.Headers.GetValues("Content-Security-Policy").Single().ShouldContain("default-src 'none'");
        response.Headers.CacheControl!.NoCache.ShouldBeTrue();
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
        request.Headers.Add("X-Api-Key", key);
        return client.SendAsync(request);
    }
}
