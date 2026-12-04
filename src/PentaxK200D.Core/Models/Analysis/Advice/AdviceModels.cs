namespace PentaxK200D.Core.Models.Analysis;

/// <summary>ONNX ADR-13: the axes a frame's advice is grouped by.</summary>
public enum AdviceAxis
{
    FocusAndSharpness,
    ExposureAndLight,
    Composition,
    BackgroundAndSeparation,
    Colour
}

/// <summary>ONNX ADR-13: how much a finding weighs. <see cref="Info"/> never counts towards the frame potential.</summary>
public enum AdviceSeverity
{
    Info,
    Advisory,
    Significant,
    Critical
}

/// <summary>ONNX ADR-13 item 6: <see cref="Experimental"/> until the rule's precision is measured on the photographers' labelled
/// set (gate G5b); experimental rules are off by default.</summary>
public enum AdviceMaturity
{
    Stable,
    Experimental
}

/// <summary>The genres a rule speaks to; <see cref="Any"/> for every frame.</summary>
public enum AdviceGenre
{
    Any,
    Portrait,
    Product,
    Landscape,
    Architecture
}

/// <summary>Which measurement already drawn on the picture is a finding's evidence (the overlay to show with its card).</summary>
public enum AdviceOverlay
{
    None,
    Horizon,
    Verticals,
    Sky,
    Faces,
    Subject,

    /// <summary>T6.7: the suggested crop frame.</summary>
    Crop,

    /// <summary>M7: the objects and text lines the local AI found.</summary>
    Objects
}

/// <summary>
/// ONNX plan v7 M6 / T6.1 (ADR-13): one finding of the advice layer - never a verdict without its evidence and a way to fix it. The
/// texts follow the analysis' own convention (English strings built by the photo analysis, like the verdicts):
/// <see cref="Finding"/> and <see cref="Evidence"/> are what the Professional mode shows; <see cref="Why"/> and <see cref="HowToFix"/>
/// are added in the Beginner mode. Computed on demand from the stored measurements - never persisted, so a rule or threshold change
/// needs no re-analysis.
/// </summary>
public sealed record AnalysisObservation
{
    /// <summary>Stable rule id, e.g. "composition.horizon-tilt" - what "This is intentional" and the settings refer to.</summary>
    public required string RuleId { get; init; }

    public required AdviceAxis Axis { get; init; }

    public required AdviceSeverity Severity { get; init; }

    /// <summary>The confidence of the measurement the finding rests on (never higher than it).</summary>
    public required MetricConfidence Confidence { get; init; }

    public required AdviceMaturity Maturity { get; init; }

    public IReadOnlyList<AdviceGenre> Genres { get; init; } = [AdviceGenre.Any];

    /// <summary>Shown only when the genre is one of <see cref="Genres"/> - not in "general" (Auto found nothing), where its measurement
    /// is too easily fooled by an ordinary scene (T6.9; real-photo check 22 Nov 2026: uneven light on a dark chair).</summary>
    public bool OnlyInItsGenres { get; init; }

    /// <summary>One line with the measurement: "The main horizontal line is tilted 2.1° (right end higher)."</summary>
    public required string Finding { get; init; }

    /// <summary>What was measured and how sure it is: "A straight line across 74 % of the width, high confidence."</summary>
    public required string Evidence { get; init; }

    /// <summary>Why it matters - a photographic convention, not a law.</summary>
    public required string Why { get; init; }

    /// <summary>How to fix it in the camera (and by cropping where that helps).</summary>
    public required string HowToFix { get; init; }

    /// <summary>RuleForge RF-K12 (principles spec §7): when the advice may not apply - the rule's rendered <c>limits</c> text; null for a
    /// rule without one (every built-in rule). The card's tooltip and "Why?" show it as "May not apply: ...".</summary>
    public string? Limits { get; init; }

    public AdviceOverlay Overlay { get; init; }

    /// <summary>The numbers behind the finding, by name (degrees, shares) - for the Professional mode and tests.</summary>
    public IReadOnlyDictionary<string, double> Values { get; init; } = new Dictionary<string, double>();

    /// <summary>"This is intentional" may switch it off for the frame, the session or for good (ADR-13 item 3).</summary>
    public bool Dismissible { get; init; } = true;
}

/// <summary>ONNX ADR-13: the frame potential's level - technique and composition, not taste.</summary>
public enum FramePotentialLevel
{
    InsufficientData,
    Weak,
    Normal,
    Strong
}

/// <summary>ONNX ADR-13: one axis of the frame-potential breakdown.</summary>
public enum AdviceAxisStatus
{
    NotMeasured,
    Fine,
    HasRemarks,
    Problem
}

/// <summary>
/// ONNX plan v7 M6 / T6.1: the frame potential and its breakdown (the aggregation rules are T6.8 - this is only the shape). The level
/// is a transparent sum of the visible findings, never a hidden score.
/// </summary>
public sealed record FramePotential
{
    public required FramePotentialLevel Level { get; init; }

    public IReadOnlyDictionary<AdviceAxis, AdviceAxisStatus> Axes { get; init; } = new Dictionary<AdviceAxis, AdviceAxisStatus>();

    /// <summary>The one or two findings that weighed most.</summary>
    public IReadOnlyList<string> TopFindings { get; init; } = [];

    /// <summary>Rule ids in the order to fix them (impact first, then ease).</summary>
    public IReadOnlyList<string> FixOrder { get; init; } = [];
}
