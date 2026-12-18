using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Companion.Core;
using Microsoft.Win32.SafeHandles;

namespace Companion.Windows;

public static class StorageTemperature
{
    public static double? ReadSystemDisk()
    {
        var volumeName = "\\\\.\\" + Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\');
        using var volume = CreateFile(volumeName, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (volume.IsInvalid) return null;
        var extents = new byte[8192];
        if (!DeviceIoControl(volume, 0x00560000, [], 0, extents, extents.Length, out var length, IntPtr.Zero) || length < 32 || BinaryPrimitives.ReadUInt32LittleEndian(extents) != 1) return null;
        var index = BinaryPrimitives.ReadUInt32LittleEndian(extents.AsSpan(8));
        using var disk = CreateFile("\\\\.\\PhysicalDrive" + index, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (disk.IsInvalid) return null;
        var query = new byte[12];
        // STORAGE_PROPERTY_ID.StorageDeviceTemperatureProperty = 52; PropertyStandardQuery = 0.
        BinaryPrimitives.WriteUInt32LittleEndian(query, 52);
        var descriptor = new byte[4096];
        if (!DeviceIoControl(disk, 0x002D1400, query, query.Length, descriptor, descriptor.Length, out var returned, IntPtr.Zero)) return null;
        return Decode(descriptor.AsSpan(0, checked((int)returned)));
    }

    public static double? Decode(ReadOnlySpan<byte> descriptor)
    {
        // WinSDK STORAGE_TEMPERATURE_DATA_DESCRIPTOR: 24-byte header, 16-byte entries.
        if (descriptor.Length < 40 || BinaryPrimitives.ReadUInt32LittleEndian(descriptor) < 40) return null;
        var declaredSize = BinaryPrimitives.ReadUInt32LittleEndian(descriptor[4..]);
        var count = BinaryPrimitives.ReadUInt16LittleEndian(descriptor[12..]);
        if (declaredSize > descriptor.Length || count == 0 || count > (descriptor.Length - 24) / 16) return null;
        double? hottest = null;
        for (var item = 0; item < count; item++)
        {
            var at = 24 + item * 16;
            var index = BinaryPrimitives.ReadUInt16LittleEndian(descriptor[at..]);
            var value = BinaryPrimitives.ReadInt16LittleEndian(descriptor[(at + 2)..]);
            if (value == short.MinValue) continue; // The documented 'not reported' sentinel, not zero Celsius.
            var temperature = SensorMath.Valid("disk_temperature", value);
            if (temperature is null) continue;
            if (index == 0) return temperature;
            hottest = hottest is null ? temperature : Math.Max(hottest.Value, temperature.Value);
        }
        return hottest;
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint sharing, IntPtr security, uint disposition, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputLength, byte[] output, int outputLength, out uint returned, IntPtr overlapped);
}
