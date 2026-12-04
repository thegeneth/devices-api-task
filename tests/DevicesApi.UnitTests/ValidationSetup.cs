using System.Runtime.CompilerServices;
using System.Text.Json;
using FluentValidation;

namespace DevicesApi.UnitTests;

internal static class ValidationSetup
{
    // Mirrors Program.cs so validator tests see the same (camelCase) property names as the API.
    [ModuleInitializer]
    internal static void Initialize() =>
        ValidatorOptions.Global.PropertyNameResolver = (_, member, _) =>
            member is null ? null : JsonNamingPolicy.CamelCase.ConvertName(member.Name);
}
