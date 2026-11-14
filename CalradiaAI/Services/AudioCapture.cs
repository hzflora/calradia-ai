using NAudio.Wave;
using System.IO;

namespace CalradiaAI.Services;

internal sealed class AudioCapture : IDisposable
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
        // Created on a worker so NAudio doesn't post recording callbacks to WPF.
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