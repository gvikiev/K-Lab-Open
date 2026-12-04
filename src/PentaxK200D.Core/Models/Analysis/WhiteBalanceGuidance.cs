namespace PentaxK200D.Core.Models.Analysis;

/// <summary>What <see cref="WhiteBalanceGuidance"/> is based on.</summary>
public enum WhiteBalanceGuidanceBasis
{
    /// <summary>Too few neutral tones to judge a cast.</summary>
    NoNeutral,

    /// <summary>A cast is measured, but the white balance this frame used is unknown, so no preset is suggested.</summary>
    UnknownWhiteBalance,

    /// <summary>The neutral tones are neutral enough.</summary>
    Neutral,

    /// <summary>A cast is measured, but no other preset would correct it (already that preset, Manual, or no better one).</summary>
    Cast,

    /// <summary>A different preset is suggested for the next shot.</summary>
    Suggestion
}

/// <summary>
/// Contrast/colour/ROI design 20 Nov 2026 (metrics 2.5): a white-balance preset for the next shot, from the neutral cast of
/// this one and the preset it was shot with. Always an inference (warm light may be intended); confidence never above
/// Medium until the thresholds are calibrated. Nothing is sent to the camera.
/// </summary>
public sealed record WhiteBalanceGuidance
{
    public WhiteBalanceGuidanceBasis Basis { get; init; }

    public double? CastA { get; init; }

    public double? CastB { get; init; }

    /// <summary>The preset this frame was shot with (maker note or EXIF); null when unknown.</summary>
    public PentaxK200D.Core.Models.WhiteBalanceMode? UsedWhiteBalance { get; init; }

    /// <summary>The preset suggested for the next shot; null unless <see cref="Basis"/> is Suggestion.</summary>
    public PentaxK200D.Core.Models.WhiteBalanceMode? SuggestedWhiteBalance { get; init; }

    public MetricConfidence Confidence { get; init; }

    /// <summary>"frame" or "region": whose neutral tones were judged.</summary>
    public string NeutralSource { get; init; } = "frame";

    public IReadOnlyList<string> Caveats { get; init; } = [];
}
