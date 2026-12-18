namespace Companion.Core;

public sealed record SensorDescription(string Key, string Name, string Type = "sensor", string? Unit = null, string? DeviceClass = null, string? StateClass = null, string Icon = "mdi:desktop-tower-monitor");
public sealed record SensorSnapshot(DateTimeOffset CollectedAt, IReadOnlyDictionary<string, object?> Values);

public static class SensorCatalog
{
    public static readonly SensorDescription[] All =
    [
        new("battery", "Battery", Unit: "%", DeviceClass: "battery", StateClass: "measurement", Icon: "mdi:battery"),
        new("charging", "Charging", "binary_sensor", DeviceClass: "battery_charging", Icon: "mdi:battery-charging"),
        new("ac_connected", "AC connected", "binary_sensor", DeviceClass: "plug", Icon: "mdi:power-plug"),
        new("cpu", "CPU usage", Unit: "%", StateClass: "measurement", Icon: "mdi:cpu-64-bit"),
        new("memory", "Memory usage", Unit: "%", StateClass: "measurement", Icon: "mdi:memory"),
        new("disk_free", "System disk free", Unit: "GB", DeviceClass: "data_size", StateClass: "measurement", Icon: "mdi:harddisk"),
        new("uptime", "Uptime", Unit: "s", DeviceClass: "duration", StateClass: "measurement", Icon: "mdi:timer-outline"),
        new("user_session", "Desktop companion connected", "binary_sensor", DeviceClass: "connectivity", Icon: "mdi:account"),
        new("last_update", "Last update", DeviceClass: "timestamp", Icon: "mdi:clock-check-outline"),
        new("last_command", "Last command result", Icon: "mdi:check-network-outline")
    ];
}

public enum ChargeDecision { Keep, TurnOn, TurnOff }
public static class ChargePolicy
{
    public static ChargeDecision Evaluate(double? battery, int start, int stop, bool fullCharge, bool fresh)
    {
        if (start is < 0 or > 99 || stop is < 1 or > 100 || start >= stop) throw new ArgumentException("Start must be below stop.");
        if (fullCharge || !fresh || battery is null || !double.IsFinite(battery.Value) || battery is < 0 or > 100) return ChargeDecision.TurnOn;
        return battery <= start ? ChargeDecision.TurnOn : battery >= stop ? ChargeDecision.TurnOff : ChargeDecision.Keep;
    }
}

public static class RetryPolicy
{
    public static TimeSpan Delay(int attempt, double jitter = 0.5) => TimeSpan.FromSeconds(Math.Min(60, Math.Pow(2, Math.Clamp(attempt, 0, 6))) + Math.Clamp(jitter, 0, 1));
}
