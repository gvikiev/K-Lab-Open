using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Workflow;

/// <summary>What the app may do with one capture parameter in the body's current state.</summary>
public enum Availability
{
    /// <summary>The app sets it and the camera uses it.</summary>
    Settable,

    /// <summary>The camera picks the value itself in this state ("auto in this mode") - a write is taken and ignored.</summary>
    CameraDecides,

    /// <summary>The parameter does not exist in this mode (EV in M, a shutter speed in Bulb, ...).</summary>
    NotInThisMode,

    /// <summary>The mounted lens prevents it (aperture ring off A, a lens without an A position).</summary>
    NotWithThisLens,

    /// <summary>The camera takes the write, but whether the shot uses it in this state has not been checked on a real body
    /// yet. The UI treats it like <see cref="CameraDecides"/> with a note; never as settable.</summary>
    Unverified
}

/// <summary>One parameter's availability and the reason to show for it (empty when settable).</summary>
public sealed record ParameterRule(Availability Availability, string Reason)
{
    public static readonly ParameterRule Settable = new(Availability.Settable, string.Empty);

    public bool IsSettable => Availability == Availability.Settable;
}

/// <summary>The body state that decides what may be set - built from the camera's own status, never from a UI pick
/// (capture-process redesign, stage B).</summary>
/// <param name="Dial">Mode dial position.</param>
/// <param name="LensReportsApertureRange">False for a lens whose aperture ring is off A (or has no A position): the body
/// then runs as Av whatever the dial says (user manual p.230). Null when unknown - no restriction is applied.</param>
public sealed record BodyState(ModeDial Dial, bool? LensReportsApertureRange = null)
{
    public static BodyState From(CameraStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.IsConnected
            ? new BodyState(status.ModeDial, status.LensReportsApertureRange)
            : new BodyState(ModeDial.Unknown);
    }
}

/// <summary>Every capture parameter's rule for one <see cref="BodyState"/>.</summary>
public sealed record ParameterRules(
    ParameterRule ShutterSpeed,
    ParameterRule Aperture,
    ParameterRule BulbDuration,
    ParameterRule Iso,
    ParameterRule ExposureCompensation,
    ParameterRule AeLock,
    ParameterRule AutoFocusMode,
    ParameterRule AfPoint,
    ParameterRule DriveMode,
    ParameterRule ImageTone,
    ParameterRule WhiteBalance,
    ParameterRule AeMetering,
    ParameterRule ColorSpace,
    ParameterRule FlashMode,
    ParameterRule FileFormat,
    ParameterRule JpegQuality,
    ParameterRule JpegResolution,
    ParameterRule DustRemoval);

/// <summary>
/// Capture-process redesign, stage B (docs/capture-process-redesign-plan.md §3): one table of what the K200D lets the app
/// set in each mode-dial position, built from the camera's reported state. It replaces deciding from the exposure mode the
/// user picked in the UI - the field run of 21 Nov 2026 showed the body takes `[18 01]` and ignores it, so a UI pick can
/// disagree with the dial and make a shutter bracket "run" with every frame identical.
/// <para>Sources per cell: user manual p.85-101 (Tv/Av/ISO/EV/AE lock per exposure mode), p.105 (AF mode and AF point
/// cannot be changed in Picture and Scene modes), p.144 (Custom Image likewise), p.62 (Flash OFF), p.230 (aperture ring off
/// A); the field run (TRACE): Tv written in Auto Picture taken with S1 = OK and not used, AF.C written in Auto Picture not
/// used, drive/format writes stored in Auto Picture. Cells nobody has checked - ISO, EV, WB, metering, colour space and AE
/// lock in a Picture or Scene mode (metering and colour space are settable in Auto Picture) - are <see cref="Availability.Unverified"/> (field check F-5), never settable.</para>
/// <para>An unknown dial position (<see cref="ModeDial.Unknown"/>: no status yet, a disconnected camera, or a Picture/Scene
/// wire value not mapped yet - field check F-1) gets the Picture-mode row: the safe side is "the camera decides", never a
/// write that would be silently ignored.</para>
/// </summary>
public static class ParameterAvailability
{
    private const string ToneIgnoredReason = "The camera takes the tone sent over USB but the picture does not follow it (checked on frames in M and P, 2 Dec 2026) - set the tone in the camera's own menu (Custom Image).";
    private const string PictureReason = "Set by the camera in this mode - turn the mode dial to P, Sv, Tv, Av or M to choose it.";
    private const string UnknownDialReason = "The mode dial position is not known yet - the camera decides until it reports one.";
    private const string UnverifiedPictureReason = "The camera takes this in Picture and Scene modes, but whether the shot uses it has not been checked yet.";

