using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace CalradiaAI.GameBridge
{
    /// <summary>
    /// Converts Gemini Markdown responses into clean, readable multi-line Turkish text
    /// safe for Bannerlord's Gauntlet RichTextWidget (preserving Turkish characters,
    /// snake_case troop IDs, readable lists/headings, and neutralizing raw angle brackets
    /// so Gauntlet rich-text tag parsing cannot fail).
    /// </summary>
    public static class InGameMarkdownFormatter
    {
        private static readonly Regex HeadingRegex = new Regex(@"^\s{0,3}#{1,6}\s+(.*)$", RegexOptions.Compiled);
        private static readonly Regex UnorderedListRegex = new Regex(@"^\s*[-*+]\s+(.*)$", RegexOptions.Compiled);
        private static readonly Regex OrderedListRegex = new Regex(@"^\s*(\d{1,2})[.)]\s+(.*)$", RegexOptions.Compiled);
        private static readonly Regex HorizontalRuleRegex = new Regex(@"^\s*([-*_]\s*){3,}$", RegexOptions.Compiled);
        private static readonly Regex TableSeparatorRegex = new Regex(@"^\s*\|?(\s*:?-{2,}:?\s*\|)+\s*:?-{2,}:?\s*\|?\s*$", RegexOptions.Compiled);
        private static readonly Regex LinkRegex = new Regex(@"!?\[([^\]]*)\]\([^)]+\)", RegexOptions.Compiled);
        private static readonly Regex BoldRegex = new Regex(@"\*\*([^*]+)\*\*", RegexOptions.Compiled);
        private static readonly Regex BoldUnderscoreRegex = new Regex(@"(?<![\p{L}\p{N}_])__([^_]+)__(?![\p{L}\p{N}_])", RegexOptions.Compiled);
        private static readonly Regex ItalicStarRegex = new Regex(@"(?<!\*)\*([^*]+)\*(?!\*)", RegexOptions.Compiled);
        private static readonly Regex ItalicUnderscoreRegex = new Regex(@"(?<![\p{L}\p{N}_])_([^_]+)_(?![\p{L}\p{N}_])", RegexOptions.Compiled);
        private static readonly Regex InlineCodeRegex = new Regex(@"`([^`]+)`", RegexOptions.Compiled);

        /// <summary>
        /// Safely prepares a raw user question for Gauntlet RichTextWidget display WITHOUT modifying
        /// Turkish Unicode characters, casing, or wording (only neutralizes raw angle brackets).
        /// </summary>
        public static string FormatUserQuestion(string rawQuestion)
        {
            if (string.IsNullOrWhiteSpace(rawQuestion))
            {
                return string.Empty;
            }

            var normalized = rawQuestion.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            return EscapeRichTextTags(normalized);
        }

        public static string FormatForOverlay(string rawText)
        {
            return FormatInternal(rawText, decorateHeadingsWithDashes: true);
        }

        /// <summary>
        /// Formats assistant responses for structured F10 chat bubbles with cleaner headings,
        /// comfortable bullet/numbered list spacing, and safe rich-text escaping.
        /// </summary>
        public static string FormatChatResponse(string rawText)
        {
            return FormatInternal(rawText, decorateHeadingsWithDashes: false);
        }

        private static string FormatInternal(string rawText, bool decorateHeadingsWithDashes)
        {
            if (string.IsNullOrWhiteSpace(rawText))
            {
                return string.Empty;
            }

            var normalized = rawText.Replace("\r\n", "\n").Replace('\r', '\n');
            var rawLines = normalized.Split('\n');
            var outputLines = new List<string>(rawLines.Length);
            var inCodeFence = false;

            for (var i = 0; i < rawLines.Length; i++)
            {
                var line = rawLines[i];
                var trimmed = line.Trim();

                if (trimmed.StartsWith("```", StringComparison.Ordinal))
                {
                    inCodeFence = !inCodeFence;
                    continue;
                }

                if (inCodeFence)
                {
                    outputLines.Add("  " + EscapeRichTextTags(line.TrimEnd()));
                    continue;
                }

                if (trimmed.Length == 0)
                {
                    if (outputLines.Count > 0 && outputLines[outputLines.Count - 1].Length > 0)
                    {
                        outputLines.Add(string.Empty);
                    }

                    continue;
                }

                if (HorizontalRuleRegex.IsMatch(trimmed) || TableSeparatorRegex.IsMatch(trimmed))
                {
                    continue;
                }

                // Markdown table row
                if (trimmed.IndexOf('|') >= 0 && trimmed.StartsWith("|", StringComparison.Ordinal))
                {
                    var cells = trimmed.Trim('|').Split('|');
                    var cleanedCells = new List<string>(cells.Length);
                    for (var c = 0; c < cells.Length; c++)
                    {
                        var cell = CleanInlineMarkdown(cells[c].Trim());
                        if (cell.Length > 0)
                        {
                            cleanedCells.Add(cell);
                        }
                    }

                    if (cleanedCells.Count > 0)
                    {
                        outputLines.Add("• " + string.Join(" — ", cleanedCells));
                    }

                    continue;
                }

                // Blockquote prefix
                if (trimmed.StartsWith(">", StringComparison.Ordinal))
                {
                    trimmed = trimmed.TrimStart('>').TrimStart();
                }

                // Headings (clean visual separation without heavy dash clutter)
                var headingMatch = HeadingRegex.Match(trimmed);
                if (headingMatch.Success)
                {
                    var title = CleanInlineMarkdown(headingMatch.Groups[1].Value.Trim());
                    if (title.Length > 0)
                    {
                        if (outputLines.Count > 0 && outputLines[outputLines.Count - 1].Length > 0)
                        {
                            outputLines.Add(string.Empty);
                        }

                        outputLines.Add(decorateHeadingsWithDashes ? "— " + title + " —" : title);
                    }

                    continue;
                }

                // Unordered lists with clean indentation
                var listMatch = UnorderedListRegex.Match(line);
                if (listMatch.Success)
                {
                    var item = CleanInlineMarkdown(listMatch.Groups[1].Value.Trim());
                    if (item.Length > 0)
                    {
                        outputLines.Add("  • " + item);
                    }

                    continue;
                }

                // Ordered lists with clean alignment
                var orderedMatch = OrderedListRegex.Match(line);
                if (orderedMatch.Success)
                {
                    var num = orderedMatch.Groups[1].Value;
                    var item = CleanInlineMarkdown(orderedMatch.Groups[2].Value.Trim());
                    if (item.Length > 0)
                    {
                        outputLines.Add("  " + num + ". " + item);
                    }

                    continue;
                }

                var cleanedLine = CleanInlineMarkdown(trimmed);
                if (cleanedLine.Length > 0)
                {
                    outputLines.Add(cleanedLine);
                }
            }

            while (outputLines.Count > 0 && outputLines[outputLines.Count - 1].Length == 0)
            {
                outputLines.RemoveAt(outputLines.Count - 1);
            }

            return string.Join("\n", outputLines);
        }

        private static string CleanInlineMarkdown(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            var value = LinkRegex.Replace(text, "$1");
            value = InlineCodeRegex.Replace(value, "$1");
            value = BoldRegex.Replace(value, "$1");
            value = BoldUnderscoreRegex.Replace(value, "$1");
            value = ItalicStarRegex.Replace(value, "$1");
            value = ItalicUnderscoreRegex.Replace(value, "$1");
            return EscapeRichTextTags(value).Trim();
        }

        private static string EscapeRichTextTags(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return string.Empty;
            }

            // Neutralize raw angle brackets so Gauntlet RichTextWidget never interprets
            // arbitrary LLM characters as malformed <span ...> tags.
            if (text.IndexOf('<') < 0 && text.IndexOf('>') < 0)
            {
                return text;
            }

            var sb = new StringBuilder(text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (ch == '<')
                {
                    sb.Append('‹');
                }
                else if (ch == '>')
                {
                    sb.Append('›');
                }
                else
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }
    }
}
