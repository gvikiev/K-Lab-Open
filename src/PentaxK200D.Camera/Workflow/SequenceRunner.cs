using System.Globalization;

namespace PentaxK200D.Camera.Workflow;

/// <summary>One shot of a sequence set: overrides for the per-shot values (null = the app's current value). <see cref="Iso"/>
/// is the ISO bracket's value (FR v1.0 FR-AUT-03, 21 Nov 2026).</summary>
public sealed record ShotStep(string? ShutterSpeed = null, TimeSpan? BulbDuration = null, string? Iso = null)
{
    public static ShotStep Default { get; } = new();
}

/// <summary>
/// 18 Nov 2026 UX audit 4.2: a sequence as data. Every <see cref="Interval"/> one <em>set</em> is taken - the
/// <see cref="Steps"/> back to back (a bracket, a Bulb ladder, or the single default shot of a plain interval).
/// <see cref="TotalSets"/> null = until stopped. <see cref="StartAt"/> delays the first set; no set starts at or after
/// <see cref="StopAt"/>.
/// </summary>
public sealed record SequencePlan
{
    public required TimeSpan Interval { get; init; }

    public int? TotalSets { get; init; }

    public DateTimeOffset? StartAt { get; init; }

    public DateTimeOffset? StopAt { get; init; }

    public IReadOnlyList<ShotStep> Steps { get; init; } = [ShotStep.Default];
}

public enum ShotOutcome
{
    Saved,
    Failed,
    LinkLost
}

public enum SequenceEndReason
{
    Completed,
    StopTimeReached,
    ShotFailed,
    LinkLost,
    Cancelled
}

public sealed record SequenceEnd(SequenceEndReason Reason, int SetsTaken);

/// <summary>Time for the sequence runner - real in the app, scripted in tests.</summary>
public interface ISequenceClock
{
    DateTimeOffset Now { get; }

    Task Delay(TimeSpan delay, CancellationToken cancellationToken);
}

public sealed class SystemSequenceClock : ISequenceClock
{
    public static SystemSequenceClock Instance { get; } = new();

    public DateTimeOffset Now => DateTimeOffset.Now;

    public Task Delay(TimeSpan delay, CancellationToken cancellationToken) => Task.Delay(delay, cancellationToken);
}

/// <summary>
/// 18 Nov 2026 UX audit 4.2 / section 5 (IntervalSequencer): the sequence loop that used to live inside
/// <c>CaptureViewModel.RunIntervalAsync</c>, now testable with a scripted clock. Rules kept from the original:
/// the interval is measured from the start of a set (exposure and download time are subtracted, roadmap 2.3); pausing
/// only takes effect between sets; a failed shot ends the sequence (F-03); a lost link ends it as
/// <see cref="SequenceEndReason.LinkLost"/> so the caller can pause it (D4). It never talks to the camera itself - the
/// caller's <c>takeShot</c> does, through the normal capture path (Bulb only via <c>CaptureRequest.BulbDuration</c>).
/// </summary>
public sealed class SequenceRunner(ISequenceClock clock)
{
    private static readonly TimeSpan PausePoll = TimeSpan.FromMilliseconds(200);

    /// <param name="plan">What to take and when.</param>
    /// <param name="takeShot">Takes one shot of the set; never throws for a camera failure (returns the outcome).</param>
    /// <param name="isPaused">The pause button / an attention pause; checked between sets.</param>
    /// <param name="onSetTaken">Called after each complete set with the number of sets taken so far.</param>
    /// <param name="onWaitingForStart">Called once when the first set waits for <see cref="SequencePlan.StartAt"/>.</param>
    /// <param name="setsAlreadyTaken">Sets a paused sequence took before it was continued.</param>
    /// <param name="cancellationToken">Stop: the shot in flight finishes, nothing new starts.</param>
    public async Task<SequenceEnd> RunAsync(
        SequencePlan plan,
        Func<ShotStep, CancellationToken, Task<ShotOutcome>> takeShot,
        Func<bool> isPaused,
        Action<int>? onSetTaken = null,
        Action<DateTimeOffset>? onWaitingForStart = null,
        int setsAlreadyTaken = 0,
        CancellationToken cancellationToken = default,
        Action<DateTimeOffset>? onNextSetAt = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var steps = plan.Steps.Count > 0 ? plan.Steps : [ShotStep.Default];
        var sets = setsAlreadyTaken;
        try
        {
            if (plan.StartAt is { } startAt && startAt > clock.Now)
            {
                onWaitingForStart?.Invoke(startAt);
                await clock.Delay(startAt - clock.Now, cancellationToken).ConfigureAwait(true);
            }

            // FR v1.0 FR-INT-07 (21 Nov 2026): set k starts at anchor + k x Interval, so a timer that wakes a little late
            // never adds up over a long run. The anchor moves only when the rhythm really broke - a set longer than the
            // interval, or a pause: the next set then starts at once and the rhythm goes on from there, no catch-up burst.
            // DateTimeOffset compares UTC instants, so a daylight-saving change does not move the grid.
            DateTimeOffset? anchor = null;
            var setsThisRun = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (plan.StopAt is { } stopAt && clock.Now >= stopAt)
                {
                    return new SequenceEnd(SequenceEndReason.StopTimeReached, sets);
                }

                anchor ??= clock.Now;
                foreach (var step in steps)
                {
                    var outcome = await takeShot(step, cancellationToken).ConfigureAwait(true);
                    if (outcome == ShotOutcome.LinkLost)
                    {
                        return new SequenceEnd(SequenceEndReason.LinkLost, sets);
                    }

                    if (outcome == ShotOutcome.Failed)
                    {
                        return new SequenceEnd(SequenceEndReason.ShotFailed, sets);
                    }
                }

                sets++;
                onSetTaken?.Invoke(sets);
                if (plan.TotalSets is { } total && sets >= total)
                {
                    return new SequenceEnd(SequenceEndReason.Completed, sets);
                }

                setsThisRun++;
                var nextSet = anchor.Value + (plan.Interval * setsThisRun);
                if (nextSet < clock.Now)
                {
                    nextSet = clock.Now;
                    anchor = nextSet - (plan.Interval * setsThisRun);
                }

                if (plan.StopAt is { } stop && nextSet >= stop)
                {
                    return new SequenceEnd(SequenceEndReason.StopTimeReached, sets);
                }

                onNextSetAt?.Invoke(nextSet);
                var wait = nextSet - clock.Now;
                if (wait > TimeSpan.Zero)
                {
                    await clock.Delay(wait, cancellationToken).ConfigureAwait(true);
                }

                var wasPaused = false;
                while (isPaused())
                {
                    wasPaused = true;
                    await clock.Delay(PausePoll, cancellationToken).ConfigureAwait(true);
                }

                if (wasPaused)
                {
                    anchor = clock.Now - (plan.Interval * setsThisRun);
                }
            }
        }
        catch (OperationCanceledException)
        {
            return new SequenceEnd(SequenceEndReason.Cancelled, sets);
        }
    }
}

/// <summary>"22:00" / "5:30" as the next occurrence of that local time (today, or tomorrow if it has passed).</summary>
public static class SequenceTime
{
    public static bool TryParseClock(string? text, DateTimeOffset now, out DateTimeOffset at)
    {
        at = default;
        if (string.IsNullOrWhiteSpace(text)
            || !TimeOnly.TryParseExact(text.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            return false;
        }

        var today = new DateTimeOffset(now.Year, now.Month, now.Day, time.Hour, time.Minute, 0, now.Offset);
        at = today > now ? today : today.AddDays(1);
        return true;
    }
}
