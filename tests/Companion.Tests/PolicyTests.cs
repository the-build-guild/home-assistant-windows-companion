using System.Text.Json;
using Companion.Connectivity;
using Companion.Core;
using Xunit;

namespace Companion.Tests;

public sealed class PolicyTests
{
    private static ControlCommand Fresh(string action = "notify", string? id = null) => new() { Id = id ?? Guid.NewGuid().ToString("N"), Action = action, IssuedAt = DateTimeOffset.UtcNow };
    [Fact] public void DefaultsDenyControlsAndMicrophone()
    {
        var p = new Permissions();
        Assert.True(p.Notifications);
        Assert.True(p.ConfirmDisruptive);
        Assert.False(p.Microphone);
        foreach (var action in new[] { "custom", "shutdown", "restart", "sleep", "lock", "speak", "media_next", "volume_up", "unknown" }) Assert.False(p.Allows(action));
    }
    [Theory]
    [InlineData("https://home.example.com", false, true)]
    [InlineData("http://127.0.0.1:8123", true, true)]
    [InlineData("http://10.1.2.3:8123", true, true)]
    [InlineData("http://172.16.0.2:8123", true, true)]
    [InlineData("http://192.168.1.2:8123", true, true)]
    [InlineData("http://192.168.1.2:8123", false, false)]
    [InlineData("http://home.example.com", true, false)]
    [InlineData("http://8.8.8.8", true, false)]
    [InlineData("file:///C:/test", true, false)]
    [InlineData("https://user:secret@home.example.com", false, false)]
    [InlineData("https://home.example.com/path", false, false)]
    [InlineData("https://home.example.com/?token=test", false, false)]
    public void EndpointPolicyEnforcesTransportBoundary(string url, bool allowHttp, bool expected) => Assert.Equal(expected, EndpointPolicy.IsAllowed(url, allowHttp));

