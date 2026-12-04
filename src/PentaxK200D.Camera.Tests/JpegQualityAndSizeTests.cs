using Pentax.Pslr.Models;
using PentaxK200D.Camera.Services;
using PentaxK200D.Camera.Simulation;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests;

/// <summary>2 Dec 2026 (Diagnostics menu 17 on a real body): JPEG quality (status 0x80, 3 - stars) and recorded pixels (0x7C, index).</summary>
public class JpegQualityAndSizeTests
{
    [Theory]
    [InlineData(0u, JpegQuality.ThreeStars)]
    [InlineData(1u, JpegQuality.TwoStars)]
    [InlineData(2u, JpegQuality.OneStar)]
    public void TheStatusRawQualityMapsToTheStars(uint raw, JpegQuality expected) =>
        Assert.Equal(expected, PentaxPslrCameraService.ToCoreJpegQuality(raw));

    [Theory]
    [InlineData(0u, JpegResolution.TenMegapixel)]
    [InlineData(1u, JpegResolution.SixMegapixel)]
    [InlineData(2u, JpegResolution.TwoMegapixel)]
    public void TheStatusIndexMapsToTheSize(uint raw, JpegResolution expected) =>
        Assert.Equal(expected, PentaxPslrCameraService.ToCoreJpegResolution(raw));

    [Fact]
    public void AValueOutsideTheThreeIsNotInventedAsOne()
    {
        Assert.Null(PentaxPslrCameraService.ToCoreJpegQuality(3));     // "no stars" is not offered
        Assert.Null(PentaxPslrCameraService.ToCoreJpegResolution(3));
    }

    [Fact]
    public void TheDumpOfTheFieldRunReadsAsTwoStarsAndTenMegapixels()
    {
        // The Status Info dump of 2 Dec 2026: 0x7C = 0 (10M), 0x80 = 1 (jpeg quality 2).
        var profile = new K200DProfile();
        var dump = new byte[profile.StatusBufferSize];
        dump[0x80 + 3] = 1;

        var status = PentaxPslrCameraService.ToCore(profile.ParseStatus(dump), null, dump);

        Assert.Equal(JpegQuality.TwoStars, status.JpegQualityValue);
        Assert.Equal(JpegResolution.TenMegapixel, status.JpegResolutionValue);
    }

    [Fact]
    public async Task TheSimulatorTakesAndReportsBothAndNothingIsSentWhenTheyAreNotAsked()
    {
        using var simulator = new SimulatedCameraService(new SimulationOptions { SpeedFactor = 0, Rendering = RenderingMode.Static });

        var result = await simulator.ApplySettingsAsync(new CameraSettingsUpdate { JpegQuality = JpegQuality.OneStar, JpegResolution = JpegResolution.TwoMegapixel });

        Assert.True(result.Success, result.ErrorMessage);
        Assert.Equal(JpegQuality.OneStar, result.Status!.JpegQualityValue);
        Assert.Equal(JpegResolution.TwoMegapixel, result.Status.JpegResolutionValue);
        Assert.Contains(result.SettingOutcomes, o => o.Field == "JPEG quality" && o.Kind == SettingOutcomeKind.Applied);
        Assert.False(new CameraSettingsUpdate { JpegQuality = JpegQuality.OneStar }.IsEmpty);
        Assert.True(new CameraSettingsUpdate().IsEmpty);
    }
}
