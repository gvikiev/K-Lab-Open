namespace PentaxK200D.Core.Models.Analysis;

/// <summary>Whether a sky-like area was found at the top of the picture.</summary>
public enum SkyStatus
{
    /// <summary>Not attempted (frame too small).</summary>
    NotEvaluated,

    /// <summary>No smooth sky-like area joined to the top edge, or one that nothing marks as sky (a bright studio wall without blue
    /// or a horizon below it) - common and legitimate.</summary>
    NotFound,

    Found
}

/// <summary>
/// ONNX plan v7 M5 / T5.3 (metrics 2.12): the sky-like area at the top of the <b>displayed</b> (upright) picture and how much of it is
/// blown out. A heuristic segmentation - smooth, bright, blue or white cells joined to the top edge - not knowledge of the scene, so it
/// stays conservative: an area nothing marks as sky reports <see cref="SkyStatus.NotFound"/>, and the confidence is never above Medium.
/// </summary>
public sealed record SkyEstimate
{
    public required SkyStatus Status { get; init; }

    /// <summary>Share of the frame the sky-like area covers, 0-1.</summary>
    public double? Coverage { get; init; }

    /// <summary>Share of the sky-like area whose brightness is at white (luma ≥ the highlight-clip level) - detail lost there.</summary>
    public double? ClippedShare { get; init; }

    /// <summary>Share of the sky-like area with at least one colour channel at white - colour lost there (often the blue channel first,
    /// turning a deep sky pale or cyan) even where the brightness is not.</summary>
    public double? ChannelClippedShare { get; init; }

    /// <summary>The cell grid of <see cref="Mask"/> in the upright picture (columns across, rows down); 0 without a mask.</summary>
    public int MaskColumns { get; init; }

    public int MaskRows { get; init; }

    /// <summary>One byte per cell, row-major from the top-left of the upright picture: 0 = not sky, 1 = sky, 2 = sky with most of the
    /// cell at white. Empty unless <see cref="SkyStatus.Found"/>.</summary>
    public byte[] Mask { get; init; } = [];

    public MetricConfidence Confidence { get; init; }

    public string? Reason { get; init; }
}
