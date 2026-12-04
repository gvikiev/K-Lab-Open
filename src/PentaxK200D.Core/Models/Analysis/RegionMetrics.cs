namespace PentaxK200D.Core.Models.Analysis;

/// <summary>Whether a <see cref="RegionMetrics"/> was measured.</summary>
public enum RegionStatus
{
    Evaluated,

    /// <summary>The region is too small at the analysed scale; see <see cref="RegionMetrics.Reason"/>.</summary>
    NotEvaluated
}

/// <summary>
/// Contrast/colour/ROI design 20 Nov 2026 §5.2 (metrics 2.6): exposure, sharpness, contrast and colour of the
/// photographer's subject region, measured on the same decode as the frame metrics. Sharpness is relative to the frame's
/// sharpest zone with the same thresholds as the 11 AF regions.
/// </summary>
public sealed record RegionMetrics
{
    public RegionStatus Status { get; init; }

    public string? Reason { get; init; }

    /// <summary>The region as given, in native-frame fractions.</summary>
    public required RegionOfInterest Region { get; init; }

    /// <summary>The region in fractions of the analysed decode (moved for a decode that was already turned) - for drawing
    /// over the same pixels.</summary>
    public double BufferX { get; init; }

    public double BufferY { get; init; }

    public double BufferWidth { get; init; }

    public double BufferHeight { get; init; }

    /// <summary>Decode pixels inside the region.</summary>
    public int PixelCount { get; init; }

    public double MeanLuma { get; init; }

    /// <summary>Share of the region with luma at white (>= 250).</summary>
    public double HighlightClippedRatio { get; init; }

    /// <summary>Share of the region with at least one channel at white (>= 250).</summary>
    public double AnyChannelClippedRatio { get; init; }

    /// <summary>Share of the region near black (luma <= 16).</summary>
    public double ShadowNearClipRatio { get; init; }

    /// <summary>EV between the region's brightest tones and white (sRGB approximation); null without enough signal.</summary>
    public double? HighlightHeadroomEv { get; init; }

    /// <summary>90th-percentile gradient in the region (the AF-region statistic).</summary>
    public double GradientP90 { get; init; }

    public double EdgeDensity { get; init; }

    /// <summary><see cref="GradientP90"/> relative to the frame's sharpest zone, 0-1.</summary>
    public double Relative { get; init; }

    public AfPointSharpnessState State { get; init; }

    public ContrastMetrics? Contrast { get; init; }

    public ColourMetrics? Colour { get; init; }
}
