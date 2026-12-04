using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using Pentax.Pslr.Commands;
using Pentax.Pslr.Diagnostics;
using Pentax.Pslr.Models;
using Pentax.Pslr.Protocol;
using Pentax.Pslr.Transport;
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Services;

/// <summary>The status dump and the protocol's numbers in the app's own types, and back.</summary>
public sealed partial class PentaxPslrCameraService
{
    internal static CameraStatus ToCore(PslrStatus status, string? firmwareVersion = null, byte[]? raw = null) => new()
    {
        IsConnected = true,
        // Battery stage 3a: the two raw bytes, uncalibrated (K200dBatteryLayout). Battery itself stays null - not a level yet.
        BatteryRestRaw = raw is null ? null : K200dBatteryDecoder.ReadRaw(raw)?.Rest,
        BatteryLoadRaw = raw is null ? null : K200dBatteryDecoder.ReadRaw(raw)?.Load,
        CameraModel = "K200D",
        CurrentShutterSpeed = status.CurrentShutterSpeed.ToString(),
        CurrentAperture = status.CurrentAperture.ToDouble() is { } ca && ca > 0 ? ca.ToString(CultureInfo.InvariantCulture) : null,
        CurrentIso = status.CurrentIso.ToString(CultureInfo.InvariantCulture),
        SetShutterSpeed = status.SetShutterSpeed.ToString(),
        SetAperture = status.SetAperture.ToDouble() is { } sa && sa > 0 ? sa.ToString(CultureInfo.InvariantCulture) : null,
        FirmwareVersion = firmwareVersion,
        DriveMode = DescribeDriveMode(status.DriveMode),
        AfMode = DescribeAfMode(status.AfMode),
        ExposureMode = DescribeExposureMode(status.ExposureMode),
        AfPointSelect = DescribeAfPointSelect(status.AfPointSelect),
        SelectedAfPoint = DescribeAfPoint(status.SelectedAfPoint),
        FocusedAfPoint = DescribeAfPoint(status.FocusedAfPoint),
        // A Portrait or SCN position reports the exposure mode of P (wire 0); only byte 0x0B3 tells them apart.
        ExposureModeValue = status.ExposureMode == 0 && PicturePositionByte(raw) != 0 ? null : ToCoreExposureMode(status.ExposureMode),
        // Capture-process redesign, stage A (21 Nov 2026).
        ModeDial = ToModeDial(status.ExposureMode, PicturePositionByte(raw)),
        ModeDialWire = (int)status.ExposureMode,
        ExposureCompensationEv = status.ExposureCompensation.ToDouble(),
        FixedIso = (int)status.FixedIso,
        AutoIsoMin = (int)status.AutoIsoMin,
        AutoIsoMax = (int)status.AutoIsoMax,
        LensReportsApertureRange = status.LensMinAperture.ToDouble() is > 0 && status.LensMaxAperture.ToDouble() is > 0,
        // Field-findings block 2 (TRACE 21 Nov 2026): the four settings that used to be write-only, from the raw dump.
        WhiteBalanceValue = Extended(raw)?.WhiteBalanceMode is { } wb ? FromProtocolWhiteBalance(wb) : null,
        AeMeteringValue = Extended(raw)?.AeMeteringMode is { } metering && metering <= (uint)AeMetering.Spot ? (AeMetering)metering : null,
        FlashModeValue = Extended(raw)?.FlashMode is { } flash ? FromProtocolFlashMode(flash) : null,
        ColorSpaceValue = Extended(raw)?.ColorSpace is { } space && space <= (uint)ColorSpace.AdobeRgb ? (ColorSpace)space : null,
        AfPointSelectValue = ToCoreAfPointSelect(status.AfPointSelect),
        JpegImageToneValue = ToCoreJpegImageTone(status.JpegImageTone),
        JpegQualityValue = ToCoreJpegQuality(status.JpegQualityRaw),
        JpegResolutionValue = ToCoreJpegResolution(status.JpegResolution),
        FocusedAfPointValue = ToCoreAfPoint(status.FocusedAfPoint),
        AutoFocusModeValue = ToCoreAfMode(status.AfMode),
        DriveModeValue = ToCoreDriveMode(status.DriveMode),
        // Roadmap A4 / 4.1 - ⚠ Hardware-unverified, see CountPendingBuffers.
        PendingBuffers = CountPendingBuffers(status.BufferMask),
        RawFields = new Dictionary<string, string>
        {
            ["fixed iso"] = status.FixedIso.ToString(CultureInfo.InvariantCulture),
            ["auto iso range"] = $"{status.AutoIsoMin}-{status.AutoIsoMax}",
            ["buffer mask"] = $"0x{status.BufferMask:X}",
            ["exposure compensation"] = status.ExposureCompensation.ToDouble()?.ToString("+0.0;-0.0;0", CultureInfo.InvariantCulture) ?? "-"
        },
        RawText = $"K200D via native Pentax.Pslr - exposure mode {status.ExposureMode}, drive mode {status.DriveMode}, af mode {status.AfMode}."
    };

