using System.Buffers.Binary;
using Pentax.Pslr.Models;
using PentaxK200D.Camera.Services;
using PentaxK200D.Camera.Simulation;
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;
using Xunit;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>Field-findings block 2 (TRACE 21 Nov 2026): white balance, metering, flash mode and colour space are read from the
/// status, compared after Apply, used as Apply's baseline, and reported by the simulator the same way (plan 5.4).</summary>
public sealed class ExtendedStatusTests
{
    private static byte[] Dump(uint wb, uint metering, uint flash, uint colorSpace)
    {
        var raw = new byte[408];
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(0x06C, 4), wb);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(0x0B4, 4), metering);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(0x020, 4), flash);
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(0x098, 4), colorSpace);
        return raw;
    }

    [Fact]
    public void ToCoreReadsTheFourSettingsFromTheRawDump()
    {
        var dump = Dump(wb: 7, metering: 2, flash: 8, colorSpace: 1);

        var status = PentaxPslrCameraService.ToCore(new K200DProfile().ParseStatus(dump), raw: dump);

        Assert.Equal(WhiteBalanceMode.Tungsten, status.WhiteBalanceValue);
        Assert.Equal(AeMetering.Spot, status.AeMeteringValue);
        Assert.Equal(FlashMode.Wireless, status.FlashModeValue);
        Assert.Equal(ColorSpace.AdobeRgb, status.ColorSpaceValue);
    }

    [Fact]
    public void ValuesTheAppHasNoMemberForAreNotReported()
    {
        var dump = Dump(wb: 12, metering: 5, flash: 7, colorSpace: 3);

        var status = PentaxPslrCameraService.ToCore(new K200DProfile().ParseStatus(dump), raw: dump);

        Assert.Null(status.WhiteBalanceValue);
        Assert.Null(status.AeMeteringValue);
        Assert.Null(status.FlashModeValue);
        Assert.Null(status.ColorSpaceValue);
        Assert.Null(PentaxPslrCameraService.ToCore(new K200DProfile().ParseStatus(dump)).WhiteBalanceValue);   // no raw dump, no value
    }

    [Theory]
    [InlineData(FlashMode.Manual)]
    [InlineData(FlashMode.TrailingCurtain)]
    [InlineData(FlashMode.AutoRedEye)]
    [InlineData(FlashMode.Wireless)]
    public void EveryFlashModeReadsBackAsWritten(FlashMode mode)
    {
        var wire = mode == FlashMode.Wireless ? 8u : (uint)mode;
        Assert.Equal(mode, PentaxPslrCameraService.FromProtocolFlashMode(wire));
    }

    [Fact]
    public void ApplySendsOnlyAPickThatDiffersFromWhatTheCameraHolds()
    {
        var rules = ParameterAvailability.For(new BodyState(ModeDial.Program, true));
        var picks = new ApplySelections(JpegImageTone.Natural, AutoFocusMode.AfS, DriveMode.Single, new ExposureInputs(null, null, null),
            WhiteBalance: WhiteBalanceMode.Daylight, AeMetering: AeMetering.Spot, FlashMode: FlashMode.Manual, ColorSpace: ColorSpace.SRgb);
        var camera = new ApplyBaseline(JpegImageTone.Natural, AutoFocusMode.AfS, DriveMode.Single,
            WhiteBalance: WhiteBalanceMode.Daylight, AeMetering: AeMetering.Multi, FlashMode: FlashMode.Manual, ColorSpace: null);

        var update = ApplyPlanBuilder.Build(picks, camera, rules).Update;

        Assert.Null(update.WhiteBalance);                  // the camera already holds Daylight
        Assert.Equal(AeMetering.Spot, update.AeMetering);  // differs
        Assert.Null(update.FlashMode);                     // same
        Assert.Equal(ColorSpace.SRgb, update.ColorSpace);  // not reported: a pick is still sent
    }

    [Fact]
    public void TheBaselineComesFromTheStatus()
    {
        var baseline = ApplyBaseline.From(new CameraStatus
        {
            IsConnected = true, WhiteBalanceValue = WhiteBalanceMode.Cloudy, AeMeteringValue = AeMetering.Center,
            FlashModeValue = FlashMode.Slow, ColorSpaceValue = ColorSpace.AdobeRgb
        });

        Assert.Equal((WhiteBalanceMode.Cloudy, AeMetering.Center, FlashMode.Slow, ColorSpace.AdobeRgb),
            (baseline.WhiteBalance!.Value, baseline.AeMetering!.Value, baseline.FlashMode!.Value, baseline.ColorSpace!.Value));
    }

    [Fact]
    public void TheReadbackSaysWhenTheCameraDidNotTakeAWhiteBalance()
    {
        var sent = new CameraSettingsUpdate { WhiteBalance = WhiteBalanceMode.Daylight, ColorSpace = ColorSpace.AdobeRgb };
        var after = new CameraStatus { IsConnected = true, WhiteBalanceValue = WhiteBalanceMode.Auto, ColorSpaceValue = ColorSpace.AdobeRgb };

        var outcomes = SettingsReadback.Outcomes(sent, after);

        Assert.Equal(SettingOutcomeKind.Ignored, Assert.Single(outcomes, o => o.Field == "White balance").Kind);
        Assert.Equal(SettingOutcomeKind.Applied, Assert.Single(outcomes, o => o.Field == "Color space").Kind);
    }

    [Fact]
    public async Task TheSimulatorReportsTheFourSettings_AndItsReadbackAppliesThem()
    {
        using var camera = new SimulatedCameraService(new SimulationOptions { SpeedFactor = 0, Rendering = RenderingMode.Static });

        var before = await camera.GetStatusAsync();
        var result = await camera.ApplySettingsAsync(new CameraSettingsUpdate { WhiteBalance = WhiteBalanceMode.Shade, FlashMode = FlashMode.TrailingCurtain });

        Assert.Equal((WhiteBalanceMode.Auto, AeMetering.Multi, FlashMode.Auto, ColorSpace.SRgb),
            (before.WhiteBalanceValue, before.AeMeteringValue, before.FlashModeValue, before.ColorSpaceValue));
        Assert.Equal(WhiteBalanceMode.Shade, result.Status!.WhiteBalanceValue);
        Assert.Equal(SettingOutcomeKind.Applied, Assert.Single(result.SettingOutcomes, o => o.Field == "White balance").Kind);
        Assert.Equal(SettingOutcomeKind.Applied, Assert.Single(result.SettingOutcomes, o => o.Field == "Flash").Kind);
    }
}
