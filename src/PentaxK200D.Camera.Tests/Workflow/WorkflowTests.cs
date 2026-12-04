using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;
using Xunit;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>18 Nov 2026 UX audit, section 5: the logic moved out of CaptureViewModel, now with tests.</summary>
public sealed class ExposureModeRulesTests
{
    [Theory]
    [InlineData(ExposureMode.Program, false, false, true, true, false, true)]
    [InlineData(ExposureMode.SensitivityPriority, false, false, true, true, false, true)]
    [InlineData(ExposureMode.ShutterPriority, true, false, true, true, false, true)]
    [InlineData(ExposureMode.AperturePriority, false, true, true, true, false, true)]
    [InlineData(ExposureMode.Manual, true, true, false, true, false, true)]
    [InlineData(ExposureMode.Bulb, false, true, false, false, true, false)]
    public void TheManualsTableIsKept(ExposureMode mode, bool tv, bool av, bool ev, bool aeLock, bool bulb, bool dust) =>
        Assert.Equal(new ExposureModeCapabilities(tv, av, ev, aeLock, bulb, dust), ExposureModeRules.For(mode));
}

public sealed class BulbCountdownTests
{
    [Fact]
    public void WhileRunning_RemainingIsRoundedUpAndCloseIsOffered()
    {
        var state = BulbCountdown.Compute(TimeSpan.FromSeconds(17.2), TimeSpan.FromSeconds(60));

        Assert.Equal("0:17 of 1:00 elapsed", state.ElapsedText);
        Assert.Equal("Bulb 0:43 left · estimate", state.RemainingText);
        Assert.Equal(17.2 / 60, state.Progress, 6);
        Assert.True(state.CanStillClose);
    }

    [Fact]
    public void WhenTheEstimateRunsOut_CloseIsNoLongerOffered()
    {
        var state = BulbCountdown.Compute(TimeSpan.FromSeconds(61), TimeSpan.FromSeconds(60));

        Assert.Equal(1, state.Progress);
        Assert.False(state.CanStillClose);
        Assert.StartsWith("Bulb time up", state.RemainingText);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(42.9, "0:42")]
    [InlineData(3600, "60:00")]
    public void MinutesSecondsAreTruncated(double seconds, string expected) =>
        Assert.Equal(expected, BulbCountdown.FormatMinutesSeconds(TimeSpan.FromSeconds(seconds)));
}

public sealed class ShutterBracketingTests
{
    [Fact]
    public void OffsetsAreParsedWithCommasSpacesOrSemicolons()
    {
        Assert.True(ShutterBracketing.TryParseOffsets("-1, 0 ,+1", out var offsets, out _));
        Assert.Equal([-1.0, 0.0, 1.0], offsets);
        Assert.True(ShutterBracketing.TryParseOffsets("-0.7;0;0.7", out var thirds, out _));
        Assert.Equal(3, thirds.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-4, 0")]
    [InlineData("1 2 3 4 5 6 7 8 9 10")]
    public void BadOffsetsAreRefusedWithAReason(string text)
    {
        Assert.False(ShutterBracketing.TryParseOffsets(text, out _, out var error));
        Assert.False(string.IsNullOrEmpty(error));
    }

    [Fact]
    public void PlusOneEvDoublesTheTime_AndSnapsToTheStandardScale()
    {
        Assert.Equal(["1/250", "1/125", "1/60"], ShutterBracketing.Bracket("1/125", [-1, 0, 1]));
        Assert.Equal(["1/160", "1/125", "1/100"], ShutterBracketing.Bracket("1/125", [-0.3333, 0, 0.3333]));
        Assert.Equal(["1", "2", "4"], ShutterBracketing.Bracket("2", [-1, 0, 1]));
    }

    [Fact]
    public void TheScaleEndsAreTheLimits()
    {
        Assert.Equal(["1/4000"], ShutterBracketing.Bracket("1/4000", [-2]));
        Assert.Equal(["30"], ShutterBracketing.Bracket("30", [2]));
    }

    [Fact]
    public void AnUnreadableBaseSpeedGivesNoBracket() => Assert.Null(ShutterBracketing.Bracket("fast", [0]));

    [Fact]
    public void EveryStandardSpeedIsReadableByTheServiceParser() =>
        Assert.All(ShutterBracketing.StandardSpeeds, s => Assert.True(ShutterBracketing.TryParseSeconds(s, out _), s));
}

public sealed class BulbLadderTests
{
    [Fact]
    public void SecondsAndMinutesSecondsAreAccepted()
    {
        Assert.True(BulbLadder.TryParse("30, 60, 2:00", out var durations, out _));
        Assert.Equal([TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(60), TimeSpan.FromMinutes(2)], durations);
    }

    [Theory]
    [InlineData("")]
    [InlineData("30, x")]
    [InlineData("90:00")]
    public void BadDurationsAreRefused(string text) => Assert.False(BulbLadder.TryParse(text, out _, out _));
}

public sealed class SequenceTimeTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 18, 21, 15, 0, TimeSpan.FromHours(2));

