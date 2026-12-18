using System.Diagnostics;
using System.Text;
using Companion.Core;

namespace Companion.Windows;

public sealed class SensorProbeClient(string executable, TimeSpan? timeout = null, IReadOnlyList<string>? arguments = null)
{
    public async Task<SensorProbeResult> ReadAsync(bool advanced, CancellationToken ct)
    {
        if (!File.Exists(executable)) return Missing("probe_not_installed");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        if (arguments is not null) foreach (var argument in arguments) start.ArgumentList.Add(argument);
        if (advanced) start.ArgumentList.Add("--advanced");
        using var containment = new KillOnCloseJob();
        using var process = Process.Start(start) ?? throw new IOException("Sensor probe could not start.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout ?? TimeSpan.FromSeconds(10));
        SensorProbeResult? latest = null;
        var read = ReadFramesAsync(process.StandardOutput, value => latest = value, deadline.Token);
        var errors = DrainAsync(process.StandardError, deadline.Token);
        try { containment.Assign(process); await Task.WhenAll(process.WaitForExitAsync(deadline.Token), read, errors); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (Exception ex) when (ex is InvalidOperationException or TimeoutException) { }
            }
        }
        ct.ThrowIfCancellationRequested();
        if (latest is null) return Missing("probe_failed");
        return latest with { Metadata = latest.Metadata.ToDictionary(p => p.Key, p => p.Value.Status == "initializing" ? p.Value with { Status = "probe_timeout" } : p.Value) };
    }
    private static async Task ReadFramesAsync(StreamReader reader, Action<SensorProbeResult> accept, CancellationToken ct)
    {
        var buffer = new char[2048]; var line = new StringBuilder(); var total = 0;
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), ct)) != 0)
        {
            total += read;
            if (total > 131072) throw new IOException("Sensor probe output exceeded its limit.");
            foreach (var character in buffer.AsSpan(0, read))
            {
                if (character == '\n')
                {
                    var parsed = JsonDefaults.Parse<SensorProbeResult>(line.ToString());
                    if (parsed.Values.Count > SensorCatalog.All.Length || parsed.Metadata.Count > SensorCatalog.All.Length) throw new IOException("Invalid probe response.");
                    accept(parsed); line.Clear();
                }
                else line.Append(character);
                if (line.Length > 32768) throw new IOException("Sensor probe frame exceeded its limit.");
            }
        }
    }
    private static async Task DrainAsync(StreamReader reader, CancellationToken ct)
    {
        var buffer = new char[1024]; var total = 0; int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), ct)) > 0)
            if ((total += read) > 16384) throw new IOException("Sensor probe error output exceeded its limit.");
    }
    public static SensorProbeResult Missing(string status) => new(DateTimeOffset.UtcNow, SensorCatalog.Probed.ToDictionary(s => s.Key, _ => (double?)null), SensorCatalog.Probed.ToDictionary(s => s.Key, s => new SensorMetadata(s.Source, status)));
}
