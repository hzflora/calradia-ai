using CalradiaAI.GameData.Models;

namespace CalradiaAI.GameData.Pipeline;

public sealed record ExtractionOptions(
    string GameDirectory = GameDataSchema.DefaultGameDirectory,
    string? OutputDirectoryOverride = null,
    bool WriteOutput = true,
    bool IncludeCustomBattle = false,
    bool AllowUnsupportedGameVersion = false,
    string ExpectedGameVersion = GameDataSchema.SupportedGameVersion,
    DateTimeOffset? GeneratedAtUtcOverride = null);
