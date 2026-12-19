using System.IO;

namespace CalradiaAI.Services;

internal sealed record VoiceDispatchRequest(
    string Question,
    CapturedFrame? Frame,
    bool UseCampaignContext);

/// <summary>
/// Deterministic state machine for the optional F8 transcription-review workflow.
/// Guarantees that:
/// 1. When review is enabled, Whisper output is NOT dispatched to Ollama until explicit user confirmation.
/// 2. Confirmed or direct-sent F8 transcripts ALWAYS preserve useCampaignContext = false (Phase 7 boundary).
/// </summary>
internal sealed class VoiceTranscriptionReviewState
{
    public bool HasPendingReview { get; private set; }
    public string? PendingTranscript { get; private set; }
    public CapturedFrame? PendingFrame { get; private set; }

    public VoiceDispatchRequest? HandleTranscribedSpeech(
        string transcript,
        CapturedFrame? frame,
        bool reviewEnabled)
    {
        var cleaned = transcript?.Trim() ?? string.Empty;
        if (cleaned.Length == 0)
        {
            Cancel();
            return null;
        }

        if (reviewEnabled)
        {
            HasPendingReview = true;
            PendingTranscript = cleaned;
            PendingFrame = frame;
            return null; // Must wait for explicit user confirmation.
        }

        Cancel();
        // Phase 7 boundary: F8 voice questions always run with useCampaignContext = false.
        return new VoiceDispatchRequest(cleaned, frame, UseCampaignContext: false);
    }

    public bool TryConfirm(string? editedTranscript, out VoiceDispatchRequest? request)
    {
        request = null;
        if (!HasPendingReview)
        {
            return false;
        }

        var cleaned = editedTranscript?.Trim() ?? string.Empty;
        if (cleaned.Length == 0)
        {
            return false;
        }

        var frame = PendingFrame;
        Cancel();

        // Phase 7 boundary: Even after manual text editing, an F8 voice transcript
        // must remain context-independent (useCampaignContext = false) until Phase 9.
        request = new VoiceDispatchRequest(cleaned, frame, UseCampaignContext: false);
        return true;
    }

    public void Cancel()
    {
        HasPendingReview = false;
        PendingTranscript = null;
        PendingFrame = null;
    }

    public static string ExportSampleWav(string sourceWavPath, string? targetDirectoryOverride = null)
    {
        if (!File.Exists(sourceWavPath))
        {
            throw new FileNotFoundException("Kaydedilecek geçici WAV dosyası bulunamadı.", sourceWavPath);
        }

        var targetDir = !string.IsNullOrWhiteSpace(targetDirectoryOverride)
            ? targetDirectoryOverride
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CalradiaAI",
                "SpeechSamples");

        Directory.CreateDirectory(targetDir);
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss_fff");
        var destPath = Path.Combine(targetDir, $"f8_sample_{stamp}.wav");
        File.Copy(sourceWavPath, destPath, overwrite: false);
        return destPath;
    }
}
