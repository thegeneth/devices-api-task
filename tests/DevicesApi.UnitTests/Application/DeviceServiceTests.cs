using DevicesApi.Application;
using DevicesApi.Application.Contracts;
using DevicesApi.Application.Exceptions;
using DevicesApi.Domain;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace DevicesApi.UnitTests.Application;

public class DeviceServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Created = Now.AddDays(-10);

    private readonly IDeviceRepository _repository = Substitute.For<IDeviceRepository>();
    private readonly InMemoryIdempotencyStore _idempotency = new();
    private readonly DeviceService _sut;

    public DeviceServiceTests()
    {
        _sut = new DeviceService(_repository, _idempotency, new FixedTimeProvider(Now), NullLogger<DeviceService>.Instance);
    }

    private Device GivenExisting(DeviceState state = DeviceState.Available)
    {
        var device = Device.Create("ThinkPad X1", "Lenovo", state, Created);
        _repository.GetForUpdateAsync(device.Id, Arg.Any<CancellationToken>()).Returns(device);
        _repository.FindAsync(device.Id, Arg.Any<CancellationToken>()).Returns(device);
        return device;
    }

    private static VersionPrecondition IfMatch(params uint[] versions) => new(versions.ToHashSet());

    // ---------- Create ----------

    [Fact]
    public async Task CreateAsync_persists_device_with_server_creation_time_and_default_state()
    {
        var (result, replayed) = await _sut.CreateAsync(new CreateDeviceRequest("iPhone 16", "Apple"), null, CancellationToken.None);

        replayed.ShouldBeFalse();
        result.Name.ShouldBe("iPhone 16");
        result.Brand.ShouldBe("Apple");
        result.State.ShouldBe(DeviceState.Available);
        result.CreationTime.ShouldBe(Now);
        result.UpdatedAt.ShouldBe(Now);
        _repository.Received(1).Add(Arg.Is<Device>(d => d.Id == result.Id));
        await _repository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateAsync_with_same_idempotency_key_and_body_executes_once_and_replays()
    {
        var request = new CreateDeviceRequest("iPhone 16", "Apple", DeviceState.InUse);

        var first = await _sut.CreateAsync(request, "key-1", CancellationToken.None);
        var second = await _sut.CreateAsync(request with { }, "key-1", CancellationToken.None);

        first.Replayed.ShouldBeFalse();
        second.Replayed.ShouldBeTrue();
        second.Device.ShouldBe(first.Device);
        _idempotency.Executions.ShouldBe(1);
        _repository.Received(1).Add(Arg.Any<Device>());
    }

    [Fact]
    public async Task CreateAsync_rejects_idempotency_key_reused_with_different_body()
    {
        await _sut.CreateAsync(new CreateDeviceRequest("iPhone 16", "Apple"), "key-1", CancellationToken.None);

        await Should.ThrowAsync<IdempotencyKeyReusedException>(() =>
            _sut.CreateAsync(new CreateDeviceRequest("iPhone 17", "Apple"), "key-1", CancellationToken.None));
    }

    [Fact]
    public async Task CreateAsync_treats_different_keys_independently()
    {
        var request = new CreateDeviceRequest("iPhone 16", "Apple");

        var a = await _sut.CreateAsync(request, "key-a", CancellationToken.None);
        var b = await _sut.CreateAsync(request, "key-b", CancellationToken.None);

        b.Device.Id.ShouldNotBe(a.Device.Id);
        _idempotency.Executions.ShouldBe(2);
    }

    // ---------- Read ----------

    [Fact]
    public async Task GetByIdAsync_uses_read_only_lookup()
    {
        var device = GivenExisting();

        (await _sut.GetByIdAsync(device.Id, CancellationToken.None)).Id.ShouldBe(device.Id);

        await _repository.DidNotReceive().GetForUpdateAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetByIdAsync_throws_not_found_for_unknown_id()
    {
        await Should.ThrowAsync<NotFoundException>(() => _sut.GetByIdAsync(Guid.NewGuid(), CancellationToken.None));
    }

    [Fact]
    public async Task GetStateHistoryAsync_maps_transitions()
    {
        var device = GivenExisting();
        _repository.GetStateHistoryAsync(device.Id, Arg.Any<CancellationToken>()).Returns(
        [
            new DeviceStateChanged(device.Id, null, DeviceState.Available, Created),
            new DeviceStateChanged(device.Id, DeviceState.Available, DeviceState.InUse, Now),
        ]);

        var history = await _sut.GetStateHistoryAsync(device.Id, CancellationToken.None);

        history.ShouldBe(
        [
            new DeviceStateChangeResponse(null, DeviceState.Available, Created),
            new DeviceStateChangeResponse(DeviceState.Available, DeviceState.InUse, Now),
        ]);
    }

    [Fact]
    public async Task GetStateHistoryAsync_throws_not_found_for_unknown_device()
    {
        await Should.ThrowAsync<NotFoundException>(() => _sut.GetStateHistoryAsync(Guid.NewGuid(), CancellationToken.None));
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

    // ---------- Full update ----------

    [Fact]
    public async Task UpdateAsync_replaces_all_fields_and_keeps_creation_time()
    {
        var device = GivenExisting();

        var result = await _sut.UpdateAsync(
            device.Id, new UpdateDeviceRequest("ThinkPad T14", "IBM", DeviceState.Inactive), null, CancellationToken.None);

        result.ShouldBe(new DeviceResponse(device.Id, "ThinkPad T14", "IBM", DeviceState.Inactive, Created, Now));
        await _repository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateAsync_requires_state_even_without_http_validation()
    {
        var device = GivenExisting();

        var ex = await Should.ThrowAsync<DomainValidationException>(() =>
            _sut.UpdateAsync(device.Id, new UpdateDeviceRequest("A", "B", null), null, CancellationToken.None));

        ex.PropertyName.ShouldBe(nameof(Device.State));
    }

    [Fact]
    public async Task UpdateAsync_accepts_unchanged_read_only_fields()
    {
        var device = GivenExisting();

        await _sut.UpdateAsync(
            device.Id,
            new UpdateDeviceRequest("New", "Lenovo", DeviceState.Available, device.Id, Created.ToOffset(TimeSpan.FromHours(2))),
            null,
            CancellationToken.None);

        await _repository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateAsync_rejects_changed_creation_time()
    {
        var device = GivenExisting();

        var ex = await Should.ThrowAsync<DomainValidationException>(() => _sut.UpdateAsync(
            device.Id,
            new UpdateDeviceRequest("New", "Lenovo", DeviceState.Available, CreationTime: DateTimeOffset.UnixEpoch),
            null,
            CancellationToken.None));

        ex.PropertyName.ShouldBe(nameof(Device.CreationTime));
        await _repository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UpdateAsync_rejects_mismatched_id_in_body()
    {
        var device = GivenExisting();

        var ex = await Should.ThrowAsync<DomainValidationException>(() => _sut.UpdateAsync(
            device.Id, new UpdateDeviceRequest("New", "Lenovo", DeviceState.Available, Guid.NewGuid()), null, CancellationToken.None));

        ex.PropertyName.ShouldBe(nameof(Device.Id));
    }

    [Fact]
    public async Task UpdateAsync_does_not_save_when_renaming_an_in_use_device()
    {
        var device = GivenExisting(DeviceState.InUse);

        await Should.ThrowAsync<DeviceInUseException>(() => _sut.UpdateAsync(
            device.Id, new UpdateDeviceRequest("New name", "Lenovo", DeviceState.InUse), null, CancellationToken.None));

        await _repository.DidNotReceive().SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    // ---------- Preconditions ----------

    [Fact]
    public async Task Write_with_matching_precondition_succeeds()
    {
        var device = GivenExisting();

        await _sut.PatchAsync(device.Id, new PatchDeviceRequest(State: DeviceState.Inactive), IfMatch(7, device.Version), CancellationToken.None);

        await _repository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Write_with_stale_precondition_fails_without_saving()
    {
        var device = GivenExisting();

        await Should.ThrowAsync<PreconditionFailedException>(() =>
            _sut.DeleteAsync(device.Id, IfMatch(device.Version + 1), CancellationToken.None));

        _repository.DidNotReceive().Remove(Arg.Any<Device>());
    }

    [Fact]
    public async Task Concurrent_change_during_save_is_a_precondition_failure_when_if_match_was_sent()
    {
        var device = GivenExisting();
        _repository.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());

        await Should.ThrowAsync<PreconditionFailedException>(() =>
            _sut.PatchAsync(device.Id, new PatchDeviceRequest("X"), IfMatch(device.Version), CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_change_during_save_is_a_conflict_without_if_match()
    {
        var device = GivenExisting();
        _repository.SaveChangesAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new ConcurrencyConflictException());

        await Should.ThrowAsync<ConcurrencyConflictException>(() =>
            _sut.PatchAsync(device.Id, new PatchDeviceRequest("X"), null, CancellationToken.None));
    }

    // ---------- Partial update ----------

    [Fact]
    public async Task PatchAsync_only_changes_supplied_fields()
    {
        var device = GivenExisting();

        var result = await _sut.PatchAsync(device.Id, new PatchDeviceRequest(State: DeviceState.InUse), null, CancellationToken.None);

        result.Name.ShouldBe("ThinkPad X1");
        result.Brand.ShouldBe("Lenovo");
        result.State.ShouldBe(DeviceState.InUse);
    }

    [Fact]
    public async Task PatchAsync_allows_releasing_an_in_use_device()
    {
        var device = GivenExisting(DeviceState.InUse);

        var result = await _sut.PatchAsync(device.Id, new PatchDeviceRequest(State: DeviceState.Available), null, CancellationToken.None);

        result.State.ShouldBe(DeviceState.Available);
    }

    [Fact]
    public async Task PatchAsync_rejects_brand_change_on_in_use_device()
    {
        var device = GivenExisting(DeviceState.InUse);

        await Should.ThrowAsync<DeviceInUseException>(() =>
            _sut.PatchAsync(device.Id, new PatchDeviceRequest(Brand: "Dell"), null, CancellationToken.None));
    }

    [Fact]
    public async Task PatchAsync_rejects_changed_creation_time()
    {
        var device = GivenExisting();

        await Should.ThrowAsync<DomainValidationException>(() =>
            _sut.PatchAsync(device.Id, new PatchDeviceRequest("X", CreationTime: Now), null, CancellationToken.None));
    }

    [Fact]
    public async Task PatchAsync_throws_not_found_for_unknown_id()
    {
        await Should.ThrowAsync<NotFoundException>(() =>
            _sut.PatchAsync(Guid.NewGuid(), new PatchDeviceRequest("x"), null, CancellationToken.None));
    }

    // ---------- Delete ----------

    [Fact]
    public async Task DeleteAsync_removes_device_that_is_not_in_use()
    {
        var device = GivenExisting(DeviceState.Inactive);

        await _sut.DeleteAsync(device.Id, null, CancellationToken.None);

        _repository.Received(1).Remove(device);
        await _repository.Received(1).SaveChangesAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DeleteAsync_rejects_in_use_device()
    {
        var device = GivenExisting(DeviceState.InUse);

        await Should.ThrowAsync<DeviceInUseException>(() => _sut.DeleteAsync(device.Id, null, CancellationToken.None));

        _repository.DidNotReceive().Remove(Arg.Any<Device>());
    }

    [Fact]
    public async Task DeleteAsync_throws_not_found_for_unknown_id()
    {
        await Should.ThrowAsync<NotFoundException>(() => _sut.DeleteAsync(Guid.NewGuid(), null, CancellationToken.None));
    }
}
