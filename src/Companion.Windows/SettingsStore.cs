using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Companion.Core;

namespace Companion.Windows;

public sealed class SettingsStore
{
    private readonly string _path;
    private readonly object _sync = new();
    private CompanionSettings _current;
    public string RecoveryStatus { get; private set; } = "Settings loaded";
    public SettingsStore(string directory)
    {
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "settings.dpapi");
        _current = Load();
    }
    public CompanionSettings Current { get { lock (_sync) return _current; } }

    private CompanionSettings Load()
    {
        foreach (var path in new[] { _path, _path + ".bak" })
        {
            if (!File.Exists(path)) continue;
            try
            {
                var encrypted = File.ReadAllBytes(path);
                if (encrypted.Length > 131072) throw new InvalidDataException("Settings exceed the size limit.");
                var bytes = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.LocalMachine);
                try
                {
                    var settings = JsonDefaults.Parse<CompanionSettings>(Encoding.UTF8.GetString(bytes));
                    if (settings.Validate().Length != 0) throw new InvalidDataException("Invalid stored settings.");
                    if (path.EndsWith(".bak", StringComparison.Ordinal)) RecoveryStatus = "Recovered backup settings; review before saving";
                    return settings;
                }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }
            catch (Exception ex) when (ex is IOException or CryptographicException or JsonException or ArgumentException or NullReferenceException)
            { RecoveryStatus = "Settings could not be loaded; connections disabled until setup"; }
        }
        return new();
    }

    public CompanionSettings Apply(CompanionSettings proposed)
    {
        lock (_sync)
        {
            // Device identity is immutable once the service has created its settings.
            var changedEndpoint = proposed.HomeAssistantUrl.TrimEnd('/') != _current.HomeAssistantUrl.TrimEnd('/');
            var updated = proposed with
            {
                DeviceId = _current.DeviceId,
                HomeAssistantToken = string.IsNullOrEmpty(proposed.HomeAssistantToken) && !changedEndpoint ? _current.HomeAssistantToken : proposed.HomeAssistantToken,
                MqttPassword = string.IsNullOrEmpty(proposed.MqttPassword) ? _current.MqttPassword : proposed.MqttPassword,
                WebhookId = !changedEndpoint && (string.IsNullOrEmpty(proposed.HomeAssistantToken) || proposed.HomeAssistantToken == _current.HomeAssistantToken) ? _current.WebhookId : ""
            };
            var errors = updated.Validate();
            if (errors.Length != 0) throw new ArgumentException(string.Join(" ", errors));
            Save(updated);
            return updated;
        }
    }

    public void SetWebhook(string expectedUrl, string expectedToken, string webhook)
    {
        lock (_sync)
        {
            if (_current.HomeAssistantUrl != expectedUrl || _current.HomeAssistantToken != expectedToken) return;
            Save(_current with { WebhookId = webhook });
        }
    }

    public void Save(CompanionSettings settings)
    {
        lock (_sync)
        {
            var bytes = JsonSerializer.SerializeToUtf8Bytes(settings, JsonDefaults.Options);
            try
            {
                var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.LocalMachine);
                var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) { stream.Write(encrypted); stream.Flush(true); }
                    if (File.Exists(_path)) File.Replace(temporary, _path, _path + ".bak");
                    else File.Move(temporary, _path);
                    _current = settings;
                }
                finally { if (File.Exists(temporary)) File.Delete(temporary); }
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
    }
}
