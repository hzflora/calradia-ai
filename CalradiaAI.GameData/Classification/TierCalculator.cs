namespace CalradiaAI.GameData.Classification;

public static class TierCalculator
{
    public const int MinTier = 0;
    public const int MaxCharacterTier = 6;

    /// <summary>
    /// Computes the verified Bannerlord v1.4.8.119303 base tier from DefaultCharacterStatsModel.GetTier:
    /// Heroes always return 0; non-heroes return Clamp(Ceiling((level - 5) / 5), 0, 6).
    /// Returns null for non-heroes whose Level is absent in XML.
    /// </summary>
    public static int? CalculateDerivedBaseTier(int? level, bool isHero)
    {
        if (isHero)
        {
            return 0;
        }

        if (!level.HasValue)
        {
            return null;
        }

        var raw = (int)Math.Ceiling((level.Value - 5.0d) / 5.0d);
        return Math.Clamp(raw, MinTier, MaxCharacterTier);
    }
}
