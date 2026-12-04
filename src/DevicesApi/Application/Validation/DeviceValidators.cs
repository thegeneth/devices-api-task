using DevicesApi.Application.Contracts;
using DevicesApi.Domain;
using FluentValidation;

namespace DevicesApi.Application.Validation;

/// <summary>Input validation for create requests (shape and size; domain rules live in <see cref="Device"/>).</summary>
public sealed class CreateDeviceRequestValidator : AbstractValidator<CreateDeviceRequest>
{
    public CreateDeviceRequestValidator()
    {
        RuleFor(x => x.Name).RequiredText(Device.NameMaxLength);
        RuleFor(x => x.Brand).RequiredText(Device.BrandMaxLength);
        RuleFor(x => x.State).IsInEnum();
    }
}

/// <summary>Input validation for full updates: name, brand and state must be present.</summary>
public sealed class UpdateDeviceRequestValidator : AbstractValidator<UpdateDeviceRequest>
{
    public UpdateDeviceRequestValidator()
    {
        RuleFor(x => x.Name).RequiredText(Device.NameMaxLength);
        RuleFor(x => x.Brand).RequiredText(Device.BrandMaxLength);
        RuleFor(x => x.State).NotNull().WithMessage("'{PropertyName}' is required for a full update.").IsInEnum();
    }
}

/// <summary>Input validation for partial updates: supplied fields must be valid, and at least one must be supplied.</summary>
public sealed class PatchDeviceRequestValidator : AbstractValidator<PatchDeviceRequest>
{
    public PatchDeviceRequestValidator()
    {
        RuleFor(x => x)
            .Must(x => x.Name is not null || x.Brand is not null || x.State is not null)
            .OverridePropertyName("body")
            .WithMessage("At least one of 'name', 'brand' or 'state' must be provided.");

        RuleFor(x => x.Name).RequiredText(Device.NameMaxLength).When(x => x.Name is not null);
        RuleFor(x => x.Brand).RequiredText(Device.BrandMaxLength).When(x => x.Brand is not null);
        RuleFor(x => x.State).IsInEnum();
    }
}

/// <summary>Validation for the list endpoint's query string.</summary>
public sealed class DeviceListRequestValidator : AbstractValidator<DeviceListRequest>
{
    public DeviceListRequestValidator()
    {
        RuleFor(x => x.Page).InclusiveBetween(1, DeviceQuery.MaxPage);
        RuleFor(x => x.PageSize).InclusiveBetween(1, DeviceQuery.MaxPageSize);
        RuleFor(x => x.Brand).MaximumLength(Device.BrandMaxLength).NoControlCharacters();
        RuleFor(x => x.State)
            .Must(s => DeviceStateNames.TryParse(s, out _))
            .When(x => x.State is not null)
            .WithMessage($"'{{PropertyValue}}' is not a valid state. Allowed values: {string.Join(", ", DeviceStateNames.All)}.");
    }
}

internal static class ValidationRules
{
    public static IRuleBuilderOptions<T, string?> RequiredText<T>(this IRuleBuilder<T, string?> rule, int maxLength) =>
        rule.Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("'{PropertyName}' is required.")
            .Must(v => v is null || v.Trim().Length <= maxLength)
            .WithMessage($"'{{PropertyName}}' must not exceed {maxLength} characters.")
            .NoControlCharacters();

    // Control characters are never meaningful in a name, and PostgreSQL rejects NUL in text outright.
    public static IRuleBuilderOptions<T, string?> NoControlCharacters<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(v => v is null || !v.Any(char.IsControl))
            .WithMessage("'{PropertyName}' must not contain control characters.");
}
