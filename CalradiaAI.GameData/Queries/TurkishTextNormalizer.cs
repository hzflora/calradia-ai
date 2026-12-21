using System.Globalization;
using System.Text;

namespace CalradiaAI.GameData.Queries;

/// <summary>
/// Deterministic Turkish-aware normalization, diacritic folding, bounded Damerau-Levenshtein
/// edit distance, and centralized Bannerlord domain alias mapping used exclusively for
/// game-entity resolution (never for globally rewriting raw user prose).
/// </summary>
public static class TurkishTextNormalizer
{
    public static readonly CultureInfo TurkishCulture = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Centralized, testable domain-specific transcription/spelling alias map keyed by
    /// diacritic-folded lowercase tokens (e.g., "valandiya" -> "vlandiya").
    /// </summary>
    public static readonly IReadOnlyDictionary<string, string> DomainTokenAliases =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            // Vlandia / Vlandiya variants
            ["valandiya"] = "vlandiya",
            ["valandya"] = "vlandiya",
            ["vlandia"] = "vlandiya",
            ["vlandya"] = "vlandiya",
            ["flandiya"] = "vlandiya",
            ["vlandiyali"] = "vlandiya",
            ["vlandian"] = "vlandiya",

            // Battania / Batanya variants
            ["battania"] = "batanya",
            ["battanya"] = "batanya",
            ["batania"] = "batanya",
            ["batanyali"] = "batanya",
            ["battanian"] = "batanya",

            // Sturgia / Sturgiya variants
            ["sturgia"] = "sturgiya",
            ["sturgya"] = "sturgiya",
            ["sturjiya"] = "sturgiya",
            ["sturgian"] = "sturgiya",
            ["sturgiyali"] = "sturgiya",

            // Khuzait / Kuzait variants
            ["khuzait"] = "kuzait",
            ["kuzeyit"] = "kuzait",
            ["kuzaid"] = "kuzait",
            ["huzait"] = "kuzait",
            ["kuzayt"] = "kuzait",

            // Aserai / Aseray variants
            ["aserai"] = "aseray",
            ["aserayi"] = "aseray",
            ["aserey"] = "aseray",
            ["eserey"] = "aseray",

            // Empire / İmparatorluk variants
            ["empire"] = "imparatorluk",
            ["imperial"] = "imparatorluk",
            ["imparatorlugu"] = "imparatorluk",
            ["imparatorlugun"] = "imparatorluk",

