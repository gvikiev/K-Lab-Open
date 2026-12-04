// These tests check that an exposure mode in CameraSettingsUpdate (obsolete) is never sent or is reported as skipped.
#pragma warning disable CS0618
using Pentax.Pslr.Diagnostics;
using PentaxK200D.Camera.Services;
using PentaxK200D.Camera.Simulation;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests.Simulation;

/// <summary>
/// Capture-process redesign, simulator 5.10: one table of cases (dial position x what the app asks for) driven through the
/// real <see cref="PentaxPslrCameraService"/> on <see cref="K200dProtocolFake"/> and through <see cref="SimulatedCameraService"/>.
/// The decisions must match: the same settings skipped, with the same field, value and reason, in the same order, and the
/// same settings actually written. This pins "the simulator is neither more capable nor more obliging than the camera" for
/// everything the field run showed (AGENTS.md). Readback outcomes are not compared here: the fake's status buffer does not
/// follow writes, so on the real path every written value reads back as "ignored" - the EV rounding has its own case below.
/// </summary>
public sealed class CameraSimulatorConformanceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "k200d-conformance-" + Guid.NewGuid().ToString("N"));

    public CameraSimulatorConformanceTests() => PentaxPslrCameraService.TransientReconnectDelay = TimeSpan.FromMilliseconds(5);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>Wire value the real body reports for each dial position (TRACE + pkTriggerCord, see ToModeDial).</summary>
    public static TheoryData<ModeDial, uint> Dials => new()
    {
        { ModeDial.AutoPicture, 1 },
        { ModeDial.Program, 0 },
        { ModeDial.SensitivityPriority, 15 },
        { ModeDial.ShutterPriority, 4 },
        { ModeDial.AperturePriority, 5 },
        { ModeDial.Manual, 8 },
        { ModeDial.Bulb, 9 },
    };

    private static readonly CameraSettingsUpdate EverythingAtOnce = new()
    {
        ExposureMode = ExposureMode.Manual,
        JpegImageTone = JpegImageTone.Vibrant,
        JpegQuality = JpegQuality.OneStar,
        JpegResolution = JpegResolution.SixMegapixel,
        ShutterSpeed = "1/250",
        Aperture = "8",
        Iso = "400",
        ExposureCompensation = "+0.5",
        WhiteBalance = WhiteBalanceMode.Daylight,
        AeMetering = AeMetering.Center,
        AutoFocusMode = AutoFocusMode.AfC,
        DriveMode = DriveMode.ContinuousHi,
        FlashMode = FlashMode.Manual,
        ColorSpace = ColorSpace.AdobeRgb,
    };

    /// <summary>The setting writes the real service put on the wire, as outcome field names.</summary>
    private static readonly Dictionary<byte, string> WriteField = new()
    {
        // Command numbers as named in Pentax.Pslr's PslrSession (group 0x18).
        [0x13] = "JPEG quality", [0x14] = "JPEG size", [0x1B] = "Picture tone", [0x16] = "Shutter", [0x17] = "Aperture", [0x15] = "ISO", [0x18] = "EV",
        [0x10] = "White balance", [0x03] = "Metering", [0x05] = "AF mode", [0x1C] = "Drive mode", [0x04] = "Flash", [0x23] = "Color space",
    };

    private static PentaxPslrCameraService RealService(K200dProtocolFake fake) =>
        new(new FixedOptions(), NullPslrTracer.Instance, () => fake, null);

    private static SimulatedCameraService Simulator(ModeDial dial) => new(new SimulationOptions
    {
        SpeedFactor = 0,
        Rendering = RenderingMode.Static,
        Control = new SimulatorControl { Dial = dial },
    });

    private static IEnumerable<(string Field, string Sent, SettingOutcomeKind Kind, string? Reason)> Skipped(IEnumerable<SettingOutcome> outcomes) =>
        outcomes.Where(o => o.Kind == SettingOutcomeKind.Skipped).Select(o => (o.Field, o.Sent, o.Kind, o.Reason));

    [Theory]
    [MemberData(nameof(Dials))]
    public async Task ApplySkipsTheSameSettingsAsTheRealService(ModeDial dial, uint wire)
    {
        var fake = new K200dProtocolFake().WithDial(wire);
        var real = await RealService(fake).ApplySettingsAsync(EverythingAtOnce);
        using var simulator = Simulator(dial);
        var simulated = await simulator.ApplySettingsAsync(EverythingAtOnce);

        Assert.True(real.Success, real.ErrorMessage);
        Assert.True(simulated.Success, simulated.ErrorMessage);
        Assert.Equal(dial, real.Status!.ModeDial);
        Assert.Equal(Skipped(real.SettingOutcomes), Skipped(simulated.SettingOutcomes));
        if (dial == ModeDial.AutoPicture)
        {
            // Guard against both sides agreeing on nothing: Auto Picture sets exposure and AF itself.
            Assert.Contains(simulated.SettingOutcomes, o => o.Field == "Shutter" && o.Kind == SettingOutcomeKind.Skipped);
            Assert.Contains(simulated.SettingOutcomes, o => o.Field == "AF mode" && o.Kind == SettingOutcomeKind.Skipped);
        }

        // What the real service wrote is exactly what the simulator did not skip (the mode is never written by either).
        var written = fake.Commands.Where(c => c.Group == 0x18 && WriteField.ContainsKey(c.Number)).Select(c => WriteField[c.Number]).ToHashSet();
        var simulatorKept = WriteField.Values.Except(simulated.SettingOutcomes.Where(o => o.Kind == SettingOutcomeKind.Skipped).Select(o => o.Field)).ToHashSet();
        Assert.Equal(written.Order(), simulatorKept.Order());
        Assert.DoesNotContain(fake.Commands, c => c.Group == 0x18 && c.Number == 0x01);
    }

    [Theory]
    [MemberData(nameof(Dials))]
    public async Task ACaptureSendsTheSameSettingsAsTheRealService(ModeDial dial, uint wire)
    {
        if (dial == ModeDial.Bulb)
        {
            return;     // a plain shot in B is refused by both before anything is sent (its own tests cover that)
        }

        var request = new CaptureRequest
        {
            OutputDirectory = _folder, ShutterSpeed = "1/250", Aperture = "8", Iso = "400", FileFormat = CaptureFileFormat.Jpeg
        };
        var fake = new K200dProtocolFake().WithDial(wire);
        fake.FrameBitAfterPress = 0x1;
        await RealService(fake).CaptureAsync(request);
        using var simulator = Simulator(dial);
        var simulated = await simulator.CaptureAsync(request);

        Assert.True(simulated.Success, simulated.ErrorMessage);
        var written = fake.Commands.Where(c => c.Group == 0x18 && c.Number is 0x15 or 0x16 or 0x17).Select(c => WriteField[c.Number]).ToHashSet();
        var simulatorSkipped = simulated.SettingOutcomes.Where(o => o.Kind == SettingOutcomeKind.Skipped).Select(o => o.Field).ToHashSet();
        Assert.Equal(new[] { "Aperture", "ISO", "Shutter" }.Except(simulatorSkipped).Order(), written.Order());
    }

    [Fact]
    public async Task BothReportTheEvTheCameraRoundedTo()
    {
        // TRACE 21 Nov 2026 (1/2 EV steps): +0.3 written, +0.5 held.
        var fake = new K200dProtocolFake().WithDial(0);
        fake.Put(0x3C, 5);
        var real = await RealService(fake).ApplySettingsAsync(new CameraSettingsUpdate { ExposureCompensation = "+0.3" });
        using var simulator = Simulator(ModeDial.Program);
        var simulated = await simulator.ApplySettingsAsync(new CameraSettingsUpdate { ExposureCompensation = "+0.3" });

        var realEv = Assert.Single(real.SettingOutcomes, o => o.Field == "EV");
        var simulatedEv = Assert.Single(simulated.SettingOutcomes, o => o.Field == "EV");
        Assert.Equal(realEv, simulatedEv);
        Assert.Equal(SettingOutcomeKind.Rounded, simulatedEv.Kind);
    }

    private sealed class FixedOptions : ICameraConnectionOptionsProvider
    {
        public CameraConnectionOptions GetCurrent() => new() { TimeoutSeconds = 15, OutputDirectory = Path.GetTempPath() };
    }
}

