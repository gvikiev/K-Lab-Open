using System.Globalization;
using PentaxK200D.Camera.Services;
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Services;

namespace PentaxK200D.Camera.Simulation;

/// <summary>
/// A camera-less stand-in for <see cref="PentaxPslrCameraService"/>: answers every <see cref="ICameraService"/> call from an
/// in-memory model of the body, "shoots" sample pictures into real files, and can be told to fail in the ways the real link
/// fails (<see cref="FaultScript"/>). It exists to test the app - capture and review flow, filmstrip, analysis, cancellation,
/// error and reconnect handling, stability over long series - without hardware.
/// <para>What it does NOT prove: USB/SCSI behaviour, the K200D's real timing, buffer handling, UAC/elevation, PEF content.
/// Those stay <c>⚠ Hardware-unverified</c> and are covered by the hardware test plan, not by this class. The simulator
/// therefore never invents data the real service does not report either (no battery, no free-shot count), labels itself in the
/// status text and firmware field, and is switched on only explicitly (<see cref="SimulationOptions.ArgumentName"/> or
/// <see cref="SimulationOptions.EnvEnable"/>).</para>
/// Like the real service, every public call is serialised on one gate, failures are returned (not thrown) with the wording
/// <see cref="CameraFailureClassifier"/> recognises, and a cancelled call returns "Cancelled or timed out.".
/// </summary>
public sealed class SimulatedCameraService : ICameraService, ICameraPresenceProbe, IDisposable
{
    /// <summary>Camera link (24 Nov 2026): the passive volume check - the cable in and charged cells (with flat cells the K200D
    /// does not come up in PC mode). A scripted SCSI fault leaves the volume there. Never takes the gate, never counts a call.</summary>
    public bool? IsCameraVolumePresent() => !_options.Control.State.LinkDown && _options.Control.State.Battery > 0;

    /// <summary>Appended to window titles and shown in the status text so a simulated run is never mistaken for a real one.</summary>
    public const string Banner = "SIMULATED CAMERA";

    // Wording the real transport/service produce (see CameraFailureClassifier): keep these in step with it.
    internal const string NotFoundMessage =
        "No Pentax camera found. Check that it's connected, powered on, and set to USB Connection = PC (Mass Storage) in the camera's Set-up menu - not PTP.";

    internal const string PassThroughFailedMessage = "SCSI pass-through failed (Win32 error 1167: the device is not connected) [simulated].";

    internal const string AccessDeniedMessage =
        "Access denied to the camera (Windows error 5). The camera helper needs administrator rights - accept the Windows prompt (SCSI pass-through requires elevation) [simulated].";

    internal const string RejectedMessage = "Camera rejected the command: busy (S1=0x82) [simulated].";

    private const int IsoMin = 100;
    private const int IsoMax = 1600;

    private readonly SimulationOptions _options;
    private readonly ISimulatedFrameSource _frames;
    private readonly TimeProvider _time;
    private readonly Random _random;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private int _statusCalls;
    private int _captureCalls;
    private int _importCalls;
    private int _pendingFrames;
    private int _savedFrames;
    private DateTimeOffset? _linkDownUntil;
    private bool _linkWasDown;
    private CancellationTokenSource? _bulbEnd;

    // White balance, metering, flash mode and colour space: reported in the status (like the real service since field-findings
    // block 2) and, in realistic mode, used for the picture.
    private WhiteBalanceMode _whiteBalance = WhiteBalanceMode.Auto;
    private AeMetering _metering = AeMetering.Multi;
    private FlashMode? _flash;                    // the flash mode last written (null = the body's own); whether the flash is up is the tester's (FlashRaised)
    private ColorSpace _colorSpace = ColorSpace.SRgb;
    private double? _aeLockedEv;                  // the EV100 held by AE lock
    private int _renderCounter;

    // The modelled body. Defaults are a plausible idle K200D; nothing here is read from hardware.
    private JpegImageTone _tone = JpegImageTone.Natural;
    private JpegQuality _jpegQuality = JpegQuality.TwoStars;       // reported and read back; the rendered frames do not change with it
    private JpegResolution _jpegResolution = JpegResolution.TenMegapixel;
    private AutoFocusMode _afMode = AutoFocusMode.AfS;
    private DriveMode _driveMode = DriveMode.Single;
    private AutoFocusPointSelect _afPointSelect = AutoFocusPointSelect.Auto;
    private AfPoint? _selectedAfPoint;
    private AfPoint? _focusedAfPoint;
    private string _shutter = "1/125";
    private string _aperture = "5.6";
    private string _iso = "100";
    // Simulator 5.3: the auto-ISO range the body holds - [ISO 100-400] by default (MANUAL p.83). A written ISO never
    // changes it (the real service passes the reported range back unchanged).
    private const int AutoIsoMin = 100;
    private const int AutoIsoMax = 400;
    private string _exposureCompensation = "0";
    private bool _aeLocked;

    public SimulatedCameraService(SimulationOptions? options = null, ISimulatedFrameSource? frames = null, TimeProvider? timeProvider = null)
    {
        _options = options ?? new SimulationOptions();
        _frames = frames ?? (string.IsNullOrWhiteSpace(_options.ImageFolder) ? new EmbeddedFrameSource() : new FolderFrameSource(_options.ImageFolder));
        _time = timeProvider ?? TimeProvider.System;
        _random = new Random(_options.Seed);
        _pendingFrames = Math.Max(0, _options.InitialPendingFrames);
        _options.Control.BodyShutterPressed += OnBodyShutter;
    }

    /// <summary>The tester pressed the shutter on the body: one more frame waits in the camera's buffer (offered by the Import flow).</summary>
    private void OnBodyShutter(object? sender, EventArgs e)
    {
        Interlocked.Increment(ref _pendingFrames);
        Log(CameraLogLevel.Info, $"{Banner}: shutter pressed on the camera body - a frame is waiting in the buffer.");
    }

    private bool RealisticMode => _options.Rendering == RenderingMode.Realistic;

    // ---- the mode dial (capture-process redesign) -----------------------------------------------------------------------
    // Like the real K200D, the exposure mode is the dial's: only the tester turns it (control window / K200D_SIM_DIAL); a
    // mode written by the app is taken and ignored (field run 21 Nov 2026). What the app may set follows the same
    // ParameterAvailability table the real service applies, so the simulator is never more obliging than the camera.

    private ModeDial Dial => _options.Control.Dial;

    /// <summary>The tester's controls of this simulated body (scene, light, mode dial, faults) - the same object the control
    /// window and the K200D_SIM_* variables drive.</summary>
    public SimulatorControl Control => _options.Control;

    private ParameterRules Rules => ParameterAvailability.For(new BodyState(Dial, LensReportsApertureRange: LensRingOnA));

    /// <summary>Simulator 5.6: the lens ring on A (the body sets the aperture) - off A it reports no aperture range.</summary>
    private bool LensRingOnA => _options.Control.State.LensRing == LensApertureRing.Auto;

    /// <summary>The exposure model's mode: the dial's, except that a lens ring off A makes the body work as Av at the ring's
    /// aperture in the Picture, SCN, P, Sv and Tv positions (MANUAL p.230) - M and B keep their own mode, with the ring's
    /// aperture. The same rule as ParameterAvailability's lens case.</summary>
    private ExposureMode ModelMode => !LensRingOnA && Dial is not (ModeDial.Manual or ModeDial.Bulb) ? ExposureMode.AperturePriority : DialExposureMode;

