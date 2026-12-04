using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DevicesApi.Application.Contracts;
using DevicesApi.Domain;
using Microsoft.AspNetCore.Mvc;

namespace DevicesApi.IntegrationTests;

/// <summary>The seven required functionalities and their error contracts, over HTTP.</summary>
[Collection(ApiTestGroup.Name)]
public class DeviceCrudTests(DevicesApiFactory factory) : ApiTestBase(factory)
{
    // ---------- Create ----------

    [Fact]
    public async Task Create_returns_201_with_location_etag_and_defaults_state_to_available()
    {
        var before = DateTimeOffset.UtcNow.AddSeconds(-5);

        var response = await Client.PostJsonAsync(Url, new CreateDeviceRequest("iPhone 16", "Apple"));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var created = (await response.Content.ReadAsAsync<DeviceResponse>())!;
        created.Name.ShouldBe("iPhone 16");
        created.Brand.ShouldBe("Apple");
        created.State.ShouldBe(DeviceState.Available);
        created.CreationTime.ShouldBeInRange(before, DateTimeOffset.UtcNow.AddSeconds(5));
        created.UpdatedAt.ShouldBe(created.CreationTime);
        response.Headers.Location!.ToString().ShouldBe($"{Url}/{created.Id}");
        response.Headers.ETag.ShouldNotBeNull();

        (await GetAsync(created.Id)).ShouldBe(created);
    }

