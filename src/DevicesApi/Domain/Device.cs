namespace DevicesApi.Domain;

/// <summary>
/// Device aggregate. All state changes go through methods so the domain rules
/// (immutable creation time, no name/brand change or deletion while in use) cannot be bypassed.
/// </summary>
public sealed class Device
{
    public const int NameMaxLength = 200;
    public const int BrandMaxLength = 100;

    private readonly List<DeviceStateChanged> _stateChanges = [];

    // Required by EF Core for materialization.
    private Device()
    {
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = string.Empty;

    public string Brand { get; private set; } = string.Empty;

    public DeviceState State { get; private set; }

    /// <summary>Set once on creation; there is no API that can change it.</summary>
    public DateTimeOffset CreationTime { get; private init; }

    /// <summary>Last time any field changed (equal to <see cref="CreationTime"/> for new devices).</summary>
    public DateTimeOffset UpdatedAt { get; private set; }

    /// <summary>Optimistic concurrency token (mapped to PostgreSQL's <c>xmin</c> system column).</summary>
    public uint Version { get; private set; }

    public bool IsInUse => State == DeviceState.InUse;

    /// <summary>State transitions not yet persisted. Cleared by the persistence layer after saving.</summary>
    public IReadOnlyList<DeviceStateChanged> PendingStateChanges => _stateChanges;

    public static Device Create(string name, string brand, DeviceState state, DateTimeOffset now)
    {
        EnsureDefined(state);
        var timestamp = TruncateToMicroseconds(now.ToUniversalTime());

        var device = new Device
        {
            // Version 7 GUIDs are time-ordered, which keeps the primary key index compact.
            Id = Guid.CreateVersion7(timestamp),
            Name = NormalizeRequired(name, nameof(Name), NameMaxLength),
            Brand = NormalizeRequired(brand, nameof(Brand), BrandMaxLength),
            State = state,
            CreationTime = timestamp,
            UpdatedAt = timestamp,
        };

        device._stateChanges.Add(new DeviceStateChanged(device.Id, null, state, timestamp));
        return device;
    }

    /// <summary>
    /// Applies new values to the device. Used for both full (PUT) and partial (PATCH) updates:
    /// partial updates pass the current value for fields that were not supplied.
    /// </summary>
    /// <remarks>
    /// The "in use" rule is evaluated against the state the device has <b>before</b> the update,
    /// so a single request cannot release the device and rename it at the same time.
    /// Re-sending the current name/brand of an in-use device is allowed (idempotent PUT).
    /// </remarks>
    /// <returns><c>true</c> when at least one field changed.</returns>
    public bool Update(string name, string brand, DeviceState state, DateTimeOffset now)
    {
        EnsureDefined(state);
        var newName = NormalizeRequired(name, nameof(Name), NameMaxLength);
        var newBrand = NormalizeRequired(brand, nameof(Brand), BrandMaxLength);

        var nameChanged = !string.Equals(newName, Name, StringComparison.Ordinal);
        var brandChanged = !string.Equals(newBrand, Brand, StringComparison.Ordinal);
        var stateChanged = state != State;

        if (IsInUse && nameChanged)
        {
            throw new DeviceInUseException(Id, DomainRule.NameLockedWhileInUse, "The name of a device cannot be changed while it is in use.");
        }

        if (IsInUse && brandChanged)
        {
            throw new DeviceInUseException(Id, DomainRule.BrandLockedWhileInUse, "The brand of a device cannot be changed while it is in use.");
        }

        if (!nameChanged && !brandChanged && !stateChanged)
        {
            return false;
        }

        var timestamp = TruncateToMicroseconds(now.ToUniversalTime());
        if (stateChanged)
        {
            _stateChanges.Add(new DeviceStateChanged(Id, State, state, timestamp));
        }

        Name = newName;
        Brand = newBrand;
        State = state;
        UpdatedAt = timestamp;
        return true;
    }

    /// <summary>Guards deletion; in-use devices cannot be deleted.</summary>
    public void EnsureCanBeDeleted()
    {
        if (IsInUse)
        {
            throw new DeviceInUseException(Id, DomainRule.DeleteBlockedWhileInUse, "A device cannot be deleted while it is in use.");
        }
    }

    public void ClearPendingStateChanges() => _stateChanges.Clear();

    private static string NormalizeRequired(string? value, string propertyName, int maxLength)
    {
        if (value is not null && value.Any(char.IsControl))
        {
            throw new DomainValidationException(propertyName, $"{propertyName} must not contain control characters.");
        }

        var trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new DomainValidationException(propertyName, $"{propertyName} is required.");
        }

        if (trimmed.Length > maxLength)
        {
            throw new DomainValidationException(propertyName, $"{propertyName} must not exceed {maxLength} characters.");
        }

        return trimmed;
    }

    // PostgreSQL timestamps have microsecond precision; truncating up front guarantees the value
    // returned on creation is identical to the one read back later.
    private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value) =>
        value.AddTicks(-(value.Ticks % TimeSpan.TicksPerMicrosecond));

    private static void EnsureDefined(DeviceState state)
    {
        if (!Enum.IsDefined(state))
        {
            throw new DomainValidationException(nameof(State), $"'{state}' is not a valid device state.");
        }
    }
}
