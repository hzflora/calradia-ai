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

            // Env fallback works when Credential Manager has no entry.
            fakeEnv = "AIzaSy-test-env-fallback-key";
            Require(store.HasApiKey(), "Env fallback should report HasApiKey=true.");
            Require(store.GetApiKey() == fakeEnv, "Env fallback value mismatch.");
            Require(store.GetKeySource() == WindowsCredentialApiKeyStore.SourceEnvironmentVariable, "Source should be EnvironmentVariable.");

            // Save to real Windows Credential Manager (isolated test target).
            var savedKey1 = "AIzaSy-test-cred-manager-key-1";
            Require(store.SaveApiKey(savedKey1), "SaveApiKey should return true on Windows.");
            Require(store.GetApiKey() == savedKey1, "Credential Manager must take precedence over env var.");
            Require(store.GetKeySource() == WindowsCredentialApiKeyStore.SourceCredentialManager, "Source must be CredentialManager.");

            // Replace key.
            var savedKey2 = "AIzaSy-test-cred-manager-key-2";
            Require(store.SaveApiKey("  " + savedKey2 + "  "), "Replacing key should trim and succeed.");
            Require(store.GetApiKey() == savedKey2, "Replaced key value mismatch.");

            // Reject empty / blank keys.
            var threw = false;
            try { store.SaveApiKey("   "); }
            catch (ArgumentException) { threw = true; }
            Require(threw, "Blank API key must throw ArgumentException.");

            // Delete removes from Credential Manager and falls back to env var.
            Require(store.DeleteApiKey(), "DeleteApiKey should return true.");
            Require(store.GetKeySource() == WindowsCredentialApiKeyStore.SourceEnvironmentVariable, "After delete, env fallback should resume.");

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
