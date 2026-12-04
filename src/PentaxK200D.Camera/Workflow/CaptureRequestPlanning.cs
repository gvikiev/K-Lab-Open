using System.Globalization;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Workflow;

/// <summary>A value the photographer set that will not be sent, and why (the rule's reason).</summary>
public sealed record SkippedSetting(string Field, string Value, ParameterRule Rule)
{
    public string Describe() => $"{Field} {Value}: {Rule.Reason}";
}

/// <summary>The exposure values typed into the next-shot console (blank = not set).</summary>
public sealed record ExposureInputs(
    string? ShutterSpeed = null,
    string? Aperture = null,
    string? Iso = null,
    string? ExposureCompensation = null,
    TimeSpan? BulbDuration = null);

/// <summary>What travels with one shot after the availability check. <see cref="Error"/> set = the shot must not be taken
/// (a sequence step that cannot apply in the dial's mode, a Bulb shot without a duration).</summary>
public sealed record ShotOverrides(
    string? ShutterSpeed,
    string? Aperture,
    string? Iso,
    TimeSpan? BulbDuration,
    IReadOnlyList<SkippedSetting> Skipped,
    string? Error = null);

/// <summary>
/// Capture-process redesign, stage C: the exposure part of a <see cref="CaptureRequest"/>, decided by the
/// <see cref="ParameterAvailability"/> rules for the camera's own state - not by the exposure mode picked in the UI. A value
/// the dial's mode would ignore is not sent and is reported in <see cref="ShotOverrides.Skipped"/>. A sequence step that
/// cannot apply is an error, never a silent skip: a shutter bracket with the dial on Av would otherwise take every frame
/// at the same speed.
/// </summary>
public static class CaptureOverridesBuilder
{
    public static ShotOverrides Build(ExposureInputs inputs, ShotStep? step, ParameterRules rules, ModeDial dial)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(rules);
        var skipped = new List<SkippedSetting>();

        // Bulb: the duration is the exposure; nothing else about the shutter applies.
        TimeSpan? bulb = null;
        if (rules.BulbDuration.IsSettable)
        {
            bulb = step?.BulbDuration ?? inputs.BulbDuration;
            if (bulb is null)
            {
                return Fail("Bulb needs a duration - type one in Bulb time.");
            }
        }
        else if (step?.BulbDuration is not null)
        {
            return Fail($"This Bulb-ladder step needs the mode dial on B - the camera reports {ParameterAvailability.DialName(dial)}.");
        }

        var shutter = Pick("Shutter", step?.ShutterSpeed, inputs.ShutterSpeed, rules.ShutterSpeed, skipped, out var shutterError,
            $"This shutter-bracket step needs the mode dial on Tv or M - the camera reports {ParameterAvailability.DialName(dial)}.");
        if (shutterError is not null)
        {
            return Fail(shutterError);
        }

        var aperture = Pick("Aperture", null, inputs.Aperture, rules.Aperture, skipped, out _, null);

        var iso = Pick("ISO", step?.Iso, inputs.Iso, rules.Iso, skipped, out var isoError,
            $"This ISO-bracket step cannot be set with the dial on {ParameterAvailability.DialName(dial)}: {rules.Iso.Reason}");
        if (isoError is not null)
        {
            return Fail(isoError);
        }

        return new ShotOverrides(shutter, aperture, iso, bulb, skipped);

        ShotOverrides Fail(string error) => new(null, null, null, null, [], error);
    }

    /// <summary>The step's value wins over the field's. Settable: send it. Not settable: a step value is an error, a field
    /// value is skipped and reported.</summary>
    private static string? Pick(string field, string? stepValue, string? inputValue, ParameterRule rule, List<SkippedSetting> skipped,
        out string? error, string? stepError)
    {
        error = null;
        var step = Trimmed(stepValue);
        var value = step ?? Trimmed(inputValue);
        if (value is null)
        {
            return null;
        }

        if (rule.IsSettable)
        {
            return value;
        }

        if (step is not null && stepError is not null)
        {
            error = stepError;
            return null;
        }

        skipped.Add(new SkippedSetting(field, value, rule));
        return null;
    }

    internal static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>The Apply panel's picks. Null = nothing picked (the write-only "(unchanged)" sentinel).</summary>