/// <summary>Simulator 5.3 / 5.7 / 5.9: EV on the camera's step, the auto-ISO range, AF.S without AF, timings.</summary>
public sealed class SimulatorCameraBehaviourTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "k200d-sim-behaviour-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("+0.3", 0.5, "+0.5")]     // TRACE
    [InlineData("-0.3", 0.5, "0.0")]      // TRACE
    [InlineData("+0.5", 0.5, "+0.5")]
    [InlineData("-1.0", 0.5, "-1.0")]
    [InlineData("+2.0", 0.5, "+2.0")]
    [InlineData("+0.3", 1.0 / 3, "+0.3")]
    [InlineData("+0.7", 1.0 / 3, "+0.7")]
    [InlineData("-0.3", 1.0 / 3, "-0.3")]
    [InlineData("+1.0", 1.0 / 3, "+1.0")]
    public async Task EvIsKeptOnTheCamerasStep(string written, double step, string held)
    {
        using var camera = new SimulatedCameraService(new SimulationOptions
        {
            SpeedFactor = 0, Rendering = RenderingMode.Static, ExposureCompensationStep = step
        });

        var result = await camera.ApplySettingsAsync(new CameraSettingsUpdate { ExposureCompensation = written });

        Assert.Equal(held, camera.RoundToCameraStep(written));
        Assert.Equal(double.Parse(held, System.Globalization.CultureInfo.InvariantCulture), result.Status!.ExposureCompensationEv!.Value, 3);
    }

    [Fact]
    public void TheEvStepComesFromTheEnvironment()
    {
        Assert.Equal(0.5, SimulationOptions.FromEnvironment(_ => null).ExposureCompensationStep);
        Assert.Equal(1.0 / 3, SimulationOptions.FromEnvironment(n => n == SimulationOptions.EnvEvStep ? "third" : null).ExposureCompensationStep, 6);
        Assert.Throws<FormatException>(() => SimulationOptions.FromEnvironment(n => n == SimulationOptions.EnvEvStep ? "quarter" : null));
    }

    [Fact]
    public async Task TheStatusCarriesTheDefaultAutoIsoRange_AndAWrittenIsoLeavesIt()
    {
        using var camera = new SimulatedCameraService(new SimulationOptions { SpeedFactor = 0, Rendering = RenderingMode.Static });

        var result = await camera.ApplySettingsAsync(new CameraSettingsUpdate { Iso = "800" });

        Assert.Equal(800, result.Status!.FixedIso);
        Assert.Equal(100, result.Status.AutoIsoMin);   // MANUAL p.83: [ISO 100-400] by default
        Assert.Equal(400, result.Status.AutoIsoMax);
    }

    [Fact]
    public async Task AfSWithoutAfBeforeTheShotThatMissesFocus_FiresNothing_WithTheRealServicesText()
    {
        var control = new SimulatorControl { Dial = ModeDial.AutoPicture, AfMissRate = 1 };
        using var camera = new SimulatedCameraService(new SimulationOptions { SpeedFactor = 0, Rendering = RenderingMode.Realistic, Control = control });

        var result = await camera.CaptureAsync(new CaptureRequest
        {
            OutputDirectory = _folder, FileFormat = CaptureFileFormat.Jpeg, AutoFocusBeforeShot = false
        });

        Assert.False(result.Success);
        Assert.Equal(CameraErrorText.NoFrame(ModeDial.AutoPicture, AutoFocusMode.AfS, autoFocusBeforeShot: false), result.ErrorMessage);
        Assert.Equal(CameraFailureKind.Refused, CameraFailureClassifier.Classify(result.ErrorMessage));
        Assert.Equal(0, camera.PendingFrames);   // no frame was taken, so none waits in the buffer
    }

    [Fact]
    public void TheExposureOverheadFollowsTheFieldRun() =>
        Assert.Equal(TimeSpan.FromMilliseconds(750), new SimulationOptions().ExposureOverhead);
}
