using System.Net.Http.Headers;
using System.Text.Json;
using Companion.Connectivity;
using Companion.Core;
using Companion.Windows;

// Deliberately prints outcomes only: no endpoints, identifiers, tokens or device inventories.
var mode = args.FirstOrDefault() ?? "status";
using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
try
{
    var reply = await PipeProtocol.CallAsync("status", ct: deadline.Token);
    if (!reply.Success || reply.Data is null) throw new IOException("Service status unavailable.");
    var status = JsonDefaults.Parse<ServiceStatus>(reply.Data.Value.GetRawText());
    if (mode == "status")
    {
        Console.WriteLine(JsonDefaults.Serialize(new { service = true, version = status.Version, samples = status.Snapshot?.Values.Count, direct = status.Connections.FirstOrDefault(s => s.Name == "Direct")?.State, mqtt = status.Connections.FirstOrDefault(s => s.Name == "MQTT")?.State, desktop = status.DesktopConnected, lastCommand = status.LastCommand?.Status }));
        return 0;
    }
    if (mode == "ipc-faults")
    {
        foreach (var operation in new[] { "unknown", "save_settings", "desktop_result" })
        {
            var rejected = await PipeProtocol.CallAsync(operation, ct: deadline.Token);
            if (rejected.Success) throw new IOException("Malformed operation was accepted.");
        }
        var invalid = await PipeProtocol.CallAsync("save_settings", new { pollSeconds = 0 }, deadline.Token);
        if (invalid.Success) throw new IOException("Invalid settings were accepted.");
        var ready = await PipeProtocol.CallAsync("status", ct: deadline.Token);
        if (!ready.Success) throw new IOException("Service did not recover.");
        Console.WriteLine("PASS: malformed local requests rejected; service remains responsive.");
        return 0;
    }
    if (mode is not ("live" or "notify")) throw new ArgumentException("Use status, ipc-faults, live or notify.");
    if (args.Length < 2) throw new ArgumentException("Specify the protected service data directory.");
    var settings = new SettingsStore(Path.GetFullPath(args[1])).Current;
    if (!settings.DirectEnabled || string.IsNullOrEmpty(settings.WebhookId)) throw new IOException("Direct mode has not registered.");
    await using var socket = new HomeAssistantSocket();
    await socket.ConnectAsync(settings.HomeAssistantUrl, settings.HomeAssistantToken, deadline.Token);
    var registryReply = await socket.RequestAsync("config/entity_registry/list", null, deadline.Token);
    var entries = registryReply.GetProperty("result").EnumerateArray().Where(e => e.TryGetProperty("unique_id", out var unique) && unique.GetString()?.StartsWith(settings.WebhookId + "_", StringComparison.Ordinal) == true).ToArray();
    if (entries.Length < SensorCatalog.All.Length) throw new IOException("Not all expected sensors were registered.");
    var statesReply = await socket.RequestAsync("get_states", null, deadline.Token);
    var entityIds = entries.Select(e => e.GetProperty("entity_id").GetString()).ToHashSet();
    var states = statesReply.GetProperty("result").EnumerateArray().Where(e => entityIds.Contains(e.GetProperty("entity_id").GetString())).ToArray();
    var timestampId = entries.Single(e => e.GetProperty("unique_id").GetString() == settings.WebhookId + "_last_update").GetProperty("entity_id").GetString();
    var timestamp = states.Single(e => e.GetProperty("entity_id").GetString() == timestampId).GetProperty("state").GetString();
    if (!DateTimeOffset.TryParse(timestamp, out var sampledAt) || DateTimeOffset.UtcNow - sampledAt > TimeSpan.FromSeconds(90)) throw new IOException("Live sensor updates are stale.");
    Console.WriteLine("PASS: expected sensors registered in Home Assistant; live timestamp is fresh.");
    if (mode == "notify")
    {
        if (!status.DesktopConnected) throw new IOException("The desktop companion must be connected for the notification check.");
        var devicesReply = await socket.RequestAsync("config/device_registry/list", null, deadline.Token);
        var deviceIds = entries.Select(e => e.GetProperty("device_id").GetString()).ToHashSet();
        var device = devicesReply.GetProperty("result").EnumerateArray().First(d => deviceIds.Contains(d.GetProperty("id").GetString()));
        // Home Assistant generates the legacy mobile-app notify service from the registration name.
        var services = await socket.RequestAsync("get_services", null, deadline.Token);
        var name = "mobile_app_" + string.Join("_", settings.DeviceName.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (!services.GetProperty("result").GetProperty("notify").TryGetProperty(name, out _)) throw new IOException("The mobile-app notification service was not found.");
        var command = new ControlCommand { Id = Guid.NewGuid().ToString("N"), Action = "notify", IssuedAt = DateTimeOffset.UtcNow, Title = "Windows Companion", Message = "Connection test passed. Your PC is connected to Home Assistant." };
        await socket.RequestAsync("call_service", new Dictionary<string, object?> { ["domain"] = "notify", ["service"] = name, ["service_data"] = new { message = "Connection test", title = "Windows Companion", data = new { windows_companion = command } } }, deadline.Token);
        while (!deadline.IsCancellationRequested)
        {
            await Task.Delay(250, deadline.Token);
            var update = await PipeProtocol.CallAsync("status", ct: deadline.Token);
            var current = JsonDefaults.Parse<ServiceStatus>(update.Data!.Value.GetRawText());
            if (current.LastCommand?.Id != command.Id) continue;
            if (current.LastCommand.Status == "completed") { Console.WriteLine("PASS: live local-push notification was received and executed by the native desktop app."); return 0; }
            if (current.LastCommand.Status is "failed" or "rejected" or "expired") throw new IOException("Desktop notification was not completed.");
        }
    }
    return 0;
}
catch (Exception ex)
{
    // Messages here are fixed local diagnostic descriptions. Transport exceptions can include private URLs: print only their types.
    Console.WriteLine("FAIL: " + ex.GetType().Name + ". Inspect local sanitized diagnostics; no private connection data was printed.");
    return 1;
}
