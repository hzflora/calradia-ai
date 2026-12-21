using System.Globalization;
using System.Text;

namespace CalradiaAI.Speech;

/// <summary>
/// Supplies a bounded, domain-specific initial vocabulary prompt for local Whisper transcription.
/// Kept completely independent of GameData, Bannerlord assemblies, and Web layers; higher layers
/// may optionally inject a small curated list of dynamic domain terms at composition time.
/// </summary>
public interface ISpeechVocabularyProvider
{
    string BuildInitialPrompt(int maxLength = SpeechServices.MaxWhisperPromptLength);
}

/// <summary>
/// Bounded Turkish Mount &amp; Blade II: Bannerlord vocabulary prompt builder.
/// Prioritizes faction/culture names first, core Turkish military/troop/settlement terms second,
/// and an optional small selection of curated dynamic terms (e.g., from GameData or live campaign)
/// last—strictly capped to avoid degrading Whisper decoding with huge catalogs.
/// </summary>
public sealed class BannerlordTurkishVocabularyProvider : ISpeechVocabularyProvider
{
    public const int MaxCuratedDynamicTerms = 12;

    private static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    public static readonly IReadOnlyList<string> CoreFactionAndCultureTerms =
    [
        "Bannerlord",
        "Kalradya",
        "Vlandiya",
        "Batanya",
        "Sturgiya",
        "Kuzait",
        "Aseray",
        "İmparatorluk"
    ];

    public static readonly IReadOnlyList<string> CoreMilitaryAndTroopTerms =
    [
        "birlik",
        "asker",
        "eşkıya",
        "haydut",
        "öncü",
        "Vlandiya Öncüsü",
        "Dağ Haydutları",
        "piyade",
        "süvari",
        "okçu",
        "mızraklı",
        "arbaletçi",
        "birlik ağacı",
        "yükseltme",
        "esir",
        "savaş",
        "kalkan duvarı",
        "formasyon",
        "garnizon",
        "milis",
        "kuşatma",
        "şehir",
        "kale",
        "Lageta",
        "Poros"
    ];

    public static BannerlordTurkishVocabularyProvider Default { get; } = new();

    private readonly IReadOnlyList<string> _dynamicTerms;
    private readonly Func<IEnumerable<string>>? _dynamicTermsFactory;

    public BannerlordTurkishVocabularyProvider(
        IEnumerable<string>? dynamicDomainTerms = null,
        Func<IEnumerable<string>>? dynamicTermsFactory = null)
    {
        _dynamicTerms = NormalizeDynamicTerms(dynamicDomainTerms);
        _dynamicTermsFactory = dynamicTermsFactory;
    }

    public string BuildInitialPrompt(int maxLength = SpeechServices.MaxWhisperPromptLength)
    {
        var boundedMax = Math.Clamp(maxLength, 32, SpeechServices.MaxWhisperPromptLength);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sb = new StringBuilder(boundedMax);

        void TryAppend(string? rawTerm)
        {
            if (string.IsNullOrWhiteSpace(rawTerm))
            {
                return;
            }

            var cleaned = SanitizeTerm(rawTerm);
            if (cleaned.Length == 0 || cleaned.Length > 48)
            {
                return;
            }

            var key = cleaned.ToLower(TurkishCulture);
            if (!seen.Add(key))
            {
                return;
            }

            var separator = sb.Length > 0 ? ", " : string.Empty;
            if (sb.Length + separator.Length + cleaned.Length > boundedMax)
            {
                return;
            }

            sb.Append(separator);
            sb.Append(cleaned);
        }

        // Priority 1: Core factions & cultures.
        foreach (var term in CoreFactionAndCultureTerms)
        {
            TryAppend(term);
        }

        // Priority 2: Core Turkish military, troop progression, and settlement terminology.
        foreach (var term in CoreMilitaryAndTroopTerms)
        {
            TryAppend(term);
        }

        // Priority 3: Small bounded set of curated dynamic terms (never a full 1,583-troop dump).
        var dynamicCount = 0;
        foreach (var term in _dynamicTerms)
        {
            if (dynamicCount >= MaxCuratedDynamicTerms)
            {
                break;
            }

            TryAppend(term);
            dynamicCount++;
        }

        if (_dynamicTermsFactory is not null && dynamicCount < MaxCuratedDynamicTerms)
        {
            IEnumerable<string>? liveTerms = null;
            try
            {
                liveTerms = _dynamicTermsFactory();
            }
            catch
            {
                liveTerms = null;
            }

            if (liveTerms is not null)
            {
                foreach (var term in liveTerms)
                {
                    if (dynamicCount >= MaxCuratedDynamicTerms)
                    {
                        break;
                    }

                    TryAppend(term);
                    dynamicCount++;
                }
            }
        }

        return sb.ToString();
    }

    /// <summary>
    /// Builds a tightly bounded second-pass Whisper prompt prioritizing only the top candidate
    /// canonical entity names (settlements, troops, kingdoms) plus essential Turkish Bannerlord verbs.
    /// Never dumps the full catalog.
    /// </summary>
    public static string BuildTargetedSecondPassPrompt(
        IEnumerable<string> candidateEntities,
        int maxLength = SpeechServices.MaxWhisperPromptLength)
    {
        var boundedMax = Math.Clamp(maxLength, 32, SpeechServices.MaxWhisperPromptLength);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var sb = new StringBuilder(boundedMax);

        void TryAdd(string? term)
        {
            var cleaned = SanitizeTerm(term);
            if (cleaned.Length < 2 || cleaned.Length > 48) return;
            if (!seen.Add(cleaned.ToLower(TurkishCulture))) return;
            var sep = sb.Length > 0 ? ", " : string.Empty;
            if (sb.Length + sep.Length + cleaned.Length > boundedMax) return;
            sb.Append(sep).Append(cleaned);
        }

        var count = 0;
        if (candidateEntities is not null)
        {
            foreach (var c in candidateEntities)
            {
                if (count >= 8) break;
                TryAdd(c);
                count++;
            }
        }

        foreach (var term in new[] { "Bannerlord", "şehrine", "saldırmalı mıyım", "yükseltilebilir", "esirlerim", "birliğim", "savaş", "garnizon", "piyade", "süvari" })
        {
            TryAdd(term);
        }

        return sb.ToString();
    }

    private static IReadOnlyList<string> NormalizeDynamicTerms(IEnumerable<string>? terms)
    {
        if (terms is null)
        {
            return Array.Empty<string>();
        }

        var list = new List<string>(MaxCuratedDynamicTerms);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in terms)
        {
            if (list.Count >= MaxCuratedDynamicTerms)
            {
                break;
            }

            var cleaned = SanitizeTerm(raw);
            if (cleaned.Length < 2 || cleaned.Length > 48)
            {
                continue;
            }

            if (seen.Add(cleaned.ToLower(TurkishCulture)))
            {
                list.Add(cleaned);
            }
        }

        return Array.AsReadOnly(list.ToArray());
    }

    private static string SanitizeTerm(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(raw.Length);
        var prevSpace = false;
        foreach (var ch in raw.Trim())
        {
            if (char.IsControl(ch) || ch is '\r' or '\n' or '\t' or ',' or ';')
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
                continue;
            }

            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace && sb.Length > 0)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
                continue;
            }

            sb.Append(ch);
            prevSpace = false;
        }

        return sb.ToString().Trim();
    }
}
