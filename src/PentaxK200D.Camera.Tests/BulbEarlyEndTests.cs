using Pentax.Pslr.Diagnostics;
using PentaxK200D.Camera.Services;
using PentaxK200D.Core.Configuration;

namespace PentaxK200D.Camera.Tests;

/// <summary>Roadmap A1 / 2.2: "Close shutter now" only has something to end while a Bulb wait is in flight. The
/// in-flight path (early close, then the normal download) needs a real body - see the hardware checklist in
/// audit/RequeriedFeauresBeforeRelease/implementation_status_and_plan_17Nov2026.md, section 4.</summary>
public class BulbEarlyEndTests
{
    [Fact]
    public void EndBulbExposureEarly_WithNoCaptureInFlight_ReturnsFalse()
    {
        var service = new PentaxPslrCameraService(
            new FixedOptions(), NullPslrTracer.Instance, () => throw new InvalidOperationException("no transport needed"), null);

        Assert.False(service.EndBulbExposureEarly());
        Assert.False(service.EndBulbExposureEarly());
    }

    [Theory]
    [InlineData(9u, true)]
    [InlineData(12u, true)]
    [InlineData(0u, false)]
    [InlineData(1u, false)]
    [InlineData(8u, false)]
    [InlineData(10u, false)]
    [InlineData(11u, false)]
    [InlineData(13u, false)]
    public void ReportsBulbMode_MatchesTheTwoBulbStatusValues(uint rawExposureMode, bool expected)
    {
        // One rule for both guards around the press: a Bulb request needs the dial on B, and a non-Bulb request
        // (one-off shot, Test Shot, interval frame) is refused while the body reports B - a plain full press in
        // Bulb wedged a real K200D on 2026-11-14.
        Assert.Equal(expected, PentaxPslrCameraService.ReportsBulbMode(rawExposureMode));
    }

    private sealed class FixedOptions : ICameraConnectionOptionsProvider
    {
        public CameraConnectionOptions GetCurrent() => new() { TimeoutSeconds = 15, OutputDirectory = Path.GetTempPath() };
    }
}
