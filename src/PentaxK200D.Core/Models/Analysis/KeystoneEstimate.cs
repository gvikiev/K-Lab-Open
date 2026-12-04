namespace PentaxK200D.Core.Models.Analysis;

/// <summary>Whether enough long near-vertical lines were found to measure how they converge.</summary>
public enum KeystoneStatus
{
    /// <summary>Not attempted (frame too small).</summary>
    NotEvaluated,

    /// <summary>Not enough long straight near-vertical lines on both sides of the frame, or they disagree - common and legitimate
    /// (landscapes, portraits, nature).</summary>
    NotFound,

    Found
}

/// <summary>One long near-vertical line the measurement used, in the <b>displayed</b> (upright) picture: x at its top and bottom end as
/// fractions of the width, and the two ends' heights as fractions of the height (0 = top).</summary>
public sealed record VerticalLineSegment(double TopX, double TopY, double BottomX, double BottomY);

/// <summary>
/// ONNX plan v7 M5 / T5.2 (metrics 2.11): how the frame's long straight near-vertical lines converge (keystone), in the <b>displayed</b>
/// (upright) orientation. Pointing the camera up makes upright lines (walls, door frames, poles) lean towards each other at the top;
/// pointing it down makes them spread. Nothing here knows whether the lines are upright in the scene - it measures lines in the pixels,
/// and a scene without them reports <see cref="KeystoneStatus.NotFound"/> rather than a guess.
/// </summary>
public sealed record KeystoneEstimate
{
    public required KeystoneStatus Status { get; init; }

    /// <summary>The angle between a vertical line at the frame's left edge and one at its right edge, in degrees: positive when their tops
    /// lean towards each other (camera pointed up), negative when they spread (camera pointed down), 0 for parallel verticals.</summary>
    public double? ConvergenceDegrees { get; init; }

    /// <summary>The lean the lines share at the frame's centre, in degrees, counter-clockwise positive (tops to the left) - the same sense
    /// as <see cref="HorizonEstimate.TiltDegrees"/>, so a rolled camera shows the same sign in both.</summary>
    public double? CommonLeanDegrees { get; init; }

    /// <summary>The lines the measurement used (none unless <see cref="KeystoneStatus.Found"/>).</summary>
    public IReadOnlyList<VerticalLineSegment> Lines { get; init; } = [];

    public MetricConfidence Confidence { get; init; }

    public string? Reason { get; init; }
}
