using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Companion.Core;

namespace Companion.App;

public sealed class SensorRowViewModel(SensorDescription description) : INotifyPropertyChanged
{
    public string Key => description.Key;
    public string Name => description.Name;
    public string Unit => description.Unit ?? "";
    private string _value = "—", _source = description.Source, _status = "Waiting";
    public string Value => _value;
    public string Source => _source;
    public string Status => _status;
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Update(SensorSnapshot? snapshot)
    {
        var value = snapshot?.Values.GetValueOrDefault(Key);
        var text = value switch
        {
            null => "—",
            JsonElement { ValueKind: JsonValueKind.Null } => "—",
            JsonElement { ValueKind: JsonValueKind.Number } element => element.GetDouble().ToString("0.###", CultureInfo.CurrentCulture),
            double number => number.ToString("0.###", CultureInfo.CurrentCulture),
            _ => value.ToString() ?? "—"
        };
        var metadata = snapshot?.Metadata?.GetValueOrDefault(Key);
        var status = metadata?.Status switch
        {
            "available" => "Available", "permission_disabled" => "Permission disabled", "stale" => "Stale",
            "probe_timeout" => "Provider timed out", "probe_not_installed" => "Probe not installed", "probe_failed" => "Probe unavailable",
            "initializing" => "Waiting for provider", _ => text == "—" ? "Not reported" : "Available"
        };
        Set(ref _value, text, nameof(Value)); Set(ref _source, metadata?.Source ?? description.Source, nameof(Source)); Set(ref _status, status, nameof(Status));
    }
    private void Set(ref string field, string value, string property)
    {
        if (field == value) return;
        field = value; PropertyChanged?.Invoke(this, new(property));
    }
}
