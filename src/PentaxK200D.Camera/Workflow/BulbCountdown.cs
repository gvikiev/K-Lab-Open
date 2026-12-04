using System.Globalization;

namespace PentaxK200D.Camera.Workflow;

/// <summary>One frame of the Bulb countdown (roadmap A1 / 2.2): an app-side estimate - the camera reports no progress.</summary>
public sealed record BulbCountdownState(string ElapsedText, string RemainingText, double Progress, bool CanStillClose);

/// <summary>
/// 18 Nov 2026 UX audit, section 5 (BulbExposureTimer): the countdown text and progress that used to be computed inside
/// <c>CaptureViewModel</c>, moved here unchanged so it can be tested; the view model keeps only the timer and the stopwatch.
/// </summary>
public static class BulbCountdown
{
    public static BulbCountdownState Compute(TimeSpan elapsed, TimeSpan requested)
    {
        var remaining = requested - elapsed;
        var elapsedText = $"{FormatMinutesSeconds(elapsed)} of {FormatMinutesSeconds(requested)} elapsed";
        var progress = requested > TimeSpan.Zero ? Math.Clamp(elapsed.TotalSeconds / requested.TotalSeconds, 0, 1) : 1;

        return remaining > TimeSpan.Zero
            // Round up, so "0:00 left" only appears once the estimate has really run out.
            ? new BulbCountdownState(
                elapsedText,
                $"Bulb {FormatMinutesSeconds(TimeSpan.FromSeconds(Math.Ceiling(remaining.TotalSeconds)))} left · estimate",
                progress,
                CanStillClose: true)
            : new BulbCountdownState(elapsedText, "Bulb time up · waiting for the camera to close and download", progress, CanStillClose: false);
    }

    /// <summary>"0:42", "12:05", "60:00" - whole seconds, truncated.</summary>
    public static string FormatMinutesSeconds(TimeSpan value)
    {
        var totalSeconds = Math.Max(0, (int)value.TotalSeconds);
        return $"{(totalSeconds / 60).ToString(CultureInfo.InvariantCulture)}:{(totalSeconds % 60).ToString("00", CultureInfo.InvariantCulture)}";
    }
}
