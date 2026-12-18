using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.Principal;
using Companion.Core;
using Companion.Windows;
using Xunit;

namespace Companion.Tests;

public sealed class WindowsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "companion-tests-" + Guid.NewGuid().ToString("N"));
    public WindowsTests() => Directory.CreateDirectory(_directory);
    [Fact] public void SettingsAreEncryptedAndRoundTrip()
    {
        var store = new SettingsStore(_directory);
        store.Apply(store.Current with { HomeAssistantToken = "private-test-token" });
        var file = File.ReadAllBytes(Path.Combine(_directory, "settings.dpapi"));
        Assert.DoesNotContain("private-test-token", System.Text.Encoding.UTF8.GetString(file));
        Assert.Equal("private-test-token", new SettingsStore(_directory).Current.HomeAssistantToken);
    }
    [Fact] public void CorruptedPrimaryRecoversBackup()
    {
        var store = new SettingsStore(_directory);
        store.Save(store.Current with { DeviceName = "Original" });
        store.Save(store.Current with { DeviceName = "Updated" });
        File.WriteAllText(Path.Combine(_directory, "settings.dpapi"), "corrupt");
        var restored = new SettingsStore(_directory);
        Assert.Equal("Original", restored.Current.DeviceName);
        Assert.Contains("Recovered", restored.RecoveryStatus);
    }
    [Fact] public void CorruptBothCopiesFailsClosed()
    {
        File.WriteAllText(Path.Combine(_directory, "settings.dpapi"), "corrupt");
        File.WriteAllText(Path.Combine(_directory, "settings.dpapi.bak"), "corrupt");
        var store = new SettingsStore(_directory);
        Assert.False(store.Current.DirectEnabled); Assert.False(store.Current.MqttEnabled);
    }
    [Fact] public void InvalidSaveLeavesPreviousSettingsUntouched()
    {
        var store = new SettingsStore(_directory);
        store.Save(store.Current);
        Assert.Throws<ArgumentException>(() => store.Apply(store.Current with { PollSeconds = 0 }));
        Assert.Equal(30, new SettingsStore(_directory).Current.PollSeconds);
    }
    [Fact] public void DeviceIdentityCannotChangeThroughSettings()
    {
        var store = new SettingsStore(_directory); var original = store.Current.DeviceId;
        store.Apply(store.Current with { DeviceId = Guid.NewGuid().ToString("N") });
        Assert.Equal(original, store.Current.DeviceId);
    }
    [Fact] public void BlankCredentialKeepsSavedSecretAndWebhook()
    {
        var store = new SettingsStore(_directory);
        store.Save(store.Current with { HomeAssistantUrl = "https://home.example.com", HomeAssistantToken = "test-token", WebhookId = "test-hook" });
        store.Apply(store.Current.Redacted() with { DeviceName = "Renamed" });
        Assert.Equal("test-token", store.Current.HomeAssistantToken); Assert.Equal("test-hook", store.Current.WebhookId);
    }
    [Fact] public void ChangedEndpointNeverReceivesPreviousToken()
    {
        var store = new SettingsStore(_directory);
        store.Save(store.Current with { HomeAssistantUrl = "https://old.example.com", HomeAssistantToken = "test-token", WebhookId = "test-hook" });
        store.Apply(store.Current.Redacted() with { HomeAssistantUrl = "https://new.example.com" });
        Assert.Empty(store.Current.HomeAssistantToken); Assert.Empty(store.Current.WebhookId);
    }
    [Fact] public void PreviousConnectionCannotOverwriteNewRegistration()
    {
        var store = new SettingsStore(_directory);
        store.Save(store.Current with { HomeAssistantUrl = "https://home.example.com", HomeAssistantToken = "new-token", WebhookId = "new-hook" });
        store.SetWebhook("https://home.example.com", "old-token", "old-hook");
        Assert.Equal("new-hook", store.Current.WebhookId);
    }
    [Fact] public void RealWindowsSensorValuesAreBounded()
    {
        var sensors = new WindowsSensors(); sensors.Collect(true);
        var snapshot = sensors.Collect(true);
        Assert.Equal(SensorCatalog.All.Length, snapshot.Values.Count);
        Assert.Equal(true, snapshot.Values["user_session"]);
        foreach (var key in new[] { "battery", "cpu", "memory" }) if (snapshot.Values[key] is not null) Assert.InRange(Convert.ToDouble(snapshot.Values[key]), 0, 100);
        Assert.True(Convert.ToDouble(snapshot.Values["uptime"]) > 0);
    }
    [Fact] public async Task FrameProtocolRoundTrips()
    {
        using var stream = new MemoryStream();
        await PipeProtocol.WriteAsync(stream, new IpcRequest("status"), CancellationToken.None);
        stream.Position = 0;
        Assert.Equal("status", (await PipeProtocol.ReadAsync<IpcRequest>(stream, CancellationToken.None)).Operation);
    }
    [Theory] [InlineData(-1)] [InlineData(0)] [InlineData(65537)] [InlineData(int.MaxValue)]
    public async Task InvalidFramesDoNotAllocateUnboundedMemory(int length)
    {
        var header = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(header, length);
        using var stream = new MemoryStream(header);
        await Assert.ThrowsAsync<IOException>(() => PipeProtocol.ReadAsync<IpcRequest>(stream, CancellationToken.None));
    }
    [Fact] public async Task TruncatedFrameIsRejected()
    {
        using var stream = new MemoryStream(new byte[] { 10, 0, 0, 0, 1 });
        await Assert.ThrowsAsync<EndOfStreamException>(() => PipeProtocol.ReadAsync<IpcRequest>(stream, CancellationToken.None));
    }
    [Fact] public async Task OwnerCanUseSecuredNamedPipe()
    {
        var name = "companion-test-" + Guid.NewGuid().ToString("N");
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var server = PipeProtocol.CreateServer(WindowsIdentity.GetCurrent().User!.Value, name);
        var serve = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync(deadline.Token);
            var request = await PipeProtocol.ReadAsync<IpcRequest>(server, deadline.Token);
            await PipeProtocol.WriteAsync(server, IpcReply.Ok(request.Operation), deadline.Token);
        });
        var reply = await PipeProtocol.CallAsync("status", ct: deadline.Token, pipeName: name);
        Assert.True(reply.Success); Assert.Equal("status", reply.Data!.Value.GetString());
        await serve;
    }
    [Fact] public void PipeAclContainsOnlyOwnerSystemAndAdministrators()
    {
        var owner = WindowsIdentity.GetCurrent().User!.Value;
        using var server = PipeProtocol.CreateServer(owner, "acl-test-" + Guid.NewGuid().ToString("N"));
        var acl = server.GetAccessControl();
        var rules = acl.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<System.IO.Pipes.PipeAccessRule>().ToArray();
        Assert.All(rules, rule => Assert.Contains(rule.IdentityReference.Value, new[] { owner, "S-1-5-18", "S-1-5-32-544" }));
        Assert.True(acl.AreAccessRulesProtected);
        Assert.DoesNotContain(rules, r => r.IdentityReference.Value is "S-1-1-0" or "S-1-5-11");
    }
    [Fact] public async Task MissingPipeHonorsCancellation()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PipeProtocol.CallAsync("status", ct: deadline.Token, pipeName: "missing-" + Guid.NewGuid().ToString("N")));
    }
    [Fact] public void LoggingIsBoundedAndToleratesUnavailableDirectory()
    {
        var logger = new SafeLog(_directory);
        File.WriteAllText(Path.Combine(_directory, "companion.log"), new string('x', 2_000_001));
        logger.Write("test", "rotated");
        Assert.True(File.Exists(Path.Combine(_directory, "companion.log.1")));
        Assert.True(new FileInfo(Path.Combine(_directory, "companion.log")).Length < 1000);
        new SafeLog(Path.Combine(_directory, "companion.log")).Write("test", "ignored_io_failure");
    }
    [Fact] public void ReplayReservationSurvivesProcessRestart()
    {
        var journal = new CommandJournal(_directory);
        var command = new ControlCommand { Id = "restart-persistence-test", Action = "notify", IssuedAt = DateTimeOffset.UtcNow };
        var first = new CommandGate(restored: journal.Restored, persist: journal.Persist);
        Assert.True(first.Evaluate(command, new()).Accepted);
        var restored = new CommandJournal(_directory);
        var second = new CommandGate(restored: restored.Restored, persist: restored.Persist);
        Assert.Equal("duplicate_command", second.Evaluate(command, new()).Reason);
    }
    [Fact] public void CorruptReplayJournalFailsClosedWhileOldRequestsCouldStillBeValid()
    {
        File.WriteAllText(Path.Combine(_directory, "command-journal.dpapi"), "corrupt");
        var journal = new CommandJournal(_directory);
        var gate = new CommandGate(restored: journal.Restored, persist: journal.Persist);
        Assert.Equal("replay_store_unavailable", gate.Evaluate(new() { Id = "test", Action = "notify", IssuedAt = DateTimeOffset.UtcNow }, new()).Reason);
    }
    [Fact] public void ReplayPersistenceFailureNeverDispatchesAnAction()
    {
        var gate = new CommandGate(persist: _ => throw new IOException("Simulated full disk"));
        Assert.False(gate.Evaluate(new() { Id = "test", Action = "notify", IssuedAt = DateTimeOffset.UtcNow }, new()).Accepted);
    }
    [Fact] public async Task ClosingSensorJobTerminatesAnInFlightHelper()
    {
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe")) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in new[] { "-NoProfile", "-Command", "Start-Sleep -Seconds 30" }) start.ArgumentList.Add(argument);
        using var child = System.Diagnostics.Process.Start(start)!;
        using (var job = new KillOnCloseJob()) job.Assign(child);
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(child.HasExited);
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
