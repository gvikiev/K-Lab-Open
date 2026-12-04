namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Everything measured from the analysed pixels. All members are nullable-by-absence where the metric could
/// not run, so a partial result is representable without inventing zeros.
/// </summary>
public sealed record ImageQualityMetrics
{
    /// <summary>Dimensions of the decode the metrics were computed on (not the file's dimensions).</summary>
    public required int AnalyzedPixelWidth { get; init; }

    public required int AnalyzedPixelHeight { get; init; }

    /// <summary>Audit QA-M3 (metrics 1.8): the frame size in its displayed orientation (after EXIF rotation); equals the
    /// analysed size unless the orientation swaps the axes. 0 in results stored before 1.8.</summary>
    public int DisplayedPixelWidth { get; init; }

    public int DisplayedPixelHeight { get; init; }

    /// <summary>Orientation guard 20 Nov 2026 (metrics 2.4): true when the decoded pixels were already rotated to the
    /// displayed orientation (EXIF Orientation 5-8 with a portrait decode from a landscape sensor) - the blur angle used them
    /// as they are and the AF regions were mapped into them. ⚠ Hardware-unverified: no vertical K200D PEF was available to
    /// show whether its embedded preview is stored rotated; a 180-degree or mirrored pre-rotation cannot be detected.
    /// False in results stored before 2.4.</summary>
    public bool PixelsAlreadyOriented { get; init; }

    /// <summary>Mean luma in 0-255 units, before any normalisation. Reported because a frame can be too
    /// dark or too bright for the other metrics to mean much.</summary>
    public required double MeanLuma { get; init; }

    public required ClippingMetrics Clipping { get; init; }

    /// <summary>256-bin luma/R/G/B histogram of the same decoded pixels (roadmap A2). Null when it could not
    /// be computed; a missing histogram never invalidates the other metrics. Describes the decoded JPEG or
    /// embedded preview, not RAW data - see <see cref="ImageHistogram.SourceDescription"/>.</summary>
    public ImageHistogram? Histogram { get; init; }

    public required NoiseEstimate Noise { get; init; }

    public required SharpnessMetrics Sharpness { get; init; }

    public required DirectionalBlurEstimate DirectionalBlur { get; init; }

    /// <summary>Sharpness in a region around the AF point the camera reports as focused, compared with the
    /// rest of the frame. <see cref="FocusPointSharpnessStatus.NotEvaluated"/> is a normal value (no focused
    /// AF point was available), not an absence - see <see cref="FocusPointSharpness"/>.</summary>
    public required FocusPointSharpness FocusPoint { get; init; }

    /// <summary>Analysis 1.4: exposure guidance for the next shot (null when no colour data was decoded).</summary>
    public ExposureGuidance? ExposureGuidance { get; init; }

    /// <summary>Analysis 1.4: zone sharpness grid and the preview overlay masks (null for a frame too small).</summary>
    public FocusMap? FocusMap { get; init; }

    /// <summary>Analysis 1.5: sharpness of all 11 AF-point regions relative to the frame's sharpest zone (the "AF
    /// points" overlay); null for a frame too small.</summary>
    public IReadOnlyList<AfPointSharpness>? AfPoints { get; init; }

    public NoReferenceQualityResult? NoReferenceQuality { get; init; }

    /// <summary>Contrast/colour/ROI design 20 Nov 2026 (metrics 2.5): RMS and local contrast of the frame; null before 2.5.</summary>
    public ContrastMetrics? Contrast { get; init; }

    /// <summary>Metrics 2.5: neutral cast, saturation and chroma noise of the frame; null before 2.5 or without colour data.</summary>
    public ColourMetrics? Colour { get; init; }

    /// <summary>Metrics 2.5: white-balance preset advice for the next shot; null before 2.5 or without colour data.</summary>
    public WhiteBalanceGuidance? WhiteBalanceGuidance { get; init; }

    /// <summary>Metrics 2.6: the subject region - drawn by the photographer, else the used AF point's region; null without
    /// either (or before 2.6).</summary>
    public RegionMetrics? Region { get; init; }

    /// <summary>Metrics 2.10 (ONNX plan v7 T5.1): the main horizontal line and its tilt in the displayed orientation; null before 2.10.</summary>
    public HorizonEstimate? Horizon { get; init; }

    /// <summary>Metrics 2.11 (ONNX plan v7 T5.2): how the long near-vertical lines converge (keystone) in the displayed orientation;
    /// null before 2.11.</summary>
    public KeystoneEstimate? Keystone { get; init; }

    /// <summary>Metrics 2.12 (ONNX plan v7 T5.3): the sky-like area at the top of the displayed picture and how much of it is blown out;
    /// null before 2.12.</summary>
    public SkyEstimate? Sky { get; init; }

    /// <summary>Metrics 2.13 (ONNX plan v7 T5.4): this frame's evidence about sensor dust, in the native frame; null before 2.13, for a
    /// frame not recorded at f/8 or smaller (or without a recorded f-number), or too small to search. One frame proves nothing - the
    /// session's frames are combined.</summary>
    public DustEvidence? Dust { get; init; }

    /// <summary>Metrics 2.14 (ONNX plan v7 T5.6): a 64-bit perceptual hash of the displayed (upright) picture - shots whose hashes differ in
    /// few bits show the same scene and framing; null before 2.14 or for a frame under 32 px.</summary>
    public ulong? PerceptualHash { get; init; }

    /// <summary>Version of the metric definitions. Bump when a formula or threshold changes so stored
    /// results are never silently compared across incompatible definitions.</summary>
    public required string MetricsVersion { get; init; }

    public IReadOnlyList<string> Caveats { get; init; } = [];
}
