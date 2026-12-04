using DevicesApi.Domain;

namespace DevicesApi.UnitTests.Domain;

public class DeviceStateNamesTests
{
    [Theory]
    [InlineData("available", DeviceState.Available)]
    [InlineData("in-use", DeviceState.InUse)]
    [InlineData("IN-USE", DeviceState.InUse)]
    [InlineData("InUse", DeviceState.InUse)]
    [InlineData("in_use", DeviceState.InUse)]
    [InlineData(" inactive ", DeviceState.Inactive)]
    public void TryParse_accepts_known_names(string value, DeviceState expected)
    {
        DeviceStateNames.TryParse(value, out var state).ShouldBeTrue();
        state.ShouldBe(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("-1")]
    [InlineData("broken")]
    [InlineData("-")]
    public void TryParse_rejects_unknown_or_numeric_values(string? value)
    {
        DeviceStateNames.TryParse(value, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(DeviceState.Available, "available")]
    [InlineData(DeviceState.InUse, "in-use")]
    [InlineData(DeviceState.Inactive, "inactive")]
    public void ToName_returns_public_name(DeviceState state, string expected)
    {
        state.ToName().ShouldBe(expected);
    }
}
