using System.Net;
using DevicesApi.Application;
using DevicesApi.Domain;
using DevicesApi.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DevicesApi.IntegrationTests;

[Collection(ApiTestGroup.Name)]
public class PlatformTests(DevicesApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task Health_endpoints_report_healthy(string path)
    {
        var response = await _client.GetAsync(path);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe("Healthy");
    }

    [Fact]
    public async Task OpenApi_document_describes_device_endpoints()
    {
        var json = await _client.GetStringAsync("/openapi/v1.json");

        json.ShouldContain("/api/v1/devices");
        json.ShouldContain("/api/v1/devices/{id}");
        json.ShouldContain("in-use");
    }

    [Fact]
    public async Task Api_reference_ui_is_served()
    {
        (await _client.GetAsync("/scalar/v1")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Concurrent_updates_of_the_same_device_are_detected()
    {
        Guid id;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var repository = scope.ServiceProvider.GetRequiredService<IDeviceRepository>();
            var device = Device.Create("Shared", $"brand-{Guid.NewGuid():N}", DeviceState.Available, DateTimeOffset.UtcNow);
            repository.Add(device);
            await repository.SaveChangesAsync(CancellationToken.None);
            id = device.Id;
        }

        await using var scopeA = factory.Services.CreateAsyncScope();
        await using var scopeB = factory.Services.CreateAsyncScope();
        var repoA = scopeA.ServiceProvider.GetRequiredService<IDeviceRepository>();
        var repoB = scopeB.ServiceProvider.GetRequiredService<IDeviceRepository>();
        var copyA = (await repoA.GetByIdAsync(id, CancellationToken.None))!;
        var copyB = (await repoB.GetByIdAsync(id, CancellationToken.None))!;

        copyA.Update(copyA.Name, copyA.Brand, DeviceState.InUse);
        await repoA.SaveChangesAsync(CancellationToken.None);

        // B still believes the device is available and tries to rename it: must not silently win.
        copyB.Update("Renamed", copyB.Brand, DeviceState.Available);
        await Should.ThrowAsync<DbUpdateConcurrencyException>(() => repoB.SaveChangesAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Creation_time_column_cannot_be_modified_through_ef()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var device = Device.Create("Immutable", $"brand-{Guid.NewGuid():N}", DeviceState.Available, DateTimeOffset.UtcNow);
        db.Devices.Add(device);
        await db.SaveChangesAsync();

        db.Entry(device).Property(d => d.CreationTime).CurrentValue = DateTimeOffset.UnixEpoch;

        await Should.ThrowAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }
}
