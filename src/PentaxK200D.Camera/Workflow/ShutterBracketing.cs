using System.Globalization;
using PentaxK200D.Camera.Services;

namespace PentaxK200D.Camera.Workflow;

/// <summary>
/// 18 Nov 2026 UX audit 4.2 (bracketing by shutter speed): turns EV offsets ("-1, 0, +1") into shutter-speed strings for
/// the per-shot <c>CaptureRequest.ShutterSpeed</c> - the value already travels with every shot in Tv and M, so a bracket
/// needs no Apply and no extra camera session. Offsets are applied to the base speed and snapped to the nearest
/// K200D 1/3-stop speed (1/4000 .. 30 s). ⚠ Hardware-unverified: that the body takes each per-shot speed in a fast
/// sequence exactly as a single shot does.
/// </summary>
public static class ShutterBracketing
{
    public const int MaxSteps = 9;
    public const double MaxOffset = 3.0;

    /// <summary>The K200D's shutter speeds in 1/3-stop steps, fastest first, as the service's parser accepts them.</summary>
    public static IReadOnlyList<string> StandardSpeeds { get; } =
    [
        "1/4000", "1/3200", "1/2500", "1/2000", "1/1600", "1/1250", "1/1000", "1/800", "1/640", "1/500", "1/400",
        "1/320", "1/250", "1/200", "1/160", "1/125", "1/100", "1/80", "1/60", "1/50", "1/40", "1/30", "1/25", "1/20",
        "1/15", "1/13", "1/10", "1/8", "1/6", "1/5", "1/4", "0.3", "0.4", "0.5", "0.6", "0.8", "1", "1.3", "1.6", "2",
        "2.5", "3", "4", "5", "6", "8", "10", "13", "15", "20", "25", "30"
    ];

    /// <summary>"-1, 0, +1", "-2 0 2", "-0.7;0;+0.7": up to <see cref="MaxSteps"/> offsets in -3..+3 EV.</summary>
    public static bool TryParseOffsets(string? text, out IReadOnlyList<double> offsets, out string? error)
    {
        offsets = [];
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "No bracket offsets given.";
            return false;
        }

        var parts = text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > MaxSteps)
        {
            error = $"At most {MaxSteps} bracket steps.";
            return false;
        }

        var parsed = new List<double>();
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value) || Math.Abs(value) > MaxOffset)
            {
                error = $"Invalid bracket offset '{part}' (EV between -3 and +3).";
                return false;
            }

            parsed.Add(value);
        }

        offsets = parsed;
        return true;
    }

    /// <summary>Exposure time in seconds of a speed string ("1/250", "2", "0.7"), using the service's own parser.</summary>
    public static bool TryParseSeconds(string? shutter, out double seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(shutter)
            || !PentaxPslrCameraService.TryParseShutterSpeed(shutter.Trim().TrimEnd('s', '"'), out var nominator, out var denominator)
            || denominator == 0)
        {
            return false;
        }

        seconds = (double)nominator / denominator;
        return seconds > 0;
    }

    /// <summary>The speeds for <paramref name="offsets"/> around <paramref name="baseShutter"/> (+1 EV = twice the time),
    /// each snapped to the nearest standard speed. Null when the base speed cannot be read.</summary>
    public static IReadOnlyList<string>? Bracket(string? baseShutter, IReadOnlyList<double> offsets)
    {
        if (!TryParseSeconds(baseShutter, out var baseSeconds))
        {
            return null;
        }

        return offsets.Select(offset => Nearest(baseSeconds * Math.Pow(2, offset))).ToList();
    }

    /// <summary>The standard speed nearest to <paramref name="seconds"/> on a log scale.</summary>
    public static string Nearest(double seconds)
    {
        var target = Math.Log2(seconds);
        var best = StandardSpeeds[0];
        var bestDistance = double.MaxValue;
        foreach (var speed in StandardSpeeds)
        {
            TryParseSeconds(speed, out var candidate);
            var distance = Math.Abs(Math.Log2(candidate) - target);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = speed;
            }
        }

        return best;
    }
}

/// <summary>
/// FR v1.0 FR-AUT-03 (21 Nov 2026): an ISO bracket - "100, 400, 1600", one shot each, back to back per sequence set. ISO
/// travels with every shot (<c>CaptureRequest.Iso</c>) in every exposure mode, like the ISO field itself, so no Apply is
/// needed. The range is the K200D profile's (100-1600; the body's own 3200 expansion is not offered over USB here).
/// ⚠ Hardware-unverified: that the body takes a different ISO on every shot of a fast sequence.
/// </summary>
public static class IsoBracketing
{
    public const int MaxSteps = 9;
    public const int Minimum = 100;
    public const int Maximum = 1600;

    public static bool TryParse(string? text, out IReadOnlyList<string> values, out string? error)
    {
        values = [];
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "No ISO values given.";
            return false;
        }

        var parts = text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > MaxSteps)
        {
            error = $"At most {MaxSteps} ISO steps.";
            return false;
        }

        var parsed = new List<string>();
        foreach (var part in parts)
        {
            if (!int.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iso) || iso is < Minimum or > Maximum)
            {
                error = $"Invalid ISO '{part}' in the bracket (the K200D takes {Minimum}-{Maximum}).";
                return false;
            }

            parsed.Add(iso.ToString(CultureInfo.InvariantCulture));
        }

        values = parsed;
        return true;
    }
}

/// <summary>18 Nov 2026 UX audit 4.2 (Bulb ladder): a list of Bulb durations, one shot each, through the safe
/// <c>CaptureRequest.BulbDuration</c> path only.</summary>
public static class BulbLadder
{
    public const int MaxSteps = 12;

    /// <summary>"30, 60, 2:00": durations in seconds or M:SS, each by <see cref="BulbDurationParser"/> (0 .. 60:00].</summary>
    public static bool TryParse(string? text, out IReadOnlyList<TimeSpan> durations, out string? error)
    {
        durations = [];
        error = null;
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "No Bulb durations given.";
            return false;
        }

        var parts = text.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > MaxSteps)
        {
            error = $"At most {MaxSteps} Bulb durations.";
            return false;
        }

        var parsed = new List<TimeSpan>();
        foreach (var part in parts)
        {
            if (!BulbDurationParser.TryParse(part, out var duration))
            {
                error = $"Invalid Bulb duration '{part}' (seconds or M:SS, up to 60:00).";
                return false;
            }

            parsed.Add(duration);
        }

        durations = parsed;
        return true;
    }
}
