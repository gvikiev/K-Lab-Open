using System.Globalization;

namespace PentaxK200D.Camera.Simulation;

/// <summary>A copy of everything the tester can change while the simulator runs.</summary>
/// <param name="Scene">What the camera is pointed at.</param>
/// <param name="AmbientEv">Light change in stops against the scene's own level (-5 very dark .. +3 brighter).</param>
/// <param name="RollDegrees">Camera roll: tilts the whole scene (for the landscape: the horizon).</param>
/// <param name="RotationDegrees">0 = landscape; 90 or 270 = the camera held vertically (the file is stored sideways with EXIF orientation 6 / 8).</param>
/// <param name="Tripod">With a tripod there is no camera shake at slow shutter speeds.</param>
/// <param name="SubjectX">Moves the subject sideways (scene units, about -0.4 .. 0.4).</param>
/// <param name="SubjectY">Moves the subject up or down (about -0.2 .. 0.2); raising it eats headroom.</param>
/// <param name="DustSpots">Dust specks on the "sensor" (fixed positions, visible at small apertures).</param>
/// <param name="AfMissRate">Chance (0-1) that autofocus misses even with the right point.</param>
/// <param name="LinkDown">The cable is "pulled": every call fails like a lost link until it is restored.</param>
/// <param name="Dial">The mode dial on the body. Capture-process redesign: like the real K200D, only the tester turns it -
/// exposure-mode writes from the app are taken and ignored.</param>
/// <param name="FlashRaised">The built-in flash raised by hand (simulator 5.5). In P/Sv/Tv/Av/M/B it fires only when raised - a
/// flash-mode write never raises it (MANUAL p.62); Picture/Scene positions pop it up themselves in low light.</param>
/// <param name="LensRing">The lens aperture ring (simulator 5.6): off A the body works as Av at the ring's aperture in every
/// dial position but M and B, reports no aperture range and ignores aperture writes (MANUAL p.230).</param>
/// <param name="Battery">Charge of the cells, 0-1 (simulator 5.8). Drives the raw battery bytes the real service reports;
/// at 0 the body drops off USB until the batteries are replaced (field run 21 Nov 2026).</param>
public readonly record struct SimulatorState(
    SimScene Scene, double AmbientEv, double RollDegrees, int RotationDegrees, bool Tripod,
    double SubjectX, double SubjectY, int DustSpots, double AfMissRate, bool LinkDown,
    PentaxK200D.Core.Models.ModeDial Dial = PentaxK200D.Core.Models.ModeDial.Program,
    bool FlashRaised = false, LensApertureRing LensRing = LensApertureRing.Auto, double Battery = 1.0);

/// <summary>Where the lens aperture ring is (simulator 5.6).</summary>
public enum LensApertureRing
{
    /// <summary>On A: the body sets the aperture.</summary>
    Auto,

    /// <summary>Off A (or a manual lens): the aperture is the ring's; the body meters as Av except in M and B (MANUAL p.230).</summary>
    Manual
}

/// <summary>
/// The tester's remote control of the simulated camera: what it is pointed at, how bright it is, whether the cable is pulled, and
/// one-shot faults. Thread-safe; changes take effect on the next simulator call, and <see cref="Changed"/> lets a UI follow them.
/// The same object is shared by <see cref="SimulatedCameraService"/>, the environment-variable setup and the app's control window.
/// </summary>
public sealed class SimulatorControl
{
    public const string EnvScene = "K200D_SIM_SCENE";
    public const string EnvAmbient = "K200D_SIM_AMBIENT";
    public const string EnvRoll = "K200D_SIM_ROLL";
    public const string EnvRotation = "K200D_SIM_ROTATION";
    public const string EnvTripod = "K200D_SIM_TRIPOD";
    public const string EnvDust = "K200D_SIM_DUST";
    public const string EnvAfMiss = "K200D_SIM_AFMISS";
    public const string EnvDial = "K200D_SIM_DIAL";
    public const string EnvFlashRaised = "K200D_SIM_FLASH_UP";
    public const string EnvLensRing = "K200D_SIM_LENS_RING";
    public const string EnvBattery = "K200D_SIM_BATTERY";

