using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Net.NetworkInformation;
using Companion.Core;

namespace Companion.Windows;

public sealed class WindowsSensors
{
    private ulong _idle, _kernel, _user;
    private readonly RateCounter _network = new();
    public SensorSnapshot Collect(bool desktopConnected, string lastCommand = "none", SensorProbeResult? probe = null, bool advancedSensors = false)
    {
        var now = DateTimeOffset.UtcNow;
        Dictionary<string, object?> values = SensorCatalog.All.ToDictionary(s => s.Key, _ => (object?)null);
        if (GetSystemPowerStatus(out var power))
        {
            var present = power.BatteryFlag != 255 && (power.BatteryFlag & 128) == 0;
            values["battery"] = present && power.BatteryLifePercent <= 100 ? power.BatteryLifePercent : null;
            values["charging"] = present ? (power.BatteryFlag & 8) != 0 : null;
            values["ac_connected"] = power.ACLineStatus <= 1 ? power.ACLineStatus == 1 : null;
            values["battery_remaining_minutes"] = present && power.ACLineStatus == 0 && power.BatteryLifeTime != uint.MaxValue ? Math.Round(power.BatteryLifeTime / 60.0, 1) : null;
        }
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            if (_kernel != 0 && kernel >= _kernel && user >= _user && idle >= _idle)
            {
                var total = kernel - _kernel + user - _user;
                var idleTicks = idle - _idle;
                if (total > 0) values["cpu"] = Math.Round(100.0 * (total - Math.Min(total, idleTicks)) / total, 1);
            }
            (_idle, _kernel, _user) = (idle, kernel, user);
        }
        var memory = new MemoryStatus { Length = (uint)Marshal.SizeOf<MemoryStatus>() };
        if (GlobalMemoryStatusEx(ref memory))
        {
            values["memory"] = memory.MemoryLoad;
            values["memory_total"] = Math.Round(memory.TotalPhysical / 1e9, 3);
            values["memory_free"] = Math.Round(memory.AvailablePhysical / 1e9, 3);
            values["memory_used"] = Math.Round((memory.TotalPhysical - Math.Min(memory.TotalPhysical, memory.AvailablePhysical)) / 1e9, 3);
        }
        values["cpu_logical"] = Environment.ProcessorCount;
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            values["disk_free"] = Math.Round(drive.AvailableFreeSpace / 1_000_000_000.0, 2);
            values["disk_total"] = Math.Round(drive.TotalSize / 1e9, 2);
            values["disk_used_percent"] = drive.TotalSize > 0 ? Math.Round((1 - (double)drive.AvailableFreeSpace / drive.TotalSize) * 100, 1) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        try
        {
            List<string> active = [];
            double down = 0, up = 0;
            var reported = false;
            var seconds = (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.Wireless80211))
            {
                if (new[] { "virtual", "hyper-v", "vpn", "tap", "tunnel" }.Any(s => nic.Description.Contains(s, StringComparison.OrdinalIgnoreCase))) continue;
                try
                {
                    var statistics = nic.GetIPStatistics();
                    var downKey = nic.Id + ":down"; var upKey = nic.Id + ":up";
                    active.AddRange([downKey, upKey]);
                    var incoming = _network.Sample(downKey, (ulong)Math.Max(0, statistics.BytesReceived), seconds);
                    var outgoing = _network.Sample(upKey, (ulong)Math.Max(0, statistics.BytesSent), seconds);
                    if (incoming is not null && outgoing is not null) { reported = true; down += incoming.Value; up += outgoing.Value; }
                }
                catch (NetworkInformationException) { }
            }
            _network.Retain(active);
            values["network_down"] = reported ? SensorMath.Valid("network_down", down) : null;
            values["network_up"] = reported ? SensorMath.Valid("network_up", up) : null;
        }
        catch (NetworkInformationException) { }
        values["uptime"] = GetTickCount64() / 1000;
        values["user_session"] = desktopConnected;
        values["last_update"] = now.ToString("O");
        values["last_command"] = lastCommand;
        Dictionary<string, SensorMetadata> metadata = [];
        foreach (var sensor in SensorCatalog.All)
        {
            if (sensor.Source != "Windows API")
            {
                var advanced = sensor.Source == "Advanced hardware provider";
                var fresh = probe is not null && now - probe.CollectedAt is var age && age >= TimeSpan.Zero && age <= TimeSpan.FromSeconds(90);
                if (advanced && !advancedSensors) metadata[sensor.Key] = new(sensor.Source, "permission_disabled");
                else if (!fresh) metadata[sensor.Key] = new(sensor.Source, probe is null ? "initializing" : "stale");
                else
                {
                    values[sensor.Key] = SensorMath.Valid(sensor.Key, probe!.Values.GetValueOrDefault(sensor.Key));
                    var source = probe.Metadata.GetValueOrDefault(sensor.Key);
                    metadata[sensor.Key] = new(source?.Source ?? sensor.Source, values[sensor.Key] is null ? source?.Status ?? "not_reported" : "available", source?.SampledAt ?? probe.CollectedAt);
                }
            }
            else metadata[sensor.Key] = new(sensor.Source, values[sensor.Key] is null ? "not_reported" : "available", now);
        }
        return new(now, values, metadata);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatus
    {
        public uint Length, MemoryLoad;
        public ulong TotalPhysical, AvailablePhysical, TotalPageFile, AvailablePageFile, TotalVirtual, AvailableVirtual, AvailableExtendedVirtual;
    }
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetSystemPowerStatus(out PowerStatus status);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);
    [DllImport("kernel32.dll")] private static extern ulong GetTickCount64();
}
