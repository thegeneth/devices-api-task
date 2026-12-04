using System.Net;
using System.Net.Http.Json;
using DevicesApi.Application.Contracts;

namespace DevicesApi.IntegrationTests;

/// <summary>Idempotency-Key on POST: safe retries, no duplicates, even under concurrency.</summary>
[Collection(ApiTestGroup.Name)]
public class IdempotencyTests(DevicesApiFactory factory) : ApiTestBase(factory)
{
    private Task<HttpResponseMessage> PostAsync(string key, object body) =>
        SendAsync(HttpMethod.Post, Url, JsonContent.Create(body, options: DevicesApiFactory.Json), ("Idempotency-Key", key));

    private async Task<int> CountAsync(string brand) =>
        (await Client.GetFromJsonAsync<PagedResult<DeviceResponse>>($"{Url}?brand={brand}", DevicesApiFactory.Json))!.TotalCount;

    [Fact]
    public async Task Retry_with_same_key_and_body_replays_the_original_response()
    {
        var key = Guid.NewGuid().ToString();
        var body = new CreateDeviceRequest("Phone", UniqueBrand());

        var first = await PostAsync(key, body);
        var retry = await PostAsync(key, body);

        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        retry.StatusCode.ShouldBe(HttpStatusCode.Created);
        first.Headers.Contains("Idempotent-Replayed").ShouldBeFalse();
        retry.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
        retry.Headers.Location.ShouldBe(first.Headers.Location);
        retry.Headers.ETag.ShouldBe(first.Headers.ETag);
        (await retry.Content.ReadAsStringAsync()).ShouldBe(await first.Content.ReadAsStringAsync());
        (await CountAsync(body.Brand!)).ShouldBe(1);
    }

    [Fact]
    public async Task Same_key_with_different_body_returns_422()
    {
        var key = Guid.NewGuid().ToString();
        var brand = UniqueBrand();

        (await PostAsync(key, new CreateDeviceRequest("Phone", brand))).StatusCode.ShouldBe(HttpStatusCode.Created);
        var conflicting = await PostAsync(key, new CreateDeviceRequest("Tablet", brand));

        conflicting.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await CountAsync(brand)).ShouldBe(1);
    }

    [Fact]
    public async Task Concurrent_duplicates_create_exactly_one_device()
    {
        var key = Guid.NewGuid().ToString();
        var body = new CreateDeviceRequest("Race", UniqueBrand());

        var responses = await Task.WhenAll(Enumerable.Range(0, 25).Select(_ => PostAsync(key, body)));

        responses.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Created);
        responses.Select(r => r.Headers.Location).Distinct().ShouldHaveSingleItem();
        responses.Count(r => !r.Headers.Contains("Idempotent-Replayed")).ShouldBe(1);
        (await CountAsync(body.Brand!)).ShouldBe(1);
    }

    [Fact]
    public async Task Requests_without_a_key_are_not_deduplicated()
    {
        var body = new CreateDeviceRequest("Twin", UniqueBrand());

        await Client.PostJsonAsync(Url, body);
        await Client.PostJsonAsync(Url, body);

        (await CountAsync(body.Brand!)).ShouldBe(2);
    }

    [Fact]
    public async Task Failed_request_does_not_consume_the_key()
    {
        var key = Guid.NewGuid().ToString();
        var brand = UniqueBrand();

        (await PostAsync(key, new { name = " ", brand })).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await PostAsync(key, new { name = "Fixed", brand })).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("ção")]
    public async Task Invalid_key_returns_400(string key)
    {
        var response = await PostAsync(key, new CreateDeviceRequest("Phone", UniqueBrand()));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Key_longer_than_255_characters_returns_400()
    {
        var response = await PostAsync(new string('k', 256), new CreateDeviceRequest("Phone", UniqueBrand()));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
