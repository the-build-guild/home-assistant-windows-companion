using System.Buffers.Binary;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using Companion.Core;

namespace Companion.Windows;

public static class PipeProtocol
{
    public const string PipeName = "HomeAssistantWindowsCompanion.v1";
    public const int MaxFrame = 65536;
    public static async Task WriteAsync<T>(Stream stream, T value, CancellationToken ct)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, JsonDefaults.Options);
        if (bytes.Length > MaxFrame) throw new IOException("IPC frame exceeds limit.");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        await stream.WriteAsync(header, ct);
        await stream.WriteAsync(bytes, ct);
        await stream.FlushAsync(ct);
    }
    public static async Task<T> ReadAsync<T>(Stream stream, CancellationToken ct)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, ct);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 2 or > MaxFrame) throw new IOException("Invalid IPC frame length.");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, ct);
        return JsonSerializer.Deserialize<T>(body, JsonDefaults.Options) ?? throw new JsonException("Empty IPC frame.");
    }

    public static NamedPipeServerStream CreateServer(string ownerSid, string pipeName = PipeName)
    {
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(true, false);
        foreach (var sid in new[] { ownerSid, "S-1-5-18", "S-1-5-32-544" }.Distinct())
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(sid), PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(pipeName, PipeDirection.InOut, 4, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 8192, 8192, security);
    }

    public static async Task<IpcReply> CallAsync(string operation, object? data = null, CancellationToken ct = default, string pipeName = PipeName)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        await using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        await pipe.ConnectAsync(deadline.Token);
        var request = new IpcRequest(operation, data is null ? null : JsonSerializer.SerializeToElement(data, JsonDefaults.Options));
        await WriteAsync(pipe, request, deadline.Token);
        return await ReadAsync<IpcReply>(pipe, deadline.Token);
    }
}
