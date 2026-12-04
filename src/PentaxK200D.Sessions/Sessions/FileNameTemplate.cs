using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PentaxK200D.Camera.Sessions;

/// <summary>
/// FR v1.0 FR-TRF-04 (21 Nov 2026): a kept frame's name from a template - <c>{Session}</c> (the session name, made safe
/// for a file name), <c>{N}</c> / <c>{N:0000}</c> (a counter, padded to the zeros given), <c>{Date}</c> (yyyyMMdd) and
/// <c>{Time}</c> (HHmmss). It goes in the session's existing "file name prefix" field: text without a brace keeps the old
/// meaning (<c>Prefix_0001</c>, <see cref="SessionFolderNaming.NextSequentialPrefix"/>). Like that rule, the counter is
/// not stored - it is one above the highest number any file of the folder (and of the trash holding folder) carries in
/// the template's shape, so it survives restarts and deleted files. The camera service still adds its own suffix rather
/// than overwrite a file that is already there.
/// </summary>
public static class FileNameTemplate
{
    private static readonly Regex Token = new(@"\{([^{}]*)\}", RegexOptions.CultureInvariant);
    private static readonly Regex CounterFormat = new(@"^N(?::(0+))?$", RegexOptions.CultureInvariant);

    public static bool IsTemplate(string? prefix) => prefix is not null && (prefix.Contains('{') || prefix.Contains('}'));

    /// <summary>Why <paramref name="template"/> cannot be used, or null when it can. It needs <c>{N}</c> or <c>{Time}</c>,
    /// so two frames do not get the same name.</summary>
    public static string? Validate(string template)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return "The file name template is empty.";
        }

        var withoutTokens = Token.Replace(template, string.Empty);
        if (withoutTokens.Contains('{') || withoutTokens.Contains('}'))
        {
            return "The file name template has a brace without its partner - write tokens as {Session}, {N:0000}, {Date}, {Time}.";
        }

        // Final review 21 Nov 2026: the camera service strips these from a name, so the counter scan would never find the
        // frames again (every frame numbered 1). They are refused here instead.
        if (withoutTokens.Contains("..", StringComparison.Ordinal))
        {
            return "The file name template may not contain '..'.";
        }

        if (withoutTokens.FirstOrDefault(c => c is '<' or '>' or ':' or '"' or '/' or '\\' or '|' or '?' or '*' || char.IsControl(c)) is var bad && bad != default)
        {
            return $"The file name template may not contain '{bad}' - Windows does not allow it in a file name.";
        }

        var hasCounterOrTime = false;
        foreach (Match match in Token.Matches(template))
        {
            var name = match.Groups[1].Value;
            if (name is "Session" or "Date")
            {
                continue;
            }

            if (name == "Time" || CounterFormat.IsMatch(name))
            {
                hasCounterOrTime = true;
                continue;
            }

            return $"Unknown token {match.Value} in the file name template - use {{Session}}, {{N}} or {{N:0000}}, {{Date}}, {{Time}}.";
        }

        return hasCounterOrTime ? null : "The file name template needs {N} (a counter) or {Time}, or two frames would get the same name.";
    }

    /// <summary>The name (without extension) for the next kept frame in <paramref name="outputDirectory"/>. The template
    /// must have passed <see cref="Validate"/>.</summary>
    public static string Next(string outputDirectory, string template, string? sessionName, DateTime now)
    {
        var session = SessionFolderNaming.SanitizeFolderSegment(sessionName).Replace(' ', '_');
        var date = now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var time = now.ToString("HHmmss", CultureInfo.InvariantCulture);

        var hasCounter = Token.Matches(template).Any(m => CounterFormat.IsMatch(m.Groups[1].Value));
        var counter = hasCounter ? HighestCounter(outputDirectory, template, session) + 1 : 0;

        return Token.Replace(template, match =>
        {
            var name = match.Groups[1].Value;
            if (CounterFormat.Match(name) is { Success: true } counterMatch)
            {
                return counter.ToString(counterMatch.Groups[1].Value is { Length: > 0 } zeros ? zeros : "0", CultureInfo.InvariantCulture);
            }

            return name switch
            {
                "Session" => session,
                "Date" => date,
                "Time" => time,
                _ => match.Value
            };
        });
    }

    private static int HighestCounter(string outputDirectory, string template, string session)
    {
        // The template's shape as a pattern: the counter is captured, dates and times match any digits.
        var pattern = new StringBuilder("^");
        var last = 0;
        foreach (Match match in Token.Matches(template))
        {
            pattern.Append(Regex.Escape(template[last..match.Index]));
            var name = match.Groups[1].Value;
            pattern.Append(name switch
            {
                "Session" => Regex.Escape(session),
                "Date" => @"\d{8}",
                "Time" => @"\d{6}",
                _ => CounterFormat.IsMatch(name) ? @"(?<n>\d+)" : Regex.Escape(match.Value)
            });
            last = match.Index + match.Length;
        }

        pattern.Append(Regex.Escape(template[last..])).Append('$');
        var shape = new Regex(pattern.ToString(), RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        var max = 0;
        var trash = Path.Combine(outputDirectory, PentaxK200D.Core.Models.Sessions.SessionFolderLayout.TrashFolderName);
        try
        {
            var files = Directory.EnumerateFiles(outputDirectory);
            if (Directory.Exists(trash))
            {
                files = files.Concat(Directory.EnumerateFiles(trash, "*", SearchOption.AllDirectories));
            }

            foreach (var file in files)
            {
                if (shape.Match(Path.GetFileNameWithoutExtension(file)) is { Success: true } hit
                    && int.TryParse(hit.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                    && n > max)
                {
                    max = n;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A missing or unreadable folder starts at 1, like SessionFolderNaming.NextSequentialPrefix.
        }

        return max;
    }
}
