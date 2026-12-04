// These tests check that an exposure mode in CameraSettingsUpdate (obsolete) is never sent or is reported as skipped.
#pragma warning disable CS0618
using Pentax.Pslr.Diagnostics;
using PentaxK200D.Camera.Services;
using PentaxK200D.Core.Configuration;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests;

/// <summary>Capture-process redesign, stage D: the camera service reads the body first, sends only what the dial's mode
/// uses, never writes the exposure mode, keeps the auto-ISO range, reports per-setting outcomes, and reconnects once after
/// a CHECK CONDITION instead of losing the frame. Driven through <see cref="K200dProtocolFake"/>.</summary>
public sealed class CaptureServiceStageDTests : IDisposable
{
    private const byte Settings = 0x18;
    private const byte SetIso = 0x15;
    private const byte SetShutter = 0x16;
    private const byte SetAperture = 0x17;
    private const byte SetExposureMode = 0x01;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "k200d-stage-d-" + Guid.NewGuid().ToString("N"));

    public CaptureServiceStageDTests() => PentaxPslrCameraService.TransientReconnectDelay = TimeSpan.FromMilliseconds(5);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static PentaxPslrCameraService Service(K200dProtocolFake fake) =>
        new(new FixedOptions(), NullPslrTracer.Instance, () => fake, null);

    private CaptureRequest Shot(string? shutter = "1/125", string? aperture = "8", string? iso = "400") => new()
    {
        OutputDirectory = _folder, ShutterSpeed = shutter, Aperture = aperture, Iso = iso, FileFormat = CaptureFileFormat.Jpeg
    };

    private CaptureRequest ShotWithAutofocus() => new()
    {
        OutputDirectory = _folder, ShutterSpeed = "1/125", Aperture = "8", Iso = "400", FileFormat = CaptureFileFormat.Jpeg,
        AutoFocusBeforeShot = true
    };

    private static IEnumerable<(byte Group, byte Number, uint[] Args)> SettingWrites(K200dProtocolFake fake, byte number) =>
        fake.Commands.Where(c => c.Group == Settings && c.Number == number);

    [Fact]
    public async Task InAutoPictureTheShotSendsNoShutterApertureOrIso()
    {
        var fake = new K200dProtocolFake().WithDial(1);
        fake.FrameBitAfterPress = 0x1;

        await Service(fake).CaptureAsync(Shot());

        Assert.Empty(SettingWrites(fake, SetShutter));
        Assert.Empty(SettingWrites(fake, SetAperture));
        Assert.Empty(SettingWrites(fake, SetIso));
        Assert.Contains(fake.Commands, c => c.Group == 0x10 && c.Number == 0x05 && c.Args is [2]);   // the shot itself still goes
    }

    [Fact]
    public async Task InManualEverythingIsSentAfterAStatusReadAndIsoKeepsTheAutoRange()
    {
        var fake = new K200dProtocolFake().WithDial(8);
        fake.FrameBitAfterPress = 0x1;

        await Service(fake).CaptureAsync(Shot());

        var iso = Assert.Single(SettingWrites(fake, SetIso));
        Assert.Equal([400u, 100u, 1600u], iso.Args);                 // not 400, 0, 0 any more
        Assert.Equal([1u, 125u], Assert.Single(SettingWrites(fake, SetShutter)).Args);
        Assert.Single(SettingWrites(fake, SetAperture));

        // A full-status read comes after the handshake and before the first setting write.
        var firstWrite = fake.Commands.FindIndex(c => c.Group == Settings);
        var lastConnect = fake.Commands.FindLastIndex(c => c.Group == 0x10 && c.Number == 0x0A && c.Args is [1]);
        Assert.Contains(fake.Commands.Skip(lastConnect + 2).Take(firstWrite - lastConnect - 2), c => c.Group == 0x00 && c.Number == 0x08);
    }

    [Fact]
    public async Task InAvTheShutterIsSkippedButApertureAndIsoGo()
    {
        var fake = new K200dProtocolFake().WithDial(5);
        fake.FrameBitAfterPress = 0x1;

        await Service(fake).CaptureAsync(Shot());

        Assert.Empty(SettingWrites(fake, SetShutter));
        Assert.Single(SettingWrites(fake, SetAperture));
        Assert.Single(SettingWrites(fake, SetIso));
    }

    /// <summary>Audit 29 Nov 2026 K2: a plain full press while the body reports Bulb wedges the K200D (14 Nov 2026).</summary>
    [Theory]
    [InlineData(9u)]
    [InlineData(12u)]
    public async Task TheDialTurnedToBulbDuringAutofocusGetsNoFullPress(uint bulbWire)
    {
        var fake = new K200dProtocolFake().WithDial(8);
        fake.AfterHalfPress = f => f.WithDial(bulbWire);

        var result = await Service(fake).CaptureAsync(ShotWithAutofocus());

        Assert.Contains(fake.Commands, c => c.Group == 0x10 && c.Number == 0x05 && c.Args is [1]);
        Assert.DoesNotContain(fake.Commands, c => c.Group == 0x10 && c.Number == 0x05 && c.Args is [2]);
        Assert.False(result.Success);
        Assert.Contains("dial is on B (Bulb)", result.ErrorMessage);
        Assert.NotEqual(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(result.ErrorMessage));
    }

    [Fact]
    public async Task AShotWithAutofocusReadsTheStatusBetweenTheHalfAndTheFullPress()
    {
        var fake = new K200dProtocolFake().WithDial(8);
        fake.FrameBitAfterPress = 0x1;

        await Service(fake).CaptureAsync(ShotWithAutofocus());

        var half = fake.Commands.FindIndex(c => c.Group == 0x10 && c.Number == 0x05 && c.Args is [1]);
        var full = fake.Commands.FindIndex(c => c.Group == 0x10 && c.Number == 0x05 && c.Args is [2]);
        Assert.True(half >= 0 && full > half);
        Assert.Equal((0x00, 0x08), ((int)fake.Commands[full - 1].Group, (int)fake.Commands[full - 1].Number));
    }

    [Fact]
    public async Task ACheckConditionAfterThePressReconnectsAndFindsTheFrame()
    {
        var fake = new K200dProtocolFake().WithDial(8);
        fake.FrameBitAfterPress = 0x1;
        fake.FailOnceAfterPress = (0x02, 0x00, "SCSI command failed with status 0x02 (sense: 00).");

        var result = await Service(fake).CaptureAsync(Shot());

        Assert.Equal(2, fake.Connects);
        // After the reconnect the service went on to download buffer #0 (the fake refuses the download itself).
        var reconnect = fake.Commands.FindLastIndex(c => c.Group == 0x00 && c.Number == 0x04);
        Assert.Contains(fake.Commands.Skip(reconnect), c => c.Group == 0x02 && c.Number == 0x01);
        Assert.False(result.Success);
        Assert.DoesNotContain("SCSI command failed", result.ErrorMessage);
    }

    [Fact]
    public async Task ACheckConditionWithNoFrameAfterTheReconnectIsNotALostLink()
    {
        var fake = new K200dProtocolFake().WithDial(8);
        fake.FailOnceAfterPress = (0x02, 0x00, "SCSI command failed with status 0x02 (sense: 00).");

        var result = await Service(fake).CaptureAsync(Shot());

        Assert.Equal(CameraErrorText.LinkHiccupNoFrame, result.ErrorMessage);
        Assert.NotEqual(CameraFailureKind.LinkLost, CameraFailureClassifier.Classify(result.ErrorMessage));
    }

    [Fact]
    public async Task NoFrameNamesTheDialAsItIsAfterTheShot_NotAsItWasBefore()
    {
        // The dial is turned to Auto Picture during the shot and nothing lands: the reason comes from a fresh status read.
        var fake = new K200dProtocolFake().WithDial(8);
        fake.AfterPress = f => f.WithDial(1);
        var poll = PentaxPslrCameraService.BufferPollInterval;
        PentaxPslrCameraService.BufferPollInterval = TimeSpan.FromMilliseconds(1);   // the 100 polls for a frame that never lands

        CaptureResult result;
        try
        {
            result = await Service(fake).CaptureAsync(Shot());
        }
        finally
        {
            PentaxPslrCameraService.BufferPollInterval = poll;
        }

        Assert.False(result.Success);
        Assert.Contains("In Auto Picture the camera probably could not focus", result.ErrorMessage);
        Assert.Equal(CameraFailureKind.Refused, CameraFailureClassifier.Classify(result.ErrorMessage));
    }

    [Fact]
    public async Task ApplyNeverWritesTheModeAndReportsWhatItSkipped()
    {
        var fake = new K200dProtocolFake().WithDial(1);

        var result = await Service(fake).ApplySettingsAsync(new CameraSettingsUpdate
        {
            ExposureMode = ExposureMode.Manual, ShutterSpeed = "1/125", DriveMode = DriveMode.ContinuousHi
        });

        Assert.True(result.Success);
        Assert.Empty(SettingWrites(fake, SetExposureMode));
        Assert.Empty(SettingWrites(fake, SetShutter));
        Assert.Single(SettingWrites(fake, 0x1C));                     // drive is settable in Auto Picture
        Assert.Contains(result.SettingOutcomes, o => o.Field == "Exposure mode" && o.Kind == SettingOutcomeKind.Skipped);
        Assert.Contains(result.SettingOutcomes, o => o.Field == "Shutter" && o.Kind == SettingOutcomeKind.Skipped && !string.IsNullOrEmpty(o.Reason));
    }

    [Fact]
    public async Task ApplyReportsTheCamerasRoundedEv()
    {
        var fake = new K200dProtocolFake().WithDial(0);
        fake.Put(0x3C, 5);                                            // the body holds +0.5 (TRACE: +0.3 written)

        var result = await Service(fake).ApplySettingsAsync(new CameraSettingsUpdate { ExposureCompensation = "+0.3" });

        var ev = Assert.Single(result.SettingOutcomes, o => o.Field == "EV");
        Assert.Equal(SettingOutcomeKind.Rounded, ev.Kind);
        Assert.Equal("+0.5", ev.Reported);
        Assert.Contains("→ +0.5", ev.Describe());
    }

    [Fact]
    public async Task ApplySendsIsoWithTheAutoRange()
    {
        var fake = new K200dProtocolFake().WithDial(0);

        await Service(fake).ApplySettingsAsync(new CameraSettingsUpdate { Iso = "800" });

        Assert.Equal([800u, 100u, 1600u], Assert.Single(SettingWrites(fake, SetIso)).Args);
    }

    [Theory]
    [InlineData(ModeDial.AutoPicture, null, false, "could not")]
    [InlineData(ModeDial.Program, AutoFocusMode.AfS, false, "AF.S")]
    [InlineData(ModeDial.Program, AutoFocusMode.AfS, true, "menu")]
    [InlineData(ModeDial.Manual, AutoFocusMode.AfC, false, "menu")]
    public void TheNoFrameMessageNamesTheLikelyReasonAndStaysARefusal(ModeDial dial, AutoFocusMode? af, bool afFirst, string expected)
    {
        var message = CameraErrorText.NoFrame(dial, af, afFirst);

        Assert.StartsWith(CameraErrorText.NoFramePrefix, message);
        Assert.Contains(expected, message);
        Assert.Equal(CameraFailureKind.Refused, CameraFailureClassifier.Classify(message));
    }

    private sealed class FixedOptions : ICameraConnectionOptionsProvider
    {
        public CameraConnectionOptions GetCurrent() => new() { TimeoutSeconds = 15, OutputDirectory = Path.GetTempPath() };
    }
}
