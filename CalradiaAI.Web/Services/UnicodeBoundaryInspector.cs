namespace CalradiaAI.Web.Services;

public sealed record UnicodeBoundarySnapshot(
    int CharCount,
    int TurkishLetterCount,
    int MidWordQuestionMarkCount,
    int ReplacementCharCount,
    int SuspiciousControlCharCount)
{
    public bool HasSuspectedCorruption =>
        MidWordQuestionMarkCount > 0 || ReplacementCharCount > 0 || SuspiciousControlCharCount > 0;
}

/// <summary>
/// Privacy-safe Unicode boundary inspector for the Web companion backend.
/// Reports counts and flags only — never logs raw user conversation prose.
/// </summary>
public static class UnicodeBoundaryInspector
{
    public static UnicodeBoundarySnapshot Inspect(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new UnicodeBoundarySnapshot(0, 0, 0, 0, 0);
        }

        var turkish = 0;
        var midWordQ = 0;
        var replacement = 0;
        var control = 0;

        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch is 'ç' or 'Ç' or 'ğ' or 'Ğ' or 'ı' or 'İ' or 'ö' or 'Ö' or 'ş' or 'Ş' or 'ü' or 'Ü')
            {
                turkish++;
            }
            else if (ch == '\uFFFD')
            {
                replacement++;
            }
            else if (ch == '?' && i + 1 < text.Length && char.IsLetter(text[i + 1]))
            {
                midWordQ++;
            }
            else if (char.IsControl(ch) && ch is not ('\r' or '\n' or '\t'))
            {
                control++;
            }
        }

        return new UnicodeBoundarySnapshot(text.Length, turkish, midWordQ, replacement, control);
    }
}
