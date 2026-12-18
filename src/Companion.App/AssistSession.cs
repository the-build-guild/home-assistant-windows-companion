using System.Text.Json;
using System.Threading.Channels;
using Companion.Connectivity;
using Companion.Core;
using NAudio.Wave;

namespace Companion.App;

public sealed class AssistSession
{
    private readonly TaskCompletionSource _finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public void FinishRecording() => _finish.TrySetResult();

    public async Task RunAsync(AssistCredentials credentials, bool speak, Action<string, string?> progress, CancellationToken ct)
    {
        if (WaveInEvent.DeviceCount == 0) throw new IOException("No recording device is available.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        await using var socket = new HomeAssistantSocket();
        progress("Connecting to Assist…", null);
        await socket.ConnectAsync(credentials.Url, credentials.Token, deadline.Token);
        Dictionary<string, object?> fields = new()
        {
            ["start_stage"] = "stt", ["end_stage"] = "intent", ["input"] = new { sample_rate = AssistProtocol.SampleRate }, ["timeout"] = 60
        };
        if (!string.IsNullOrWhiteSpace(credentials.PipelineId)) fields["pipeline"] = credentials.PipelineId;
        await socket.RequestAsync("assist_pipeline/run", fields, deadline.Token);
        using var recordingStop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token);
        Task? audio = null;
        var reply = "";
        try
        {
            await foreach (var message in socket.Events.ReadAllAsync(deadline.Token))
            {
                var evt = message.GetProperty("event");
                var type = evt.GetProperty("type").GetString();
                var data = evt.TryGetProperty("data", out var eventData) ? eventData : default;
                switch (type)
                {
                    case "run-start":
                        var handler = data.GetProperty("runner_data").GetProperty("stt_binary_handler_id").GetByte();
                        audio = StreamAudioAsync(socket, handler, progress, recordingStop.Token);
                        _ = audio.ContinueWith(_ => deadline.Cancel(), CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
                        break;
                    case "stt-end":
                        await recordingStop.CancelAsync();
                        if (audio is not null) await ObserveAudioAsync(audio);
                        progress("Understanding…", data.GetProperty("stt_output").GetProperty("text").GetString());
                        break;
                    case "intent-end":
                        reply = AssistProtocol.ResponseText(data);
                        progress("Reply received", reply);
                        break;
                    case "error":
                        throw new IOException("Assist pipeline error: " + data.GetProperty("code").GetString());
                    case "run-end":
                        await recordingStop.CancelAsync();
                        if (audio is not null) await ObserveAudioAsync(audio);
                        // HA may report a pipeline timeout immediately after run-end.
                        await Task.Delay(200, deadline.Token);
                        while (socket.Events.TryRead(out var trailing))
                            if (trailing.GetProperty("event").GetProperty("type").GetString() == "error") throw new IOException("Assist pipeline did not complete successfully.");
                        if (speak && !string.IsNullOrWhiteSpace(reply)) { progress("Speaking reply…", reply); await DesktopActions.SpeakAsync(reply, deadline.Token); }
                        progress("Microphone idle", reply);
                        return;
                }
                if (audio?.IsFaulted == true) await audio;
            }
            throw new IOException("Assist disconnected before completing.");
        }
        finally
        {
            await recordingStop.CancelAsync();
            if (audio is not null) await ObserveAudioAsync(audio);
        }
    }

    private async Task StreamAudioAsync(HomeAssistantSocket socket, byte handler, Action<string, string?> progress, CancellationToken ct)
    {
        if (_finish.Task.IsCompleted) { await socket.SendBinaryAsync(AssistProtocol.AudioFrame(handler, []), ct); return; }
        var frames = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true, SingleWriter = true });
        using var recorder = new WaveInEvent { WaveFormat = new WaveFormat(AssistProtocol.SampleRate, 16, 1), BufferMilliseconds = 100, NumberOfBuffers = 3 };
        recorder.DataAvailable += (_, e) =>
        {
            try
            {
                if (!frames.Writer.TryWrite(AssistProtocol.AudioFrame(handler, e.Buffer.AsSpan(0, e.BytesRecorded)))) frames.Writer.TryComplete(new IOException("Audio connection is too slow."));
            }
            catch (ArgumentException) { frames.Writer.TryComplete(new IOException("Recording device returned an unsupported audio frame.")); }
        };
        recorder.RecordingStopped += (_, e) => frames.Writer.TryComplete(e.Exception);
        using var capture = CancellationTokenSource.CreateLinkedTokenSource(ct);
        capture.CancelAfter(TimeSpan.FromSeconds(AssistProtocol.MaxRecordingSeconds));
        var finishWait = _finish.Task;
        using var stopRegistration = capture.Token.Register(() => { try { recorder.StopRecording(); } catch (InvalidOperationException) { } });
        try
        {
            recorder.StartRecording();
            progress("Recording — click Finish recording when done", null);
            var sender = Task.Run(async () =>
            {
                await foreach (var frame in frames.Reader.ReadAllAsync(capture.Token)) await socket.SendBinaryAsync(frame, capture.Token);
            }, CancellationToken.None);
            var cancelled = Task.Delay(Timeout.InfiniteTimeSpan, capture.Token);
            var completed = await Task.WhenAny(sender, finishWait, cancelled);
            if (completed == sender) await sender;
            recorder.StopRecording();
            frames.Writer.TryComplete();
            // Drain a bounded queue on a user finish, but stop immediately on cancellation.
            if (completed == finishWait)
            {
                using var flush = CancellationTokenSource.CreateLinkedTokenSource(ct);
                flush.CancelAfter(TimeSpan.FromSeconds(3));
                await sender.WaitAsync(flush.Token);
            }
            else { await capture.CancelAsync(); await ObserveAudioAsync(sender); }
            if (!ct.IsCancellationRequested)
            {
                using var end = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                await socket.SendBinaryAsync(AssistProtocol.AudioFrame(handler, []), end.Token);
                progress("Processing speech…", null);
            }
        }
        finally { await capture.CancelAsync(); recorder.StopRecording(); }
    }

    private static async Task ObserveAudioAsync(Task audio)
    {
        try { await audio; } catch (OperationCanceledException) { }
    }
}
