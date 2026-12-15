using CalradiaAI.Intelligence.Models;

namespace CalradiaAI.Intelligence.Analysis;

/// <summary>
/// Pure, deterministic army-composition analyzer operating strictly on in-memory
/// static troop definitions and caller-supplied roster entries.
/// Performs no network, file, Bannerlord runtime, or LLM calls.
/// </summary>
public interface IArmyCompositionAnalyzer
{
    /// <summary>
    /// Analyzes the specified <paramref name="request"/> without mutating caller inputs.
    /// </summary>
    ArmyCompositionReport Analyze(ArmyAnalysisRequest request);

    /// <summary>
    /// Convenience overload wrapping <paramref name="entries"/> in an <see cref="ArmyAnalysisRequest"/>.
    /// </summary>
    ArmyCompositionReport Analyze(
        IReadOnlyList<PartyRosterEntry>? entries,
        ArmyCompositionProfile? profile = null,
        string languageCode = "tr");
}
