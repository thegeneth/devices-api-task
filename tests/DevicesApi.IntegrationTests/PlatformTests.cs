using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace DevicesApi.IntegrationTests;

[Collection(ApiTestGroup.Name)]
public class PlatformTests(DevicesApiFactory factory) : ApiTestBase(factory)
{
    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_report_healthy(string path)
    {
        var response = await Client.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe("Healthy");
    }

    [Fact]
    public async Task OpenApi_document_describes_the_real_contract()
    {
        var json = await Client.GetStringAsync("/openapi/v1.json");

        json.ShouldContain("/api/v1/devices/{id}/history");
        json.ShouldContain("in-use");
        json.ShouldContain("Idempotency-Key");
        json.ShouldContain("If-Match");
        json.ShouldNotContain("localhost");
    }

    [Fact]
    public async Task Api_reference_ui_is_served()
    {
        (await Client.GetAsync("/scalar/v1")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Unknown_route_returns_problem_details()
    {
        var response = await Client.GetAsync("/does-not-exist");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task Problem_trace_id_is_the_w3c_trace_id_of_the_request()
    {
        const string traceId = "4bf92f3577b34da6a3ce929d0e0e4736";
        var request = new HttpRequestMessage(HttpMethod.Get, $"{Url}/{Guid.CreateVersion7()}");
        request.Headers.Add("traceparent", $"00-{traceId}-00f067aa0ba902b7-01");

        var response = await Client.SendAsync(request);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        problem.GetProperty("traceId").GetString().ShouldBe(traceId);
    }
}
