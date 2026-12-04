namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Estimated noise level from low-texture regions, reported as a <b>noise level</b> and never as an ISO
/// value: pixel noise cannot recover the ISO the camera used (ISO is EXIF-only in this app).
/// <para>
/// Method: the analysed image is split into square tiles; tiles that are clipped or that contain real
/// structure are discarded; on the remainder, a 3x3 median is subtracted from each pixel and the residual's
/// median absolute deviation is scaled to a Gaussian-equivalent sigma
/// (<c>σ ≈ 1.4826 · median|r − median(r)|</c>). The median across accepted tiles is reported.
/// </para>
/// <para>
/// Caveat that matters: the analysis decode is downscaled (see
/// <see cref="PhotoAnalysisOptions.MaxDecodePixelWidth"/>), and downscaling averages neighbouring pixels,
/// which suppresses uncorrelated noise. The number is therefore a noise level <i>at the analysed scale</i>,
/// comparable between captures analysed with the same options, not an absolute sensor figure.
/// </para>
/// </summary>
public sealed record NoiseEstimate
{
    /// <summary>False when too few suitable regions were found; all numeric properties are then null.</summary>
    public required bool IsEstimated { get; init; }

    /// <summary>Gaussian-equivalent sigma in 8-bit luma units (0-255 scale) at the analysed scale.</summary>
    public double? Sigma { get; init; }

    /// <summary><c>Sigma / 255</c>, for comparing against 0-1 thresholds.</summary>
    public double? NormalizedLevel { get; init; }

    /// <summary>25th percentile of the accepted per-tile sigmas.</summary>
    public double? SigmaP25 { get; init; }

    /// <summary>75th percentile of the accepted per-tile sigmas - a wide spread means the estimate is
    /// being contaminated by texture rather than measuring a uniform noise floor.</summary>
    public double? SigmaP75 { get; init; }

    /// <summary>Number of tiles whose sigma contributed to the reported value.</summary>
    public required int AcceptedTileCount { get; init; }

    /// <summary>Number of uncapped, unclipped tiles that were candidates at all.</summary>
    public required int CandidateTileCount { get; init; }

    public required MetricConfidence Confidence { get; init; }

    /// <summary>Audit QA-M8 (metrics 1.8): what <see cref="Confidence"/> is based on ("41 flat tiles of 323, p75/median 1.2").</summary>
    public string ConfidenceBasis { get; init; } = string.Empty;

    /// <summary>Audit QA-M6 (metrics 1.9): an independent estimate on the same accepted tiles (Immerkaer's Laplacian
    /// operator, unbiased on white noise), shown beside <see cref="Sigma"/>, which reads about 0.84 of the additive sigma.
    /// When the two disagree by more than 20 % the confidence is lowered.</summary>
    public double? AlternativeSigma { get; init; }

    /// <summary>Short name of the method, so a stored result stays interpretable.</summary>
    public required string Method { get; init; }

    /// <summary>Why no estimate was produced, when <see cref="IsEstimated"/> is false.</summary>
    public string? Reason { get; init; }

    public IReadOnlyList<string> Caveats { get; init; } = [];
}