    /// <summary>pslr_exposure_mode_t, named exactly as the user manual p.85-97 does (it never abbreviates to
    /// P/Tv/Av/M/Sv). 10-12 and 13/16 are defensive fallbacks for values this body's dial can't actually
    /// select (OffAuto variants, TAv, X-sync exist on other pkTriggerCord-supported cameras, not the K200D).</summary>
    private static string DescribeExposureMode(uint mode) => mode switch
    {
        0 => "Program",
        1 => "Auto Picture",
        4 => "Shutter Priority",
        5 => "Aperture Priority",
        8 => "Manual",
        9 => "Bulb",
        10 => "Aperture Priority (flash off-auto)",
        11 => "Manual (flash off-auto)",
        12 => "Bulb (flash off-auto)",
        13 => "TAv",
        15 => "Sensitivity Priority",
        16 => "X-sync",
        _ => $"Unknown (0x{mode:X})"
    };

    /// <summary>pslr_af_mode_t, pentax_scsi_protocol.md section 3.11 ([18 05]).</summary>
    private static string DescribeAfMode(uint mode) => mode switch
    {
        0 => "Manual Focus",
        1 => "AF.S",
        2 => "AF.C",
        3 => "AF.A",
        _ => $"Unknown (0x{mode:X})"
    };

    /// <summary>pslr_drive_mode_t - DriveMode's member order matches this exactly, so Enum.GetName works directly.</summary>
    private static string DescribeDriveMode(uint mode) =>
        Enum.IsDefined((DriveMode)mode) ? ((DriveMode)mode).ToString() : $"Unknown (0x{mode:X})";

    /// <summary>pslr_af_point_sel_t, pentax_scsi_protocol.md section 3.11 ([18 06]). User manual p.105 names:
    /// N Auto, S Select, O Center. Value 0 ("Auto-5") is defensive only - not reachable via this app's own
    /// AutoFocusPointSelect, which never sends it on this body.</summary>
    private static string DescribeAfPointSelect(uint mode) => mode switch
    {
        0 => "Auto (5-point)",
        1 => "Select",
        2 => "Center",
        3 => "Auto",
        _ => $"Unknown (0x{mode:X})"
    };

    /// <summary>pslr_af11_point_t single-bit values (K200D's 11-point SAFOX VIII+ module). 0 reads as "Auto"
    /// (no single point chosen - expected whenever AF point select isn't "Select"); anything else that isn't
    /// one of the 11 known single bits is shown as a raw mask (e.g. a multi-point in-progress focus hunt).</summary>
    private static string DescribeAfPoint(uint mask) => mask switch
    {
        0 => "Auto",
        (uint)AfPoint.TopLeft => "Top Left",
        (uint)AfPoint.TopMid => "Top Mid",
        (uint)AfPoint.TopRight => "Top Right",
        (uint)AfPoint.FarLeft => "Far Left",
        (uint)AfPoint.MidLeft => "Mid Left",
        (uint)AfPoint.Center => "Center",
        (uint)AfPoint.MidRight => "Mid Right",
        (uint)AfPoint.FarRight => "Far Right",
        (uint)AfPoint.BottomLeft => "Bottom Left",
        (uint)AfPoint.BottomMid => "Bottom Mid",
        (uint)AfPoint.BottomRight => "Bottom Right",
        _ => $"0x{mask:X}"
    };

