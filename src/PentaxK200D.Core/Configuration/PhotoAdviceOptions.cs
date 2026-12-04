namespace PentaxK200D.Core.Configuration;

/// <summary>ONNX ADR-13 item 4: how much an advice card says.</summary>
public enum AdviceMode
{
    /// <summary>The finding, how to fix it, and why it matters.</summary>
    Beginner,

    /// <summary>The finding and its measurement only.</summary>
    Professional
}

/// <summary>
/// ONNX plan v7 F-6 / T6.9: Settings → Photo advice, kept in its own file (<c>%AppData%\PentaxK200D\photo-advice.json</c>). On by
/// default since the beta decision of 4 Dec 2026 (the beta measures the bundled packs); every rule is still Experimental until the
/// photographers' labelled set has measured its precision (gate G5b, ADR-13 item 6). A file that says <c>Enabled: false</c> stays off.
/// </summary>
public sealed record PhotoAdviceOptions
{
    public static PhotoAdviceOptions Default { get; } = new();

    /// <summary>Show composition and light advice under the analysed shot.</summary>
    public bool Enabled { get; init; } = true;

    public AdviceMode Mode { get; init; } = AdviceMode.Beginner;

    /// <summary>T6.9: the default genre the advice is judged for; <see cref="PentaxK200D.Core.Models.Analysis.AdviceGenre.Any"/> = Auto
    /// (inferred per shot). A session can choose its own (<see cref="PentaxK200D.Core.Models.Sessions.SessionOptions.AdviceGenre"/>).</summary>
    public PentaxK200D.Core.Models.Analysis.AdviceGenre Genre { get; init; } = PentaxK200D.Core.Models.Analysis.AdviceGenre.Any;

    /// <summary>Rules mode RM-1; since the 4 Dec 2026 beta decision the Rules mode (creating rule packs from books and styles) is OFF by default:
    /// <c>true</c> hides the
    /// Rules rail button and start option, and nothing of RuleForge is built. Plain packs in <c>rulepacks\</c> keep working either way.
    /// Network rules are unchanged: a cloud call still needs the book's and provider's consent (RF-C), no provider means no network.</summary>
    public bool RulesModeOff { get; init; } = true;

    /// <summary>RuleForge D6, superseded by <see cref="RulesModeOff"/> (RM-1, Q1) and ignored. Kept readable for one release so an
    /// existing <c>photo-advice.json</c> still loads; it is not reused because everyone who never touched the old switch has
    /// <c>false</c> saved, which would keep Rules hidden against Q1.</summary>
    public bool RuleForgeEnabled { get; init; }

    /// <summary>Rule ids switched off with "This is intentional" (ADR-13 item 3), for good until shown again in Settings.</summary>
    public IReadOnlyList<string> HiddenRules { get; init; } = [];
}