            // Common Whisper Turkish troop-word misrecognitions
            ["eskiyanin"] = "eskiya",
            ["eskiyalar"] = "eskiya",
            ["eskiyalari"] = "eskiya",
            ["eskiyayi"] = "eskiya",
            ["eskiyasi"] = "eskiya",
            ["oncusunun"] = "oncusu",
            ["oncusunu"] = "oncusu",
            ["oncusuyle"] = "oncusu",
            ["oncuyu"] = "oncusu",
            ["onculeri"] = "oncusu",
            ["onculer"] = "oncusu",
            ["haydutu"] = "haydut",
            ["haydutlari"] = "haydut",
            ["haydutlarinin"] = "haydut",
            ["haydudun"] = "haydut",
            ["haydutlar"] = "haydut",
            ["capulcular"] = "capulcu",
            ["capulculari"] = "capulcu",
            ["capulcunun"] = "capulcu"
        };

    private static readonly string[] CommonTurkishInflectionSuffixes =
    [
        "larindan", "lerinden",
        "larimdan", "lerimden",
        "larinin", "lerinin",
        "larini", "lerini",
        "lardan", "lerden",
        "larin", "lerin",
        "lari", "leri",
        "lar", "ler",
        "inden", "indan",
        "inin", "unun", "sinin", "sunun",
        "ine", "ina", "ini", "unu", "sini", "sunu",
        "ime", "ima", "imde", "imda",
        "nin", "nun", "ni", "nu",
        "den", "dan", "ten", "tan",
        "de", "da", "te", "ta",
        "yi", "yu", "ya", "ye",
        "in", "un", "an", "en",
        "i", "u", "a", "e"
    ];

    /// <summary>
    /// Turkish-culture lowercase normalization preserving Turkish letters and collapsing punctuation/whitespace.
    /// Keeps apostrophe as a word/suffix boundary marker when <paramref name="preserveApostrophe"/> is true.
    /// </summary>
    public static string NormalizeTurkish(string? input, bool preserveApostrophe = false)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var lower = input.ToLower(TurkishCulture);
        var sb = new StringBuilder(lower.Length);
        var prevSpace = false;

        foreach (var ch in lower)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
                prevSpace = false;
            }
            else if (preserveApostrophe && ch is '\'' or '’')
            {
                sb.Append('\'');
                prevSpace = false;
            }
            else if (!prevSpace && sb.Length > 0)
            {
                sb.Append(' ');
                prevSpace = true;
            }
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// Diacritic-insensitive Turkish folding (ı->i, ş->s, ğ->g, ü->u, ö->o, ç->c, circumflex vowels folded).
    /// Strips apostrophe suffixes only when explicitly requested by callers.
    /// </summary>
    public static string FoldDiacritics(string? input)
    {
        var normalized = NormalizeTurkish(input, preserveApostrophe: false);
        if (normalized.Length == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            sb.Append(FoldChar(ch));
        }

        return sb.ToString();
    }

    /// <summary>
    /// Strips Turkish apostrophe-delimited case suffix (e.g. "Poros'un" -> "Poros", "Poros'u" -> "Poros")
    /// before folding diacritics.
    /// </summary>
    public static string FoldWithApostropheStem(string? input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            return string.Empty;
        }

        var raw = input.Trim();
        var sb = new StringBuilder(raw.Length);
        var i = 0;
        while (i < raw.Length)
        {
            var ch = raw[i];
            if (ch is '\'' or '’')
            {
                // Skip apostrophe and the immediately attached Turkish case suffix letters.
                i++;
                while (i < raw.Length && char.IsLetter(raw[i]))
                {
                    i++;
                }
                sb.Append(' ');
                continue;
            }

            sb.Append(ch);
            i++;
        }

        return FoldDiacritics(sb.ToString());
    }

    /// <summary>
    /// Applies centralized Bannerlord domain token aliases to an already diacritic-folded string.
    /// Returns both the aliased phrase and whether at least one token alias fired.
    /// </summary>
    public static (string AliasedText, bool AppliedAlias) ApplyDomainAliases(string foldedText)
    {
        if (string.IsNullOrWhiteSpace(foldedText))
        {
            return (string.Empty, false);
        }

        var tokens = Tokenize(foldedText);
        if (tokens.Length == 0)
        {
            return (string.Empty, false);
        }

        var applied = false;
        for (var i = 0; i < tokens.Length; i++)
        {
            if (DomainTokenAliases.TryGetValue(tokens[i], out var replacement))
            {
                tokens[i] = replacement;
                applied = true;
            }
        }

        return (string.Join(' ', tokens), applied);
    }

    /// <summary>
    /// Produces conservative Turkish stem variants for a folded single token (for suffix-tolerant entity lookup).
    /// </summary>
    public static IReadOnlyList<string> GetConservativeStemVariants(string foldedToken)
    {
        if (string.IsNullOrWhiteSpace(foldedToken) || foldedToken.Length < 4)
        {
            return string.IsNullOrWhiteSpace(foldedToken) ? Array.Empty<string>() : new[] { foldedToken };
        }

        var variants = new List<string> { foldedToken };
        foreach (var suffix in CommonTurkishInflectionSuffixes)
        {
            if (foldedToken.Length - suffix.Length >= 4 &&
                foldedToken.EndsWith(suffix, StringComparison.Ordinal))
            {
                var stem = foldedToken[..^suffix.Length];
                if (!variants.Contains(stem, StringComparer.Ordinal))
                {
                    variants.Add(stem);
                }
            }
        }

        return variants;
    }

    public static string[] Tokenize(string? normalizedOrFolded)
    {
        if (string.IsNullOrWhiteSpace(normalizedOrFolded))
        {
            return Array.Empty<string>();
        }

        return normalizedOrFolded.Split(' ', StringSplitOptions.RemoveEmptyEntries);
    }

    /// <summary>
    /// Computes Damerau-Levenshtein edit distance (optimal string alignment) between two short normalized strings.
    /// </summary>
    public static int ComputeDamerauLevenshteinDistance(string a, string b)
    {
        if (string.Equals(a, b, StringComparison.Ordinal))
        {
            return 0;
        }

        if (a.Length == 0) return b.Length;
        if (b.Length == 0) return a.Length;

        var lenA = a.Length;
        var lenB = b.Length;
        var d = new int[lenA + 1, lenB + 1];

        for (var i = 0; i <= lenA; i++) d[i, 0] = i;
        for (var j = 0; j <= lenB; j++) d[0, j] = j;

        for (var i = 1; i <= lenA; i++)
        {
            for (var j = 1; j <= lenB; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                var del = d[i - 1, j] + 1;
                var ins = d[i, j - 1] + 1;
                var sub = d[i - 1, j - 1] + cost;
                var min = Math.Min(Math.Min(del, ins), sub);

                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1])
                {
                    min = Math.Min(min, d[i - 2, j - 2] + 1);
                }

                d[i, j] = min;
            }
        }

        return d[lenA, lenB];
    }

    public static double ComputeSimilarity(string a, string b)
    {
        if (string.IsNullOrEmpty(a) && string.IsNullOrEmpty(b))
        {
            return 1.0;
        }

        var maxLen = Math.Max(a.Length, b.Length);
        if (maxLen == 0)
        {
            return 1.0;
        }

        var dist = ComputeDamerauLevenshteinDistance(a, b);
        return Math.Max(0.0, 1.0 - ((double)dist / maxLen));
    }

    /// <summary>
    /// Computes a deterministic Turkish phonetic key capturing common Whisper ASR confusions:
    /// voiced/unvoiced consonant pairs (d/t, b/p, g/ğ/k, c/ç, z/s/ş, v/f), vowel harmony shifts (a/e, ı/i, o/ö/u/ü),
    /// and duplicate adjacent letters. Used strictly for bounded entity candidate matching, never global autocorrection.
    /// </summary>
    public static string ComputeTurkishPhoneticKey(string? input)
    {
        var folded = FoldWithApostropheStem(input);
        if (folded.Length == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(folded.Length);
        char prev = '\0';
        for (var i = 0; i < folded.Length; i++)
        {
            var ch = folded[i];
            if (ch == ' ')
            {
                if (prev != ' ' && sb.Length > 0)
                {
                    sb.Append(' ');
                    prev = ' ';
                }
                continue;
            }

            if (!char.IsLetterOrDigit(ch)) continue;

            var mapped = ch switch
            {
                'a' or 'e' => 'a',
                'i' => 'i',
                'o' or 'u' => 'u',
                'b' or 'p' => 'p',
                'd' or 't' => 't',
                'g' or 'k' or 'q' => 'k',
                'c' => 'c',
                'z' or 's' => 's',
                'v' or 'f' or 'w' => 'f',
                'j' => 's',
                _ => ch
            };

            if (mapped != prev)
            {
                sb.Append(mapped);
                prev = mapped;
            }
        }

        return sb.ToString().Trim();
    }

    /// <summary>
    /// Combines folded Damerau-Levenshtein similarity (45%) with Turkish phonetic-key similarity (55%)
    /// to recover Whisper misrecognitions such as "Legeda" -> "Lageta" and "Valandiya" -> "Vlandiya"
    /// without matching unrelated words.
    /// </summary>
    public static double ComputeTurkishPhoneticSimilarity(string? a, string? b)
    {
        var fa = FoldWithApostropheStem(a);
        var fb = FoldWithApostropheStem(b);
        if (fa.Length == 0 || fb.Length == 0)
        {
            return 0.0;
        }

        if (string.Equals(fa, fb, StringComparison.Ordinal))
        {
            return 1.0;
        }

        var editSim = ComputeSimilarity(fa, fb);
        var pa = ComputeTurkishPhoneticKey(fa);
        var pb = ComputeTurkishPhoneticKey(fb);
        var phoneticSim = ComputeSimilarity(pa, pb);

        return Math.Clamp((editSim * 0.45) + (phoneticSim * 0.55), 0.0, 1.0);
    }

    private static char FoldChar(char ch) => ch switch
    {
        'ı' or 'î' or 'ï' or 'í' or 'ì' => 'i',
        'ş' => 's',
        'ğ' => 'g',
        'ü' or 'û' or 'ú' or 'ù' => 'u',
        'ö' or 'ô' or 'ó' or 'ò' => 'o',
        'ç' => 'c',
        'â' or 'á' or 'à' or 'ä' => 'a',
        'ê' or 'é' or 'è' or 'ë' => 'e',
        _ => ch
    };
}
