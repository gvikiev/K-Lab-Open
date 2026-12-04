using System.Globalization;

namespace PentaxK200D.Camera.Simulation;

/// <summary>How the simulated camera produces its pictures.</summary>
public enum RenderingMode
{
    /// <summary>Every shot is drawn from the camera's exposure, focus and white-balance state and the tester's control (default).</summary>
    Realistic,

    /// <summary>Ready-made sample pictures (built-in frames or a folder of your own photos), unaffected by the settings.</summary>
    Static
}

/// <summary>
/// Settings of the simulated camera (<see cref="SimulatedCameraService"/>), normally read from environment variables or
/// the <c>--simulate-camera</c> argument so nothing about the simulator is ever persisted in the app's settings. Simulation
/// exists to test the app (capture flow, filmstrip, analysis, error handling, stability) without a camera attached; it never
/// replaces the hardware tests - see <c>docs/camera-simulator.md</c> for what it can and cannot prove.
/// </summary>
public sealed class SimulationOptions
{
    /// <summary>Argument that switches the app to the simulated camera.</summary>
    public const string ArgumentName = "--simulate-camera";

    /// <summary>"1" / "true" switches the app to the simulated camera (same as <see cref="ArgumentName"/>).</summary>
    public const string EnvEnable = "K200D_SIMULATE_CAMERA";

    /// <summary>Folder with sample photos (.jpg/.jpeg, and optionally .pef/.dng) used instead of the three built-in synthetic frames.</summary>
    public const string EnvImages = "K200D_SIM_IMAGES";

    /// <summary>Fault script, e.g. <c>disconnect@3,corrupt@5-6,statusfail@10,flaky=0.05</c> (see <see cref="FaultScript"/>).</summary>
    public const string EnvFaults = "K200D_SIM_FAULTS";

    /// <summary>Time scale: 1 = realistic delays (default), 0.2 = five times faster, 0 = no delays at all (tests).</summary>
    public const string EnvSpeed = "K200D_SIM_SPEED";

    /// <summary>Seed of the random generator (frame order, random link loss) - same seed, same run.</summary>
    public const string EnvSeed = "K200D_SIM_SEED";

    /// <summary>Number of frames already waiting in the simulated camera's buffer at start (tests the import flow).</summary>
    public const string EnvPending = "K200D_SIM_PENDING";

    /// <summary>"static" keeps the old behaviour (hand out ready-made pictures); "realistic" (default) renders every shot from the camera's
    /// settings and the simulator control.</summary>
    public const string EnvRender = "K200D_SIM_RENDER";

    /// <summary>Width in pixels of rendered frames (height is two thirds of it). Default 1536; use 384 or 768 for fast soak runs.</summary>
    public const string EnvFrameWidth = "K200D_SIM_FRAME_WIDTH";

    /// <summary>Size in megabytes of the placeholder RAW file written for a RAW shot when no real .pef/.dng sample is available.</summary>
    public const string EnvRawMegabytes = "K200D_SIM_RAW_MB";

    /// <summary>The body's EV step: <c>half</c> (default) or <c>third</c>.</summary>
    public const string EnvEvStep = "K200D_SIM_EV_STEP";

    /// <summary>Full path of a throw-away session list used instead of <c>%AppData%\PentaxK200D\sessions.json</c>, so an automated
    /// run never adds its sessions to the photographer's list (sim-stability, 25 Nov 2026: 373 "Stability run" entries had piled up
    /// there, and the start window built a row for every one before it answered UI Automation).</summary>
    public const string EnvRegistry = "K200D_SIM_REGISTRY";

    /// <summary>Full path of a throw-away settings file used instead of <c>%AppData%\PentaxK200D\settings.json</c> (review of b5c6f40,
    /// I2): Create session remembers its parent folder as the default for new sessions, which made every automated run set the
    /// photographer's default folder to %TEMP%.</summary>
    public const string EnvSettings = "K200D_SIM_SETTINGS";

    /// <summary>Full path of a throw-away folder that stands for <c>%AppData%\PentaxK200D</c> for every file the app keeps there
    /// (settings, sessions, presets, photo advice, local AI) - 25 Nov 2026: automated runs still wrote the photographer's
    /// presets.json, photo-advice.json and analysis-ai.json. <see cref="EnvSettings"/> / <see cref="EnvRegistry"/>, when set, win
    /// for their file. Logs stay in the real folder (the run reads them).</summary>
    public const string EnvAppData = "K200D_SIM_APPDATA";

