namespace PentaxK200D.Core.Models.Analysis;

/// <summary>Who set a <see cref="RegionOfInterest"/>.</summary>
public enum RegionSource
{
    /// <summary>The photographer drew it on the preview.</summary>
    User,

    /// <summary>Built from the region of the AF point the camera used (no region was drawn).</summary>
    AfPoint
}

/// <summary>
/// Contrast/colour/ROI design 20 Nov 2026 §5.1 (metrics 2.6): the photographer's subject - a rectangle in fractions
/// (0-1) of the camera's <b>native sensor frame</b>, like the AF-point geometry, so it is independent of the decode size and
/// of how the preview is turned. <see cref="X"/>/<see cref="Y"/> are the top-left corner.
/// </summary>
public sealed record RegionOfInterest(double X, double Y, double Width, double Height, RegionSource Source)
{
    /// <summary>Smallest accepted width and height, as a fraction of the frame.</summary>
    public const double MinimumSide = 0.02;

    /// <summary>The rectangle clipped to the frame; null when what is left is narrower or lower than
    /// <see cref="MinimumSide"/> (or not finite).</summary>
    public static RegionOfInterest? TryCreate(double x, double y, double width, double height, RegionSource source) =>
        TryCreate(x, y, width, height, source, MinimumSide);

    /// <summary>As <see cref="TryCreate(double, double, double, double, RegionSource)"/> with another smallest side - a detected text
    /// line is far lower than a region anyone draws (ONNX plan v7 M7).</summary>
    public static RegionOfInterest? TryCreate(double x, double y, double width, double height, RegionSource source, double minimumSide)
    {
        if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(width) || !double.IsFinite(height))
        {
            return null;
        }

        var left = Math.Clamp(Math.Min(x, x + width), 0, 1);
        var right = Math.Clamp(Math.Max(x, x + width), 0, 1);
        var top = Math.Clamp(Math.Min(y, y + height), 0, 1);
        var bottom = Math.Clamp(Math.Max(y, y + height), 0, 1);
        return right - left < minimumSide || bottom - top < minimumSide
            ? null
            : new RegionOfInterest(left, top, right - left, bottom - top, source);
    }
}

/// <summary>
/// Contrast/colour/ROI design §5.1: the one place that maps native-frame fractions to the fractions of a decode that was
/// already turned by EXIF Orientation 5-8 (and back) - the same transform <c>LumaImage.WithOrientation</c> applies to pixels.
/// Any other <c>appliedOrientation</c> (0, 1, ...) means the decode is in the native frame and nothing moves.
/// </summary>
public static class RegionGeometry
{
    public static (double X, double Y) MapPoint((double X, double Y) native, int appliedOrientation) => appliedOrientation switch
    {
        5 => (native.Y, native.X),
        6 => (1 - native.Y, native.X),
        7 => (1 - native.Y, 1 - native.X),
        8 => (native.Y, 1 - native.X),
        _ => native
    };

    public static (double X, double Y) UnmapPoint((double X, double Y) buffer, int appliedOrientation) => appliedOrientation switch
    {
        5 => (buffer.Y, buffer.X),
        6 => (buffer.Y, 1 - buffer.X),
        7 => (1 - buffer.Y, 1 - buffer.X),
        8 => (1 - buffer.Y, buffer.X),
        _ => buffer
    };

    /// <summary>A native-frame rectangle in the turned decode: two opposite corners mapped, then normalised.</summary>
    public static RegionOfInterest MapRect(RegionOfInterest native, int appliedOrientation) =>
        Corners(native, p => MapPoint(p, appliedOrientation));

    /// <summary>A rectangle of the turned decode back in the native frame.</summary>
    public static RegionOfInterest UnmapRect(RegionOfInterest buffer, int appliedOrientation) =>
        Corners(buffer, p => UnmapPoint(p, appliedOrientation));

    private static RegionOfInterest Corners(RegionOfInterest rect, Func<(double X, double Y), (double X, double Y)> map)
    {
        var a = map((rect.X, rect.Y));
        var b = map((rect.X + rect.Width, rect.Y + rect.Height));
        return new RegionOfInterest(
            Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y), rect.Source);
    }
}
