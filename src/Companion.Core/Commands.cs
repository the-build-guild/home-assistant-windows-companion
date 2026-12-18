using System.Text.Json;

namespace Companion.Core;

public sealed record ControlCommand
{
    public string Id { get; init; } = "";
    public string Action { get; init; } = "";
    public DateTimeOffset IssuedAt { get; init; }
    public int TtlSeconds { get; init; } = 30;
    public string Title { get; init; } = "Home Assistant";
    public string Message { get; init; } = "";
    public string PresetId { get; init; } = "";
    public bool IsExpired(DateTimeOffset now)
    {
        var age = now - IssuedAt;
        return age < TimeSpan.FromSeconds(-10) || age > TimeSpan.FromSeconds(TtlSeconds);
    }
    public static bool IsDisruptive(string action) => action is "sleep" or "restart" or "shutdown" or "lock" or "custom";
}

public sealed record CommandResult(string Id, string Status, string Detail, DateTimeOffset At);
public sealed record CommandDecision(bool Accepted, string Reason);

// One gate is shared by both network transports. Never dispatch before this check.
public sealed class CommandGate(TimeProvider? clock = null, IReadOnlyDictionary<string, DateTimeOffset>? restored = null, Action<IReadOnlyDictionary<string, DateTimeOffset>>? persist = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Dictionary<string, DateTimeOffset> _seen = restored is null ? new(StringComparer.Ordinal) : new(restored, StringComparer.Ordinal);
    private readonly object _sync = new();
    private readonly Queue<DateTimeOffset> _accepted = new();
    public CommandDecision Evaluate(ControlCommand command, CompanionSettings settings, bool retained = false)
    {
        var now = _clock.GetUtcNow();
        if (retained) return new(false, "retained_command");
        if (string.IsNullOrWhiteSpace(command.Id) || command.Id.Length > 100 || command.Id.Any(char.IsControl)) return new(false, "invalid_id");
        if (command.TtlSeconds is < 1 or > 120 || command.IsExpired(now)) return new(false, "expired_command");
        if (command.Title.Length > 160 || command.Message.Length > 4096 || command.Action.Length > 40 || command.PresetId.Length > 48) return new(false, "payload_too_large");
        if (!settings.Permissions.Allows(command.Action)) return new(false, "permission_denied");
        if (command.Action == "custom" && !settings.Presets.Any(p => p.Id == command.PresetId)) return new(false, "unknown_preset");
        lock (_sync)
        {
            foreach (var id in _seen.Where(p => p.Value < now.AddMinutes(-3)).Select(p => p.Key).ToArray()) _seen.Remove(id);
            while (_accepted.TryPeek(out var at) && at < now.AddMinutes(-1)) _accepted.Dequeue();
            if (_seen.ContainsKey(command.Id)) return new(false, "duplicate_command");
            if (_accepted.Count >= 30 || _seen.Count >= 256) return new(false, "rate_limited");
            _seen[command.Id] = now;
            try { persist?.Invoke(_seen); }
            catch (Exception) { return new(false, "replay_store_unavailable"); }
            _accepted.Enqueue(now);
        }
        return new(true, "accepted");
    }
}

public static class CommandParser
{
    public static ControlCommand Parse(string json)
    {
        if (json.Length > 16384) throw new JsonException("Command too large.");
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new JsonException("Expected command object.");
        // Typed records can still receive null from JSON despite nonnullable annotations.
        var command = JsonDefaults.Parse<ControlCommand>(json);
        if (command.Id is null || command.Action is null || command.Message is null || command.Title is null || command.PresetId is null) throw new JsonException("Null command field.");
        return command;
    }
}
