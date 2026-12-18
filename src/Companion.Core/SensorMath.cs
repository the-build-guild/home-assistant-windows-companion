namespace Companion.Core;

public static class SensorMath
{
    public static double? Valid(string key, double? value)
    {
        if (value is null || !double.IsFinite(value.Value)) return null;
        if (key is "cpu_clock" or "cpu_cores" or "battery_design_capacity" or "battery_full_capacity" or "battery_voltage" && value <= 0) return null;
        if (key.EndsWith("temperature", StringComparison.Ordinal)) return value is >= -50 and <= 180 ? value : null;
        var maximum = key.Contains("fan", StringComparison.Ordinal) ? 100_000 : key.Contains("power", StringComparison.Ordinal) ? 5_000 : key is "gpu_usage" or "disk_wear" or "disk_used_percent" ? 100 : key == "battery_health" ? 200 : key == "battery_voltage" ? 1000 : 1e13;
        return value >= 0 && value <= maximum ? Math.Round(value.Value, 3) : null;
    }
    public static double? MilliUnits(double? value) => value is null or uint.MaxValue || !double.IsFinite(value.Value) || value < 0 ? null : value / 1000.0;
    public static double? Health(double? full, double? design) => full is > 0 && design is > 0 ? Valid("battery_health", full / design * 100) : null;
    public static double? DeciKelvinToCelsius(double? value) => value is > 0 ? Valid("thermal_zone_temperature", value / 10.0 - 273.15) : null;
}

public sealed class RateCounter
{
    private readonly Dictionary<string, (ulong Counter, double Seconds)> _samples = new(StringComparer.Ordinal);
    public double? Sample(string key, ulong counter, double seconds)
    {
        var previous = _samples.GetValueOrDefault(key);
        _samples[key] = (counter, seconds);
        if (previous.Seconds <= 0 || seconds <= previous.Seconds || counter < previous.Counter) return null;
        return (counter - previous.Counter) / (seconds - previous.Seconds);
    }
    public void Retain(IEnumerable<string> keys)
    {
        var active = keys.ToHashSet(StringComparer.Ordinal);
        foreach (var key in _samples.Keys.Where(k => !active.Contains(k)).ToArray()) _samples.Remove(key);
    }
}

public sealed record HardwareSensorReading(string Identifier, string Name, string Type, double? Value);
public static class HardwareSensorSelection
{
    public static Dictionary<string, double?> Select(IEnumerable<HardwareSensorReading> source)
    {
        var data = source.Where(s => s.Value is not null && double.IsFinite(s.Value.Value)).ToArray();
        static bool Gpu(HardwareSensorReading s) => s.Identifier.Contains("gpu", StringComparison.OrdinalIgnoreCase);
        static bool Cpu(HardwareSensorReading s) => s.Identifier.Contains("cpu", StringComparison.OrdinalIgnoreCase);
        double? Pick(string type, Func<HardwareSensorReading, bool> filter) => data.Where(s => s.Type.Equals(type, StringComparison.OrdinalIgnoreCase) && filter(s)).Select(s => s.Value).DefaultIfEmpty(null).Max();
        return new()
        {
            ["cpu_temperature"] = Pick("Temperature", s => Cpu(s) && (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) || s.Name.Contains("Tctl", StringComparison.OrdinalIgnoreCase) || s.Name.Contains("Tdie", StringComparison.OrdinalIgnoreCase))),
            ["gpu_temperature"] = Pick("Temperature", Gpu),
            ["board_temperature"] = Pick("Temperature", s => !Gpu(s) && !Cpu(s) && (s.Name.Contains("Motherboard", StringComparison.OrdinalIgnoreCase) || s.Name.Contains("System", StringComparison.OrdinalIgnoreCase))),
            ["cpu_power"] = Pick("Power", s => Cpu(s) && (s.Name.Contains("Package", StringComparison.OrdinalIgnoreCase) || s.Name.Contains("Total", StringComparison.OrdinalIgnoreCase))),
            ["gpu_power"] = Pick("Power", Gpu),
            ["system_fan"] = Pick("Fan", s => !Gpu(s)),
            ["gpu_fan"] = Pick("Fan", Gpu)
        };
    }
}