    /// <summary>The aperture a lens ring off A is left at (simulator 5.6) - a plain f/8, not a measured value.</summary>
    public const double ManualRingAperture = 8;

    private readonly object _gate = new();
    private readonly Queue<FaultKind> _nextFaults = new();
    private SimulatorState _state = new(SimScene.Portrait, 0, 0, 0, Tripod: true, 0, 0, DustSpots: 4, AfMissRate: 0, LinkDown: false);

    public event EventHandler? Changed;

    /// <summary>Raised when the tester presses the shutter on the camera body itself: the shot lands in the camera's buffer.</summary>
    public event EventHandler? BodyShutterPressed;

    public SimulatorState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public SimScene Scene { get => State.Scene; set => Update(s => s with { Scene = value }); }

    public double AmbientEv { get => State.AmbientEv; set => Update(s => s with { AmbientEv = Math.Clamp(value, -6, 4) }); }

    public double RollDegrees { get => State.RollDegrees; set => Update(s => s with { RollDegrees = Math.Clamp(value, -30, 30) }); }

    public int RotationDegrees { get => State.RotationDegrees; set => Update(s => s with { RotationDegrees = value is 90 or 270 ? value : 0 }); }

    public bool Tripod { get => State.Tripod; set => Update(s => s with { Tripod = value }); }

    public double SubjectX { get => State.SubjectX; set => Update(s => s with { SubjectX = Math.Clamp(value, -0.6, 0.6) }); }

    public double SubjectY { get => State.SubjectY; set => Update(s => s with { SubjectY = Math.Clamp(value, -0.4, 0.4) }); }

    public int DustSpots { get => State.DustSpots; set => Update(s => s with { DustSpots = Math.Clamp(value, 0, 40) }); }

    public double AfMissRate { get => State.AfMissRate; set => Update(s => s with { AfMissRate = Math.Clamp(value, 0, 1) }); }

    public bool LinkDown { get => State.LinkDown; set => Update(s => s with { LinkDown = value }); }

    /// <summary>The mode dial (P by default). <see cref="PentaxK200D.Core.Models.ModeDial.Unknown"/> is not a dial position and is ignored.</summary>
    public PentaxK200D.Core.Models.ModeDial Dial
    {
        get => State.Dial;
        set
        {
            if (value != PentaxK200D.Core.Models.ModeDial.Unknown)
            {
                Update(s => s with { Dial = value });
            }
        }
    }

    /// <summary>The built-in flash raised by hand (simulator 5.5).</summary>
    public bool FlashRaised { get => State.FlashRaised; set => Update(s => s with { FlashRaised = value }); }

    /// <summary>The lens aperture ring (simulator 5.6).</summary>
    public LensApertureRing LensRing { get => State.LensRing; set => Update(s => s with { LensRing = value }); }

    /// <summary>Charge of the cells, 0-1 (simulator 5.8); 0 = the body has switched itself off.</summary>
    public double Battery { get => State.Battery; set => Update(s => s with { Battery = Math.Clamp(value, 0, 1) }); }

    /// <summary>Fresh cells: full charge, and a body that went off with flat cells comes back on USB.</summary>
    public void ReplaceBatteries() => Battery = 1;

    /// <summary>Takes <paramref name="amount"/> of charge for one shot (the simulator calls it); never below 0.</summary>
    internal void Drain(double amount) => Update(s => s with { Battery = Math.Max(0, s.Battery - amount) });

    /// <summary>EXIF orientation of the next shot: 1, or 6 / 8 for a vertically held camera.</summary>
    public int ExifOrientation => State.RotationDegrees switch { 90 => 6, 270 => 8, _ => 1 };

