using PentaxK200D.Camera.Simulation;
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;
using Xunit;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>Capture-process redesign, stage E: what a disabled tile or field says, and the simulator's single setters and
/// Moving Object AF behaving like the body.</summary>
public sealed class AvailabilityTextTests
{
    private static ParameterRules Rules(ModeDial dial, bool lens = true) => ParameterAvailability.For(new BodyState(dial, lens));

    [Fact]
    public void TheTileNamesWhoDecidesAndTheDialPosition()
    {
        Assert.Equal("set by camera (Auto Picture)", AvailabilityText.Chip(Rules(ModeDial.AutoPicture).ShutterSpeed, ModeDial.AutoPicture));
        Assert.Equal("set by camera (Av)", AvailabilityText.Chip(Rules(ModeDial.AperturePriority).ShutterSpeed, ModeDial.AperturePriority));
        Assert.Equal("n/a in M", AvailabilityText.Chip(Rules(ModeDial.Manual).ExposureCompensation, ModeDial.Manual));
        Assert.Equal("aperture ring not on A", AvailabilityText.Chip(Rules(ModeDial.Manual, lens: false).Aperture, ModeDial.Manual));
    }

    [Fact]
    public void AValueNobodyHasCheckedSaysSo_OnTheTileAndUnderTheField()
    {
        var iso = Rules(ModeDial.AutoPicture).Iso;   // the plan's "?" in Picture modes
        Assert.Equal(Availability.Unverified, iso.Availability);
        Assert.Equal("not checked (Auto Picture)", AvailabilityText.Chip(iso, ModeDial.AutoPicture));
        Assert.Equal("not checked yet", AvailabilityText.FieldHint(iso));
        Assert.Equal("set by camera", AvailabilityText.FieldHint(Rules(ModeDial.AutoPicture).ShutterSpeed));
        Assert.Equal("not in this mode", AvailabilityText.FieldHint(Rules(ModeDial.Bulb).ExposureCompensation));
    }

    [Theory]
    [InlineData(ModeDial.Program, ExposureMode.Program)]
    [InlineData(ModeDial.Manual, ExposureMode.Manual)]
    [InlineData(ModeDial.Bulb, ExposureMode.Bulb)]
    [InlineData(ModeDial.AutoPicture, null)]
    [InlineData(ModeDial.Unknown, null)]
    public void TheDialGivesTheExposureModeWhenTheLinkIsLost(ModeDial dial, ExposureMode? expected)
    {
        // The advice falls back to this while a lost link leaves the status without a mode (lost-link screenshot, 21 Nov 2026).
        Assert.Equal(expected, ParameterAvailability.ExposureModeOf(dial));
        if (ParameterAvailability.ExposureModeOf(dial) is { } mode)
        {
            Assert.DoesNotContain("turn the mode dial", ExposureAdvisor.Advise(1.0, mode, 1.0 / 60, 0, 100)!.Text);
        }
    }

    [Fact]
    public async Task ASingleSetterInAutoPictureIsTakenAndIgnored_LikeTheBody()
    {
        using var camera = new SimulatedCameraService(new SimulationOptions
        {
            SpeedFactor = 0, Rendering = RenderingMode.Static, Control = new SimulatorControl { Dial = ModeDial.AutoPicture }
        });

        Assert.True(await camera.SetAutoFocusModeAsync(AutoFocusMode.AfC));   // S1 = OK
        Assert.True(await camera.SetWhiteBalanceAsync(WhiteBalanceMode.Tungsten));
        var status = await camera.GetStatusAsync();

        Assert.Equal(AutoFocusMode.AfS, status.AutoFocusModeValue);
        Assert.Equal(WhiteBalanceMode.Auto, status.WhiteBalanceValue);
    }

    [Fact]
    public async Task MovingObjectFocusesInAfC_SoADarkSceneFiresOutOfFocusInsteadOfRefusing()
    {
        var control = new SimulatorControl { Dial = ModeDial.MovingObject, Scene = SimScene.LowLight, AmbientEv = -3 };   // too dark for AF (as in RealisticSimulationTests)
        var folder = Path.Combine(Path.GetTempPath(), "k200d-moving-" + Guid.NewGuid().ToString("N"));
        using var camera = new SimulatedCameraService(new SimulationOptions
        {
            SpeedFactor = 0, Rendering = RenderingMode.Realistic, FrameWidth = 96, Control = control
        });
        try
        {
            var shot = await camera.CaptureAsync(new CaptureRequest { OutputDirectory = folder, FileFormat = CaptureFileFormat.Jpeg });

            Assert.True(shot.Success, shot.ErrorMessage);

            control.Dial = ModeDial.AutoPicture;   // AF.S there: the same dark scene is refused
            var refused = await camera.CaptureAsync(new CaptureRequest { OutputDirectory = folder, FileFormat = CaptureFileFormat.Jpeg });
            Assert.False(refused.Success);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }
}
