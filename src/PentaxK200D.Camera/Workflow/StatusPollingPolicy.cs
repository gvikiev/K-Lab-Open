namespace PentaxK200D.Camera.Workflow;

/// <summary>RV-S3: the inputs of the camera status-polling decision.</summary>
public readonly record struct StatusPollingInputs(
    bool Stopped,
    bool LinkWatchSuspended,
    bool SessionVisible,
    bool CameraOperationRunning,
    bool IntervalRunning,
    bool AutoRefresh,
    bool NeedsLinkWatch);

/// <summary>
/// RV-S3: the camera is polled only while the Session page is shown, a camera operation runs or an interval sequence runs
/// (Review and Rules never touch the camera). A stopped (window closing) or suspended (start window) watch never polls.
/// Even then it polls only if Auto refresh is on or the link is being watched; a running series alone does not force
/// polling with Auto off (final review I5).
/// </summary>
public static class StatusPollingPolicy
{
    public static bool ShouldPoll(StatusPollingInputs inputs) =>
        !inputs.Stopped && !inputs.LinkWatchSuspended
        && (inputs.SessionVisible || inputs.CameraOperationRunning || inputs.IntervalRunning)
        && (inputs.AutoRefresh || inputs.NeedsLinkWatch);
}
