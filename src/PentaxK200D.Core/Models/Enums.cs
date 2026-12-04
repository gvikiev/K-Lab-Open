namespace PentaxK200D.Core.Models;

public enum CaptureFileFormat
{
    Jpeg,
    Pef,
    Dng
}

public enum DriveMode
{
    Single,
    ContinuousHi,
    SelfTimer12,
    SelfTimer2,
    Remote,
    Remote3,
    ContinuousLo
}

public enum FlashMode
{
    Manual,
    ManualRedEye,
    Slow,
    SlowRedEye,
    TrailingCurtain,
    Auto,
    AutoRedEye,
    Wireless
}

/// <summary>The K200D's own AF mode switch only has these two positions (user manual: no AF.A on this
/// body - confirmed by its absence anywhere in the manual - unlike later Pentax DSLRs).</summary>
public enum AutoFocusMode
{
    AfS,
    AfC
}

/// <summary>`[18 06]` AF point selection mode. The user manual (p.105, "Selecting the Focusing Area (AF
/// Point)") documents exactly three options for this body - N Auto, S Select, O Center - not the
/// Auto-5/Auto-11/Select/Spot four-way split some other pkTriggerCord-supported cameras expose (the K200D
/// has only one 11-point AF sensor, so there's no separate "5-point auto" mode to choose between, and the
/// manual calls the fixed-center option "Center", not "Spot").</summary>
public enum AutoFocusPointSelect
{
    Auto,
    Select,
    Center
}

/// <summary>`[18 01]` exposure mode. The user manual (p.85, "Changing the Exposure Mode") names these six
/// in full - it never abbreviates them to P/Sv/Tv/Av/M - and is explicit that "Auto Picture" and the other
/// scene-dial positions are a separate "Picture mode" concept in Pentax's own terminology, not one of the
/// Exposure Modes, so it's deliberately not a member here (no TAv/X either - those are other
/// pkTriggerCord-supported cameras, not this body).</summary>
public enum ExposureMode
{
    Program,
    SensitivityPriority,
    ShutterPriority,
    AperturePriority,
    Manual,
    Bulb
}

/// <summary>
/// Where the K200D's mode dial is, as the status dump reports it (capture-process redesign, stage A, 21 Nov 2026). The
/// dial is physical: the body takes `[18 01]` exposure-mode writes with S1 = OK but keeps reporting the dial position
/// (field run 21 Nov 2026, 7 of 7 writes ignored with the dial on Auto Picture - TRACE; pkTriggerCord itself warns
/// "set the mode dial to ... or USER"). Unlike <see cref="ExposureMode"/> this also names the Picture and Scene
/// positions (user manual p.32-33), because they decide what the app may set.
/// <para>⚠ Hardware-unverified: only Auto Picture (wire 1) and the exposure modes' wire values are known; the wire
/// values of Portrait..Flash OFF and SCN are not (field check F-1), so they arrive as <see cref="Unknown"/>, which
/// <c>ParameterAvailability</c> treats like a Picture mode - the safe side.</para>
/// </summary>
public enum ModeDial
{
    Unknown,
    AutoPicture,
    Portrait,
    Landscape,
    Macro,
    MovingObject,
    NightScenePortrait,
    FlashOff,
    Scene,
    Program,
    SensitivityPriority,
    ShutterPriority,
    AperturePriority,
    Manual,
    Bulb
}

/// <summary>`[18 1B]` JPEG "Custom Image" tone preset, restricted to the six the K200D actually supports
/// (user manual p.146: Bright [default], Natural, Portrait, Landscape, Vibrant, Monochrome) - the rest of
/// pkTriggerCord's pslr_jpeg_image_tone_t values are for later bodies only.</summary>
public enum JpegImageTone
{
    Bright,
    Natural,
    Portrait,
    Landscape,
    Vibrant,
    Monochrome
}

/// <summary>`[18 13]` JPEG quality: the K200D's three levels (menu "Quality", user manual p.74), best first. Raw value on the
/// wire is <c>3 - stars</c>. Read and written from 2 Dec 2026 (Diagnostics menu 17 on a real body).</summary>
public enum JpegQuality
{
    ThreeStars,
    TwoStars,
    OneStar
}

/// <summary>`[18 14]` JPEG recorded pixels: the K200D's three sizes (menu "JPEG recorded pixels", user manual p.74), largest first.
/// Raw value on the wire is the index in this order.</summary>
public enum JpegResolution
{
    TenMegapixel,
    SixMegapixel,
    TwoMegapixel
}

public enum AeMetering
{
    Multi,
    Center,
    Spot
}

/// <summary>`[18 10]` white balance mode, restricted to the K200D's actual 8 presets (user manual p.150-151:
/// Auto/Daylight/Shade/Cloudy/Fluorescent[D,N,W]/Tungsten/Flash/Manual, no fine-tuning variants, Kelvin
/// presets, CTE or MultiAuto - those belong to later Pentax bodies pkTriggerCord also supports).</summary>
public enum WhiteBalanceMode
{
    Auto,
    Daylight,
    Shade,
    Cloudy,
    FluorescentD,
    FluorescentN,
    FluorescentW,
    Tungsten,
    Flash,
    Manual
}

/// <summary>`[18 07]` single AF point, as a bitmask (pslr_af11_point_t). The K200D's SAFOX VIII+ module has
/// 11 points in a 3/5/3 cross layout - these are the only individually-selectable ones (used when
/// <see cref="AutoFocusPointSelect"/> is <see cref="AutoFocusPointSelect.Select"/>).</summary>
[Flags]
public enum AfPoint
{
    TopLeft = 0x01,
    TopMid = 0x02,
    TopRight = 0x04,
    FarLeft = 0x08,
    MidLeft = 0x10,
    Center = 0x20,
    MidRight = 0x40,
    FarRight = 0x80,
    BottomLeft = 0x100,
    BottomMid = 0x200,
    BottomRight = 0x400
}

public enum ColorSpace
{
    SRgb,
    AdobeRgb
}

/// <summary>
/// Severity for a <see cref="PentaxK200D.Core.Services.CameraLogEntry"/>, used to colour the diagnostics log in the UI.
/// </summary>
public enum CameraLogLevel
{
    Info,
    Warning,
    Error
}
