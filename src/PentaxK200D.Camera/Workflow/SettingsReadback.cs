using System.Globalization;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Workflow;

/// <summary>
/// FR v1.0 FR-CAM-03 (21 Nov 2026): compares what Apply (or a shot) sent with what the camera reports in the same session
/// right after. Capture-process redesign, stage D: the result is now one <see cref="SettingOutcome"/> per compared setting -
/// applied, rounded or ignored - and <see cref="Mismatches"/> is the photographer-facing text of the notable ones.
/// <para>Compared: exposure mode (the dial), shutter and aperture to be used, ISO (the fixed ISO the status holds), EV
/// compensation (the status carries it at 0x3C and the body rounds to its step: +0.3 written came back +0.5 - TRACE),
/// AF mode, drive mode, picture tone. White balance, metering, flash and colour space are not in the parsed status yet
/// (field-findings plan, block 2). A value the status does not report is never a mismatch.</para>
/// <para>⚠ Hardware-unverified: whether the fixed ISO the status reports is the setting or, in auto ISO, the metered value
/// (field check F-4).</para>
/// </summary>
public static class SettingsReadback
{
    /// <summary>Largest EV difference still read as the camera's own rounding (a 1/2-EV body stores +0.3 as +0.5,
    /// -0.3 as 0 - TRACE); anything further is "ignored".</summary>
    private const double RoundingTolerance = 0.35;

    public static IReadOnlyList<SettingOutcome> Outcomes(CameraSettingsUpdate sent, CameraStatus after)
    {
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(after);
        var list = new List<SettingOutcome>();

#pragma warning disable CS0618 // an old caller's mode is still reported against the dial
        if (sent.ExposureMode is { } mode)
#pragma warning restore CS0618
        {
            var reportedMode = after.ExposureModeValue is { } m
                ? (Name: after.ExposureMode ?? m.ToString(), Same: m == mode)
                : after.ModeDial != ModeDial.Unknown
                    ? (Name: ParameterAvailability.DialName(after.ModeDial), Same: after.ModeDial == ParameterAvailability.DialFor(mode))
                    : (Name: (string?)null, Same: true);
            if (reportedMode.Name is not null)
            {
                list.Add(reportedMode.Same
                    ? new SettingOutcome("Exposure mode", mode.ToString(), reportedMode.Name, SettingOutcomeKind.Applied)
                    : new SettingOutcome("Exposure mode", mode.ToString(), reportedMode.Name, SettingOutcomeKind.Ignored,
                        "on the K200D the mode dial on the body decides."));
            }
        }

        if (sent.ShutterSpeed is { } shutter && Seconds(after.SetShutterSpeed) is { } reportedSeconds && Seconds(shutter) is { } sentSeconds)
        {
            list.Add(Compare("Shutter", shutter.Trim(), after.SetShutterSpeed!, Close(sentSeconds, reportedSeconds), null));
        }

        if (sent.Aperture is { } aperture && FNumber(after.SetAperture) is { } reportedF && FNumber(aperture) is { } sentF)
        {
            list.Add(Compare("Aperture", $"f/{F(sentF)}", $"f/{F(reportedF)}", Close(sentF, reportedF),
                "the lens may not reach it, or its ring is not on A."));
        }

        if (sent.Iso is { } iso && after.FixedIso is { } reportedIso
            && int.TryParse(iso, NumberStyles.Integer, CultureInfo.InvariantCulture, out var sentIso))
        {
            list.Add(Compare("ISO", sentIso.ToString(CultureInfo.InvariantCulture), reportedIso.ToString(CultureInfo.InvariantCulture),
                sentIso == reportedIso, null));
        }

        if (sent.ExposureCompensation is { } ev && after.ExposureCompensationEv is { } reportedEv
            && double.TryParse(ev, NumberStyles.Float, CultureInfo.InvariantCulture, out var sentEv))
        {
            var difference = Math.Abs(sentEv - reportedEv);
            var kind = difference < 0.05 ? SettingOutcomeKind.Applied
                : difference <= RoundingTolerance ? SettingOutcomeKind.Rounded
                : SettingOutcomeKind.Ignored;
            list.Add(new SettingOutcome("EV", Ev(sentEv), Ev(reportedEv), kind));
        }

        if (sent.AutoFocusMode is { } af && after.AutoFocusModeValue is { } reportedAf)
        {
            list.Add(Compare("AF mode", af.ToString(), reportedAf.ToString(), af == reportedAf,
                "AF.S/AF.C is chosen in the Rec. Mode menu and cannot be changed in Picture or Scene modes (manual p.105); MF is the lever on the body."));
        }

        if (sent.DriveMode is { } drive && after.DriveModeValue is { } reportedDrive)
        {
            list.Add(Compare("Drive mode", drive.ToString(), reportedDrive.ToString(), drive == reportedDrive, null));
        }

        if (sent.JpegImageTone is { } tone && after.JpegImageToneValue is { } reportedTone)
        {
            list.Add(Compare("Picture tone", tone.ToString(), reportedTone.ToString(), tone == reportedTone, null));
        }

        if (sent.JpegQuality is { } quality && after.JpegQualityValue is { } reportedQuality)
        {
            list.Add(Compare("JPEG quality", quality.ToString(), reportedQuality.ToString(), quality == reportedQuality, null));
        }

        if (sent.JpegResolution is { } size && after.JpegResolutionValue is { } reportedSize)
        {
            list.Add(Compare("JPEG size", size.ToString(), reportedSize.ToString(), size == reportedSize, null));
        }

        // Field-findings block 2 (TRACE 21 Nov 2026): these four are in the status now, so they are checked like the rest.
        if (sent.WhiteBalance is { } wb && after.WhiteBalanceValue is { } reportedWb)
        {
            list.Add(Compare("White balance", wb.ToString(), reportedWb.ToString(), wb == reportedWb, null));
        }

        if (sent.AeMetering is { } metering && after.AeMeteringValue is { } reportedMetering)
        {
            list.Add(Compare("Metering", metering.ToString(), reportedMetering.ToString(), metering == reportedMetering, null));
        }

        if (sent.FlashMode is { } flash && after.FlashModeValue is { } reportedFlash)
        {
            list.Add(Compare("Flash", flash.ToString(), reportedFlash.ToString(), flash == reportedFlash,
                "the dial position offers its own set of flash modes (manual p.62)."));
        }

        if (sent.ColorSpace is { } space && after.ColorSpaceValue is { } reportedSpace)
        {
            list.Add(Compare("Color space", space.ToString(), reportedSpace.ToString(), space == reportedSpace, null));
        }

        return list;
    }

