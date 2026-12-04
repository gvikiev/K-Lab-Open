namespace Pentax.Pslr.Models;

// Protocol-level enums, ported verbatim (including gaps) from pentax_scsi_protocol.md section 3 and pslr.h/pslr.c.
// Kept separate from any UI-facing enum in the consuming app - Pentax.Pslr stays usable standalone.

/// <summary>`[18 01] Exposure Mode` full numbering (pslr_exposure_mode_t) - what the status dump reports.
/// Not what you send to *set* the mode on cameras with <see cref="ICameraProfile.NeedsExposureModeConversion"/>
/// - see <see cref="PslrGuiExposureMode"/> and <c>PentaxCamera.SetExposureModeAsync</c>.</summary>
public enum PslrExposureMode
{
    P = 0,
    Green = 1,
    Tv = 4,
    Av = 5,
    M = 8,
    B = 9,
    AvOffAuto = 10,
    MOffAuto = 11,
    BOffAuto = 12,
    TAv = 13,
    Sv = 15,
    X = 16
}

/// <summary>Compact numbering (pslr_gui_exposure_mode_t) that cameras needing exposure-mode conversion
/// (K200D included) actually expect on the wire for `[18 01]` - collapses the OffAuto variants into their
/// base mode. See pslr.c's exposure_mode_conversion() and the comment "most of the cameras require this".</summary>
public enum PslrGuiExposureMode
{
    Green = 0,
    P = 1,
    Sv = 2,
    Tv = 3,
    Av = 4,
    TAv = 5,
    M = 6,
    B = 7,
    X = 8
}

/// <summary>`[18 10]` / `[18 11]` white balance mode (pslr_white_balance_mode_t).</summary>
public enum PslrWhiteBalanceMode
{
    Auto = 0,
    Daylight = 1,
    Shade = 2,
    Cloudy = 3,
    FluorescentDaylightColor = 4,
    FluorescentDaylightWhite = 5,
    FluorescentCoolWhite = 6,
    Tungsten = 7,
    Flash = 8,
    Manual = 9,
    Manual2 = 10,
    Manual3 = 11,
    Kelvin1 = 12,
    Kelvin2 = 13,
    Kelvin3 = 14,
    FluorescentWarmWhite = 15,
    Cte = 16,
    MultiAuto = 17
}

/// <summary>`[18 04]` flash mode (pslr_flash_mode_t) - note value 7 is unused.</summary>
public enum PslrFlashMode
{
    Manual = 0,
    ManualRedEye = 1,
    Slow = 2,
    SlowRedEye = 3,
    TrailingCurtain = 4,
    Auto = 5,
    AutoRedEye = 6,
    Wireless = 8
}

/// <summary>`[18 05]` autofocus mode (pslr_af_mode_t).</summary>
public enum PslrAfMode
{
    Mf = 0,
    AfS = 1,
    AfC = 2,
    AfA = 3
}

/// <summary>`[18 06]` AF point selection mode (pslr_af_point_sel_t).</summary>
public enum PslrAfPointSelect
{
    Auto5 = 0,
    Select = 1,
    Spot = 2,
    Auto11 = 3
}

/// <summary>`[18 1C]` drive mode (pslr_drive_mode_t).</summary>
public enum PslrDriveMode
{
    Single = 0,
    ContinuousHi = 1,
    SelfTimer12 = 2,
    SelfTimer2 = 3,
    Remote = 4,
    Remote3 = 5,
    ContinuousLo = 6
}

/// <summary>`[18 12]` image format (pslr_image_format_t).</summary>
public enum PslrImageFormat
{
    Jpeg = 0,
    Raw = 1,
    RawPlus = 2
}

/// <summary>`[18 1F]` RAW container format (pslr_raw_format_t) - only meaningful when <see cref="PslrImageFormat"/> is Raw/RawPlus.</summary>
public enum PslrRawFormat
{
    Pef = 0,
    Dng = 1
}

/// <summary>`[18 23]` colour space (pslr_color_space_t).</summary>
public enum PslrColorSpace
{
    SRgb = 0,
    AdobeRgb = 1
}

/// <summary>`[18 1B]` JPEG image tone (pslr_jpeg_image_tone_t). K200D's profile caps this at Monochrome
/// (<c>max_supported_image_tone</c> in pslr_model.c) - later values exist for newer bodies only.</summary>
public enum PslrJpegImageTone
{
    Natural = 0,
    Bright = 1,
    Portrait = 2,
    Landscape = 3,
    Vibrant = 4,
    Monochrome = 5,
    Muted = 6,
    ReversalFilm = 7,
    BleachBypass = 8,
    Radiant = 9,
    CrossProcessing = 10,
    Flat = 11,
    Auto = 12
}
