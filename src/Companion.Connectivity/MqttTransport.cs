using System.Text;
using System.Buffers;
using System.Text.Json;
using Companion.Core;
using MQTTnet;
using MQTTnet.Formatter;
using MQTTnet.Protocol;

namespace Companion.Connectivity;

public sealed class MqttTransport : ICompanionTransport
{
    public string Name => "MQTT";
    public async Task RunAsync(CompanionSettings settings, Func<SensorSnapshot> snapshot, Func<ControlCommand, bool, Task<CommandResult>> command, Action<TransportStatus> status, CancellationToken ct)
    {
        var root = MqttDiscovery.Root(settings);
        var attempt = 0;
        while (!ct.IsCancellationRequested)
        {
            using var client = new MqttClientFactory().CreateMqttClient();
            var needsDiscovery = 0;
            client.ApplicationMessageReceivedAsync += async e =>
            {
                if (e.ApplicationMessage.Topic == "homeassistant/status") { if (Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray()) == "online") Interlocked.Exchange(ref needsDiscovery, 1); return; }
                if (e.ApplicationMessage.Topic != root + "/command") return;
                CommandResult result;
                try
                {
                    if (e.ApplicationMessage.Payload.Length > 16384) throw new JsonException();
                    result = await command(CommandParser.Parse(Encoding.UTF8.GetString(e.ApplicationMessage.Payload.ToArray())), e.ApplicationMessage.Retain);
                }
                catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { result = new("", "rejected", "invalid_command", DateTimeOffset.UtcNow); }
                try { await PublishAsync(client, root + "/result", JsonDefaults.Serialize(result), false, ct); }
                catch (Exception ex) when (ex is OperationCanceledException or IOException or MQTTnet.Exceptions.MqttCommunicationException) { }
            };
            try
            {
                status(new(Name, "connecting", "Connecting to broker", DateTimeOffset.UtcNow));
                var builder = new MqttClientOptionsBuilder().WithClientId("wc_" + settings.DeviceId).WithTcpServer(settings.MqttHost, settings.MqttPort)
                    .WithProtocolVersion(MqttProtocolVersion.V311).WithCleanSession().WithKeepAlivePeriod(TimeSpan.FromSeconds(20))
                    .WithWillTopic(root + "/availability").WithWillPayload("offline").WithWillRetain().WithWillQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce);
                if (!string.IsNullOrEmpty(settings.MqttUsername)) builder.WithCredentials(settings.MqttUsername, settings.MqttPassword);
                if (settings.MqttTls) builder.WithTlsOptions(o => o.UseTls());
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                var connected = await client.ConnectAsync(builder.Build(), deadline.Token);
                if (connected.ResultCode != MqttClientConnectResultCode.Success) throw new IOException("Broker refused authentication or connection.");
                var subscription = new MqttClientSubscribeOptionsBuilder().WithTopicFilter(f => f.WithTopic(root + "/command").WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce)).WithTopicFilter(f => f.WithTopic("homeassistant/status")).Build();
                var subscribed = await client.SubscribeAsync(subscription, deadline.Token);
                if (subscribed.Items.Any(item => (int)item.ResultCode >= 128)) throw new IOException("Broker rejected the command subscription.");
                await DiscoverAsync(client, settings, ct);
                await PublishAsync(client, root + "/availability", "online", true, ct);
                status(new(Name, "connected", "Discovery and state connected", DateTimeOffset.UtcNow));
                attempt = 0;
                while (client.IsConnected && !ct.IsCancellationRequested)
                {
                    if (Interlocked.Exchange(ref needsDiscovery, 0) == 1) await DiscoverAsync(client, settings, ct);
                    var sample = snapshot();
                    var payload = sample.Values.ToDictionary(p => p.Key, p => p.Value);
                    payload["_metadata"] = SensorCatalog.All.ToDictionary(s => s.Key, s => new
                    {
                        source = sample.Metadata?.GetValueOrDefault(s.Key)?.Source ?? s.Source,
                        sensor_status = sample.Metadata?.GetValueOrDefault(s.Key)?.Status ?? (sample.Values.GetValueOrDefault(s.Key) is null ? "not_reported" : "available"),
                        collected_at = sample.Metadata?.GetValueOrDefault(s.Key)?.SampledAt ?? sample.CollectedAt
                    });
                    await PublishAsync(client, root + "/state", JsonDefaults.Serialize(payload), false, ct);
                    await Task.Delay(TimeSpan.FromSeconds(settings.PollSeconds), ct);
                }
                if (!ct.IsCancellationRequested) throw new IOException("Broker disconnected.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or MQTTnet.Exceptions.MqttCommunicationException or OperationCanceledException or InvalidOperationException)
            {
                status(new(Name, "retrying", "Broker unavailable or authentication rejected; retrying", DateTimeOffset.UtcNow));
                await Task.Delay(RetryPolicy.Delay(attempt++, Random.Shared.NextDouble()), ct);
            }
            finally
            {
                if (client.IsConnected)
                {
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                    try
                    {
                        await PublishAsync(client, root + "/availability", "offline", true, deadline.Token);
                        await client.DisconnectAsync(new MqttClientDisconnectOptionsBuilder().Build(), deadline.Token);
                    }
                    catch (Exception ex) when (ex is OperationCanceledException or IOException or MQTTnet.Exceptions.MqttCommunicationException) { }
                }
            }
        }
    }

    private static async Task DiscoverAsync(IMqttClient client, CompanionSettings settings, CancellationToken ct)
    {
        foreach (var sensor in SensorCatalog.All) await PublishAsync(client, MqttDiscovery.Topic(settings, sensor), JsonDefaults.Serialize(MqttDiscovery.Sensor(settings, sensor)), true, ct);
        foreach (var (action, name) in MqttDiscovery.Actions)
        {
            var topic = $"homeassistant/button/{settings.DeviceId}/{action}/config";
            await PublishAsync(client, topic, settings.Permissions.Allows(action) ? JsonDefaults.Serialize(MqttDiscovery.Button(settings, action, name)) : "", true, ct);
        }
    }
    private static async Task PublishAsync(IMqttClient client, string topic, string payload, bool retain, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic(topic).WithPayload(payload).WithRetainFlag(retain).WithQualityOfServiceLevel(MqttQualityOfServiceLevel.AtLeastOnce).Build(), deadline.Token);
    }
}
