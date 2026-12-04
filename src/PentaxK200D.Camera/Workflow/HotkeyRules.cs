using PentaxK200D.Core.Localization;

namespace PentaxK200D.Camera.Workflow;

/// <summary>
/// FR v1.0 FR-CAP-02 / FR-APP-03 (21 Nov 2026): which keys may fire the shutter, Test Shot and autofocus on the Capture page.
/// A single key without modifiers - Space, Enter, a letter or F1-F12 - and never one the page already uses for something
/// else: 0-9 (ratings and colour labels), X (reject), R (region), A (Ctrl+A selects all), plus the strip and editing keys
/// (arrows, Delete, Esc, Tab), which are not offered at all. Key names are WPF <c>Key</c> names; the app maps them.
/// </summary>
public static class HotkeyRules
{
    public const string DefaultCapture = "Space";
    public const string DefaultTestShot = "T";
    public const string DefaultAutoFocus = "F";

    private static readonly Dictionary<char, Func<string>> Reserved = new()
    {
        ['X'] = () => Loc.T("reject (X)"),
        ['R'] = () => Loc.T("region drawing (R)"),
        ['A'] = () => Loc.T("select all (Ctrl+A)")
    };

    /// <summary>"Space", "Enter", "A".."Z", "F1".."F12" in this spelling; anything else is returned trimmed, unchanged.</summary>
    public static string Normalize(string key)
    {
        var k = (key ?? string.Empty).Trim();
        if (k.Equals("space", StringComparison.OrdinalIgnoreCase))
        {
            return "Space";
        }

        if (k.Equals("enter", StringComparison.OrdinalIgnoreCase) || k.Equals("return", StringComparison.OrdinalIgnoreCase))
        {
            return "Enter";
        }

        return k.Length is >= 1 and <= 3 && (k.Length == 1 || k[0] is 'f' or 'F') ? k.ToUpperInvariant() : k;
    }

    /// <summary>Why the three keys cannot be used, or null when they can.</summary>
    public static string? Validate(string capture, string testShot, string autoFocus)
    {
        var keys = new[] { (Loc.T("Capture##key"), Normalize(capture)), (Loc.T("Test Shot"), Normalize(testShot)), (Loc.T("AF##key"), Normalize(autoFocus)) };
        foreach (var (action, key) in keys)
        {
            if (Problem(key) is { } problem)
            {
                return Loc.F("{0} key '{1}': {2}", action, key, problem);
            }
        }

        var twice = keys.GroupBy(k => k.Item2, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        return twice is null ? null : Loc.F("{0} use the same key '{1}' - give each its own.", string.Join(Loc.T(" and "), twice.Select(k => k.Item1)), twice.Key);
    }

    private static string? Problem(string key)
    {
        if (key is "Space" or "Enter")
        {
            return null;
        }

        if (key.Length == 1 && key[0] is >= '0' and <= '9')
        {
            return Loc.T("0-9 are the ratings (0-5) and colour labels (6-9).");
        }

        if (key.Length == 1 && key[0] is >= 'A' and <= 'Z')
        {
            return Reserved.TryGetValue(key[0], out var use) ? Loc.F("the page already uses it for {0}.", use()) : null;
        }

        if (key.Length is 2 or 3 && key[0] == 'F' && int.TryParse(key[1..], out var n) && n is >= 1 and <= 12)
        {
            // Final review 21 Nov 2026: Windows treats F10 as the menu key (WPF reports it as Key.System), so it never arrives.
            return n == 10 ? Loc.T("F10 is the Windows menu key and never reaches the page - pick another F key.") : null;
        }

        return Loc.T("can't be used - choose Space, Enter, a letter or F1-F12 (a single key, no Ctrl/Shift/Alt).");
    }
}
