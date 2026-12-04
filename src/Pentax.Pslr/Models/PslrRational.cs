namespace Pentax.Pslr.Models;

/// <summary>A nominator/denominator pair as the camera reports many values (shutter speed, aperture, EV, zoom).</summary>
public readonly record struct PslrRational(int Nominator, int Denominator)
{
    public double? ToDouble() => Denominator != 0 ? (double)Nominator / Denominator : null;

    public override string ToString() => (Nominator, Denominator) switch
    {
        (0, 0) => "?",
        (_, 0 or 1) => Nominator.ToString(),
        _ => $"{Nominator}/{Denominator}"
    };
}
