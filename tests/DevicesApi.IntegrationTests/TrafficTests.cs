using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DevicesApi.Application;
using DevicesApi.Application.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DevicesApi.IntegrationTests;

[Collection(ApiTestGroup.Name)]
public class TrafficTests(DevicesApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Clients_exceeding_the_rate_limit_get_429_with_retry_after()
    {
        using var limited = Factory.WithWebHostBuilder(b => b
            .UseSetting("Traffic:RateLimitPermits", "3")
            .UseSetting("Traffic:RateLimitWindow", "00:01:00"));
        var client = limited.CreateClient();

        var statuses = new List<HttpStatusCode>();
        HttpResponseMessage last = null!;
        for (var i = 0; i < 4; i++)
        {
            last = await client.GetAsync($"{Url}?pageSize=1");
            statuses.Add(last.StatusCode);
        }

        statuses.ShouldBe([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests]);
        last.Headers.RetryAfter.ShouldNotBeNull();
        last.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");

        // Health probes stay exempt even after the client IP exhausts its quota.
        (await client.GetAsync("/health/live")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await client.GetAsync("/health/ready")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Oversized_body_is_rejected_with_413()
    {
        var response = await Client.PostAsync(Url, Json($$"""{ "name": "{{new string('x', 40_000)}}", "brand": "B" }"""));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        problem.GetProperty("title").GetString().ShouldBe("Payload too large.");
        problem.GetProperty("traceId").GetString().ShouldNotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Forwarded_headers_are_honoured_only_from_private_proxies_when_enabled()
    {
        using var trusted = Factory.WithWebHostBuilder(b => b
            .UseSetting("Traffic:TrustForwardedHeaders", "true")
            .UseSetting("Traffic:RateLimitPermits", "2")
            .UseSetting("Traffic:RateLimitWindow", "00:01:00"));
        var server = trusted.Server;

        // Private proxy (10.0.0.5): X-Forwarded-For separates client buckets.
        async Task<int> SendFromAsync(string remoteIp, string forwardedFor)
        {
            var ctx = await server.SendAsync(c =>
            {
                c.Request.Method = "GET";
                c.Request.Path = Url;
                c.Request.QueryString = new Microsoft.AspNetCore.Http.QueryString("?pageSize=1");
                c.Connection.RemoteIpAddress = IPAddress.Parse(remoteIp);
                c.Request.Headers["X-Forwarded-For"] = forwardedFor;
            });
            return ctx.Response.StatusCode;
        }

        (await SendFromAsync("10.0.0.5", "203.0.113.1")).ShouldBe(200);
        (await SendFromAsync("10.0.0.5", "203.0.113.1")).ShouldBe(200);
        (await SendFromAsync("10.0.0.5", "203.0.113.1")).ShouldBe(429);
        (await SendFromAsync("10.0.0.5", "203.0.113.2")).ShouldBe(200);

        // Untrusted public client (198.51.100.10): rotating X-Forwarded-For cannot bypass rate limiting.
        (await SendFromAsync("198.51.100.10", "203.0.113.10")).ShouldBe(200);
        (await SendFromAsync("198.51.100.10", "203.0.113.11")).ShouldBe(200);
        (await SendFromAsync("198.51.100.10", "203.0.113.12")).ShouldBe(429);
    }

    [Fact]
    public async Task Request_timeout_returns_503()
    {
        using var slow = Factory.WithWebHostBuilder(b => b
            .UseSetting("Traffic:RequestTimeout", "00:00:00.100")
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IDeviceService>();
                services.AddScoped<IDeviceService, SlowDeviceService>();
            }));

        var response = await slow.CreateClient().GetAsync(Url);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Fact]
    public void Invalid_traffic_options_fail_at_startup()
    {
        using var misconfigured = Factory.WithWebHostBuilder(b => b.UseSetting("Traffic:MaxRequestBodyBytes", "0"));

        Should.Throw<Exception>(() => misconfigured.CreateClient()).ToString().ShouldContain("MaxRequestBodyBytes");
    }

    [Fact]
    public async Task Instance_id_header_is_opt_in()
    {
        (await Client.GetAsync("/health/live")).Headers.Contains("X-Instance-Id").ShouldBeFalse();

        using var exposed = Factory.WithWebHostBuilder(b => b.UseSetting("Traffic:ExposeInstanceId", "true"));
        (await exposed.CreateClient().GetAsync("/health/live")).Headers.Contains("X-Instance-Id").ShouldBeTrue();
    }

    [Fact]
    public async Task Server_header_is_not_sent()
    {
        var response = await Client.GetAsync("/health/live");

        response.Headers.Server.ShouldBeEmpty();
    }

    private sealed class SlowDeviceService : IDeviceService
    {
        public async Task<PagedResult<DeviceResponse>> ListAsync(DeviceQuery query, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
            return new PagedResult<DeviceResponse>([], query.Page, query.PageSize, 0);
        }

        public Task<CreateDeviceResult> CreateAsync(CreateDeviceRequest request, string? idempotencyKey, CancellationToken cancellationToken, string? clientId = null) =>
            throw new NotSupportedException();

        public Task<DeviceResponse> GetByIdAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<DeviceStateChangeResponse>> GetStateHistoryAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DeviceResponse> UpdateAsync(Guid id, UpdateDeviceRequest request, VersionPrecondition? precondition, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<DeviceResponse> PatchAsync(Guid id, PatchDeviceRequest request, VersionPrecondition? precondition, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task DeleteAsync(Guid id, VersionPrecondition? precondition, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
