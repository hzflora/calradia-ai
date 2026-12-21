using System;
using System.Globalization;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Privacy-safe, deterministic Unicode integrity summary for inspecting text across
    /// Bannerlord Gauntlet input, GameBridge HTTP JSON transport, and F10 history rendering.
    /// Never stores or logs raw user conversation text.
    /// </summary>
    public sealed class UnicodeTextInspectionResult
    {
        public int CharCount { get; }
        public int TurkishLetterCount { get; }
        public int MidWordQuestionMarkCount { get; }
        public int ReplacementCharCount { get; }
        public int SuspiciousControlCharCount { get; }

        public bool HasSuspectedCorruption =>
            MidWordQuestionMarkCount > 0 || ReplacementCharCount > 0 || SuspiciousControlCharCount > 0;

        public UnicodeTextInspectionResult(
            int charCount,
            int turkishLetterCount,
            int midWordQuestionMarkCount,
            int replacementCharCount,
            int suspiciousControlCharCount)
        {
            CharCount = charCount;
            TurkishLetterCount = turkishLetterCount;
            MidWordQuestionMarkCount = midWordQuestionMarkCount;
            ReplacementCharCount = replacementCharCount;
            SuspiciousControlCharCount = suspiciousControlCharCount;
        }

        public string FormatSafeSummary(string stage)
        {
            return "UnicodeCheck(" + (stage ?? "Unknown") + ")" +
                   " | Chars=" + CharCount.ToString(CultureInfo.InvariantCulture) +
                   " | Turkish=" + TurkishLetterCount.ToString(CultureInfo.InvariantCulture) +
                   " | MidWordQ=" + MidWordQuestionMarkCount.ToString(CultureInfo.InvariantCulture) +
                   " | Replacement=" + ReplacementCharCount.ToString(CultureInfo.InvariantCulture) +
                   " | Control=" + SuspiciousControlCharCount.ToString(CultureInfo.InvariantCulture);
        }
    }

    public static class UnicodeIntegrityDiagnostics
    {
        public static UnicodeTextInspectionResult Inspect(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return new UnicodeTextInspectionResult(0, 0, 0, 0, 0);
            }

            var turkishCount = 0;
            var midWordQuestionMarks = 0;
            var replacementChars = 0;
            var suspiciousControlChars = 0;

            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (IsTurkishSpecificLetter(ch))
                {
                    turkishCount++;
                }
                else if (ch == '\uFFFD')
                {
                    replacementChars++;
                }
                else if (ch == '?')
                {
                    // Sentence-ending '?' is normal (followed by end/space/punctuation and preceded by a word).
                    // A '?' IMMEDIATELY followed by a letter (e.g., "?ncüsü", "E?kıya") is strongly suspicious
                    // of ANSI/clipboard/input character corruption.
                    var nextIsLetter = i + 1 < text.Length && char.IsLetter(text[i + 1]);
                    if (nextIsLetter)
                    {
                        midWordQuestionMarks++;
                    }
                }
                else if (char.IsControl(ch) && ch != '\r' && ch != '\n' && ch != '\t')
                {
                    suspiciousControlChars++;
                }
            }

            return new UnicodeTextInspectionResult(
                text.Length,
                turkishCount,
                midWordQuestionMarks,
                replacementChars,
                suspiciousControlChars);
        }

        public static bool IsTurkishSpecificLetter(char ch)
        {
            switch (ch)
            {
                case 'ç':
                case 'Ç':
                case 'ğ':
                case 'Ğ':
                case 'ı':
                case 'İ':
                case 'ö':
                case 'Ö':
                case 'ş':
                case 'Ş':
                case 'ü':
                case 'Ü':
                    return true;
                default:
                    return false;
            }
        }
    }
}
