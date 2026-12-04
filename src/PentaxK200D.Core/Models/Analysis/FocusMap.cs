namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// Analysis 1.4: where the detail is. A coarse zone grid of local sharpness (the 90th percentile of the gradient in
/// each zone, normalised to the sharpest zone), plus bit masks for the preview overlays - focus peaking, clipped
/// highlights and blocked shadows - in the native (un-rotated) frame, the same orientation the preview shows.
/// <para>
/// Measured facts about the file's pixels only. "Sharpest zone" says where the strongest fine detail is, which is
/// where focus is <i>most likely</i> to lie; a textureless subject in focus produces no detail either.
/// </para>
/// </summary>
public sealed record FocusMap
{
    public required int Columns { get; init; }

    public required int Rows { get; init; }

    /// <summary>Row-major zone sharpness, 0-1 relative to the sharpest zone (1.0). All zero when the frame has no detail.</summary>
    public required IReadOnlyList<double> ZoneSharpness { get; init; }

    /// <summary>Raw 90th-percentile gradient of the sharpest zone (0-255 units per pixel, analysed scale).</summary>
    public required double SharpestZoneGradient { get; init; }

    /// <summary>Column/row of the sharpest zone; null when the frame has no detail.</summary>
    public int? SharpestColumn { get; init; }

    public int? SharpestRow { get; init; }

    /// <summary>Width/height of the overlay masks in cells (each cell covers <see cref="MaskCellSize"/> analysed pixels).</summary>
    public required int MaskWidth { get; init; }

    public required int MaskHeight { get; init; }

    public required int MaskCellSize { get; init; }

    /// <summary>Gradient a pixel needs to be marked by focus peaking (the larger of an absolute floor and the frame's own 98th percentile).</summary>
    public required double PeakingThreshold { get; init; }

    /// <summary>Packed bits, row-major, LSB first: cells containing a focus-peaking edge.</summary>
    public required byte[] PeakingMask { get; init; }

    /// <summary>Packed bits: cells with at least one pixel whose brightest channel is clipped (>= 250).</summary>
    public required byte[] HighlightMask { get; init; }

    /// <summary>Packed bits: cells whose luma is at or below the shadow clip threshold (&lt;= 5) throughout.</summary>
    public required byte[] ShadowMask { get; init; }

    /// <summary>FR v1.0 FR-PRV-05 (21 Nov 2026): the fixed levels the two masks were made with (MetricThresholds 250 / 5).</summary>
    public const int MaskHighlightLevel = 250;

    public const int MaskShadowLevel = 5;

    /// <summary>FR v1.0 FR-PRV-05: a coarser grid behind the overlay at other levels - each of its cells is 2 x 2 mask cells, so
    /// it costs a quarter of the memory of a per-mask-cell copy (about 54 KB for a 1600-pixel analysis).</summary>
    public const int LevelGridFactor = 2;

    public int LevelGridWidth => (MaskWidth + LevelGridFactor - 1) / LevelGridFactor;

    public int LevelGridHeight => (MaskHeight + LevelGridFactor - 1) / LevelGridFactor;

    /// <summary>Per level-grid cell, the brightest colour channel of any of its pixels (0-255), row-major. Null in results
    /// analysed before it existed - the overlay then shows the fixed masks.</summary>
    public byte[]? LevelMaxChannel { get; init; }

    /// <summary>Per level-grid cell, the smallest of its mask cells' mean luma, each rounded up (0-255): the block is a shadow at a
    /// level when any of its cells is, so a higher shadow level never marks fewer cells than the fixed mask.</summary>
    public byte[]? LevelMeanLuma { get; init; }

    /// <summary>A highlight at <paramref name="level"/> in mask cell (x, y): the exact mask at its own level, else the level
    /// grid when present, else the mask.</summary>
    public bool IsHighlightAt(int x, int y, int level) =>
        level == MaskHighlightLevel || LevelMaxChannel is not { } max || max.Length != LevelGridWidth * LevelGridHeight
            ? IsSet(HighlightMask, x, y)
            : max[LevelIndex(x, y)] >= level;

    /// <summary>A blocked shadow at <paramref name="level"/> in mask cell (x, y), by the same rules.</summary>
    public bool IsShadowAt(int x, int y, int level) =>
        level == MaskShadowLevel || LevelMeanLuma is not { } mean || mean.Length != LevelGridWidth * LevelGridHeight
            ? IsSet(ShadowMask, x, y)
            : mean[LevelIndex(x, y)] <= level;

    private int LevelIndex(int x, int y) => ((y / LevelGridFactor) * LevelGridWidth) + (x / LevelGridFactor);

    /// <summary>True when the bit for cell (x, y) is set in <paramref name="mask"/>.</summary>
    public bool IsSet(byte[] mask, int x, int y)
    {
        var index = (y * MaskWidth) + x;
        return (mask[index >> 3] & (1 << (index & 7))) != 0;
    }
}
