using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Companion.Connectivity;
using Companion.Core;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;
using MQTTnet.Server;
using Xunit;

namespace Companion.Tests;

public sealed class TransportTests
{
    private static SensorSnapshot Snapshot() => new(DateTimeOffset.UtcNow, SensorCatalog.All.ToDictionary(s => s.Key, s => s.Key == "last_update" ? (object?)DateTimeOffset.UtcNow.ToString("O") : s.Type == "binary_sensor" ? true : s.Key == "last_command" ? "none" : 50));
    private static async Task EventuallyAsync(Func<bool> condition, int seconds = 15)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        while (!condition()) await Task.Delay(50, deadline.Token);
    }
    private static async Task StopAsync(Task task, CancellationTokenSource stop)
    {
        await stop.CancelAsync();
        try { await task.WaitAsync(TimeSpan.FromSeconds(5)); } catch (OperationCanceledException) { }
    }

    [Fact] public async Task WebSocketAuthenticationAndFragmentedMessagesWork()
    {
        await using var server = await MockHomeAssistant.StartAsync();
        await using var socket = new HomeAssistantSocket();
        await socket.ConnectAsync(server.Url, "test", CancellationToken.None);
        var pong = await socket.RequestAsync("ping", null, CancellationToken.None);
        Assert.Equal("pong", pong.GetProperty("type").GetString());
        await Assert.ThrowsAsync<IOException>(() => socket.RequestAsync("invalid_test", null, CancellationToken.None));
    }
    [Fact] public async Task WebSocketRejectsInvalidCredentials()
    {
        await using var server = await MockHomeAssistant.StartAsync(); server.RejectAuth = true;
        await using var socket = new HomeAssistantSocket();
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => socket.ConnectAsync(server.Url, "wrong", CancellationToken.None));
    }
    [Fact] public async Task DisconnectedWebSocketCompletesPendingOperations()
    {
        await using var server = await MockHomeAssistant.StartAsync();
        await using var socket = new HomeAssistantSocket();
        await socket.ConnectAsync(server.Url, "test", CancellationToken.None);
        server.DisconnectAll();
        await socket.Completion.WaitAsync(TimeSpan.FromSeconds(5));
    }
    [Fact] public async Task DirectRegistersSensorsAndRecoversAfterDisconnect()
    {
        await using var server = await MockHomeAssistant.StartAsync();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var webhook = "";
        var transport = new DirectTransport(value => { webhook = value; return Task.CompletedTask; });
        var settings = new CompanionSettings { HomeAssistantUrl = server.Url, HomeAssistantToken = "test", DirectEnabled = true, AllowLocalHttp = true, PollSeconds = 5 };
        var running = transport.RunAsync(settings, Snapshot, (c, _) => Task.FromResult(new CommandResult(c.Id, "queued", "test", DateTimeOffset.UtcNow)), _ => { }, stop.Token);
        try
        {
            await EventuallyAsync(() => server.Updates >= 1);
            Assert.Equal("test-webhook", webhook); Assert.Equal(SensorCatalog.All.Length, server.SensorRegistrations);
            server.DisconnectAll();
            await EventuallyAsync(() => server.Connections >= 2 && server.Updates >= 2);
            Assert.Equal(1, server.Registrations);
        }
        finally { await StopAsync(running, stop); }
    }
    [Fact] public async Task DirectMalformedPushDoesNotPreventNextNotification()
    {
        await using var server = await MockHomeAssistant.StartAsync(); server.CorruptPush = true;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var received = new ConcurrentQueue<ControlCommand>();
        var transport = new DirectTransport(_ => Task.CompletedTask);
        var running = transport.RunAsync(new() { HomeAssistantUrl = server.Url, HomeAssistantToken = "test", WebhookId = "test-webhook", PollSeconds = 5 }, Snapshot, (c, _) => { received.Enqueue(c); return Task.FromResult(new CommandResult(c.Id, "queued", "test", DateTimeOffset.UtcNow)); }, _ => { }, stop.Token);
        try { await EventuallyAsync(() => received.Count == 1); Assert.Equal("hello", received.Single().Message); Assert.Equal(2, server.Confirmations); }
        finally { await StopAsync(running, stop); }
    }
    [Fact] public async Task DirectAuthenticationFailureProducesRecoverableStatus()
    {
        await using var server = await MockHomeAssistant.StartAsync(); server.RejectAuth = true;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var states = new ConcurrentQueue<TransportStatus>();
        var running = new DirectTransport(_ => Task.CompletedTask).RunAsync(new() { HomeAssistantUrl = server.Url, HomeAssistantToken = "wrong" }, Snapshot, (_, _) => throw new InvalidOperationException(), states.Enqueue, stop.Token);
        try { await EventuallyAsync(() => states.Any(s => s.Detail.Contains("Authentication"))); Assert.False(running.IsCompleted); }
        finally { await StopAsync(running, stop); }
    }
    [Fact] public async Task AssistProtocolRoundTripsSyntheticAudioWithoutMicrophone()
    {
        await using var server = await MockHomeAssistant.StartAsync();
        await using var socket = new HomeAssistantSocket();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await socket.ConnectAsync(server.Url, "test", deadline.Token);
        await socket.RequestAsync("assist_pipeline/run", new Dictionary<string, object?> { ["start_stage"] = "stt", ["end_stage"] = "intent", ["input"] = new { sample_rate = 16000 } }, deadline.Token);
        var start = await socket.Events.ReadAsync(deadline.Token);
        var handler = start.GetProperty("event").GetProperty("data").GetProperty("runner_data").GetProperty("stt_binary_handler_id").GetByte();
        await socket.SendBinaryAsync(AssistProtocol.AudioFrame(handler, new byte[3200]), deadline.Token);
        await socket.SendBinaryAsync(AssistProtocol.AudioFrame(handler, []), deadline.Token);
        var reply = "";
        await foreach (var message in socket.Events.ReadAllAsync(deadline.Token))
        {
            var evt = message.GetProperty("event");
            if (evt.GetProperty("type").GetString() == "intent-end") reply = AssistProtocol.ResponseText(evt.GetProperty("data"));
            if (evt.GetProperty("type").GetString() == "run-end") break;
        }
        Assert.Equal("Hello from the test pipeline", reply);
    }

    [Fact] public async Task MqttDiscoveryCommandsAndBrokerReconnectWork()
    {
        using var portProbe = new TcpListener(IPAddress.Loopback, 0); portProbe.Start(); var port = ((IPEndPoint)portProbe.LocalEndpoint).Port; portProbe.Stop();
        var options = new MqttServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port).WithDefaultEndpointBoundIPAddress(IPAddress.Loopback).Build();
        using var server = new MqttServerFactory().CreateMqttServer(options);
        await server.StartAsync();
        var received = new ConcurrentQueue<(string Topic, string Payload)>();
        server.InterceptingPublishAsync += e => { received.Enqueue((e.ApplicationMessage.Topic, Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray()))); return Task.CompletedTask; };
        var settings = new CompanionSettings { MqttEnabled = true, MqttHost = "127.0.0.1", MqttPort = port, MqttTls = false, PollSeconds = 5 };
        var commands = new ConcurrentQueue<(ControlCommand Command, bool Retained)>();
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var states = new ConcurrentQueue<TransportStatus>();
        var root = MqttDiscovery.Root(settings);
        using var publisher = new MqttClientFactory().CreateMqttClient();
        await publisher.ConnectAsync(new MqttClientOptionsBuilder().WithTcpServer("127.0.0.1", port).WithProtocolVersion(MqttProtocolVersion.V311).Build(), stop.Token);
        // Seed a retained command before the companion subscribes, then verify that the retained flag survives.
        var envelope = new ControlCommand { Id = "mqtt-test-retained", Action = "notify", IssuedAt = DateTimeOffset.UtcNow };
        await publisher.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(root + "/command").WithPayload(JsonDefaults.Serialize(envelope)).WithRetainFlag().Build(), stop.Token);
        var running = new MqttTransport().RunAsync(settings, Snapshot, (command, retained) => { commands.Enqueue((command, retained)); return Task.FromResult(new CommandResult(command.Id, retained ? "rejected" : "queued", "test", DateTimeOffset.UtcNow)); }, states.Enqueue, stop.Token);
        try
        {
            await EventuallyAsync(() => received.Any(m => m.Topic == root + "/state"));
            Assert.Equal(SensorCatalog.All.Length, received.Where(m => m.Topic.StartsWith("homeassistant/sensor/", StringComparison.Ordinal) || m.Topic.StartsWith("homeassistant/binary_sensor/", StringComparison.Ordinal)).Select(m => m.Topic).Distinct().Count());
            Assert.Contains(received, m => m.Topic.EndsWith("/notify/config", StringComparison.Ordinal) && m.Payload.Contains("command_template"));
            Assert.Contains(received, m => m.Topic.EndsWith("/shutdown/config", StringComparison.Ordinal) && m.Payload == "");
            await EventuallyAsync(() => !commands.IsEmpty);
            Assert.True(commands.Single().Retained);
            await publisher.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(root + "/command").WithPayload("{bad-json").Build(), stop.Token);
            await EventuallyAsync(() => received.Any(m => m.Topic == root + "/result" && m.Payload.Contains("invalid_command")));
            await server.StopAsync();
            await Task.Delay(100);
            await server.StartAsync();
            await EventuallyAsync(() => states.Count(s => s.State == "connected") >= 2, 20);
        }
        finally { await StopAsync(running, stop); await server.StopAsync(); }
    }
}
