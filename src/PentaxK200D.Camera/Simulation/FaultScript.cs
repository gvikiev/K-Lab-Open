using System.Globalization;

namespace PentaxK200D.Camera.Simulation;

/// <summary>What a scripted fault does to one simulated camera operation.</summary>
public enum FaultKind
{
    /// <summary>The cable is "pulled" during the download: the operation fails like a lost link, the frame stays in the
    /// camera's buffer and the link stays down for <see cref="SimulationOptions.ReconnectAfter"/>.</summary>
    Disconnect,

    /// <summary>The camera never answers: the operation hangs until it is cancelled or <see cref="SimulationOptions.HangTimeout"/> passes.</summary>
    Timeout,

    /// <summary>The downloaded bytes are not a valid image (fails the signature check); the frame stays in the camera.</summary>
    Corrupt,

    /// <summary>Saving the file fails (disk full); the frame stays in the camera.</summary>
    DiskFull,

    /// <summary>The camera refuses the command ("rejected", S1 = 0x82) but the link is still there.</summary>
    Busy,

    /// <summary>2 Dec 2026 (TRACE 1 Dec): the autofocus half-press is refused (S1 = 0x82) after a couple of seconds of searching - "no focus", not
    /// "busy". The message carries the same marker the real service adds, so the app can say "the camera could not focus". Only a shot with
    /// autofocus before it can be refused this way; without autofocus the script entry acts like <see cref="Busy"/>.</summary>
    AutofocusRefused,

    /// <summary>Windows refuses the SCSI pass-through (error 5): the process is not elevated.</summary>
    Denied,

    /// <summary>Simulator 5.8 (field run 21 Nov 2026, TRACE): ScsiStatus 0x02 while waiting for the buffer after the press. The
    /// frame is already in the buffer and the camera answers again a second later, so - like the real service since stage D - the
    /// simulator reconnects once and downloads it: the shot succeeds, with the transport's wording in the log.</summary>
    TransientScsi,

    /// <summary>Simulator 5.8 (field run 21 Nov 2026): the cells go flat at the press - nothing is shot, and the body stays off
    /// USB ("No Pentax camera found") until the tester replaces the batteries in the control window.</summary>
    BatteryCutoff
}

/// <summary>
/// A small, deterministic script of faults for the simulated camera (<see cref="SimulatedCameraService"/>).
/// Grammar (case-insensitive, comma or semicolon separated): <c>kind@N</c> or <c>kind@N-M</c> where N is the 1-based number
/// of the call; kinds <c>disconnect timeout corrupt diskfull busy afrefused denied transientscsi batterycutoff</c> apply to <c>CaptureAsync</c> calls (test shots
/// count), <c>statusfail@N</c> to <c>GetStatusAsync</c> calls, <c>importfail@N</c> to <c>ImportPendingFramesAsync</c> calls;
/// <c>flaky=P</c> (0-1) adds a seeded random chance of a lost link to every status and capture call.
/// Example: <c>disconnect@3,corrupt@5-6,statusfail@10,flaky=0.02</c>.
/// </summary>
public sealed class FaultScript
{
    public static FaultScript None { get; } = new([], [], [], 0);

    private readonly (FaultKind Kind, int From, int To)[] _captureRules;
    private readonly (int From, int To)[] _statusRules;
    private readonly (int From, int To)[] _importRules;

    private FaultScript((FaultKind, int, int)[] captureRules, (int, int)[] statusRules, (int, int)[] importRules, double flaky)
    {
        _captureRules = captureRules;
        _statusRules = statusRules;
        _importRules = importRules;
        FlakyProbability = flaky;
    }

    /// <summary>Chance (0-1) that any status or capture call loses the link, drawn from the simulator's seeded generator.</summary>
    public double FlakyProbability { get; }

    public bool IsEmpty => _captureRules.Length == 0 && _statusRules.Length == 0 && _importRules.Length == 0 && FlakyProbability <= 0;

