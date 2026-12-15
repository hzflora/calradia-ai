using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Pipeline;

public sealed record ExtractionResult(
    bool Succeeded,
    GameDataDataset? Dataset,
    string? OutputFilePath,
    IReadOnlyList<DataDiagnostic> Diagnostics)
{
    public IEnumerable<DataDiagnostic> Errors =>
        Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error);

    public IEnumerable<DataDiagnostic> Warnings =>
        Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Warning);
}
