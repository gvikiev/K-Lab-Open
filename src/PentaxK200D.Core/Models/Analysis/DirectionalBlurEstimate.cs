namespace PentaxK200D.Core.Models.Analysis;

/// <summary>How far the directional check got.</summary>
public enum DirectionalBlurStatus
{
    /// <summary>Not attempted (disabled by options, or the image is too small for the transform window).</summary>
    NotEvaluated,

    /// <summary>Attempted, but the frame does not support a directional claim. This is a legitimate,
    /// common answer - most photographs are not directionally smeared.</summary>
    Inconclusive,

    /// <summary>The frame shows a directional pattern strong enough to report, with its confidence.</summary>
    Evidence
}

/// <summary>
/// Directional-smear evidence estimated from the orientation distribution of high-frequency energy.
/// <para>
/// <b>What this is:</b> a measurement that high-frequency energy is concentrated along one axis, plus the
/// direction of that axis. Motion blur along a line suppresses detail in that direction and leaves a
/// characteristic trough-and-ridge pattern in the frequency plane.
/// </para>
/// <para>
/// <b>What this is not:</b> proof of camera shake. Subject motion, panning with a moving subject,
/// directional texture in the scene, in-camera sharpening, JPEG quantisation and resampling all produce
/// axis-aligned structure too. The summary therefore says "a directional pattern consistent with...", and
/// the status is <see cref="DirectionalBlurStatus.Inconclusive"/> unless several independent conditions hold
/// at once (meaningful contrast, enough edge pixels, strong anisotropy, and agreement between the gradient
/// histogram and the frequency-domain estimate).
/// </para>
/// <para>
/// <see cref="SmearAngleDegrees"/> is in the <b>displayed</b> orientation: the EXIF orientation is applied
/// before reporting, because WIC does not rotate the pixels it decodes.
/// </para>
/// </summary>
public sealed record DirectionalBlurEstimate
{
    public required DirectionalBlurStatus Status { get; init; }

    /// <summary>Direction of the smear, in degrees, 0-180 measured clockwise from the +X axis of the
    /// displayed image. Null unless <see cref="Status"/> is <see cref="DirectionalBlurStatus.Evidence"/>.</summary>
    public double? SmearAngleDegrees { get; init; }

    /// <summary>Anisotropy of the angular energy profile, <c>(max − min) / (max + min)</c>, 0 = isotropic.</summary>
    public double? Anisotropy { get; init; }

    /// <summary>Anisotropy from the gradient-orientation histogram - the cheap, independent second opinion.</summary>
    public double? GradientHistogramAnisotropy { get; init; }

    public required MetricConfidence Confidence { get; init; }

    /// <summary>Audit QA-M8 (metrics 1.8): what <see cref="Confidence"/> is based on ("weaker estimate 0.46").</summary>
    public string ConfidenceBasis { get; init; } = string.Empty;

    /// <summary>Audit QA-M4 (metrics 1.9): the frequency estimate's window - side in pixels and its share of the
    /// analysed frame (the gradient estimate uses the whole frame). 0 when the check did not run.</summary>
    public int WindowSize { get; init; }

    public double WindowAreaFraction { get; init; }

    /// <summary>Number of pixels that passed the edge threshold and therefore contributed to the histogram.</summary>
    public required long EdgePixelCount { get; init; }

    /// <summary>Fraction of pixels that passed the edge threshold.</summary>
    public required double EdgePixelFraction { get; init; }

    /// <summary>Why the check did not produce evidence, when it did not.</summary>
    public string? Reason { get; init; }

    public IReadOnlyList<string> Caveats { get; init; } = [];
}