    /// <summary>True for the dial positions where the camera runs the exposure itself: the Picture modes, SCN, and an
    /// unknown position (treated the same way, see the class remarks).</summary>
    public static bool IsAutomaticPosition(ModeDial dial) =>
        dial is ModeDial.Unknown or ModeDial.AutoPicture or ModeDial.Portrait or ModeDial.Landscape or ModeDial.Macro
            or ModeDial.MovingObject or ModeDial.NightScenePortrait or ModeDial.FlashOff or ModeDial.Scene;

    public static ParameterRules For(BodyState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var dial = state.Dial;
        var rules = IsAutomaticPosition(dial) ? Automatic(dial) : Exposure(dial);
        return ApplyLens(rules, state);
    }

    public static ParameterRules For(CameraStatus status) => For(BodyState.From(status));

    private static ParameterRules Automatic(ModeDial dial)
    {
        var decides = new ParameterRule(Availability.CameraDecides, dial == ModeDial.Unknown ? UnknownDialReason : PictureReason);
        var unverified = new ParameterRule(Availability.Unverified, dial == ModeDial.Unknown ? UnknownDialReason : UnverifiedPictureReason);
        var flash = dial == ModeDial.FlashOff
            ? new ParameterRule(Availability.NotInThisMode, "Flash OFF: the built-in flash never fires in this mode.")
            : ParameterRule.Settable;

        return new ParameterRules(
            ShutterSpeed: decides,
            Aperture: decides,
            BulbDuration: new ParameterRule(Availability.NotInThisMode, "Bulb needs the mode dial on B."),
            Iso: unverified,
            ExposureCompensation: unverified,
            AeLock: unverified,
            AutoFocusMode: decides,
            AfPoint: decides,
            DriveMode: ParameterRule.Settable,
            ImageTone: decides,
            WhiteBalance: unverified,
            // Field run 30 Nov 2026 (EXIF and MakerNotes, one frame each): in Auto Picture the camera shot with the metering
            // and the colour space written over USB. Not seen in the other Picture and Scene positions.
            AeMetering: dial == ModeDial.AutoPicture ? ParameterRule.Settable : unverified,
            ColorSpace: dial == ModeDial.AutoPicture ? ParameterRule.Settable : unverified,
            FlashMode: flash,
            FileFormat: ParameterRule.Settable,
            // 2 Dec 2026 (Diagnostics menu 17, real body in Portrait): written and read back; the Picture and Scene positions are not tested.
            JpegQuality: ParameterRule.Settable,
            JpegResolution: ParameterRule.Settable,
            DustRemoval: ParameterRule.Settable);
    }

    private static ParameterRules Exposure(ModeDial dial)
    {
        var auto = new ParameterRule(Availability.CameraDecides, $"Auto in {Name(dial)}.");
        var notInMode = new ParameterRule(Availability.NotInThisMode, $"Not available in {Name(dial)}.");
        var bulb = dial == ModeDial.Bulb;

        return new ParameterRules(
            ShutterSpeed: dial is ModeDial.ShutterPriority or ModeDial.Manual
                ? ParameterRule.Settable
                : bulb ? new ParameterRule(Availability.NotInThisMode, "Bulb: the shutter stays open for the Bulb duration.") : auto,
            Aperture: dial is ModeDial.AperturePriority or ModeDial.Manual or ModeDial.Bulb ? ParameterRule.Settable : auto,
            BulbDuration: bulb ? ParameterRule.Settable : new ParameterRule(Availability.NotInThisMode, "Bulb needs the mode dial on B."),
            // Field check F-6 (1 Dec 2026, one body, fw 1.01.00.05): in Sv, where the manual sets ISO with the e-dial, the USB
            // write is taken too - 400 and 1600 read back and were in the frames' EXIF.
            Iso: ParameterRule.Settable,
            ExposureCompensation: dial is ModeDial.Manual or ModeDial.Bulb
                ? new ParameterRule(Availability.NotInThisMode, $"EV compensation is not available in {Name(dial)} (manual p.100).")
                : ParameterRule.Settable,
            AeLock: bulb ? new ParameterRule(Availability.NotInThisMode, "AE lock is not available in Bulb (manual p.101).") : ParameterRule.Settable,
            AutoFocusMode: ParameterRule.Settable,
            AfPoint: ParameterRule.Settable,
            DriveMode: ParameterRule.Settable,
            // 2 Dec 2026 (Diagnostics menus 21 and 22, real body): the status keeps the tone that is written and the picture ignores it (all six tones,
            // in M and in P). The field shows the camera's tone and is not offered for writing.
            ImageTone: new ParameterRule(Availability.CameraDecides, ToneIgnoredReason),
            WhiteBalance: ParameterRule.Settable,
            AeMetering: ParameterRule.Settable,
            ColorSpace: ParameterRule.Settable,
            FlashMode: ParameterRule.Settable,
            FileFormat: ParameterRule.Settable,
            JpegQuality: ParameterRule.Settable,
            JpegResolution: ParameterRule.Settable,
            DustRemoval: bulb ? new ParameterRule(Availability.NotInThisMode, "The manual warns against dust removal in Bulb.") : ParameterRule.Settable);
    }