public sealed record ApplySelections(
    JpegImageTone JpegImageTone,
    AutoFocusMode AutoFocusMode,
    DriveMode DriveMode,
    ExposureInputs Exposure,
    WhiteBalanceMode? WhiteBalance = null,
    AeMetering? AeMetering = null,
    FlashMode? FlashMode = null,
    ColorSpace? ColorSpace = null);

/// <summary>What the camera last reported for the values Apply dirty-compares. Null = not known (no status yet).</summary>
public sealed record ApplyBaseline(
    JpegImageTone? JpegImageTone = null,
    AutoFocusMode? AutoFocusMode = null,
    DriveMode? DriveMode = null,
    double? ExposureCompensationEv = null,
    WhiteBalanceMode? WhiteBalance = null,
    AeMetering? AeMetering = null,
    FlashMode? FlashMode = null,
    ColorSpace? ColorSpace = null)
{
    public static ApplyBaseline From(CameraStatus status)
    {
        ArgumentNullException.ThrowIfNull(status);
        return status.IsConnected
            ? new ApplyBaseline(status.JpegImageToneValue, status.AutoFocusModeValue, status.DriveModeValue, status.ExposureCompensationEv,
                status.WhiteBalanceValue, status.AeMeteringValue, status.FlashModeValue, status.ColorSpaceValue)
            : new ApplyBaseline();
    }
}

/// <summary>The update Apply sends, plus the picks it leaves out and why.</summary>
public sealed record ApplyPlan(CameraSettingsUpdate Update, IReadOnlyList<SkippedSetting> Skipped)
{
    public bool HasChanges => !Update.IsEmpty;

    /// <summary>What is worth telling the photographer after Apply. Tv, Av and EV are left out: where the dial does not
    /// let the app set one, its tile says so and cannot be edited, so a value left over from another mode (1/8 typed
    /// in M, then the dial on Av) would be reported on every Apply with no way to clear it there (field run 30 Nov 2026).</summary>
    public IReadOnlyList<SkippedSetting> SkippedToReport =>
        [.. Skipped.Where(s => s.Field is not ("Shutter" or "Aperture" or "EV"))];
}

/// <summary>
/// Capture-process redesign, stage C: what "Apply to camera" sends, decided by the camera's state.
/// <list type="bullet">
/// <item>The exposure mode is never sent: the K200D keeps the dial position whatever `[18 01]` says (field run 21 Nov 2026,
/// TRACE; pkTriggerCord: "set the mode dial to ... or USER"). Until field check F-2 shows otherwise, the dial decides.</item>
/// <item>Tone, AF mode and drive go only when they differ from what the camera reports (or nothing is known yet).</item>
/// <item>EV goes only when it differs from the camera's own value - the status carries it (0x3C), so there is no need to
/// remember what was sent. Values within 0.05 EV count as equal.</item>
/// <item>Anything the dial's mode does not let the app set is left out and listed in <see cref="ApplyPlan.Skipped"/>.</item>
/// </list>
/// </summary>
public static class ApplyPlanBuilder
{
    public static ApplyPlan Build(ApplySelections selections, ApplyBaseline baseline, ParameterRules rules)
    {
        ArgumentNullException.ThrowIfNull(selections);
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(rules);
        var skipped = new List<SkippedSetting>();
        var exposure = selections.Exposure;

        var update = new CameraSettingsUpdate
        {
            JpegImageTone = Dirty("Picture tone", selections.JpegImageTone, baseline.JpegImageTone, rules.ImageTone, skipped),
            AutoFocusMode = Dirty("AF mode", selections.AutoFocusMode, baseline.AutoFocusMode, rules.AutoFocusMode, skipped),
            DriveMode = Dirty("Drive", selections.DriveMode, baseline.DriveMode, rules.DriveMode, skipped),
            ShutterSpeed = Value("Shutter", exposure.ShutterSpeed, rules.ShutterSpeed, skipped),
            Aperture = Value("Aperture", exposure.Aperture, rules.Aperture, skipped),
            Iso = Value("ISO", exposure.Iso, rules.Iso, skipped),
            ExposureCompensation = Ev(exposure.ExposureCompensation, baseline.ExposureCompensationEv, rules.ExposureCompensation, skipped),
            WhiteBalance = Picked("White balance", selections.WhiteBalance, baseline.WhiteBalance, rules.WhiteBalance, skipped),
            AeMetering = Picked("Metering", selections.AeMetering, baseline.AeMetering, rules.AeMetering, skipped),
            FlashMode = Picked("Flash", selections.FlashMode, baseline.FlashMode, rules.FlashMode, skipped),
            ColorSpace = Picked("Color space", selections.ColorSpace, baseline.ColorSpace, rules.ColorSpace, skipped)
        };

        return new ApplyPlan(update, skipped);
    }

