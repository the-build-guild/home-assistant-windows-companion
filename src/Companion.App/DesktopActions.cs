using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Speech.Synthesis;
using Companion.Core;

namespace Companion.App;

public sealed class DesktopActions(Func<string, CancellationToken, Task>? powerRequest = null)
{
    private readonly Func<string, CancellationToken, Task> _powerRequest = powerRequest ?? StartShutdownAsync;
    public async Task ExecuteAsync(ControlCommand command, CompanionSettings settings, Action<string, string> notify, CancellationToken ct)
    {
        if (command.IsExpired(DateTimeOffset.UtcNow)) throw new TimeoutException("Command expired.");
        if (!settings.Permissions.Allows(command.Action)) throw new UnauthorizedAccessException("Permission disabled.");
        switch (command.Action)
        {
            case "notify": notify(command.Title, command.Message); return;
            case "speak": await SpeakAsync(command.Message, ct); return;
            case "lock": if (!LockWorkStation()) throw new Win32Exception(); return;
            case "sleep": if (!SetSuspendState(false, false, false)) throw new Win32Exception(); return;
            case "shutdown": await _powerRequest("/s", ct); return;
            case "restart": await _powerRequest("/r", ct); return;
            case "media_play_pause": MediaKey(0xB3); return;
            case "media_next": MediaKey(0xB0); return;
            case "media_previous": MediaKey(0xB1); return;
            case "volume_mute": MediaKey(0xAD); return;
            case "volume_down": MediaKey(0xAE); return;
            case "volume_up": MediaKey(0xAF); return;
            case "custom":
                var preset = settings.Presets.SingleOrDefault(p => p.Id == command.PresetId) ?? throw new InvalidOperationException("Unknown preset.");
                await RunPresetAsync(preset, ct);
                return;
            default: throw new InvalidOperationException("Unknown action.");
        }
    }

    public static async Task SpeakAsync(string message, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        using var synth = new SpeechSynthesizer();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        synth.SpeakCompleted += (_, e) =>
        {
            if (e.Error is not null) completion.TrySetException(new IOException("Speech output failed."));
            else if (e.Cancelled) completion.TrySetCanceled();
            else completion.TrySetResult();
        };
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(60));
        using var registration = deadline.Token.Register(() => synth.SpeakAsyncCancelAll());
        synth.SetOutputToDefaultAudioDevice();
        synth.SpeakAsync(message);
        await completion.Task.WaitAsync(deadline.Token);
    }

    private static async Task StartShutdownAsync(string action, CancellationToken ct)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "shutdown.exe")) { UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add(action);
        info.ArgumentList.Add("/t");
        info.ArgumentList.Add("0");
        // Never pass /f: do not request forced application termination.
        using var process = Process.Start(info) ?? throw new IOException("Could not request the power action.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        await process.WaitForExitAsync(deadline.Token);
        if (process.ExitCode != 0) throw new IOException("Windows refused the power request.");
    }

    private static async Task RunPresetAsync(CommandPreset preset, CancellationToken ct)
    {
        if (!File.Exists(preset.Executable)) throw new FileNotFoundException("Preset executable is missing.");
        var info = new ProcessStartInfo(preset.Executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(preset.Executable)! };
        foreach (var argument in preset.Arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new IOException("Could not start preset.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(preset.TimeoutSeconds));
        try
        {
            await Task.WhenAll(process.WaitForExitAsync(deadline.Token), DrainAsync(process.StandardOutput, deadline.Token), DrainAsync(process.StandardError, deadline.Token));
            if (process.ExitCode != 0) throw new IOException("Preset returned an error.");
        }
        finally
        {
            if (!process.HasExited) { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } }
        }
    }
    private static async Task DrainAsync(StreamReader reader, CancellationToken ct)
    {
        var buffer = new char[1024];
        var total = 0;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), ct)) > 0)
        {
            total += read;
            if (total > 65536) throw new IOException("Preset output exceeded its limit.");
        }
    }
    private static void MediaKey(byte key) { keybd_event(key, 0, 0, UIntPtr.Zero); keybd_event(key, 0, 2, UIntPtr.Zero); }
    [DllImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool LockWorkStation();
    [DllImport("powrprof.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate, [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool disableWakeEvent);
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