    /// <summary>The exposure mode of the dial position: Picture and Scene positions run the program line, like P.</summary>
    private ExposureMode DialExposureMode => Dial switch
    {
        ModeDial.SensitivityPriority => ExposureMode.SensitivityPriority,
        ModeDial.ShutterPriority => ExposureMode.ShutterPriority,
        ModeDial.AperturePriority => ExposureMode.AperturePriority,
        ModeDial.Manual => ExposureMode.Manual,
        ModeDial.Bulb => ExposureMode.Bulb,
        _ => ExposureMode.Program
    };

    /// <summary>What the status reports as the exposure mode: null for Picture/Scene positions (not exposure modes), as on the body.</summary>
    private ExposureMode? ReportedExposureMode => ParameterAvailability.IsAutomaticPosition(Dial) ? null : DialExposureMode;

    public event EventHandler<CameraLogEntry>? LogEmitted;

    /// <summary>Calls so far, for tests and for the app's diagnostics.</summary>
    public int CaptureCalls => Volatile.Read(ref _captureCalls);

    public int StatusCalls => Volatile.Read(ref _statusCalls);

    /// <summary>Frames waiting in the simulated camera's buffer (stranded by a fault, or preset with <see cref="SimulationOptions.InitialPendingFrames"/>).</summary>
    public int PendingFrames => Volatile.Read(ref _pendingFrames);

    /// <summary>Files successfully written so far.</summary>
    public int SavedFrames => Volatile.Read(ref _savedFrames);

    // ---- status and settings ---------------------------------------------------------------------------------------

    public async Task<CameraStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await DelayAsync(_options.StatusDelay, cancellationToken).ConfigureAwait(false);
                var number = Interlocked.Increment(ref _statusCalls);
                if (LinkDown())
                {
                    return CameraStatus.Disconnected(NotFoundMessage);
                }

                if (_options.Faults.FailsStatus(number) || RollsLinkLoss())
                {
                    TakeLinkDown("status");
                    return CameraStatus.Disconnected(PassThroughFailedMessage);
                }

