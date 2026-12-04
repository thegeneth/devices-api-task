using System.Diagnostics.Metrics;
using System.Text.Json;
using DevicesApi.Domain;

namespace DevicesApi.Api;

/// <summary>Business metrics of the Devices API (exported through OpenTelemetry when enabled).</summary>
public sealed class ApiMetrics
{
    public const string MeterName = "DevicesApi";

    private readonly Counter<long> _ruleViolations;
    private readonly Counter<long> _concurrencyConflicts;
    private readonly Counter<long> _idempotentReplays;
    private volatile IReadOnlyDictionary<DeviceState, int> _inventory = new Dictionary<DeviceState, int>();

    public ApiMetrics(IMeterFactory meterFactory)
    {
        ArgumentNullException.ThrowIfNull(meterFactory);
        var meter = meterFactory.Create(MeterName);
        _ruleViolations = meter.CreateCounter<long>(
            "devices.rule_violations", unit: "{violation}", description: "Requests rejected by a domain rule.");
        _concurrencyConflicts = meter.CreateCounter<long>(
            "devices.concurrency_conflicts", unit: "{conflict}", description: "Writes rejected because the device changed concurrently.");
        _idempotentReplays = meter.CreateCounter<long>(
            "devices.idempotent_replays", unit: "{replay}", description: "Create requests answered from a stored idempotent response.");
        meter.CreateObservableGauge(
            "devices.inventory",
            () => _inventory.Select(kv => new Measurement<int>(kv.Value, new KeyValuePair<string, object?>("state", kv.Key.ToName()))),
            unit: "{device}",
            description: "Number of devices per state (refreshed periodically).");
    }

    public void RuleViolation(DomainRule rule) =>
        _ruleViolations.Add(1, new KeyValuePair<string, object?>("rule", JsonNamingPolicy.KebabCaseLower.ConvertName(rule.ToString())));

    public void ConcurrencyConflict() => _concurrencyConflicts.Add(1);

    public void IdempotentReplay() => _idempotentReplays.Add(1);

    public void SetInventory(IReadOnlyDictionary<DeviceState, int> countsByState) => _inventory = countsByState;
}
