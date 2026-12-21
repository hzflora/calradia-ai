using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace CalradiaAI.Advisor.Providers;

/// <summary>
/// Abstraction for reading and managing the Gemini API key without storing plaintext secrets
/// in repository or user configuration files.
/// </summary>
public interface IGeminiApiKeyStore
{
    string? GetApiKey();
    bool HasApiKey();
    string GetKeySource();
    string GetKeySourceLabel();
    bool SaveApiKey(string apiKey);
    bool DeleteApiKey();
}

/// <summary>
/// Stores and retrieves the Gemini API key using the Windows Credential Manager
/// (target <c>CalradiaAI/GeminiApiKey</c>).
/// In developer builds, falls back to the <c>GEMINI_API_KEY</c> process environment variable;
/// in packaged Companion releases (<see cref="CreateForPackagedCompanion"/>), environment fallback
/// is disabled so the end-user release uses Windows Credential Manager exclusively.
/// Never logs, echoes, or writes plaintext API keys to disk.
/// </summary>
public sealed class WindowsCredentialApiKeyStore : IGeminiApiKeyStore
{
    public const string DefaultTargetName = "CalradiaAI/GeminiApiKey";
    public const string SourceCredentialManager = "CredentialManager";
    public const string SourceEnvironmentVariable = "EnvironmentVariable";
    public const string SourceNone = "None";

    public const string LabelCredentialManager = "Windows Credential Manager";
    public const string LabelEnvironmentVariable = "Developer environment variable";
    public const string LabelNone = "Not configured";

    private const uint CredTypeGeneric = 1;
    private const uint CredPersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;
    private const int MaxApiKeyLength = 512;

    public static WindowsCredentialApiKeyStore Default { get; } = new(allowEnvironmentFallback: true);

    public static WindowsCredentialApiKeyStore CreateForPackagedCompanion(string? targetName = null) =>
        new(targetName: targetName, envVarReader: null, allowEnvironmentFallback: false);

    private readonly string _targetName;
    private readonly Func<string?> _envVarReader;
    private readonly bool _allowEnvironmentFallback;

    public WindowsCredentialApiKeyStore(
        string? targetName = null,
        Func<string?>? envVarReader = null,
        bool allowEnvironmentFallback = true)
    {
        _targetName = string.IsNullOrWhiteSpace(targetName) ? DefaultTargetName : targetName.Trim();
        _envVarReader = envVarReader ?? (() => Environment.GetEnvironmentVariable(GeminiGenerateContentClient.ApiKeyEnvironmentVariable));
        _allowEnvironmentFallback = allowEnvironmentFallback;
    }

    public string TargetName => _targetName;
    public bool AllowEnvironmentFallback => _allowEnvironmentFallback;

    public string? GetApiKey()
    {
        var credKey = ReadFromCredentialManager();
        if (!string.IsNullOrWhiteSpace(credKey))
        {
            return credKey;
        }

        if (!_allowEnvironmentFallback)
        {
            return null;
        }

        var envKey = _envVarReader()?.Trim();
        return string.IsNullOrWhiteSpace(envKey) ? null : envKey;
    }

    public bool HasApiKey() => !string.IsNullOrWhiteSpace(GetApiKey());

    public string GetKeySource()
    {
        if (!string.IsNullOrWhiteSpace(ReadFromCredentialManager()))
        {
            return SourceCredentialManager;
        }

        if (_allowEnvironmentFallback && !string.IsNullOrWhiteSpace(_envVarReader()))
        {
            return SourceEnvironmentVariable;
        }

        return SourceNone;
    }

    public string GetKeySourceLabel() => ToSourceLabel(GetKeySource());

    public static string ToSourceLabel(string? source) => source switch
    {
        SourceCredentialManager => LabelCredentialManager,
        SourceEnvironmentVariable => LabelEnvironmentVariable,
        _ => LabelNone
    };

    public bool SaveApiKey(string apiKey)
    {
        var trimmed = apiKey?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed) || trimmed.Length > MaxApiKeyLength)
        {
            throw new ArgumentException("Geçerli bir Gemini API anahtarı girilmelidir.", nameof(apiKey));
        }

        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("Windows Kimlik Bilgisi Yöneticisi yalnızca Windows'ta desteklenir.");
        }

        var secretBytes = Encoding.Unicode.GetBytes(trimmed);
        var blobPtr = IntPtr.Zero;
        try
        {
            blobPtr = Marshal.AllocHGlobal(secretBytes.Length);
            Marshal.Copy(secretBytes, 0, blobPtr, secretBytes.Length);

            var credential = new NativeCredential
            {
                Flags = 0,
                Type = CredTypeGeneric,
                TargetName = _targetName,
                Comment = "CalradiaAI Gemini API Key",
                CredentialBlobSize = (uint)secretBytes.Length,
                CredentialBlob = blobPtr,
                Persist = CredPersistLocalMachine,
                AttributeCount = 0,
                Attributes = IntPtr.Zero,
                TargetAlias = null,
                UserName = "CalradiaAI"
            };

            return CredWriteW(ref credential, 0);
        }
        finally
        {
            Array.Clear(secretBytes, 0, secretBytes.Length);
            if (blobPtr != IntPtr.Zero)
            {
                ZeroMemory(blobPtr, secretBytes.Length);
                Marshal.FreeHGlobal(blobPtr);
            }
        }
    }

    public bool DeleteApiKey()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (CredDeleteW(_targetName, CredTypeGeneric, 0))
        {
            return true;
        }

        var err = Marshal.GetLastWin32Error();
        return err == ErrorNotFound;
    }

    private string? ReadFromCredentialManager()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        if (!CredReadW(_targetName, CredTypeGeneric, 0, out var credPtr) || credPtr == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var cred = Marshal.PtrToStructure<NativeCredential>(credPtr);
            if (cred.CredentialBlob == IntPtr.Zero || cred.CredentialBlobSize == 0 || cred.CredentialBlobSize > MaxApiKeyLength * 4)
            {
                return null;
            }

            var bytes = new byte[cred.CredentialBlobSize];
            try
            {
                Marshal.Copy(cred.CredentialBlob, bytes, 0, bytes.Length);
                var decoded = Encoding.Unicode.GetString(bytes).Trim();
                return string.IsNullOrWhiteSpace(decoded) ? null : decoded;
            }
            finally
            {
                Array.Clear(bytes, 0, bytes.Length);
            }
        }
        finally
        {
            CredFree(credPtr);
        }
    }

    private static void ZeroMemory(IntPtr ptr, int length)
    {
        for (var i = 0; i < length; i++)
        {
            Marshal.WriteByte(ptr, i, 0);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NativeCredential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredReadW(
        string target,
        uint type,
        uint reservedFlag,
        out IntPtr credentialPtr);

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWriteW(
        ref NativeCredential userCredential,
        uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDeleteW(
        string target,
        uint type,
        uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredFree", SetLastError = false)]
    private static extern void CredFree(IntPtr buffer);
}
