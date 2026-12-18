using NAudio.Wave;

namespace Companion.App;

public interface IAssistAudioInput : IDisposable
{
    event Action<ReadOnlyMemory<byte>>? DataAvailable;
    event Action<Exception?>? Stopped;
    void Start();
    void Stop();
}

public sealed class WindowsAudioInput : IAssistAudioInput
{
    private readonly WaveInEvent _recorder;
    public event Action<ReadOnlyMemory<byte>>? DataAvailable;
    public event Action<Exception?>? Stopped;
    public WindowsAudioInput()
    {
        if (WaveInEvent.DeviceCount == 0) throw new IOException("No recording device is available.");
        _recorder = new WaveInEvent { WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 100, NumberOfBuffers = 3 };
        _recorder.DataAvailable += (_, e) => DataAvailable?.Invoke(e.Buffer.AsMemory(0, e.BytesRecorded));
        _recorder.RecordingStopped += (_, e) => Stopped?.Invoke(e.Exception);
    }
    public void Start() => _recorder.StartRecording();
    public void Stop() => _recorder.StopRecording();
    public void Dispose() => _recorder.Dispose();
}
