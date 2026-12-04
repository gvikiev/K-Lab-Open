namespace PentaxK200D.Core.Models;

/// <summary>
/// 18 Nov 2026 UX audit 4.3: a named scene ("Stars", "Copy stand", "Indoor portrait") - the settings a photographer
/// returns to. Every field is optional: null means "not part of this preset" and applying it leaves that setting alone.
/// For White Balance, AE Metering, Flash and Colour Space a null keeps whatever the camera holds (it reports them since
/// field-findings block 2); a preset never records the camera's current value by itself.
/// </summary>
public sealed record ShootingPreset
{
    public required string Name { get; init; }

    public ExposureMode? ExposureMode { get; init; }

    public string? ShutterSpeed { get; init; }

    public string? Aperture { get; init; }

    public string? Iso { get; init; }

    public string? ExposureCompensation { get; init; }

    public string? BulbDuration { get; init; }

    public JpegImageTone? JpegImageTone { get; init; }

    public AutoFocusMode? AutoFocusMode { get; init; }

    public DriveMode? DriveMode { get; init; }

    public WhiteBalanceMode? WhiteBalance { get; init; }

    public AeMetering? AeMetering { get; init; }

    public FlashMode? FlashMode { get; init; }

    public ColorSpace? ColorSpace { get; init; }

    public CaptureFileFormat? FileFormat { get; init; }

    public bool? SaveJpegCompanion { get; init; }

    public bool? AutoFocusBeforeShot { get; init; }
}
