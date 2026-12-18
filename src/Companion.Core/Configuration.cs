using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Companion.Core;

public sealed record Permissions
{
    public bool Notifications { get; init; } = true;
    public bool Speech { get; init; }
    public bool Media { get; init; }
    public bool Lock { get; init; }
    public bool Sleep { get; init; }
    public bool Restart { get; init; }
    public bool Shutdown { get; init; }
    public bool CustomCommands { get; init; }
    public bool Microphone { get; init; }
    public bool AdvancedSensors { get; init; }
    public bool ConfirmDisruptive { get; init; } = true;

    public bool Allows(string action) => action switch
    {
        "notify" => Notifications, "speak" => Speech,
        "media_play_pause" or "media_next" or "media_previous" or "volume_up" or "volume_down" or "volume_mute" => Media,
        "lock" => Lock, "sleep" => Sleep, "restart" => Restart, "shutdown" => Shutdown,
        "custom" => CustomCommands, _ => false
    };
}

public sealed record CommandPreset
{
    public string Id { get; init; } = "";
    public string Executable { get; init; } = "";
    public string[] Arguments { get; init; } = [];
    public int TimeoutSeconds { get; init; } = 15;
}

public sealed record CompanionSettings
{
    public int SchemaVersion { get; init; } = 1;
    public string DeviceId { get; init; } = Guid.NewGuid().ToString("N");
    public string DeviceName { get; init; } = "Windows workstation";
    public bool DirectEnabled { get; init; }
    public bool MqttEnabled { get; init; }
    public string HomeAssistantUrl { get; init; } = "";
    public string HomeAssistantToken { get; init; } = "";
    public string WebhookId { get; init; } = "";
    public bool AllowLocalHttp { get; init; }
    public string MqttHost { get; init; } = "";
    public int MqttPort { get; init; } = 8883;
    public bool MqttTls { get; init; } = true;
    public string MqttUsername { get; init; } = "";
    public string MqttPassword { get; init; } = "";
    public int PollSeconds { get; init; } = 30;
    public Permissions Permissions { get; init; } = new();
    public CommandPreset[] Presets { get; init; } = [];
    public string AssistPipelineId { get; init; } = "";

    public CompanionSettings Redacted() => this with { HomeAssistantToken = "", WebhookId = "", MqttPassword = "" };

    public string[] Validate()
    {
        List<string> errors = [];
        if (SchemaVersion != 1) errors.Add("Unsupported settings version.");
        if (!Regex.IsMatch(DeviceId, "^[a-zA-Z0-9_-]{8,64}$")) errors.Add("Invalid device identifier.");
        if (string.IsNullOrWhiteSpace(DeviceName) || DeviceName.Length > 80 || DeviceName.Any(char.IsControl)) errors.Add("Device name must contain 1–80 printable characters.");
        if (PollSeconds is < 5 or > 300) errors.Add("Update interval must be 5–300 seconds.");
        if ((DirectEnabled || Permissions.Microphone) && !EndpointPolicy.IsAllowed(HomeAssistantUrl, AllowLocalHttp)) errors.Add("Use HTTPS, or explicitly permit HTTP to a private IP address.");
        if ((DirectEnabled || Permissions.Microphone) && string.IsNullOrWhiteSpace(HomeAssistantToken)) errors.Add("A Home Assistant token is required.");
        if (MqttEnabled && (string.IsNullOrWhiteSpace(MqttHost) || MqttHost.Length > 253 || MqttHost.IndexOfAny(['/', '\\', '#', '+', ' ', '\r', '\n']) >= 0)) errors.Add("Enter a broker host without a scheme or path.");
        if (MqttPort is < 1 or > 65535) errors.Add("MQTT port must be 1–65535.");
        if (MqttEnabled && !MqttTls && !EndpointPolicy.IsPrivateHost(MqttHost)) errors.Add("Unencrypted MQTT is restricted to private IP addresses.");
        if (HomeAssistantToken.Length > 8192 || MqttPassword.Length > 8192 || MqttUsername.Length > 256) errors.Add("A credential is too long.");
        if (Presets.Length > 32) errors.Add("At most 32 command presets are supported.");
        if (Presets.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != Presets.Length) errors.Add("Preset identifiers must be unique.");
        foreach (var preset in Presets)
        {
            if (!Regex.IsMatch(preset.Id, "^[a-zA-Z0-9_-]{1,48}$")) errors.Add("Invalid preset identifier.");
            if (!Path.IsPathFullyQualified(preset.Executable) || !preset.Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) errors.Add("Preset executables must be absolute .exe paths.");
            if (preset.TimeoutSeconds is < 1 or > 60 || preset.Arguments.Length > 32 || preset.Arguments.Any(a => a.Length > 2048)) errors.Add("Invalid preset timeout or arguments.");
        }
        return errors.ToArray();
    }
}

public static class EndpointPolicy
{
    public static bool IsAllowed(string value, bool allowLocalHttp)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath != "/") return false;
        return uri.Scheme == "https" || (uri.Scheme == "http" && allowLocalHttp && IsPrivateHost(uri.Host));
    }

    public static bool IsPrivateHost(string host)
    {
        if (!IPAddress.TryParse(host.Trim('[', ']'), out var address)) return false;
        if (IPAddress.IsLoopback(address)) return true;
        var bytes = address.GetAddressBytes();
        return bytes.Length == 4 && (bytes[0] == 10 || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) || (bytes[0] == 192 && bytes[1] == 168));
    }
}

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        MaxDepth = 16,
        WriteIndented = false,
        PropertyNameCaseInsensitive = false
    };
    public static T Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, Options) ?? throw new JsonException("Empty JSON document.");
    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
}
