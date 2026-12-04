using System.Collections.Concurrent;
using System.Text;
using System.Text.RegularExpressions;

namespace PentaxK200D.Core.Localization;

/// <summary>
/// Translation at the moment of display (docs/localization-plan-2026-11-28.md, stage 6): what the analysis, the advice and the camera
/// service say is stored and logged in English, with numbers and names already inside, so it cannot be a dictionary key. A key with
/// <c>{0}</c>, <c>{1}</c> ... is a template: a text that matches it gets the Russian one with the same parts, each translated in turn.
/// A text made of several sentences is translated sentence by sentence. What matches nothing is shown as it is - a text the
/// photographer wrote, or one nobody has translated yet.
/// </summary>
public sealed partial class TextTranslator
{
    private const int MaxDepth = 4;

    private readonly IReadOnlyDictionary<string, string> _exact;
    private readonly List<Template> _templates = [];
    private readonly ConcurrentDictionary<string, string> _cache = new(StringComparer.Ordinal);

    public TextTranslator(IReadOnlyDictionary<string, string> dictionary)
    {
        ArgumentNullException.ThrowIfNull(dictionary);
        // the pieces the app joins end with a space or do not: one form serves both
        var exact = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (english, russian) in dictionary)
        {
            // a piece that starts with a space and a word is also a sentence of its own
            var sentence = english.Length > 1 && english[0] == ' ' && char.IsLetter(english[1]);
            exact[sentence ? english.Trim() : english.TrimEnd()] = sentence ? russian.Trim() : russian.TrimEnd();
        }

        _exact = exact;
        foreach (var (english, russian) in exact)
        {
            if (Template.TryCreate(english, russian) is { } template)
            {
                _templates.Add(template);
            }
        }

