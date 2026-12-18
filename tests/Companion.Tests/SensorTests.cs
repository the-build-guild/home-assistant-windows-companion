using System.Text.Json;
using System.Buffers.Binary;
using Companion.Core;
using Companion.Windows;
using Xunit;

namespace Companion.Tests;

public sealed class SensorTests
{
    [Fact] public void StorageTemperatureDescriptorUsesSignedCelsiusAndUnknownSentinel()
    {
        var data = new byte[40]; BinaryPrimitives.WriteUInt32LittleEndian(data, 40); BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), 40); BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(26), 53); Assert.Equal(53.0, StorageTemperature.Decode(data));
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(26), short.MinValue); Assert.Null(StorageTemperature.Decode(data));
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(26), 0); Assert.Equal(0.0, StorageTemperature.Decode(data));
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(12), ushort.MaxValue); Assert.Null(StorageTemperature.Decode(data));
        Assert.Null(StorageTemperature.Decode(data.AsSpan(0, 30)));
    }
    [Theory]
    [InlineData("cpu_temperature", 85.5, true)] [InlineData("cpu_temperature", 500, false)]
    [InlineData("gpu_temperature", -10, true)] [InlineData("gpu_temperature", -100, false)]
    [InlineData("gpu_usage", 101, false)] [InlineData("gpu_usage", 0, true)]
    [InlineData("system_fan", -1, false)] [InlineData("system_fan", 2500, true)]
    [InlineData("cpu_power", 25.5, true)] [InlineData("cpu_power", 100000, false)]
    [InlineData("battery_full_capacity", 0, false)] [InlineData("battery_voltage", 0, false)] [InlineData("battery_charge_power", 0, true)]
    public void InvalidReadingsAreUnavailableRatherThanClampedOrInvented(string key, double value, bool valid) => Assert.Equal(valid, SensorMath.Valid(key, value) is not null);
    [Fact] public void NonfiniteReadingsAreUnavailable() { Assert.Null(SensorMath.Valid("cpu_temperature", double.NaN)); Assert.Null(SensorMath.Valid("gpu_power", double.PositiveInfinity)); }
    [Fact] public void BatteryWindowsUnitsAndUnknownSentinelsAreConverted()
    {
        Assert.Equal(50.0, SensorMath.MilliUnits(50000)); Assert.Equal(12.3, SensorMath.MilliUnits(12300));
        Assert.Null(SensorMath.MilliUnits(uint.MaxValue)); Assert.Null(SensorMath.MilliUnits(null));
        Assert.Null(SensorMath.Health(40, null)); Assert.Equal(80.0, SensorMath.Health(40, 50));
        Assert.Null(SensorMath.Health(0, 0));
    }
    [Fact] public void AcpiTemperatureIsDeciKelvinAndNeverAssumedCpuTemperature()
    {
        Assert.Equal(26.85, SensorMath.DeciKelvinToCelsius(3000)!.Value, 2);
        Assert.Null(SensorMath.DeciKelvinToCelsius(0));
        Assert.Contains("not CPU", SensorCatalog.All.Single(s => s.Key == "thermal_zone_temperature").Name);
    }
    [Fact] public void NetworkRatesHandleFirstSampleResetAndInvalidClock()
    {
        var rates = new RateCounter();
        Assert.Null(rates.Sample("test", 1000, 1)); Assert.Equal(100, rates.Sample("test", 1500, 6));
        Assert.Null(rates.Sample("test", 10, 7)); Assert.Null(rates.Sample("test", 20, 7));
        Assert.Equal(10, rates.Sample("test", 30, 8)); rates.Retain([]); Assert.Null(rates.Sample("test", 40, 9));
    }
    [Fact] public void HardwareSensorSelectionSeparatesTemperaturePowerAndFanUnits()
    {
        var data = HardwareSensorSelection.Select([
            new("/intelcpu/0/temperature/0", "CPU Package", "Temperature", 70),
            new("/intelcpu/0/power/0", "CPU Package", "Power", 15),
            new("/gpu-intel/0/temperature/0", "GPU Core", "Temperature", 60),
            new("/gpu-intel/0/fan/0", "GPU", "Fan", 1200),
            new("/lpc/0/fan/0", "System", "Fan", 1500),
            new("/gpu-intel/0/control/0", "GPU Fan percent", "Control", 50)
        ]);
        Assert.Equal(70, data["cpu_temperature"]); Assert.Equal(15, data["cpu_power"]);
        Assert.Equal(60, data["gpu_temperature"]); Assert.Equal(1200, data["gpu_fan"]); Assert.Equal(1500, data["system_fan"]);
        Assert.Null(data["board_temperature"]);
    }
    [Fact] public void MissingHardwareProviderDoesNotFabricateZeros() => Assert.All(HardwareSensorSelection.Select([]).Values, Assert.Null);
    [Fact] public void AdvancedReadingsAreMaskedImmediatelyWhenPermissionIsOff()
    {
        var probe = new SensorProbeResult(DateTimeOffset.UtcNow, new() { ["cpu_temperature"] = 70, ["disk_temperature"] = 45 }, new() { ["cpu_temperature"] = new("Advanced hardware provider", "available") });
        var snapshot = new WindowsSensors().Collect(false, probe: probe, advancedSensors: false);
        Assert.Null(snapshot.Values["cpu_temperature"]); Assert.Equal("permission_disabled", snapshot.Metadata!["cpu_temperature"].Status);
        Assert.Equal(45.0, snapshot.Values["disk_temperature"]);
    }
    [Fact] public void StaleProbeCannotLookFreshWhenBatteryHeartbeatContinues()
    {
        var probe = new SensorProbeResult(DateTimeOffset.UtcNow.AddMinutes(-5), new() { ["disk_temperature"] = 45 }, new());
        var snapshot = new WindowsSensors().Collect(false, probe: probe);
        Assert.Null(snapshot.Values["disk_temperature"]); Assert.Equal("stale", snapshot.Metadata!["disk_temperature"].Status);
        Assert.NotNull(snapshot.Values["last_update"]);
    }
    [Fact] public void NativeMemoryAndCapacitySensorsHaveConsistentUnits()
    {
        var snapshot = new WindowsSensors().Collect(false);
        var total = Convert.ToDouble(snapshot.Values["memory_total"]); var used = Convert.ToDouble(snapshot.Values["memory_used"]); var free = Convert.ToDouble(snapshot.Values["memory_free"]);
        Assert.True(total > 0); Assert.InRange(Math.Abs(total - used - free), 0, 0.005);
        Assert.True(Convert.ToDouble(snapshot.Values["disk_total"]) >= Convert.ToDouble(snapshot.Values["disk_free"]));
    }
    [Fact] public async Task MissingProbeDoesNotStopNativeSensors()
    {
        var probe = await new SensorProbeClient("Z:\\does-not-exist\\probe.exe").ReadAsync(false, CancellationToken.None);
        Assert.All(probe.Values.Values, Assert.Null);
        Assert.Equal("probe_not_installed", probe.Metadata["disk_temperature"].Status);
    }
    [Fact] public async Task ProbeHangIsTerminatedWithinDeadline()
    {
        var executable = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var client = new SensorProbeClient(executable, TimeSpan.FromSeconds(2), ["-NoProfile", "-Command", "Start-Sleep -Seconds 30"]);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = await client.ReadAsync(false, CancellationToken.None);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10)); Assert.All(result.Values.Values, Assert.Null);
    }
    [Fact] public async Task MalformedProbeOutputIsRejectedWithoutParsingAsSensorData()
    {
        var executable = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var client = new SensorProbeClient(executable, arguments: ["-NoProfile", "-Command", "[Console]::WriteLine('invalid-json')"]);
        await Assert.ThrowsAnyAsync<JsonException>(() => client.ReadAsync(false, CancellationToken.None));
    }
}
