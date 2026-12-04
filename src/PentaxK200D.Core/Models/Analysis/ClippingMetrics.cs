namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Highlight and shadow occupancy of the analysed decode.
/// <para>
/// Thresholds are expressed on 8-bit luma computed as BT.709 coefficients
/// (<c>Y = 0.2126·R + 0.7152·G + 0.0722·B</c>) in sRGB gamma space, i.e. <b>file</b> values, not linear
/// light and not sensor values. A "clipped" pixel here means "this byte is at the top of the scale in the
/// JPEG", which can be camera tone-curve/JPEG compression as much as a saturated photosite. The thresholds
/// are carried in the result so a reader never has to guess what was counted.
/// </para>
/// </summary>
public sealed record ClippingMetrics
{
    public required int TotalPixels { get; init; }

    /// <summary>Luma at or above this counts as a clipped highlight (default 250).</summary>
    public required int HighlightClipThreshold { get; init; }

    /// <summary>Luma at or above this counts as a near-clipped highlight (default 240).</summary>
    public required int HighlightNearClipThreshold { get; init; }

    /// <summary>Luma at or below this counts as a clipped shadow (default 5).</summary>
    public required int ShadowClipThreshold { get; init; }

    /// <summary>Luma at or below this counts as a near-clipped shadow (default 16).</summary>
    public required int ShadowNearClipThreshold { get; init; }

    public required int HighlightClippedPixels { get; init; }

    public required int HighlightNearClipPixels { get; init; }

    public required int ShadowClippedPixels { get; init; }

    public required int ShadowNearClipPixels { get; init; }

    /// <summary>Pixels whose red channel is at 250 or above - a saturated channel can matter even when luma
    /// is not maximal, e.g. a red channel clipping inside a yellow highlight.</summary>
    public required int RedChannelClippedPixels { get; init; }

    public required int GreenChannelClippedPixels { get; init; }

    public required int BlueChannelClippedPixels { get; init; }

    public double HighlightClippedRatio => Ratio(HighlightClippedPixels);

    public double HighlightNearClipRatio => Ratio(HighlightNearClipPixels);

    public double ShadowClippedRatio => Ratio(ShadowClippedPixels);

    public double ShadowNearClipRatio => Ratio(ShadowNearClipPixels);

    public double RedChannelClippedRatio => Ratio(RedChannelClippedPixels);

    public double GreenChannelClippedRatio => Ratio(GreenChannelClippedPixels);

    public double BlueChannelClippedRatio => Ratio(BlueChannelClippedPixels);

    /// <summary>True when more than half of the frame sits at or below the near-clip shadow threshold -
    /// the practical definition of "this frame is effectively black" used by the summary.</summary>
    public bool IsEssentiallyBlack => ShadowNearClipRatio > 0.5;

    /// <summary>Audit QA-H2 (metrics 1.7): luma at the 0.5th and 99.5th percentiles, and their difference. A low-key frame
    /// (mostly black with a lit subject) is <see cref="IsEssentiallyBlack"/> yet has a wide tonal range; a capped or
    /// grossly underexposed frame has none. Optional so stored results without them still read (0 = not measured).</summary>
    public int LowPercentileValue { get; init; }

    public int HighPercentileValue { get; init; }

    public int TonalRange { get; init; }

    /// <summary>Minimum <see cref="TonalRange"/> (luma levels) for the frame to carry usable tonal information.</summary>
    public const int MinimumTonalRange = 24;

    /// <summary>The frame has a usable tonal range (false also for results stored before metrics 1.7).</summary>
    public bool HasTonalRange => TonalRange >= MinimumTonalRange;

    private double Ratio(int count) => TotalPixels <= 0 ? 0 : (double)count / TotalPixels;
}
