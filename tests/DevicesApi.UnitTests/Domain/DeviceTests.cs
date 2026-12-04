using DevicesApi.Domain;

namespace DevicesApi.UnitTests.Domain;

public class DeviceTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 15, 10, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Later = Now.AddHours(1);

    private static Device NewDevice(DeviceState state = DeviceState.Available) =>
        Device.Create("Pixel 9", "Google", state, Now);

    [Fact]
    public void Create_sets_all_properties_and_trims_text()
    {
        var device = Device.Create("  Pixel 9 ", " Google ", DeviceState.InUse, Now);

        device.Id.ShouldNotBe(Guid.Empty);
        device.Id.Version.ShouldBe(7);
        device.Name.ShouldBe("Pixel 9");
        device.Brand.ShouldBe("Google");
        device.State.ShouldBe(DeviceState.InUse);
        device.CreationTime.ShouldBe(Now);
    }

    [Fact]
    public void Create_normalizes_creation_time_to_utc()
    {
        var local = new DateTimeOffset(2026, 1, 15, 7, 30, 0, TimeSpan.FromHours(-3));

        var device = Device.Create("Pixel 9", "Google", DeviceState.Available, local);

        device.CreationTime.Offset.ShouldBe(TimeSpan.Zero);
        device.CreationTime.ShouldBe(Now);
    }

    [Fact]
    public void Create_truncates_creation_time_to_database_precision()
    {
        var device = Device.Create("Pixel 9", "Google", DeviceState.Available, Now.AddTicks(1234567));

        device.CreationTime.ShouldBe(Now.AddTicks(1234560));
    }

    [Theory]
    [InlineData("a\0b")]
    [InlineData("tab\tinside")]
    [InlineData("\nleading\r\n")]
    [InlineData("\u001b[31mred")]
    public void Create_rejects_control_characters(string name)
    {
        Should.Throw<DomainValidationException>(() => Device.Create(name, "Brand", DeviceState.Available, Now))
            .PropertyName.ShouldBe(nameof(Device.Name));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_rejects_missing_name(string? name)
    {
        var ex = Should.Throw<DomainValidationException>(() => Device.Create(name!, "Google", DeviceState.Available, Now));
        ex.PropertyName.ShouldBe(nameof(Device.Name));
    }

    [Fact]
    public void Create_rejects_too_long_brand()
    {
        var ex = Should.Throw<DomainValidationException>(
            () => Device.Create("Pixel", new string('b', Device.BrandMaxLength + 1), DeviceState.Available, Now));
        ex.PropertyName.ShouldBe(nameof(Device.Brand));
    }

    [Fact]
    public void Create_rejects_undefined_state()
    {
        Should.Throw<DomainValidationException>(() => Device.Create("Pixel", "Google", (DeviceState)42, Now));
    }

    [Theory]
    [InlineData(DeviceState.Available)]
    [InlineData(DeviceState.Inactive)]
    public void Update_changes_every_field_when_device_is_not_in_use(DeviceState current)
    {
        var device = NewDevice(current);

        device.Update("Galaxy S25", "Samsung", DeviceState.InUse, Later);

        device.Name.ShouldBe("Galaxy S25");
        device.Brand.ShouldBe("Samsung");
        device.State.ShouldBe(DeviceState.InUse);
    }

    [Fact]
    public void Update_never_changes_creation_time()
    {
        var device = NewDevice();

        device.Update("Other", "Brand", DeviceState.Inactive, Later);

        device.CreationTime.ShouldBe(Now);
    }

    [Fact]
    public void Update_rejects_name_change_while_in_use()
    {
        var device = NewDevice(DeviceState.InUse);

        Should.Throw<DeviceInUseException>(() => device.Update("Renamed", "Google", DeviceState.InUse, Later))
            .Message.ShouldContain("name");
        device.Name.ShouldBe("Pixel 9");
    }

    [Fact]
    public void Update_rejects_brand_change_while_in_use()
    {
        var device = NewDevice(DeviceState.InUse);

        Should.Throw<DeviceInUseException>(() => device.Update("Pixel 9", "Other", DeviceState.InUse, Later))
            .Message.ShouldContain("brand");
        device.Brand.ShouldBe("Google");
    }

    [Fact]
    public void Update_rejects_rename_in_the_same_request_that_releases_the_device()
    {
        var device = NewDevice(DeviceState.InUse);

        Should.Throw<DeviceInUseException>(() => device.Update("Renamed", "Google", DeviceState.Available, Later));
        device.State.ShouldBe(DeviceState.InUse);
    }

    [Fact]
    public void Update_allows_state_change_of_in_use_device_when_name_and_brand_are_unchanged()
    {
        var device = NewDevice(DeviceState.InUse);

        device.Update(" Pixel 9 ", "Google", DeviceState.Available, Later);

        device.State.ShouldBe(DeviceState.Available);
    }

    [Fact]
    public void Update_treats_name_comparison_as_case_sensitive()
    {
        var device = NewDevice(DeviceState.InUse);

        Should.Throw<DeviceInUseException>(() => device.Update("PIXEL 9", "Google", DeviceState.InUse, Later));
    }

    [Fact]
    public void EnsureCanBeDeleted_throws_for_in_use_device()
    {
        Should.Throw<DeviceInUseException>(() => NewDevice(DeviceState.InUse).EnsureCanBeDeleted());
    }

    [Theory]
    [InlineData(DeviceState.Available)]
    [InlineData(DeviceState.Inactive)]
    public void EnsureCanBeDeleted_allows_devices_not_in_use(DeviceState state)
    {
        Should.NotThrow(() => NewDevice(state).EnsureCanBeDeleted());
    }

    [Fact]
    public void Create_records_initial_state_and_sets_updated_at()
    {
        var device = NewDevice(DeviceState.InUse);

        device.UpdatedAt.ShouldBe(Now);
        device.PendingStateChanges.ShouldHaveSingleItem()
            .ShouldBe(new DeviceStateChanged(device.Id, null, DeviceState.InUse, Now));
    }

    [Fact]
    public void Update_records_state_transition_and_bumps_updated_at()
    {
        var device = NewDevice();
        device.ClearPendingStateChanges();

        device.Update("Pixel 9", "Google", DeviceState.InUse, Later).ShouldBeTrue();

        device.UpdatedAt.ShouldBe(Later);
        device.PendingStateChanges.ShouldHaveSingleItem()
            .ShouldBe(new DeviceStateChanged(device.Id, DeviceState.Available, DeviceState.InUse, Later));
    }

    [Fact]
    public void Update_with_identical_values_is_a_no_op()
    {
        var device = NewDevice(DeviceState.InUse);
        device.ClearPendingStateChanges();

        device.Update("Pixel 9", "Google", DeviceState.InUse, Later).ShouldBeFalse();

        device.UpdatedAt.ShouldBe(Now);
        device.PendingStateChanges.ShouldBeEmpty();
    }

    [Fact]
    public void Rename_without_state_change_records_no_transition()
    {
        var device = NewDevice();
        device.ClearPendingStateChanges();

        device.Update("Pixel 10", "Google", DeviceState.Available, Later);

        device.PendingStateChanges.ShouldBeEmpty();
        device.UpdatedAt.ShouldBe(Later);
    }

    [Fact]
    public void Rule_violations_identify_the_rule()
    {
        var device = NewDevice(DeviceState.InUse);

        Should.Throw<DeviceInUseException>(() => device.Update("X", "Google", DeviceState.InUse, Later)).Rule
            .ShouldBe(DomainRule.NameLockedWhileInUse);
        Should.Throw<DeviceInUseException>(() => device.Update("Pixel 9", "X", DeviceState.InUse, Later)).Rule
            .ShouldBe(DomainRule.BrandLockedWhileInUse);
        Should.Throw<DeviceInUseException>(device.EnsureCanBeDeleted).Rule
            .ShouldBe(DomainRule.DeleteBlockedWhileInUse);
    }
}
