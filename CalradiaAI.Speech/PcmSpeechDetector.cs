using System.Buffers.Binary;
using System.Globalization;

namespace CalradiaAI.Speech;

public sealed class PcmSpeechDetector
{
    public const int DefaultSampleRate = 16000;
    private const int AudibleSampleThreshold = 160;
    private const int ClippedSampleThreshold = 32760;

    private int _audibleSamples;
    private int _clippedSamples;
    private int _peakAbsSample;
    private double _sumSquaredNormalized;
    private int _firstAudibleSampleIndex = -1;
    private int _lastAudibleSampleIndex = -1;

    public int SampleCount { get; private set; }
    public bool HasAudibleInput => _audibleSamples >= 320;
    public double DurationSeconds => SampleCount / (double)DefaultSampleRate;
    public int ClippedSampleCount => _clippedSamples;
    public double ClippingPercentage => SampleCount == 0 ? 0.0 : (100.0 * _clippedSamples / SampleCount);
    public double PeakLevel => _peakAbsSample / 32768.0;
    public double RmsLevel => SampleCount == 0 ? 0.0 : Math.Sqrt(_sumSquaredNormalized / SampleCount);
    public double RmsDbfs => RmsLevel <= 1e-6 ? -96.0 : Math.Max(-96.0, 20.0 * Math.Log10(RmsLevel));
    public double LeadingSilenceSeconds => _firstAudibleSampleIndex < 0 ? DurationSeconds : _firstAudibleSampleIndex / (double)DefaultSampleRate;
    public double TrailingSilenceSeconds => _lastAudibleSampleIndex < 0 ? DurationSeconds : Math.Max(0, SampleCount - 1 - _lastAudibleSampleIndex) / (double)DefaultSampleRate;
    public bool IsLikelyStartTruncated => HasAudibleInput && _firstAudibleSampleIndex >= 0 && _firstAudibleSampleIndex < (DefaultSampleRate / 25); // speech starts within first 40ms
    public bool IsLikelyEndTruncated => HasAudibleInput && _lastAudibleSampleIndex >= 0 && (SampleCount - 1 - _lastAudibleSampleIndex) < (DefaultSampleRate / 25); // speech hits last 40ms
    public bool IsSeverelyClipped => ClippingPercentage >= 1.5;
    public bool IsQuietRecording => HasAudibleInput && PeakLevel < 0.08 && RmsDbfs < -34.0;

    public void Add(ReadOnlySpan<byte> pcm)
    {
        for (var i = 0; i + 1 < pcm.Length; i += 2)
        {
            int sample = BinaryPrimitives.ReadInt16LittleEndian(pcm[i..]);
            var abs = sample == short.MinValue ? 32768 : Math.Abs(sample);
            if (abs >= AudibleSampleThreshold)
            {
                _audibleSamples++;
                if (_firstAudibleSampleIndex < 0) _firstAudibleSampleIndex = SampleCount;
                _lastAudibleSampleIndex = SampleCount;
            }
            if (abs >= ClippedSampleThreshold) _clippedSamples++;
            if (abs > _peakAbsSample) _peakAbsSample = abs;
            var norm = sample / 32768.0;
            _sumSquaredNormalized += norm * norm;
            SampleCount++;
        }
    }

    public string FormatDiagnosticsSummary(int deviceIndex, string deviceName, TimeSpan? transcriptionDuration = null)
    {
        var inv = CultureInfo.InvariantCulture;
        var baseText = string.Format(
            inv,
            "Kayıt: {0:F2} sn ({1} örnek) · RMS {2:F1} dBFS · Tepe %{3:F0} · Kırpılma %{4:F2} ({5}) · Sessiz={6} · Aygıt #{7} ({8})",
            DurationSeconds,
            SampleCount,
            RmsDbfs,
            PeakLevel * 100.0,
            ClippingPercentage,
            ClippedSampleCount,
            HasAudibleInput ? "Hayır" : "Evet",
            deviceIndex,
            deviceName);

        return transcriptionDuration.HasValue
            ? string.Format(inv, "{0} · STT {1:F2} sn", baseText, transcriptionDuration.Value.TotalSeconds)
            : baseText;
    }
}
