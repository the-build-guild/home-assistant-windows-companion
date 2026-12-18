using Companion.Core;

namespace Companion.Connectivity;

public static class MqttDiscovery
{
    public static string Root(CompanionSettings settings) => "windows_companion/" + settings.DeviceId;
    public static string Topic(CompanionSettings settings, SensorDescription sensor) => $"homeassistant/{sensor.Type}/{settings.DeviceId}/{sensor.Key}/config";
    public static Dictionary<string, object?> Sensor(CompanionSettings settings, SensorDescription sensor)
    {
        var root = Root(settings);
        Dictionary<string, object?> config = new()
        {
            ["name"] = sensor.Name, ["unique_id"] = settings.DeviceId + "_" + sensor.Key,
            ["state_topic"] = root + "/state", ["value_template"] = "{{ value_json." + sensor.Key + " if value_json." + sensor.Key + " is not none else 'unknown' }}",
            ["availability_topic"] = root + "/availability", ["payload_available"] = "online", ["payload_not_available"] = "offline",
            ["expire_after"] = Math.Max(90, settings.PollSeconds * 3), ["icon"] = sensor.Icon,
            ["device"] = new { identifiers = new[] { "windows_companion_" + settings.DeviceId }, name = settings.DeviceName + " (MQTT)", manufacturer = "Community", model = "Windows Companion", sw_version = "0.1.0" },
            ["origin"] = new { name = "Windows Companion", sw_version = "0.1.0" }
        };
        if (sensor.Unit is not null) config["unit_of_measurement"] = sensor.Unit;
        if (sensor.DeviceClass is not null) config["device_class"] = sensor.DeviceClass;
        if (sensor.StateClass is not null) config["state_class"] = sensor.StateClass;
        if (sensor.Type == "binary_sensor") { config["payload_on"] = "True"; config["payload_off"] = "False"; }
        return config;
    }
}
