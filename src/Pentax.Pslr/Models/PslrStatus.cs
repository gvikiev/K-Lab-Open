namespace Pentax.Pslr.Models;

/// <summary>
/// Parsed camera status - the fields an <see cref="ICameraProfile"/> extracts from the raw status dump
/// returned by `[00 08] Get Full Status`. Field set matches what pkTriggerCord's K200D parser populates
/// (<c>ipslr_status_parse_k200d</c> in pslr_model.c); fields that model doesn't populate (lens ID, battery
/// voltages) are omitted here rather than exposed as always-zero.
/// </summary>
public sealed record PslrStatus(
    uint BufferMask,
    uint UserModeFlag,
    PslrRational SetShutterSpeed,
    PslrRational CurrentAperture,
    PslrRational SetAperture,
    PslrRational ExposureCompensation,
    uint CurrentIso,
    uint FixedIso,
    uint AutoIsoMin,
    uint AutoIsoMax,
    uint ImageFormat,
    uint JpegResolution,
    uint JpegQualityRaw,
    uint RawFormat,
    uint JpegImageTone,
    uint JpegSaturation,
    uint JpegSharpness,
    uint JpegContrast,
    uint ExposureMode,
    uint AfMode,
    uint AfPointSelect,
    uint SelectedAfPoint,
    uint DriveMode,
    uint ShakeReduction,
    uint JpegHue,
    PslrRational CurrentShutterSpeed,
    uint LightMeterFlags,
    PslrRational LensMinAperture,
    PslrRational LensMaxAperture,
    uint FocusedAfPoint,
    PslrRational Zoom,
    int Focus);
