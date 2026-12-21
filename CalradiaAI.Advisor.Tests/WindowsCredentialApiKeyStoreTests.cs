using CalradiaAI.Advisor.Providers;

internal static class WindowsCredentialApiKeyStoreTests
{
    public static IEnumerable<(string Name, Action Run)> GetTests()
    {
        yield return ("v0.5.1.0 WindowsCredentialApiKeyStore: Win32 CredWrite/CredRead/CredDelete döngüsü, ortam değişkeni yedeği ve geçersiz anahtar reddi", CheckCredentialManagerRoundTripAndFallback);
    }

    private static void CheckCredentialManagerRoundTripAndFallback()
    {
        var isolatedTarget = "CalradiaAI/TestGeminiApiKey_" + Guid.NewGuid().ToString("N");
        string? fakeEnv = null;
        var store = new WindowsCredentialApiKeyStore(isolatedTarget, () => fakeEnv);

        try
        {
            Require(!store.HasApiKey(), "Isolated target should start without a key.");
            Require(store.GetApiKey() is null, "Isolated target GetApiKey should be null.");
            Require(store.GetKeySource() == WindowsCredentialApiKeyStore.SourceNone, "Initial source must be None.");

            // Env fallback works in developer mode when Credential Manager has no entry.
            fakeEnv = "test-env-fallback-value";
            Require(store.HasApiKey(), "Env fallback should report HasApiKey=true in dev mode.");
            Require(store.GetApiKey() == fakeEnv, "Env fallback value mismatch.");
            Require(store.GetKeySource() == WindowsCredentialApiKeyStore.SourceEnvironmentVariable, "Source should be EnvironmentVariable.");
            Require(store.GetKeySourceLabel() == WindowsCredentialApiKeyStore.LabelEnvironmentVariable, "Label should be Developer environment variable.");

            // Packaged release mode (allowEnvironmentFallback: false) MUST ignore env var completely!
            var packagedStore = new WindowsCredentialApiKeyStore(isolatedTarget, () => fakeEnv, allowEnvironmentFallback: false);
            Require(!packagedStore.HasApiKey(), "Packaged store must ignore GEMINI_API_KEY env var when Credential Manager is empty.");
            Require(packagedStore.GetApiKey() is null, "Packaged store GetApiKey must be null when Credential Manager is empty.");
            Require(packagedStore.GetKeySource() == WindowsCredentialApiKeyStore.SourceNone, "Packaged store source must be None.");
            Require(packagedStore.GetKeySourceLabel() == WindowsCredentialApiKeyStore.LabelNone, "Packaged store label must be Not configured.");

            // Save to real Windows Credential Manager (isolated test target).
            var savedKey1 = "test-cred-manager-value-1";
            Require(packagedStore.SaveApiKey(savedKey1), "SaveApiKey should return true on Windows.");
            Require(packagedStore.GetApiKey() == savedKey1, "Packaged store must read saved Credential Manager key.");
            Require(packagedStore.GetKeySource() == WindowsCredentialApiKeyStore.SourceCredentialManager, "Source must be CredentialManager.");
            Require(packagedStore.GetKeySourceLabel() == WindowsCredentialApiKeyStore.LabelCredentialManager, "Label must be Windows Credential Manager.");
            Require(store.GetApiKey() == savedKey1, "Credential Manager must also take precedence over env var in dev mode.");

            // Replace key.
            var savedKey2 = "test-cred-manager-value-2";
            Require(store.SaveApiKey("  " + savedKey2 + "  "), "Replacing key should trim and succeed.");
            Require(packagedStore.GetApiKey() == savedKey2, "Replaced key value mismatch.");

            // Reject empty / blank keys.
            var threw = false;
            try { store.SaveApiKey("   "); }
            catch (ArgumentException) { threw = true; }
            Require(threw, "Blank API key must throw ArgumentException.");

            // Delete removes from Credential Manager: packaged store becomes unconfigured (no env fallback!), while dev store resumes env fallback.
            Require(packagedStore.DeleteApiKey(), "DeleteApiKey should return true.");
            Require(!packagedStore.HasApiKey(), "Packaged store must become unconfigured after delete even when env var exists.");
            Require(packagedStore.GetKeySource() == WindowsCredentialApiKeyStore.SourceNone, "Packaged store source must be None after delete.");
            Require(packagedStore.GetKeySourceLabel() == WindowsCredentialApiKeyStore.LabelNone, "Packaged store label must be Not configured after delete.");
            Require(store.GetKeySource() == WindowsCredentialApiKeyStore.SourceEnvironmentVariable, "After delete, dev store env fallback should resume.");

            // Clear env -> back to None.
            fakeEnv = null;
            Require(!store.HasApiKey(), "After clearing both, HasApiKey must be false.");
            Require(store.GetKeySource() == WindowsCredentialApiKeyStore.SourceNone, "After clearing both, source must be None.");

            // Idempotent delete when already absent.
            Require(store.DeleteApiKey(), "Deleting non-existent credential should be idempotent and return true.");
        }
        finally
        {
            store.DeleteApiKey();
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
