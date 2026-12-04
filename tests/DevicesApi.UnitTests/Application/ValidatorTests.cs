using DevicesApi.Application.Contracts;
using DevicesApi.Application.Validation;
using DevicesApi.Domain;

namespace DevicesApi.UnitTests.Application;

public class ValidatorTests
{
    [Fact]
    public void Create_is_valid_without_state()
    {
        new CreateDeviceRequestValidator().Validate(new CreateDeviceRequest("Pixel", "Google", null)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null, "Google")]
    [InlineData(" ", "Google")]
    [InlineData("Pixel", null)]
    [InlineData("Pixel", "")]
    public void Create_requires_name_and_brand(string? name, string? brand)
    {
        new CreateDeviceRequestValidator().Validate(new CreateDeviceRequest(name, brand, null)).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Create_rejects_name_longer_than_limit()
    {
        var result = new CreateDeviceRequestValidator().Validate(
            new CreateDeviceRequest(new string('n', Device.NameMaxLength + 1), "Google", null));

        result.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("Name");
    }

    [Fact]
    public void Update_requires_state()
    {
        var result = new UpdateDeviceRequestValidator().Validate(new UpdateDeviceRequest("Pixel", "Google", null));

        result.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("State");
    }

    [Fact]
    public void Patch_requires_at_least_one_field()
    {
        new PatchDeviceRequestValidator().Validate(new PatchDeviceRequest(null, null, null)).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Patch_rejects_blank_name_when_supplied()
    {
        new PatchDeviceRequestValidator().Validate(new PatchDeviceRequest("  ", null, null)).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Patch_accepts_single_field()
    {
        new PatchDeviceRequestValidator().Validate(new PatchDeviceRequest(null, null, DeviceState.Inactive)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public void Query_rejects_invalid_paging(int page, int pageSize)
    {
        new DeviceQueryValidator().Validate(new DeviceQuery(null, null, page, pageSize)).IsValid.ShouldBeFalse();
    }
}
