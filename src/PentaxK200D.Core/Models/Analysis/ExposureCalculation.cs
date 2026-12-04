namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// APEX-based exposure values derived from EXIF aperture and shutter speed only.
/// <para>
/// <b>What these are not:</b> they say nothing about scene luminance, about the meter's reading, or about
/// what the photographer saw. JPEG pixel brightness is deliberately not used to reconstruct any of these -
/// in-camera processing (tone curve, contrast, JPEG level shifts) destroys the relationship.
/// </para>
/// <para>
/// Convention: <see cref="ExposureValue"/> is the aperture/shutter EV, i.e. <c>Av + Tv</c> with
/// <c>Av = log2(N²)</c> and <c>Tv = log2(1/t)</c>. <see cref="ExposureValueAtIso100"/> is the same quantity
/// normalised to ISO 100 (<c>Ev - log2(ISO/100)</c>), which is the "EV100" convention used by light meters.
/// Neither is a claim about the scene.
/// </para>
/// </summary>
public sealed record ExposureCalculation
{
    /// <summary>APEX aperture value, <c>Av = log2(N²) = 2·log2(N)</c>.</summary>
    public required double ApertureValue { get; init; }

    /// <summary>APEX time value, <c>Tv = log2(1/t) = -log2(t)</c>, t in seconds.</summary>
    public required double TimeValue { get; init; }

    /// <summary><c>Ev = Av + Tv</c>. Dimensionless, log2 scale.</summary>
    public required double ExposureValue { get; init; }

    /// <summary><c>Ev100 = Ev - log2(ISO/100)</c>, or null when ISO is unknown. Never fabricated from
    /// image brightness.</summary>
    public double? ExposureValueAtIso100 { get; init; }

    /// <summary>The ISO actually used for the normalisation above, or null.</summary>
    public int? Iso { get; init; }

    public required double Aperture { get; init; }

    public required double ShutterSeconds { get; init; }
}

/// <summary>
/// The APEX arithmetic, isolated so it can be unit-tested without touching a file. All formulas are the
/// standard definitions from the EXIF/APEX specifications; no empirical fudge factors.
/// </summary>
public static class ExposureValueMath
{
    /// <summary><c>Av = log2(N²)</c>. Requires a positive, finite f-number.</summary>
    public static double ApertureValue(double fNumber) => 2.0 * Math.Log2(fNumber);

    /// <summary><c>Tv = log2(1/t)</c>. Requires a positive, finite exposure time in seconds.</summary>
    public static double TimeValue(double exposureSeconds) => -Math.Log2(exposureSeconds);

    /// <summary><c>Ev = Av + Tv</c>. Callers must not pass values that are merely "unknown".</summary>
    public static double ExposureValue(double fNumber, double exposureSeconds) =>
        ApertureValue(fNumber) + TimeValue(exposureSeconds);

    /// <summary>
    /// <c>Ev100 = Ev - log2(ISO/100)</c>. Returns null for a non-positive ISO: an ISO of 0 is not a
    /// normalisation, it is a missing value wearing a number's clothes.
    /// </summary>
    public static double? NormalizeToIso(double exposureValue, int? iso) =>
        iso is > 0 ? exposureValue - Math.Log2(iso.Value / 100.0) : null;

    /// <summary>
    /// Builds a calculation from whatever EXIF supplied. Returns null when either aperture or shutter is
    /// unknown/out of range - the app then reports "exposure value: unknown" rather than a number.
    /// ISO is optional; without it, only <see cref="ExposureCalculation.ExposureValue"/> is filled.
    /// </summary>
    public static ExposureCalculation? TryCreate(double? fNumber, double? exposureSeconds, int? iso)
    {
        if (fNumber is not { } n || !double.IsFinite(n) || n <= 0)
        {
            return null;
        }

        if (exposureSeconds is not { } t || !double.IsFinite(t) || t <= 0)
        {
            return null;
        }

        var ev = ExposureValue(n, t);
        if (!double.IsFinite(ev))
        {
            return null;
        }

        return new ExposureCalculation
        {
            ApertureValue = ApertureValue(n),
            TimeValue = TimeValue(t),
            ExposureValue = ev,
            ExposureValueAtIso100 = NormalizeToIso(ev, iso),
            Iso = iso is > 0 ? iso : null,
            Aperture = n,
            ShutterSeconds = t
        };
    }
}
