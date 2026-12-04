namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Contrast/colour/ROI design 20 Nov 2026 (metrics 2.5): colour of the decoded file in CIELAB (D65). The neutral cast is
/// measured on light, unclipped, low-chroma pixels - the tones that should be grey - so a dominant saturated colour does
/// not pull it. It describes the JPEG after the camera's white balance, not the light itself.
/// </summary>
public sealed record ColourMetrics
{
    /// <summary>"sRGB" or "Adobe RGB": the space the conversion assumed (from EXIF; anything else is treated as sRGB).</summary>
    public string ColourSpace { get; init; } = "sRGB";

    /// <summary>Pixels that qualified as neutral candidates.</summary>
    public long NeutralCandidateCount { get; init; }

    /// <summary><see cref="NeutralCandidateCount"/> as a share of the measured pixels.</summary>
    public double NeutralCandidateFraction { get; init; }

    /// <summary>Mean a* of the neutral candidates (negative = green, positive = magenta); null when too few.</summary>
    public double? NeutralCastA { get; init; }

    /// <summary>Mean b* of the neutral candidates (negative = blue/cool, positive = yellow/warm); null when too few.</summary>
    public double? NeutralCastB { get; init; }

    /// <summary>Why the cast is null.</summary>
    public string? NeutralReason { get; init; }

    /// <summary>Mean chroma C*ab of the pixels without a clipped channel: how saturated the frame is.</summary>
    public double MeanChroma { get; init; }

    /// <summary>Rules mode RM-2b (metrics 2.16): mean a* of the same pixels as <see cref="MeanChroma"/> - every pixel without a
    /// clipped channel, not only the neutral candidates - the frame's overall green (negative) / magenta (positive) shift, its
    /// subject colours included; null when no pixel is unclipped.</summary>
    public double? MeanA { get; init; }

    /// <summary>Rules mode RM-2b (metrics 2.16): mean b* of those pixels - the overall blue/cool (negative) / yellow/warm
    /// (positive) shift; null when no pixel is unclipped.</summary>
    public double? MeanB { get; init; }

    /// <summary>Chroma noise: robust sigma of Cb on the noise estimator's flat tiles (0-255 units); null when unknown.</summary>
    public double? ChromaNoiseCb { get; init; }

    /// <summary>Chroma noise: robust sigma of Cr on the same tiles; null when unknown.</summary>
    public double? ChromaNoiseCr { get; init; }

    /// <summary>Why the chroma noise is null.</summary>
    public string? ChromaNoiseReason { get; init; }

    public IReadOnlyList<string> Caveats { get; init; } = [];
}
