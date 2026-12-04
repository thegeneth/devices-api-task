using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using DevicesApi.Application;
using DevicesApi.Application.Contracts;
using DevicesApi.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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

        var responses = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => PostAsync(key, body)));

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
    [InlineData("café")]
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

    [Fact]
    public async Task Duplicate_idempotency_key_headers_return_400()
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Url)
        {
            Content = JsonContent.Create(new CreateDeviceRequest("Phone", UniqueBrand()), options: DevicesApiFactory.Json),
        };
        request.Headers.Add("Idempotency-Key", "key-1");
        request.Headers.Add("Idempotency-Key", "key-2");

        var response = await Client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Expired_key_can_be_reclaimed_with_a_new_body()
    {
        var key = Guid.NewGuid().ToString();
        var brand = UniqueBrand();
        var first = await PostAsync(key, new CreateDeviceRequest("First", brand));
        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        var firstDevice = (await first.Content.ReadAsAsync<DeviceResponse>())!;

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE idempotency_keys SET expires_at = now() - interval '1 minute' WHERE key = {key}");
        }

        var second = await PostAsync(key, new CreateDeviceRequest("Second", brand));
        second.StatusCode.ShouldBe(HttpStatusCode.Created);
        second.Headers.Contains("Idempotent-Replayed").ShouldBeFalse();
        var secondDevice = (await second.Content.ReadAsAsync<DeviceResponse>())!;

        secondDevice.Id.ShouldNotBe(firstDevice.Id);
        (await CountAsync(brand)).ShouldBe(2);
    }

    [Fact]
    public async Task Replay_tolerates_unknown_fields_added_by_a_newer_replica()
    {
        var key = Guid.NewGuid().ToString();
        var body = new CreateDeviceRequest("Phone", UniqueBrand());
        var first = await PostAsync(key, body);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        // Simulate a rolling upgrade where a newer replica persisted an extra JSON field.
        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $$"""
                UPDATE idempotency_keys
                SET response_body = jsonb_set(response_body || '{"futureRootField": true}'::jsonb, '{device,futureDeviceField}', '"v2"'::jsonb)
                WHERE key = {{key}}
                """);
        }

        var replay = await PostAsync(key, body);

        replay.StatusCode.ShouldBe(HttpStatusCode.Created);
        replay.Headers.GetValues("Idempotent-Replayed").ShouldBe(["true"]);
    }

    [Fact]
    public async Task Inner_operation_failure_rolls_back_the_idempotency_claim()
    {
        var key = Guid.NewGuid().ToString();
        await using var scope = Factory.Services.CreateAsyncScope();
        var store = scope.ServiceProvider.GetRequiredService<IIdempotencyStore>();

        await Should.ThrowAsync<InvalidOperationException>(() => store.ExecuteAsync<string>(
            "test.rollback",
            key,
            "hash-1",
            _ => throw new InvalidOperationException("boom"),
            CancellationToken.None));

        var (result, replayed) = await store.ExecuteAsync(
            "test.rollback",
            key,
            "hash-1",
            _ => Task.FromResult("ok"),
            CancellationToken.None);

        result.ShouldBe("ok");
        replayed.ShouldBeFalse();
    }

    [Fact]
    public async Task Authenticated_clients_have_isolated_idempotency_scopes()
    {
        const string keyA = "test-key-1001"; // gitleaks:allow
        const string keyB = "test-key-1002"; // gitleaks:allow
        using var secured = Factory.WithWebHostBuilder(b => b
            .UseSetting("Authentication:Enabled", "true")
            .UseSetting("Authentication:KeyHashes:client-a", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(keyA))))
            .UseSetting("Authentication:KeyHashes:client-b", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(keyB)))));
        var client = secured.CreateClient();
        var sharedIdempotencyKey = Guid.NewGuid().ToString();
        var brand = UniqueBrand();

        using var reqA = new HttpRequestMessage(HttpMethod.Post, Url)
        {
            Content = JsonContent.Create(new CreateDeviceRequest("FromA", brand), options: DevicesApiFactory.Json),
        };
        reqA.Headers.Add("X-Api-Key", keyA);
        reqA.Headers.Add("Idempotency-Key", sharedIdempotencyKey);

        using var reqB = new HttpRequestMessage(HttpMethod.Post, Url)
        {
            Content = JsonContent.Create(new CreateDeviceRequest("FromB", brand), options: DevicesApiFactory.Json),
        };
        reqB.Headers.Add("X-Api-Key", keyB);
        reqB.Headers.Add("Idempotency-Key", sharedIdempotencyKey);

        var resA = await client.SendAsync(reqA);
        var resB = await client.SendAsync(reqB);

        resA.StatusCode.ShouldBe(HttpStatusCode.Created);
        resB.StatusCode.ShouldBe(HttpStatusCode.Created);
        resB.Headers.Contains("Idempotent-Replayed").ShouldBeFalse();
        (await resA.Content.ReadAsAsync<DeviceResponse>())!.Id
            .ShouldNotBe((await resB.Content.ReadAsAsync<DeviceResponse>())!.Id);
    }

    [Fact]
    public async Task Cleanup_service_purges_expired_keys_and_keeps_active_ones()
    {
        var expiredKey = $"expired-{Guid.NewGuid():N}";
        var activeKey = $"active-{Guid.NewGuid():N}";
        await PostAsync(expiredKey, new CreateDeviceRequest("Old", UniqueBrand()));
        await PostAsync(activeKey, new CreateDeviceRequest("Fresh", UniqueBrand()));

        await using (var scope = Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE idempotency_keys SET expires_at = now() - interval '1 hour' WHERE key = {expiredKey}");
        }

        // Starting a host with a short cleanup interval triggers IdempotencyCleanupService immediately.
        using var cleaner = Factory.WithWebHostBuilder(b => b.UseSetting("Idempotency:CleanupInterval", "00:00:00.050"));
        _ = cleaner.CreateClient();

        var purged = false;
        for (var i = 0; i < 40 && !purged; i++)
        {
            await using var scope = Factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            purged = !await db.IdempotencyKeys.AsNoTracking().AnyAsync(k => k.Key == expiredKey);
            if (!purged)
            {
                await Task.Delay(50);
            }
        }

        purged.ShouldBeTrue();
        await using (var verify = Factory.Services.CreateAsyncScope())
        {
            var db = verify.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.IdempotencyKeys.AsNoTracking().AnyAsync(k => k.Key == activeKey)).ShouldBeTrue();
        }
    }
}
