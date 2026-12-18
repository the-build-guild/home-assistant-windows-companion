using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Companion.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Companion.Tests;

internal sealed class MockHomeAssistant : IAsyncDisposable
{
    private readonly WebApplication _app;
    private readonly ConcurrentDictionary<WebSocket, SemaphoreSlim> _sockets = new();
    private readonly CancellationTokenSource _stop = new();
    public string Url { get; private set; } = "";
    public int Registrations, SensorRegistrations, Updates, Connections, Confirmations;
    public bool RejectAuth;
    public bool CorruptPush;
    public TaskCompletionSource<ControlCommand> AudioCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private MockHomeAssistant(WebApplication app) => _app = app;

    public static async Task<MockHomeAssistant> StartAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();
        var mock = new MockHomeAssistant(app);
        app.UseWebSockets();
        app.MapPost("/api/mobile_app/registrations", async context =>
        {
            if (mock.RejectAuth) { context.Response.StatusCode = 401; return; }
            Interlocked.Increment(ref mock.Registrations);
            context.Response.StatusCode = 201;
            await context.Response.WriteAsJsonAsync(new { webhook_id = "test-webhook" });
        });
        app.MapPost("/api/webhook/{id}", async context =>
        {
            using var body = await JsonDocument.ParseAsync(context.Request.Body);
            var type = body.RootElement.GetProperty("type").GetString();
            if (type == "register_sensor") Interlocked.Increment(ref mock.SensorRegistrations);
            if (type == "update_sensor_states") Interlocked.Increment(ref mock.Updates);
            await context.Response.WriteAsJsonAsync(new { });
        });
        app.Map("/api/websocket", mock.HandleSocketAsync);
        await app.StartAsync();
        mock.Url = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        return mock;
    }

    private async Task HandleSocketAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = 400; return; }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var sendLock = new SemaphoreSlim(1);
        _sockets.TryAdd(socket, sendLock);
        try
        {
            await SendAsync(socket, new { type = "auth_required", ha_version = "test" });
            var auth = await ReadAsync(socket, _stop.Token);
            if (RejectAuth || auth.MessageType != WebSocketMessageType.Text) { await SendAsync(socket, new { type = "auth_invalid", message = "Invalid token" }); return; }
            await SendAsync(socket, new { type = "auth_ok", ha_version = "test" });
            Interlocked.Increment(ref Connections);
            var assistId = 0;
            while (socket.State == WebSocketState.Open && !_stop.IsCancellationRequested)
            {
                var frame = await ReadAsync(socket, _stop.Token);
                if (frame.MessageType == WebSocketMessageType.Close) break;
                if (frame.MessageType == WebSocketMessageType.Binary)
                {
                    if (frame.Bytes.Length == 1 && assistId != 0)
                    {
                        await SendAsync(socket, new { id = assistId, type = "event", @event = new { type = "stt-end", data = new { stt_output = new { text = "hello" } } } });
                        await SendAsync(socket, new { id = assistId, type = "event", @event = new { type = "intent-end", data = new { intent_output = new { response = new { speech = new { plain = new { speech = "Hello from the test pipeline" } } } } } } });
                        await SendAsync(socket, new { id = assistId, type = "event", @event = new { type = "run-end", data = new { } } });
                        AudioCompleted.TrySetResult(new ControlCommand { Id = "test" });
                    }
                    continue;
                }
                using var doc = JsonDocument.Parse(frame.Bytes);
                var root = doc.RootElement;
                var id = root.GetProperty("id").GetInt32();
                var type = root.GetProperty("type").GetString();
                if (type == "ping") { await SendAsync(socket, new { id, type = "pong" }); continue; }
                if (type == "mobile_app/push_notification_confirm") Interlocked.Increment(ref Confirmations);
                if (type == "invalid_test") { await SendAsync(socket, new { id, type = "result", success = false, error = new { code = "test", message = "Rejected" } }); continue; }
                await SendAsync(socket, new { id, type = "result", success = true, result = (object?)null });
                if (type == "assist_pipeline/run")
                {
                    assistId = id;
                    await SendAsync(socket, new { id, type = "event", @event = new { type = "run-start", data = new { runner_data = new { stt_binary_handler_id = 42, timeout = 60 } } } });
                }
                if (type == "mobile_app/push_notification_channel" && CorruptPush)
                {
                    await SendAsync(socket, new { id, type = "event", @event = new { message = 123, hass_confirm_id = "test-confirm" } });
                    await SendAsync(socket, new { id, type = "event", @event = new { message = "hello", title = "Test", hass_confirm_id = "test-confirm-2" } });
                }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or IOException) { }
        finally { _sockets.TryRemove(socket, out _); sendLock.Dispose(); }
    }
    private async Task SendAsync(WebSocket socket, object message)
    {
        if (!_sockets.TryGetValue(socket, out var gate)) return;
        await gate.WaitAsync(_stop.Token);
        try
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(message, JsonDefaults.Options);
            // Deliberately fragment every JSON response to exercise receive framing.
            var split = bytes.Length / 2;
            await socket.SendAsync(bytes.AsMemory(0, split), WebSocketMessageType.Text, false, _stop.Token);
            await socket.SendAsync(bytes.AsMemory(split), WebSocketMessageType.Text, true, _stop.Token);
        }
        finally { gate.Release(); }
    }
    private static async Task<(WebSocketMessageType MessageType, byte[] Bytes)> ReadAsync(WebSocket socket, CancellationToken ct)
    {
        using var stream = new MemoryStream(); var bytes = new byte[8192]; ValueWebSocketReceiveResult frame;
        do { frame = await socket.ReceiveAsync(bytes.AsMemory(), ct); stream.Write(bytes, 0, frame.Count); } while (!frame.EndOfMessage);
        return (frame.MessageType, stream.ToArray());
    }
    public void DisconnectAll() { foreach (var socket in _sockets.Keys) socket.Abort(); }
    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync(); DisconnectAll();
        await _app.StopAsync(); await _app.DisposeAsync(); _stop.Dispose();
    }
}