    /// <summary>Makes the next capture call fail with <paramref name="fault"/> (queued; one fault per capture), whatever the fault script says.</summary>
    public void FailNext(FaultKind fault)
    {
        lock (_gate)
        {
            _nextFaults.Enqueue(fault);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes the oldest queued one-shot fault, if any (called by the simulator at the start of a capture).</summary>
    public FaultKind? TakeNextFault()
    {
        FaultKind? fault;
        lock (_gate)
        {
            fault = _nextFaults.Count > 0 ? _nextFaults.Dequeue() : null;
        }

        if (fault is not null)
        {
            Changed?.Invoke(this, EventArgs.Empty);      // raised on the simulator's thread: UI listeners must marshal
        }

        return fault;
    }

    public int QueuedFaults
    {
        get
        {
            lock (_gate)
            {
                return _nextFaults.Count;
            }
        }
    }

    public void ClearQueuedFaults()
    {
        lock (_gate)
        {
            _nextFaults.Clear();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The tester presses the shutter on the body: the simulator stores a frame in its buffer (the Import flow then offers it).</summary>
    public void ShootOnBody() => BodyShutterPressed?.Invoke(this, EventArgs.Empty);

    private void Update(Func<SimulatorState, SimulatorState> change)
    {
        lock (_gate)
        {
            _state = change(_state);
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Initial state from the <c>K200D_SIM_*</c> variables; a malformed value throws <see cref="FormatException"/> naming it.</summary>
    public static SimulatorControl FromEnvironment(Func<string, string?> env)
    {
        var control = new SimulatorControl();
        if (env(EnvScene) is { Length: > 0 } scene)
        {
            if (!Enum.TryParse<SimScene>(scene.Trim(), ignoreCase: true, out var parsed))
            {
                throw new FormatException($"{EnvScene}='{scene}' is not a scene ({string.Join(", ", Enum.GetNames<SimScene>())}).");
            }

            control._state = control._state with { Scene = parsed };
        }

        control._state = control._state with
        {
            AmbientEv = Math.Clamp(Number(env, EnvAmbient, 0), -6, 4),
            RollDegrees = Math.Clamp(Number(env, EnvRoll, 0), -30, 30),
            RotationDegrees = Number(env, EnvRotation, 0) is 90 ? 90 : Number(env, EnvRotation, 0) is 270 ? 270 : 0,
            Tripod = Number(env, EnvTripod, 1) != 0,
            DustSpots = (int)Math.Clamp(Number(env, EnvDust, 4), 0, 40),
            AfMissRate = Math.Clamp(Number(env, EnvAfMiss, 0), 0, 1),
            FlashRaised = Number(env, EnvFlashRaised, 0) != 0,
            Battery = Math.Clamp(Number(env, EnvBattery, 1), 0, 1)
        };

        if (env(EnvLensRing) is { Length: > 0 } ring)
        {
            if (!Enum.TryParse<LensApertureRing>(ring.Trim(), ignoreCase: true, out var position))
            {
                throw new FormatException($"{EnvLensRing}='{ring}' is not a lens ring position (Auto, Manual).");
            }

            control._state = control._state with { LensRing = position };
        }

        if (env(EnvDial) is { Length: > 0 } dial)
        {
            if (!Enum.TryParse<PentaxK200D.Core.Models.ModeDial>(dial.Trim(), ignoreCase: true, out var position)
                || position == PentaxK200D.Core.Models.ModeDial.Unknown)
            {
                throw new FormatException($"{EnvDial}='{dial}' is not a mode-dial position ({string.Join(", ", Enum.GetNames<PentaxK200D.Core.Models.ModeDial>().Skip(1))}).");
            }

            control._state = control._state with { Dial = position };
        }

        return control;
    }

    private static double Number(Func<string, string?> env, string name, double fallback)
    {
        var text = env(name);
        if (string.IsNullOrWhiteSpace(text))
        {
            return fallback;
        }

        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException($"{name}='{text}' is not a number.");
        }

        return value;
    }
}
