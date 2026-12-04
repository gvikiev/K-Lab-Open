using System.Globalization;
using PentaxK200D.Camera.Services;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Models.Analysis;

namespace PentaxK200D.Camera.Workflow;

/// <summary>Which next-shot field an <see cref="ExposureAdvice"/> fills.</summary>
public enum ExposureAdviceField
{
    /// <summary>Nothing to fill (text only - e.g. a mode where the app cannot set exposure).</summary>
    None,
    ShutterSpeed,
    ExposureCompensation,
    BulbDuration
}

/// <summary>A concrete next-shot change: the field, its new value, and a one-line description.</summary>
public sealed record ExposureAdvice(ExposureAdviceField Field, string? Value, string Text);

/// <summary>
/// Analysis 1.4 (no Live View): turns the analysis' suggested EV shift into the setting the photographer would change
/// on this body, in this exposure mode - the shutter speed in M, the Bulb time in B, exposure compensation where the
/// camera meters (P, Sv, Tv, Av). Pure and WPF-free so it is tested; the view model only fills the field it names, and
/// nothing reaches the camera until the next shot or Apply, like any typed value.
/// <para>
/// The base is what produced the analysed frame (its EXIF), not whatever the fields hold now: the shift describes that
/// frame. ISO is offered as text only, because raising it trades noise for the shift and is the photographer's call.
/// </para>
/// </summary>
public static class ExposureAdvisor
{
    /// <summary>The K200D's exposure-compensation range (EV).</summary>
    public const double MaxCompensation = 2.0;

    /// <summary>The K200D's highest ISO.</summary>
    private const int MaxIso = 1600;

