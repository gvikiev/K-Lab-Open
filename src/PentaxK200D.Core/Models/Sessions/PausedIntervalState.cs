using System.Text.Json.Nodes;

namespace PentaxK200D.Core.Models.Sessions;

/// <summary>
/// A paused interval run, persisted in <c>session.json</c> under <c>interval</c> so the pause survives an app
/// restart (photo-sessions design §2 D4/D11, §6.4 / stage 1). Stage 1 only stores it; pausing and resuming
/// is stage 3.
/// </summary>
public sealed record PausedIntervalState
{
    /// <summary>Seconds between frames (same range the interval UI accepts: (0, 86400]).</summary>
    public required double IntervalSeconds { get; init; }

    /// <summary>Planned number of frames; null means "run until stopped".</summary>
    public int? TotalFrames { get; init; }

    public bool RunUntilStopped => TotalFrames is null;

    public required int FramesTaken { get; init; }

    /// <summary>The <c>{prefix}_####</c> number the next frame was going to get. Informational only: on resume
    /// numbering continues from the files in the folder (design §6.4 item 6).</summary>
    public int? NextFrameNumber { get; init; }

    public required DateTimeOffset PausedAt { get; init; }

    /// <summary>18 Nov 2026 UX audit 4.2: the stop time of the paused sequence, if it had one (absolute, so Continue keeps it).</summary>
    public DateTimeOffset? StopAt { get; init; }

    /// <summary>18 Nov 2026 UX audit 4.2: the shutter-bracket offsets text ("-1, 0, +1"), if the sequence bracketed.</summary>
    public string? BracketOffsets { get; init; }

    /// <summary>18 Nov 2026 UX audit 4.2: the Bulb-ladder text ("30, 60, 2:00"), if the sequence was a ladder.</summary>
    public string? BulbLadder { get; init; }

    /// <summary>FR v1.0 FR-AUT-03 (21 Nov 2026): the ISO-bracket text ("100, 400, 1600"), if the sequence bracketed ISO.</summary>
    public string? IsoBracket { get; init; }

    /// <summary>18 Nov 2026 UX audit 4.4: the sequence pauses when frames in a row need attention.</summary>
    public bool PauseOnAttention { get; init; }

    /// <summary>FR v1.0 FR-INT-06 (21 Nov 2026): a snapshot of a sequence that was running (written every few seconds while it
    /// runs) rather than a pause. Still there when the session is opened again means the app closed or crashed mid-run;
    /// <see cref="PausedAt"/> is then the last time it was seen running.</summary>
    public bool WasRunning { get; init; }

    /// <summary>Unknown fields of the <c>interval</c> object, preserved on save. Null when there are none.</summary>
    public JsonObject? ExtensionData { get; init; }
}
