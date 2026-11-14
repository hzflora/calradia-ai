using System.IO;

namespace CalradiaAI.Services;

internal sealed class TemporaryFile(string kind, string extension) : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
        $"calradia-{kind}-{Guid.NewGuid():N}{extension}");

    public void Dispose()
    {
        try { File.Delete(Path); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
