using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Prompting;
using CalradiaAI.Advisor.Providers;
using CalradiaAI.Advisor.Routing;
using CalradiaAI.Services;
using CalradiaAI.Speech;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace CalradiaAI;

public partial class MainWindow : Window
{
    private readonly LocalSettings _settings;
    private readonly SpeechServices _speech;
    private readonly IAdvisorProvider _advisor;
    private readonly AdvisorContextClient _contextClient;
    private readonly VoiceTranscriptionReviewState _reviewState = new();
    private SelectedMicrophoneStatus _selectedMic;
    private readonly DispatcherTimer _keyWatch = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(75) };
    private readonly List<string> _timings = [];
    private readonly Queue<string> _hotkeyLog = new();
    private HotkeyHook? _hook;
    private Task _operation = Task.CompletedTask;
    private CancellationTokenSource? _operationCts;
    private TaskCompletionSource<TimeSpan>? _release;
    private IntPtr _recordingWindow;
    private long _recordingStarted;
    private bool _closing;
    private bool _canClose;

    public MainWindow() : this(LocalSettings.Load(), advisorProvider: null)
    {
    }

    internal MainWindow(LocalSettings settings, IAdvisorProvider? advisorProvider = null)
    {
        InitializeComponent();
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _speech = new SpeechServices(_settings.ToSpeechSettings());
        _advisor = advisorProvider ?? new AdvisorModelRouter();
        _contextClient = new AdvisorContextClient();
        ReviewCheck.IsChecked = _settings.ReviewTranscriptionBeforeSend;
        _selectedMic = RefreshMicrophoneStatus();
        _keyWatch.Tick += (_, _) => WatchF8();
        Loaded += MainWindow_Loaded;
        Closing += OnClosing;
    }

    private void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        Loaded -= MainWindow_Loaded;
        try
        {
            _hook = new HotkeyHook();
            _hook.KeyDown += (window, time) => Dispatcher.BeginInvoke(DispatcherPriority.Input,
                new Action(() => StartRecording(window, time)));
            _hook.KeyUp += (window, time) => Dispatcher.BeginInvoke(DispatcherPriority.Input,
                new Action(() => ReleaseRecording(window, time)));
            _keyWatch.Start();
        }
        catch (Win32Exception ex)
        {
            MicCheck.IsEnabled = false;
            MicCheck.ToolTip = ex.Message;
        }
        StartOperation(CheckDependenciesAsync, resetResults: false);
    }

    private void StartRecording(WindowSnapshot window, long time)
    {
        LogHotkey("keydown", window);
        if (_closing || _operationCts is not null || MicCheck.IsChecked != true) return;
        if (!_speech.IsWhisperAvailable)
        {
            Status("Sesli giriş için Whisper ve Türkçe model gerekli. Yazılı soru sorabilirsin.");
            return;
        }
        _selectedMic = RefreshMicrophoneStatus();
        if (!_selectedMic.IsValid)
        {
            Status(_selectedMic.DisplayLabelTr + " Ayarlardaki MicDeviceNumber değerini kontrol et.");
            return;
        }
        HideReviewPanel();
        if (window.Handle == IntPtr.Zero || window.Handle != ScreenReader.GetForegroundWindow())
        {
            Status("Ön plandaki pencere değişti. Kayıt başlatılmadı.");
            return;
        }
        _recordingWindow = window.Handle;
        _recordingStarted = time;
        _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        bool includeImage = ScreenCheck.IsChecked == true;
        bool useCampaignContext = ContextCheck.IsChecked == true;
        StartOperation(token => RecordAndAskAsync(includeImage ? window : null, useCampaignContext, token));
    }

    private void ReleaseRecording(WindowSnapshot window, long time)
    {
        LogHotkey("keyup", window);
        CompleteRecording(time);
    }

    private void LogHotkey(string edge, WindowSnapshot window)
    {
        if (_closing) return;
        var entry = $"{DateTimeOffset.Now:HH:mm:ss.fff} F8 {edge} | {window.Describe()}";
        Trace.WriteLine(entry);
        _hotkeyLog.Enqueue(entry);
        if (_hotkeyLog.Count > 8) _hotkeyLog.Dequeue();
        HotkeyLog.Text = string.Join(Environment.NewLine, _hotkeyLog);
    }

    private void CompleteRecording(long time)
    {
        if (_release is not { Task.IsCompleted: false } release) return;
        if (time < _recordingStarted) return;
        release.TrySetResult(Stopwatch.GetElapsedTime(_recordingStarted, time));
    }

    private void WatchF8()
    {
        _hook?.ResetIfReleased();
        if (_release is not { Task.IsCompleted: false }) return;
        if (_hook?.IsHeld != true)
            CompleteRecording(Stopwatch.GetTimestamp());
        else if (ScreenReader.GetForegroundWindow() != _recordingWindow)
            CancelRecordingForFocusLoss();
        else if (Stopwatch.GetElapsedTime(_recordingStarted).TotalSeconds >= Math.Clamp(_settings.MaxSpeechSeconds, 1, 120))
            CompleteRecording(Stopwatch.GetTimestamp());
    }

    private void CancelRecordingForFocusLoss()
    {
        _release?.TrySetCanceled();
        Status("Ön plandaki pencere değişti. Kayıt atıldı.");
    }

    private async Task RecordAndAskAsync(WindowSnapshot? imageWindow, bool useCampaignContext, CancellationToken token)
    {
        using var captureScope = CancellationTokenSource.CreateLinkedTokenSource(token);
        var imageTask = imageWindow is { } window ? CaptureForQuestionAsync(window, captureScope.Token) : null;
        try { await RecordAndAskCoreAsync(imageTask, useCampaignContext, token); }
        finally
        {
            await captureScope.CancelAsync();
            if (imageTask is not null) await imageTask;
        }
    }

    private async Task<CapturedFrame?> CaptureForQuestionAsync(WindowSnapshot window, CancellationToken token)
    {
        ImageStatus.Text = "Ön plandaki oyun penceresi yakalanıyor…";
        try
        {
            var frame = await ScreenReader.CaptureJpegAsync(window, token);
            ImageStatus.Text = $"Görüntü alındı. {frame.Details}. Gemini isteğine henüz eklenmedi.";
            return frame;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (!_closing) ImageStatus.Text = "Görüntü yakalama iptal edildi.";
            return null;
        }
        catch (Exception ex)
        {
            ImageStatus.Text = $"Görüntü alınamadı. {ex.Message} Gemini isteği gönderilmedi.";
            return null;
        }
    }

    private async Task RecordAndAskCoreAsync(Task<CapturedFrame?>? imageTask, bool useCampaignContext, CancellationToken token)
    {
        using var wav = new TemporaryFile("mic", ".wav");
        var release = _release!;
        var recordTime = Stopwatch.StartNew();
        AudioCapture? capture = null;
        PcmSpeechDetector? signal = null;
        TimeSpan held;
        try
        {
            Status("Mikrofon açılıyor…");
            capture = await Task.Run(() =>
            {
                token.ThrowIfCancellationRequested();
                if (release.Task.IsCompleted) return null;
                var input = new AudioCapture(wav.Path, _settings.MicDeviceNumber);
                try
                {
                    token.ThrowIfCancellationRequested();
                    if (release.Task.IsCompleted)
                    {
                        input.Dispose();
                        return null;
                    }
                    input.Start();
                    return input;
                }
                catch { input.Dispose(); throw; }
            }, token);
            if (capture is null)
            {
                await release.Task;
                Status("Mikrofon açılmadan F8 bırakıldı. F8’e basılı tutup konuş.");
                return;
            }
            Status("Kayıt sürüyor. Konuşman bitince F8’i bırak.");
            var ended = await Task.WhenAny(release.Task, capture.Stopped).WaitAsync(token);
            if (ended == capture.Stopped)
            {
                var error = await capture.Stopped;
                throw new InvalidOperationException(error?.Message ?? "Mikrofon kaydı beklenmedik biçimde durdu.", error);
            }
            held = await release.Task;
        }
        catch (OperationCanceledException) when (release.Task.IsCanceled)
        {
            Status("Ön plandaki pencere değişti. Kayıt atıldı.");
            return;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new InvalidOperationException("Mikrofon kaydı başarısız. Aygıtı ve mikrofon erişimini kontrol et. " + ex.Message, ex);
        }
        finally
        {
            _release = null;
            try
            {
                if (capture is not null) signal = await Task.Run(capture.StopAsync);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Mikrofon kaydı durdurulamadı. " + ex.Message, ex);
            }
            finally { AddTiming("Kayıt", recordTime.Elapsed); }
        }

        token.ThrowIfCancellationRequested();
        var captureSummary = signal?.FormatDiagnosticsSummary(_selectedMic.DeviceIndex, _selectedMic.DeviceName);
        if (!string.IsNullOrWhiteSpace(captureSummary))
        {
            AudioDiagText.Text = captureSummary;
        }
        if (held < TimeSpan.FromMilliseconds(400))
        {
            Status("Kayıt çok kısa. F8’e basılı tutup konuş.");
            return;
        }
        if (signal is null || signal.SampleCount == 0 || !signal.HasAudibleInput)
        {
            Status("Kayıtta duyulabilir ses bulunamadı. Mikrofonu ve giriş düzeyini kontrol et.");
            return;
        }

        string? savedSamplePath = null;
        if (SaveSampleCheck.IsChecked == true)
        {
            try
            {
                savedSamplePath = VoiceTranscriptionReviewState.ExportSampleWav(wav.Path);
            }
            catch (Exception ex)
            {
                AudioDiagText.Text = (captureSummary ?? "") + $" · Test kaydı kaydedilemedi: {ex.Message}";
            }
            finally
            {
                SaveSampleCheck.IsChecked = false;
            }
        }

        Status("Whisper Türkçe konuşmayı çözümlüyor…");
        var sttWatch = Stopwatch.StartNew();
        var text = await MeasureAsync("Whisper", () => _speech.TranscribeAsync(wav.Path, token));
        sttWatch.Stop();
        wav.Dispose();

        var fullDiag = signal.FormatDiagnosticsSummary(_selectedMic.DeviceIndex, _selectedMic.DeviceName, sttWatch.Elapsed);
        if (!string.IsNullOrWhiteSpace(_speech.LastVadFallbackNote))
        {
            fullDiag += " · " + _speech.LastVadFallbackNote;
        }
        if (!string.IsNullOrWhiteSpace(savedSamplePath))
        {
            fullDiag += $" · Test kaydı: {savedSamplePath}";
        }
        AudioDiagText.Text = fullDiag;

        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(text))
        {
            Status("Whisper anlaşılır konuşma bulamadı. Soruyu tekrar söyle.");
            return;
        }
        QuestionLabel.Text = "Whisper transkripsiyonu";
        LastQuestion.Text = text;
        var frame = imageTask is null ? null : await imageTask;
        token.ThrowIfCancellationRequested();
        if (imageTask is not null && frame is null)
        {
            Status("Görüntülü soru gönderilmedi. Ayrıntı aşağıda. Sadece metin için görüntü seçimini kapat.");
            return;
        }

        var dispatch = _reviewState.HandleTranscribedSpeech(
            text,
            frame,
            useCampaignContext: useCampaignContext,
            reviewEnabled: ReviewCheck.IsChecked == true);
        if (dispatch is null)
        {
            ShowReviewPanel(_reviewState.PendingTranscript ?? text, _reviewState.PendingUseCampaignContext);
            Status("Transkripsiyon hazır. Göndermeden önce inceleyip 'Onayla ve gönder'e bas.");
            return;
        }

        await AskAndSpeakAsync(dispatch.Question, dispatch.Frame, useCampaignContext: dispatch.UseCampaignContext, token);
    }

    private void SendReviewButton_Click(object sender, RoutedEventArgs e)
    {
        if (!_reviewState.TryConfirm(ReviewInput.Text, out var dispatch) || dispatch is null)
        {
            Status("Göndermek için boş olmayan bir metin yaz veya Vazgeç'e bas.");
            return;
        }

        HideReviewPanel();
        StartOperation(async token =>
        {
            QuestionLabel.Text = "Whisper transkripsiyonu (incelendi)";
            LastQuestion.Text = dispatch.Question;
            await AskAndSpeakAsync(dispatch.Question, dispatch.Frame, useCampaignContext: dispatch.UseCampaignContext, token);
        }, resetResults: false);
    }

    private void CancelReviewButton_Click(object sender, RoutedEventArgs e)
    {
        HideReviewPanel();
        Status("F8 transkripsiyonu gönderilmeden iptal edildi.");
    }

    private void ShowReviewPanel(string transcript, bool useCampaignContext)
    {
        if (_closing) return;
        ReviewHeaderText.Text = useCampaignContext
            ? "F8 transkripsiyonu — göndermeden önce düzenleyip onayla (canlı kampanya bağlamı açık):"
            : "F8 transkripsiyonu — göndermeden önce düzenleyip onayla (genel mod — bağlam kapalı):";
        ReviewInput.Text = transcript;
        ReviewPanel.Visibility = Visibility.Visible;
        ReviewInput.Focus();
        ReviewInput.CaretIndex = ReviewInput.Text.Length;
    }

    private void HideReviewPanel()
    {
        _reviewState.Cancel();
        if (_closing) return;
        ReviewPanel.Visibility = Visibility.Collapsed;
        ReviewInput.Clear();
    }

    private SelectedMicrophoneStatus RefreshMicrophoneStatus()
    {
        var status = MicrophoneCatalog.DescribeSelectedDevice(_settings.MicDeviceNumber);
        if (!_closing && MicStatus is not null)
        {
            MicStatus.Text = status.DisplayLabelTr;
            MicStatus.Foreground = status.IsValid
                ? new SolidColorBrush(System.Windows.Media.Color.FromRgb(181, 197, 223))
                : new SolidColorBrush(System.Windows.Media.Color.FromRgb(242, 204, 96));
        }
        return status;
    }

    private void AskTextButton_Click(object sender, RoutedEventArgs e)
    {
        HideReviewPanel();
        var text = QuestionInput.Text.Trim();
        if (text.Length == 0)
        {
            Status("Önce bir soru yaz.");
            return;
        }
        var useCampaignContext = ContextCheck.IsChecked == true;
        StartOperation(async token =>
        {
            CapturedFrame? frame = null;
            if (ScreenCheck.IsChecked == true)
            {
                frame = await CaptureForQuestionAsync(ScreenReader.ReadForeground(), token);
                token.ThrowIfCancellationRequested();
                if (frame is null)
                {
                    Status("Görüntülü soru gönderilmedi. Ayrıntı aşağıda.");
                    return;
                }
            }
            QuestionLabel.Text = "Yazılı soru";
            LastQuestion.Text = text;
            await AskAndSpeakAsync(text, frame, useCampaignContext, token);
        });
    }

    private async Task AskAndSpeakAsync(
        string question,
        CapturedFrame? frame,
        bool useCampaignContext,
        CancellationToken token)
    {
        AdvisorContextEnvelope? contextEnvelope = null;

        if (useCampaignContext)
        {
            Status("Canlı kampanya bağlamı alınıyor…");
            var fetch = await MeasureAsync("Bağlam", () => _contextClient.TryGetContextAsync(question, token));
            token.ThrowIfCancellationRequested();
            contextEnvelope = fetch.Succeeded ? fetch.Envelope : null;

            var presentation = AdvisorContextStatusResolver.Resolve(
                contextEnabled: true,
                webUnreachable: fetch.WebUnreachable,
                envelope: contextEnvelope);
            SetContextStatus(presentation);
        }
        else
        {
            SetContextStatus(AdvisorContextStatusResolver.Resolve(
                contextEnabled: false,
                webUnreachable: false,
                envelope: null));
        }

        Status(frame is not null
            ? $"Soru ve ekran görüntüsü {_advisor.ProviderDisplayName} danışmanına gönderiliyor…"
            : (contextEnvelope is not null
                ? $"Soru ve kampanya bağlamı {_advisor.ProviderDisplayName} danışmanına gönderiliyor…"
                : $"Soru {_advisor.ProviderDisplayName} danışmanına gönderiliyor…"));

        string answer;
        string? modelLabel = null;
        if (_advisor is IMultiModelAdvisorProvider multiAdvisor)
        {
            var execution = await MeasureAsync("Danışman", () => multiAdvisor.AskDetailedAsync(question, frame?.Jpeg, contextEnvelope, interactionId: null, token));
            answer = execution.Answer;
            modelLabel = execution.ModelDisplayLabelTr;
        }
        else
        {
            answer = await MeasureAsync("Danışman", () => _advisor.AskAsync(question, frame?.Jpeg, contextEnvelope, token));
        }
        token.ThrowIfCancellationRequested();
        Status(string.IsNullOrWhiteSpace(modelLabel)
            ? $"{_advisor.ProviderDisplayName} yanıtı alındı."
            : $"{modelLabel} yanıtı alındı.");
        LastAnswer.Text = answer;
        if (frame is not null) ImageStatus.Text = $"{(modelLabel ?? _advisor.ProviderDisplayName)} JPEG ekli isteği yanıtladı. {frame.Details}.";
        if (VoiceCheck.IsChecked == true)
        {
            var spokenText = SpeechTextFormatter.FormatForSpeech(answer);
            if (string.IsNullOrWhiteSpace(spokenText))
            {
                Status("Metin yanıtı hazır. Seslendirilecek metin bulunamadı.");
                return;
            }
            using var wav = new TemporaryFile("tts", ".wav");
            try
            {
                Status("Piper Türkçe ses üretiyor…");
                await MeasureAsync("Piper", () => _speech.SynthesizeAsync(spokenText, wav.Path, token));
                Status("Yanıt varsayılan ses cihazında oynatılıyor…");
                await MeasureAsync("Oynatma", () => SpeechServices.PlayAsync(wav.Path, token));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Status("Metin yanıtı hazır. Sesli yanıt başarısız. " + ex.Message);
                return;
            }
        }
        Status("Hazır. Yeni soru sorabilirsin.");
    }

    private void ContextCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (ContextStatus is null) return;
        if (ContextCheck.IsChecked == true)
        {
            SetContextStatus(new AdvisorContextStatusPresentation(
                "Canlı kampanya bağlamı yazılı ve F8 sesli sorularda etkin.",
                AdvisorContextStatusKind.Neutral));
        }
        else
        {
            SetContextStatus(AdvisorContextStatusResolver.Resolve(
                contextEnabled: false,
                webUnreachable: false,
                envelope: null));
        }
    }

    private void SetContextStatus(AdvisorContextStatusPresentation presentation)
    {
        if (_closing || ContextStatus is null) return;
        ContextStatus.Text = $"Bağlam: {presentation.LabelTr}";
        ContextStatus.Foreground = presentation.Kind switch
        {
            AdvisorContextStatusKind.Live => new SolidColorBrush(System.Windows.Media.Color.FromRgb(126, 231, 135)),
            AdvisorContextStatusKind.Warning => new SolidColorBrush(System.Windows.Media.Color.FromRgb(242, 204, 96)),
            _ => new SolidColorBrush(System.Windows.Media.Color.FromRgb(181, 197, 223))
        };
    }

    private void StartOperation(Func<CancellationToken, Task> action, bool resetResults = true)
    {
        if (_closing || _operationCts is not null) return;
        var source = new CancellationTokenSource();
        _operationCts = source;
        SetControlsBusy(true);
        if (resetResults)
        {
            _timings.Clear();
            TimingText.Text = "";
            ImageStatus.Text = "";
            QuestionLabel.Text = "Son soru";
            LastQuestion.Clear();
            LastAnswer.Clear();
        }
        _operation = RunOperationAsync(action, source);
    }

    private async Task RunOperationAsync(Func<CancellationToken, Task> action, CancellationTokenSource source)
    {
        try { await action(source.Token); }
        catch (OperationCanceledException) when (source.IsCancellationRequested) { Status("İşlem iptal edildi."); }
        catch (Exception ex) { Status(ex.Message); }
        finally
        {
            _operationCts = null;
            source.Dispose();
            if (!_closing) SetControlsBusy(false);
        }
    }

    private void SetControlsBusy(bool busy)
    {
        AskButton.IsEnabled = CheckButton.IsEnabled = !busy;
        ContextCheck.IsEnabled = ScreenCheck.IsEnabled = VoiceCheck.IsEnabled = ReviewCheck.IsEnabled = SaveSampleCheck.IsEnabled = !busy;
        SendReviewButton.IsEnabled = CancelReviewButton.IsEnabled = !busy;
        MicCheck.IsEnabled = !busy && _hook is not null;
        CancelButton.IsEnabled = busy;
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (_operationCts is null) return;
        CancelButton.IsEnabled = false;
        Status("İşlem durduruluyor…");
        _operationCts.Cancel();
    }

    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_canClose) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        _keyWatch.Stop();
        _hook?.Dispose();
        _hook = null;
        _operationCts?.Cancel();
        await _operation;
        (_advisor as IDisposable)?.Dispose();
        await Dispatcher.Yield();
        _canClose = true;
        Close();
    }

    private void CheckButton_Click(object sender, RoutedEventArgs e) =>
        StartOperation(CheckDependenciesAsync, resetResults: false);

    private async Task CheckDependenciesAsync(CancellationToken token)
    {
        _selectedMic = RefreshMicrophoneStatus();
        Status($"{_advisor.ProviderDisplayName} ve ses bileşenleri kontrol ediliyor…");
        await _advisor.CheckAsync(token);
        var missing = new List<string>();
        if (!_speech.IsWhisperAvailable) missing.Add("Whisper");
        if (!_speech.IsPiperAvailable) missing.Add("Piper");
        if (_hook is null) missing.Add("F8 kısayolu");
        Status(missing.Count == 0
            ? $"{_advisor.ProviderDisplayName} API anahtarı bulundu. Bağlantı ilk soruda doğrulanacak. Ses bileşenleri hazır."
            : $"{_advisor.ProviderDisplayName} API anahtarı bulundu. Bağlantı ilk soruda doğrulanacak. Yazılı soru sorabilirsin. Eksik: {string.Join(", ", missing)}.");
    }

    private async Task<T> MeasureAsync<T>(string stage, Func<Task<T>> action)
    {
        var watch = Stopwatch.StartNew();
        try { return await Task.Run(action); }
        finally { AddTiming(stage, watch.Elapsed); }
    }

    private Task MeasureAsync(string stage, Func<Task> action) =>
        MeasureAsync(stage, async () => { await action(); return true; });

    private void AddTiming(string name, TimeSpan elapsed)
    {
        _timings.Add($"{name} {elapsed.TotalSeconds:F2} sn");
        if (!_closing) TimingText.Text = string.Join("  ·  ", _timings);
    }

    private void Status(string text)
    {
        if (!_closing) StatusText.Text = text;
    }
}
