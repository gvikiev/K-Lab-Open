namespace PentaxK200D.Core.Models;

/// <summary>
/// The camera's current status, as reported by <see cref="PentaxK200D.Core.Services.ICameraService.GetStatusAsync"/>.
/// <see cref="RawFields"/>/<see cref="RawText"/> carry extra detail not promoted to a typed property.
/// </summary>
public sealed class CameraStatus
{
    public bool IsConnected { get; init; }
    public string? CameraModel { get; init; }
    public string? LensName { get; init; }
    public string? CurrentShutterSpeed { get; init; }
    public string? CurrentAperture { get; init; }
    public string? CurrentIso { get; init; }

    /// <summary>A battery level as text, when one is known - not a percentage. Always null for the K200D for now:
    /// pkTriggerCord's K200D parser reads no battery field; the raw bytes found since (<see cref="BatteryRestRaw"/>,
    /// <see cref="BatteryLoadRaw"/>, roadmap 4.1) are not calibrated into a level until stage 3b.</summary>
    public string? Battery { get; init; }

    /// <summary>Battery stage 3a (21 Nov 2026): the K200D's raw battery byte at rest (status 0x168) - an uncalibrated count
    /// that follows the cells' voltage (157 fresh NiMH, 132 at the LCD's half, about 121 just before switch-off on one set
    /// of cells - TRACE). Not a level and not a percentage: <see cref="Battery"/> stays null until the scale is calibrated.
    /// Null when not reported.</summary>
    public int? BatteryRestRaw { get; init; }

    /// <summary>Battery stage 3a: the raw byte under load (status 0x169), always below <see cref="BatteryRestRaw"/>.</summary>
    public int? BatteryLoadRaw { get; init; }
    public int? FreeShotsRemaining { get; init; }

    /// <summary>Number of frames still held in the camera's buffer, not yet downloaded (e.g. after a failed
    /// save) - a count of occupied slots, never free space, and there is no known total (roadmap A4 / 4.1).
    /// Null when the backend doesn't report it.</summary>
    public int? PendingBuffers { get; init; }
    public string? FirmwareVersion { get; init; }

    public string? DriveMode { get; init; }
    public string? AfMode { get; init; }
    public string? ExposureMode { get; init; }
    public string? AfPointSelect { get; init; }
    public string? SelectedAfPoint { get; init; }
    public string? FocusedAfPoint { get; init; }

    /// <summary>Typed counterparts of <see cref="ExposureMode"/>/<see cref="AfPointSelect"/>/
    /// <see cref="JpegImageTone"/> above, when the camera's reported wire value maps onto one of this app's
    /// own enum members (null if it reports something outside that - e.g. TAv/X, which this app's UI never
    /// offers). The UI uses these to keep its own "what will Apply send" selection in sync with what the
    /// camera is actually set to, instead of blindly overwriting it with a UI default (see CaptureViewModel's
    /// use of these - "Apply Settings" used to silently reset exposure mode/picture tone, see audit P1-2).</summary>
    public ExposureMode? ExposureModeValue { get; init; }
    public AutoFocusPointSelect? AfPointSelectValue { get; init; }
    public JpegImageTone? JpegImageToneValue { get; init; }

    /// <summary>JPEG quality and recorded pixels as the camera holds them; null when the status carries a value outside the three
    /// the K200D has. Read from <c>0x80</c> (<c>3 - raw</c>) and <c>0x7C</c> (index) - confirmed against the menu 2 Dec 2026.</summary>
    public JpegQuality? JpegQualityValue { get; init; }

    public JpegResolution? JpegResolutionValue { get; init; }

    /// <summary>Typed counterpart of <see cref="AfMode"/>: null for "Manual Focus" (wire value 0) - the
    /// K200D's AF mode switch only has AF.S/AF.C positions (<see cref="AutoFocusMode"/> has no member for
    /// manual focus, so there is nothing to map it to), same "unmodelled value becomes null" stance as
    /// <see cref="ExposureModeValue"/>.</summary>
    public AutoFocusMode? AutoFocusModeValue { get; init; }

