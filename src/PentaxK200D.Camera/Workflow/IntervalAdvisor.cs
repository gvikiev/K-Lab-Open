using System.Globalization;

namespace PentaxK200D.Camera.Workflow;

/// <summary>
/// FR v1.0 FR-INT-02/04 (21 Nov 2026): advice and progress for an interval sequence. The minimum interval comes from what
/// frames really took in this session (shutter to saved file, measured by the app), so a long exposure, a RAW download
/// or a slow card in the computer is in it - not from a table. 15 % margin, rounded up to a whole second.
/// </summary>
public static class IntervalAdvisor
{
    private const double Margin = 1.15;

    public static TimeSpan? MinimumInterval(IReadOnlyCollection<TimeSpan> recentShotTimes, int stepsPerSet)
    {
        ArgumentNullException.ThrowIfNull(recentShotTimes);
        if (recentShotTimes.Count == 0)
        {
            return null;
        }

        var slowest = recentShotTimes.Max();
        return TimeSpan.FromSeconds(Math.Ceiling(slowest.TotalSeconds * Math.Max(1, stepsPerSet) * Margin));
    }

    /// <summary>FR v1.0 FR-INT-05 (21 Nov 2026): how many sets the rhythm would have started between a pause (or the last time a
    /// crashed run was seen) and the resume - the gap the sequence now has. 0 for a pause shorter than one interval.</summary>
    public static int SkippedSets(DateTimeOffset pausedAt, DateTimeOffset resumedAt, TimeSpan interval) =>
        interval <= TimeSpan.Zero || resumedAt <= pausedAt ? 0 : (int)Math.Min(int.MaxValue, Math.Floor((resumedAt - pausedAt) / interval));

    /// <summary>Time until the last set has started, if the sequence has a set count: the wait for the next set, then one
    /// interval for each set after it (review 22 Nov 2026: it was interval x sets left, which stood still between sets).</summary>
    public static TimeSpan? TimeLeft(TimeSpan interval, int? totalSets, int setsTaken, TimeSpan untilNextSet)
    {
        if (totalSets is not { } total)
        {
            return null;
        }

        var left = total - setsTaken;
        return left <= 0 ? TimeSpan.Zero : (untilNextSet > TimeSpan.Zero ? untilNextSet : TimeSpan.Zero) + interval * (left - 1);
    }

    /// <summary>"0:07", "1:15", "1:02:05".</summary>
    public static string Clock(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero)
        {
            duration = TimeSpan.Zero;
        }

        var seconds = (long)Math.Ceiling(duration.TotalSeconds - 0.0001);
        var (h, m, s) = (seconds / 3600, seconds / 60 % 60, seconds % 60);
        return h > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{h}:{m:00}:{s:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{m}:{s:00}");
    }
}