    /// <summary><c>1</c> / <c>true</c>: nobody uses this app's windows - an automated run (sim-stability) drives them through UI
    /// Automation while the person works elsewhere, so whenever one of them gets the foreground it is handed straight back (review
    /// of b5c6f40, I1: its own switch - a person using the simulator by hand could not type into a window that gives the foreground
    /// away).</summary>
    public const string EnvUnattended = "K200D_SIM_UNATTENDED";

    public string? ImageFolder { get; init; }

    /// <summary>The session list of this run (<see cref="EnvRegistry"/>), or null for the photographer's own.</summary>
    public string? SessionRegistryFile { get; init; }

    /// <summary>The settings file of this run (<see cref="EnvSettings"/>), or null for the photographer's own.</summary>
    public string? SettingsFile { get; init; }

    /// <summary>The folder standing for <c>%AppData%\PentaxK200D</c> in this run (<see cref="EnvAppData"/>), or null for the
    /// photographer's own.</summary>
    public string? AppDataFolder { get; init; }

    /// <summary>The run's copy of a file the app keeps in <c>%AppData%\PentaxK200D</c> (e.g. <c>presets.json</c>), or null when
    /// this run uses the photographer's own files.</summary>
    public string? UserFile(string fileName) => AppDataFolder is null ? null : Path.Combine(AppDataFolder, fileName);

    /// <summary>An unattended run (<see cref="EnvUnattended"/>): the app's windows never keep the foreground.</summary>
    public bool Unattended { get; init; }

    /// <summary><see cref="RenderingMode.Realistic"/> draws every picture from the exposure, focus and control state;
    /// <see cref="RenderingMode.Static"/> hands out ready-made sample pictures (the simulator's first version, kept for fast tests).</summary>
    public RenderingMode Rendering { get; init; } = RenderingMode.Realistic;

    /// <summary>Frame width of rendered pictures.</summary>
    public int FrameWidth { get; init; } = 1536;

    /// <summary>Size of the placeholder RAW file.</summary>
    public double RawMegabytes { get; init; } = 10;

    /// <summary>The tester's remote control (scene, light, cable, one-shot faults); shared with the app's control window.</summary>
    public SimulatorControl Control { get; init; } = new();

    public FaultScript Faults { get; init; } = FaultScript.None;

    /// <summary>1 = realistic delays, 0 = none. Never negative.</summary>
    public double SpeedFactor { get; init; } = 1.0;

    public int Seed { get; init; } = 1;

    public int InitialPendingFrames { get; init; }

    // Base delays at SpeedFactor = 1. Rough, deliberately round numbers: the simulator exercises the app's waiting and
    // cancelling code, it does not claim to reproduce the K200D's timing (that is only measurable on hardware).
    public TimeSpan StatusDelay { get; init; } = TimeSpan.FromMilliseconds(120);

    public TimeSpan SettingsDelay { get; init; } = TimeSpan.FromMilliseconds(250);

    public TimeSpan AutofocusDelay { get; init; } = TimeSpan.FromMilliseconds(600);

    /// <summary>Simulator 5.9 (TRACE 21 Nov 2026): the buffer bit came 0.73-1.0 s after the press at a short shutter speed.</summary>
    public TimeSpan ExposureOverhead { get; init; } = TimeSpan.FromMilliseconds(750);

    /// <summary>Simulator 5.3: the body's EV step (Custom Setting 1 "EV Steps", MANUAL p.101) - 0.5 (the field run's body)
    /// or 1/3. A written EV is kept on this step (<see cref="EnvEvStep"/>: <c>half</c> or <c>third</c>).</summary>
    public double ExposureCompensationStep { get; init; } = 0.5;

    public TimeSpan DownloadBase { get; init; } = TimeSpan.FromMilliseconds(400);

    public TimeSpan DownloadPerMegabyte { get; init; } = TimeSpan.FromMilliseconds(450);

    /// <summary>How long a "timeout" fault keeps the operation hanging before it gives up (the real service's limit is the
    /// connection timeout setting, 15 s by default).</summary>
    public TimeSpan HangTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>How long the link stays down after a "disconnect" fault, in real time (not scaled by <see cref="SpeedFactor"/>).</summary>
    public TimeSpan ReconnectAfter { get; init; } = TimeSpan.FromSeconds(4);