    private static T? Dirty<T>(string field, T selected, T? camera, ParameterRule rule, List<SkippedSetting> skipped) where T : struct
    {
        if (camera is { } current && EqualityComparer<T>.Default.Equals(current, selected))
        {
            return null;
        }

        if (rule.IsSettable)
        {
            return selected;
        }

        // Unknown baseline and not settable: nothing to say - the camera decides and the pick is just the UI default.
        if (camera is not null)
        {
            skipped.Add(new SkippedSetting(field, selected.ToString()!, rule));
        }

        return null;
    }

    private static string? Value(string field, string? value, ParameterRule rule, List<SkippedSetting> skipped)
    {
        var text = CaptureOverridesBuilder.Trimmed(value);
        if (text is null)
        {
            return null;
        }

        if (rule.IsSettable)
        {
            return text;
        }

        skipped.Add(new SkippedSetting(field, text, rule));
        return null;
    }

    private static string? Ev(string? value, double? camera, ParameterRule rule, List<SkippedSetting> skipped)
    {
        var text = CaptureOverridesBuilder.Trimmed(value);
        if (text is null)
        {
            return null;
        }

        if (camera is { } current
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var typed)
            && Math.Abs(typed - current) < 0.05)
        {
            return null;
        }

        return Value("EV", text, rule, skipped);
    }

    /// <summary>White balance, metering, flash, colour space: "(unchanged)" sends nothing, and - since the camera reports them
    /// (field-findings block 2) - neither does a pick equal to what it holds.</summary>
    private static T? Picked<T>(string field, T? value, T? camera, ParameterRule rule, List<SkippedSetting> skipped) where T : struct
    {
        if (value is not { } picked || (camera is { } current && EqualityComparer<T>.Default.Equals(current, picked)))
        {
            return null;
        }

        if (rule.IsSettable)
        {
            return picked;
        }

        skipped.Add(new SkippedSetting(field, picked.ToString()!, rule));
        return null;
    }
}

/// <summary>
/// Capture-process redesign, stage C: whether a sequence's bracket or ladder can run with the dial where the camera says it
/// is (replaces the check against the UI-picked mode in CaptureViewModel.Sequence). Null = it can.
/// </summary>
public static class SequencePlanRules
{
    public static string? Check(bool hasShutterBracket, bool hasIsoBracket, bool hasBulbLadder, ParameterRules rules, ModeDial dial)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var where = ParameterAvailability.DialName(dial);
        if (hasShutterBracket && !rules.ShutterSpeed.IsSettable)
        {
            return $"A shutter bracket needs the mode dial on Tv or M - the camera reports {where}.";
        }