        // the most specific first: more fixed text means fewer wrong matches
        _templates.Sort((a, b) => b.Weight != a.Weight ? b.Weight.CompareTo(a.Weight) : string.CompareOrdinal(a.Key, b.Key));
    }

    public string Translate(string english)
    {
        ArgumentNullException.ThrowIfNull(english);
        if (english.Length == 0)
        {
            return english;
        }

        // numbers make endless variants: the cache only spares repeated bindings
        if (_cache.Count > 5000)
        {
            _cache.Clear();
        }

        return _cache.GetOrAdd(english, text => Translate(text, 0) ?? text);
    }

    /// <summary>The translation, or null when no part of the text is known.</summary>
    private string? Translate(string text, int depth)
    {
        if (depth > MaxDepth || string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        // a piece written with what joins it (" - or ISO 100 -> 250") has its own template
        if (char.IsWhiteSpace(text[0]) && Whole(text, depth) is { } joined)
        {
            return joined;
        }

        var start = text.Length - text.TrimStart().Length;
        var end = text.TrimEnd().Length;
        if (start > 0 || end < text.Length)
        {
            return Translate(text[start..end], depth) is { } inner ? text[..start] + inner + text[end..] : null;
        }

        return Capitalised(text, depth) ?? Lines(text, depth) ?? Sentences(text, depth) ?? Halves(text, depth) ?? Joined(text, depth);
    }

    /// <summary>The whole text, also when it starts a sentence with a piece written in small letters, or has a full stop the
    /// piece does not.</summary>
    private string? Capitalised(string text, int depth)
    {
        if (Whole(text, depth) is { } translated)
        {
            return translated;
        }

        if (char.IsUpper(text[0]) && text.Length > 1 && !char.IsUpper(text[1])
            && Capitalised(char.ToLowerInvariant(text[0]) + text[1..], depth + 1) is { } lower)
        {
            return char.ToUpperInvariant(lower[0]) + lower[1..];
        }

        if (text.EndsWith('.') && depth <= MaxDepth && Whole(text[..^1], depth + 1) is { } open)
        {
            return open + ".";
        }

        // "Center 99%"
        if (ShareAtTheEnd().Match(text) is { Success: true } share && _exact.TryGetValue(share.Groups[1].Value, out var name))
        {
            return name + share.Groups[2].Value;
        }

        return null;
    }

    private string? Whole(string text, int depth)
    {
        if (_exact.TryGetValue(text, out var russian) && !russian.Contains('|'))
        {
            return russian;
        }

        foreach (var template in _templates)
        {
            if (template.Apply(text, part => Translate(part, depth + 1) ?? part) is { } translated)
            {
                return translated;
            }
        }

        if (!text.EndsWith('.') && _exact.TryGetValue(text + ".", out var sentence))
        {
            return sentence.TrimEnd('.');
        }

        // "Clipped highlights" inside a sentence is written "clipped highlights"
        if (char.IsLower(text[0]) && _exact.TryGetValue(char.ToUpperInvariant(text[0]) + text[1..], out var capital) && capital.Length > 1
            && !char.IsUpper(capital[1]))
        {
            return char.ToLowerInvariant(capital[0]) + capital[1..];
        }

        return null;
    }

    private string? Lines(string text, int depth)
    {
        if (!text.Contains('\n'))
        {
            return null;
        }

        var any = false;
        var lines = text.Split('\n').Select(line =>
        {
            var translated = Translate(line, depth + 1);
            any |= translated is not null;
            return translated ?? line;
        }).ToList();
        return any ? string.Join('\n', lines) : null;
    }

    /// <summary>Takes the longest run of sentences the dictionary knows, then goes on after it.</summary>
    private string? Sentences(string text, int depth)
    {
        var cuts = SentenceEnd().Matches(text);
        if (cuts.Count == 0)
        {
            return null;
        }

        var starts = cuts.Select(m => m.Index + m.Length).Prepend(0).ToList();
        var ends = cuts.Select(m => m.Index).Append(text.Length).ToList();
        var result = new StringBuilder();
        var any = false;
        for (var i = 0; i < starts.Count;)
        {
            string? translated = null;
            var j = starts.Count - (i == 0 ? 2 : 1); // the whole text was tried already
            for (; j >= i; j--)
            {
                translated = Capitalised(text[starts[i]..ends[j]], depth + 1);
                if (translated is not null)
                {
                    break;
                }
            }

            if (translated is null)
            {
                j = i;
                translated = Translate(text[starts[i]..ends[i]], depth + 1);
            }

            any |= translated is not null;
            result.Append(i == 0 ? "" : " ").Append(translated ?? text[starts[i]..ends[j]]);
            i = j + 1;
        }

        return any ? result.ToString() : null;
    }

    /// <summary>Parts the app joins itself: "a · b", "a; b".</summary>
    private string? Joined(string text, int depth)
    {
        foreach (var separator in (string[])[" · ", "; ", ", "])
        {
            if (!text.Contains(separator, StringComparison.Ordinal))
            {
                continue;
            }

            var any = false;
            var parts = text.Split(separator).Select(part =>
            {
                var translated = Translate(part, depth + 1);
                any |= translated is not null;
                return translated ?? part;
            }).ToList();
            if (any)
            {
                return string.Join(separator, parts);
            }
        }

        return null;
    }

    /// <summary>A sentence the app made of two pieces: "highlights are clipped" + " - try -1 EV next.".</summary>
    private string? Halves(string text, int depth)
    {
        // "1/125 s · f/8 - highlights are clipped ...": the settings stay, what follows is a text of its own
        var dash = text.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0 && Capitalised(text, depth + 1) is null && Translate(text[(dash + 3)..], depth + 1) is { } after
            && Whole(text[dash..], depth + 1) is null)
        {
            return (Translate(text[..dash], depth + 1) ?? text[..dash]) + " - " + after;
        }

        for (var i = 1; i < text.Length - 1; i++)
        {
            if (text[i] is not (' ' or ':' or ';' or ','))
            {
                continue;
            }

            // the second piece as written with what joins it, or both pieces on their own
            if (text[i - 1] != ' ' && _exact.Count > 0 && Capitalised(text[i..], depth + 1) is { } tail)
            {
                return (Translate(text[..i], depth + 1) ?? text[..i]) + tail;
            }

            if (text[i] == ' ' && IsPiece(text[..i]) && IsPiece(text[(i + 1)..])
                && Capitalised(text[..i], depth + 1) is { } head && Capitalised(text[(i + 1)..], depth + 1) is { } rest)
            {
                return head + " " + rest;
            }
        }

        return null;
    }

    private static bool IsPiece(string text) => text.AsSpan().Trim().Count(' ') >= 2;

    [GeneratedRegex("""(?<=[.!?])\s+(?=[\p{Lu}"'(«\d])""")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"^[a-z]+ \{\d+\}$")]
    private static partial Regex Label();

    [GeneratedRegex(@"^(.+?)( \d+%)$")]
    private static partial Regex ShareAtTheEnd();

    [GeneratedRegex(@"\{(\d+)\}")]
    private static partial Regex Place();

    private sealed class Template
    {
        private readonly Regex _pattern;
        private readonly int[] _places;
        private readonly string _russian;
        private readonly string _prefix;
        private readonly bool _label;

        private Template(string key, string russian, Regex pattern, int[] places, string prefix, int weight)
        {
            Key = key;
            _russian = russian;
            _pattern = pattern;
            _places = places;
            _prefix = prefix;
            _label = Label().IsMatch(key);
            Weight = weight;
        }

        public string Key { get; }

        public int Weight { get; }

        public static Template? TryCreate(string english, string russian)
        {
            var places = Place().Matches(english);
            // without some fixed words a template would match anything
            var fixedText = Place().Replace(english, "");
            if (places.Count == 0 || fixedText.Count(char.IsLetter) < 2 || russian.Contains('|'))
            {
                return null;
            }

            var pattern = new StringBuilder("^");
            var at = 0;
            foreach (Match place in places)
            {
                pattern.Append(Regex.Escape(english[at..place.Index])).Append("(.*?)");
                at = place.Index + place.Length;
            }

            pattern.Append(Regex.Escape(english[at..])).Append('$');
            return new Template(
                english,
                russian,
                new Regex(pattern.ToString(), RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromSeconds(1)),
                [.. places.Select(p => int.Parse(p.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))],
                english[..places[0].Index],
                fixedText.Length);
        }

        private static bool Balanced(string value)
        {
            var open = 0;
            foreach (var c in value)
            {
                open += c == '(' ? 1 : c == ')' ? -1 : 0;
                if (open < 0)
                {
                    return false;
                }
            }

            return open == 0;
        }

        public string? Apply(string text, Func<string, string> part)
        {
            if (!text.StartsWith(_prefix, StringComparison.Ordinal))
            {
                return null;
            }

            var match = _pattern.Match(text);
            if (!match.Success)
            {
                return null;
            }

            var values = new Dictionary<int, string>();
            for (var i = 0; i < _places.Length; i++)
            {
                var value = match.Groups[i + 1].Value;
                // a value does not run over the end of a sentence into the next one, and its brackets are its own
                if ((value.Contains(". ", StringComparison.Ordinal) && value.Length > 60) || !Balanced(value))
                {
                    return null;
                }

                // "metrics {0}" labels a number or a name, never the rest of a sentence that starts with that word
                if (_label && value.Contains(' ', StringComparison.Ordinal))
                {
                    return null;
                }

                values[_places[i]] = value;
            }

            return Place().Replace(_russian, m =>
                values.TryGetValue(int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture), out var value)
                    ? part(value)
                    : m.Value);
        }
    }
}
