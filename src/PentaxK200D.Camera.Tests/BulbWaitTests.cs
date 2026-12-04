using System.Diagnostics;
using PentaxK200D.Camera.Services;

namespace PentaxK200D.Camera.Tests;

/// <summary>
/// Review 21 Nov 2026: a cable pulled during a Bulb exposure used to show up only when the host-timed wait ended (up to
/// 60 minutes later). The wait now watches whether the camera's volume is still mounted - a Windows mount check, never a
/// command to the camera, which must not be talked to while the shutter is open in B.
/// </summary>
public class BulbWaitTests
{
    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(10);

    [Fact]
    public async Task A_vanished_camera_volume_ends_the_wait_at_once()
    {
        // No wall-clock ceiling here: under a loaded full run four 10 ms delays could stretch past any small bound (the old "< 5 s"
        // failed once that way). "At once" is proved without timing: false means the wait ended on the missing volume, not because the
        // time ran out (that returns true), and the count shows it ended on the second missing reading in a row - not one poll later.
        // The duration is far beyond any scheduler stall, and the token only stops a regressed wait from hanging the run for an hour.
        var calls = 0;
        using var safety = new CancellationTokenSource(TimeSpan.FromMinutes(2));

        var completed = await PentaxPslrCameraService.WaitBulbAsync(
            TimeSpan.FromHours(1), () => ++calls < 3, Poll, safety.Token);

        Assert.False(completed);
        Assert.Equal(4, calls);
    }

    [Fact]
    public async Task One_stray_missing_reading_does_not_end_a_long_exposure()
    {
        // Review 21 Nov 2026 (final review): a single mount-manager hiccup must not cut a 30-minute Bulb short.
        var readings = new Queue<bool?>([true, false, true, true, false, true]);

        var completed = await PentaxPslrCameraService.WaitBulbAsync(
            TimeSpan.FromMilliseconds(120), () => readings.Count > 0 ? readings.Dequeue() : true, Poll, CancellationToken.None);

        Assert.True(completed);
    }

    [Fact]
    public async Task An_unknown_presence_waits_the_whole_duration()
    {
        var watch = Stopwatch.StartNew();

        var completed = await PentaxPslrCameraService.WaitBulbAsync(
            TimeSpan.FromMilliseconds(150), () => null, Poll, CancellationToken.None);

        Assert.True(completed);
        Assert.True(watch.Elapsed >= TimeSpan.FromMilliseconds(140), $"took {watch.Elapsed}");
    }

    [Fact]
    public async Task A_present_camera_waits_the_whole_duration()
    {
        var completed = await PentaxPslrCameraService.WaitBulbAsync(
            TimeSpan.FromMilliseconds(80), () => true, Poll, CancellationToken.None);

        Assert.True(completed);
    }

    [Fact]
    public async Task Cancellation_still_cancels()
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            PentaxPslrCameraService.WaitBulbAsync(TimeSpan.FromSeconds(30), () => true, Poll, cts.Token));
    }
}
