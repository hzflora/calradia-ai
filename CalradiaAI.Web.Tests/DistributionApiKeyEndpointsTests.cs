using System.Net;
using System.Text;
using System.Text.Json;
using CalradiaAI.Advisor.Models;
using CalradiaAI.Advisor.Providers;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;

internal static class DistributionApiKeyEndpointsTests
{
    public static async Task RunAllAsync(string webContentRoot)
    {
        const string secretKey = "unit-test-valid-secret-do-not-echo";
        const string invalidSecretKey = "unit-test-invalid-secret-do-not-echo";
        var fakeStore = new InMemoryApiKeyStore();
        var fakeProvider = new FakeCheckProvider(() => fakeStore.GetApiKey(), validKey: secretKey);

        var app = WebDashboardApp.Create(
            args: Array.Empty<string>(),
            portOverride: 0,
            contentRootOverride: webContentRoot,
            advisorProviderOverride: fakeProvider,
            apiKeyStoreOverride: fakeStore);

        await app.StartAsync();
        try
        {
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            using var http = new HttpClient { BaseAddress = new Uri(address) };

            // 1. Initially unconfigured.
            var healthJson1 = await http.GetStringAsync("/api/health");
            using (var h1 = JsonDocument.Parse(healthJson1))
            {
                Require(h1.RootElement.GetProperty("version").GetString() == "0.5.1.1", "Health version must be 0.5.1.1.");
                Require(!h1.RootElement.GetProperty("apiKeyConfigured").GetBoolean(), "Initial apiKeyConfigured must be false.");
                Require(h1.RootElement.GetProperty("apiKeySource").GetString() == "None", "Initial apiKeySource must be None.");
                Require(h1.RootElement.GetProperty("apiKeySourceLabel").GetString() == "Not configured", "Initial apiKeySourceLabel must be Not configured.");
            }

            // 2. Non-local Origin blocked on POST /api/advisor/api-key.
            using (var badOriginReq = new HttpRequestMessage(HttpMethod.Post, "/api/advisor/api-key"))
            {
                badOriginReq.Headers.Add("Origin", "https://evil.example");
                badOriginReq.Content = new StringContent("{\"apiKey\":\"test\"}", Encoding.UTF8, "application/json");
                using var badOriginResp = await http.SendAsync(badOriginReq);
                Require(badOriginResp.StatusCode == HttpStatusCode.Forbidden, "Cross-origin API key POST must be 403.");
            }

            // 3. Save API key via loopback POST — response must NEVER echo secret.
            using (var saveResp = await http.PostAsync(
                       "/api/advisor/api-key",
                       new StringContent($"{{\"apiKey\":\"{secretKey}\"}}", Encoding.UTF8, "application/json")))
            {
                Require(saveResp.StatusCode == HttpStatusCode.OK, "POST /api/advisor/api-key must return 200.");
                var body = await saveResp.Content.ReadAsStringAsync();
                Require(!body.Contains(secretKey, StringComparison.Ordinal), "Save response must NEVER echo the API key.");
                using var doc = JsonDocument.Parse(body);
                Require(doc.RootElement.GetProperty("saved").GetBoolean(), "saved must be true.");
                Require(doc.RootElement.GetProperty("apiKeyConfigured").GetBoolean(), "apiKeyConfigured must be true.");
                Require(doc.RootElement.GetProperty("apiKeySource").GetString() == "CredentialManager", "apiKeySource must be CredentialManager.");
                Require(doc.RootElement.GetProperty("apiKeySourceLabel").GetString() == "Windows Credential Manager", "apiKeySourceLabel must be Windows Credential Manager.");
            }

            // 4. Health & Advisor Status immediately reflect configured state without restart, never leaking secret.
            var healthJson2 = await http.GetStringAsync("/api/health");
            Require(!healthJson2.Contains(secretKey, StringComparison.Ordinal), "/api/health must NEVER echo API key.");
            using (var h2 = JsonDocument.Parse(healthJson2))
            {
                Require(h2.RootElement.GetProperty("apiKeyConfigured").GetBoolean(), "Health apiKeyConfigured must be true after save.");
            }

            var statusJson = await http.GetStringAsync("/api/advisor/status");
            Require(!statusJson.Contains(secretKey, StringComparison.Ordinal), "/api/advisor/status must NEVER echo API key.");
            using (var sDoc = JsonDocument.Parse(statusJson))
            {
                Require(sDoc.RootElement.GetProperty("isReady").GetBoolean(), "Advisor must be ready immediately after saving key.");
                Require(sDoc.RootElement.GetProperty("apiKeyConfigured").GetBoolean(), "Status apiKeyConfigured must be true.");
            }

            // 5. Explicit user-triggered Test endpoint succeeds offline with fake provider & never leaks secret.
            using (var testResp = await http.PostAsync("/api/advisor/api-key/test", new StringContent("{}", Encoding.UTF8, "application/json")))
            {
                Require(testResp.StatusCode == HttpStatusCode.OK, "POST /api/advisor/api-key/test must return 200.");
                var testBody = await testResp.Content.ReadAsStringAsync();
                Require(!testBody.Contains(secretKey, StringComparison.Ordinal), "Test response must NEVER echo API key.");
                using var tDoc = JsonDocument.Parse(testBody);
                Require(tDoc.RootElement.GetProperty("succeeded").GetBoolean(), "Test endpoint must report succeeded=true.");
            }

            // 5b. Replacing with an invalid key causes test to fail immediately without silent fallback or secret leak.
            using (var badSaveResp = await http.PostAsync(
                       "/api/advisor/api-key",
                       new StringContent($"{{\"apiKey\":\"{invalidSecretKey}\"}}", Encoding.UTF8, "application/json")))
            {
                Require(badSaveResp.StatusCode == HttpStatusCode.OK, "Saving replacement key must return 200.");
            }

            using (var badTestResp = await http.PostAsync("/api/advisor/api-key/test", new StringContent("{}", Encoding.UTF8, "application/json")))
            {
                Require(badTestResp.StatusCode == HttpStatusCode.OK, "Test endpoint must return 200 JSON payload.");
                var badTestBody = await badTestResp.Content.ReadAsStringAsync();
                Require(!badTestBody.Contains(invalidSecretKey, StringComparison.Ordinal), "Failed test response must NEVER echo invalid key.");
                using var btDoc = JsonDocument.Parse(badTestBody);
                Require(!btDoc.RootElement.GetProperty("succeeded").GetBoolean(), "Invalid key test must fail.");
            }

            // 6. Delete API key removes it immediately and returns to unconfigured state.
            using (var delResp = await http.DeleteAsync("/api/advisor/api-key"))
            {
                Require(delResp.StatusCode == HttpStatusCode.OK, "DELETE /api/advisor/api-key must return 200.");
                var delBody = await delResp.Content.ReadAsStringAsync();
                Require(!delBody.Contains(secretKey, StringComparison.Ordinal) && !delBody.Contains(invalidSecretKey, StringComparison.Ordinal),
                    "Delete response must NEVER echo API key.");
                using var dDoc = JsonDocument.Parse(delBody);
                Require(dDoc.RootElement.GetProperty("deleted").GetBoolean(), "deleted must be true.");
                Require(!dDoc.RootElement.GetProperty("apiKeyConfigured").GetBoolean(), "apiKeyConfigured must be false after delete.");
                Require(dDoc.RootElement.GetProperty("apiKeySourceLabel").GetString() == "Not configured", "Label must be Not configured after delete.");
            }
        }
        finally
        {
            await app.StopAsync();
            await app.DisposeAsync();
        }
    }

