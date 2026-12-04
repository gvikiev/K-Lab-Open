namespace PentaxK200D.Core.Models.Analysis;

/// <summary>ONNX ADR-13 item 3 / plan v7 T6.9: how far "This is intentional" reaches.</summary>
public enum AdviceSuppressionScope
{
    /// <summary>Only this shot (kept in the session's <c>.k200d\advice-suppressions.json</c>).</summary>
    Frame,

    /// <summary>Every shot of this session (the same file).</summary>
    Session,

    /// <summary>Every shot, for good (Settings → Photo advice, <c>photo-advice.json</c>).</summary>
    Always
}

/// <summary>
/// ONNX plan v7 T6.9: the advice a photographer marked intentional for one session - for the whole session and per shot. Frame keys
/// are the shot's path relative to the session folder, as the marks use them. Immutable; the "with" methods return a new value. The
/// "always" scope is not here - it lives in the global photo-advice settings.
/// </summary>
public sealed record AdviceSuppressions
{
    public static AdviceSuppressions None { get; } = new();

    /// <summary>Rule ids hidden for every shot of the session.</summary>
    public IReadOnlyList<string> SessionRules { get; init; } = [];

    /// <summary>Rule ids hidden per shot, by frame key (case-insensitive).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> FrameRules { get; init; } =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);

    public bool IsEmpty => SessionRules.Count == 0 && FrameRules.Values.All(r => r.Count == 0);

    /// <summary>Everything hidden for this shot: the session's rules and the shot's own. A null key (no session, a test shot)
    /// gives the session's rules only.</summary>
    public IReadOnlySet<string> RulesFor(string? frameKey)
    {
        var rules = new HashSet<string>(SessionRules, StringComparer.Ordinal);
        if (frameKey is not null && FrameRules.TryGetValue(frameKey, out var frame))
        {
            rules.UnionWith(frame);
        }

        return rules;
    }

    /// <summary>Why a rule is hidden for this shot: "this session", "this shot", or null when it is not.</summary>
    public AdviceSuppressionScope? ScopeOf(string ruleId, string? frameKey) =>
        SessionRules.Contains(ruleId, StringComparer.Ordinal) ? AdviceSuppressionScope.Session
        : frameKey is not null && FrameRules.TryGetValue(frameKey, out var frame) && frame.Contains(ruleId, StringComparer.Ordinal)
            ? AdviceSuppressionScope.Frame
            : null;

    /// <summary>The rule hidden for the session, or for <paramref name="frameKey"/> only.</summary>
    public AdviceSuppressions Hide(string ruleId, AdviceSuppressionScope scope, string? frameKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleId);
        switch (scope)
        {
            case AdviceSuppressionScope.Session when !SessionRules.Contains(ruleId, StringComparer.Ordinal):
                return this with { SessionRules = [.. SessionRules, ruleId] };
            case AdviceSuppressionScope.Frame when frameKey is not null:
                var frames = new Dictionary<string, IReadOnlyList<string>>(FrameRules, StringComparer.OrdinalIgnoreCase);
                var current = frames.TryGetValue(frameKey, out var list) ? list : [];
                if (current.Contains(ruleId, StringComparer.Ordinal))
                {
                    return this;
                }

                frames[frameKey] = [.. current, ruleId];
                return this with { FrameRules = frames };
            case AdviceSuppressionScope.Frame:
                throw new ArgumentException("A shot-only suppression needs the shot's key.", nameof(frameKey));
            default:
                return this;
        }
    }

    /// <summary>Count of hidden entries (session rules plus per-shot rules), for "N hidden in this session".</summary>
    public int Count => SessionRules.Count + FrameRules.Values.Sum(r => r.Count);
}