    /// <summary>Typed counterpart of <see cref="DescribeAfPoint"/>: null for "Auto" (mask 0) and for any mask
    /// that isn't exactly one of the 11 known single bits - a caller that wants a single point to anchor
    /// something to (photo analysis) should get nothing rather than a guess at an ambiguous multi-point mask.</summary>
    private static AfPoint? ToCoreAfPoint(uint mask) =>
        Enum.IsDefined((AfPoint)mask) ? (AfPoint)mask : null;

    /// <summary>Reverse of <see cref="ToProtocolExposureMode"/>'s mapping, read off the status dump's full
    /// pslr_exposure_mode_t numbering (not the compact wire-only numbering - see <see cref="DescribeExposureMode"/>).
    /// Null for anything this app's UI doesn't offer a selection for (Green/TAv/X-sync), so the UI leaves its
    /// current selection alone rather than guessing (audit P1-2).</summary>
    private static ExposureMode? ToCoreExposureMode(uint wireMode) => wireMode switch
    {
        0 => ExposureMode.Program,
        4 => ExposureMode.ShutterPriority,
        5 or 10 => ExposureMode.AperturePriority,
        8 or 11 => ExposureMode.Manual,
        9 or 12 => ExposureMode.Bulb,
        15 => ExposureMode.SensitivityPriority,
        _ => null
    };

    /// <summary>Capture-process redesign, stage A: the status dump's exposure-mode value as a <see cref="ModeDial"/> position.
    /// Wire 1 is Auto Picture (field run 21 Nov 2026, TRACE); the exposure modes follow pslr_exposure_mode_t. The wire values
    /// of Portrait..Flash OFF and SCN are not known yet (field check F-1) - they, TAv (13) and X-sync (16, other bodies)
    /// come back as <see cref="ModeDial.Unknown"/>, never as a guessed position.</summary>
    internal static ModeDial ToModeDial(uint wireMode, byte picturePositionByte = 0) => wireMode switch
    {
        // Field runs 30 Nov and 1 Dec 2026 (TRACE, each read with the dial set on it): the Picture and Scene positions other than
        // Auto Picture report wire 0 like P, and byte 0x0B3 names them: 05 Portrait, 06 Landscape, 07 Macro, 08 Moving Object,
        // 09 Night Scene Portrait, 0A Flash OFF, 0B SCN; in P it is 00. Any other non-zero value is "unknown" - the camera decides.
        0 when picturePositionByte == 0x05 => ModeDial.Portrait,
        0 when picturePositionByte == 0x06 => ModeDial.Landscape,
        0 when picturePositionByte == 0x07 => ModeDial.Macro,
        0 when picturePositionByte == 0x08 => ModeDial.MovingObject,
        0 when picturePositionByte == 0x09 => ModeDial.NightScenePortrait,
        0 when picturePositionByte == 0x0A => ModeDial.FlashOff,
        0 when picturePositionByte == 0x0B => ModeDial.Scene,
        0 when picturePositionByte != 0 => ModeDial.Unknown,
        0 => ModeDial.Program,
        1 => ModeDial.AutoPicture,
        4 => ModeDial.ShutterPriority,
        5 or 10 => ModeDial.AperturePriority,
        8 or 11 => ModeDial.Manual,
        9 or 12 => ModeDial.Bulb,
        15 => ModeDial.SensitivityPriority,
        _ => ModeDial.Unknown
    };

