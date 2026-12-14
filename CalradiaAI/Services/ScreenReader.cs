using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace CalradiaAI.Services;

internal readonly record struct WindowSnapshot(IntPtr Handle, uint ProcessId, string ClassName, string Title)
{
    public string Describe()
    {
        var processName = "okunamadı";
        if (ProcessId != 0)
        {
            try
            {
                using var process = Process.GetProcessById((int)ProcessId);
                processName = process.ProcessName;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception) { }
        }
        return $"GetForegroundWindow=0x{Handle.ToInt64():X} | PID={ProcessId} | Süreç={processName} | Sınıf={ClassName} | Başlık={Title}";
    }
}

internal sealed record CapturedFrame(WindowSnapshot Window, int Width, int Height, byte[] Jpeg)
{
    public string Details => $"HWND 0x{Window.Handle.ToInt64():X} · PID {Window.ProcessId} · {Width}×{Height} · {Jpeg.Length:N0} JPEG bayt";
}

internal static class ScreenReader
{
    private static readonly SemaphoreSlim CaptureSlot = new(1);
    private const uint ClientOnly = 1, RenderFullContent = 2;

    internal static WindowSnapshot ReadForeground()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return new(hwnd, 0, "", "");
        var title = new StringBuilder(512);
        var windowClass = new StringBuilder(256);
        var pid = OwnerOf(hwnd);
        GetClassName(hwnd, windowClass, windowClass.Capacity);
        GetWindowText(hwnd, title, title.Capacity);
        return new(hwnd, pid, windowClass.ToString(), title.ToString());
    }

    public static async Task<CapturedFrame> CaptureJpegAsync(WindowSnapshot window, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!CaptureSlot.Wait(0))
            throw new InvalidOperationException("Önceki PrintWindow çağrısı henüz dönmedi.");

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        var captureToken = deadline.Token;
        var capture = Task.Run(() =>
        {
            try { return CaptureJpeg(window, captureToken); }
            finally { CaptureSlot.Release(); }
        });
        try { return await capture.WaitAsync(captureToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new TimeoutException("PrintWindow 3 saniye içinde görüntü döndürmedi.");
        }
        finally
        {
            // A native PrintWindow already in progress can return after cancellation.
            _ = capture.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private static CapturedFrame CaptureJpeg(WindowSnapshot window, CancellationToken token)
    {
        if (window.Handle == IntPtr.Zero || window.ProcessId == 0)
            throw new InvalidOperationException("Tuşa basıldığında Windows ön planda bir pencere bildirmedi.");
        if (!IsGameWindowClass(window.ClassName))
            throw new InvalidOperationException($"Tuşa basıldığında Bannerlord oyun penceresi önde değildi (HWND 0x{window.Handle.ToInt64():X}, PID {window.ProcessId}, pencere sınıfı: {window.ClassName}).");

        ValidateGameProcess(window);
        if (!GetClientRect(window.Handle, out var rect) || rect.Right <= 0 || rect.Bottom <= 0)
            throw new InvalidOperationException("Oyun penceresinin istemci alanı okunamadı.");

        using var source = new Bitmap(rect.Right, rect.Bottom);
        using (var graphics = Graphics.FromImage(source))
        {
            var dc = graphics.GetHdc();
            try
            {
                token.ThrowIfCancellationRequested();
                if (GetForegroundWindow() != window.Handle || OwnerOf(window.Handle) != window.ProcessId || IsIconic(window.Handle))
                    throw new InvalidOperationException("PrintWindow başlamadan oyun penceresi önden ayrıldı, kapandı veya küçültüldü.");
                if (!PrintWindow(window.Handle, dc, ClientOnly | RenderFullContent))
                    throw new InvalidOperationException("PrintWindow oyun penceresinden görüntü alamadı. Kenarlıksız pencere modunu kontrol et.");
            }
            finally { graphics.ReleaseHdc(dc); }
        }

        token.ThrowIfCancellationRequested();
        if (OwnerOf(window.Handle) != window.ProcessId)
            throw new InvalidOperationException("Yakalama sırasında oyun penceresinin sahibi değişti.");
        if (!HasVisiblePixels(source))
            throw new InvalidOperationException("PrintWindow siyah veya boş bir kare döndürdü.");

        int width = Math.Min(source.Width, 1280);
        int height = Math.Max(1, (int)Math.Round(source.Height * width / (double)source.Width));
        using var scaled = new Bitmap(source, width, height);
        using var stream = new MemoryStream();
        scaled.Save(stream, ImageFormat.Jpeg);
        token.ThrowIfCancellationRequested();
        return new(window, width, height, stream.ToArray());
    }

    private static void ValidateGameProcess(WindowSnapshot window)
    {
        try
        {
            using var process = Process.GetProcessById((int)window.ProcessId);
            var executable = process.MainModule?.FileName;
            if (!process.Modules.Cast<ProcessModule>().Any(module => IsGameEngine(executable, module.FileName)))
                throw new InvalidOperationException($"PID {window.ProcessId} ({process.ProcessName}) Bannerlord oyun motorunu yüklememiş.");
        }
        catch (ArgumentException ex)
        {
            throw new InvalidOperationException($"Oyun işlemi kapandı (PID {window.ProcessId}).", ex);
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException($"PID {window.ProcessId} için oyun motoru doğrulanamadı. Windows hatası {ex.NativeErrorCode}: {ex.Message}", ex);
        }
    }

    // Observed on the live client. The launcher executable can also host the game.
    internal static bool IsGameWindowClass(string windowClass) => windowClass == "TWApplication";

    internal static bool IsGameEngine(string? executable, string module) =>
        !string.IsNullOrEmpty(executable) &&
        string.Equals(Path.GetFileName(module), "TaleWorlds.Native.dll", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Path.GetDirectoryName(executable), Path.GetDirectoryName(module), StringComparison.OrdinalIgnoreCase);

    private static bool HasVisiblePixels(Bitmap source)
    {
        for (int y = 0; y < source.Height; y += Math.Max(1, source.Height / 32))
        for (int x = 0; x < source.Width; x += Math.Max(1, source.Width / 32))
        {
            var pixel = source.GetPixel(x, y);
            if (pixel.R > 4 || pixel.G > 4 || pixel.B > 4) return true;
        }
        return false;
    }

    private static uint OwnerOf(IntPtr window)
    {
        GetWindowThreadProcessId(window, out var pid);
        return pid;
    }

    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr window, out WindowRect rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder className, int maxCount);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr window, StringBuilder title, int maxCount);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect { public int Left, Top, Right, Bottom; }
}