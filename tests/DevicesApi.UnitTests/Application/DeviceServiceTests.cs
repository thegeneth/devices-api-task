using DevicesApi.Application;
using DevicesApi.Application.Contracts;
using DevicesApi.Application.Exceptions;
using DevicesApi.Domain;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;

namespace DevicesApi.UnitTests.Application;

public class DeviceServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly IDeviceRepository _repository = Substitute.For<IDeviceRepository>();
    private readonly DeviceService _sut;

    public DeviceServiceTests()
    {
        _sut = new DeviceService(_repository, new FixedTimeProvider(Now), NullLogger<DeviceService>.Instance);
    }

    private Device GivenExisting(DeviceState state = DeviceState.Available)
    {
        var device = Device.Create("ThinkPad X1", "Lenovo", state, Now.AddDays(-10));
        _repository.GetByIdAsync(device.Id, Arg.Any<CancellationToken>()).Returns(device);
        return device;
    }

    [Fact]
    public async Task CreateAsync_persists_device_with_server_creation_time_and_default_state()
    {
        var result = await _sut.CreateAsync(new CreateDeviceRequest("iPhone 16", "Apple", null), CancellationToken.None);

        result.Name.ShouldBe("iPhone 16");
        result.Brand.ShouldBe("Apple");
        result.State.ShouldBe(DeviceState.Available);
        result.CreationTime.ShouldBe(Now);
        _repository.Received(1).Add(Arg.Is<Device>(d => d.Id == result.Id));
        await _repository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetByIdAsync_throws_not_found_for_unknown_id()
    {
        await Should.ThrowAsync<NotFoundException>(() => _sut.GetByIdAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task UpdateAsync_replaces_all_fields_and_keeps_creation_time()
    {
        var device = GivenExisting();

        var result = await _sut.UpdateAsync(
            device.Id, new UpdateDeviceRequest("ThinkPad T14", "IBM", DeviceState.Inactive), CancellationToken.None);

        result.ShouldBe(new DeviceResponse(device.Id, "ThinkPad T14", "IBM", DeviceState.Inactive, Now.AddDays(-10)));
        await _repository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateAsync_does_not_save_when_renaming_an_in_use_device()
    {
        var device = GivenExisting(DeviceState.InUse);

        await Should.ThrowAsync<DeviceInUseException>(() => _sut.UpdateAsync(
            device.Id, new UpdateDeviceRequest("New name", "Lenovo", DeviceState.InUse), CancellationToken.None));

        await _repository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PatchAsync_only_changes_supplied_fields()
    {
        var device = GivenExisting();

        var result = await _sut.PatchAsync(device.Id, new PatchDeviceRequest(null, null, DeviceState.InUse), CancellationToken.None);

        result.Name.ShouldBe("ThinkPad X1");
        result.Brand.ShouldBe("Lenovo");
        result.State.ShouldBe(DeviceState.InUse);
    }

    [Fact]
    public async Task PatchAsync_allows_releasing_an_in_use_device()
    {
        var device = GivenExisting(DeviceState.InUse);

        var result = await _sut.PatchAsync(device.Id, new PatchDeviceRequest(null, null, DeviceState.Available), CancellationToken.None);

        result.State.ShouldBe(DeviceState.Available);
    }

    [Fact]
    public async Task PatchAsync_rejects_brand_change_on_in_use_device()
    {
        var device = GivenExisting(DeviceState.InUse);

        await Should.ThrowAsync<DeviceInUseException>(() =>
            _sut.PatchAsync(device.Id, new PatchDeviceRequest(null, "Dell", null), CancellationToken.None));
    }

    [Fact]
    public async Task PatchAsync_throws_not_found_for_unknown_id()
    {
        await Should.ThrowAsync<NotFoundException>(() =>
            _sut.PatchAsync(Guid.NewGuid(), new PatchDeviceRequest("x", null, null), CancellationToken.None));
    }

    [Fact]
    public async Task DeleteAsync_removes_device_that_is_not_in_use()
    {
        var device = GivenExisting(DeviceState.Inactive);

        await _sut.DeleteAsync(device.Id, CancellationToken.None);

        _repository.Received(1).Remove(device);
        await _repository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAsync_rejects_in_use_device()
    {
        var device = GivenExisting(DeviceState.InUse);

        await Should.ThrowAsync<DeviceInUseException>(() => _sut.DeleteAsync(device.Id, CancellationToken.None));

        _repository.DidNotReceive().Remove(Arg.Any<Device>());
    }

    [Fact]
    public async Task DeleteAsync_throws_not_found_for_unknown_id()
    {
        await Should.ThrowAsync<NotFoundException>(() => _sut.DeleteAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task ListAsync_normalizes_paging_and_brand_and_maps_results()
    {
        var device = Device.Create("Pixel", "Google", DeviceState.Available, Now);
        _repository.ListAsync("Google", DeviceState.Available, 1, DeviceQuery.MaxPageSize, Arg.Any<CancellationToken>())
            .Returns(([device], 41));

        var result = await _sut.ListAsync(
            new DeviceQuery("  Google ", DeviceState.Available, Page: 0, PageSize: 1000), CancellationToken.None);

        result.Page.ShouldBe(1);
        result.PageSize.ShouldBe(DeviceQuery.MaxPageSize);
        result.TotalCount.ShouldBe(41);
        result.TotalPages.ShouldBe(1);
        result.Items.ShouldHaveSingleItem().Id.ShouldBe(device.Id);
    }

    [Fact]
    public async Task ListAsync_treats_blank_brand_as_no_filter()
    {
        _repository.ListAsync(null, null, 1, 20, Arg.Any<CancellationToken>()).Returns(([], 0));

        var result = await _sut.ListAsync(new DeviceQuery("  ", null, 1, 20), CancellationToken.None);

        result.Items.ShouldBeEmpty();
        result.TotalPages.ShouldBe(0);
    }
}
