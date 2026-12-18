using Companion.App;
using Companion.Core;
using Xunit;

namespace Companion.Tests;

public sealed class DesktopTests
{
    private static ControlCommand Command(string action) => new() { Id = Guid.NewGuid().ToString("N"), Action = action, IssuedAt = DateTimeOffset.UtcNow, PresetId = "test" };
    [Theory]
    [InlineData("shutdown")] [InlineData("restart")] [InlineData("sleep")] [InlineData("lock")] [InlineData("media_next")] [InlineData("custom")] [InlineData("speak")]
    public async Task DisabledDesktopActionsNeverReachWindows(string action)
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => new DesktopActions().ExecuteAsync(Command(action), new(), (_, _) => throw new InvalidOperationException("Must not execute"), CancellationToken.None));
    }
    [Fact] public async Task ExpiredDesktopNotificationDoesNotExecute()
    {
        await Assert.ThrowsAsync<TimeoutException>(() => new DesktopActions().ExecuteAsync(Command("notify") with { IssuedAt = DateTimeOffset.UtcNow.AddMinutes(-5) }, new(), (_, _) => throw new InvalidOperationException("Must not execute"), CancellationToken.None));
    }
    [Fact] public async Task NotificationExecutesThroughInjectedNativeBoundary()
    {
        var called = false;
        await new DesktopActions().ExecuteAsync(Command("notify") with { Message = "test" }, new(), (_, text) => called = text == "test", CancellationToken.None);
        Assert.True(called);
    }
    [Theory] [InlineData("shutdown", "/s")] [InlineData("restart", "/r")]
    public async Task AuthorizedPowerRequestUsesInjectedBoundaryWithoutChangingRealPower(string action, string expected)
    {
        var requested = "";
        var actions = new DesktopActions((value, _) => { requested = value; return Task.CompletedTask; });
        await actions.ExecuteAsync(Command(action), new() { Permissions = new() { Shutdown = true, Restart = true } }, (_, _) => { }, CancellationToken.None);
        Assert.Equal(expected, requested);
    }
    [Fact] public async Task RefusedPowerRequestDoesNotReportSuccessfulExecution()
    {
        var actions = new DesktopActions((_, _) => throw new IOException("Simulated Windows policy refusal"));
        await Assert.ThrowsAsync<IOException>(() => actions.ExecuteAsync(Command("shutdown"), new() { Permissions = new() { Shutdown = true } }, (_, _) => { }, CancellationToken.None));
    }
    [Fact] public async Task ConfiguredHarmlessPresetRunsAndChecksExitStatus()
    {
        var settings = new CompanionSettings { Permissions = new() { CustomCommands = true }, Presets = [new() { Id = "test", Executable = Path.Combine(Environment.SystemDirectory, "cmd.exe"), Arguments = ["/c", "exit", "0"] }] };
        await new DesktopActions().ExecuteAsync(Command("custom"), settings, (_, _) => { }, CancellationToken.None);
        settings = settings with { Presets = [settings.Presets[0] with { Arguments = ["/c", "exit", "7"] }] };
        await Assert.ThrowsAsync<IOException>(() => new DesktopActions().ExecuteAsync(Command("custom"), settings, (_, _) => { }, CancellationToken.None));
    }
    [Fact] public async Task CustomPresetTimeoutTerminatesItsProcess()
    {
        var preset = new CommandPreset { Id = "test", Executable = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"), Arguments = ["-NoProfile", "-Command", "Start-Sleep -Seconds 10"], TimeoutSeconds = 1 };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new DesktopActions().ExecuteAsync(Command("custom"), new() { Permissions = new() { CustomCommands = true }, Presets = [preset] }, (_, _) => { }, CancellationToken.None));
    }
    [Fact] public async Task VoiceMissingDeviceFailsWithoutOpeningConnection()
    {
        var session = new AssistSession(() => throw new IOException("No device"));
        await Assert.ThrowsAsync<IOException>(() => session.RunAsync(new("https://unused.example.com", "test", ""), false, (_, _) => { }, CancellationToken.None));
    }
    [Fact] public async Task VoiceLifecycleUsesSyntheticInputAndAlwaysReleasesIt()
    {
        await using var server = await MockHomeAssistant.StartAsync();
        var input = new FakeAudioInput();
        var session = new AssistSession(() => input);
        var statuses = new List<string>();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = session.RunAsync(new(server.Url, "test", ""), false, (state, _) => statuses.Add(state), deadline.Token);
        await input.Started.Task.WaitAsync(deadline.Token);
        session.FinishRecording();
        await run;
        Assert.True(input.Disposed); Assert.True(input.StopCount > 0);
        Assert.Contains("Reply received", statuses);
        Assert.Equal("Microphone idle", statuses.Last());
    }
    [Fact] public async Task CancellingVoiceStopsAndDisposesInput()
    {
        await using var server = await MockHomeAssistant.StartAsync();
        var input = new FakeAudioInput();
        var session = new AssistSession(() => input);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var run = session.RunAsync(new(server.Url, "test", ""), false, (_, _) => { }, stop.Token);
        await input.Started.Task.WaitAsync(stop.Token);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        Assert.True(input.Disposed); Assert.True(input.StopCount > 0);
    }
    private sealed class FakeAudioInput : IAssistAudioInput
    {
        public event Action<ReadOnlyMemory<byte>>? DataAvailable;
        public event Action<Exception?>? Stopped;
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int StopCount;
        public bool Disposed;
        public void Start() { Started.TrySetResult(); DataAvailable?.Invoke(new byte[3200]); }
        public void Stop() { StopCount++; Stopped?.Invoke(null); }
        public void Dispose() => Disposed = true;
    }
}
