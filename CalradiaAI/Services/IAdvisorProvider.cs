using CalradiaAI.Advisor.Models;

namespace CalradiaAI.Services;

/// <summary>
/// Provider abstraction for the CalradiaAI WPF advisor layer.
/// Allows swapping the active LLM backend (currently Google Gemini Helium;
/// a future local Ollama provider can be reintroduced behind this contract)
/// without changing WPF orchestration, context building, or speech pipelines.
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
