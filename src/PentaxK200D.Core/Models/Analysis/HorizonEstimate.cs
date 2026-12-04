namespace PentaxK200D.Core.Models.Analysis;

/// <summary>Whether a main horizontal line was found.</summary>
public enum HorizonStatus
{
    /// <summary>Not attempted (frame too small).</summary>
    NotEvaluated,

    /// <summary>No long straight line near the horizontal - common and legitimate (portraits, close-ups, curved or hilly horizons).</summary>
    NotFound,

    Found
}

/// <summary>
/// ONNX plan v7 M5 / T5.1 (metrics 2.10): the frame's main straight, near-horizontal line and its tilt, in the <b>displayed</b> (upright)
/// orientation. A measurement of a line in the pixels - usually the horizon or a level edge (sea, roof, table), but nothing here knows
/// which; a scene without a long straight line reports <see cref="HorizonStatus.NotFound"/> rather than a guess.
/// </summary>
public sealed record HorizonEstimate
{
    public required HorizonStatus Status { get; init; }

    /// <summary>Tilt of the line in degrees, counter-clockwise positive (the right end higher), within ±15. Turning the picture
    /// clockwise by this angle levels it.</summary>
    public double? TiltDegrees { get; init; }

    /// <summary>Where the line crosses the frame's vertical centre line, as a fraction of the height from the top (0.5 = middle).</summary>
    public double? Position { get; init; }

    /// <summary>Share of the frame's width the line's edge points span, 0-1.</summary>
    public double? Span { get; init; }

    public MetricConfidence Confidence { get; init; }

    public string? Reason { get; init; }
}
