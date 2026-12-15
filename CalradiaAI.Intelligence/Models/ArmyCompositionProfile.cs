namespace CalradiaAI.Intelligence.Models;

/// <summary>
/// Optional, caller-configured diagnostic thresholds for army composition analysis.
/// Null thresholds disable their corresponding rules; no universal ideal Bannerlord
/// army composition is hardcoded.
/// </summary>
public sealed record ArmyCompositionProfile(
    string ProfileName,
    decimal? MinInfantryPercentage = null,
    decimal? MinArcherPercentage = null,
    decimal? MinCrossbowmanPercentage = null,
    decimal? MinRangedPercentage = null,
    decimal? MinMountedPercentage = null,
    decimal? MaxUnknownRolePercentage = null,
    decimal? MinAverageCombatTier = null,
    int MinCombatTroopsForEvaluation = 1)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(ProfileName))
        {
            throw new ArgumentException("ProfileName cannot be null or whitespace.", nameof(ProfileName));
        }

        if (MinCombatTroopsForEvaluation < 1)
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinCombatTroopsForEvaluation),
                "MinCombatTroopsForEvaluation must be at least 1.");
        }

        ValidatePercentage(MinInfantryPercentage, nameof(MinInfantryPercentage));
        ValidatePercentage(MinArcherPercentage, nameof(MinArcherPercentage));
        ValidatePercentage(MinCrossbowmanPercentage, nameof(MinCrossbowmanPercentage));
        ValidatePercentage(MinRangedPercentage, nameof(MinRangedPercentage));
        ValidatePercentage(MinMountedPercentage, nameof(MinMountedPercentage));
        ValidatePercentage(MaxUnknownRolePercentage, nameof(MaxUnknownRolePercentage));

        if (MinAverageCombatTier.HasValue && (MinAverageCombatTier.Value < 0m || MinAverageCombatTier.Value > 6m))
        {
            throw new ArgumentOutOfRangeException(
                nameof(MinAverageCombatTier),
                "MinAverageCombatTier must be between 0 and 6.");
        }
    }

    private static void ValidatePercentage(decimal? value, string paramName)
    {
        if (value.HasValue && (value.Value < 0m || value.Value > 100m))
        {
            throw new ArgumentOutOfRangeException(paramName, $"{paramName} must be between 0 and 100.");
        }
    }
}
