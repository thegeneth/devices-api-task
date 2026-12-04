using DevicesApi.Domain;

namespace DevicesApi.UnitTests.Domain;

public class DeviceStateNamesTests
{
    [Theory]
    [InlineData("available", DeviceState.Available)]
    [InlineData("in-use", DeviceState.InUse)]
    [InlineData("IN-USE", DeviceState.InUse)]
    [InlineData(" inactive ", DeviceState.Inactive)]
    public void TryParse_accepts_canonical_names_case_insensitively(string value, DeviceState expected)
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
    [InlineData("InUse")]
    [InlineData("in_use")]
    [InlineData("Available,InUse")]
    [InlineData("available,in-use")]
    [InlineData("---in___use---")]
    [InlineData("a-v-a-i-l-a-b-l-e")]
    [InlineData("\tavailable\n")]
    public void TryParse_rejects_anything_that_is_not_a_canonical_name(string? value)
    {
        DeviceStateNames.TryParse(value, out _).ShouldBeFalse();
    }

    [Theory]
    [InlineData(DeviceState.Available, "available")]
    [InlineData(DeviceState.InUse, "in-use")]
    [InlineData(DeviceState.Inactive, "inactive")]
    public void ToName_and_Parse_round_trip(DeviceState state, string name)
    {
        state.ToName().ShouldBe(name);
        DeviceStateNames.Parse(name).ShouldBe(state);
    }

    [Fact]
    public void Parse_throws_for_unknown_value()
    {
        Should.Throw<FormatException>(() => DeviceStateNames.Parse("unknown"));
    }

    [Fact]
    public void ToName_throws_for_undefined_value()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => ((DeviceState)42).ToName());
    }
}
