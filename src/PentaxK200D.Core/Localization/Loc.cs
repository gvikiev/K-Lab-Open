using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace PentaxK200D.Core.Localization;

public enum UiLanguage
{
    Russian,
    English,
}

/// <summary>
/// The app's two languages (docs/localization-plan-2026-11-28.md). The English text stays in the code and is the key; the Russian
/// one comes from <c>Localization/ru/*.json</c>, and a text without a translation is shown in English. A word that needs two
/// translations carries its use after "##" (<c>"Capture##key"</c>); in English the mark and the rest are dropped. The language is chosen once,
/// when the app starts; until then (and in tests) it is English.
/// </summary>
public static class Loc
{
    /// <summary>Environment variable that overrides the setting: <c>ru</c> or <c>en</c> (automated simulator runs use it).</summary>
    public const string Variable = "K200D_UI_LANGUAGE";

    private static readonly Lazy<IReadOnlyDictionary<string, string>> Dictionary = new(() => Load("loc/ru/"));

    public static UiLanguage Language { get; set; } = UiLanguage.English;

    /// <summary>English text → Russian text, every file merged.</summary>
    public static IReadOnlyDictionary<string, string> Russian => Dictionary.Value;

    public static string T(string english) => For(Language, english);

    /// <summary>Marks an English text that stays English as data (library tables the model prompts and files use too) and is
    /// translated where it is shown, with <see cref="T"/>. Returns the text as it is; the dictionary tests read the mark.</summary>
    public static string K(string english) => english;

    public static string For(UiLanguage language, string english)
    {
        ArgumentNullException.ThrowIfNull(english);
        if (language == UiLanguage.Russian && Russian.TryGetValue(english, out var russian))
        {
            return russian;
        }

        var use = english.IndexOf("##", StringComparison.Ordinal);
        return use < 0 ? english : english[..use];
    }

    /// <summary>A translated <see cref="string.Format(IFormatProvider?, string, object?[])"/>; numbers and dates follow Windows, as before.</summary>
    public static string F(string english, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(english), args);

    /// <summary>A phrase with a number, <c>{0}</c> in both forms: <c>Loc.N(count, "{0} frame", "{0} frames")</c>. The dictionary has
    /// the second form as its key and the three Russian ones as its value, separated by "|": 1 кадр, 2 кадра, 5 кадров.</summary>
    public static string N(long count, string one, string many) => For(Language, count, one, many);

    public static string For(UiLanguage language, long count, string one, string many)
    {
        if (language == UiLanguage.Russian && Russian.TryGetValue(many, out var russian) && russian.Split('|') is { Length: 3 } forms)
        {
            return string.Format(CultureInfo.CurrentCulture, forms[RussianForm(count)], count);
        }

        return string.Format(CultureInfo.CurrentCulture, count == 1 ? one : many, count);
    }

    private static int RussianForm(long count)
    {
        var n = Math.Abs(count);
        return n % 10 == 1 && n % 100 != 11 ? 0 : n % 10 is >= 2 and <= 4 && n % 100 is not (>= 12 and <= 14) ? 1 : 2;
    }

    private static readonly Lazy<TextTranslator> Translator = new(() =>
    {
        // the dictionary of the screens too: a template's parts are often words a screen already has. Not its short templates
        // ("{0} to {1}"): in a long text they would match by chance.
        var all = Russian
            .Where(p => !p.Key.Contains("{0", StringComparison.Ordinal) || p.Key.Count(char.IsLetter) >= 20)
            .ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        foreach (var (english, russian) in RussianText)
        {
            all[english] = russian;
        }

        return new TextTranslator(all);
    });

    private static readonly Lazy<IReadOnlyDictionary<string, string>> TextDictionary = new(() => Load("loc/ru-text/"));

    /// <summary>The templates of <see cref="Text"/>: <c>Localization/ru-text/*.json</c>.</summary>
    public static IReadOnlyDictionary<string, string> RussianText => TextDictionary.Value;

    /// <summary>Translates, when it is shown, a text the analysis, the advice or the camera service made in English
    /// (see <see cref="TextTranslator"/>). Stored data, logs and reports for support stay English.</summary>
    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(english))]
    public static string? Text(string? english) => english is null ? null : Text(Language, english);

    public static string Text(UiLanguage language, string english) =>
        language == UiLanguage.Russian ? Translator.Value.Translate(english) : english;

    /// <summary>The language to start with: the override, else the saved choice ("ru"/"en"), else the Windows display language.</summary>
    public static UiLanguage Resolve(string? overrideCode, string? savedCode, string windowsTwoLetter) =>
        Parse(overrideCode) ?? Parse(savedCode) ?? ForWindows(windowsTwoLetter);

    public static UiLanguage ForWindows(string twoLetterLanguage) =>
        twoLetterLanguage is "ru" or "uk" or "be" ? UiLanguage.Russian : UiLanguage.English;

    private static UiLanguage? Parse(string? code) => code?.Trim().ToLowerInvariant() switch
    {
        "ru" => UiLanguage.Russian,
        "en" => UiLanguage.English,
        _ => null,
    };

    private static IReadOnlyDictionary<string, string> Load(string prefix)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            foreach (var (english, russian) in JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!)
            {
                result.Add(english, russian); // the same text in two files is a mistake, and a test loads this
            }
        }

        return result;
    }
}