                return BuildStatus();
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            return CameraStatus.Disconnected("Cancelled or timed out.");
        }
    }

    public Task<CameraSettings> GetSettingsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new CameraSettings { RawText = $"{Banner}: all settings are on CameraStatus." });

    public async Task<CameraSettingsResult> ApplySettingsAsync(CameraSettingsUpdate update, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        if (!string.IsNullOrWhiteSpace(update.Iso) && !IsValidIso(update.Iso, out _))
        {
            return new CameraSettingsResult { Success = false, ErrorMessage = $"Invalid ISO '{update.Iso}' (expected {IsoMin}-{IsoMax})." };
        }

        if (!string.IsNullOrWhiteSpace(update.ShutterSpeed) && !TryParseShutter(update.ShutterSpeed, out _))
        {
            return new CameraSettingsResult { Success = false, ErrorMessage = $"Invalid shutter speed '{update.ShutterSpeed}'." };
        }

        if (!string.IsNullOrWhiteSpace(update.Aperture) && !TryParseAperture(update.Aperture, out _))
        {
            return new CameraSettingsResult { Success = false, ErrorMessage = $"Invalid aperture '{update.Aperture}'." };
        }

        if (!string.IsNullOrWhiteSpace(update.ExposureCompensation)
            && !PentaxPslrCameraService.TryParseExposureCompensation(update.ExposureCompensation, out _, out _))
        {
            return new CameraSettingsResult { Success = false, ErrorMessage = $"Invalid exposure compensation '{update.ExposureCompensation}'." };
        }

        return await RunAsync(
            "apply settings",
            _options.SettingsDelay,
            () => new CameraSettingsResult { Success = false, ErrorMessage = NotFoundMessage },
            () =>
            {
                // The exposure mode is the dial's (see Dial): a written mode is ignored, as on the K200D. Everything else is kept
                // only where the dial's mode lets the app set it - the camera takes the rest with S1 = OK and does not use it.
                // Capture-process redesign, simulator 5.2/5.10: the outcomes are built exactly like the real service's
                // (same helpers, same order, same readback), so the app's outcome list can be exercised without a camera.
                var rules = Rules;
                var start = BuildStatus();
                var outcomes = new List<SettingOutcome>();
#pragma warning disable CS0618 // read only to say it is ignored, like the real service
                if (update.ExposureMode is { } mode)
#pragma warning restore CS0618
                {
                    Log(CameraLogLevel.Info, $"{Banner}: exposure mode {mode} ignored - the mode dial decides.");
                    outcomes.Add(new SettingOutcome("Exposure mode", mode.ToString(),
                        start.ExposureMode ?? ParameterAvailability.DialName(start.ModeDial), SettingOutcomeKind.Skipped,
                        "the K200D does not switch modes over USB - turn the mode dial on the body."));
                }

                if (Allowed(update.JpegImageTone, "Picture tone", rules.ImageTone) is { } tone) { _tone = tone; }
                if (Allowed(update.JpegQuality, "JPEG quality", rules.JpegQuality) is { } quality) { _jpegQuality = quality; }
                if (Allowed(update.JpegResolution, "JPEG size", rules.JpegResolution) is { } size) { _jpegResolution = size; }
                if (PentaxPslrCameraService.WriteIf(true, "Shutter", update.ShutterSpeed, rules.ShutterSpeed, outcomes) is { } shutter) { _shutter = shutter; }
                if (PentaxPslrCameraService.WriteIf(true, "Aperture", update.Aperture, rules.Aperture, outcomes) is { } aperture) { _aperture = aperture; }
                if (PentaxPslrCameraService.WriteIf(true, "ISO", update.Iso, rules.Iso, outcomes) is { } iso) { _iso = iso; }
                if (PentaxPslrCameraService.WriteIf(true, "EV", update.ExposureCompensation, rules.ExposureCompensation, outcomes) is { } ev)
                {
                    _exposureCompensation = RoundToCameraStep(ev);
                }

                // White balance, metering, flash mode and colour space: in the status like the real service's since
                // field-findings block 2 (simulator 5.4), and in realistic mode they change the picture.
                if (Allowed(update.WhiteBalance, "White balance", rules.WhiteBalance) is { } wb) { _whiteBalance = wb; }
                if (Allowed(update.AeMetering, "Metering", rules.AeMetering) is { } metering) { _metering = metering; }
                if (Allowed(update.AutoFocusMode, "AF mode", rules.AutoFocusMode) is { } af) { _afMode = af; }
                if (Allowed(update.DriveMode, "Drive mode", rules.DriveMode) is { } drive) { _driveMode = drive; }
                if (Allowed(update.FlashMode, "Flash", rules.FlashMode) is { } flash) { _flash = flash; }
                if (Allowed(update.ColorSpace, "Color space", rules.ColorSpace) is { } space) { _colorSpace = space; }

                var after = BuildStatus();
                var sent = new CameraSettingsUpdate
                {
                    JpegImageTone = rules.ImageTone.IsSettable ? update.JpegImageTone : null,
                    JpegQuality = rules.JpegQuality.IsSettable ? update.JpegQuality : null,
                    JpegResolution = rules.JpegResolution.IsSettable ? update.JpegResolution : null,
                    ShutterSpeed = rules.ShutterSpeed.IsSettable ? update.ShutterSpeed : null,
                    Aperture = rules.Aperture.IsSettable ? update.Aperture : null,
                    Iso = rules.Iso.IsSettable ? update.Iso : null,
                    ExposureCompensation = rules.ExposureCompensation.IsSettable ? update.ExposureCompensation : null,
                    AutoFocusMode = rules.AutoFocusMode.IsSettable ? update.AutoFocusMode : null,
                    DriveMode = rules.DriveMode.IsSettable ? update.DriveMode : null,
                    WhiteBalance = rules.WhiteBalance.IsSettable ? update.WhiteBalance : null,
                    AeMetering = rules.AeMetering.IsSettable ? update.AeMetering : null,
                    FlashMode = rules.FlashMode.IsSettable ? update.FlashMode : null,
                    ColorSpace = rules.ColorSpace.IsSettable ? update.ColorSpace : null
                };
                return new CameraSettingsResult
                {
                    Success = true,
                    Status = after,
                    SettingOutcomes = [.. outcomes, .. SettingsReadback.Outcomes(sent, after)]
                };

                T? Allowed<T>(T? value, string field, ParameterRule rule) where T : struct
                {
                    if (value is not { } picked || rule.IsSettable)
                    {
                        return value;
                    }

                    outcomes.Add(new SettingOutcome(field, picked.ToString()!, null, SettingOutcomeKind.Skipped, rule.Reason));
                    return null;
                }
            },
            cancelled: () => new CameraSettingsResult { Success = false, ErrorMessage = "Cancelled or timed out." },
            cancellationToken).ConfigureAwait(false);
    }

    // A single setter answers like the body: S1 = OK (true) always, but the value is kept only where the dial's mode lets the
    // app set it (the same table ApplySettings uses) - in Auto Picture an AF mode or a white balance is taken and ignored.
    public Task<bool> SetDriveModeAsync(DriveMode mode, CancellationToken cancellationToken = default) =>
        SimpleAsync("set drive mode", () => { if (Rules.DriveMode.IsSettable) { _driveMode = mode; } }, cancellationToken);

    public Task<bool> SetFlashModeAsync(FlashMode mode, CancellationToken cancellationToken = default) =>
        SimpleAsync("set flash mode", () => { if (Rules.FlashMode.IsSettable) { _flash = mode; } }, cancellationToken);

    public Task<bool> SetWhiteBalanceAsync(WhiteBalanceMode mode, CancellationToken cancellationToken = default) =>
        SimpleAsync("set white balance", () => { if (Rules.WhiteBalance.IsSettable) { _whiteBalance = mode; } }, cancellationToken);

    public Task<bool> SetAutoFocusModeAsync(AutoFocusMode mode, CancellationToken cancellationToken = default) =>
        SimpleAsync("set AF mode", () => { if (Rules.AutoFocusMode.IsSettable) { _afMode = mode; } }, cancellationToken);

    public Task<bool> SetAeMeteringAsync(AeMetering mode, CancellationToken cancellationToken = default) =>
        SimpleAsync("set metering", () => { if (Rules.AeMetering.IsSettable) { _metering = mode; } }, cancellationToken);

    public Task<bool> SetColorSpaceAsync(ColorSpace colorSpace, CancellationToken cancellationToken = default) =>
        SimpleAsync("set color space", () => { if (Rules.ColorSpace.IsSettable) { _colorSpace = colorSpace; } }, cancellationToken);

    public Task<bool> SetAfPointSelectAsync(AutoFocusPointSelect mode, CancellationToken cancellationToken = default) =>
        SimpleAsync("set AF point select", () => { if (Rules.AfPoint.IsSettable) { _afPointSelect = mode; } }, cancellationToken);

    public Task<bool> SetAfPointAsync(AfPoint point, CancellationToken cancellationToken = default) =>
        SimpleAsync("set AF point", () => { if (Rules.AfPoint.IsSettable) { _selectedAfPoint = point; } }, cancellationToken);

    /// <summary>The AF mode the body focuses with: Moving Object sets AF.C itself (MANUAL p.105) whatever was written; the
    /// status still reports the stored value, since what the real body reports there is not checked (field check F-1).</summary>
    private AutoFocusMode EffectiveAfMode => Dial == ModeDial.MovingObject ? AutoFocusMode.AfC : _afMode;

    public Task<bool> PressGreenButtonAsync(CancellationToken cancellationToken = default) =>
        SimpleAsync("green button", () => { _exposureCompensation = "0"; _aeLocked = false; _aeLockedEv = null; }, cancellationToken);

    public Task<bool> TriggerAutoFocusAsync(CancellationToken cancellationToken = default) =>
        SimpleAsync("autofocus", () => RunFocus(), cancellationToken, _options.AutofocusDelay);

    public Task<bool> SetAeLockAsync(bool locked, CancellationToken cancellationToken = default) =>
        SimpleAsync(locked ? "AE lock" : "AE unlock", () =>
        {
            _aeLocked = locked;
            _aeLockedEv = locked && RealisticMode ? MeteredEv100() : null;      // AE lock holds today's reading, not tomorrow's
        }, cancellationToken);

    public Task<bool> PressDustRemovalAsync(CancellationToken cancellationToken = default) =>
        SimpleAsync("dust removal", () => { }, cancellationToken, TimeSpan.FromMilliseconds(1500));

    // ---- capture ---------------------------------------------------------------------------------------------------

    public bool EndBulbExposureEarly()
    {
        var cts = Volatile.Read(ref _bulbEnd);
        if (cts is null)
        {
            return false;
        }

        try
        {
            cts.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }

    public async Task<CaptureResult> CaptureAsync(CaptureRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Same order as the real service: reject bad input before "touching" the camera.
        if (!string.IsNullOrWhiteSpace(request.Iso) && !IsValidIso(request.Iso, out _))
        {
            return Failed($"Invalid ISO '{request.Iso}' (expected {IsoMin}-{IsoMax}).");
        }

        if (!string.IsNullOrWhiteSpace(request.ShutterSpeed) && !TryParseShutter(request.ShutterSpeed, out _))
        {
            return Failed($"Invalid shutter speed '{request.ShutterSpeed}'.");
        }

        if (!string.IsNullOrWhiteSpace(request.Aperture) && !TryParseAperture(request.Aperture, out _))
        {
            return Failed($"Invalid aperture '{request.Aperture}'.");
        }

        if (string.IsNullOrWhiteSpace(request.OutputDirectory))
        {
            return Failed("No output directory configured - set one on the Settings page.");
        }

        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return await CaptureCoreAsync(request, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            return Failed("Cancelled or timed out.");
        }
    }

    private async Task<CaptureResult> CaptureCoreAsync(CaptureRequest request, CancellationToken ct)
    {
        var number = Interlocked.Increment(ref _captureCalls);
        Log(CameraLogLevel.Info, $"{Banner}: capture #{number} started.");

        if (LinkDown())
        {
            return Failed(NotFoundMessage);
        }

        // A fault the tester queued in the control window wins over the script.
        var fault = _options.Control.TakeNextFault() ?? _options.Faults.ForCapture(number);
        if (fault is null && RollsLinkLoss())
        {
            fault = FaultKind.Disconnect;
        }

        // Settings the caller sends with the shot become the camera's settings where the dial's mode uses them, as on the
        // real body (the real service skips the rest; the camera would take and ignore them).
        // The outcomes follow the real service exactly (same helper, same order: ISO, shutter, aperture).
        var rules = Rules;
        var shotOutcomes = new List<SettingOutcome>();
        var sentForReadback = new CameraSettingsUpdate
        {
            Iso = PentaxPslrCameraService.WriteIf(true, "ISO", request.Iso, rules.Iso, shotOutcomes),
            ShutterSpeed = PentaxPslrCameraService.WriteIf(true, "Shutter", request.ShutterSpeed, rules.ShutterSpeed, shotOutcomes),
            Aperture = PentaxPslrCameraService.WriteIf(true, "Aperture", request.Aperture, rules.Aperture, shotOutcomes)
        };
        if (sentForReadback.Iso is { } iso) { _iso = iso; }
        if (sentForReadback.ShutterSpeed is { } shutter) { _shutter = shutter; }
        if (sentForReadback.Aperture is { } aperture) { _aperture = aperture; }

        if (request.BulbDuration is not null && Dial != ModeDial.Bulb)
        {
            return Failed("Bulb exposure requested, but the exposure-mode dial is not on B.");
        }

        if (request.BulbDuration is null && Dial == ModeDial.Bulb)
        {
            // The real service's mirror guard: a plain full press in Bulb wedged a real K200D (2026-11-14).
            return Failed("The camera's exposure-mode dial is on B (Bulb), but no Bulb duration was requested. Refusing to press the shutter.");
        }

        switch (fault)
        {
            case FaultKind.Denied:
                return Failed(AccessDeniedMessage);
            case FaultKind.Busy:
                return Failed(RejectedMessage);
            case FaultKind.AutofocusRefused:
                // As the real service: a refused half-press is marked, so the message says the camera could not focus.
                return Failed(request.AutoFocusBeforeShot ? $"{RejectedMessage} {CameraErrorText.AutofocusPressMarker}" : RejectedMessage);
            case FaultKind.BatteryCutoff:
                // The cells give out at the press: nothing is shot and the body is gone until new batteries go in.
                _options.Control.Battery = 0;
                Log(CameraLogLevel.Warning, $"{Banner}: batteries flat - the camera switched itself off (scripted).");
                return Failed(PassThroughFailedMessage);
        }

        // FR v1.0 FR-CAP-03: the same stages, and the same timing split, as the real service.
        var stageClock = System.Diagnostics.Stopwatch.StartNew();
        Stage(CaptureStage.Exposing, "exposing");

        // Self-timer: the body waits before the shot.
        var selfTimer = _driveMode switch { DriveMode.SelfTimer12 => 12, DriveMode.SelfTimer2 => 2, _ => 0 };
        if (selfTimer > 0)
        {
            await DelayAsync(TimeSpan.FromSeconds(selfTimer), ct).ConfigureAwait(false);
        }

        var focus = new FocusModel.Outcome(_focusedAfPoint ?? AfPoint.Center, true);
        if (RealisticMode)
        {
            // The body focuses on release. AF.S is focus-priority: in the dark it refuses to fire; AF.C fires out of focus.
            await DelayAsync(request.AutoFocusBeforeShot ? _options.AutofocusDelay : TimeSpan.FromMilliseconds(120), ct).ConfigureAwait(false);
            focus = RunFocus();
            // Simulator 5.7 (TRACE 21 Nov 2026): AF.S is focus-priority - with no AF before the shot the body also fails to
            // focus on release now and then (AfMissRate), and then it does not fire, exactly like a scene too dark to focus.
            var missedOnRelease = !request.AutoFocusBeforeShot && EffectiveAfMode == AutoFocusMode.AfS
                                  && _options.Control.State.AfMissRate > 0 && _random.NextDouble() < _options.Control.State.AfMissRate;
            if (AfCannotLock() || missedOnRelease)
            {
                if (EffectiveAfMode == AutoFocusMode.AfS)
                {
                    // The real service sees no new buffer and says so with the likely reason - the same text here.
                    return new CaptureResult
                    {
                        Success = false,
                        ErrorMessage = CameraErrorText.NoFrame(Dial, EffectiveAfMode, request.AutoFocusBeforeShot),
                        SettingOutcomes = shotOutcomes,
                        RawOutput = string.Empty
                    };
                }

                focus = focus with { Hit = false };
            }
        }
        else if (request.AutoFocusBeforeShot)
        {
            await DelayAsync(_options.AutofocusDelay, ct).ConfigureAwait(false);
            FocusNow();
        }

        ExposureModel.Result? exposure = RealisticMode ? CurrentExposure(request.BulbDuration) : null;
        var flashFired = RealisticMode && request.BulbDuration is null && FlashFires(SubjectEv100Now());
        if (flashFired && exposure is { } metered)
        {
            // Simulator 5.5 (MANUAL p.247): with the flash the body syncs at 1/180 s at most (1/90 s with trailing-curtain sync -
            // TRACE: status 0x12B 180 -> 90); a faster speed is not used, and the frame's EXIF shows the speed it got.
            var sync = _flash == FlashMode.TrailingCurtain ? FlashHints.TrailingCurtainSyncSeconds : FlashHints.SyncSeconds;
            if (metered.Shutter < sync)
            {
                exposure = metered with { Shutter = sync };
                Log(CameraLogLevel.Info, $"{Banner}: flash fired - shutter limited to the {ExposureModel.FormatShutter(sync)} s sync speed.");
            }
        }

        // Exposure: the shutter time for a normal shot, the host-timed duration for Bulb ("Close shutter now" ends it early).
        if (request.BulbDuration is { } bulb)
        {
            if (!await ExposeBulbAsync(bulb, ct).ConfigureAwait(false))
            {
                return Failed(PentaxPslrCameraService.BulbDeviceLostMessage);
            }
        }
        else
        {
            var seconds = exposure?.Shutter ?? (TryParseShutter(_shutter, out var parsed) ? parsed : 0);
            await DelayAsync(_options.ExposureOverhead + TimeSpan.FromSeconds(Math.Min(seconds, 120)), ct).ConfigureAwait(false);
        }

        // Realistic mode: the picture is drawn from the exposure, the focus result and the tester's control (off the caller's thread).
        byte[]? rendered = null;
        if (exposure is { } shot)
        {
            var parameters = BuildParameters(shot, focus.Hit);
            rendered = await Task.Run(() => FrameRenderer.Render(parameters), ct).ConfigureAwait(false);
        }

        // From here the frame exists in the camera's buffer: any failure below leaves it there, never deleted unsaved
        // (audit P0-3) - the same rule the real service follows, and what makes the import flow testable.
        var format = request.FileFormat ?? CaptureFileFormat.Jpeg;
        var (frame, companion, refusal) = PickFrames(request, format, rendered);
        if (refusal is not null)
        {
            return Failed(refusal);
        }

        var megabytes = frame!.Bytes.Length / 1_048_576.0;
        var download = _options.DownloadBase + TimeSpan.FromTicks((long)(_options.DownloadPerMegabyte.Ticks * megabytes));

        if (fault == FaultKind.TransientScsi)
        {
            // The real service's stage-D recovery, with the transport's own wording: one reconnect, the frame is found and downloaded.
            Log(CameraLogLevel.Warning,
                "Pentax.Pslr: capture: SCSI command failed with status 0x02 (sense: 00) [simulated] - reconnecting once to look for the frame.");
            await DelayAsync(TimeSpan.FromMilliseconds(1500), ct).ConfigureAwait(false);
            Log(CameraLogLevel.Info, "Pentax.Pslr: capture: the frame is in buffer #0 after the reconnect - downloading it.");
        }

        if (fault == FaultKind.Timeout)
        {
            Interlocked.Increment(ref _pendingFrames);
            await DelayAsync(_options.HangTimeout, ct).ConfigureAwait(false);
            return Failed("Timed out waiting for the camera to finish; the frame may still be in the camera's buffer.");
        }

        var exposureTime = stageClock.Elapsed;
        Stage(CaptureStage.Downloading, "downloading");

        // Field run 1 Dec 2026 (one body, two pulls: waiting for the buffer and at the start of the download): the frame being
        // taken was not in the camera after the cable went back, so a pulled cable loses it - unlike the faults below, which
        // leave the cable in place and the frame in the buffer.
        if (fault == FaultKind.Disconnect)
        {
            await DelayAsync(download / 2, ct).ConfigureAwait(false);
            TakeLinkDown("capture");
            return Failed(PassThroughFailedMessage);
        }

        if (!await WaitWithCableAsync(DelayAsync(download, ct)).ConfigureAwait(false))
        {
            Log(CameraLogLevel.Warning, $"{Banner}: cable pulled during the download.");
            return Failed(PassThroughFailedMessage);
        }

        var bytes = frame.Bytes;
        var effectiveFormat = format == CaptureFileFormat.Jpeg ? CaptureFileFormat.Jpeg : format;
        if (fault == FaultKind.Corrupt)
        {
            bytes = [.. bytes.Take(Math.Max(8, bytes.Length / 3))];
            bytes[0] = 0x00;
        }

        if (!ImageSignature.IsValid(effectiveFormat, bytes, out _))
        {
            Interlocked.Increment(ref _pendingFrames);
            return Failed($"The downloaded {effectiveFormat} data failed the file check and was not saved; the frame stays in the camera.");
        }

        var downloadTime = stageClock.Elapsed - exposureTime;
        Stage(CaptureStage.Saving, "saving");

        string path;
        string? companionPath = null;
        try
        {
            if (fault == FaultKind.DiskFull)
            {
                throw new IOException("There is not enough space on the disk. [simulated]");
            }

            Directory.CreateDirectory(request.OutputDirectory);
            var safePrefix = PentaxPslrCameraService.SanitizeFileNamePrefix(request.OutputFilePrefix);
            path = await WriteUniqueAsync(request.OutputDirectory, safePrefix, frame.Extension, bytes, ct).ConfigureAwait(false);
            if (companion is not null && request.SaveJpegCompanion)
            {
                try
                {
                    // Like the real service: the companion is a second download, then a second save.
                    Stage(CaptureStage.Downloading, "downloading the JPEG companion");
                    Stage(CaptureStage.Saving, "saving the JPEG companion");
                    companionPath = await WriteUniqueAsync(request.OutputDirectory, safePrefix, "jpg", companion.Bytes, ct).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    // A companion that cannot be saved never fails the capture itself (see CaptureRequest.SaveJpegCompanion).
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Interlocked.Increment(ref _pendingFrames);
            return Failed($"Could not save the image: {ex.Message} The frame stays in the camera.");
        }

        Interlocked.Increment(ref _savedFrames);
        var timings = new CaptureTimings(exposureTime, downloadTime, stageClock.Elapsed - exposureTime - downloadTime);
        Log(CameraLogLevel.Info, $"{Banner}: saved {Path.GetFileName(path)} ({frame.SourceName}); {timings.Describe()}.");
        // Simulator 5.8: every shot takes a little charge (more with the flash), and the status read right after it sees the
        // cells still sagging (TRACE: about 7 counts after a flash shot, recovered after a pause).
        _options.Control.Drain(flashFired ? 0.006 : 0.003);
        var postShotStatus = BuildStatus(RealisticMode ? CurrentExposure(null) : null, batterySag: flashFired ? 7 : 2);
        return new CaptureResult
        {
            Success = true,
            FilePath = path,
            CompanionFilePath = companionPath,
            Timings = timings,
            RawOutput = $"{Banner} capture #{number}",
            Status = postShotStatus,
            SettingOutcomes = [.. shotOutcomes, .. SettingsReadback.Outcomes(sentForReadback, postShotStatus)]
        };
    }

    private (SimulatedFrame? Frame, SimulatedFrame? Companion, string? Refusal) PickFrames(CaptureRequest request, CaptureFileFormat format, byte[]? rendered)
    {
        var offset = _random.Next(0, 1000);
        if (rendered is not null)
        {
            var jpeg = new SimulatedFrame(rendered, "jpg", "rendered");
            if (format == CaptureFileFormat.Jpeg)
            {
                return (jpeg, null, null);
            }

            // RAW: a real sample from the folder if one was provided, otherwise a placeholder of realistic size (see FakeRaw).
            var rawExtension = format == CaptureFileFormat.Pef ? "pef" : "dng";
            var rawFrame = _frames.NextRaw(rawExtension, offset) ?? FakeRaw(rawExtension);
            return (rawFrame, request.SaveJpegCompanion ? jpeg : null, null);
        }

        if (format == CaptureFileFormat.Jpeg)
        {
            return (_frames.NextJpeg(offset), null, null);
        }

        var extension = format == CaptureFileFormat.Pef ? "pef" : "dng";
        var raw = _frames.NextRaw(extension, offset);
        if (raw is null)
        {
            return (null, null, $"{Banner}: no .{extension} sample is available (the built-in frames are JPEG only). " +
                                $"Shoot JPEG, or put a real .{extension} file in the folder named by {SimulationOptions.EnvImages}.");
        }

        return (raw, request.SaveJpegCompanion ? _frames.NextJpeg(offset) : null, null);
    }

    /// <summary>True while a Bulb exposure is open (tests wait for it).</summary>
    internal bool IsBulbExposureOpen => Volatile.Read(ref _bulbEnd) is not null;

    /// <summary>False when the tester pulled the cable before <paramref name="wait"/> was over.</summary>
    private async Task<bool> WaitWithCableAsync(Task wait)
    {
        while (!wait.IsCompleted)
        {
            if (await Task.WhenAny(wait, Task.Delay(50, CancellationToken.None)).ConfigureAwait(false) != wait && LinkDown())
            {
                // The abandoned delay ends by itself; its cancellation is not an error of this shot.
                _ = wait.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default);
                return false;
            }
        }

        await wait.ConfigureAwait(false);
        return !LinkDown();
    }

    /// <summary>The host-timed Bulb wait; false when the cable was pulled during it (review 21 Nov 2026: like the real
    /// service, which watches the camera's volume, the shot then fails at once instead of when the time runs out).</summary>
    private async Task<bool> ExposeBulbAsync(TimeSpan duration, CancellationToken ct)
    {
        using var end = new CancellationTokenSource();
        using var pulled = new CancellationTokenSource();
        Volatile.Write(ref _bulbEnd, end);
        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, end.Token, pulled.Token);
            var wait = DelayAsync(duration, linked.Token);
            while (!wait.IsCompleted)
            {
                if (await Task.WhenAny(wait, Task.Delay(50, CancellationToken.None)).ConfigureAwait(false) != wait && LinkDown())
                {
                    pulled.Cancel();
                    break;
                }
            }

            try
            {
                await wait.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (pulled.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                Log(CameraLogLevel.Warning, $"{Banner}: cable pulled during the Bulb exposure.");
                return false;
            }
            catch (OperationCanceledException) when (end.IsCancellationRequested && !ct.IsCancellationRequested)
            {
                // "Close shutter now": the exposure ends early and the frame is still downloaded and saved.
            }

            return true;
        }
        finally
        {
            Volatile.Write(ref _bulbEnd, null);
        }
    }

    // ---- import ----------------------------------------------------------------------------------------------------

    public async Task<ImportResult> ImportPendingFramesAsync(ImportRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.OutputDirectory))
        {
            return new ImportResult { Success = false, ErrorMessage = "Output directory is required." };
        }

        // Review 20 Nov 2026: like the real service, frames already saved stay in the result when the import is cancelled or a
        // write fails, and an unusable output folder is a failed result rather than an exception.
        var frames = new List<ImportedFrame>();
        try
        {
            await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var number = Interlocked.Increment(ref _importCalls);
                if (LinkDown())
                {
                    return new ImportResult { Success = false, ErrorMessage = NotFoundMessage, LeftInCamera = PendingFrames };
                }

                if (_options.Faults.FailsImport(number))
                {
                    TakeLinkDown("import");
                    return new ImportResult { Success = false, ErrorMessage = PassThroughFailedMessage, LeftInCamera = PendingFrames };
                }

                try
                {
                    Directory.CreateDirectory(request.OutputDirectory);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    return new ImportResult
                    {
                        Success = false, ErrorMessage = $"Cannot use output directory '{request.OutputDirectory}': {ex.Message}", LeftInCamera = PendingFrames
                    };
                }

                var safePrefix = PentaxPslrCameraService.SanitizeFileNamePrefix(request.OutputFilePrefix);
                var toImport = Math.Min(PendingFrames, PentaxPslrCameraService.MaxFramesPerImport);
                for (var i = 0; i < toImport; i++)
                {
                    // A frame stranded in the buffer is rendered from the camera's state at import time (the simulator does not remember
                    // what it was pointed at when it was taken).
                    var bytes = RealisticMode
                        ? await Task.Run(() => FrameRenderer.Render(BuildParameters(CurrentExposure(null), true)), cancellationToken).ConfigureAwait(false)
                        : _frames.NextJpeg(_random.Next(0, 1000)).Bytes;
                    if (!await WaitWithCableAsync(DelayAsync(_options.DownloadBase + _options.DownloadPerMegabyte, cancellationToken)).ConfigureAwait(false))
                    {
                        // ⚠ Hardware-unverified: what a cable pulled during an Import leaves in the camera. The frames not yet saved
                        // are kept here.
                        Log(CameraLogLevel.Warning, $"{Banner}: cable pulled during the import.");
                        return new ImportResult { Success = false, Frames = frames, ErrorMessage = PassThroughFailedMessage, LeftInCamera = PendingFrames };
                    }

                    string path;
                    try
                    {
                        path = await WriteUniqueAsync(request.OutputDirectory, safePrefix, "jpg", bytes, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        return new ImportResult
                        {
                            Success = false, Frames = frames, LeftInCamera = PendingFrames,
                            ErrorMessage = $"A frame was downloaded but could not be saved to '{request.OutputDirectory}': {ex.Message}"
                        };
                    }

                    Interlocked.Decrement(ref _pendingFrames);
                    Interlocked.Increment(ref _savedFrames);
                    frames.Add(new ImportedFrame(frames.Count + 1, path, CaptureFileFormat.Jpeg));
                }

                return new ImportResult { Success = true, Frames = frames, LeftInCamera = PendingFrames, Status = BuildStatus() };
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            return new ImportResult { Success = false, Frames = frames, ErrorMessage = "Cancelled or timed out.", LeftInCamera = PendingFrames };
        }
    }

    public void Dispose()
    {
        _options.Control.BodyShutterPressed -= OnBodyShutter;
        _gate.Dispose();
    }

    // ---- realistic mode: metering, focus, picture parameters ---------------------------------------------------------

    /// <summary>Simulator 5.3: the EV the body keeps for a written value, on its own step (Custom Setting 1 "EV Steps",
    /// MANUAL p.101). TRACE 21 Nov 2026 at 1/2 EV: -0.3 became 0 and +0.3 became +0.5. Rounding up from 0.2 of a step below
    /// fits both, keeps every exact step, and reads the app's tenths (0.3, 0.7) as the thirds they stand for at 1/3 EV.
    /// ⚠ INFERENCE from two values - field check F-3 covers the rest and the 1/3 step.</summary>
    internal string RoundToCameraStep(string ev)
    {
        if (!double.TryParse(ev, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            return ev;
        }

        var step = _options.ExposureCompensationStep;
        var rounded = Math.Clamp(Math.Ceiling(Math.Round(value / step - 0.2, 6)) * step, -2.0, 2.0);
        return PentaxK200D.Camera.Workflow.ExposureAdvisor.FormatCompensation(rounded);
    }

    /// <summary>What the meter reads for the scene the camera is pointed at right now.</summary>
    private double MeteredEv100()
    {
        var s = _options.Control.State;
        var spec = SceneLibrary.Spec(s.Scene);
        return ExposureModel.Meter(_metering, spec.SubjectEv100 + s.AmbientEv, spec.BackgroundEv100 + s.AmbientEv);
    }

    /// <summary>The shutter / aperture / ISO the body would use now: the user's values where the mode honours them, the meter's where it does not.</summary>
    private ExposureModel.Result CurrentExposure(TimeSpan? bulb)
    {
        TryParseShutter(_shutter, out var shutter);
        if (bulb is { } b)
        {
            shutter = Math.Max(0.001, b.TotalSeconds);
        }

        if (!TryParseAperture(_aperture, out var aperture))
        {
            aperture = 5.6;
        }

        if (!LensRingOnA)
        {
            aperture = SimulatorControl.ManualRingAperture;
        }

        if (!int.TryParse(_iso, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iso))
        {
            iso = 100;
        }

        double.TryParse(_exposureCompensation, NumberStyles.Float, CultureInfo.InvariantCulture, out var compensation);
        return ExposureModel.Resolve(ModelMode, shutter <= 0 ? 1.0 / 125 : shutter, aperture, iso, compensation, _aeLockedEv ?? MeteredEv100());
    }

    /// <summary>Runs the autofocus against the scene's focus target and remembers which point it used.</summary>
    private FocusModel.Outcome RunFocus()
    {
        if (!RealisticMode)
        {
            FocusNow();
            return new FocusModel.Outcome(_focusedAfPoint ?? AfPoint.Center, true);
        }

        var s = _options.Control.State;
        var spec = SceneLibrary.Spec(s.Scene);
        var subjectLayer = spec.FocusLayerIsSubject;
        var (u, v) = OrientationMap.SceneToSensor(
            spec.FocusX + (subjectLayer ? s.SubjectX : 0), spec.FocusY + (subjectLayer ? s.SubjectY : 0), _options.Control.ExifOrientation);
        var outcome = FocusModel.Run(_afPointSelect, _selectedAfPoint, u, v, 1.5, _random.NextDouble(), s.AfMissRate);
        _focusedAfPoint = outcome.Point;
        return outcome;
    }

    /// <summary>In AF.S (focus priority) a scene this dark cannot be focused: the body refuses to fire.</summary>
    private bool AfCannotLock()
    {
        var s = _options.Control.State;
        return RealisticMode && EffectiveAfMode == AutoFocusMode.AfS && SceneLibrary.Spec(s.Scene).SubjectEv100 + s.AmbientEv < 3.5;
    }

    /// <summary>Simulator 5.5 (MANUAL p.62-65): in P/Sv/Tv/Av/M/B the built-in flash fires only when the tester has raised it
    /// by hand - writing a flash mode never raises it; Picture and Scene positions in an Auto flash mode pop it up themselves in
    /// low light; Flash OFF never fires; wireless needs a flash this simulator does not have.</summary>
    private bool FlashFires(double subjectEv100)
    {
        if (Dial == ModeDial.FlashOff || _flash == FlashMode.Wireless)
        {
            return false;
        }

        var raised = _options.Control.State.FlashRaised;
        if (ParameterAvailability.IsAutomaticPosition(Dial) && _flash is null or FlashMode.Auto or FlashMode.AutoRedEye)
        {
            return raised || subjectEv100 < 8.5;
        }

        return raised;
    }

    /// <summary>The raw rest byte for the current charge: 157 fresh down to 121 at switch-off (TRACE 21 Nov 2026).</summary>
    private int BatteryRest() => (int)Math.Round(121 + (36 * _options.Control.State.Battery));

    /// <summary>Under load the cells read about 25 counts lower when fresh and about 20 near the end (TRACE).</summary>
    private int BatteryLoadDrop() => (int)Math.Round(20 + (5 * _options.Control.State.Battery));

    private double SubjectEv100Now()
    {
        var s = _options.Control.State;
        return SceneLibrary.Spec(s.Scene).SubjectEv100 + s.AmbientEv;
    }

    private static int? WhiteBalanceKelvin(WhiteBalanceMode mode) => mode switch
    {
        WhiteBalanceMode.Auto => null,
        WhiteBalanceMode.Shade => 7500,
        WhiteBalanceMode.Cloudy => 6500,
        WhiteBalanceMode.FluorescentD => 6500,
        WhiteBalanceMode.FluorescentN => 5000,
        WhiteBalanceMode.FluorescentW => 4200,
        WhiteBalanceMode.Tungsten => 3000,
        _ => 5500                                       // Daylight, Flash, Manual
    };

    private ShotParameters BuildParameters(ExposureModel.Result exposure, bool focusHit)
    {
        var s = _options.Control.State;
        var spec = SceneLibrary.Spec(s.Scene);
        var subjectEv = spec.SubjectEv100 + s.AmbientEv;
        var backgroundEv = spec.BackgroundEv100 + s.AmbientEv;
        var flash = FlashFires(subjectEv);
        var orientation = _options.Control.ExifOrientation;
        var width = Math.Max(96, _options.FrameWidth);
        var height = (int)Math.Round(width * 2 / 3.0);
        double.TryParse(_exposureCompensation, NumberStyles.Float, CultureInfo.InvariantCulture, out var compensation);
        var usesCompensation = Rules.ExposureCompensation.IsSettable;

        return new ShotParameters
        {
            Scene = s.Scene,
            Width = width,
            Height = height,
            Shutter = exposure.Shutter,
            Aperture = exposure.Aperture,
            Iso = exposure.Iso,
            SubjectOverStops = ExposureModel.OverStops(subjectEv, exposure) + (flash ? 1.3 : 0),
            BackgroundOverStops = ExposureModel.OverStops(backgroundEv, exposure),
            FocusHit = focusHit,
            Tripod = s.Tripod,
            Orientation = orientation,
            RollDegrees = s.RollDegrees,
            SubjectX = s.SubjectX,
            SubjectY = s.SubjectY,
            SceneColorTempK = spec.ColorTempK,
            CameraColorTempK = WhiteBalanceKelvin(_whiteBalance),
            Tone = _tone,
            Dust = SensorDefects.Dust(_options.Seed, s.DustSpots),
            HotPixels = SensorDefects.Hot(_options.Seed),
            Seed = (_options.Seed * 100003) + Interlocked.Increment(ref _renderCounter),
            Exif = new ExifInfo(
                orientation, exposure.Shutter, exposure.Aperture, exposure.Iso, usesCompensation ? compensation : 0, ExposureModel.FocalLengthMm, flash,
                _metering switch { AeMetering.Spot => 3, AeMetering.Center => 2, _ => 5 },
                ModelMode switch { ExposureMode.Manual or ExposureMode.Bulb => 1, ExposureMode.AperturePriority => 3, ExposureMode.ShutterPriority => 4, _ => 2 },
                _whiteBalance != WhiteBalanceMode.Auto, _colorSpace == ColorSpace.AdobeRgb, _time.GetLocalNow().DateTime, width, height)
        };
    }

    /// <summary>A RAW file stand-in: a valid TIFF header (so the file check passes) and a marker, padded with deterministic filler to a
    /// realistic size. It is NOT a decodable RAW - the app shows "no preview" for it, which is itself a state worth testing; shoot RAW+JPEG
    /// to get a preview from the companion, or provide real .pef/.dng samples for a decodable file.</summary>
    private SimulatedFrame FakeRaw(string extension)
    {
        var size = Math.Max(64, (int)(_options.RawMegabytes * 1_048_576));
        var bytes = new byte[size];
        byte[] header = [0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00];
        header.CopyTo(bytes, 0);
        var marker = System.Text.Encoding.ASCII.GetBytes("K-Lab camera simulator - placeholder RAW, not decodable. ");
        marker.CopyTo(bytes, header.Length);
        // Filler never contains 0xFF, so a marker scan (the app looks for an embedded JPEG preview inside RAW files) cannot find a false
        // "JPEG" in it: this is a RAW with no readable preview, not a RAW with a corrupt one.
        var state = 0x9E3779B9u ^ (uint)_options.Seed;
        for (var i = header.Length + marker.Length; i < bytes.Length; i++)
        {
            state = (state * 1664525u) + 1013904223u;
            bytes[i] = (byte)((state >> 24) & 0x7F);
        }

        return new SimulatedFrame(bytes, extension, "placeholder-raw");
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------

    private async Task<bool> SimpleAsync(string what, Action change, CancellationToken ct, TimeSpan? delay = null) =>
        await RunAsync(what, delay ?? _options.SettingsDelay, () => false, () => { change(); return true; }, () => false, ct).ConfigureAwait(false);

    /// <summary>Runs one serialised camera operation: waits for the gate, honours cancellation, fails like a lost link while the
    /// link is down, otherwise applies <paramref name="work"/> after the scripted delay.</summary>
    private async Task<T> RunAsync<T>(string what, TimeSpan delay, Func<T> linkDown, Func<T> work, Func<T> cancelled, CancellationToken ct)
    {
        try
        {
            await _gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await DelayAsync(delay, ct).ConfigureAwait(false);
                if (LinkDown())
                {
                    Log(CameraLogLevel.Warning, $"{Banner}: {what} failed - link is down.");
                    return linkDown();
                }

                var result = work();
                Log(CameraLogLevel.Info, $"{Banner}: {what}.");
                return result;
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (OperationCanceledException)
        {
            return cancelled();
        }
    }

    private CameraStatus BuildStatus() => BuildStatus(RealisticMode ? CurrentExposure(null) : null);

    // In realistic mode the "current" values are what the meter and the exposure mode produce for the scene right now (they move with the
    // light); the "set" values stay what the user dialled in. In static mode both are the user's values, as in the first version.
    private CameraStatus BuildStatus(ExposureModel.Result? metered, int batterySag = 0) => new()
    {
        IsConnected = true,
        CameraModel = "K200D",
        FirmwareVersion = "SIM-1.0",
        CurrentShutterSpeed = metered is { } m1 ? ExposureModel.FormatShutter(m1.Shutter) : _shutter,
        CurrentAperture = metered is { } m2 ? ExposureModel.FormatAperture(m2.Aperture) : _aperture,
        CurrentIso = metered is { } m3 ? m3.Iso.ToString(CultureInfo.InvariantCulture) : _iso,
        SetShutterSpeed = _shutter,
        SetAperture = _aperture,
        DriveMode = DescribeDrive(_driveMode),
        AfMode = _afMode == AutoFocusMode.AfS ? "AF.S" : "AF.C",
        ExposureMode = ReportedExposureMode is { } reported ? DescribeExposureMode(reported) : ParameterAvailability.DialName(Dial),
        AfPointSelect = _afPointSelect.ToString(),
        SelectedAfPoint = DescribeAfPoint(_selectedAfPoint),
        FocusedAfPoint = DescribeAfPoint(_focusedAfPoint),
        ExposureModeValue = ReportedExposureMode,
        // Capture-process redesign: the same dial field the real service fills - the tester's dial, never an app write.
        ModeDial = Dial,
        ExposureCompensationEv = double.TryParse(_exposureCompensation, NumberStyles.Float, CultureInfo.InvariantCulture, out var ev) ? ev : null,
        FixedIso = int.TryParse(_iso, NumberStyles.Integer, CultureInfo.InvariantCulture, out var iso) ? iso : null,
        AutoIsoMin = AutoIsoMin,
        AutoIsoMax = AutoIsoMax,
        LensReportsApertureRange = LensRingOnA,
        // Simulator 5.4: reported like the real service does since field-findings block 2. A flash mode never written reads as
        // Auto - the body's own default, which FlashFires treats the same way.
        WhiteBalanceValue = _whiteBalance,
        AeMeteringValue = _metering,
        FlashModeValue = _flash ?? FlashMode.Auto,
        ColorSpaceValue = _colorSpace,
        // Simulator 5.8: the two raw battery bytes, as the real service reads them from 0x168/0x169 (battery stage 3a) - modelled on
        // the field run's NiMH cells: 157/132 fresh, about 121/101 just before switch-off. Never a level: that is the app's job.
        BatteryRestRaw = BatteryRest() - batterySag,
        BatteryLoadRaw = BatteryRest() - batterySag - BatteryLoadDrop(),
        AfPointSelectValue = _afPointSelect,
        JpegImageToneValue = _tone,
        JpegQualityValue = _jpegQuality,
        JpegResolutionValue = _jpegResolution,
        FocusedAfPointValue = _focusedAfPoint,
        AutoFocusModeValue = _afMode,
        DriveModeValue = _driveMode,
        // As the real service: the count of the status dump's buffer mask, 0 when nothing waits.
        PendingBuffers = PendingFrames,
        // Not reported by the real service either (Battery as a level, FreeShotsRemaining stay null): the simulator must not
        // look more capable than the app's real backend.
        RawFields = new Dictionary<string, string>
        {
            ["simulated"] = "true",
            ["exposure compensation"] = _exposureCompensation,
            ["ae lock"] = _aeLocked ? "on" : "off"
        },
        RawText = $"{Banner} - mode dial {Dial}, drive mode {_driveMode}, af mode {_afMode}."
    };

    /// <summary>Same wording as <c>PentaxPslrCameraService.DescribeAfPoint</c> ("Top Left", ..., "Auto" for none).</summary>
    private static string DescribeAfPoint(AfPoint? point) => point switch
    {
        null => "Auto",
        AfPoint.TopLeft => "Top Left",
        AfPoint.TopMid => "Top Mid",
        AfPoint.TopRight => "Top Right",
        AfPoint.FarLeft => "Far Left",
        AfPoint.MidLeft => "Mid Left",
        AfPoint.Center => "Center",
        AfPoint.MidRight => "Mid Right",
        AfPoint.FarRight => "Far Right",
        AfPoint.BottomLeft => "Bottom Left",
        AfPoint.BottomMid => "Bottom Mid",
        AfPoint.BottomRight => "Bottom Right",
        _ => $"0x{(int)point.Value:X}"
    };

    private void FocusNow() => _focusedAfPoint = _afPointSelect == AutoFocusPointSelect.Select && _selectedAfPoint is { } p ? p : AfPoint.Center;

    private bool LinkDown()
    {
        // Simulator 5.8 (field run 21 Nov 2026): with flat cells the K200D does not come up in PC mode at all - "no camera"
        // until the tester replaces the batteries.
        if (_options.Control.State.Battery <= 0)
        {
            _linkWasDown = true;
            return true;
        }

        // The tester can pull the cable (control window / SimulatorControl.LinkDown) until they put it back.
        if (_options.Control.LinkDown)
        {
            _linkWasDown = true;
            return true;
        }

        var down = _linkDownUntil is { } until && _time.GetUtcNow() < until;
        if (_linkWasDown && !down)
        {
            _linkWasDown = false;
            _linkDownUntil = null;
            Log(CameraLogLevel.Info, $"{Banner}: link restored.");
        }

        return down;
    }

    private void TakeLinkDown(string during)
    {
        _linkDownUntil = _time.GetUtcNow() + _options.ReconnectAfter;
        _linkWasDown = true;
        Log(CameraLogLevel.Warning, $"{Banner}: link lost during {during} (scripted).");
    }

    private bool RollsLinkLoss() => _options.Faults.FlakyProbability > 0 && _random.NextDouble() < _options.Faults.FlakyProbability;

    private Task DelayAsync(TimeSpan delay, CancellationToken ct)
    {
        if (_options.SpeedFactor <= 0 || delay <= TimeSpan.Zero)
        {
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        }

        return Task.Delay(TimeSpan.FromTicks((long)(delay.Ticks * _options.SpeedFactor)), _time, ct);
    }

    private void Log(CameraLogLevel level, string message) => LogEmitted?.Invoke(this, new CameraLogEntry(_time.GetLocalNow(), level, message));

    private void Stage(CaptureStage stage, string what) =>
        LogEmitted?.Invoke(this, new CameraLogEntry(_time.GetLocalNow(), CameraLogLevel.Info, $"{Banner}: capture {what}.") { Stage = stage });

    private static CaptureResult Failed(string message) => new() { Success = false, ErrorMessage = message, RawOutput = string.Empty };

    private static bool IsValidIso(string text, out int iso) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out iso) && iso >= IsoMin && iso <= IsoMax;

    /// <summary>Accepts "1/125", "0.5" and "4" (seconds); rejects zero, negatives and text.</summary>
    internal static bool TryParseShutter(string? text, out double seconds)
    {
        seconds = 0;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text))
        {
            return false;
        }

        var slash = text.IndexOf('/');
        if (slash > 0)
        {
            return double.TryParse(text[..slash], NumberStyles.Float, CultureInfo.InvariantCulture, out var numerator)
                   && double.TryParse(text[(slash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var denominator)
                   && numerator > 0 && denominator > 0 && (seconds = numerator / denominator) > 0;
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) && seconds > 0;
    }

    private static bool TryParseAperture(string? text, out double fNumber) =>
        double.TryParse(text?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out fNumber) && fNumber > 0;

    private static string DescribeExposureMode(ExposureMode mode) => mode switch
    {
        ExposureMode.Program => "Program",
        ExposureMode.SensitivityPriority => "Sensitivity Priority",
        ExposureMode.ShutterPriority => "Shutter Priority",
        ExposureMode.AperturePriority => "Aperture Priority",
        ExposureMode.Manual => "Manual",
        ExposureMode.Bulb => "Bulb",
        _ => mode.ToString()
    };

    private static string DescribeDrive(DriveMode mode) => mode switch
    {
        DriveMode.Single => "Single",
        DriveMode.ContinuousHi => "Continuous (Hi)",
        DriveMode.ContinuousLo => "Continuous (Lo)",
        DriveMode.SelfTimer12 => "Self-timer 12 s",
        DriveMode.SelfTimer2 => "Self-timer 2 s",
        DriveMode.Remote => "Remote",
        DriveMode.Remote3 => "Remote (3 s)",
        _ => mode.ToString()
    };

    /// <summary>The real service's write discipline, kept: a ".part" temp file moved into place, never overwriting an existing file.</summary>
    private static async Task<string> WriteUniqueAsync(string directory, string prefix, string extension, byte[] bytes, CancellationToken ct)
    {
        for (var suffix = 0; suffix < 1000; suffix++)
        {
            var fileName = suffix == 0 ? $"{prefix}.{extension}" : $"{prefix}_{suffix}.{extension}";
            var filePath = Path.Combine(directory, fileName);
            if (File.Exists(filePath))
            {
                continue;
            }

            var temp = filePath + ".part";
            try
            {
                await using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
                {
                    await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                }

                File.Move(temp, filePath, overwrite: false);
                return filePath;
            }
            catch (IOException) when (File.Exists(temp) || File.Exists(filePath))
            {
                try { File.Delete(temp); } catch (IOException) { /* best effort */ }
            }
            catch
            {
                // Review 20 Nov 2026: a cancelled or failed write must not leave its .part file behind.
                try { File.Delete(temp); } catch (IOException) { /* best effort */ }
                throw;
            }
        }

        throw new IOException($"Could not find an unused file name for '{prefix}.{extension}' in '{directory}'.");
    }
}
