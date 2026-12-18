using System.Text.Json;
using Companion.Core;

namespace Companion.Connectivity;

public static class MobileAppProtocol
{
    public static object Registration(CompanionSettings settings) => new
    {
        app_id = "community.windows_companion",
        app_name = "Windows Companion",
        app_version = AppVersion.Current,
        device_name = settings.DeviceName,
        device_id = settings.DeviceId,
        manufacturer = "Community",
        model = "Windows PC",
        os_name = "Windows",
        os_version = Environment.OSVersion.Version.ToString(),
        supports_encryption = false,
        app_data = new { push_websocket_channel = true }
    };

    public static Dictionary<string, object?> Sensor(SensorDescription sensor, SensorSnapshot snapshot, bool registration)
    {
        snapshot.Values.TryGetValue(sensor.Key, out var state);
        var metadata = snapshot.Metadata?.GetValueOrDefault(sensor.Key);
        Dictionary<string, object?> payload = new()
        {
            ["type"] = sensor.Type, ["unique_id"] = sensor.Key, ["state"] = state,
            ["icon"] = sensor.Icon,
            ["attributes"] = new { collected_at = metadata?.SampledAt ?? snapshot.CollectedAt, source = metadata?.Source ?? sensor.Source, sensor_status = metadata?.Status ?? (state is null ? "not_reported" : "available") }
        };
        if (registration)
        {
            payload["name"] = sensor.Name;
            if (sensor.DeviceClass is not null) payload["device_class"] = sensor.DeviceClass;
            if (sensor.Unit is not null) payload["unit_of_measurement"] = sensor.Unit;
            if (sensor.StateClass is not null) payload["state_class"] = sensor.StateClass;
        }
        return payload;
    }

    public static ControlCommand Notification(JsonElement payload, DateTimeOffset now)
    {
        // Commands are explicit envelopes in data.windows_companion, never interpreted from notification text.
        if (payload.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object && data.TryGetProperty("windows_companion", out var envelope)) return CommandParser.Parse(envelope.GetRawText());
        return new ControlCommand
        {
            Id = payload.TryGetProperty("hass_confirm_id", out var confirm) ? confirm.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N"),
            IssuedAt = now, Action = "notify",
            Title = payload.TryGetProperty("title", out var title) ? title.GetString() ?? "Home Assistant" : "Home Assistant",
            Message = payload.TryGetProperty("message", out var text) ? text.GetString() ?? "" : ""
        };
    }
}