        if (hasIsoBracket && !rules.Iso.IsSettable)
        {
            return $"An ISO bracket cannot run with the dial on {where}: {rules.Iso.Reason}";
        }

        if (hasBulbLadder && !rules.BulbDuration.IsSettable)
        {
            return $"A Bulb ladder needs the mode dial on B - the camera reports {where}.";
        }

        return null;
    }
}

/// <summary>A preset fitted to the camera's state: the values that can be set now, the ones left out, and a note when the
/// preset was made for another dial position.</summary>
public sealed record PresetFit(
    ExposureInputs Exposure,
    string? BulbDuration,
    JpegImageTone? JpegImageTone,
    AutoFocusMode? AutoFocusMode,
    DriveMode? DriveMode,
    WhiteBalanceMode? WhiteBalance,
    AeMetering? AeMetering,
    FlashMode? FlashMode,
    ColorSpace? ColorSpace,
    IReadOnlyList<SkippedSetting> Skipped,
    string? DialNote);

/// <summary>
/// Capture-process redesign, stage C: loading a preset no longer changes the exposure mode (the body would ignore it); the
/// preset's mode becomes a requirement. Its values are filled where the dial's mode lets the app set them, the rest are
/// listed. Write-only settings and tone/AF/drive are kept as picks only when settable now. The preset file format is unchanged.
/// </summary>
public static class PresetFitter
{
    public static PresetFit Fit(ShootingPreset preset, ParameterRules rules, ModeDial dial)
    {
        ArgumentNullException.ThrowIfNull(preset);
        ArgumentNullException.ThrowIfNull(rules);
        var skipped = new List<SkippedSetting>();

        string? note = null;
        if (preset.ExposureMode is { } mode && ParameterAvailability.DialFor(mode) is var wanted && wanted != dial)
        {
            note = $"Preset '{preset.Name}' was made for {ParameterAvailability.DialName(wanted)} - the dial is on "
                   + $"{ParameterAvailability.DialName(dial)}. Turn the mode dial to {ParameterAvailability.DialName(wanted)} and load it again "
                   + "for its exposure values.";
        }

        var exposure = new ExposureInputs(
            ShutterSpeed: Keep("Shutter", preset.ShutterSpeed, rules.ShutterSpeed, skipped),
            Aperture: Keep("Aperture", preset.Aperture, rules.Aperture, skipped),
            Iso: Keep("ISO", preset.Iso, rules.Iso, skipped),
            ExposureCompensation: Keep("EV", preset.ExposureCompensation, rules.ExposureCompensation, skipped));

        return new PresetFit(
            exposure,
            Keep("Bulb time", preset.BulbDuration, rules.BulbDuration, skipped),
            KeepPick("Picture tone", preset.JpegImageTone, rules.ImageTone, skipped),
            KeepPick("AF mode", preset.AutoFocusMode, rules.AutoFocusMode, skipped),
            KeepPick("Drive", preset.DriveMode, rules.DriveMode, skipped),
            KeepPick("White balance", preset.WhiteBalance, rules.WhiteBalance, skipped),
            KeepPick("Metering", preset.AeMetering, rules.AeMetering, skipped),
            KeepPick("Flash", preset.FlashMode, rules.FlashMode, skipped),
            KeepPick("Color space", preset.ColorSpace, rules.ColorSpace, skipped),
            skipped,
            note);
    }

    private static string? Keep(string field, string? value, ParameterRule rule, List<SkippedSetting> skipped)
    {
        var text = CaptureOverridesBuilder.Trimmed(value);
        if (text is null || rule.IsSettable)
        {
            return text;
        }

        skipped.Add(new SkippedSetting(field, text, rule));
        return null;
    }

    private static T? KeepPick<T>(string field, T? value, ParameterRule rule, List<SkippedSetting> skipped) where T : struct
    {
        if (value is not { } picked || rule.IsSettable)
        {
            return value;
        }

        skipped.Add(new SkippedSetting(field, picked.ToString()!, rule));
        return null;
    }
}
