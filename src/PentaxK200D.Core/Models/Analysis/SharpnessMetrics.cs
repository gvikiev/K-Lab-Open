namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Sharpness indicators. There is no single "sharpness" number that is meaningful across scenes, so this
/// reports several gradient/edge statistics plus the classic Laplacian variance as a supporting figure only.
/// <para>
/// All values are in 8-bit luma units on the analysed (downscaled) decode. They are comparable between
/// captures from the same body analysed with the same options, and are not a verdict on focus: a sharp
/// subject against a blurred background and a soft subject against a sharp background can produce the same
/// gradient statistics. Laplacian variance alone is reported for compatibility with common tooling, and is
/// explicitly labelled as not being the conclusion.
/// </para>
/// </summary>
public sealed record SharpnessMetrics
{
    /// <summary>Mean gradient magnitude, where the gradient is a central difference divided by 2.</summary>
    public required double MeanGradient { get; init; }

    public required double GradientP50 { get; init; }

    public required double GradientP90 { get; init; }

    public required double GradientP99 { get; init; }

    /// <summary>Fraction of pixels whose gradient exceeds <see cref="EdgeGradientThreshold"/>. Zero (or very
    /// near it) means the frame has essentially no structure to judge.</summary>
    public required double EdgeDensity { get; init; }

    /// <summary>The gradient magnitude used as the "this is an edge" cut-off (default 10).</summary>
    public required double EdgeGradientThreshold { get; init; }

    /// <summary>Variance of the 4-neighbour Laplacian. A supporting indicator, not a verdict - it rises with
    /// noise and with JPEG ringing as readily as with real detail.</summary>
    public required double LaplacianVariance { get; init; }


    public required MetricConfidence Confidence { get; init; }

    /// <summary>Audit QA-M8 (metrics 1.8): what <see cref="Confidence"/> is based on, in words ("edge density 2.0 %").</summary>
    public string ConfidenceBasis { get; init; } = string.Empty;

    public IReadOnlyList<string> Caveats { get; init; } = [];
}
