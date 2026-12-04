using PentaxK200D.Camera.Services;

namespace PentaxK200D.Camera.Tests;

/// <summary>
/// Covers audit P1-1: invalid input must never translate into a 0/0 (or other nonsense) value sent to the
/// camera - every parser here returns false on bad input instead of a silent default.
/// </summary>
public class ShutterSpeedParsingTests
{
    [Theory]
    [InlineData("1/4000", 1, 4000)]
    [InlineData("1/250", 1, 250)]
    [InlineData("30", 30, 1)]
    [InlineData("1", 1, 1)]
    public void TryParseShutterSpeed_AcceptsFractionsAndWholeSeconds(string input, int expectedNom, int expectedDenom)
    {
        Assert.True(PentaxPslrCameraService.TryParseShutterSpeed(input, out var nom, out var denom));
        Assert.Equal(expectedNom, nom);
        Assert.Equal(expectedDenom, denom);
    }

    [Theory]
    [InlineData("0.5", 1, 2)]
    [InlineData("1.3", 13, 10)]
    public void TryParseShutterSpeed_ReducesDecimalInputToATenthsFraction(string input, int expectedNom, int expectedDenom)
    {
        // "0.5" used to become (500, 1000) - this app's own reduced form instead matches what a user would
        // naturally write as "1/2" (audit P1-1's safe normalization).
        Assert.True(PentaxPslrCameraService.TryParseShutterSpeed(input, out var nom, out var denom));
        Assert.Equal(expectedNom, nom);
        Assert.Equal(expectedDenom, denom);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1/0")]
    [InlineData("0/5")]
    [InlineData("-5")]
    [InlineData("0")]
    [InlineData("-1/250")]
    public void TryParseShutterSpeed_RejectsInvalidInput(string input)
    {
        Assert.False(PentaxPslrCameraService.TryParseShutterSpeed(input, out _, out _));
    }

    [Theory]
    [InlineData("5.6", 28, 5)]
    [InlineData("2", 2, 1)]
    [InlineData("1.4", 7, 5)]
    public void TryParseAperture_AcceptsValidFNumbers(string input, int expectedNom, int expectedDenom)
    {
        Assert.True(PentaxPslrCameraService.TryParseAperture(input, out var nom, out var denom));
        Assert.Equal(expectedNom, nom);
        Assert.Equal(expectedDenom, denom);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0.5")] // below the K200D's f/0.8 floor
    [InlineData("150")] // above the f/100 ceiling
    [InlineData("-5.6")]
    public void TryParseAperture_RejectsInvalidInput(string input)
    {
        Assert.False(PentaxPslrCameraService.TryParseAperture(input, out _, out _));
    }

    [Theory]
    [InlineData("+0.7", 7, 10)]
    [InlineData("-1.3", -13, 10)]
    [InlineData("0", 0, 10)]
    [InlineData("2.0", 20, 10)]
    [InlineData("-2.0", -20, 10)]
    public void TryParseExposureCompensation_AcceptsValuesWithinRange(string input, int expectedNom, int expectedDenom)
    {
        Assert.True(PentaxPslrCameraService.TryParseExposureCompensation(input, out var nom, out var denom));
        Assert.Equal(expectedNom, nom);
        Assert.Equal(expectedDenom, denom);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("3.0")] // outside the K200D's ±2.0 EV range
    [InlineData("-2.1")]
    public void TryParseExposureCompensation_RejectsInvalidInput(string input)
    {
        // A bad/out-of-range value here used to silently become 0/0 - i.e. silently reset EV to 0 instead of
        // leaving it alone (audit P1-1).
        Assert.False(PentaxPslrCameraService.TryParseExposureCompensation(input, out _, out _));
    }

    // Audit 2 Dec 2026: NaN / Infinity / a value that rounds to zero tenths used to get past the range checks and reach the camera
    // as a garbage fraction (int cast of NaN, 0/1 seconds).
    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("0.01")]
    [InlineData("1e12")]
    public void TryParseShutterSpeed_RejectsNonFiniteTinyAndHugeValues(string input)
    {
        Assert.False(PentaxPslrCameraService.TryParseShutterSpeed(input, out var nom, out var denom));
        Assert.Equal(0, nom);
        Assert.Equal(0, denom);
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    public void TryParseApertureAndExposureCompensation_RejectNonFiniteValues(string input)
    {
        Assert.False(PentaxPslrCameraService.TryParseAperture(input, out _, out _));
        Assert.False(PentaxPslrCameraService.TryParseExposureCompensation(input, out _, out _));
    }

    [Fact]
    public void ShutterBracketing_RejectsNaNOffsets()
    {
        Assert.False(PentaxK200D.Camera.Workflow.ShutterBracketing.TryParseOffsets("-1, NaN, 1", out _, out var error));
        Assert.Contains("NaN", error);
    }
}
