using System.Text.RegularExpressions;

namespace PentaxK200D.Core.Help;

public enum HelpInlineKind
{
    Text,
    Bold,

    /// <summary>The name of something on screen, written in back-ticks.</summary>
    Label,

    /// <summary>A link to another topic; <see cref="HelpInline.Target"/> is its id.</summary>
    Link,
}

public sealed record HelpInline(HelpInlineKind Kind, string Text, string? Target = null);

public abstract record HelpBlock;

/// <summary>Level 1 is the topic's title.</summary>
public sealed record HelpHeading(int Level, IReadOnlyList<HelpInline> Text) : HelpBlock;

public sealed record HelpParagraph(IReadOnlyList<HelpInline> Text) : HelpBlock;

public sealed record HelpList(bool Numbered, IReadOnlyList<IReadOnlyList<HelpInline>> Items) : HelpBlock;

public sealed record HelpTable(IReadOnlyList<IReadOnlyList<HelpInline>> Header, IReadOnlyList<IReadOnlyList<IReadOnlyList<HelpInline>>> Rows)
    : HelpBlock;

/// <summary>
/// The little Markdown the built-in documentation is written in: headings, paragraphs, bullet and numbered lists (a continuation line
/// is indented), tables, <c>**bold**</c>, <c>`on-screen names`</c> and <c>[links](topic-id)</c>. Nothing else is understood.
/// </summary>
public static partial class HelpMarkdown
{
    public static IReadOnlyList<HelpBlock> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var blocks = new List<HelpBlock>();
        for (var i = 0; i < lines.Length;)
        {
            var line = lines[i];
            if (line.Trim().Length == 0)
            {
                i++;
            }
            else if (line.StartsWith('#'))
            {
                var level = line.TakeWhile(c => c == '#').Count();
                blocks.Add(new HelpHeading(level, Inlines(line[level..].Trim())));
                i++;
            }
            else if (line.StartsWith('|'))
            {
                var rows = new List<IReadOnlyList<IReadOnlyList<HelpInline>>>();
                for (; i < lines.Length && lines[i].StartsWith('|'); i++)
                {
                    var cells = lines[i].Trim().Trim('|').Split('|').Select(c => c.Trim()).ToList();
                    if (!cells.All(c => c.Length > 0 && c.All(ch => ch is '-' or ':')))
                        rows.Add(cells.Select(Inlines).ToList());
                }

                if (rows.Count > 0)
                    blocks.Add(new HelpTable(rows[0], rows.Skip(1).ToList()));
            }
            else if (Marker().Match(line) is { Success: true } first)
            {
                var numbered = char.IsDigit(first.Value[0]);
                var items = new List<IReadOnlyList<HelpInline>>();
                while (i < lines.Length && Marker().Match(lines[i]) is { Success: true } marker && char.IsDigit(marker.Value[0]) == numbered)
                {
                    var item = lines[i][marker.Length..];
                    for (i++; i < lines.Length && lines[i].StartsWith(' ') && lines[i].Trim().Length > 0; i++)
                        item += " " + lines[i].Trim();
                    items.Add(Inlines(item.Trim()));
                }

                blocks.Add(new HelpList(numbered, items));
            }
            else
            {
                var paragraph = line.Trim();
                for (i++; i < lines.Length && lines[i].Trim().Length > 0 && !lines[i].StartsWith('#') && !lines[i].StartsWith('|')
                         && !Marker().IsMatch(lines[i]); i++)
                    paragraph += " " + lines[i].Trim();
                blocks.Add(new HelpParagraph(Inlines(paragraph)));
            }
        }

        return blocks;
    }

    private static IReadOnlyList<HelpInline> Inlines(string text)
    {
        var result = new List<HelpInline>();
        var at = 0;
        foreach (Match match in Span().Matches(text))
        {
            if (match.Index > at)
                result.Add(new HelpInline(HelpInlineKind.Text, text[at..match.Index]));
            result.Add(match.Groups["bold"].Success ? new HelpInline(HelpInlineKind.Bold, match.Groups["bold"].Value)
                : match.Groups["label"].Success ? new HelpInline(HelpInlineKind.Label, match.Groups["label"].Value)
                : new HelpInline(HelpInlineKind.Link, match.Groups["text"].Value, match.Groups["target"].Value));
            at = match.Index + match.Length;
        }

        if (at < text.Length)
            result.Add(new HelpInline(HelpInlineKind.Text, text[at..]));
        return result;
    }

    [GeneratedRegex(@"^(- |\d+\. )")]
    private static partial Regex Marker();

    [GeneratedRegex(@"\*\*(?<bold>.+?)\*\*|`(?<label>[^`]+)`|\[(?<text>[^\]]+)\]\((?<target>[a-z0-9-]+)\)")]
    private static partial Regex Span();
}
