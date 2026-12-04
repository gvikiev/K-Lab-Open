using PentaxK200D.Camera.Services;
using PentaxK200D.Camera.Simulation;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests.Simulation;

/// <summary>Capture-process plan, simulator 5.5 / 5.6 / 5.8: the built-in flash raised by hand and its sync speed, a lens ring
/// off A, the cells (raw battery bytes, sag after a shot, cut-off), and the transient SCSI 0x02 fault.</summary>
public sealed class SimulatorBodyTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "k200d-sim-body-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static (SimulatedCameraService Camera, List<string> Log) Start(SimulatorControl control, RenderingMode rendering = RenderingMode.Realistic,
        FaultScript? faults = null)
    {
        var camera = new SimulatedCameraService(new SimulationOptions
        {
            SpeedFactor = 0, Rendering = rendering, FrameWidth = 96, Control = control, Faults = faults ?? FaultScript.None
        });
        var log = new List<string>();
        camera.LogEmitted += (_, e) => { lock (log) { log.Add(e.Message); } };
        return (camera, log);
    }

    private CaptureRequest Shot(string? shutter = null) => new()
    {
        OutputDirectory = _folder, FileFormat = CaptureFileFormat.Jpeg, ShutterSpeed = shutter, AutoFocusBeforeShot = true
    };

    // ---- 5.5 flash ------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task InManualAWrittenFlashModeDoesNotRaiseTheFlash()
    {
        var (camera, log) = Start(new SimulatorControl { Dial = ModeDial.Manual });
        using var _ = camera;
        await camera.SetFlashModeAsync(FlashMode.Manual);

        var result = await camera.CaptureAsync(Shot("1/1000"));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.DoesNotContain(log, l => l.Contains("flash fired", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, "1/180")]
    [InlineData(FlashMode.TrailingCurtain, "1/90")]
    public async Task ARaisedFlashLimitsAFasterShutterToTheSyncSpeed(FlashMode? mode, string sync)
    {
        var (camera, log) = Start(new SimulatorControl { Dial = ModeDial.Manual, FlashRaised = true });
        using var _ = camera;
        if (mode is { } m)
        {
            await camera.SetFlashModeAsync(m);
        }

        var result = await camera.CaptureAsync(Shot("1/1000"));

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Contains(log, l => l.Contains($"shutter limited to the {sync} s sync speed", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AShutterAtOrBelowSyncIsLeftAlone()
    {
        var (camera, log) = Start(new SimulatorControl { Dial = ModeDial.Manual, FlashRaised = true });
        using var _ = camera;

        await camera.CaptureAsync(Shot("1/125"));

        Assert.DoesNotContain(log, l => l.Contains("sync speed", StringComparison.Ordinal));
    }

    // ---- 5.6 lens ring --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task ALensRingOffAReportsNoApertureRange_AndTheApertureIsSkipped()
    {
        var (camera, _) = Start(new SimulatorControl { Dial = ModeDial.Manual, LensRing = LensApertureRing.Manual }, RenderingMode.Static);
        using var __ = camera;

        var result = await camera.ApplySettingsAsync(new CameraSettingsUpdate { Aperture = "4" });

        Assert.False(result.Status!.LensReportsApertureRange);
        var aperture = Assert.Single(result.SettingOutcomes, o => o.Field == "Aperture");
        Assert.Equal(SettingOutcomeKind.Skipped, aperture.Kind);
        Assert.Equal(ModeDial.Manual, result.Status.ModeDial);          // the dial is still reported as it is
    }

    [Fact]
    public async Task WithTheRingOffA_MKeepsTheTypedShutter_ButPMetersAsAv()
    {
        // MANUAL p.230: Av "even if the mode dial is at Picture, Scene, P, Sv or Tv" - not in M or B (the same rule as the app's table).
        var control = new SimulatorControl { Dial = ModeDial.Manual, LensRing = LensApertureRing.Manual };
        var (camera, _) = Start(control);
        using var __ = camera;
        await camera.ApplySettingsAsync(new CameraSettingsUpdate { ShutterSpeed = "1/1000" });

        var inM = await camera.GetStatusAsync();
        control.Dial = ModeDial.Program;
        var inP = await camera.GetStatusAsync();

        Assert.Equal("1/1000", inM.CurrentShutterSpeed);
        Assert.NotEqual("1/1000", inP.CurrentShutterSpeed);
        Assert.Equal("8", inP.CurrentAperture);                   // the ring's aperture in both
    }

    // ---- 5.8 battery and faults -----------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1.0, 157, 132)]    // fresh NiMH (TRACE)
    [InlineData(0.5, 139, 117)]
    [InlineData(0.05, 123, 103)]   // near switch-off (TRACE: about 121 / 101)
    public async Task TheStatusCarriesTheRawBatteryBytesForTheCharge(double charge, int rest, int load)
    {
        var (camera, _) = Start(new SimulatorControl { Battery = charge }, RenderingMode.Static);
        using var __ = camera;

        var status = await camera.GetStatusAsync();

        Assert.Equal(rest, status.BatteryRestRaw);
        Assert.Equal(load, status.BatteryLoadRaw);
        Assert.Null(status.Battery);                                     // never a level - that is the app's job
    }

    [Fact]
    public async Task TheStatusAfterAShotSagsAndAShotTakesCharge()
    {
        var control = new SimulatorControl();
        var (camera, _) = Start(control, RenderingMode.Static);
        using var __ = camera;

        var result = await camera.CaptureAsync(Shot());
        var rested = await camera.GetStatusAsync();

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(control.Battery < 1.0);
        Assert.True(result.Status!.BatteryRestRaw < rested.BatteryRestRaw);
    }

    [Fact]
    public async Task FlatCellsTakeTheCameraOffUsbUntilTheBatteriesAreReplaced()
    {
        var control = new SimulatorControl { Battery = 0 };
        var (camera, _) = Start(control, RenderingMode.Static);
        using var __ = camera;

        var off = await camera.GetStatusAsync();
        control.ReplaceBatteries();
        var on = await camera.GetStatusAsync();

        Assert.False(off.IsConnected);
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(off.RawText));
        Assert.Contains("No Pentax camera found", off.RawText);
        Assert.True(on.IsConnected);
        Assert.Equal(157, on.BatteryRestRaw);
    }

    [Fact]
    public async Task ABatteryCutoffAtThePressShootsNothing_AndLeavesTheCameraGone()
    {
        var control = new SimulatorControl();
        var (camera, _) = Start(control, RenderingMode.Static, FaultScript.Parse("batterycutoff@1"));
        using var __ = camera;

        var shot = await camera.CaptureAsync(Shot());
        var status = await camera.GetStatusAsync();

        Assert.False(shot.Success);
        Assert.Equal(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(shot.ErrorMessage));
        Assert.Equal(0, camera.PendingFrames);
        Assert.Equal(0, control.Battery);
        Assert.False(status.IsConnected);
    }

    [Fact]
    public async Task ATransientScsi0x02IsRecoveredAndTheFrameSaved()
    {
        var (camera, log) = Start(new SimulatorControl(), RenderingMode.Static, FaultScript.Parse("transientscsi@1"));
        using var __ = camera;

        var shot = await camera.CaptureAsync(Shot());

        Assert.True(shot.Success, shot.ErrorMessage);
        Assert.True(File.Exists(shot.FilePath));
        Assert.Contains(log, l => l.Contains("SCSI command failed with status 0x02", StringComparison.Ordinal));
        Assert.Contains(log, l => l.Contains("after the reconnect - downloading it", StringComparison.Ordinal));
    }

    [Fact]
    public void TheNewFaultsAndBodySettingsParse()
    {
        Assert.Equal(FaultKind.TransientScsi, FaultScript.Parse("transientscsi@2").ForCapture(2));
        Assert.Equal(FaultKind.BatteryCutoff, FaultScript.Parse("batterycutoff@3").ForCapture(3));

        var control = SimulatorControl.FromEnvironment(name => name switch
        {
            SimulatorControl.EnvFlashRaised => "1",
            SimulatorControl.EnvLensRing => "manual",
            SimulatorControl.EnvBattery => "0.25",
            _ => null
        });
        Assert.True(control.FlashRaised);
        Assert.Equal(LensApertureRing.Manual, control.LensRing);
        Assert.Equal(0.25, control.Battery);
        Assert.Throws<FormatException>(() => SimulatorControl.FromEnvironment(n => n == SimulatorControl.EnvLensRing ? "half" : null));
    }
}