    /// <summary>Status byte 0x0B3: 0 in P, and for the positions that share P's wire value the position (05 Portrait … 0B SCN).</summary>
    internal static byte PicturePositionByte(byte[]? raw) => raw is { Length: > 0xB3 } ? raw[0xB3] : (byte)0;

    /// <summary>Reverse of <see cref="DescribeAfMode"/>'s wire numbering. Null for "Manual Focus" (wire 0) -
    /// <see cref="AutoFocusMode"/> only models the K200D's two AF-switch positions (AF.S/AF.C), same
    /// "nothing to map it to" stance <see cref="ToCoreExposureMode"/> takes for modes this app's UI doesn't
    /// offer.</summary>
    private static AutoFocusMode? ToCoreAfMode(uint wireMode) => wireMode switch
    {
        1 => AutoFocusMode.AfS,
        2 => AutoFocusMode.AfC,
        _ => null
    };

    /// <summary>Reverse of <see cref="DescribeDriveMode"/>'s own mapping - <see cref="DriveMode"/>'s member
    /// order already matches the wire value exactly (see that method's comment), so this is the same
    /// direct cast, just returning null instead of a label for anything outside the 7 known values.</summary>
    private static DriveMode? ToCoreDriveMode(uint wireMode) =>
        Enum.IsDefined((DriveMode)wireMode) ? (DriveMode)wireMode : null;

    /// <summary>Reverse of <see cref="ToProtocolAfPointSelect"/>.</summary>
    private static AutoFocusPointSelect? ToCoreAfPointSelect(uint wireMode) => wireMode switch
    {
        (uint)PslrAfPointSelect.Auto5 or (uint)PslrAfPointSelect.Auto11 => AutoFocusPointSelect.Auto,
        (uint)PslrAfPointSelect.Select => AutoFocusPointSelect.Select,
        (uint)PslrAfPointSelect.Spot => AutoFocusPointSelect.Center,
        _ => null
    };

    /// <summary>K200D: raw 0 = three stars, 1 = two, 2 = one (<c>3 - stars</c>, pkTriggerCord and the menu, 2 Dec 2026); raw 3 is "no stars", not offered.</summary>
    internal static JpegQuality? ToCoreJpegQuality(uint raw) => raw switch
    {
        0 => JpegQuality.ThreeStars,
        1 => JpegQuality.TwoStars,
        2 => JpegQuality.OneStar,
        _ => null
    };

    internal static uint ToProtocolJpegQuality(JpegQuality quality) => (uint)quality;

    /// <summary>K200D: index 0 = 10M, 1 = 6M, 2 = 2M.</summary>
    internal static JpegResolution? ToCoreJpegResolution(uint raw) =>
        raw <= (uint)JpegResolution.TwoMegapixel ? (JpegResolution)raw : null;

    /// <summary>Reverse of <see cref="ToProtocolJpegImageTone"/>.</summary>
    private static JpegImageTone? ToCoreJpegImageTone(uint wireTone) => wireTone switch
    {
        0 => JpegImageTone.Natural,
        1 => JpegImageTone.Bright,
        2 => JpegImageTone.Portrait,
        3 => JpegImageTone.Landscape,
        4 => JpegImageTone.Vibrant,
        5 => JpegImageTone.Monochrome,
        _ => null
    };

    private static PslrBufferType ToBufferType(CaptureFileFormat format) => format switch
    {
        CaptureFileFormat.Pef => PslrBufferType.Pef,
        CaptureFileFormat.Dng => PslrBufferType.Dng,
        _ => PslrBufferType.JpegMax
    };

    /// <summary>pslr_flash_mode_t skips the value 7, so Wireless is 8, not a direct cast of our enum's 7.</summary>
    private static uint ToProtocolFlashMode(FlashMode mode) => mode == FlashMode.Wireless ? 8u : (uint)mode;

