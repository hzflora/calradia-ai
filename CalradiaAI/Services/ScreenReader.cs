using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;

namespace CalradiaAI.Services;

internal static class ScreenReader
{
    private static readonly SemaphoreSlim CaptureSlot = new(1);
    private const uint ClientOnly = 1, RenderFullContent = 2;

    [DllImport("user32.dll")]
    internal static extern IntPtr GetForegroundWindow();

    public static async Task<byte[]> CaptureJpegAsync(IntPtr window, CancellationToken token)
    {
        if (!CaptureSlot.Wait(0))
            throw new InvalidOperationException("Önceki görüntü yakalama henüz tamamlanmadı.");
        var capture = Task.Run(() =>
        {
            try { return CaptureJpeg(window); }
            finally { CaptureSlot.Release(); }
        });
        try { return await capture.WaitAsync(TimeSpan.FromSeconds(3), token).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            throw new TimeoutException("Bannerlord görüntüsü 3 saniye içinde alınamadı.");
        }
        finally
        {
            // PrintWindow is synchronous. A detached capture may finish after timeout or cancellation.
            _ = capture.ContinueWith(task => { _ = task.Exception; }, CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private static byte[] CaptureJpeg(IntPtr window)
    {
        RequireForeground(window);
        GetWindowThreadProcessId(window, out var processId);
        using var process = Process.GetProcessById((int)processId);
        if (!IsGameProcess(process.ProcessName))
            throw new InvalidOperationException("Görüntü eklemek için Bannerlord ön planda olmalı.");
        if (!GetClientRect(window, out var rect) || rect.Right <= 0 || rect.Bottom <= 0)
            throw new InvalidOperationException("Bannerlord penceresinin boyutu okunamadı.");

        using var source = new Bitmap(rect.Right, rect.Bottom);
        using (var graphics = Graphics.FromImage(source))
        {
            RequireForeground(window);
            var dc = graphics.GetHdc();
            try
            {
                if (!PrintWindow(window, dc, ClientOnly | RenderFullContent))
                    throw new InvalidOperationException("Bannerlord görüntüsü alınamadı. Kenarlıksız pencere modunu dene.");
            }
            finally { graphics.ReleaseHdc(dc); }
            RequireForeground(window);
        }

        // A blank render can appear in exclusive fullscreen or with some drivers.
        bool hasColor = false;
        for (int y = 0; y < source.Height && !hasColor; y += Math.Max(1, source.Height / 32))
        for (int x = 0; x < source.Width && !hasColor; x += Math.Max(1, source.Width / 32))
        {
            var pixel = source.GetPixel(x, y);
            hasColor = pixel.R > 4 || pixel.G > 4 || pixel.B > 4;
        }
        if (!hasColor)
            throw new InvalidOperationException("Bannerlord görüntüsü boş. Kenarlıksız pencere modunu dene.");

        int width = Math.Min(source.Width, 1280);
        int height = Math.Max(1, (int)Math.Round(source.Height * width / (double)source.Width));
        using var scaled = new Bitmap(source, width, height);
        using var stream = new MemoryStream();
        scaled.Save(stream, ImageFormat.Jpeg);
        RequireForeground(window);
        return stream.ToArray();
    }

    internal static bool IsGameProcess(string name) =>
        string.Equals(name, "Bannerlord.Native", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(name, "Bannerlord", StringComparison.OrdinalIgnoreCase);

    private static void RequireForeground(IntPtr window)
    {
        if (window == IntPtr.Zero || GetForegroundWindow() != window || IsIconic(window))
            throw new InvalidOperationException("Ön plandaki pencere değişti. Bannerlord'u öne alıp tekrar dene.");
    }

    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr window, out WindowRect rect);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowRect { public int Left, Top, Right, Bottom; }
}