    /// <summary>Typed counterpart of <see cref="DriveMode"/>.</summary>
    public DriveMode? DriveModeValue { get; init; }

    /// <summary>Typed counterpart of <see cref="FocusedAfPoint"/>: null when the camera reported "Auto" (no
    /// single point chosen) or a raw mask that isn't exactly one of the 11 known single bits (e.g. a
    /// multi-point focus hunt in progress) - same defensive stance <see cref="FocusedAfPoint"/>'s own string
    /// form already takes, just typed for callers (photo analysis) that need a single point, not a label.</summary>
    public AfPoint? FocusedAfPointValue { get; init; }

    /// <summary>Capture-process redesign, stage A: the mode dial position. Unlike <see cref="ExposureModeValue"/> (null for
    /// anything that is not an exposure mode) this names Auto Picture and the other Picture/Scene positions, and
    /// <see cref="PentaxK200D.Core.Models.ModeDial.Unknown"/> when the camera has not answered or reports a value this
    /// app does not know yet.</summary>
    public ModeDial ModeDial { get; init; }

    /// <summary>The raw exposure-mode value from the status dump, for the log and for mapping the still-unknown dial
    /// positions (field check F-1). Null when the backend has no wire value (the simulator, a disconnected status).</summary>
    public int? ModeDialWire { get; init; }

    /// <summary>EV compensation as the camera holds it (status 0x3C on the K200D) - after the body's own rounding to its
    /// EV step: +0.3 written came back as +0.5 in the field run of 21 Nov 2026 (TRACE).</summary>
    public double? ExposureCompensationEv { get; init; }

    /// <summary>The fixed ISO the camera holds (status 0x60 on the K200D; pkTriggerCord reads "current" ISO from the same
    /// bytes, so in auto ISO this may be the metered value - field check F-4).</summary>
    public int? FixedIso { get; init; }

    /// <summary>The auto-ISO range the camera holds. Kept so ISO writes can pass it back instead of zeros (stage D).</summary>
    public int? AutoIsoMin { get; init; }

    public int? AutoIsoMax { get; init; }

    /// <summary>True when the lens reports an aperture range (its ring is on A, the body can set the aperture); false when
    /// both ends read 0 - a lens without an A position or with the ring off A, where the body runs as Av whatever the dial
    /// says (user manual p.230). ⚠ Hardware-unverified: that such a lens really reports 0/0 (field check F-7).
    /// Null when unknown.</summary>
    public bool? LensReportsApertureRange { get; init; }

    /// <summary>Field-findings block 2 (21 Nov 2026, TRACE): white balance, metering, flash mode and colour space as the camera
    /// holds them - read from status bytes pkTriggerCord's K200D parser does not use (<c>Pentax.Pslr.Models.K200dExtendedStatus</c>).
    /// Null when not reported or when the camera reports a value this app has no member for. Confirmed on one body and firmware
    /// (white balance and colour space in M and P, 2 Dec 2026, docs/testing/picture-settings-research-02dec2026.md).</summary>
    public WhiteBalanceMode? WhiteBalanceValue { get; init; }

    public AeMetering? AeMeteringValue { get; init; }

    public FlashMode? FlashModeValue { get; init; }

    public ColorSpace? ColorSpaceValue { get; init; }

    /// <summary>The shutter speed/aperture the camera will use on the next shot, as distinct from
    /// <see cref="CurrentShutterSpeed"/>/<see cref="CurrentAperture"/> (the live metered values, which read
    /// as unset until the shutter is actually pressed - see PentaxPslrCameraService).</summary>
    public string? SetShutterSpeed { get; init; }
    public string? SetAperture { get; init; }

    public IReadOnlyDictionary<string, string> RawFields { get; init; } = new Dictionary<string, string>();
    public string RawText { get; init; } = string.Empty;

    public static CameraStatus Disconnected(string? reason = null) => new()
    {
        IsConnected = false,
        RawText = reason ?? string.Empty
    };
}
