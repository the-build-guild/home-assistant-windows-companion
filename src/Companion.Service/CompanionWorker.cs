using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using System.Threading.Channels;
using Companion.Connectivity;
using Companion.Core;
using Companion.Windows;
using Microsoft.Extensions.Hosting;

namespace Companion.Service;

public sealed record RuntimePaths(string Directory);

public sealed class CompanionWorker(SettingsStore store, SafeLog log, RuntimePaths paths) : BackgroundService
{
    private CommandGate _gate = new();
    private readonly WindowsSensors _sensors = new();
    private readonly ConcurrentDictionary<string, TransportStatus> _statuses = new();
    private readonly Channel<ControlCommand> _commands = Channel.CreateBounded<ControlCommand>(new BoundedChannelOptions(32) { FullMode = BoundedChannelFullMode.Wait });
    private readonly ConcurrentDictionary<string, DateTimeOffset> _dispatched = new();
    private readonly Channel<bool> _reload = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest });
    private SensorSnapshot? _snapshot;
    private SensorProbeResult? _probe;
    private CommandResult? _lastCommand;
    private long _desktopTick;
    private string _ownerSid = "";
    private bool DesktopConnected => Environment.TickCount64 - Interlocked.Read(ref _desktopTick) < 15_000;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
        var ownerPath = Path.Combine(paths.Directory, "owner.sid");
        if (File.Exists(ownerPath)) _ownerSid = File.ReadAllText(ownerPath).Trim();
        else
        {
            _ownerSid = WindowsIdentity.GetCurrent().User?.Value ?? throw new IOException("No Windows owner identity.");
            File.WriteAllText(ownerPath, _ownerSid);
        }
        _ = new SecurityIdentifier(_ownerSid);
        Interlocked.Exchange(ref _desktopTick, long.MinValue / 2);
        if (!File.Exists(Path.Combine(paths.Directory, "settings.dpapi"))) store.Save(store.Current);
        var journal = new CommandJournal(paths.Directory);
        _gate = new(restored: journal.Restored, persist: journal.Persist);
        log.Write("service", "started");
        var workers = new[] { SensorLoopAsync(stoppingToken), ProbeLoopAsync(stoppingToken), TransportSupervisorAsync(stoppingToken), PipeLoopAsync(stoppingToken) };
        try
        {
            var finished = await Task.WhenAny(workers);
            await finished;
            if (!stoppingToken.IsCancellationRequested) throw new IOException("Background worker stopped unexpectedly.");
        }
        finally
        {
            if (stoppingToken.IsCancellationRequested)
                try { await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(8)); }
                catch (OperationCanceledException) { }
                catch (Exception) { log.Write("service", "worker_stop_incomplete"); }
        }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
        catch (Exception)
        {
            log.Write("service", "fatal_background_worker_exit");
            // .NET 10 can otherwise stop the host with a success exit code after a worker failure.
            // A process failure is necessary for SCM crash recovery to take effect reliably.
            Environment.Exit(1);
        }
    }

    private async Task SensorLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                Volatile.Write(ref _snapshot, _sensors.Collect(DesktopConnected, _lastCommand?.Status ?? "none", Volatile.Read(ref _probe), store.Current.Permissions.AdvancedSensors));
                foreach (var stale in _dispatched.Where(p => p.Value < DateTimeOffset.UtcNow).ToArray())
                    if (_dispatched.TryRemove(stale.Key, out _)) _lastCommand = new(stale.Key, "expired", "Desktop did not acknowledge execution", DateTimeOffset.UtcNow);
            }
            catch (Exception) { log.Write("sensors", "sample_failed"); }
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }

    private async Task ProbeLoopAsync(CancellationToken ct)
    {
        var probe = new SensorProbeClient(Path.Combine(AppContext.BaseDirectory, "Companion.SensorHost.exe"));
        while (!ct.IsCancellationRequested)
        {
            try { Volatile.Write(ref _probe, await probe.ReadAsync(store.Current.Permissions.AdvancedSensors, ct)); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception) { Volatile.Write(ref _probe, SensorProbeClient.Missing("probe_failed")); log.Write("sensors", "optional_probe_failed"); }
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
        }
    }

    private async Task TransportSupervisorAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var settings = store.Current;
            _statuses.Clear();
            using var generation = CancellationTokenSource.CreateLinkedTokenSource(ct);
            List<Task> tasks = [];
            if (settings.DirectEnabled) tasks.Add(RunIsolatedAsync(new DirectTransport(webhook => { store.SetWebhook(settings.HomeAssistantUrl, settings.HomeAssistantToken, webhook); return Task.CompletedTask; }), settings, generation.Token));
            if (settings.MqttEnabled) tasks.Add(RunIsolatedAsync(new MqttTransport(), settings, generation.Token));
            try { await _reload.Reader.ReadAsync(ct); }
            finally
            {
                await generation.CancelAsync();
                await Task.WhenAll(tasks);
                while (_reload.Reader.TryRead(out _)) { }
            }
        }
    }

    private async Task RunIsolatedAsync(ICompanionTransport transport, CompanionSettings settings, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await transport.RunAsync(settings, () => Volatile.Read(ref _snapshot) ?? _sensors.Collect(DesktopConnected), ReceiveCommandAsync,
                    state => { _statuses[state.Name] = state; log.Write(state.Name, state.State); }, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception)
            {
                _statuses[transport.Name] = new(transport.Name, "retrying", "Connection worker recovered from an error", DateTimeOffset.UtcNow);
                log.Write(transport.Name, "worker_recovered");
            }
            if (!ct.IsCancellationRequested) await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }

    private Task<CommandResult> ReceiveCommandAsync(ControlCommand command, bool retained)
    {
        var decision = _gate.Evaluate(command, store.Current, retained);
        var result = new CommandResult(command.Id, "rejected", decision.Reason, DateTimeOffset.UtcNow);
        if (decision.Accepted)
        {
            if (!DesktopConnected) result = result with { Detail = "desktop_not_connected" };
            else if (_commands.Writer.TryWrite(command)) result = result with { Status = "queued", Detail = "Waiting for the desktop companion" };
            else result = result with { Detail = "queue_full" };
        }
        _lastCommand = result;
        log.Write("command", result.Status);
        return Task.FromResult(result);
    }

    private async Task PipeLoopAsync(CancellationToken ct)
    {
        // Four isolated pipe instances prevent one stalled client blocking all other requests.
        var listeners = Enumerable.Range(0, 4).Select(_ => PipeListenerAsync(ct)).ToArray();
        await await Task.WhenAny(listeners);
        if (!ct.IsCancellationRequested) throw new IOException("Pipe listener stopped unexpectedly.");
    }

    private async Task PipeListenerAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var pipe = PipeProtocol.CreateServer(_ownerSid);
                await pipe.WaitForConnectionAsync(ct);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(5));
                var request = await PipeProtocol.ReadAsync<IpcRequest>(pipe, deadline.Token);
                // Pipe ACLs admit only the configured user, SYSTEM and administrators.
                IpcReply response;
                try { response = HandleRequest(request); }
                catch (ArgumentException ex) { response = IpcReply.Fail(ex.Message); }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or NullReferenceException) { response = IpcReply.Fail("Invalid request."); }
                await PipeProtocol.WriteAsync(pipe, response, deadline.Token);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or OperationCanceledException or UnauthorizedAccessException or JsonException)
            { log.Write("ipc", "request_rejected_or_disconnected"); await Task.Delay(200, ct); }
        }
    }

    private IpcReply HandleRequest(IpcRequest request)
    {
        switch (request.Operation)
        {
            case "status":
                var settings = store.Current;
                return IpcReply.Ok(new ServiceStatus(AppVersion.Current, settings.Redacted(), settings.HomeAssistantToken.Length > 0, settings.MqttPassword.Length > 0, Volatile.Read(ref _snapshot), _statuses.Values.OrderBy(s => s.Name).ToArray(), _lastCommand, DesktopConnected));
            case "save_settings":
                if (request.Data is null) return IpcReply.Fail("Missing settings.");
                store.Apply(JsonDefaults.Parse<CompanionSettings>(request.Data.Value.GetRawText()));
                // Drop queued requests on permission or connection changes.
                while (_commands.Reader.TryRead(out _)) { }
                _reload.Writer.TryWrite(true);
                log.Write("settings", "updated");
                return IpcReply.Ok(new { saved = true });
            case "reconnect":
                _reload.Writer.TryWrite(true);
                return IpcReply.Ok(new { reconnecting = true });
            case "desktop_poll":
                Interlocked.Exchange(ref _desktopTick, Environment.TickCount64);
                while (_commands.Reader.TryRead(out var command))
                {
                    if (command.IsExpired(DateTimeOffset.UtcNow) || !store.Current.Permissions.Allows(command.Action)) { _lastCommand = new(command.Id, "expired", "Command expired before dispatch", DateTimeOffset.UtcNow); continue; }
                    _dispatched[command.Id] = command.IssuedAt.AddSeconds(command.TtlSeconds);
                    return IpcReply.Ok(command);
                }
                return IpcReply.Ok<object?>(null);
            case "desktop_ping":
                Interlocked.Exchange(ref _desktopTick, Environment.TickCount64);
                return IpcReply.Ok(new { connected = true });
            case "desktop_result":
                if (request.Data is null) return IpcReply.Fail("Missing result.");
                var report = JsonDefaults.Parse<DesktopReport>(request.Data.Value.GetRawText());
                if (report.CommandId is null || !_dispatched.TryRemove(report.CommandId, out _)) return IpcReply.Fail("Unknown command result.");
                if (report.Status is not ("completed" or "cancelled" or "rejected" or "failed" or "expired")) return IpcReply.Fail("Invalid result status.");
                _lastCommand = new(report.CommandId, report.Status, "Desktop action " + report.Status, DateTimeOffset.UtcNow);
                return IpcReply.Ok(new { received = true });
            case "assist_credentials":
                if (!store.Current.Permissions.Microphone) return IpcReply.Fail("Microphone permission is disabled.");
                return IpcReply.Ok(new AssistCredentials(store.Current.HomeAssistantUrl, store.Current.HomeAssistantToken, store.Current.AssistPipelineId));
            case "diagnostics":
                return IpcReply.Ok(new { version = AppVersion.Current, os = Environment.OSVersion.Version.ToString(), settings = store.RecoveryStatus, connections = _statuses.Values.Select(s => new { s.Name, s.State, s.Detail, s.ChangedAt }), lastCommand = _lastCommand?.Status });
            default: return IpcReply.Fail("Unknown operation.");
        }
    }
}
