using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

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
            last = await client.GetAsync("/health/live");
            statuses.Add(last.StatusCode);
        }

        statuses.ShouldBe([HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.TooManyRequests]);
        last.Headers.RetryAfter.ShouldNotBeNull();
        last.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Oversized_body_is_rejected_with_413()
    {
        var response = await Client.PostAsync(Url, Json($$"""{ "name": "{{new string('x', 40_000)}}", "brand": "B" }"""));

        response.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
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
}
