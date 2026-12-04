using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Simulation;

/// <summary>
/// Photographic arithmetic of the simulated body: how the meter reads a scene, what each exposure mode then picks, and by how many
/// stops a region ends up over- or under-exposed. Pure functions, no state - the renderer and the service share them, and the tests
/// check them against hand-computed exposure triangles. Numbers (program line, metering weights, limits) are plausible, not measured
/// from a real K200D: they exist so that settings visibly change the picture, not to claim camera accuracy.
/// </summary>
internal static class ExposureModel
{
    public const double ShutterFastest = 1.0 / 4000;
    public const double ShutterSlowest = 30;

    /// <summary>The simulated lens: a fast 50 mm prime (f/1.7 ... f/22). Not reported by the status (the real service does not either).</summary>
    public const double ApertureWidest = 1.7;
    public const double ApertureNarrowest = 22;
    public const double FocalLengthMm = 50;
    public const int IsoMin = 100;
    public const int IsoMax = 1600;

    /// <summary>EV of a shutter/aperture pair: log2(N² / t). Independent of ISO.</summary>
    public static double EvOf(double shutter, double aperture) => Math.Log2(aperture * aperture / shutter);

    /// <summary>Share of the reading taken from the subject (the rest from the background): spot reads only the subject, centre-weighted
    /// mostly, multi-segment about half. This is what produces the classic back-light failure with a bright background.</summary>
    public static double SubjectWeight(AeMetering metering) => metering switch
    {
        AeMetering.Spot => 1.0,
        AeMetering.Center => 0.7,
        _ => 0.55
    };

    /// <summary>The EV100 the meter reads for a scene whose subject and background need the given EV100 for a mid-grey result.</summary>
    public static double Meter(AeMetering metering, double subjectEv100, double backgroundEv100)
    {
        var w = SubjectWeight(metering);
        return (w * subjectEv100) + ((1 - w) * backgroundEv100);
    }

    public readonly record struct Result(double Shutter, double Aperture, int Iso, bool ShutterClamped, bool ApertureClamped)
    {
        public double Ev => EvOf(Shutter, Aperture);
    }

    /// <summary>
    /// What the body uses for the next shot. <paramref name="userShutter"/> / <paramref name="userAperture"/> are what the user set
    /// (only honoured where the mode lets them), <paramref name="evCompensation"/> is in stops (+ = brighter), and
    /// <paramref name="meteredEv100"/> comes from <see cref="Meter"/> (or the AE-lock value).
    /// </summary>
    public static Result Resolve(ExposureMode mode, double userShutter, double userAperture, int userIso, double evCompensation, double meteredEv100)
    {
        var iso = Math.Clamp(userIso, IsoMin, IsoMax);
        // The EV the shutter/aperture pair must reach: brighter light or a higher ISO allows a bigger EV; compensation asks for less of it.
        var target = meteredEv100 + Math.Log2(iso / 100.0) - evCompensation;

        double t, n;
        switch (mode)
        {
            case ExposureMode.AperturePriority:
                n = userAperture;
                t = n * n / Math.Pow(2, target);
                break;
            case ExposureMode.ShutterPriority:
                t = userShutter;
                n = Math.Sqrt(t * Math.Pow(2, target));
                break;
            case ExposureMode.Manual or ExposureMode.Bulb:
                t = userShutter;
                n = userAperture;
                break;
            default:
                // Program (also Green, Sv): a program line that opens up in dim light and stops down in bright light.
                n = Math.Pow(2, Math.Clamp(0.9 + (0.22 * (target - 6)), Math.Log2(ApertureWidest), Math.Log2(8)));
                t = n * n / Math.Pow(2, target);
                break;
        }

        var tClamped = Math.Clamp(t, ShutterFastest, ShutterSlowest);
        var nClamped = Math.Clamp(n, ApertureWidest, ApertureNarrowest);
        return new Result(tClamped, nClamped, iso, Math.Abs(tClamped - t) > 1e-12, Math.Abs(nClamped - n) > 1e-12);
    }

    /// <summary>Stops by which a region needing <paramref name="regionEv100"/> for mid-grey is over-exposed (+) or under-exposed (-) with <paramref name="result"/>.</summary>
    public static double OverStops(double regionEv100, Result result) =>
        regionEv100 + Math.Log2(result.Iso / 100.0) - result.Ev;

    public static string FormatShutter(double seconds) =>
        seconds < 0.95 ? $"1/{Math.Max(1, (int)Math.Round(1 / seconds))}" : seconds.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);

    public static string FormatAperture(double fNumber) => fNumber.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
}