    [Theory]
    [InlineData(-1, 30)] [InlineData(0, 30)] [InlineData(65536, 30)] [InlineData(1883, 4)] [InlineData(1883, 301)]
    public void RejectsInvalidConfigurationRanges(int port, int interval) => Assert.NotEmpty(new CompanionSettings { MqttPort = port, PollSeconds = interval }.Validate());
    [Fact] public void RedactionRemovesAllSecrets()
    {
        var settings = new CompanionSettings { HomeAssistantToken = "test_token", MqttPassword = "test_password", WebhookId = "test_webhook" };
        var json = JsonDefaults.Serialize(settings.Redacted());
        Assert.DoesNotContain("test_token", json); Assert.DoesNotContain("test_password", json); Assert.DoesNotContain("test_webhook", json);
    }
    [Fact] public void DuplicateGateIsSharedAcrossParallelTransports()
    {
        var gate = new CommandGate(); var command = Fresh(); var settings = new CompanionSettings();
        var outcomes = Enumerable.Range(0, 50).AsParallel().Select(_ => gate.Evaluate(command, settings)).ToArray();
        Assert.Single(outcomes, o => o.Accepted);
        Assert.All(outcomes.Where(o => !o.Accepted), o => Assert.Equal("duplicate_command", o.Reason));
    }
    [Fact] public void RetainedCommandCannotExecute() => Assert.Equal("retained_command", new CommandGate().Evaluate(Fresh(), new(), true).Reason);
    [Fact] public void ExpiredCommandCannotExecute() => Assert.Equal("expired_command", new CommandGate().Evaluate(Fresh() with { IssuedAt = DateTimeOffset.UtcNow.AddMinutes(-2) }, new()).Reason);
    [Fact] public void FutureCommandCannotExecute() => Assert.Equal("expired_command", new CommandGate().Evaluate(Fresh() with { IssuedAt = DateTimeOffset.UtcNow.AddMinutes(1) }, new()).Reason);
    [Fact] public void ExtremeTimestampCannotOverflowGate() => Assert.Equal("expired_command", new CommandGate().Evaluate(Fresh() with { IssuedAt = DateTimeOffset.MaxValue }, new()).Reason);
    [Fact] public void MissingIdentifierCannotExecute() => Assert.Equal("invalid_id", new CommandGate().Evaluate(Fresh() with { Id = "" }, new()).Reason);
    [Fact] public void UnknownActionCannotExecute() => Assert.Equal("permission_denied", new CommandGate().Evaluate(Fresh("arbitrary_shell"), new()).Reason);
    [Fact] public void DisabledPowerPermissionCannotExecute() => Assert.Equal("permission_denied", new CommandGate().Evaluate(Fresh("shutdown"), new()).Reason);
    [Fact] public void UnknownPresetCannotExecute() => Assert.Equal("unknown_preset", new CommandGate().Evaluate(Fresh("custom") with { PresetId = "unconfigured" }, new() { Permissions = new() { CustomCommands = true } }).Reason);
    [Fact] public void OversizedMessageCannotExecute() => Assert.Equal("payload_too_large", new CommandGate().Evaluate(Fresh() with { Message = new string('x', 4097) }, new()).Reason);
    [Fact] public void CommandRateIsBounded()
    {
        var gate = new CommandGate();
        for (var i = 0; i < 30; i++) Assert.True(gate.Evaluate(Fresh(), new()).Accepted);
        Assert.Equal("rate_limited", gate.Evaluate(Fresh(), new()).Reason);
    }
    [Theory]
    [InlineData("null")] [InlineData("[]")] [InlineData("{\"action\":null}")] [InlineData("{\"id\":null}")] [InlineData("{\"issuedAt\":\"invalid\"}")] [InlineData("{")]
    public void MalformedCommandsAreRejected(string payload) => Assert.ThrowsAny<JsonException>(() => CommandParser.Parse(payload));
    [Fact] public void HugeCommandsAreRejected() => Assert.Throws<JsonException>(() => CommandParser.Parse(new string('x', 16385)));
    [Theory]
    [InlineData(40, true, false, ChargeDecision.TurnOn)]
    [InlineData(80, true, false, ChargeDecision.TurnOff)]
    [InlineData(60, true, false, ChargeDecision.Keep)]
    [InlineData(80, true, true, ChargeDecision.TurnOn)]
    [InlineData(80, false, false, ChargeDecision.TurnOn)]
    [InlineData(-1, true, false, ChargeDecision.TurnOn)]
    [InlineData(101, true, false, ChargeDecision.TurnOn)]
    public void ChargingPolicyHandlesBoundaryAndFailure(double battery, bool fresh, bool full, ChargeDecision expected) => Assert.Equal(expected, ChargePolicy.Evaluate(battery, 40, 80, full, fresh));
    [Fact] public void UnknownBatteryUsesChargerOnFallback() => Assert.Equal(ChargeDecision.TurnOn, ChargePolicy.Evaluate(null, 40, 80, false, true));
    [Fact] public void InvalidChargingThresholdsAreRejected() => Assert.Throws<ArgumentException>(() => ChargePolicy.Evaluate(50, 80, 40, false, true));
    [Fact] public void RetryBackoffIsBounded() { Assert.InRange(RetryPolicy.Delay(1000).TotalSeconds, 60, 61); Assert.InRange(RetryPolicy.Delay(-1).TotalSeconds, 1, 2); }
    [Fact] public void RemoteTextCannotBecomeACommand()
    {
        using var doc = JsonDocument.Parse("{\"message\":\"shutdown\",\"title\":\"restart\"}");
        Assert.Equal("notify", MobileAppProtocol.Notification(doc.RootElement, DateTimeOffset.UtcNow).Action);
    }
    [Fact] public void DirectCommandsRequireExplicitEnvelope()
    {
        using var doc = JsonDocument.Parse(JsonDefaults.Serialize(new { data = new { windows_companion = Fresh("lock") } }));
        Assert.Equal("lock", MobileAppProtocol.Notification(doc.RootElement, DateTimeOffset.UtcNow).Action);
    }
    [Fact] public void RegistrationHasNoCloudPushRelay()
    {
        var json = JsonDefaults.Serialize(MobileAppProtocol.Registration(new()));
        Assert.Contains("push_websocket_channel", json); Assert.DoesNotContain("push_url", json); Assert.DoesNotContain("token", json);
    }
    [Fact] public void MqttDiscoveryHasStableIdsAndExpiration()
    {
        var settings = new CompanionSettings();
        foreach (var sensor in SensorCatalog.All)
        {
            var payload = MqttDiscovery.Sensor(settings, sensor);
            Assert.Equal(settings.DeviceId + "_" + sensor.Key, payload["unique_id"]);
            Assert.Equal(90, payload["expire_after"]);
            Assert.Equal("all", payload["availability_mode"]);
            Assert.NotNull(payload["availability"]);
        }
    }
    [Fact] public void AudioFramesIncludeHandlerAndEndMarker()
    {
        Assert.Equal(new byte[] { 42, 1, 2 }, AssistProtocol.AudioFrame(42, [1, 2]));
        Assert.Equal(new byte[] { 42 }, AssistProtocol.AudioFrame(42, []));
        Assert.Throws<ArgumentException>(() => AssistProtocol.AudioFrame(42, [1]));
        Assert.Throws<ArgumentException>(() => AssistProtocol.AudioFrame(42, new byte[6402]));
    }
    [Fact] public void DesktopCrashRecoveryIsBoundedAndResetsAfterStableOperation()
    {
        var budget = new CrashRecoveryBudget(); var now = DateTimeOffset.UtcNow;
        Assert.Equal(TimeSpan.FromSeconds(5), budget.RecordFailure(now));
        Assert.Equal(TimeSpan.FromSeconds(15), budget.RecordFailure(now.AddSeconds(1)));
        Assert.Equal(TimeSpan.FromSeconds(30), budget.RecordFailure(now.AddSeconds(2)));
        Assert.Null(budget.RecordFailure(now.AddSeconds(3)));
        Assert.Equal(TimeSpan.FromSeconds(5), budget.RecordFailure(now.AddMinutes(11)));
    }
}
