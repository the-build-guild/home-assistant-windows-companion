using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Companion.Core;

namespace Companion.Connectivity;

public sealed class HomeAssistantSocket : IAsyncDisposable
{
    private readonly ClientWebSocket _socket = new();
    private readonly SemaphoreSlim _sendLock = new(1);
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly Channel<JsonElement> _events = Channel.CreateBounded<JsonElement>(new BoundedChannelOptions(64) { FullMode = BoundedChannelFullMode.Wait });
    private readonly CancellationTokenSource _stop = new();
    private Task _reader = Task.CompletedTask;
    private int _nextId;
    public ChannelReader<JsonElement> Events => _events.Reader;
    public Task Completion => _reader;

    public async Task ConnectAsync(string url, string token, CancellationToken cancellationToken)
    {
        var uri = new UriBuilder(url) { Scheme = url.StartsWith("https:", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws", Path = "/api/websocket" };
        _socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        await _socket.ConnectAsync(uri.Uri, deadline.Token);
        var greeting = await ReceiveAsync(deadline.Token);
        if (greeting.GetProperty("type").GetString() != "auth_required") throw new IOException("Unexpected authentication handshake.");
        await SendAsync(new { type = "auth", access_token = token }, deadline.Token);
        var auth = await ReceiveAsync(deadline.Token);
        if (auth.GetProperty("type").GetString() != "auth_ok") throw new UnauthorizedAccessException("Home Assistant authentication was rejected.");
        _reader = ReadLoopAsync(_stop.Token);
    }

    public async Task<JsonElement> RequestAsync(string type, IDictionary<string, object?>? fields, CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref _nextId);
        var message = fields is null ? new Dictionary<string, object?>() : new Dictionary<string, object?>(fields);
        message["id"] = id;
        message["type"] = type;
        var response = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(id, response)) throw new IOException("Duplicate request identifier.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _stop.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        try
        {
            await SendAsync(message, deadline.Token);
            return await response.Task.WaitAsync(deadline.Token);
        }
        finally { _pending.TryRemove(id, out _); }
    }

    public Task SendBinaryAsync(ReadOnlyMemory<byte> bytes, CancellationToken ct) => SendBytesAsync(bytes, WebSocketMessageType.Binary, ct);
    private Task SendAsync<T>(T message, CancellationToken ct) => SendBytesAsync(JsonSerializer.SerializeToUtf8Bytes(message, JsonDefaults.Options), WebSocketMessageType.Text, ct);
    private async Task SendBytesAsync(ReadOnlyMemory<byte> bytes, WebSocketMessageType type, CancellationToken ct)
    {
        await _sendLock.WaitAsync(ct);
        try { await _socket.SendAsync(bytes, type, true, ct); }
        finally { _sendLock.Release(); }
    }

    private async Task<JsonElement> ReceiveAsync(CancellationToken ct)
    {
        var buffer = new byte[8192];
        using var stream = new MemoryStream();
        ValueWebSocketReceiveResult result;
        do
        {
            result = await _socket.ReceiveAsync(buffer.AsMemory(), ct);
            if (result.MessageType == WebSocketMessageType.Close) throw new IOException("Home Assistant disconnected.");
            if (result.MessageType != WebSocketMessageType.Text) throw new IOException("Unexpected binary response.");
            if (stream.Length + result.Count > 1_048_576) throw new IOException("WebSocket response exceeded its limit.");
            stream.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        using var document = JsonDocument.Parse(stream.ToArray(), new JsonDocumentOptions { MaxDepth = 32 });
        return document.RootElement.Clone();
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var message = await ReceiveAsync(ct);
                var type = message.GetProperty("type").GetString();
                if (type is "result" or "pong" && message.TryGetProperty("id", out var id) && _pending.TryRemove(id.GetInt32(), out var pending))
                {
                    if (message.TryGetProperty("success", out var success) && !success.GetBoolean()) pending.TrySetException(new IOException("Home Assistant rejected a WebSocket request."));
                    else pending.TrySetResult(message);
                }
                else if (type == "event" && !_events.Writer.TryWrite(message)) throw new IOException("Home Assistant event queue exceeded its limit.");
            }
        }
        catch (Exception ex) when (ex is IOException or WebSocketException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            foreach (var item in _pending.Values) item.TrySetException(new IOException("Home Assistant connection closed."));
            _events.Writer.TryComplete();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _socket.Abort();
        try { await _reader; } catch (OperationCanceledException) { }
        _events.Writer.TryComplete();
        _socket.Dispose();
        _stop.Dispose();
        _sendLock.Dispose();
    }
}