    /// <summary>True when the process was asked to simulate the camera.</summary>
    public static bool IsRequested(IEnumerable<string> arguments, Func<string, string?> getEnvironmentVariable)
    {
        if (arguments.Any(a => string.Equals(a, ArgumentName, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var value = getEnvironmentVariable(EnvEnable);
        return string.Equals(value, "1", StringComparison.Ordinal)
               || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Reads every <c>K200D_SIM_*</c> variable. A malformed value throws <see cref="FormatException"/> with the
    /// variable's name - a typo in a test setup must be loud, not silently ignored.</summary>
    public static SimulationOptions FromEnvironment(Func<string, string?> getEnvironmentVariable)
    {
        var faults = getEnvironmentVariable(EnvFaults);
        var imageFolder = NullIfEmpty(getEnvironmentVariable(EnvImages));
        var rendering = NullIfEmpty(getEnvironmentVariable(EnvRender))?.ToLowerInvariant() switch
        {
            null => imageFolder is null ? RenderingMode.Realistic : RenderingMode.Static,   // your own photos win unless asked otherwise
            "realistic" => RenderingMode.Realistic,
            "static" => RenderingMode.Static,
            var other => throw new FormatException($"{EnvRender}='{other}' is not 'realistic' or 'static'.")
        };
        var appData = FullFilePathOrNull(EnvAppData, getEnvironmentVariable(EnvAppData), "folder");
        var registry = FullFilePathOrNull(EnvRegistry, getEnvironmentVariable(EnvRegistry))
                       ?? (appData is null ? null : Path.Combine(appData, "sessions.json"));
        var settings = FullFilePathOrNull(EnvSettings, getEnvironmentVariable(EnvSettings))
                       ?? (appData is null ? null : Path.Combine(appData, "settings.json"));
        var unattended = NullIfEmpty(getEnvironmentVariable(EnvUnattended))?.ToLowerInvariant() switch
        {
            null or "0" or "false" => false,
            "1" or "true" => true,
            var other => throw new FormatException($"{EnvUnattended}='{other}' is not 1 or 0.")
        };

        return new SimulationOptions
        {
            ImageFolder = imageFolder,
            AppDataFolder = appData,
            SessionRegistryFile = registry,
            SettingsFile = settings,
            Unattended = unattended,
            Rendering = rendering,
            FrameWidth = (int)ParseDouble(EnvFrameWidth, getEnvironmentVariable(EnvFrameWidth), 1536, min: 96),
            RawMegabytes = ParseDouble(EnvRawMegabytes, getEnvironmentVariable(EnvRawMegabytes), 10, min: 0.01),
            Control = SimulatorControl.FromEnvironment(getEnvironmentVariable),
            Faults = string.IsNullOrWhiteSpace(faults) ? FaultScript.None : FaultScript.Parse(faults),
            SpeedFactor = ParseDouble(EnvSpeed, getEnvironmentVariable(EnvSpeed), 1.0, min: 0),
            Seed = (int)ParseDouble(EnvSeed, getEnvironmentVariable(EnvSeed), 1, min: int.MinValue),
            InitialPendingFrames = (int)ParseDouble(EnvPending, getEnvironmentVariable(EnvPending), 0, min: 0),
            ExposureCompensationStep = NullIfEmpty(getEnvironmentVariable(EnvEvStep))?.ToLowerInvariant() switch
            {
                null or "half" => 0.5,
                "third" => 1.0 / 3,
                var other => throw new FormatException($"{EnvEvStep}='{other}' is not 'half' or 'third'.")
            }
        };
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? FullFilePathOrNull(string name, string? text, string what = "file")
    {
        var path = NullIfEmpty(text);
        if (path is not null && !Path.IsPathFullyQualified(path))
        {
            throw new FormatException($"{name}='{path}' is not a full {what} path.");
        }

        return path;
    }

    private static double ParseDouble(string name, string? text, double fallback, double min)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < min)
        {
            throw new FormatException($"{name}='{text}' is not a valid number (minimum {min.ToString(CultureInfo.InvariantCulture)}).");
        }

        return value;
    }
}
