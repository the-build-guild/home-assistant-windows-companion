using System.Runtime.InteropServices;
using Companion.Core;

namespace Companion.Windows;

public sealed class WindowsSensors
{
    private ulong _idle, _kernel, _user;
    public SensorSnapshot Collect(bool desktopConnected, string lastCommand = "none")
    {
        var now = DateTimeOffset.UtcNow;
        Dictionary<string, object?> values = SensorCatalog.All.ToDictionary(s => s.Key, _ => (object?)null);
        if (GetSystemPowerStatus(out var power))
        {
            var present = power.BatteryFlag != 255 && (power.BatteryFlag & 128) == 0;
            values["battery"] = present && power.BatteryLifePercent <= 100 ? power.BatteryLifePercent : null;
            values["charging"] = present ? (power.BatteryFlag & 8) != 0 : null;
            values["ac_connected"] = power.ACLineStatus <= 1 ? power.ACLineStatus == 1 : null;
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
        if (GlobalMemoryStatusEx(ref memory)) values["memory"] = memory.MemoryLoad;
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!);
            values["disk_free"] = Math.Round(drive.AvailableFreeSpace / 1_000_000_000.0, 2);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        values["uptime"] = GetTickCount64() / 1000;
        values["user_session"] = desktopConnected;
        values["last_update"] = now.ToString("O");
        values["last_command"] = lastCommand;
        return new(now, values);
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
