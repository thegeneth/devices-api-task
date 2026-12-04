using System.Net;
using System.Net.Http.Json;
using System.Text;
using DevicesApi.Api.Endpoints;
using DevicesApi.Application.Contracts;
using DevicesApi.Domain;
using Microsoft.AspNetCore.Mvc;

namespace DevicesApi.IntegrationTests;

[Collection(ApiTestGroup.Name)]
public class DevicesEndpointsTests(DevicesApiFactory factory)
{
    private const string Url = DeviceEndpoints.BasePath;
    private readonly HttpClient _client = factory.CreateClient();

    private static string UniqueBrand() => $"brand-{Guid.NewGuid():N}";

    private async Task<DeviceResponse> CreateAsync(string name, string brand, DeviceState? state = null)
    {
        var response = await _client.PostJsonAsync(Url, new CreateDeviceRequest(name, brand, state));
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        return (await response.Content.ReadAsAsync<DeviceResponse>())!;
    }

    private Task<HttpResponseMessage> PostRawAsync(string json) =>
        _client.PostAsync(Url, new StringContent(json, Encoding.UTF8, "application/json"));

    // ---------- Create ----------

    [Fact]
    public async Task Create_returns_201_with_location_and_defaults_state_to_available()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-5);

        var response = await _client.PostJsonAsync(Url, new CreateDeviceRequest("iPhone 16", "Apple", null));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await response.Content.ReadAsAsync<DeviceResponse>())!;
        created.Name.ShouldBe("iPhone 16");
        created.Brand.ShouldBe("Apple");
        created.State.ShouldBe(DeviceState.Available);
        created.CreationTime.ShouldBeInRange(before, DateTimeOffset.UtcNow.AddSeconds(5));
        response.Headers.Location!.ToString().ShouldEndWith($"{Url}/{created.Id}");

        var fetched = await _client.GetFromJsonAsync<DeviceResponse>(response.Headers.Location, DevicesApiFactory.Json);
        fetched.ShouldBe(created);
    }

    [Fact]
    public async Task Create_serializes_state_as_kebab_case_string()
    {
        var response = await PostRawAsync("""{ "name": "Kindle", "brand": "Amazon", "state": "in-use" }""");

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadAsStringAsync()).ShouldContain("\"state\":\"in-use\"");
    }

    [Fact]
    public async Task Create_returns_validation_problem_for_missing_fields()
    {
        var response = await PostRawAsync("""{ "name": " " }""");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!;
        problem.Errors.Keys.ShouldBe(["Name", "Brand"], ignoreOrder: true);
    }

    [Theory]
    [InlineData("""{ "name": "A", "brand": "B", "state": "broken" }""")]
    [InlineData("""{ "name": "A", "brand": "B", "state": 1 }""")]
    [InlineData("""{ "name": "A", "brand": """)]
    [InlineData("")]
    public async Task Create_returns_problem_for_malformed_body(string json)
    {
        var response = await PostRawAsync(json);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    // ---------- Read ----------

    [Fact]
    public async Task Get_returns_404_problem_for_unknown_device()
    {
        var response = await _client.GetAsync($"{Url}/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
    }

    [Fact]
    public async Task List_filters_by_brand_case_insensitively_newest_first()
    {
        var brand = UniqueBrand();
        var first = await CreateAsync("First", brand);
        var second = await CreateAsync("Second", brand);
        await CreateAsync("Other", UniqueBrand());

        var page = await _client.GetFromJsonAsync<PagedResult<DeviceResponse>>(
            $"{Url}?brand={brand.ToUpperInvariant()}", DevicesApiFactory.Json);

        page!.TotalCount.ShouldBe(2);
        page.Items.Select(d => d.Id).ShouldBe([second.Id, first.Id]);
    }

    [Fact]
    public async Task List_filters_by_state_and_brand_combined()
    {
        var brand = UniqueBrand();
        var inUse = await CreateAsync("A", brand, DeviceState.InUse);
        await CreateAsync("B", brand, DeviceState.Available);

        var page = await _client.GetFromJsonAsync<PagedResult<DeviceResponse>>(
            $"{Url}?brand={brand}&state=in-use", DevicesApiFactory.Json);

        page!.Items.ShouldHaveSingleItem().Id.ShouldBe(inUse.Id);
    }

    [Fact]
    public async Task List_by_state_only_returns_devices_in_that_state()
    {
        await CreateAsync("Retired", UniqueBrand(), DeviceState.Inactive);

        var page = await _client.GetFromJsonAsync<PagedResult<DeviceResponse>>(
            $"{Url}?state=inactive&pageSize=100", DevicesApiFactory.Json);

        page!.Items.ShouldNotBeEmpty();
        page.Items.ShouldAllBe(d => d.State == DeviceState.Inactive);
    }

    [Fact]
    public async Task List_paginates_results()
    {
        var brand = UniqueBrand();
        for (var i = 0; i < 5; i++)
        {
            await CreateAsync($"Device {i}", brand);
        }

        var page = await _client.GetFromJsonAsync<PagedResult<DeviceResponse>>(
            $"{Url}?brand={brand}&page=2&pageSize=2", DevicesApiFactory.Json);

        page!.Page.ShouldBe(2);
        page.PageSize.ShouldBe(2);
        page.TotalCount.ShouldBe(5);
        page.TotalPages.ShouldBe(3);
        page.Items.Select(d => d.Name).ShouldBe(["Device 2", "Device 1"]);
    }

    [Theory]
    [InlineData("state=unknown")]
    [InlineData("state=1")]
    [InlineData("page=0")]
    [InlineData("pageSize=500")]
    public async Task List_rejects_invalid_query(string query)
    {
        var response = await _client.GetAsync($"{Url}?{query}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- Full update (PUT) ----------

    [Fact]
    public async Task Put_replaces_fields_and_keeps_creation_time()
    {
        var device = await CreateAsync("Old", UniqueBrand());

        // creationTime in the payload is not part of the contract and must be ignored.
        var response = await _client.PutAsync($"{Url}/{device.Id}", new StringContent(
            """{ "name": "New", "brand": "NewBrand", "state": "inactive", "creationTime": "2000-01-01T00:00:00Z" }""",
            Encoding.UTF8,
            "application/json"));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = (await response.Content.ReadAsAsync<DeviceResponse>())!;
        updated.ShouldBe(device with { Name = "New", Brand = "NewBrand", State = DeviceState.Inactive });
    }

    [Fact]
    public async Task Put_requires_all_fields()
    {
        var device = await CreateAsync("Old", UniqueBrand());

        var response = await _client.PutJsonAsync($"{Url}/{device.Id}", new { name = "New", brand = "B" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Put_returns_409_when_renaming_in_use_device()
    {
        var device = await CreateAsync("Locked", UniqueBrand(), DeviceState.InUse);

        var response = await _client.PutJsonAsync(
            $"{Url}/{device.Id}", new UpdateDeviceRequest("Renamed", device.Brand, DeviceState.InUse));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await _client.GetFromJsonAsync<DeviceResponse>($"{Url}/{device.Id}", DevicesApiFactory.Json))!.Name.ShouldBe("Locked");
    }

    [Fact]
    public async Task Put_returns_404_for_unknown_device()
    {
        var response = await _client.PutJsonAsync(
            $"{Url}/{Guid.NewGuid()}", new UpdateDeviceRequest("A", "B", DeviceState.Available));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- Partial update (PATCH) ----------

    [Fact]
    public async Task Patch_updates_only_supplied_fields()
    {
        var device = await CreateAsync("Name", UniqueBrand());

        var response = await _client.PatchJsonAsync($"{Url}/{device.Id}", new { state = "in-use" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsAsync<DeviceResponse>()).ShouldBe(device with { State = DeviceState.InUse });
    }

    [Fact]
    public async Task Patch_returns_409_when_changing_brand_of_in_use_device()
    {
        var device = await CreateAsync("Name", UniqueBrand(), DeviceState.InUse);

        var response = await _client.PatchJsonAsync($"{Url}/{device.Id}", new { brand = "Other" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
        problem.Detail!.ShouldContain("brand");
    }

    [Fact]
    public async Task Patch_allows_rename_after_device_is_released()
    {
        var device = await CreateAsync("Name", UniqueBrand(), DeviceState.InUse);

        (await _client.PatchJsonAsync($"{Url}/{device.Id}", new { state = "available" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var response = await _client.PatchJsonAsync($"{Url}/{device.Id}", new { name = "Renamed" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsAsync<DeviceResponse>())!.Name.ShouldBe("Renamed");
    }

    [Fact]
    public async Task Patch_with_empty_body_object_is_rejected()
    {
        var device = await CreateAsync("Name", UniqueBrand());

        var response = await _client.PatchJsonAsync($"{Url}/{device.Id}", new { });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- Delete ----------

    [Fact]
    public async Task Delete_removes_device()
    {
        var device = await CreateAsync("Gone", UniqueBrand());

        (await _client.DeleteAsync($"{Url}/{device.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await _client.GetAsync($"{Url}/{device.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_returns_409_for_in_use_device_and_keeps_it()
    {
        var device = await CreateAsync("Busy", UniqueBrand(), DeviceState.InUse);

        (await _client.DeleteAsync($"{Url}/{device.Id}")).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await _client.GetAsync($"{Url}/{device.Id}")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Delete_returns_404_for_unknown_device()
    {
        (await _client.DeleteAsync($"{Url}/{Guid.NewGuid()}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
