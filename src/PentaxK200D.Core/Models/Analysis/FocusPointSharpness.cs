namespace PentaxK200D.Core.Models.Analysis;

/// <summary>How far the focus-point sharpness check got.</summary>
public enum FocusPointSharpnessStatus
{
    /// <summary>No focused AF point was available to anchor a region to (manual focus, Auto/multi-point
    /// mode, autofocus wasn't requested for this shot, the decode was too small, or the check is disabled),
    /// or - same meaning - nothing to compare against.</summary>
    NotEvaluated,

    /// <summary>A region around the reported AF point was measured and compared with the rest of the frame.</summary>
    Evaluated
}

/// <summary>
/// Sharpness measured in a region around the AF point the camera reports as focused for this shot, compared
/// with the rest of the frame.
/// <para>
/// <b>What this is:</b> the same gradient-magnitude statistic <see cref="SharpnessMetrics"/> computes for the
/// whole frame, computed separately for an approximate rectangle around the focused AF point and for
/// everything outside it, so the two can be compared. <see cref="Point"/>'s position is looked up from a
/// community-measured table (not a Pentax-published spec - see the analyser's doc comment) and the region is
/// deliberately larger than the real AF sensor's physical extent, because the sensor's own size is too small
/// for a stable sample at the analysis decode width.
/// </para>
/// <para>
/// <b>What this is not:</b> proof of a focus hit or miss. A low ratio is consistent with a focus error, but
/// also with a low-contrast subject at the focus point or an intentionally shallow depth of field - the same
/// ambiguity <see cref="DirectionalBlurEstimate"/> carries for smear. This is computed on the camera's own
/// native, un-rotated capture frame (the AF module is rigidly mounted to the body, so it rotates with the
/// body, not with the photographer's intended "up"); EXIF orientation is irrelevant to where the region falls.
/// </para>
/// </summary>
public sealed record FocusPointSharpness
{
    public required FocusPointSharpnessStatus Status { get; init; }

    /// <summary>Which AF point this region is anchored to. Null unless <see cref="Status"/> is
    /// <see cref="FocusPointSharpnessStatus.Evaluated"/>.</summary>
    public AfPoint? Point { get; init; }

    public double? RegionMeanGradient { get; init; }

    public double? RegionEdgeDensity { get; init; }

    public double? RestOfFrameMeanGradient { get; init; }

    public double? RestOfFrameEdgeDensity { get; init; }

    /// <summary><c>RegionMeanGradient / RestOfFrameMeanGradient</c>. Null when the rest-of-frame value is too
    /// close to zero for the ratio to mean anything (a near-black or otherwise near-flat frame), rather than
    /// reporting an infinite or meaningless number.</summary>
    public double? RelativeSharpness { get; init; }

    public required MetricConfidence Confidence { get; init; }

    /// <summary>Audit QA-M8 (metrics 1.8): what <see cref="Confidence"/> is based on ("region edge density 11 %").</summary>
    public string ConfidenceBasis { get; init; } = string.Empty;

    /// <summary>Why the check did not produce a comparison, when it did not.</summary>
    public string? Reason { get; init; }

    public IReadOnlyList<string> Caveats { get; init; } = [];
}
