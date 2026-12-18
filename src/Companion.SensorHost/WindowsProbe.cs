using System.Globalization;
using System.Management;
using System.Text.RegularExpressions;
using Companion.Core;
using Companion.Windows;

namespace Companion.SensorHost;

public sealed class WindowsProbe
{
    private readonly object _sync = new();
    private readonly Dictionary<string, double?> _values = SensorCatalog.Probed.ToDictionary(s => s.Key, _ => (double?)null);
    private readonly Dictionary<string, SensorMetadata> _metadata = SensorCatalog.Probed.ToDictionary(s => s.Key, s => new SensorMetadata(s.Source, "initializing"));
    public void Emit()
    {
        lock (_sync) Console.WriteLine(JsonDefaults.Serialize(new SensorProbeResult(DateTimeOffset.UtcNow, _values, _metadata)));
    }
    public void Run(string source, Action collect)
    {
        try { collect(); }
        catch (Exception) { /* An individual Windows provider can be missing, inaccessible or unsupported. */ }
        finally
        {
            lock (_sync)
            {
                foreach (var sensor in SensorCatalog.Probed.Where(s => s.Source == source))
                    if (_metadata[sensor.Key].Status == "initializing") _metadata[sensor.Key] = new(source, "not_reported");
                Emit();
            }
        }
    }
    private void Put(string key, double? value)
    {
        lock (_sync)
        {
            _values[key] = SensorMath.Valid(key, value);
            _metadata[key] = new(SensorCatalog.All.Single(s => s.Key == key).Source, _values[key] is null ? "not_reported" : "available", DateTimeOffset.UtcNow);
        }
    }
    private static double? Number(object? value)
    {
        if (value is null) return null;
        try { var number = Convert.ToDouble(value, CultureInfo.InvariantCulture); return number == uint.MaxValue || !double.IsFinite(number) ? null : number; }
        catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException) { return null; }
    }
    private static double? First(string scope, string query, string property)
    {
        try
        {
            using var searcher = Searcher(scope, query);
            using var found = searcher.Get();
            foreach (ManagementObject item in found) using (item) return Number(item[property]);
        }
        catch (ManagementException) { }
        return null;
    }
    private static ManagementObjectSearcher Searcher(string scope, string query) => new(new ManagementScope(scope), new ObjectQuery(query), new System.Management.EnumerationOptions { Timeout = TimeSpan.FromSeconds(2), ReturnImmediately = true });
    public void BatteryAndCpu()
    {
        Put("cpu_clock", First("root/cimv2", "SELECT CurrentClockSpeed FROM Win32_Processor", "CurrentClockSpeed"));
        Put("cpu_cores", First("root/cimv2", "SELECT NumberOfCores FROM Win32_Processor", "NumberOfCores"));
        var full = SensorMath.MilliUnits(First("root/WMI", "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity", "FullChargedCapacity"));
        var design = SensorMath.MilliUnits(First("root/WMI", "SELECT DesignedCapacity FROM BatteryStaticData", "DesignedCapacity"));
        Put("battery_full_capacity", full); Put("battery_design_capacity", design); Put("battery_health", SensorMath.Health(full, design));
        foreach (var (property, key) in new[] { ("RemainingCapacity", "battery_remaining_capacity"), ("Voltage", "battery_voltage"), ("ChargeRate", "battery_charge_power"), ("DischargeRate", "battery_discharge_power") })
            Put(key, SensorMath.MilliUnits(First("root/WMI", "SELECT " + property + " FROM BatteryStatus", property)));
        Put("battery_cycles", First("root/WMI", "SELECT CycleCount FROM BatteryCycleCount", "CycleCount"));
    }
    public void Storage()
    {
        Put("disk_temperature", StorageTemperature.ReadSystemDisk());
        Emit();
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
        var diskIndex = First("root/cimv2", "ASSOCIATORS OF {Win32_LogicalDisk.DeviceID='" + drive + "'} WHERE AssocClass=Win32_LogicalDiskToPartition", "DiskIndex");
        if (diskIndex is null) return;
        using var searcher = Searcher("root/Microsoft/Windows/Storage", "SELECT * FROM MSFT_PhysicalDisk WHERE DeviceId='" + diskIndex.Value.ToString(CultureInfo.InvariantCulture) + "'");
        using var disks = searcher.Get();
        foreach (ManagementObject disk in disks)
        {
            using (disk)
            using (var result = disk.InvokeMethod("GetStorageReliabilityCounter", null, null))
            {
                if (result?["StorageReliabilityCounter"] is not ManagementBaseObject counter) continue;
                using (counter)
                {
                    var temperature = Number(counter["Temperature"]);
                    lock (_sync) if (_values["disk_temperature"] is null) Put("disk_temperature", temperature is > 0 ? temperature : null);
                    Put("disk_wear", Number(counter["Wear"]));
                }
            }
            return;
        }
    }
    public void Performance()
    {
        Put("disk_read", First("root/cimv2", "SELECT DiskReadBytesPersec FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk WHERE Name='_Total'", "DiskReadBytesPersec"));
        Put("disk_write", First("root/cimv2", "SELECT DiskWriteBytesPersec FROM Win32_PerfFormattedData_PerfDisk_PhysicalDisk WHERE Name='_Total'", "DiskWriteBytesPersec"));
        try
        {
            using var gpu = Searcher("root/cimv2", "SELECT Name,UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine");
            using var engines = gpu.Get();
            Dictionary<string, double> totals = [];
            foreach (ManagementObject engine in engines)
                using (engine)
                {
                    var name = engine["Name"]?.ToString() ?? "";
                    var match = Regex.Match(name, "luid_[a-zA-Z0-9_]+_phys_[0-9]+_eng_[0-9]+_engtype_3D$", RegexOptions.IgnoreCase);
                    if (match.Success && Number(engine["UtilizationPercentage"]) is { } value) totals[match.Value] = totals.GetValueOrDefault(match.Value) + value;
                }
            Put("gpu_usage", totals.Count > 0 ? Math.Min(100, totals.Values.Max()) : null);
        }
        catch (ManagementException) { }
        try
        {
            using var memory = Searcher("root/cimv2", "SELECT DedicatedUsage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUAdapterMemory");
            using var adapters = memory.Get();
            double total = 0; var present = false;
            foreach (ManagementObject adapter in adapters) using (adapter) if (Number(adapter["DedicatedUsage"]) is { } bytes) { total += bytes; present = true; }
            Put("gpu_memory", present ? total / 1e6 : null);
        }
        catch (ManagementException) { }
    }
    public void Thermal() => Put("thermal_zone_temperature", SensorMath.DeciKelvinToCelsius(First("root/WMI", "SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature", "CurrentTemperature")));
    public void Advanced(bool enabled)
    {
        if (!enabled)
        {
            lock (_sync)
                foreach (var sensor in SensorCatalog.Probed.Where(s => s.Source == "Advanced hardware provider")) _metadata[sensor.Key] = new(sensor.Source, "permission_disabled");
            Emit(); return;
        }
        Run("Advanced hardware provider", () =>
        {
            List<HardwareSensorReading> readings = [];
            using var searcher = Searcher("root/LibreHardwareMonitor", "SELECT Identifier,Name,SensorType,Value FROM Sensor");
            using var sensors = searcher.Get();
            foreach (ManagementObject sensor in sensors) using (sensor) readings.Add(new(sensor["Identifier"]?.ToString() ?? "", sensor["Name"]?.ToString() ?? "", sensor["SensorType"]?.ToString() ?? "", Number(sensor["Value"])));
            foreach (var (key, value) in HardwareSensorSelection.Select(readings)) Put(key, value);
        });
    }
}
