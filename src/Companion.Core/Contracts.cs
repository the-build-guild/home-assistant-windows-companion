using System.Text.Json;

namespace Companion.Core;

public sealed record TransportStatus(string Name, string State, string Detail, DateTimeOffset ChangedAt);
public sealed record ServiceStatus(string Version, CompanionSettings Settings, bool HasToken, bool HasMqttPassword, SensorSnapshot? Snapshot, TransportStatus[] Connections, CommandResult? LastCommand, bool DesktopConnected);
public sealed record IpcRequest(string Operation, JsonElement? Data = null);
public sealed record IpcReply(bool Success, JsonElement? Data = null, string? Error = null)
{
    public static IpcReply Ok<T>(T data) => new(true, JsonSerializer.SerializeToElement(data, JsonDefaults.Options));
    public static IpcReply Fail(string error) => new(false, Error: error);
}
public sealed record AssistCredentials(string Url, string Token, string PipelineId);
public sealed record DesktopReport(string? CommandId = null, string? Status = null, string? Detail = null);

public interface ICompanionTransport
{
    string Name { get; }
    Task RunAsync(CompanionSettings settings, Func<SensorSnapshot> snapshot, Func<ControlCommand, bool, Task<CommandResult>> command, Action<TransportStatus> status, CancellationToken cancellationToken);
}
