using PentaxK200D.Core.Models;

namespace PentaxK200D.Core.Services;

/// <summary>One line of diagnostics - every camera operation and its outcome, shown in the UI's log panel.</summary>
public sealed record CameraLogEntry(DateTimeOffset Timestamp, CameraLogLevel Level, string Message)
{
    /// <summary>FR v1.0 FR-CAP-03 (21 Nov 2026): set when this line marks a capture entering a stage, so the app can show
    /// "Taking the shot → Downloading → Saving" while the call is still running. Null for every other line.</summary>
    public CaptureStage? Stage { get; init; }
}
