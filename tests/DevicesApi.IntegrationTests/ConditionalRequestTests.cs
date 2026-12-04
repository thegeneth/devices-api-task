using System.Net;
using DevicesApi.Application.Contracts;
using DevicesApi.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace DevicesApi.IntegrationTests;

/// <summary>ETag / If-Match / If-None-Match (optimistic concurrency exposed over HTTP).</summary>
[Collection(ApiTestGroup.Name)]
public class ConditionalRequestTests(DevicesApiFactory factory) : ApiTestBase(factory)
{
    [Fact]
    public async Task Every_read_and_write_returns_an_etag_that_changes_with_the_resource()
    {
        var device = await CreateAsync("Tagged", UniqueBrand());
        var etag1 = await GetETagAsync(device.Id);

        var patch = await Client.PatchJsonAsync($"{Url}/{device.Id}", new { state = "inactive" });
        var etag2 = patch.Headers.ETag!.ToString();

        etag2.ShouldNotBe(etag1);
        (await GetETagAsync(device.Id)).ShouldBe(etag2);
    }

    [Fact]
    public async Task Get_with_current_etag_in_if_none_match_returns_304()
    {
        var device = await CreateAsync("Cached", UniqueBrand());
        var etag = await GetETagAsync(device.Id);

        var exact = await SendAsync(HttpMethod.Get, $"{Url}/{device.Id}", null, ("If-None-Match", etag));
        var weak = await SendAsync(HttpMethod.Get, $"{Url}/{device.Id}", null, ("If-None-Match", $"W/{etag}"));
        var wildcard = await SendAsync(HttpMethod.Get, $"{Url}/{device.Id}", null, ("If-None-Match", "*"));

        exact.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        exact.Headers.ETag!.ToString().ShouldBe(etag);
        weak.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        wildcard.StatusCode.ShouldBe(HttpStatusCode.NotModified);
    }

