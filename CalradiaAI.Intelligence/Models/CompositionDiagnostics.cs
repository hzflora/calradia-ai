namespace CalradiaAI.Intelligence.Models;

public enum AnalysisDiagnosticSeverity
{
    Info = 0,
    Warning = 1,
    Error = 2
}

/// <summary>
/// Validation error detected in caller-supplied roster input.
/// </summary>
public sealed record InputValidationError(
    string Code,
    string Message,
    int? EntryIndex = null,
    string? TroopStringId = null);

/// <summary>
/// Objective data-quality observation about resolved or unresolved roster entries
/// (such as unknown StringIds, missing tiers, unknown combat roles, or non-combat members).
/// </summary>
public sealed record DataQualityDiagnostic(
    AnalysisDiagnosticSeverity Severity,
    string Code,
    string Message,
    int AffectedCount,
    string? TroopStringId = null);

/// <summary>
/// Deterministic rule evaluation diagnostic emitted when an optional
/// <see cref="ArmyCompositionProfile"/> threshold is triggered.
/// </summary>
public sealed record ProfileDiagnostic(
    string RuleId,
    AnalysisDiagnosticSeverity Severity,
    decimal? ActualValue,
    decimal ThresholdValue,
    int RelevantCount,
    int Denominator,
    string Message);