    /// <param name="mode">The exposure mode the camera reports (<c>CameraStatus.ExposureModeValue</c>), never a UI pick.
    /// Null for the Picture/Scene positions of the mode dial (and before the first status): there the camera sets the
    /// exposure itself, so the advice is text only (capture-process redesign, stage E).</param>
    /// <param name="dial">The mode dial position, used only to name it in the text-only advice.</param>
    public static ExposureAdvice? Advise(
        double shiftEv,
        ExposureMode? mode,
        double? shotShutterSeconds,
        double? shotExposureBiasEv,
        int? shotIso,
        double? stopsSlowerThanHandheldRule = null,
        ModeDial dial = ModeDial.Unknown)
    {
        if (Math.Abs(shiftEv) < 0.15)
        {
            return null;
        }

        var shiftText = FormatEv(shiftEv);
        var isoHint = IsoHint(shotIso, shiftEv);
        if (mode is not { } exposureMode)
        {
            var where = dial == ModeDial.Unknown
                ? "the camera has not reported an exposure mode the app can work with"
                : $"in {ParameterAvailability.DialName(dial)} the camera sets the exposure itself";
            return new ExposureAdvice(ExposureAdviceField.None, null,
                $"{shiftText} - {where}; turn the mode dial to P, Tv, Av or M to correct it{isoHint}");
        }

        var rules = ExposureModeRules.For(exposureMode);

        if (mode == ExposureMode.Bulb && rules.CanSetBulbDuration)
        {
            // Audit N-08 (2.1): the base is the analysed frame's own Bulb time - a typed Bulb time has nothing to do with a
            // frame shot at 1/60 s before switching to B.
            if (shotShutterSeconds is not { } bulbSeconds || bulbSeconds < 1)
            {
                return new ExposureAdvice(ExposureAdviceField.None, null,
                    $"{shiftText} - the analysed frame was not a Bulb exposure, so no Bulb time is derived from it{isoHint}");
            }

            var target = bulbSeconds * Math.Pow(2, shiftEv);
            var seconds = Math.Clamp(target, 1, BulbDurationParser.MaxDuration.TotalSeconds);
            var value = FormatBulb(seconds);
            var limit = Math.Abs(Math.Log2(seconds / target)) > 0.2 ? " (limited to the 1 s - 60 min Bulb range)" : string.Empty;
            return new ExposureAdvice(ExposureAdviceField.BulbDuration, value, $"{shiftText}: Bulb {value}{limit}{isoHint}");
        }

        if (mode == ExposureMode.Manual && rules.CanSetShutterSpeed && shotShutterSeconds is { } shutter and > 0)
        {
            var target = shutter * Math.Pow(2, shiftEv);
            var value = ShutterBracketing.Nearest(target);
            ShutterBracketing.TryParseSeconds(value, out var valueSeconds);
            // Audit N-08: say when the body's speed range cut the step short, and when the longer shutter passes the
            // hand-held limit the analysis itself reports - then a tripod or the ISO alternative is the better change.
            var limit = valueSeconds > 0 && Math.Abs(Math.Log2(valueSeconds / target)) > 0.2 ? " (limited to the body's 1/4000 - 30 s range)" : string.Empty;
            var handheld = string.Empty;
            if (shiftEv > 0 && stopsSlowerThanHandheldRule is { } stops && valueSeconds > 0)
            {
                var after = stops + Math.Log2(valueSeconds / shutter);
                if (after >= 1)
                {
                    // Field run 1 Dec 2026: at ISO 1600 there is no higher ISO to offer.
                    var otherwise = shotIso >= MaxIso ? string.Empty : ", or raise ISO instead";
                    handheld = $" - {after.ToString("0.#", CultureInfo.InvariantCulture)} stops slower than the hand-held limit: use a tripod{otherwise}";
                }
            }

            return new ExposureAdvice(ExposureAdviceField.ShutterSpeed, value, $"{shiftText}: shutter {value}{limit}{handheld}{isoHint}");
        }

        if (rules.CanSetExposureCompensation)
        {
            var target = Math.Round(((shotExposureBiasEv ?? 0) + shiftEv) * 3) / 3;
            var clamped = Math.Clamp(target, -MaxCompensation, MaxCompensation);
            var value = FormatCompensation(clamped);
            var note = Math.Abs(clamped - target) > 0.01 ? " (the body's limit; the rest needs ISO or M)" : string.Empty;
            return new ExposureAdvice(ExposureAdviceField.ExposureCompensation, value, $"{shiftText}: exposure compensation {value} EV{note}{isoHint}");
        }

        return new ExposureAdvice(ExposureAdviceField.None, null, $"{shiftText} - change exposure on the body (this mode takes no exposure value from the app){isoHint}");
    }

    /// <summary>ONNX plan v7 T3.6: a face at least this much darker than the whole frame reads as backlit.</summary>
    public const double BacklitFaceEv = -1.0;

    /// <summary>T3.6: how far below the frame's average the face is left after the correction (a backlit portrait still reads
    /// as backlit; the aim is a readable face, not a flat one).</summary>
    public const double BacklitFaceTargetEv = -0.5;