    [Fact]
    public void ALaterTimeIsToday()
    {
        Assert.True(SequenceTime.TryParseClock("22:00", Now, out var at));
        Assert.Equal(new DateTimeOffset(2026, 11, 18, 22, 0, 0, Now.Offset), at);
    }

    [Fact]
    public void APassedTimeIsTomorrow()
    {
        Assert.True(SequenceTime.TryParseClock("5:30", Now, out var at));
        Assert.Equal(new DateTimeOffset(2026, 11, 19, 5, 30, 0, Now.Offset), at);
    }

    [Theory]
    [InlineData("")]
    [InlineData("25:00")]
    [InlineData("evening")]
    public void InvalidTimesAreRefused(string text) => Assert.False(SequenceTime.TryParseClock(text, Now, out _));
}

public sealed class SequenceRunnerTests
{
    private sealed class ScriptedClock(DateTimeOffset start) : ISequenceClock
    {
        public DateTimeOffset Now { get; private set; } = start;

        public List<TimeSpan> Delays { get; } = [];

        /// <summary>How late every Delay wakes up - a real timer never wakes exactly on time.</summary>
        public TimeSpan Overshoot { get; init; }

        public void Advance(TimeSpan by) => Now += by;

        public Task Delay(TimeSpan delay, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Delays.Add(delay);
            Now += delay + Overshoot;
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task A_late_waking_timer_does_not_add_up_over_a_long_sequence()
    {
        // FR v1.0 FR-INT-07 (21 Nov 2026): 500 frames every 10 s may drift at most 2 s in total. Every wait here wakes 15 ms
        // late; counting each set from the previous one's start used to add those up (500 x 15 ms = 7.5 s).
        var clock = new ScriptedClock(T0) { Overshoot = TimeSpan.FromMilliseconds(15) };
        var starts = new List<DateTimeOffset>();

        var end = await new SequenceRunner(clock).RunAsync(
            new SequencePlan { Interval = TimeSpan.FromSeconds(10), TotalSets = 500 },
            (_, _) => { starts.Add(clock.Now); clock.Advance(TimeSpan.FromSeconds(1.3)); return Task.FromResult(ShotOutcome.Saved); },
            () => false);

        Assert.Equal(500, end.SetsTaken);
        var drift = starts[^1] - (T0 + TimeSpan.FromSeconds(10 * 499));
        Assert.True(drift >= TimeSpan.Zero && drift < TimeSpan.FromSeconds(0.5), $"drift {drift}");
    }

    [Fact]
    public async Task A_set_longer_than_the_interval_starts_the_next_at_once_without_a_catch_up_burst()
    {
        var clock = new ScriptedClock(T0);
        var starts = new List<DateTimeOffset>();
        var calls = 0;

        await new SequenceRunner(clock).RunAsync(
            new SequencePlan { Interval = TimeSpan.FromSeconds(10), TotalSets = 4 },
            (_, _) =>
            {
                starts.Add(clock.Now);
                clock.Advance(TimeSpan.FromSeconds(++calls == 1 ? 35 : 1)); // the first set overruns three intervals
                return Task.FromResult(ShotOutcome.Saved);
            },
            () => false);

        // Not three back-to-back sets to "catch up": the next starts at once, then the 10 s rhythm resumes from there.
        Assert.Equal([T0, T0.AddSeconds(35), T0.AddSeconds(45), T0.AddSeconds(55)], starts);
    }

    private static readonly DateTimeOffset T0 = new(2026, 11, 18, 22, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task APlainIntervalTakesTheFramesAndSubtractsTheShotTime()
    {
        var clock = new ScriptedClock(T0);
        var shots = 0;
        var end = await new SequenceRunner(clock).RunAsync(
            new SequencePlan { Interval = TimeSpan.FromSeconds(10), TotalSets = 3 },
            (_, _) => { shots++; clock.Advance(TimeSpan.FromSeconds(4)); return Task.FromResult(ShotOutcome.Saved); },
            () => false);

        Assert.Equal(new SequenceEnd(SequenceEndReason.Completed, 3), end);
        Assert.Equal(3, shots);
        Assert.Equal([TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(6)], clock.Delays);
    }

    [Fact]
    public async Task ABracketSetIsTakenBackToBack_AndCountsAsOneSet()
    {
        var clock = new ScriptedClock(T0);
        var taken = new List<string?>();
        var steps = new[] { new ShotStep("1/250"), new ShotStep("1/125"), new ShotStep("1/60") };

        var end = await new SequenceRunner(clock).RunAsync(
            new SequencePlan { Interval = TimeSpan.FromSeconds(30), TotalSets = 2, Steps = steps },
            (step, _) => { taken.Add(step.ShutterSpeed); return Task.FromResult(ShotOutcome.Saved); },
            () => false);

        Assert.Equal(2, end.SetsTaken);
        Assert.Equal(["1/250", "1/125", "1/60", "1/250", "1/125", "1/60"], taken);
        Assert.Single(clock.Delays);
    }

    [Fact]
    public async Task ADelayedStartWaitsFirstAndSaysSo()
    {
        var clock = new ScriptedClock(T0);
        DateTimeOffset? waitingFor = null;

        await new SequenceRunner(clock).RunAsync(
            new SequencePlan { Interval = TimeSpan.FromSeconds(1), TotalSets = 1, StartAt = T0.AddMinutes(30) },
            (_, _) => Task.FromResult(ShotOutcome.Saved),
            () => false,
            onWaitingForStart: at => waitingFor = at);

        Assert.Equal(T0.AddMinutes(30), waitingFor);
        Assert.Equal(TimeSpan.FromMinutes(30), clock.Delays[0]);
    }

    [Fact]
    public async Task NoSetStartsAtOrAfterTheStopTime()
    {
        var clock = new ScriptedClock(T0);
        var end = await new SequenceRunner(clock).RunAsync(
            new SequencePlan { Interval = TimeSpan.FromMinutes(10), StopAt = T0.AddMinutes(25) },
            (_, _) => Task.FromResult(ShotOutcome.Saved),
            () => false);

        Assert.Equal(new SequenceEnd(SequenceEndReason.StopTimeReached, 3), end);
    }

    [Theory]
    [InlineData(ShotOutcome.Failed, SequenceEndReason.ShotFailed)]
    [InlineData(ShotOutcome.LinkLost, SequenceEndReason.LinkLost)]
    public async Task AFailedShotEndsTheSequence_AndSaysHow(ShotOutcome outcome, SequenceEndReason reason)
    {
        var clock = new ScriptedClock(T0);
        var calls = 0;
        var end = await new SequenceRunner(clock).RunAsync(
            new SequencePlan { Interval = TimeSpan.FromSeconds(5), TotalSets = 10 },
            (_, _) => Task.FromResult(++calls == 3 ? outcome : ShotOutcome.Saved),
            () => false);

        Assert.Equal(new SequenceEnd(reason, 2), end);
    }

    [Fact]
    public async Task PauseHoldsBetweenSets_AndResumeCarriesOn()
    {
        var clock = new ScriptedClock(T0);
        var pausedPolls = 0;
        var end = await new SequenceRunner(clock).RunAsync(
            new SequencePlan { Interval = TimeSpan.FromSeconds(1), TotalSets = 2 },
            (_, _) => Task.FromResult(ShotOutcome.Saved),
            () => ++pausedPolls <= 3);

        Assert.Equal(2, end.SetsTaken);
        Assert.Equal(3, clock.Delays.Count(d => d == TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public async Task AContinuedSequenceCountsFromTheSetsAlreadyTaken()
    {
        var clock = new ScriptedClock(T0);
        var end = await new SequenceRunner(clock).RunAsync(
            new SequencePlan { Interval = TimeSpan.FromSeconds(1), TotalSets = 5 },
            (_, _) => Task.FromResult(ShotOutcome.Saved),
            () => false,
            setsAlreadyTaken: 3);

        Assert.Equal(new SequenceEnd(SequenceEndReason.Completed, 5), end);
    }

    [Fact]
    public async Task StopEndsAsCancelled()
    {
        var clock = new ScriptedClock(T0);
        using var stop = new CancellationTokenSource();
        var end = await new SequenceRunner(clock).RunAsync(
            new SequencePlan { Interval = TimeSpan.FromSeconds(1) },
            (_, _) => { stop.Cancel(); return Task.FromResult(ShotOutcome.Saved); },
            () => false,
            cancellationToken: stop.Token);

        Assert.Equal(new SequenceEnd(SequenceEndReason.Cancelled, 1), end);
    }
}
