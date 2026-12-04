using System.Reflection;
using System.Text;
using PentaxK200D.Core.Localization;

namespace PentaxK200D.Core.Help;

/// <summary>One topic of the documentation: its id, the part of the app it belongs to, its title and its text.</summary>
public sealed record HelpTopic(string Id, string Section, string Title, string Markdown)
{
    public IReadOnlyList<HelpBlock> Blocks => HelpMarkdown.Parse(Markdown);
}

/// <summary>
/// The documentation built into the app: <c>Help/Content/&lt;ru|en&gt;/&lt;id&gt;.md</c>, embedded. The order and the sections are
/// here; a topic's title is the first line of its file. Names written in back-ticks are things on screen, and a test checks that the
/// app still has them.
/// </summary>
public static class HelpLibrary
{
    private static readonly (string Id, string Russian, string English)[] Order =
    [
        ("overview", "Начало", "Getting started"),
        ("camera-connection", "Начало", "Getting started"),
        ("sessions", "Начало", "Getting started"),
        ("session-shooting", "Съёмка", "Session"),
        ("session-exposure", "Съёмка", "Session"),
        ("session-sequences", "Съёмка", "Session"),
        ("session-analysis", "Съёмка", "Session"),
        ("review-basics", "Просмотр", "Review"),
        ("review-analysis", "Просмотр", "Review"),
        ("review-super-denoise", "Просмотр", "Review"),
        ("rules-create", "Правила", "Rules"),
        ("rules-ready", "Правила", "Rules"),
        ("rules-manual", "Правила", "Rules"),
        ("rules-photos", "Правила", "Rules"),
        ("rules-books", "Правила", "Rules"),
        ("rules-test", "Правила", "Rules"),
        ("rules-manage", "Правила", "Rules"),
        ("settings", "Настройки и помощь", "Settings and help"),
        ("ai-providers", "Настройки и помощь", "Settings and help"),
        ("external-agent", "Настройки и помощь", "Settings and help"),
        ("log-and-problems", "Настройки и помощь", "Settings and help"),
    ];

    public static IReadOnlyList<string> Ids { get; } = Order.Select(o => o.Id).ToList();

    public static IReadOnlyList<HelpTopic> Load(UiLanguage language) => Order.Select(o =>
    {
        var text = Read(language, o.Id);
        var title = text.Split('\n')[0].TrimStart('#', ' ').Trim();
        return new HelpTopic(o.Id, language == UiLanguage.Russian ? o.Russian : o.English, title, text);
    }).ToList();

    /// <summary>The topics whose text holds every word of <paramref name="query"/>; all of them for an empty one.</summary>
    public static IReadOnlyList<HelpTopic> Search(IReadOnlyList<HelpTopic> topics, string query)
    {
        ArgumentNullException.ThrowIfNull(topics);
        var words = (query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return topics.Where(t => words.All(w => t.Markdown.Contains(w, StringComparison.CurrentCultureIgnoreCase))).ToList();
    }

    private static string Read(UiLanguage language, string id)
    {
        var folder = language == UiLanguage.Russian ? "ru" : "en";
        var name = $"help/{folder}/{id}.md";
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The documentation topic {name} is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd().Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}