    private sealed class InMemoryApiKeyStore : IGeminiApiKeyStore
    {
        private string? _key;
        public string? GetApiKey() => _key;
        public bool HasApiKey() => !string.IsNullOrWhiteSpace(_key);
        public string GetKeySource() => HasApiKey() ? WindowsCredentialApiKeyStore.SourceCredentialManager : WindowsCredentialApiKeyStore.SourceNone;
        public string GetKeySourceLabel() => WindowsCredentialApiKeyStore.ToSourceLabel(GetKeySource());
        public bool SaveApiKey(string apiKey) { _key = apiKey.Trim(); return true; }
        public bool DeleteApiKey() { _key = null; return true; }
    }

    private sealed class FakeCheckProvider : IAdvisorProvider
    {
        private readonly Func<string?> _keyReader;
        private readonly string _validKey;
        public FakeCheckProvider(Func<string?> keyReader, string validKey)
        {
            _keyReader = keyReader;
            _validKey = validKey;
        }
        public string ProviderDisplayName => "FakeTestAdvisor";
        public string ModelName => "fake-model";
        public Task CheckAsync(CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(_keyReader()))
                throw new InvalidOperationException("API anahtarı eksik.");
            return Task.CompletedTask;
        }
        public Task<string> AskAsync(
            string question,
            byte[]? screenshot,
            AdvisorContextEnvelope? context,
            CancellationToken cancellationToken = default)
        {
            var key = _keyReader();
            if (string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("API anahtarı eksik.");
            if (!string.Equals(key, _validKey, StringComparison.Ordinal))
                throw new InvalidOperationException("Geçersiz Gemini API anahtarı (HTTP 400).");
            return Task.FromResult("Tamam");
        }
        public void ClearHistory() { }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
