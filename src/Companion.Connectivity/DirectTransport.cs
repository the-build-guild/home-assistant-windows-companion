using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Companion.Core;

namespace Companion.Connectivity;

public sealed class DirectTransport(Func<string, Task> saveWebhook) : ICompanionTransport
{
    public string Name => "Direct";
    public async Task RunAsync(CompanionSettings settings, Func<SensorSnapshot> snapshot, Func<ControlCommand, bool, Task<CommandResult>> command, Action<TransportStatus> status, CancellationToken ct)
    {
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { BaseAddress = new Uri(settings.HomeAssistantUrl), Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = 1_048_576 };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.HomeAssistantToken);
        var webhook = settings.WebhookId;
        var registrationUpdated = false;
        var attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                status(new(Name, "connecting", "Connecting to Home Assistant", DateTimeOffset.UtcNow));
                if (string.IsNullOrEmpty(webhook))
                {
                    using var registered = await http.PostAsJsonAsync("/api/mobile_app/registrations", MobileAppProtocol.Registration(settings), JsonDefaults.Options, ct);
                    registered.EnsureSuccessStatusCode();
                    using var payload = await JsonDocument.ParseAsync(await registered.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                    webhook = payload.RootElement.GetProperty("webhook_id").GetString() ?? throw new IOException("Registration returned no webhook.");
                    await saveWebhook(webhook);
                    registrationUpdated = true;
                }
                if (!registrationUpdated)
                {
                    await WebhookAsync(http, webhook, "update_registration", new { app_version = AppVersion.Current, device_name = settings.DeviceName, manufacturer = "Community", model = "Windows PC", os_version = Environment.OSVersion.Version.ToString() }, ct);
                    registrationUpdated = true;
                }
                var initial = snapshot();
                foreach (var sensor in SensorCatalog.All) await WebhookAsync(http, webhook, "register_sensor", MobileAppProtocol.Sensor(sensor, initial, true), ct);
                await using var socket = new HomeAssistantSocket();
                await socket.ConnectAsync(settings.HomeAssistantUrl, settings.HomeAssistantToken, ct);
                await socket.RequestAsync("mobile_app/push_notification_channel", new Dictionary<string, object?> { ["webhook_id"] = webhook, ["support_confirm"] = true }, ct);
                status(new(Name, "connected", "Sensors and local push connected", DateTimeOffset.UtcNow));
                attempt = 0;
                using var session = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var updates = UpdateLoopAsync(http, webhook, socket, settings.PollSeconds, snapshot, session.Token);
                try
                {
                    while (!session.IsCancellationRequested)
                    {
                        var read = socket.Events.WaitToReadAsync(session.Token).AsTask();
                        if (await Task.WhenAny(read, updates, socket.Completion) != read || !await read) throw new IOException("Direct session ended.");
                        while (socket.Events.TryRead(out var message))
                        {
                            var payload = message.GetProperty("event");
                            if (payload.TryGetProperty("hass_confirm_id", out var confirm)) await socket.RequestAsync("mobile_app/push_notification_confirm", new Dictionary<string, object?> { ["webhook_id"] = webhook, ["confirm_id"] = confirm.GetString() }, session.Token);
                            try { await command(MobileAppProtocol.Notification(payload, DateTimeOffset.UtcNow), false); }
                            catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { status(new(Name, "connected", "Rejected malformed notification", DateTimeOffset.UtcNow)); }
                        }
                    }
                }
                finally
                {
                    await session.CancelAsync();
                    try { await updates; } catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or IOException) { }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or System.Net.WebSockets.WebSocketException or JsonException or OperationCanceledException or InvalidOperationException)
            {
                var reason = ex is UnauthorizedAccessException || ex is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden } ? "Authentication rejected; check the token" : "Disconnected; retrying automatically";
                status(new(Name, "retrying", reason, DateTimeOffset.UtcNow));
                // A deleted registration must not cause an endless retry against an invalid webhook.
                if (ex is HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Gone }) { webhook = ""; await saveWebhook(""); }
                await Task.Delay(RetryPolicy.Delay(attempt++, Random.Shared.NextDouble()), ct);
            }
        }
    }

    private static async Task UpdateLoopAsync(HttpClient http, string webhook, HomeAssistantSocket socket, int seconds, Func<SensorSnapshot> snapshot, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var sample = snapshot();
            var response = await WebhookAsync(http, webhook, "update_sensor_states", SensorCatalog.All.Select(s => MobileAppProtocol.Sensor(s, sample, false)).ToArray(), ct);
            if (response.ValueKind == JsonValueKind.Object && response.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("success", out var ok) && !ok.GetBoolean())) throw new IOException("Sensor update rejected.");
            await socket.RequestAsync("ping", null, ct);
            await Task.Delay(TimeSpan.FromSeconds(seconds), ct);
        }
    }

    private static async Task<JsonElement> WebhookAsync(HttpClient http, string webhook, string type, object data, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("/api/webhook/" + Uri.EscapeDataString(webhook), new { type, data }, JsonDefaults.Options, ct);
        response.EnsureSuccessStatusCode();
        using var parsed = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        if (parsed.RootElement.TryGetProperty("success", out var success) && !success.GetBoolean()) throw new IOException("Home Assistant webhook rejected a request.");
        return parsed.RootElement.Clone();
    }
}
