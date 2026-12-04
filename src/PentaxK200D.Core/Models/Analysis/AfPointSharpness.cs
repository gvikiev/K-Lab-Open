namespace PentaxK200D.Core.Models.Analysis;

/// <summary>How an AF point's region compares with the sharpest detail in the frame.</summary>
public enum AfPointSharpnessState
{
    /// <summary>The region has fine detail at or near the frame's sharpest level.</summary>
    Sharp,

    /// <summary>The region has detail, but clearly less than the sharpest part of the frame.</summary>
    Soft,

    /// <summary>The region has too little structure to judge (plain wall, sky, defocused everywhere).</summary>
    NoDetail
}

/// <summary>
/// Analysis 1.5: the sharpness of one of the K200D's 11 AF-point regions - drawn as the "AF points" overlay so the
/// photographer sees where focus landed without Live View, even when the body chose the point itself (it does not
/// record which). Measured on the same approximate regions as <see cref="FocusPointSharpness"/> (positions from one
/// community measurement; Pentax publishes none).
/// </summary>
public sealed record AfPointSharpness
{
    public required AfPoint Point { get; init; }

    /// <summary>Region centre and size as fractions of the analysed decode's layout - the native sensor frame, or the turned
    /// frame when the decode already arrived rotated (orientation guard, metrics 2.4). Since the upright preview (20 Nov 2026)
    /// the app's overlay layer turns these to the picture on screen; they are not screen fractions.</summary>
    public required double CenterX { get; init; }

    public required double CenterY { get; init; }

    public required double WidthFraction { get; init; }

    public required double HeightFraction { get; init; }

    /// <summary>90th-percentile gradient inside the region (0-255 per pixel at the analysed scale).</summary>
    public required double GradientP90 { get; init; }

    /// <summary>Region detail relative to the frame's sharpest zone (0-1; 1 = as sharp as anything in the frame).</summary>
    public required double Relative { get; init; }

    public required AfPointSharpnessState State { get; init; }
}
