using PentaxK200D.Camera.Workflow;
using Xunit;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>RV-S3: camera status polling depends on whether the Session page is shown.</summary>
public class StatusPollingPolicyTests
{
    [Fact]
    public void Hidden_session_with_nothing_running_does_not_poll() =>
        Assert.False(StatusPollingPolicy.ShouldPoll(new(false, false, SessionVisible: false, false, false, AutoRefresh: true, NeedsLinkWatch: true)));

    [Fact]
    public void Hidden_session_with_an_interval_running_keeps_polling() =>
        Assert.True(StatusPollingPolicy.ShouldPoll(new(false, false, false, false, IntervalRunning: true, AutoRefresh: true, NeedsLinkWatch: false)));

    [Fact]
    public void Hidden_session_with_an_interval_but_auto_off_and_no_link_watch_does_not_poll() =>
        Assert.False(StatusPollingPolicy.ShouldPoll(new(false, false, false, false, IntervalRunning: true, AutoRefresh: false, NeedsLinkWatch: false)));

    [Fact]
    public void Hidden_session_with_a_camera_operation_keeps_polling() =>
        Assert.True(StatusPollingPolicy.ShouldPoll(new(false, false, false, CameraOperationRunning: true, false, false, NeedsLinkWatch: true)));

    [Fact]
    public void Visible_session_polls_when_auto_or_link_watch()
    {
        Assert.True(StatusPollingPolicy.ShouldPoll(new(false, false, true, false, false, true, false)));
        Assert.True(StatusPollingPolicy.ShouldPoll(new(false, false, true, false, false, false, true)));
        Assert.False(StatusPollingPolicy.ShouldPoll(new(false, false, true, false, false, false, false)));
    }

    [Fact]
    public void Stopped_or_suspended_never_polls()
    {
        Assert.False(StatusPollingPolicy.ShouldPoll(new(true, false, true, true, true, true, true)));
        Assert.False(StatusPollingPolicy.ShouldPoll(new(false, true, true, true, true, true, true)));
    }
}
