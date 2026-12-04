using System.Globalization;

namespace PentaxK200D.Camera.Workflow;

/// <summary>
/// The camera is the source of truth (docs/camera-sync-30Nov2026.md): how a value the camera reports is written in its
/// field, and whether what the field holds is a different value that has to be sent. Texts are the ones the camera
/// service's parsers accept.
/// </summary>
public static class CameraFieldValues
{
    /// <summary>The status writes a shutter speed as "num/den" ("1/125", "5/10" = half a second) or whole seconds.
    /// Null when nothing is reported.</summary>
    public static string? Shutter(string? reported)
    {
        if (!TryShutter(reported, out var seconds))
        {
            return null;
        }

        var text = reported!.Trim();
        return text.StartsWith("1/", StringComparison.Ordinal) && text != "1/1"
            ? text
            : seconds.ToString("0.###", CultureInfo.InvariantCulture);
    }

    public static string? Aperture(string? reported) =>
        TryNumber(reported, out var f) && f > 0 ? f.ToString("0.#", CultureInfo.InvariantCulture) : null;

    public static string? Iso(int? reported) =>
        reported is > 0 and var iso ? iso.ToString(CultureInfo.InvariantCulture) : null;

    public static string? ExposureCompensation(double? reported) =>
        reported?.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);

    public static bool SameShutter(string? a, string? b) =>
        TryShutter(a, out var x) && TryShutter(b, out var y) && Math.Abs(x - y) <= 1e-6 * Math.Max(x, y);

    public static bool SameNumber(string? a, string? b) =>
        TryNumber(a, out var x) && TryNumber(b, out var y) && Math.Abs(x - y) < 0.05;

    private static bool TryNumber(string? text, out double value) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static bool TryShutter(string? text, out double seconds)
    {
        seconds = 0;
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return false;
        }

        var slash = trimmed.IndexOf('/');
        if (slash < 0)
        {
            return TryNumber(trimmed, out seconds) && seconds > 0;
        }

        if (!TryNumber(trimmed[..slash], out var numerator) || !TryNumber(trimmed[(slash + 1)..], out var denominator)
            || numerator <= 0 || denominator <= 0)
        {
            return false;
        }

        seconds = numerator / denominator;
        return true;
    }
}