    /// <summary>Reverse of <see cref="ToProtocolFlashMode"/>; null for a value this app has no member for (7 is not used).</summary>
    internal static FlashMode? FromProtocolFlashMode(uint wire) => wire switch
    {
        8 => FlashMode.Wireless,
        <= (uint)FlashMode.AutoRedEye => (FlashMode)wire,
        _ => null
    };

    /// <summary>Reverse of <see cref="ToProtocolWhiteBalance"/>; null outside the K200D's ten presets.</summary>
    internal static WhiteBalanceMode? FromProtocolWhiteBalance(uint wire) =>
        wire <= (uint)WhiteBalanceMode.Manual ? (WhiteBalanceMode)wire : null;

    private static K200dExtendedStatus? Extended(byte[]? raw) => raw is null ? null : K200dExtendedStatus.Parse(raw);

    /// <summary>pslr_white_balance_mode_t numbering for the K200D's real 10 presets (user manual p.150-151).</summary>
    private static uint ToProtocolWhiteBalance(WhiteBalanceMode mode) => mode switch
    {
        WhiteBalanceMode.Auto => 0,
        WhiteBalanceMode.Daylight => 1,
        WhiteBalanceMode.Shade => 2,
        WhiteBalanceMode.Cloudy => 3,
        WhiteBalanceMode.FluorescentD => 4,
        WhiteBalanceMode.FluorescentN => 5,
        WhiteBalanceMode.FluorescentW => 6,
        WhiteBalanceMode.Tungsten => 7,
        WhiteBalanceMode.Flash => 8,
        WhiteBalanceMode.Manual => 9,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    /// <summary>Maps Core's K200D-specific ExposureMode (named per the user manual's own terminology, p.85)
    /// onto the protocol's full pslr_exposure_mode_t - PentaxCamera.SetExposureModeAsync converts that
    /// internally to the wire's compact numbering.</summary>
    private static PslrExposureMode ToProtocolExposureMode(ExposureMode mode) => mode switch
    {
        ExposureMode.Program => PslrExposureMode.P,
        ExposureMode.SensitivityPriority => PslrExposureMode.Sv,
        ExposureMode.ShutterPriority => PslrExposureMode.Tv,
        ExposureMode.AperturePriority => PslrExposureMode.Av,
        ExposureMode.Manual => PslrExposureMode.M,
        ExposureMode.Bulb => PslrExposureMode.B,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };

    /// <summary>pslr_jpeg_image_tone_t - the K200D only supports the first six (user manual p.146); Bright is
    /// wire value 1, Natural is 0 (pkTriggerCord's own numbering doesn't start with the camera's default).</summary>
    private static uint ToProtocolJpegImageTone(JpegImageTone tone) => tone switch
    {
        JpegImageTone.Natural => 0,
        JpegImageTone.Bright => 1,
        JpegImageTone.Portrait => 2,
        JpegImageTone.Landscape => 3,
        JpegImageTone.Vibrant => 4,
        JpegImageTone.Monochrome => 5,
        _ => throw new ArgumentOutOfRangeException(nameof(tone))
    };

    /// <summary>Core's AutoFocusPointSelect only has the three options the K200D's own menu offers (user
    /// manual p.105: N Auto, S Select, O Center). "Auto" is sent as the protocol's 0 ("Auto5" in pkTriggerCord's
    /// naming): that is what the K200D stores - the field run of 21 Nov 2026 wrote Auto11 (3) and read 0 back,
    /// and wrote 0 and read 0 (TRACE, capture-process redesign stage A). "Center" maps onto the protocol's
    /// generically-named "Spot" value.</summary>
    internal static uint ToProtocolAfPointSelect(AutoFocusPointSelect mode) => mode switch
    {
        AutoFocusPointSelect.Auto => (uint)PslrAfPointSelect.Auto5,
        AutoFocusPointSelect.Select => (uint)PslrAfPointSelect.Select,
        AutoFocusPointSelect.Center => (uint)PslrAfPointSelect.Spot,
        _ => throw new ArgumentOutOfRangeException(nameof(mode))
    };
}
