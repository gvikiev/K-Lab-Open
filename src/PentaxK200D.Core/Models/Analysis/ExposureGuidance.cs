namespace PentaxK200D.Core.Models.Analysis;

/// <summary>What <see cref="ExposureGuidance.SuggestedShiftEv"/> is based on.</summary>
public enum ExposureGuidanceBasis
{
    /// <summary>Not enough to suggest anything (black frame, no colour data).</summary>
    None,

    /// <summary>The brightest tones sit within the safety margin of clipping: exposure is already "to the right".</summary>
    WellPlaced,

    /// <summary>Highlights have unused headroom: the next shot can be brighter without clipping them.</summary>
    HighlightHeadroom,

    /// <summary>Highlights are clipped: the next shot should be darker. The clipped amount is unknown, so the shift is a starting point.</summary>
    HighlightsClipped,

    /// <summary>Audit QA-H1 (metrics 1.7): too little signal to judge headroom - the brightest tones are too dark or the
    /// tonal range too narrow (black frame, lens cap, far too little light). No shift is suggested.</summary>
    InsufficientSignal
}

/// <summary>
/// Analysis 1.4 (no Live View on the K200D): exposure guidance for the <b>next</b> shot, derived from the brightest
/// tones of this one - the test-shot loop a photographer otherwise does by eye on the rear LCD's histogram.
/// <para>
/// Every number is computed from the file's 8-bit values with the sRGB transfer curve. The camera's real JPEG tone
/// curve is steeper than sRGB near white, so a headroom in EV is an approximation; it errs on the safe side because
/// <see cref="SafetyMarginEv"/> is kept back. Nothing here infers shutter, aperture or ISO from pixels - the shift is
/// an exposure change the photographer may apply with the settings of their choice.
/// </para>
/// </summary>
public sealed record ExposureGuidance
{
    public required ExposureGuidanceBasis Basis { get; init; }

    /// <summary>Value (0-255) of the brightest channel at <see cref="BrightPercentile"/> of the pixels.</summary>
    public required double BrightestValue { get; init; }

    /// <summary>Percentile used for <see cref="BrightestValue"/> (a few specular highlights should not decide).</summary>
    public required double BrightPercentile { get; init; }

    /// <summary>Share of pixels with at least one channel at or above the clip threshold.</summary>
    public required double AnyChannelClippedRatio { get; init; }

    /// <summary>EV the brightest tones can rise before reaching 255 (sRGB approximation); null when clipped.</summary>
    public double? HighlightHeadroomEv { get; init; }

    /// <summary>Median luma (0-255).</summary>
    public required double MedianLuma { get; init; }

    /// <summary>Median luma relative to middle grey (sRGB 118 = 18 %), in EV; negative = darker than middle grey.</summary>
    public required double MidtoneOffsetEv { get; init; }

    /// <summary>Share of pixels at or below the deep-shadow threshold (luma 16).</summary>
    public required double DeepShadowRatio { get; init; }

    /// <summary>The suggested exposure change for the next shot in 1/3-EV steps (0 when none).</summary>
    public required double SuggestedShiftEv { get; init; }

    /// <summary>EV kept back from 255 when suggesting a brighter exposure.</summary>
    public required double SafetyMarginEv { get; init; }

    /// <summary>Both ends are lost at once: clipped highlights and a large deep-shadow area.</summary>
    public required bool DynamicRangeExceeded { get; init; }

    public IReadOnlyList<string> Caveats { get; init; } = [];
}
