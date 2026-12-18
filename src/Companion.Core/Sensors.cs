namespace Companion.Core;

public sealed record SensorDescription(string Key, string Name, string Type = "sensor", string? Unit = null, string? DeviceClass = null, string? StateClass = null, string Icon = "mdi:desktop-tower-monitor", string Source = "Windows API");
public sealed record SensorMetadata(string Source, string Status, DateTimeOffset? SampledAt = null);
public sealed record SensorSnapshot(DateTimeOffset CollectedAt, IReadOnlyDictionary<string, object?> Values, IReadOnlyDictionary<string, SensorMetadata>? Metadata = null);
public sealed record SensorProbeResult(DateTimeOffset CollectedAt, Dictionary<string, double?> Values, Dictionary<string, SensorMetadata> Metadata);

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
        new("last_command", "Last command result", Icon: "mdi:check-network-outline"),
        new("cpu_logical", "Logical processors", Icon: "mdi:cpu-64-bit"),
        new("memory_used", "Memory used", Unit: "GB", DeviceClass: "data_size", StateClass: "measurement", Icon: "mdi:memory"),
        new("memory_free", "Memory available", Unit: "GB", DeviceClass: "data_size", StateClass: "measurement", Icon: "mdi:memory"),
        new("memory_total", "Physical memory", Unit: "GB", DeviceClass: "data_size", Icon: "mdi:memory"),
        new("disk_total", "System disk capacity", Unit: "GB", DeviceClass: "data_size", Icon: "mdi:harddisk"),
        new("disk_used_percent", "System disk used", Unit: "%", StateClass: "measurement", Icon: "mdi:harddisk"),
        new("battery_remaining_minutes", "Battery estimated time remaining", Unit: "min", DeviceClass: "duration", Icon: "mdi:battery-clock"),
        new("network_down", "Network receive rate", Unit: "B/s", DeviceClass: "data_rate", StateClass: "measurement", Icon: "mdi:download-network"),
        new("network_up", "Network send rate", Unit: "B/s", DeviceClass: "data_rate", StateClass: "measurement", Icon: "mdi:upload-network"),
        new("cpu_clock", "CPU reported clock", Unit: "MHz", DeviceClass: "frequency", StateClass: "measurement", Icon: "mdi:speedometer", Source: "Windows WMI"),
        new("cpu_cores", "Physical CPU cores", Icon: "mdi:cpu-64-bit", Source: "Windows WMI"),
        new("battery_design_capacity", "Battery design capacity", Unit: "Wh", Icon: "mdi:battery-outline", Source: "Windows WMI"),
        new("battery_full_capacity", "Battery full-charge capacity", Unit: "Wh", Icon: "mdi:battery-high", Source: "Windows WMI"),
        new("battery_remaining_capacity", "Battery remaining energy", Unit: "Wh", Icon: "mdi:battery-medium", Source: "Windows WMI"),
        new("battery_health", "Battery capacity health", Unit: "%", Icon: "mdi:battery-heart", Source: "Windows WMI"),
        new("battery_voltage", "Battery voltage", Unit: "V", DeviceClass: "voltage", StateClass: "measurement", Icon: "mdi:flash", Source: "Windows WMI"),
        new("battery_charge_power", "Battery charge power", Unit: "W", DeviceClass: "power", StateClass: "measurement", Icon: "mdi:battery-charging", Source: "Windows WMI"),
        new("battery_discharge_power", "Battery discharge power", Unit: "W", DeviceClass: "power", StateClass: "measurement", Icon: "mdi:battery-minus", Source: "Windows WMI"),
        new("battery_cycles", "Battery reported cycle count", Icon: "mdi:battery-sync", Source: "Windows WMI"),
        new("disk_temperature", "System disk temperature", Unit: "°C", DeviceClass: "temperature", StateClass: "measurement", Icon: "mdi:thermometer", Source: "Windows storage provider"),
        new("disk_wear", "System disk reported wear", Unit: "%", Icon: "mdi:harddisk", Source: "Windows storage provider"),
        new("disk_read", "Disk read rate (all disks)", Unit: "B/s", DeviceClass: "data_rate", StateClass: "measurement", Icon: "mdi:harddisk", Source: "Windows performance counters"),
        new("disk_write", "Disk write rate (all disks)", Unit: "B/s", DeviceClass: "data_rate", StateClass: "measurement", Icon: "mdi:harddisk", Source: "Windows performance counters"),
        new("gpu_usage", "Busiest GPU 3D engine", Unit: "%", StateClass: "measurement", Icon: "mdi:expansion-card", Source: "Windows performance counters"),
        new("gpu_memory", "GPU dedicated memory used (total)", Unit: "MB", DeviceClass: "data_size", StateClass: "measurement", Icon: "mdi:expansion-card", Source: "Windows performance counters"),
        new("thermal_zone_temperature", "ACPI thermal zone (not CPU core)", Unit: "°C", DeviceClass: "temperature", StateClass: "measurement", Icon: "mdi:thermometer", Source: "Windows ACPI"),
        new("cpu_temperature", "CPU package temperature", Unit: "°C", DeviceClass: "temperature", StateClass: "measurement", Icon: "mdi:thermometer", Source: "Advanced hardware provider"),
        new("gpu_temperature", "GPU temperature", Unit: "°C", DeviceClass: "temperature", StateClass: "measurement", Icon: "mdi:thermometer", Source: "Advanced hardware provider"),
        new("board_temperature", "Motherboard temperature", Unit: "°C", DeviceClass: "temperature", StateClass: "measurement", Icon: "mdi:thermometer", Source: "Advanced hardware provider"),
        new("cpu_power", "CPU package power", Unit: "W", DeviceClass: "power", StateClass: "measurement", Icon: "mdi:flash", Source: "Advanced hardware provider"),
        new("gpu_power", "GPU reported power", Unit: "W", DeviceClass: "power", StateClass: "measurement", Icon: "mdi:flash", Source: "Advanced hardware provider"),
        new("system_fan", "Fastest reported system fan", Unit: "rpm", StateClass: "measurement", Icon: "mdi:fan", Source: "Advanced hardware provider"),
        new("gpu_fan", "Fastest reported GPU fan", Unit: "rpm", StateClass: "measurement", Icon: "mdi:fan", Source: "Advanced hardware provider")
    ];
    public static readonly SensorDescription[] Probed = All.Where(s => s.Source != "Windows API").ToArray();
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
