using System.Text;
using System.Text.RegularExpressions;

namespace CalradiaAI.Services;

/// <summary>
/// Deterministic formatter that converts Markdown-formatted assistant answers into clean,
/// natural spoken Turkish text for Piper TTS while preserving punctuation, sentence boundaries,
/// and canonical identifiers (such as snake_case StringIds).
/// </summary>
public static partial class SpeechTextFormatter
{
    public static string FormatForSpeech(string? markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return string.Empty;
        }

        // Normalize line endings first.
        var normalized = markdown.Replace("\r\n", "\n", StringComparison.Ordinal)
                                 .Replace('\r', '\n');

        // Remove fenced code block delimiters (```lang ... ```) while keeping inner readable text.
        normalized = CodeFenceLineRegex().Replace(normalized, string.Empty);

        var rawLines = normalized.Split('\n');
        var formattedLines = new List<string>(rawLines.Length);

        foreach (var rawLine in rawLines)
        {
            var line = rawLine.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            // Skip horizontal rules (---, ***, ___).
            if (HorizontalRuleRegex().IsMatch(line))
            {
                continue;
            }

            // Skip Markdown table separator rows (|---|---|).
            if (TableSeparatorRowRegex().IsMatch(line))
            {
                continue;
            }

            // Strip leading blockquote markers (>).
            line = BlockquotePrefixRegex().Replace(line, string.Empty).Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var isHeadingOrList = false;

            // Convert Markdown table data rows (| a | b |) into comma-separated spoken clauses.
            if (line.Contains('|', StringComparison.Ordinal))
            {
                var tableRow = TryFormatTableRow(line);
                if (tableRow is not null)
                {
                    line = tableRow;
                    isHeadingOrList = true;
                }
            }

            // Strip ATX headings (#, ##, ### ...).
            if (HeadingPrefixRegex().IsMatch(line))
            {
                line = HeadingPrefixRegex().Replace(line, string.Empty).Trim();
                line = TrailingHeadingHashesRegex().Replace(line, string.Empty).Trim();
                isHeadingOrList = true;
            }
            // Strip unordered list bullets (-, *, +).
            else if (UnorderedListPrefixRegex().IsMatch(line))
            {
                line = UnorderedListPrefixRegex().Replace(line, string.Empty).Trim();
                isHeadingOrList = true;
            }
            // Strip ordered list markers (1., 2), etc.) so Piper doesn't read awkward list punctuation.
            else if (OrderedListPrefixRegex().IsMatch(line))
            {
                line = OrderedListPrefixRegex().Replace(line, string.Empty).Trim();
                isHeadingOrList = true;
            }

            // Clean inline Markdown syntax while preserving inner text and snake_case identifiers.
            line = CleanInlineMarkdown(line);
            line = CollapseWhitespace(line);

            if (line.Length == 0)
            {
                continue;
            }

            // Ensure headings, table rows, and list items end with a natural spoken pause.
            if (isHeadingOrList && !EndsWithSentencePunctuation(line))
            {
                line += ".";
            }

            formattedLines.Add(line);
        }

        if (formattedLines.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        for (var i = 0; i < formattedLines.Count; i++)
        {
            var current = formattedLines[i];
            if (sb.Length > 0)
            {
                if (!EndsWithSentencePunctuation(sb[^1]))
                {
                    sb.Append('.');
                }
                sb.Append(' ');
            }
            sb.Append(current);
        }

        var final = CollapseWhitespace(sb.ToString());
        return final.Any(char.IsLetterOrDigit) ? final : string.Empty;
    }

    private static string CleanInlineMarkdown(string text)
    {
        // Images: ![alt](url) -> alt
        text = ImageRegex().Replace(text, "$1");

        // Links: [label](url) -> label
        text = LinkRegex().Replace(text, "$1");

        // Inline code: `content` -> content (also handles double-backticks ``content``)
        text = DoubleBacktickCodeRegex().Replace(text, "$1");
        text = SingleBacktickCodeRegex().Replace(text, "$1");

        // Bold + italic / Bold / Italic / Strikethrough.
        // Underscore emphasis requires non-word boundaries so snake_case IDs like mountain_bandits_raider remain intact.
        text = BoldItalicAsteriskRegex().Replace(text, "$1");
        text = BoldAsteriskRegex().Replace(text, "$1");
        text = BoldUnderscoreRegex().Replace(text, "$1$2$3");
        text = ItalicAsteriskRegex().Replace(text, "$1");
        text = ItalicUnderscoreRegex().Replace(text, "$1$2$3");
        text = StrikethroughRegex().Replace(text, "$1");

        // Remove any leftover stray unclosed bold/backtick markers without touching math/punctuation unnecessarily.
        text = text.Replace("**", string.Empty, StringComparison.Ordinal)
                   .Replace("~~", string.Empty, StringComparison.Ordinal)
                   .Replace("`", string.Empty, StringComparison.Ordinal);

        // Remove standalone stray asterisk markers around words (e.g., unmatched *word or word*).
        text = StrayAsteriskRegex().Replace(text, " ");

        // Unescape Markdown backslash escapes (\*, \_, \[, \], \#).
        text = EscapedMarkdownCharRegex().Replace(text, "$1");

        return text;
    }

