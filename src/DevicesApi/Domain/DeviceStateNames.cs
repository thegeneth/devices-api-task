namespace DevicesApi.Domain;

/// <summary>Conversion between <see cref="DeviceState"/> and its public (kebab-case) representation.</summary>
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
    /// Parses a state name. Accepts the canonical names (<c>in-use</c>) as well as the
    /// enum member names (<c>InUse</c>, <c>in_use</c>), case-insensitively. Numeric values are rejected.
    /// </summary>
    public static bool TryParse(string? value, out DeviceState state)
    {
        state = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Trim().Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace("_", string.Empty, StringComparison.Ordinal);

        if (normalized.Length == 0 || !char.IsLetter(normalized[0]))
        {
            return false;
        }

        return Enum.TryParse(normalized, ignoreCase: true, out state) && Enum.IsDefined(state);
    }
}