    /// <summary>The fault scripted for the <paramref name="captureNumber"/>th capture call, or null. The first matching rule wins.</summary>
    public FaultKind? ForCapture(int captureNumber)
    {
        foreach (var (kind, from, to) in _captureRules)
        {
            if (captureNumber >= from && captureNumber <= to)
            {
                return kind;
            }
        }

        return null;
    }

    public bool FailsStatus(int statusNumber) => _statusRules.Any(r => statusNumber >= r.From && statusNumber <= r.To);

    public bool FailsImport(int importNumber) => _importRules.Any(r => importNumber >= r.From && importNumber <= r.To);

    /// <summary>Parses a script; throws <see cref="FormatException"/> naming the offending token.</summary>
    public static FaultScript Parse(string text)
    {
        var capture = new List<(FaultKind, int, int)>();
        var status = new List<(int, int)>();
        var import = new List<(int, int)>();
        var flaky = 0.0;

        foreach (var raw in text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = raw.ToLowerInvariant();
            if (token.StartsWith("flaky=", StringComparison.Ordinal))
            {
                if (!double.TryParse(token["flaky=".Length..], NumberStyles.Float, CultureInfo.InvariantCulture, out flaky)
                    || flaky < 0 || flaky > 1)
                {
                    throw new FormatException($"Fault script: '{raw}' - flaky must be a probability between 0 and 1.");
                }

                continue;
            }

            var at = token.IndexOf('@');
            if (at <= 0 || at == token.Length - 1)
            {
                throw new FormatException($"Fault script: '{raw}' - expected kind@N, kind@N-M or flaky=P.");
            }

            var kindText = token[..at];
            var (from, to) = ParseRange(raw, token[(at + 1)..]);
            switch (kindText)
            {
                case "disconnect": capture.Add((FaultKind.Disconnect, from, to)); break;
                case "timeout": capture.Add((FaultKind.Timeout, from, to)); break;
                case "corrupt": capture.Add((FaultKind.Corrupt, from, to)); break;
                case "diskfull": capture.Add((FaultKind.DiskFull, from, to)); break;
                case "busy": capture.Add((FaultKind.Busy, from, to)); break;
                case "afrefused": capture.Add((FaultKind.AutofocusRefused, from, to)); break;
                case "denied": capture.Add((FaultKind.Denied, from, to)); break;
                case "transientscsi": capture.Add((FaultKind.TransientScsi, from, to)); break;
                case "batterycutoff": capture.Add((FaultKind.BatteryCutoff, from, to)); break;
                case "statusfail": status.Add((from, to)); break;
                case "importfail": import.Add((from, to)); break;
                default:
                    throw new FormatException(
                        $"Fault script: unknown fault '{kindText}' in '{raw}' (disconnect, timeout, corrupt, diskfull, busy, afrefused, denied, transientscsi, batterycutoff, statusfail, importfail).");
            }
        }

        return new FaultScript([.. capture], [.. status], [.. import], flaky);
    }

    private static (int From, int To) ParseRange(string raw, string range)
    {
        var dash = range.IndexOf('-');
        var ok = dash < 0
            ? int.TryParse(range, NumberStyles.None, CultureInfo.InvariantCulture, out var single) && single >= 1
            : false;
        if (dash < 0)
        {
            if (!ok)
            {
                throw new FormatException($"Fault script: '{raw}' - the call number must be a whole number of 1 or more.");
            }

            var n = int.Parse(range, CultureInfo.InvariantCulture);
            return (n, n);
        }

        if (!int.TryParse(range[..dash], NumberStyles.None, CultureInfo.InvariantCulture, out var from)
            || !int.TryParse(range[(dash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var to)
            || from < 1 || to < from)
        {
            throw new FormatException($"Fault script: '{raw}' - the range must be N-M with 1 <= N <= M.");
        }

        return (from, to);
    }
}