    [Fact]
    public async Task Create_serializes_state_as_kebab_case_string()
    {
        var response = await Client.PostAsync(Url, Json("""{ "name": "Kindle", "brand": "Amazon", "state": "in-use" }"""));

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await response.Content.ReadAsStringAsync()).ShouldContain("\"state\":\"in-use\"");
    }

    [Fact]
    public async Task Create_returns_validation_problem_keyed_by_json_property_names()
    {
        var response = await Client.PostAsync(Url, Json("""{ "name": " " }"""));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!;
        problem.Errors.Keys.ShouldBe(["name", "brand"], ignoreOrder: true);
        problem.Extensions.ShouldContainKey("traceId");
    }

    [Theory]
    [InlineData("""{ "name": "A", "brand": "B", "state": "broken" }""")]
    [InlineData("""{ "name": "A", "brand": "B", "state": "InUse" }""")]
    [InlineData("""{ "name": "A", "brand": "B", "state": 1 }""")]
    [InlineData("""{ "name": "A", "brand": "B", "colour": "red" }""")]
    [InlineData("""{ "name": "A", "brand": "B", "creationTime": "2000-01-01T00:00:00Z" }""")]
    [InlineData("""{ "name": "A", "brand": """)]
    [InlineData("")]
    public async Task Create_returns_problem_for_malformed_or_unknown_content(string json)
    {
        var response = await Client.PostAsync(Url, Json(json));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("System.");
    }

    [Fact]
    public async Task Create_rejects_non_json_content_type()
    {
        var response = await Client.PostAsync(Url, new StringContent("name=A", System.Text.Encoding.UTF8, "text/plain"));

        response.StatusCode.ShouldBe(HttpStatusCode.UnsupportedMediaType);
    }

    // ---------- Fetch one ----------

    [Fact]
    public async Task Get_returns_404_problem_with_trace_id_for_unknown_device()
    {
        var response = await Client.GetAsync($"{Url}/{Guid.NewGuid()}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
        problem.Extensions.ShouldContainKey("traceId");
    }

    [Fact]
    public async Task Get_with_malformed_id_returns_404()
    {
        (await Client.GetAsync($"{Url}/not-a-guid")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- Fetch all / by brand / by state ----------

    [Fact]
    public async Task List_without_filters_returns_all_devices_with_default_paging()
    {
        var a = await CreateAsync("A", UniqueBrand(), DeviceState.Available);
        var b = await CreateAsync("B", UniqueBrand(), DeviceState.Inactive);

        var page = await Client.GetFromJsonAsync<PagedResult<DeviceResponse>>(Url, DevicesApiFactory.Json);

        page!.Page.ShouldBe(1);
        page.PageSize.ShouldBe(20);
        page.TotalCount.ShouldBeGreaterThanOrEqualTo(2);
        // Newest first: the two devices just created lead the first page.
        page.Items.Take(2).Select(d => d.Id).ShouldBe([b.Id, a.Id]);
    }

    [Fact]
    public async Task List_filters_by_brand_case_insensitively_newest_first()
    {
        var brand = UniqueBrand();
        var first = await CreateAsync("First", brand);
        var second = await CreateAsync("Second", brand);
        await CreateAsync("Other", UniqueBrand());

        var page = await Client.GetFromJsonAsync<PagedResult<DeviceResponse>>(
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

        var page = await Client.GetFromJsonAsync<PagedResult<DeviceResponse>>(
            $"{Url}?brand={brand}&state=IN-USE", DevicesApiFactory.Json);

        page!.Items.ShouldHaveSingleItem().Id.ShouldBe(inUse.Id);
    }

    [Fact]
    public async Task List_by_state_only_returns_devices_in_that_state()
    {
        var retired = await CreateAsync("Retired", UniqueBrand(), DeviceState.Inactive);

        var page = await Client.GetFromJsonAsync<PagedResult<DeviceResponse>>(
            $"{Url}?state=inactive&pageSize=100", DevicesApiFactory.Json);

        page!.Items.ShouldContain(d => d.Id == retired.Id);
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

        var page = await Client.GetFromJsonAsync<PagedResult<DeviceResponse>>(
            $"{Url}?brand={brand}&page=2&pageSize=2", DevicesApiFactory.Json);

        page!.Page.ShouldBe(2);
        page.PageSize.ShouldBe(2);
        page.TotalCount.ShouldBe(5);
        page.TotalPages.ShouldBe(3);
        page.Items.Select(d => d.Name).ShouldBe(["Device 2", "Device 1"]);
    }

    [Fact]
    public async Task List_page_beyond_the_end_is_empty_not_an_error()
    {
        var brand = UniqueBrand();
        await CreateAsync("Only", brand);

        var page = await Client.GetFromJsonAsync<PagedResult<DeviceResponse>>(
            $"{Url}?brand={brand}&page=1000000&pageSize=100", DevicesApiFactory.Json);

        page!.Items.ShouldBeEmpty();
        page.TotalCount.ShouldBe(1);
    }

    [Theory]
    [InlineData("state=unknown", "state")]
    [InlineData("state=1", "state")]
    [InlineData("state=InUse", "state")]
    [InlineData("state=Available,InUse", "state")]
    [InlineData("page=0", "page")]
    [InlineData("page=2147483647", "page")]
    [InlineData("pageSize=500", "pageSize")]
    public async Task List_rejects_invalid_query_with_validation_problem(string query, string field)
    {
        var response = await Client.GetAsync($"{Url}?{query}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!;
        problem.Errors.Keys.ShouldBe([field]);
    }

    [Fact]
    public async Task List_with_non_numeric_page_returns_problem_without_internal_details()
    {
        var response = await Client.GetAsync($"{Url}?page=abc");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var body = await response.Content.ReadAsStringAsync();
        body.ShouldNotContain("Int32");
    }

    // ---------- Full update (PUT) ----------

    [Fact]
    public async Task Put_replaces_fields_persists_them_and_keeps_creation_time()
    {
        var device = await CreateAsync("Old", UniqueBrand());

        var response = await Client.PutJsonAsync($"{Url}/{device.Id}", new UpdateDeviceRequest("New", "NewBrand", DeviceState.Inactive));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var updated = (await response.Content.ReadAsAsync<DeviceResponse>())!;
        updated.Name.ShouldBe("New");
        updated.CreationTime.ShouldBe(device.CreationTime);
        updated.UpdatedAt.ShouldBeGreaterThanOrEqualTo(device.UpdatedAt);
        (await GetAsync(device.Id)).ShouldBe(updated);
    }

    [Fact]
    public async Task Put_accepts_a_fetched_representation_sent_back_unchanged_except_state()
    {
        var device = await CreateAsync("Echo", UniqueBrand(), DeviceState.InUse);
        var body = JsonSerializer.Serialize(device with { State = DeviceState.Available }, DevicesApiFactory.Json);

        var response = await Client.PutAsync($"{Url}/{device.Id}", Json(body));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(device.Id)).State.ShouldBe(DeviceState.Available);
    }

    [Fact]
    public async Task Put_rejects_a_change_of_creation_time()
    {
        var device = await CreateAsync("Old", UniqueBrand());

        var response = await Client.PutAsync($"{Url}/{device.Id}", Json(
            """{ "name": "New", "brand": "B", "state": "inactive", "creationTime": "2000-01-01T00:00:00Z" }"""));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!;
        problem.Errors.Keys.ShouldBe(["creationTime"]);
        (await GetAsync(device.Id)).ShouldBe(device);
    }

    [Fact]
    public async Task Put_requires_all_fields()
    {
        var device = await CreateAsync("Old", UniqueBrand());

        var response = await Client.PutJsonAsync($"{Url}/{device.Id}", new { name = "New", brand = "B" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<ValidationProblemDetails>())!.Errors.Keys.ShouldBe(["state"]);
    }

    [Fact]
    public async Task Put_returns_409_when_renaming_in_use_device()
    {
        var device = await CreateAsync("Locked", UniqueBrand(), DeviceState.InUse);

        var response = await Client.PutJsonAsync(
            $"{Url}/{device.Id}", new UpdateDeviceRequest("Renamed", device.Brand, DeviceState.InUse));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Extensions["rule"]!.ToString()
            .ShouldBe("name-locked-while-in-use");
        (await GetAsync(device.Id)).Name.ShouldBe("Locked");
    }

    [Fact]
    public async Task Put_returns_409_when_changing_brand_of_in_use_device()
    {
        var device = await CreateAsync("Locked", UniqueBrand(), DeviceState.InUse);

        var response = await Client.PutJsonAsync(
            $"{Url}/{device.Id}", new UpdateDeviceRequest(device.Name, "Other", DeviceState.InUse));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Put_can_release_in_use_device_when_name_and_brand_are_unchanged()
    {
        var device = await CreateAsync("Locked", UniqueBrand(), DeviceState.InUse);

        var response = await Client.PutJsonAsync(
            $"{Url}/{device.Id}", new UpdateDeviceRequest(device.Name, device.Brand, DeviceState.Available));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Put_cannot_release_and_rename_in_one_request()
    {
        var device = await CreateAsync("Locked", UniqueBrand(), DeviceState.InUse);

        var response = await Client.PutJsonAsync(
            $"{Url}/{device.Id}", new UpdateDeviceRequest("Renamed", device.Brand, DeviceState.Available));

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await GetAsync(device.Id)).State.ShouldBe(DeviceState.InUse);
    }

    [Fact]
    public async Task Put_returns_404_for_unknown_device()
    {
        var response = await Client.PutJsonAsync(
            $"{Url}/{Guid.NewGuid()}", new UpdateDeviceRequest("A", "B", DeviceState.Available));

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Put_rejects_body_id_that_differs_from_route()
    {
        var device = await CreateAsync("A", UniqueBrand());

        var response = await Client.PutJsonAsync(
            $"{Url}/{device.Id}", new UpdateDeviceRequest("A", "B", DeviceState.Available, Guid.NewGuid()));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ---------- Partial update (PATCH) ----------

    [Fact]
    public async Task Patch_updates_only_supplied_fields_and_persists()
    {
        var device = await CreateAsync("Name", UniqueBrand());

        var response = await Client.PatchJsonAsync($"{Url}/{device.Id}", new { state = "in-use" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var patched = (await response.Content.ReadAsAsync<DeviceResponse>())!;
        patched.ShouldBe(device with { State = DeviceState.InUse, UpdatedAt = patched.UpdatedAt });
        (await GetAsync(device.Id)).ShouldBe(patched);
    }

    [Fact]
    public async Task Patch_treats_explicit_nulls_as_unchanged()
    {
        var device = await CreateAsync("Name", UniqueBrand());

        var response = await Client.PatchAsync($"{Url}/{device.Id}", Json("""{ "name": null, "brand": null, "state": "inactive" }"""));

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var patched = (await response.Content.ReadAsAsync<DeviceResponse>())!;
        patched.Name.ShouldBe("Name");
        patched.Brand.ShouldBe(device.Brand);
    }

    [Theory]
    [InlineData("""{ "name": "  " }""")]
    [InlineData("""{ "brand": "" }""")]
    [InlineData("""{ }""")]
    public async Task Patch_rejects_blank_or_empty_input(string json)
    {
        var device = await CreateAsync("Name", UniqueBrand());

        (await Client.PatchAsync($"{Url}/{device.Id}", Json(json))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Patch_returns_409_when_changing_brand_of_in_use_device()
    {
        var device = await CreateAsync("Name", UniqueBrand(), DeviceState.InUse);

        var response = await Client.PatchJsonAsync($"{Url}/{device.Id}", new { brand = "Other" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>())!;
        problem.Detail!.ShouldContain("brand");
        problem.Extensions["rule"]!.ToString().ShouldBe("brand-locked-while-in-use");
    }

    [Fact]
    public async Task Patch_returns_409_when_changing_name_of_in_use_device()
    {
        var device = await CreateAsync("Name", UniqueBrand(), DeviceState.InUse);

        (await Client.PatchJsonAsync($"{Url}/{device.Id}", new { name = "Other" })).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Patch_cannot_release_and_rename_in_one_request()
    {
        var device = await CreateAsync("Name", UniqueBrand(), DeviceState.InUse);

        var response = await Client.PatchJsonAsync($"{Url}/{device.Id}", new { name = "Other", state = "available" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Patch_allows_rename_after_device_is_released()
    {
        var device = await CreateAsync("Name", UniqueBrand(), DeviceState.InUse);

        (await Client.PatchJsonAsync($"{Url}/{device.Id}", new { state = "available" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        var response = await Client.PatchJsonAsync($"{Url}/{device.Id}", new { name = "Renamed" });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(device.Id)).Name.ShouldBe("Renamed");
    }

    [Fact]
    public async Task Patch_rejects_a_change_of_creation_time()
    {
        var device = await CreateAsync("Name", UniqueBrand());

        var response = await Client.PatchAsync($"{Url}/{device.Id}", Json("""{ "creationTime": "2000-01-01T00:00:00Z", "name": "X" }"""));

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await GetAsync(device.Id)).CreationTime.ShouldBe(device.CreationTime);
    }

    [Fact]
    public async Task Patch_returns_404_for_unknown_device()
    {
        (await Client.PatchJsonAsync($"{Url}/{Guid.NewGuid()}", new { name = "X" })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- Delete ----------

    [Fact]
    public async Task Delete_removes_device()
    {
        var device = await CreateAsync("Gone", UniqueBrand());

        (await Client.DeleteAsync($"{Url}/{device.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await Client.GetAsync($"{Url}/{device.Id}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Delete_returns_409_for_in_use_device_and_keeps_it()
    {
        var device = await CreateAsync("Busy", UniqueBrand(), DeviceState.InUse);

        var response = await Client.DeleteAsync($"{Url}/{device.Id}");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await response.Content.ReadFromJsonAsync<ProblemDetails>())!.Extensions["rule"]!.ToString()
            .ShouldBe("delete-blocked-while-in-use");
        (await Client.GetAsync($"{Url}/{device.Id}")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Delete_returns_404_for_unknown_device()
    {
        (await Client.DeleteAsync($"{Url}/{Guid.NewGuid()}")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ---------- State history ----------

    [Fact]
    public async Task History_lists_every_state_transition_in_order()
    {
        var device = await CreateAsync("Tracked", UniqueBrand());
        await Client.PatchJsonAsync($"{Url}/{device.Id}", new { state = "in-use" });
        await Client.PatchJsonAsync($"{Url}/{device.Id}", new { state = "available" });
        await Client.PatchJsonAsync($"{Url}/{device.Id}", new { name = "Renamed" }); // not a transition

        var history = await Client.GetFromJsonAsync<List<DeviceStateChangeResponse>>($"{Url}/{device.Id}/history", DevicesApiFactory.Json);

        history!.Select(h => (h.FromState, h.ToState)).ShouldBe(
        [
            (null, DeviceState.Available),
            (DeviceState.Available, DeviceState.InUse),
            (DeviceState.InUse, DeviceState.Available),
        ]);
    }

    [Fact]
    public async Task History_returns_404_for_unknown_device()
    {
        (await Client.GetAsync($"{Url}/{Guid.NewGuid()}/history")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task History_returns_404_for_deleted_device()
    {
        var device = await CreateAsync("Ephemeral", UniqueBrand());
        (await Client.DeleteAsync($"{Url}/{device.Id}")).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await Client.GetAsync($"{Url}/{device.Id}/history")).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task No_op_put_and_patch_keep_updated_at_etag_and_history_unchanged()
    {
        var device = await CreateAsync("Steady", UniqueBrand(), DeviceState.InUse);
        var initialEtag = await GetETagAsync(device.Id);

        var put = await Client.PutJsonAsync($"{Url}/{device.Id}", new UpdateDeviceRequest(device.Name, device.Brand, device.State));
        var patch = await Client.PatchJsonAsync($"{Url}/{device.Id}", new { state = "in-use" });
        var history = await Client.GetFromJsonAsync<List<DeviceStateChangeResponse>>($"{Url}/{device.Id}/history", DevicesApiFactory.Json);

        put.StatusCode.ShouldBe(HttpStatusCode.OK);
        patch.StatusCode.ShouldBe(HttpStatusCode.OK);
        put.Headers.ETag!.ToString().ShouldBe(initialEtag);
        patch.Headers.ETag!.ToString().ShouldBe(initialEtag);
        (await patch.Content.ReadAsAsync<DeviceResponse>())!.UpdatedAt.ShouldBe(device.UpdatedAt);
        history!.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Patch_rejects_mismatched_id_and_accepts_unchanged_read_only_fields()
    {
        var device = await CreateAsync("Original", UniqueBrand());

        var mismatch = await Client.PatchJsonAsync($"{Url}/{device.Id}", new { id = Guid.NewGuid(), name = "Changed" });
        var matched = await Client.PatchJsonAsync(
            $"{Url}/{device.Id}",
            new { id = device.Id, creationTime = device.CreationTime, name = "Changed" });

        mismatch.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        matched.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetAsync(device.Id)).Name.ShouldBe("Changed");
    }
}
