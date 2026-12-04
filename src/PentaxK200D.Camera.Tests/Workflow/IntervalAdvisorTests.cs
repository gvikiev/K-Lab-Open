using PentaxK200D.Camera.Workflow;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>FR v1.0 FR-INT-02/04 (21 Nov 2026): the shortest sensible interval from what frames really took, and the
/// "next in / left" line of a running sequence.</summary>
public sealed class IntervalAdvisorTests
{
    [Fact]
    public void The_minimum_is_the_slowest_recent_frame_times_the_set_with_a_margin_rounded_up_to_a_second()
    {
        TimeSpan[] recent = [TimeSpan.FromSeconds(3.1), TimeSpan.FromSeconds(4.6), TimeSpan.FromSeconds(3.9)];

        Assert.Equal(TimeSpan.FromSeconds(6), IntervalAdvisor.MinimumInterval(recent, stepsPerSet: 1));
        Assert.Equal(TimeSpan.FromSeconds(16), IntervalAdvisor.MinimumInterval(recent, stepsPerSet: 3));
    }

    [Fact]
    public void Without_a_measured_frame_there_is_no_advice() =>
        Assert.Null(IntervalAdvisor.MinimumInterval([], stepsPerSet: 1));

    [Theory]
    [InlineData(10, 100, 40, 7, 597)]
    [InlineData(10, 100, 40, 10, 600)]
    [InlineData(10, 100, 99, 3, 3)]
    [InlineData(10, 100, 100, 3, 0)]
    public void The_time_left_counts_down_to_the_start_of_the_last_set(int intervalSeconds, int total, int taken, int untilNextSeconds, int expectedSeconds) =>
        // Review 22 Nov 2026: it was interval x sets left - a figure that stood still between sets and was up to one interval
        // long. The next set starts in untilNext, the last one (left - 1) intervals after it.
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds),
            IntervalAdvisor.TimeLeft(TimeSpan.FromSeconds(intervalSeconds), total, taken, TimeSpan.FromSeconds(untilNextSeconds)));

    [Theory]
    [InlineData(60, 330, 5)]
    [InlineData(60, 59, 0)]
    [InlineData(10, -5, 0)]
    public void Frames_the_rhythm_would_have_taken_during_a_pause_are_counted(int intervalSeconds, int pausedSeconds, int expected)
    {
        // FR v1.0 FR-INT-05 (21 Nov 2026).
        var pausedAt = new DateTimeOffset(2026, 11, 21, 22, 0, 0, TimeSpan.Zero);

        Assert.Equal(expected, IntervalAdvisor.SkippedSets(pausedAt, pausedAt.AddSeconds(pausedSeconds), TimeSpan.FromSeconds(intervalSeconds)));
    }

    [Fact]
    public void A_sequence_until_stopped_has_no_time_left() =>
        Assert.Null(IntervalAdvisor.TimeLeft(TimeSpan.FromSeconds(10), null, 5, TimeSpan.FromSeconds(4)));

    [Theory]
    [InlineData(7, "0:07")]
    [InlineData(75, "1:15")]
    [InlineData(3725, "1:02:05")]
    public void Durations_read_like_a_clock(int seconds, string expected) =>
        Assert.Equal(expected, IntervalAdvisor.Clock(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public async Task The_runner_says_when_the_next_set_starts()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 11, 21, 22, 0, 0, TimeSpan.Zero));
        var announced = new List<DateTimeOffset>();

        await new SequenceRunner(clock).RunAsync(
            new SequencePlan { Interval = TimeSpan.FromSeconds(10), TotalSets = 3 },
            (_, _) => { clock.Now += TimeSpan.FromSeconds(2); return Task.FromResult(ShotOutcome.Saved); },
            () => false,
            onNextSetAt: at => announced.Add(at));

        Assert.Equal([clock.Start.AddSeconds(10), clock.Start.AddSeconds(20)], announced);
    }

    private sealed class FixedClock(DateTimeOffset start) : ISequenceClock
    {
        public DateTimeOffset Start { get; } = start;

        public DateTimeOffset Now { get; set; } = start;

        public Task Delay(TimeSpan delay, CancellationToken cancellationToken)
        {
            Now += delay;
            return Task.CompletedTask;
        }
    }
}