    private static string? TryFormatTableRow(string line)
    {
        var trimmed = line.Trim();
        var pipeCount = trimmed.Count(c => c == '|');
        if (pipeCount < 2 && !(trimmed.StartsWith('|') || trimmed.EndsWith('|')))
        {
            return null;
        }

        var inner = trimmed.Trim('|');
        var cells = inner.Split('|')
            .Select(c => CollapseWhitespace(CleanInlineMarkdown(c)))
            .Where(c => c.Length > 0)
            .ToArray();

        return cells.Length > 0 ? string.Join(", ", cells) : string.Empty;
    }

    private static bool EndsWithSentencePunctuation(string text) =>
        text.Length > 0 && EndsWithSentencePunctuation(text[^1]);

    private static bool EndsWithSentencePunctuation(char ch) =>
        ch is '.' or '!' or '?' or ':' or ';' or '…';

    private static string CollapseWhitespace(string text) =>
        MultiWhitespaceRegex().Replace(text, " ").Trim();

    [GeneratedRegex(@"^\s*```[^\n]*$", RegexOptions.Multiline)]
    private static partial Regex CodeFenceLineRegex();

    [GeneratedRegex(@"^\s*([-*_])(?:\s*\1){2,}\s*$")]
    private static partial Regex HorizontalRuleRegex();

    [GeneratedRegex(@"^\s*\|?(?:\s*:?-{3,}:?\s*\|)+\s*:?-{3,}:?\s*\|?\s*$")]
    private static partial Regex TableSeparatorRowRegex();

    [GeneratedRegex(@"^(?:>\s*)+")]
    private static partial Regex BlockquotePrefixRegex();

    [GeneratedRegex(@"^#{1,6}\s+")]
    private static partial Regex HeadingPrefixRegex();

    [GeneratedRegex(@"\s+#{1,6}\s*$")]
    private static partial Regex TrailingHeadingHashesRegex();

    [GeneratedRegex(@"^[-*+]\s+")]
    private static partial Regex UnorderedListPrefixRegex();

    [GeneratedRegex(@"^\d+[.)]\s+")]
    private static partial Regex OrderedListPrefixRegex();

    [GeneratedRegex(@"!\[([^\]]*)\]\([^)]+\)")]
    private static partial Regex ImageRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"``([^`]+)``")]
    private static partial Regex DoubleBacktickCodeRegex();

    [GeneratedRegex(@"`([^`]+)`")]
    private static partial Regex SingleBacktickCodeRegex();

    [GeneratedRegex(@"\*\*\*([^\*\n]+?)\*\*\*")]
    private static partial Regex BoldItalicAsteriskRegex();

    [GeneratedRegex(@"\*\*([^\*\n]+?)\*\*")]
    private static partial Regex BoldAsteriskRegex();

    [GeneratedRegex(@"(^|[^\p{L}\p{N}_])__([^_\n]+?)__($|[^\p{L}\p{N}_])")]
    private static partial Regex BoldUnderscoreRegex();

    [GeneratedRegex(@"(?<!\*)\*([^\*\n]+?)\*(?!\*)")]
    private static partial Regex ItalicAsteriskRegex();

    [GeneratedRegex(@"(^|[^\p{L}\p{N}_])_([^_\n]+?)_($|[^\p{L}\p{N}_])")]
    private static partial Regex ItalicUnderscoreRegex();

    [GeneratedRegex(@"~~([^~\n]+?)~~")]
    private static partial Regex StrikethroughRegex();

    [GeneratedRegex(@"(?:^|\s)\*(?=\s|$)|(?<=\s)\*(?=\S)|(?<=\S)\*(?=\s|$)")]
    private static partial Regex StrayAsteriskRegex();

    [GeneratedRegex(@"\\([\\`*_{}\[\]()#+\-.!|])")]
    private static partial Regex EscapedMarkdownCharRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex MultiWhitespaceRegex();
}