    /// <summary>The notable outcomes as one line each - "Shutter: sent 1/500, the camera reports 1/250."</summary>
    public static IReadOnlyList<string> Mismatches(CameraSettingsUpdate sent, CameraStatus after) =>
        Outcomes(sent, after).Where(o => o.IsNotable).Select(o => o.Describe()).ToList();

    private static SettingOutcome Compare(string field, string sent, string reported, bool same, string? reason) =>
        same
            ? new SettingOutcome(field, sent, reported, SettingOutcomeKind.Applied)
            : new SettingOutcome(field, sent, reported, SettingOutcomeKind.Ignored, reason);

    private static string F(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Ev(double value) => value.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture);

    private static bool Close(double a, double b) => Math.Abs(a - b) <= Math.Max(a, b) * 0.02;

    /// <summary>"1/125", "2", "2/1", "0.5" as seconds; null for anything else (or zero).</summary>
    internal static double? Seconds(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var parts = text.Trim().TrimEnd('s', '"').Split('/');
        if (parts.Length == 2
            && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var n)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0 && n > 0)
        {
            return n / d;
        }

        return parts.Length == 1 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : null;
    }

    /// <summary>"5.6", "f/5.6", "F5.6" as a number; null otherwise.</summary>
    internal static double? FNumber(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var trimmed = text.Trim().TrimStart('f', 'F').TrimStart('/');
        return double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && f > 0 ? f : null;
    }
}
