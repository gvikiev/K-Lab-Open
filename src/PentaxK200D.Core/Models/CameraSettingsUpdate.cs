namespace PentaxK200D.Core.Models;

/// <summary>
/// Everything the "Apply Settings" panel can change in one go, as one batch - audit P1-3: sending these one
/// at a time (the original design) meant six separate connect/disconnect sessions for a single click of
/// "Apply", on top of the one connect-per-call already paid for every other operation. Every property is
/// optional: leave one null to leave that setting alone - <see cref="ICameraService.ApplySettingsAsync"/>
/// only sends what's actually set here, inside a single session.
/// </summary>
public sealed class CameraSettingsUpdate
{
    /// <summary>Capture-process redesign, stage D: never sent. The K200D answers S1 = OK to <c>[18 01]</c> and keeps its mode
    /// dial (field run 21 Nov 2026, 7 of 7 writes ignored); the camera services log it and report it as skipped. Kept only so
    /// an old caller or a stored request still deserialises - field check F-2 may reopen P/Tv/Av/M.</summary>
    [Obsolete("The K200D's mode dial decides; the camera services never send an exposure mode (capture-process redesign, stage D).")]
    public ExposureMode? ExposureMode { get; init; }
    public JpegImageTone? JpegImageTone { get; init; }
    public JpegQuality? JpegQuality { get; init; }
    public JpegResolution? JpegResolution { get; init; }
    public string? ShutterSpeed { get; init; }
    public string? Aperture { get; init; }
    public string? Iso { get; init; }

    /// <summary>EV value as a decimal string, e.g. "+0.7" or "-1.3".</summary>
    public string? ExposureCompensation { get; init; }

    // ---- Roadmap 3.3 ---------------------------------------------------------------------------------
    // Set a field only when it should change: null leaves the camera alone. White Balance/AE Metering/Flash Mode/Color
    // Space are read back since field-findings block 2 (CameraStatus.WhiteBalanceValue etc.), like AfMode/DriveMode
    // (CameraStatus.AutoFocusModeValue/DriveModeValue); where a status does not report one, only a value the user actually
    // picked this time may be set here, never a remembered default.

    public WhiteBalanceMode? WhiteBalance { get; init; }
    public AeMetering? AeMetering { get; init; }
    public AutoFocusMode? AutoFocusMode { get; init; }
    public DriveMode? DriveMode { get; init; }
    public FlashMode? FlashMode { get; init; }
    public ColorSpace? ColorSpace { get; init; }

    /// <summary>True if every property above is null - nothing to send.</summary>
    public bool IsEmpty =>
#pragma warning disable CS0618 // an obsolete mode alone still counts as "something asked for", so it is reported as skipped
        ExposureMode is null
#pragma warning restore CS0618
        && JpegImageTone is null && JpegQuality is null && JpegResolution is null && ShutterSpeed is null && Aperture is null
        && Iso is null && ExposureCompensation is null && WhiteBalance is null && AeMetering is null
        && AutoFocusMode is null && DriveMode is null && FlashMode is null && ColorSpace is null;
}

public sealed class CameraSettingsResult
{
    public required bool Success { get; init; }
    public string? ErrorMessage { get; init; }

    /// <summary>The camera's status read in the same session right after applying the settings (audit
    /// P1-3) - avoids a second connect/disconnect round-trip just to refresh the UI.</summary>
    public CameraStatus? Status { get; init; }

    /// <summary>Capture-process redesign, stage D: per setting, what the camera did with it (applied, rounded, ignored) or
    /// why it was not sent. Empty when nothing was asked or the backend does not report it.</summary>
    public IReadOnlyList<SettingOutcome> SettingOutcomes { get; init; } = [];
}
