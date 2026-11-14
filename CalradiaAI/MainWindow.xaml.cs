using CalradiaAI.Services;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace CalradiaAI;

public partial class MainWindow : Window
{
    private readonly LocalSettings _settings;
    private readonly SpeechServices _speech;
    private readonly OllamaAdvisor _advisor;
    private readonly DispatcherTimer _keyWatch = new(DispatcherPriority.Input) { Interval = TimeSpan.FromMilliseconds(75) };
    private readonly List<string> _timings = [];
    private HotkeyHook? _hook;
    private Task _operation = Task.CompletedTask;
    private CancellationTokenSource? _operationCts;
    private TaskCompletionSource<TimeSpan>? _release;
    private IntPtr _recordingWindow;
    private long _recordingStarted;
    private bool _closing;
    private bool _canClose;

    public MainWindow()
    {
        InitializeComponent();
        _settings = LocalSettings.Load();
        _speech = new SpeechServices(_settings);
        _advisor = new OllamaAdvisor(_settings);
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

    private void StartRecording(IntPtr window, long time)
    {
        if (_closing || _operationCts is not null || MicCheck.IsChecked != true) return;
        if (!_speech.IsWhisperAvailable)
        {
            Status("Sesli giriş için Whisper ve Türkçe model gerekli. Yazılı soru sorabilirsin.");
            return;
        }
        if (window == IntPtr.Zero || window != ScreenReader.GetForegroundWindow())
        {
            Status("Ön plandaki pencere değişti. Kayıt başlatılmadı.");
            return;
        }
        _recordingWindow = window;
        _recordingStarted = time;
        _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        StartOperation(RecordAndAskAsync);
    }

    private void ReleaseRecording(IntPtr window, long time)
    {
        if (_release is not { Task.IsCompleted: false } release) return;
        if (time < _recordingStarted) return;
        if (window != _recordingWindow || ScreenReader.GetForegroundWindow() != _recordingWindow)
        {
            CancelRecordingForFocusLoss();
            return;
        }
        release.TrySetResult(Stopwatch.GetElapsedTime(_recordingStarted, time));
    }

    private void WatchF8()
    {
        _hook?.ResetIfReleased();
        if (_release is not { Task.IsCompleted: false }) return;
        if (ScreenReader.GetForegroundWindow() != _recordingWindow)
            CancelRecordingForFocusLoss();
        else if (_hook?.IsHeld != true ||
                 Stopwatch.GetElapsedTime(_recordingStarted).TotalSeconds >= Math.Clamp(_settings.MaxSpeechSeconds, 1, 120))
            ReleaseRecording(_recordingWindow, Stopwatch.GetTimestamp());
    }

    private void CancelRecordingForFocusLoss()
    {
        _release?.TrySetCanceled();
        Status("Ön plandaki pencere değişti. Kayıt atıldı.");
    }

    private async Task RecordAndAskAsync(CancellationToken token)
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

        byte[]? frame = null;
        if (ScreenCheck.IsChecked == true)
        {
            Status("Bannerlord görüntüsü alınıyor…");
            try { frame = await ScreenReader.CaptureJpegAsync(_recordingWindow, token); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ImageStatus.Text = "Görüntü eklenmedi. " + ex.Message;
            }
        }
        Status("Whisper Türkçe konuşmayı çözümlüyor…");
        var text = await MeasureAsync("Whisper", () => _speech.TranscribeAsync(wav.Path, token));
        wav.Dispose();
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(text))
        {
            Status("Whisper anlaşılır konuşma bulamadı. Soruyu tekrar söyle.");
            return;
        }
        QuestionLabel.Text = "Whisper transkripsiyonu";
        LastQuestion.Text = text;
        await AskAndSpeakAsync(text, frame, token);
    }

    private void AskTextButton_Click(object sender, RoutedEventArgs e)
    {
        var text = QuestionInput.Text.Trim();
        if (text.Length == 0)
        {
            Status("Önce bir soru yaz.");
            return;
        }
        StartOperation(async token =>
        {
            byte[]? frame = ScreenCheck.IsChecked == true
                ? await ScreenReader.CaptureJpegAsync(ScreenReader.GetForegroundWindow(), token)
                : null;
            QuestionLabel.Text = "Yazılı soru";
            LastQuestion.Text = text;
            await AskAndSpeakAsync(text, frame, token);
        });
    }

    private async Task AskAndSpeakAsync(string question, byte[]? frame, CancellationToken token)
    {
        Status(frame is null ? "Yerel model yanıt hazırlıyor…" : "Yerel model görüntüyü inceliyor…");
        var answer = await MeasureAsync("Ollama", () => _advisor.AskAsync(question, frame, token));
        token.ThrowIfCancellationRequested();
        LastAnswer.Text = answer;
        if (frame is not null) ImageStatus.Text = $"Ollama görüntülü isteği yanıtladı ({frame.Length / 1024.0:F1} KB JPEG).";
        if (VoiceCheck.IsChecked == true)
        {
            using var wav = new TemporaryFile("tts", ".wav");
            try
            {
                Status("Piper Türkçe ses üretiyor…");
                await MeasureAsync("Piper", () => _speech.SynthesizeAsync(answer, wav.Path, token));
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
        ScreenCheck.IsEnabled = VoiceCheck.IsEnabled = !busy;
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
        await Dispatcher.Yield();
        _canClose = true;
        Close();
    }

    private void CheckButton_Click(object sender, RoutedEventArgs e) =>
        StartOperation(CheckDependenciesAsync, resetResults: false);

    private async Task CheckDependenciesAsync(CancellationToken token)
    {
        Status("Yerel Ollama kurulumu kontrol ediliyor…");
        await _advisor.CheckAsync(token);
        var missing = new List<string>();
        if (!_speech.IsWhisperAvailable) missing.Add("Whisper");
        if (!_speech.IsPiperAvailable) missing.Add("Piper");
        if (_hook is null) missing.Add("F8 kısayolu");
        Status(missing.Count == 0 ? "Ollama ve ses bileşenleri hazır." :
            $"Ollama hazır. Yazılı soru sorabilirsin. Eksik: {string.Join(", ", missing)}.");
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