    [Fact]
    public async Task Get_with_stale_etag_in_if_none_match_returns_200()
    {
        var device = await CreateAsync("Cached", UniqueBrand());

        var response = await SendAsync(HttpMethod.Get, $"{Url}/{device.Id}", null, ("If-None-Match", "\"1\""));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Patch_with_current_if_match_succeeds()
    {
        var device = await CreateAsync("Guarded", UniqueBrand());
        var etag = await GetETagAsync(device.Id);

        var response = await SendAsync(HttpMethod.Patch, $"{Url}/{device.Id}", Json("""{ "name": "Ok" }"""), ("If-Match", etag));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Lost_update_is_prevented_with_412()
    {
        var device = await CreateAsync("Shared", UniqueBrand());
        var etagSeenByBoth = await GetETagAsync(device.Id);

        // Client A marks the device in use.
        var first = await SendAsync(HttpMethod.Patch, $"{Url}/{device.Id}", Json("""{ "state": "in-use" }"""), ("If-Match", etagSeenByBoth));
        first.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Client B, unaware, tries to rename based on the version it read earlier.
        var second = await SendAsync(HttpMethod.Patch, $"{Url}/{device.Id}", Json("""{ "name": "Mine" }"""), ("If-Match", etagSeenByBoth));

        second.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        (await GetAsync(device.Id)).Name.ShouldBe("Shared");
    }

    [Fact]
    public async Task Put_and_delete_honour_if_match()
    {
        var device = await CreateAsync("Guarded", UniqueBrand());

        var put = await SendAsync(
            HttpMethod.Put,
            $"{Url}/{device.Id}",
            Json("""{ "name": "A", "brand": "B", "state": "available" }"""),
            ("If-Match", "\"999\""));
        var delete = await SendAsync(HttpMethod.Delete, $"{Url}/{device.Id}", null, ("If-Match", "\"999\""));

        put.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        delete.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
        (await GetAsync(device.Id)).ShouldBe(device);
    }

    [Fact]
    public async Task If_match_accepts_a_list_and_the_wildcard()
    {
        var device = await CreateAsync("Guarded", UniqueBrand());
        var etag = await GetETagAsync(device.Id);

        var list = await SendAsync(HttpMethod.Patch, $"{Url}/{device.Id}", Json("""{ "name": "List" }"""), ("If-Match", $"\"1\", {etag}"));
        var wildcard = await SendAsync(HttpMethod.Patch, $"{Url}/{device.Id}", Json("""{ "name": "Star" }"""), ("If-Match", "*"));

        list.StatusCode.ShouldBe(HttpStatusCode.OK);
        wildcard.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Weak_etag_never_satisfies_if_match()
    {
        var device = await CreateAsync("Guarded", UniqueBrand());
        var etag = await GetETagAsync(device.Id);

        var response = await SendAsync(HttpMethod.Patch, $"{Url}/{device.Id}", Json("""{ "name": "X" }"""), ("If-Match", $"W/{etag}"));

        response.StatusCode.ShouldBe(HttpStatusCode.PreconditionFailed);
    }

    [Theory]
    [InlineData("not-an-etag")]
    [InlineData("*, \"1\"")]
    public async Task Malformed_if_match_returns_400_on_put_patch_and_delete(string invalidHeader)
    {
        var device = await CreateAsync("Guarded", UniqueBrand());

        var patch = await SendAsync(HttpMethod.Patch, $"{Url}/{device.Id}", Json("""{ "name": "X" }"""), ("If-Match", invalidHeader));
        var put = await SendAsync(HttpMethod.Put, $"{Url}/{device.Id}", Json("""{ "name": "X", "brand": "B", "state": "available" }"""), ("If-Match", invalidHeader));
        var delete = await SendAsync(HttpMethod.Delete, $"{Url}/{device.Id}", null, ("If-Match", invalidHeader));

        patch.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        put.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        delete.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task If_match_can_be_made_mandatory()
    {
        using var strict = Factory.WithWebHostBuilder(b => b.UseSetting("Concurrency:RequireIfMatch", "true"));
        var client = strict.CreateClient();
        var device = await CreateAsync("Strict", UniqueBrand());

        var put = await client.PutJsonAsync($"{Url}/{device.Id}", new UpdateDeviceRequest("X", "B", DeviceState.Available));
        var withoutHeader = await client.PatchJsonAsync($"{Url}/{device.Id}", new { name = "X" });
        var delete = await client.DeleteAsync($"{Url}/{device.Id}");

        put.StatusCode.ShouldBe((HttpStatusCode)428);
        withoutHeader.StatusCode.ShouldBe((HttpStatusCode)428);
        delete.StatusCode.ShouldBe((HttpStatusCode)428);
    }

    [Fact]
    public async Task Empty_if_match_cannot_bypass_mandatory_precondition()
    {
        using var strict = Factory.WithWebHostBuilder(b => b.UseSetting("Concurrency:RequireIfMatch", "true"));
        var client = strict.CreateClient();
        var device = await CreateAsync("Strict", UniqueBrand());

        using var patchRequest = new HttpRequestMessage(HttpMethod.Patch, $"{Url}/{device.Id}")
        {
            Content = Json("""{ "name": "X" }"""),
        };
        patchRequest.Headers.TryAddWithoutValidation("If-Match", string.Empty);

        using var deleteRequest = new HttpRequestMessage(HttpMethod.Delete, $"{Url}/{device.Id}");
        deleteRequest.Headers.TryAddWithoutValidation("If-Match", "   ");

        (await client.SendAsync(patchRequest)).StatusCode.ShouldBe((HttpStatusCode)428);
        (await client.SendAsync(deleteRequest)).StatusCode.ShouldBe((HttpStatusCode)428);
        (await GetAsync(device.Id)).Name.ShouldBe("Strict");
    }

    [Fact]
    public async Task Whitespace_if_match_returns_400_when_precondition_is_optional()
    {
        var device = await CreateAsync("Optional", UniqueBrand());
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"{Url}/{device.Id}")
        {
            Content = Json("""{ "name": "X" }"""),
        };
        request.Headers.TryAddWithoutValidation("If-Match", "   ");

        var response = await Client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Parallel_patch_race_with_same_etag_allows_exactly_one_winner()
    {
        var device = await CreateAsync("Contended", UniqueBrand());
        var etag = await GetETagAsync(device.Id);

        var results = await Task.WhenAll(
            SendAsync(HttpMethod.Patch, $"{Url}/{device.Id}", Json("""{ "name": "WinnerA" }"""), ("If-Match", etag)),
            SendAsync(HttpMethod.Patch, $"{Url}/{device.Id}", Json("""{ "name": "WinnerB" }"""), ("If-Match", etag)));

        results.Select(r => r.StatusCode).ShouldBe([HttpStatusCode.OK, HttpStatusCode.PreconditionFailed], ignoreOrder: true);
    }
}
