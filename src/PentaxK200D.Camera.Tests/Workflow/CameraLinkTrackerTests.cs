using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;
using Xunit;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>Camera link (24 Nov 2026): one record of what is known about the camera, fed by status reads (Session, start window)
/// and by the passive USB volume check (Review, Rules - no command sent to the camera).</summary>
public class CameraLinkTrackerTests
{
    private static CameraStatus Answered => new() { IsConnected = true, CameraModel = "PENTAX K200D", FirmwareVersion = "1.01" };

    [Fact]
    public void Nothing_known_yet_is_unknown()
    {
        var tracker = new CameraLinkTracker();
        Assert.Equal(CameraLinkIndicator.Unknown, tracker.Indicator);
        Assert.Null(tracker.LastAnswer);
    }

    [Fact]
    public void A_status_read_that_answered_is_responding_and_kept()
    {
        var tracker = new CameraLinkTracker();
        Assert.True(tracker.ReportStatus(Answered));
        Assert.Equal(CameraLinkIndicator.Responding, tracker.Indicator);
        Assert.Equal("PENTAX K200D", tracker.LastAnswer!.CameraModel);
    }

    [Fact]
    public void A_status_read_without_an_answer_is_absent_and_forgets_the_answer()
    {
        var tracker = new CameraLinkTracker();
        tracker.ReportStatus(Answered);
        Assert.True(tracker.ReportStatus(CameraStatus.Disconnected("No Pentax camera found.")));
        Assert.Equal(CameraLinkIndicator.Absent, tracker.Indicator);
        Assert.Null(tracker.LastAnswer);
    }

    [Fact]
    public void A_volume_seen_before_any_answer_is_seen_not_responding()
    {
        var tracker = new CameraLinkTracker();
        Assert.True(tracker.ReportVolume(true));
        Assert.Equal(CameraLinkIndicator.Seen, tracker.Indicator);
    }

    [Fact]
    public void The_volume_still_there_keeps_the_answer()
    {
        var tracker = new CameraLinkTracker();
        tracker.ReportStatus(Answered);
        Assert.False(tracker.ReportVolume(true));
        Assert.Equal(CameraLinkIndicator.Responding, tracker.Indicator);
        Assert.NotNull(tracker.LastAnswer);
    }

    [Fact]
    public void The_volume_gone_is_absent_and_a_replugged_camera_is_only_seen_until_it_answers()
    {
        var tracker = new CameraLinkTracker();
        tracker.ReportStatus(Answered);
        Assert.True(tracker.ReportVolume(false));
        Assert.Equal(CameraLinkIndicator.Absent, tracker.Indicator);
        Assert.Null(tracker.LastAnswer);

        tracker.ReportVolume(true);
        Assert.Equal(CameraLinkIndicator.Seen, tracker.Indicator);
        tracker.ReportStatus(Answered);
        Assert.Equal(CameraLinkIndicator.Responding, tracker.Indicator);
    }

    [Fact]
    public void A_volume_check_that_could_not_tell_changes_nothing()
    {
        var tracker = new CameraLinkTracker();
        tracker.ReportStatus(Answered);
        Assert.False(tracker.ReportVolume(null));
        Assert.Equal(CameraLinkIndicator.Responding, tracker.Indicator);

        var fresh = new CameraLinkTracker();
        Assert.False(fresh.ReportVolume(null));
        Assert.Equal(CameraLinkIndicator.Unknown, fresh.Indicator);
    }

    [Fact]
    public void A_failed_read_with_the_volume_present_is_seen()
    {
        // The volume is there (USB) but the camera did not answer (elevation declined, busy): seen, not responding.
        var tracker = new CameraLinkTracker();
        tracker.ReportVolume(true);
        tracker.ReportStatus(CameraStatus.Disconnected("Access denied"));
        Assert.Equal(CameraLinkIndicator.Seen, tracker.Indicator);
    }

    // Review finding: the passive check stops in Session, so an old "volume there" must not make a pulled camera look plugged in.
    [Fact]
    public void A_volume_seen_long_before_a_failed_read_does_not_make_it_seen()
    {
        var t0 = new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);
        var tracker = new CameraLinkTracker();
        tracker.ReportVolume(true, t0);
        tracker.ReportStatus(Answered, t0.AddSeconds(5));

        tracker.ReportStatus(CameraStatus.Disconnected("No Pentax camera found."), t0.AddMinutes(3));

        Assert.Equal(CameraLinkIndicator.Absent, tracker.Indicator);
    }

    // Review finding: a removable drive that never answers the query makes every check "could not tell"; a kept answer must not
    // stay "responding" for ever on that - after three in a row (6 s) the link is honestly unknown.
    [Fact]
    public void Three_checks_in_a_row_that_could_not_tell_drop_the_kept_answer()
    {
        var tracker = new CameraLinkTracker();
        tracker.ReportStatus(Answered);

        Assert.False(tracker.ReportVolume(null));
        Assert.False(tracker.ReportVolume(null));
        Assert.Equal(CameraLinkIndicator.Responding, tracker.Indicator);
        Assert.True(tracker.ReportVolume(null));

        Assert.Equal(CameraLinkIndicator.Unknown, tracker.Indicator);
        Assert.Null(tracker.LastAnswer);
    }

    [Fact]
    public void A_definite_check_between_ones_that_could_not_tell_starts_the_count_again()
    {
        var tracker = new CameraLinkTracker();
        tracker.ReportStatus(Answered);
        tracker.ReportVolume(null);
        tracker.ReportVolume(null);
        tracker.ReportVolume(true);
        tracker.ReportVolume(null);
        tracker.ReportVolume(null);

        Assert.Equal(CameraLinkIndicator.Responding, tracker.Indicator);
    }
}