    /// <summary>
    /// ONNX plan v7 T3.6: the next-shot advice for a backlit face, from the second phase's face measurement. Null when there is
    /// no measured face at least <see cref="BacklitFaceEv"/> darker than the frame - then the whole-frame advice
    /// (<see cref="Advise"/>) stands. Deliberately relative: the face is compared with its own frame, never with a target skin
    /// brightness, so a dark skin tone is never "corrected" towards a light one. The shift brings the largest such face to
    /// within half a stop of the frame, never less than the whole-frame advice asks for, and never past the highlight headroom
    /// the first phase measured - beyond that the honest advice is light on the face (fill flash, reflector), not more exposure.
    /// It still fills only the field <see cref="Advise"/> names for the mode, and invents no shutter, aperture or ISO.
    /// </summary>
    public static ExposureAdvice? AdviseForFace(
        IReadOnlyList<FaceMeasurement> faces,
        double frameShiftEv,
        double? highlightHeadroomEv,
        ExposureMode? mode,
        double? shotShutterSeconds,
        double? shotExposureBiasEv,
        int? shotIso,
        double? stopsSlowerThanHandheldRule = null,
        ModeDial dial = ModeDial.Unknown)
    {
        ArgumentNullException.ThrowIfNull(faces);
        var face = faces.Where(f => f.FaceVsFrameEv is not null).MaxBy(f => f.Face.Width * f.Face.Height);
        if (face?.FaceVsFrameEv is not { } faceEv || faceEv > BacklitFaceEv)
        {
            return null;
        }

        var darker = string.Create(CultureInfo.InvariantCulture, $"{-faceEv:0.0} EV darker than the frame");
        var wanted = Math.Max(frameShiftEv, BacklitFaceTargetEv - faceEv);
        var limited = highlightHeadroomEv is { } headroom && wanted > headroom;
        var shift = limited ? Math.Max(0, highlightHeadroomEv!.Value) : wanted;
        if (shift < 0.15)
        {
            return new ExposureAdvice(ExposureAdviceField.None, null,
                $"The face is {darker} (backlit), and the highlights have no room for more exposure - light the face instead: the built-in flash or a reflector.");
        }

        var advice = Advise(shift, mode, shotShutterSeconds, shotExposureBiasEv, shotIso, stopsSlowerThanHandheldRule, dial);
        if (advice is null)
        {
            return null;
        }

        return advice with
        {
            Text = $"For the face ({darker}, backlit): {advice.Text}"
                   + (limited ? " - limited by the highlights; a fill flash or reflector lights the rest of the face." : string.Empty)
        };
    }

    /// <summary>"+2/3 EV", "-1 EV", "+1 1/3 EV".</summary>
    public static string FormatEv(double ev)
    {
        var thirds = (int)Math.Round(ev * 3);
        var sign = thirds < 0 ? "-" : "+";
        thirds = Math.Abs(thirds);
        var whole = thirds / 3;
        var rest = thirds % 3;
        var body = (whole, rest) switch
        {
            (0, 0) => "0",
            (0, _) => $"{rest}/3",
            (_, 0) => whole.ToString(CultureInfo.InvariantCulture),
            _ => $"{whole} {rest}/3"
        };
        return thirds == 0 ? "0 EV" : $"{sign}{body} EV";
    }

    /// <summary>The service's EV format: tenths with a sign ("+0.7", "-1.3", "0.0").</summary>
    public static string FormatCompensation(double ev)
    {
        var tenths = Math.Round(ev, 1);
        return tenths switch
        {
            > 0 => "+" + tenths.ToString("0.0", CultureInfo.InvariantCulture),
            < 0 => tenths.ToString("0.0", CultureInfo.InvariantCulture),
            _ => "0.0"
        };
    }

    private static string FormatBulb(double seconds)
    {
        var rounded = seconds < 10 ? Math.Round(seconds, 1) : Math.Round(seconds);
        return rounded >= 60
            ? $"{(int)(rounded / 60)}:{((int)rounded % 60).ToString("00", CultureInfo.InvariantCulture)}"
            : rounded.ToString("0.#", CultureInfo.InvariantCulture);
    }

    private static string IsoHint(int? iso, double shiftEv)
    {
        if (iso is not { } current || current <= 0)
        {
            return string.Empty;
        }

        var target = current * Math.Pow(2, shiftEv);
        if (target < 100 || target > MaxIso)
        {
            return string.Empty;
        }

        var steps = new[] { 100, 125, 160, 200, 250, 320, 400, 500, 640, 800, 1000, 1250, 1600 };
        var nearest = steps.MinBy(s => Math.Abs(Math.Log2(s / target)));
        return nearest == current ? string.Empty : $" - or ISO {current.ToString(CultureInfo.InvariantCulture)} -> {nearest.ToString(CultureInfo.InvariantCulture)}";
    }
}
