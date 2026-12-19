using System.IO;

namespace CalradiaAI.Services;

internal sealed record VoiceDispatchRequest(
    string Question,
    CapturedFrame? Frame,
    bool UseCampaignContext);

/// <summary>
/// Deterministic state machine for the optional F8 transcription-review workflow.
/// Guarantees that:
/// 1. When review is enabled, Whisper output is NOT dispatched to the advisor until explicit user confirmation.
/// 2. Direct-sent and reviewed F8 transcripts faithfully preserve the ContextCheck state captured
///    when the recording started (editing the transcript or toggling ContextCheck afterward does not
///    silently alter the captured choice).
/// </summary>
internal sealed class VoiceTranscriptionReviewState
{
    public bool HasPendingReview { get; private set; }
    public string? PendingTranscript { get; private set; }
    public CapturedFrame? PendingFrame { get; private set; }
    public bool PendingUseCampaignContext { get; private set; }

    public VoiceDispatchRequest? HandleTranscribedSpeech(
        string transcript,
        CapturedFrame? frame,
        bool useCampaignContext,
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
            PendingUseCampaignContext = useCampaignContext;
            return null; // Must wait for explicit user confirmation.
        }

        Cancel();
        return new VoiceDispatchRequest(cleaned, frame, UseCampaignContext: useCampaignContext);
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
        var useCampaignContext = PendingUseCampaignContext;
        Cancel();

        request = new VoiceDispatchRequest(cleaned, frame, UseCampaignContext: useCampaignContext);
        return true;
    }

    public void Cancel()
    {
        HasPendingReview = false;
        PendingTranscript = null;
        PendingFrame = null;
        PendingUseCampaignContext = false;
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
