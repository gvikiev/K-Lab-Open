using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Workflow;

/// <summary>What the app knows about the camera link, for the Session rail dot and the start window's Session card.</summary>
public enum CameraLinkIndicator
{
    /// <summary>Nothing known yet.</summary>
    Unknown,

    /// <summary>The last status read was answered by the camera.</summary>
    Responding,

    /// <summary>The camera's USB volume is there (passive check), but the camera has not answered since - not asked yet,
    /// or it did not answer (elevation declined, busy).</summary>
    Seen,

    /// <summary>The volume is gone, or the last status read was not answered and no volume was seen.</summary>
    Absent
}

/// <summary>
/// Camera link (owner decision 24 Nov 2026): one record of what is known about the camera, fed by the status reads Session and
/// the start window already make (<see cref="ReportStatus"/>) and, while Session is hidden (Review, Rules), by the passive USB
/// volume check (<see cref="ReportVolume"/> - nothing is sent to the camera, RV-S3 stands). A volume that went away forgets the
/// last answer: a camera plugged back in is only <see cref="CameraLinkIndicator.Seen"/> until it answers again.
/// Not thread-safe: the app feeds it on the dispatcher.
/// </summary>
public sealed class CameraLinkTracker
{
    private CameraStatus? _answer;
    private bool? _volume;
    private bool _lastReadFailed;

    public CameraLinkIndicator Indicator =>
        _answer is not null ? CameraLinkIndicator.Responding
        : _volume == true ? CameraLinkIndicator.Seen
        : _volume == false || _lastReadFailed ? CameraLinkIndicator.Absent
        : CameraLinkIndicator.Unknown;

    /// <summary>The last status the camera answered with; null when it has not answered since the link was last known lost.</summary>
    public CameraStatus? LastAnswer => _answer;

    /// <summary>When <see cref="LastAnswer"/> was received (UTC).</summary>
    public DateTimeOffset? LastAnswerAt { get; private set; }

    /// <summary>A status read's result. True when the indicator or the kept answer changed.</summary>
    public bool ReportStatus(CameraStatus status, DateTimeOffset? at = null)
    {
        ArgumentNullException.ThrowIfNull(status);
        var before = Indicator;
        if (status.IsConnected)
        {
            _answer = status;
            LastAnswerAt = at ?? DateTimeOffset.UtcNow;
            _lastReadFailed = false;
            _untold = 0;
            return true;
        }

        var hadAnswer = _answer is not null;
        _answer = null;
        LastAnswerAt = null;
        _lastReadFailed = true;
        // The passive check does not run while Session is shown: an older "volume there" says nothing about the camera now.
        if (_volumeAt is not { } seenAt || (at ?? DateTimeOffset.UtcNow) - seenAt > VolumeFreshFor)
        {
            _volume = null;
        }

        return hadAnswer || before != Indicator;
    }

    /// <summary>How long a passive "volume there / gone" still counts next to a status read that failed.</summary>
    private static readonly TimeSpan VolumeFreshFor = TimeSpan.FromSeconds(10);

    /// <summary>Checks in a row that could not tell after which a kept answer is no longer trusted (2 s apart: 6 s).</summary>
    private const int UntoldLimit = 3;

    private DateTimeOffset? _volumeAt;
    private int _untold;

    /// <summary>The passive volume check: true there, false gone, null could not tell. One null changes nothing; three in a row
    /// drop a kept answer (a removable drive that never answers the query must not keep a pulled camera "responding" for ever) and
    /// the link becomes unknown. True when the indicator or the kept answer changed.</summary>
    public bool ReportVolume(bool? present, DateTimeOffset? at = null)
    {
        if (present is null)
        {
            if (++_untold < UntoldLimit || (_answer is null && _volume is null))
            {
                return false;
            }

            var hadKept = _answer is not null;
            var was = Indicator;
            _answer = null;
            LastAnswerAt = null;
            _volume = null;
            _volumeAt = null;
            _lastReadFailed = false;
            return hadKept || was != Indicator;
        }

        _untold = 0;
        var before = Indicator;
        var hadAnswer = _answer is not null;
        _volume = present;
        _volumeAt = at ?? DateTimeOffset.UtcNow;
        if (present == false)
        {
            _answer = null;
            LastAnswerAt = null;
        }

        return before != Indicator || (hadAnswer && _answer is null);
    }
}
