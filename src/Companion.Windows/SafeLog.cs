using Companion.Core;

namespace Companion.Windows;

public sealed class SafeLog(string directory)
{
    private readonly object _sync = new();
    public void Write(string category, string code)
    {
        // Callers supply fixed category/code strings. Never log exception.Message, URLs, credentials or payloads.
        lock (_sync)
        {
            try
            {
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "companion.log");
                if (File.Exists(path) && new FileInfo(path).Length > 2_000_000)
                {
                    for (var index = 2; index >= 1; index--)
                    {
                        var source = path + "." + index;
                        if (File.Exists(source)) File.Move(source, path + "." + (index + 1), true);
                    }
                    File.Move(path, path + ".1", true);
                }
                File.AppendAllText(path, JsonDefaults.Serialize(new { at = DateTimeOffset.UtcNow, category, code }) + Environment.NewLine);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* Logging failure must not stop monitoring. */ }
        }
    }
}
