using DevicesApi.Application.Contracts;
using DevicesApi.Application.Validation;
using DevicesApi.Domain;

namespace DevicesApi.UnitTests.Application;

public class ValidatorTests
{
    [Fact]
    public void Create_is_valid_without_state()
    {
        new CreateDeviceRequestValidator().Validate(new CreateDeviceRequest("Pixel", "Google")).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(null, "Google")]
    [InlineData(" ", "Google")]
    [InlineData("Pixel", null)]
    [InlineData("Pixel", "")]
    public void Create_requires_name_and_brand(string? name, string? brand)
    {
        new CreateDeviceRequestValidator().Validate(new CreateDeviceRequest(name, brand)).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Create_rejects_name_longer_than_limit()
    {
        var result = new CreateDeviceRequestValidator().Validate(
            new CreateDeviceRequest(new string('n', Device.NameMaxLength + 1), "Google"));

        result.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("name");
    }

    [Fact]
    public void Update_requires_state()
    {
        var result = new UpdateDeviceRequestValidator().Validate(new UpdateDeviceRequest("Pixel", "Google", null));

        result.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("state");
    }

    [Fact]
    public void Patch_requires_at_least_one_field()
    {
        new PatchDeviceRequestValidator().Validate(new PatchDeviceRequest()).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Patch_rejects_blank_name_when_supplied()
    {
        new PatchDeviceRequestValidator().Validate(new PatchDeviceRequest("  ")).IsValid.ShouldBeFalse();
    }

    [Fact]
    public void Patch_accepts_single_field()
    {
        new PatchDeviceRequestValidator().Validate(new PatchDeviceRequest(State: DeviceState.Inactive)).IsValid.ShouldBeTrue();
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    [InlineData(int.MaxValue, 20)]
    public void List_rejects_invalid_paging(int page, int pageSize)
    {
        new DeviceListRequestValidator().Validate(new DeviceListRequest(Page: page, PageSize: pageSize)).IsValid.ShouldBeFalse();
    }

    [Theory]
    [InlineData("InUse")]
    [InlineData("Available,InUse")]
    [InlineData("1")]
    public void List_rejects_non_canonical_state(string state)
    {
        var result = new DeviceListRequestValidator().Validate(new DeviceListRequest(State: state));

        result.Errors.ShouldHaveSingleItem().PropertyName.ShouldBe("state");
    }

    [Fact]
    public void List_request_maps_to_query()
    {
        new DeviceListRequest(" Apple ", "in-use", 2, 10).ToQuery()
            .ShouldBe(new DeviceQuery("Apple", DeviceState.InUse, 2, 10));
    }
}