    /// <summary>A lens with its aperture ring off A: the body cannot set the aperture and runs as Av in every dial position
    /// but M and B (user manual p.230), so the shutter is the camera's too outside M/B. ⚠ Hardware-unverified: that such a
    /// lens reports 0/0 aperture limits in the status (field check F-7).</summary>
    private static ParameterRules ApplyLens(ParameterRules rules, BodyState state)
    {
        if (state.LensReportsApertureRange != false)
        {
            return rules;
        }

        const string ring = "The lens reports no aperture range - set its aperture ring to A, or set the aperture on the lens.";
        var lensRule = new ParameterRule(Availability.NotWithThisLens, ring);
        return rules with
        {
            Aperture = lensRule,
            ShutterSpeed = state.Dial is ModeDial.Manual or ModeDial.Bulb || !rules.ShutterSpeed.IsSettable
                ? rules.ShutterSpeed
                : new ParameterRule(Availability.CameraDecides, "With the aperture ring off A the camera runs as Av and picks the shutter speed (manual p.230).")
        };
    }

    /// <summary>The dial position as the UI and messages name it.</summary>
    public static string DialName(ModeDial dial) => dial switch
    {
        ModeDial.Unknown => "an unknown position",
        ModeDial.AutoPicture => "Auto Picture",
        ModeDial.NightScenePortrait => "Night Scene Portrait",
        ModeDial.MovingObject => "Moving Object",
        ModeDial.FlashOff => "Flash OFF",
        ModeDial.Scene => "SCN (Scene)",
        _ => Name(dial)
    };

    /// <summary>The exposure mode of an exposure position of the dial (P, Sv, Tv, Av, M, B); null for Picture/Scene/unknown.</summary>
    public static ExposureMode? ExposureModeOf(ModeDial dial) => dial switch
    {
        ModeDial.Program => ExposureMode.Program,
        ModeDial.SensitivityPriority => ExposureMode.SensitivityPriority,
        ModeDial.ShutterPriority => ExposureMode.ShutterPriority,
        ModeDial.AperturePriority => ExposureMode.AperturePriority,
        ModeDial.Manual => ExposureMode.Manual,
        ModeDial.Bulb => ExposureMode.Bulb,
        _ => null
    };

    /// <summary>The dial position an <see cref="ExposureMode"/> needs (one to one).</summary>
    public static ModeDial DialFor(ExposureMode mode) => mode switch
    {
        ExposureMode.Program => ModeDial.Program,
        ExposureMode.SensitivityPriority => ModeDial.SensitivityPriority,
        ExposureMode.ShutterPriority => ModeDial.ShutterPriority,
        ExposureMode.AperturePriority => ModeDial.AperturePriority,
        ExposureMode.Manual => ModeDial.Manual,
        ExposureMode.Bulb => ModeDial.Bulb,
        _ => ModeDial.Unknown
    };

    private static string Name(ModeDial dial) => dial switch
    {
        ModeDial.Program => "P (Program)",
        ModeDial.SensitivityPriority => "Sv (Sensitivity Priority)",
        ModeDial.ShutterPriority => "Tv (Shutter Priority)",
        ModeDial.AperturePriority => "Av (Aperture Priority)",
        ModeDial.Manual => "M (Manual)",
        ModeDial.Bulb => "B (Bulb)",
        _ => dial.ToString()
    };
}
