namespace PentaxK200D.Core.Models;

/// <summary>
/// One shutter release. All properties are optional: leave a property null to keep whatever the
/// camera is currently set to and only override what the user actually changed in the UI.
/// </summary>
public sealed class CaptureRequest
{
    public bool AutoFocusBeforeShot { get; init; }
    public CaptureFileFormat? FileFormat { get; init; }
    public string? ShutterSpeed { get; init; }
    public string? Aperture { get; init; }
    public string? Iso { get; init; }
    public required string OutputDirectory { get; init; }
    public string OutputFilePrefix { get; init; } = "capture";

    /// <summary>Host-timed Bulb exposure length. Only meaningful when the camera's exposure-mode dial is
    /// physically on B - the service verifies this itself and fails the request if it isn't, rather than
    /// trusting the caller. Null (the default) means "not a Bulb shot": the normal half-/full-press flow
    /// runs instead.
    ///
    /// A plain full press while the dial is on B, with no <c>SetBulbAsync(true)</c> first, was CONFIRMED on
    /// a real K200D (2026-11-14) to wedge the camera badly enough that only pulling the battery recovered
    /// it - see PentaxCamera.SetBulbAsync's doc comment. This property exists specifically so
    /// <c>CaptureAsync</c> can run the camera-confirmed-safe sequence (<c>SetBulbAsync(true)</c> -&gt; full
    /// press -&gt; wait -&gt; <c>SetBulbAsync(false)</c> in a <c>finally</c>) instead. Do not add a code path
    /// that full-presses the shutter while in Bulb mode without going through this.
    ///
    /// Exposed in the WPF app since the sequence was confirmed safe on hardware (2026-11-14, Diagnostics Bulb test
    /// Phase 2): the Bulb exposure mode, the duration field with seconds or MM:SS (roadmap A1), the countdown and
    /// "Close shutter now". Any new caller (interval sequences, a Bulb ladder) must go through this property too.</summary>
    public TimeSpan? BulbDuration { get; init; }

    /// <summary>Only meaningful when <see cref="FileFormat"/> is <see cref="CaptureFileFormat.Pef"/> or
    /// <see cref="CaptureFileFormat.Dng"/>: also download a full-size JPEG from the same buffer and save it
    /// alongside the RAW file (same prefix, ".jpg" extension) - CONFIRMED on real K200D hardware
    /// (2026-11-15): RAW+JPEG occupies exactly one buffer slot, not two as the audit's checklist item #13
    /// worried it might - the JPEG and RAW representations are both reachable from that single buffer
    /// number via <c>DownloadBufferAsync</c>'s own <c>bufferType</c> parameter, no change needed to the
    /// existing single-new-bit buffer-wait logic. The camera's own Image Format setting is switched to
    /// RawPlus (rather than plain Raw) whenever this is true, and back automatically next time it isn't.
    /// A failed/invalid companion download never fails the capture itself - the RAW master is what matters,
    /// the JPEG is a bonus for instant preview.</summary>
    public bool SaveJpegCompanion { get; init; }
}

/// <summary>FR v1.0 FR-CAP-03 (21 Nov 2026): the stages of one capture, in order. Bulb, a long exposure and a big RAW
/// download each make a different stage the slow one, so the app says which one it is in.</summary>
public enum CaptureStage
{
    /// <summary>Settings sent, shutter pressed, the exposure running (and the camera writing its buffer).</summary>
    Exposing,

    /// <summary>The frame is coming over USB.</summary>
    Downloading,

    /// <summary>The frame is being written to the session folder.</summary>
    Saving
}

/// <summary>FR v1.0 FR-CAP-03: how long each stage of a successful capture took. <see cref="Exposure"/> runs from the
/// start of the camera session to the moment the new buffer appeared (settings, press, exposure, in-camera
/// processing); <see cref="Download"/> covers the master and any JPEG companion; <see cref="Save"/> the disk writes.</summary>
public sealed record CaptureTimings(TimeSpan Exposure, TimeSpan Download, TimeSpan Save)
{
    public TimeSpan Total => Exposure + Download + Save;

    /// <summary>"exposure 1.2 s, download 3.4 s, save 0.1 s" - for the log.</summary>
    public string Describe() => string.Create(
        System.Globalization.CultureInfo.InvariantCulture,
        $"exposure {Exposure.TotalSeconds:0.0} s, download {Download.TotalSeconds:0.0} s, save {Save.TotalSeconds:0.0} s");
}

public sealed class CaptureResult
{
    /// <summary>FR v1.0 FR-CAP-03: per-stage durations of a successful capture; null when it failed or the service
    /// does not measure them.</summary>
    public CaptureTimings? Timings { get; init; }

    public required bool Success { get; init; }
    public string? FilePath { get; init; }

    /// <summary>The extra JPEG saved alongside <see cref="FilePath"/> when <see cref="CaptureRequest.SaveJpegCompanion"/>
    /// was set and it was downloaded/saved successfully. Null otherwise - including when it was requested
    /// but failed; that failure never fails the capture itself (see <see cref="CaptureRequest.SaveJpegCompanion"/>).</summary>
    public string? CompanionFilePath { get; init; }
    public string? ErrorMessage { get; init; }

    /// <summary>Review 21 Nov 2026: set on a successful capture when a step after the save failed (the camera's copy could
    /// not be cleared, the post-shot status could not be read). The frame is on disk; the app tells the photographer it may
    /// come back on Import.</summary>
    public string? AfterSaveWarning { get; init; }

    /// <summary>Capture-process redesign, stage D: what became of the shutter/aperture/ISO this shot asked for - skipped
    /// because the dial's mode sets them itself, or sent and then (not) reported back. Empty when nothing was asked.</summary>
    public IReadOnlyList<SettingOutcome> SettingOutcomes { get; init; } = [];
    public string RawOutput { get; init; } = string.Empty;

    /// <summary>The camera's status immediately after the shot, read in the same connect/disconnect session
    /// as the capture itself (audit P1-3) - callers that used to follow every capture with a separate
    /// <see cref="ICameraService.GetStatusAsync"/> call (a whole extra connect/disconnect round-trip) can use
    /// this instead. Null if the capture failed before a status could be read.</summary>
    public CameraStatus? Status { get; init; }
}
