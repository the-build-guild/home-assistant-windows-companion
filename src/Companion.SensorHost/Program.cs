using Companion.Core;
using Companion.SensorHost;

var collector = new WindowsProbe();
collector.Emit();
await Task.WhenAll(
    Task.Run(() => collector.Run("Windows WMI", collector.BatteryAndCpu)),
    Task.Run(() => collector.Run("Windows storage provider", collector.Storage)),
    Task.Run(() => collector.Run("Windows performance counters", collector.Performance)),
    Task.Run(() => collector.Run("Windows ACPI", collector.Thermal)),
    Task.Run(() => collector.Advanced(args.Contains("--advanced")))
);
return 0;
