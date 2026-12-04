namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Contrast/colour/ROI design 20 Nov 2026 (metrics 2.5): how far the tones spread. Measured on BT.709 luma of the decode.
/// </summary>
public sealed record ContrastMetrics
{
    /// <summary>Standard deviation of luma over all pixels, divided by 255 (0 = flat, 0.5 = half black, half white). Not
    /// divided by the mean, so a low-key frame does not explode the value.</summary>
    public double RmsContrast { get; init; }

    /// <summary>Mean of the per-cell luma standard deviation / 255 over full <see cref="CellSize"/> cells: how pronounced
    /// the detail is, independent of the overall spread. Null when the frame holds no full cell (nothing was measured).</summary>
    public double? LocalContrast { get; init; }

    /// <summary>p99.5 - p0.5 of luma, the same definition as <see cref="ClippingMetrics.TonalRange"/>.</summary>
    public int TonalRange { get; init; }

    /// <summary>Side of the square cells, in pixels of the analysed decode.</summary>
    public int CellSize { get; init; }
}
