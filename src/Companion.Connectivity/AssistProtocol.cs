using System.Text.Json;

namespace Companion.Connectivity;

public static class AssistProtocol
{
    public const int SampleRate = 16000;
    public const int MaxRecordingSeconds = 20;
    public static byte[] AudioFrame(byte handlerId, ReadOnlySpan<byte> pcm)
    {
        if (pcm.Length > 6400 || pcm.Length % 2 != 0) throw new ArgumentException("Invalid PCM frame length.");
        var frame = new byte[pcm.Length + 1];
        frame[0] = handlerId;
        pcm.CopyTo(frame.AsSpan(1));
        return frame;
    }
    public static string ResponseText(JsonElement data)
    {
        if (data.TryGetProperty("intent_output", out var output) && output.TryGetProperty("response", out var response) && response.TryGetProperty("speech", out var speech) && speech.TryGetProperty("plain", out var plain) && plain.TryGetProperty("speech", out var text)) return text.GetString() ?? "";
        return "";
    }
}
