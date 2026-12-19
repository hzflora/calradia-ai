using NAudio.Wave;
using System.IO;

namespace CalradiaAI.Speech;

public interface IAudioCaptureSession : IDisposable
{
    Task<Exception?> Stopped { get; }
    void Start();
    Task<PcmSpeechDetector> StopAsync();
}

public interface IAudioCaptureFactory
{
    IReadOnlyList<MicrophoneDeviceInfo> EnumerateDevices();
    SelectedMicrophoneStatus DescribeSelectedDevice(int configuredIndex);
    IAudioCaptureSession Create(string outputWavPath, int deviceNumber);
}

public sealed class NAudioCaptureFactory : IAudioCaptureFactory
{
    public IReadOnlyList<MicrophoneDeviceInfo> EnumerateDevices() =>
        MicrophoneCatalog.EnumerateCaptureDevices();

    public SelectedMicrophoneStatus DescribeSelectedDevice(int configuredIndex) =>
        MicrophoneCatalog.DescribeSelectedDevice(configuredIndex);

    public IAudioCaptureSession Create(string outputWavPath, int deviceNumber) =>
        new AudioCapture(outputWavPath, deviceNumber);
}

public sealed class AudioCapture : IAudioCaptureSession
{
    private const int SampleRate = 16000;
    private readonly WaveInEvent _input;
    private readonly WaveFileWriter _writer;
    private readonly object _gate = new();
    private readonly TaskCompletionSource<Exception?> _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly PcmSpeechDetector _signal = new();
    private bool _disposed;

    public AudioCapture(string path, int deviceNumber)
    {
        _input = new WaveInEvent
        {
            DeviceNumber = deviceNumber,
            WaveFormat = new WaveFormat(SampleRate, 16, 1),
            BufferMilliseconds = 50
        };
        try { _writer = new WaveFileWriter(path, _input.WaveFormat); }
        catch { _input.Dispose(); throw; }
        _input.DataAvailable += OnData;
        _input.RecordingStopped += (_, e) => _stopped.TrySetResult(e.Exception);
    }

    public Task<Exception?> Stopped => _stopped.Task;
    public void Start() => _input.StartRecording();

    private void OnData(object? sender, WaveInEventArgs e)
    {
        lock (_gate)
        {
            if (_disposed) return;
            try
            {
                _writer.Write(e.Buffer, 0, e.BytesRecorded);
                _signal.Add(e.Buffer.AsSpan(0, e.BytesRecorded));
            }
            catch (Exception ex)
            {
                _stopped.TrySetResult(ex);
            }
        }
    }

    public async Task<PcmSpeechDetector> StopAsync()
    {
        try
        {
            _input.StopRecording();
            var error = await Stopped.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            if (error is not null) throw new IOException(error.Message, error);
            return _signal;
        }
        finally { Dispose(); }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
        }
        try { _input.Dispose(); }
        finally { _writer.Dispose(); }
    }
}
