using Companion.Core;

namespace Companion.Connectivity;

public static class MqttDiscovery
{
    public static readonly (string Action, string Name)[] Actions =
    [
        ("notify", "Test notification"), ("media_play_pause", "Play or pause"), ("media_next", "Next track"), ("media_previous", "Previous track"),
        ("volume_up", "Volume up"), ("volume_down", "Volume down"), ("volume_mute", "Mute"), ("lock", "Lock session"),
        ("sleep", "Sleep"), ("restart", "Restart PC"), ("shutdown", "Shut down PC")
    ];
    public static string Root(CompanionSettings settings) => "windows_companion/" + settings.DeviceId;
    public static string Topic(CompanionSettings settings, SensorDescription sensor) => $"homeassistant/{sensor.Type}/{settings.DeviceId}/{sensor.Key}/config";
    public static Dictionary<string, object?> Sensor(CompanionSettings settings, SensorDescription sensor)
    {
        var root = Root(settings);
        Dictionary<string, object?> config = new()
        {
            ["name"] = sensor.Name, ["unique_id"] = settings.DeviceId + "_" + sensor.Key,
            ["state_topic"] = root + "/state", ["value_template"] = "{{ value_json." + sensor.Key + " if value_json." + sensor.Key + " is not none else 'unknown' }}",
            ["availability"] = new object[] { new { topic = root + "/availability" }, new { topic = root + "/state", value_template = "{{ 'online' if value_json." + sensor.Key + " is not none else 'offline' }}" } },
            ["availability_mode"] = "all", ["payload_available"] = "online", ["payload_not_available"] = "offline",
            ["json_attributes_topic"] = root + "/state", ["json_attributes_template"] = "{{ value_json._metadata." + sensor.Key + " | default({}) | tojson }}",
            ["expire_after"] = Math.Max(90, settings.PollSeconds * 3), ["icon"] = sensor.Icon,
            ["device"] = new { identifiers = new[] { "windows_companion_" + settings.DeviceId }, name = settings.DeviceName + " (MQTT)", manufacturer = "Community", model = "Windows Companion", sw_version = AppVersion.Current },
            ["origin"] = new { name = "Windows Companion", sw_version = AppVersion.Current }
        };
        if (sensor.Unit is not null) config["unit_of_measurement"] = sensor.Unit;
        if (sensor.DeviceClass is not null) config["device_class"] = sensor.DeviceClass;
        if (sensor.StateClass is not null) config["state_class"] = sensor.StateClass;
        if (sensor.Type == "binary_sensor") { config["payload_on"] = "True"; config["payload_off"] = "False"; }
        return config;
    }
    public static object Button(CompanionSettings settings, string action, string name) => new
    {
        name,
        unique_id = settings.DeviceId + "_command_" + action,
        command_topic = Root(settings) + "/command",
        command_template = JsonDefaults.Serialize(new
        {
            id = "{{ now().isoformat() }}_" + action,
            action,
            issuedAt = "{{ now().isoformat() }}",
            ttlSeconds = 30,
            message = action == "notify" ? "Your Windows companion is connected." : ""
        }),
        qos = 1,
        retain = false,
        availability_topic = Root(settings) + "/availability",
        payload_available = "online",
        payload_not_available = "offline",
        device = Sensor(settings, SensorCatalog.All[0])["device"]
    };
}
