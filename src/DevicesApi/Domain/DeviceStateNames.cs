namespace DevicesApi.Domain;

/// <summary>
/// Canonical public names of <see cref="DeviceState"/> values. The same names are used in JSON bodies,
/// query strings and the database, so there is exactly one textual representation of a state.
/// </summary>
public static class DeviceStateNames
{
    public const string Available = "available";
    public const string InUse = "in-use";
    public const string Inactive = "inactive";

    public static IReadOnlyList<string> All { get; } = [Available, InUse, Inactive];

    public static string ToName(this DeviceState state) => state switch
    {
        DeviceState.Available => Available,
        DeviceState.InUse => InUse,
        DeviceState.Inactive => Inactive,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown device state."),
    };

    /// <summary>
    /// Parses a canonical state name (case-insensitive). Anything else, including enum member names,
    /// numbers and comma-separated lists, is rejected.
    /// </summary>
    public static bool TryParse(string? value, out DeviceState state)
    {
        if (value is null || value.Any(char.IsControl))
        {
            state = default;
            return false;
        }

        switch (value.Trim().ToLowerInvariant())
        {
            case Available:
                state = DeviceState.Available;
                return true;
            case InUse:
                state = DeviceState.InUse;
                return true;
            case Inactive:
                state = DeviceState.Inactive;
                return true;
            default:
                state = default;
                return false;
        }
    }

    public static DeviceState Parse(string value) =>
        TryParse(value, out var state)
            ? state
            : throw new FormatException($"'{value}' is not a valid device state.");
}
