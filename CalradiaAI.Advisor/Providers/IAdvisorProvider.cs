using CalradiaAI.Advisor.Models;

namespace CalradiaAI.Advisor.Providers;

/// <summary>
/// Provider abstraction for CalradiaAI's advisor layer.
/// Shared across the WPF desktop assistant and the local companion backend serving
/// Bannerlord's native in-game Gauntlet UI, allowing a future local Ollama provider
/// to be reintroduced behind this contract without changing callers.
/// </summary>
public interface IAdvisorProvider
{
    string ProviderDisplayName { get; }

    string ModelName { get; }

    /// <summary>
    /// Validates local provider configuration without consuming remote API quota.
    /// </summary>
    Task CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends a grounded or generic question with an optional JPEG screenshot
    /// and optional validated campaign context envelope.
    /// </summary>
    Task<string> AskAsync(
        string question,
        byte[]? screenshot,
        AdvisorContextEnvelope? context,
        CancellationToken cancellationToken = default);

    void ClearHistory();
}
