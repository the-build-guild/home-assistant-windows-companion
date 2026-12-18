using System.Security.Cryptography;
using System.Text.Json;
using Companion.Core;

namespace Companion.Windows;

// Reserve a command ID durably before dispatch. A crash cannot make a recent action eligible again.
public sealed class CommandJournal
{
    private readonly string _path;
    private long _blockedUntil;
    public IReadOnlyDictionary<string, DateTimeOffset> Restored { get; }
    public CommandJournal(string directory)
    {
        _path = Path.Combine(directory, "command-journal.dpapi");
        try
        {
            if (!File.Exists(_path)) { Restored = new Dictionary<string, DateTimeOffset>(); return; }
            var file = File.ReadAllBytes(_path);
            if (file.Length > 65536) throw new InvalidDataException();
            var bytes = ProtectedData.Unprotect(file, null, DataProtectionScope.LocalMachine);
            try
            {
                var entries = JsonSerializer.Deserialize<Dictionary<string, DateTimeOffset>>(bytes, JsonDefaults.Options) ?? throw new InvalidDataException();
                if (entries.Count > 256 || entries.Keys.Any(k => k.Length is < 1 or > 100)) throw new InvalidDataException();
                Restored = entries.Where(p => p.Value >= DateTimeOffset.UtcNow.AddMinutes(-3)).ToDictionary();
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception ex) when (ex is IOException or CryptographicException or JsonException or UnauthorizedAccessException)
        {
            Restored = new Dictionary<string, DateTimeOffset>();
            // Wait beyond the maximum envelope lifetime before recovering a corrupt replay journal.
            _blockedUntil = Environment.TickCount64 + 180_000;
        }
    }
    public void Persist(IReadOnlyDictionary<string, DateTimeOffset> entries)
    {
        if (Environment.TickCount64 < _blockedUntil) throw new IOException("Replay journal is recovering.");
        var bytes = JsonSerializer.SerializeToUtf8Bytes(entries, JsonDefaults.Options);
        try
        {
            var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.LocalMachine);
            var temp = _path + ".tmp";
            try
            {
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough)) { stream.Write(encrypted); stream.Flush(true); }
                File.Move(temp, _path, true);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}
