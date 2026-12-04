using System.Globalization;

namespace PentaxK200D.Camera.Services;

/// <summary>
/// Parses the Bulb duration a user types on the Capture page (roadmap A1 / 2.2). Lives here, next to the other
/// value parsers in <see cref="PentaxPslrCameraService"/>, so it is covered by <c>PentaxK200D.Camera.Tests</c>
/// (the App has no test project) and the view model keeps exactly one rule. Public, not internal: the App
/// calls it directly.
/// </summary>
public static class BulbDurationParser
{
    /// <summary>Upper bound kept from the original App-side parser: long enough for any sane Bulb shot, short
    /// enough that a typo (an extra zero) doesn't accidentally start an hours-long exposure.</summary>
    public static readonly TimeSpan MaxDuration = TimeSpan.FromSeconds(3600);

    /// <summary>
    /// Accepts plain seconds (<c>"90"</c>, <c>"90.5"</c>) or minutes and seconds (<c>"1:30"</c>,
    /// <c>"59:59"</c>, <c>"60:00"</c>), invariant culture, surrounding whitespace ignored. The result must be
    /// &gt; 0 and &lt;= <see cref="MaxDuration"/>. Returns false - never a default duration - for empty input,
    /// signs, exponents, NaN/infinity, more than one colon, or a seconds part that isn't exactly two digits
    /// below 60 in the <c>M:SS</c> form.
    /// </summary>
    public static bool TryParse(string? value, out TimeSpan duration)
    {
        duration = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        double totalSeconds;

        var colonIndex = text.IndexOf(':');
        if (colonIndex >= 0)
        {
            var minutesText = text[..colonIndex];
            var secondsText = text[(colonIndex + 1)..];
            if (minutesText.Length is < 1 or > 2
                || secondsText.Length != 2
                || !IsAllAsciiDigits(minutesText)
                || !IsAllAsciiDigits(secondsText))
            {
                return false;
            }

            var minutes = int.Parse(minutesText, NumberStyles.None, CultureInfo.InvariantCulture);
            var seconds = int.Parse(secondsText, NumberStyles.None, CultureInfo.InvariantCulture);
            if (seconds >= 60)
            {
                return false;
            }

            totalSeconds = (minutes * 60) + seconds;
        }
        else if (!double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out totalSeconds)
                 || !double.IsFinite(totalSeconds))
        {
            return false;
        }

        if (totalSeconds <= 0 || totalSeconds > MaxDuration.TotalSeconds)
        {
            return false;
        }

        duration = TimeSpan.FromSeconds(totalSeconds);
        return true;
    }

    private static bool IsAllAsciiDigits(string text)
    {
        foreach (var c in text)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }
}
