using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;
using PentaxK200D.Core.Models.Analysis;
using Xunit;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>Analysis 1.4: the suggested EV shift becomes the setting this body changes in this mode.</summary>
public sealed class ExposureAdvisorTests
{
    [Fact]
    public void ManualChangesTheShutter_FromTheShotsOwnSpeed()
    {
        var advice = ExposureAdvisor.Advise(2.0 / 3.0, ExposureMode.Manual, 1.0 / 20, null, 200, null)!;

        Assert.Equal(ExposureAdviceField.ShutterSpeed, advice.Field);
        Assert.Equal("1/13", advice.Value);
        Assert.StartsWith("+2/3 EV: shutter 1/13", advice.Text);
        Assert.Contains("ISO 200 -> 320", advice.Text);
    }

    [Theory]
    [InlineData(ExposureMode.AperturePriority)]
    [InlineData(ExposureMode.ShutterPriority)]
    [InlineData(ExposureMode.Program)]
    public void MeteredModesUseExposureCompensation_OnTopOfTheShotsBias(ExposureMode mode)
    {
        var advice = ExposureAdvisor.Advise(-1.0 / 3.0, mode, 1.0 / 60, 0.7, null, null)!;

        Assert.Equal(ExposureAdviceField.ExposureCompensation, advice.Field);
        Assert.Equal("+0.3", advice.Value);
    }

    [Fact]
    public void CompensationStopsAtTheBodysLimit_AndSaysSo()
    {
        var advice = ExposureAdvisor.Advise(1.0, ExposureMode.AperturePriority, 1.0 / 60, 1.7, null, null)!;

        Assert.Equal("+2.0", advice.Value);
        Assert.Contains("body's limit", advice.Text);
    }

    [Fact]
    public void BulbScalesTheExposureTime()
    {
        var advice = ExposureAdvisor.Advise(1.0, ExposureMode.Bulb, 30, null, 100)!;

        Assert.Equal(ExposureAdviceField.BulbDuration, advice.Field);
        Assert.Equal("1:00", advice.Value);
    }

    [Fact]
    public void ATinyShiftIsNoAdvice() => Assert.Null(ExposureAdvisor.Advise(0.1, ExposureMode.Manual, 1.0 / 60, null, null, null));

    [Fact]
    public void ManualWithoutARecordedShutterFallsBackToTextOrCompensation()
    {
        var advice = ExposureAdvisor.Advise(1.0, ExposureMode.Manual, null, null, null, null)!;

        Assert.NotEqual(ExposureAdviceField.ShutterSpeed, advice.Field);
    }

    [Theory]
    [InlineData(0.67, "+0.7")]
    [InlineData(-1.33, "-1.3")]
    [InlineData(0.0, "0.0")]
    public void CompensationUsesTheServiceFormat(double ev, string expected) =>
        Assert.Equal(expected, ExposureAdvisor.FormatCompensation(ev));

    // ---- audit N-08 (2.1) ----

    [Fact]
    public void BulbAdviceNeedsABulbFrame()
    {
        var advice = ExposureAdvisor.Advise(1.0, ExposureMode.Bulb, 1.0 / 60, null, null)!;

        Assert.Equal(ExposureAdviceField.None, advice.Field);
        Assert.Contains("not a Bulb exposure", advice.Text);
    }

    [Fact]
    public void ALongerShutterPastTheHandheldLimit_SaysTripodOrIso()
    {
        // 1/20 s at 75 mm eq. is already 1.9 stops slower than 1/75; +1 EV makes it 2.9.
        var advice = ExposureAdvisor.Advise(1.0, ExposureMode.Manual, 1.0 / 20, null, 200, stopsSlowerThanHandheldRule: 1.9)!;

        Assert.Equal("1/10", advice.Value);
        Assert.Contains("hand-held limit", advice.Text);
        Assert.Contains("ISO", advice.Text);
    }

    [Fact]
    public void TheShutterRangeLimitIsReported()
    {
        var advice = ExposureAdvisor.Advise(2.0, ExposureMode.Manual, 15, null, null)!;

        Assert.Equal("30", advice.Value);
        Assert.Contains("limited to the body's", advice.Text);
    }

    // Capture-process redesign, stage E: the advice follows the camera's reported mode, not the UI's last pick.
    [Theory]
    [InlineData(ModeDial.AutoPicture, "in Auto Picture the camera sets the exposure itself")]
    [InlineData(ModeDial.Unknown, "has not reported an exposure mode")]
    public void WithoutAnExposureModeTheAdviceIsTextOnly_AndNamesTheDial(ModeDial dial, string expected)
    {
        var advice = ExposureAdvisor.Advise(1.0, null, 1.0 / 60, 0.0, 200, null, dial)!;

        Assert.Equal(ExposureAdviceField.None, advice.Field);
        Assert.Null(advice.Value);
        Assert.Contains(expected, advice.Text);
        Assert.Contains("turn the mode dial to P, Tv, Av or M", advice.Text);
    }
}

/// <summary>ONNX plan v7 T3.6: next-shot advice for a backlit face, relative to its own frame.</summary>
public sealed class FaceExposureAdviceTests
{
    private static FaceMeasurement Face(double faceVsFrameEv, double size = 0.2) => new()
    {
        Face = RegionOfInterest.TryCreate(0.4, 0.3, size, size, RegionSource.User)!,
        FaceVsFrameEv = faceVsFrameEv,
        FaceMeanLuma = 60
    };

    [Fact]
    public void ABacklitFaceGetsItsOwnCompensation_InAv()
    {
        var advice = ExposureAdvisor.AdviseForFace([Face(-2.0)], frameShiftEv: 0.0, highlightHeadroomEv: 3.0,
            ExposureMode.AperturePriority, 1.0 / 250, 0.0, 100)!;

        Assert.Equal(ExposureAdviceField.ExposureCompensation, advice.Field);
        Assert.Equal("+1.3", advice.Value);                          // to half a stop below the frame: +1.5, on the 1/3 grid
        Assert.StartsWith("For the face (2.0 EV darker than the frame, backlit):", advice.Text);
    }

    [Fact]
    public void TheHighlightHeadroomCapsTheShift_AndSaysWhatToDoInstead()
    {
        var advice = ExposureAdvisor.AdviseForFace([Face(-2.5)], 0.0, highlightHeadroomEv: 0.7,
            ExposureMode.ShutterPriority, 1.0 / 250, 0.0, 100)!;

        Assert.Equal("+0.7", advice.Value);
        Assert.Contains("limited by the highlights", advice.Text);
    }

    [Fact]
    public void NoHeadroomLeft_MeansLightTheFace_NotMoreExposure()
    {
        var advice = ExposureAdvisor.AdviseForFace([Face(-2.0)], 0.0, highlightHeadroomEv: 0.0,
            ExposureMode.Program, 1.0 / 125, 0.0, 100)!;

        Assert.Equal(ExposureAdviceField.None, advice.Field);
        Assert.Contains("light the face instead", advice.Text);
    }

    [Theory]
    [InlineData(-0.6)]   // within a stop of the frame: the frame advice stands
    [InlineData(0.8)]    // a face brighter than its frame is not "corrected" towards a skin target
    public void AFaceNotMarkedlyDarkerLeavesTheFrameAdvice(double faceEv) =>
        Assert.Null(ExposureAdvisor.AdviseForFace([Face(faceEv)], 0.3, 2.0, ExposureMode.Program, 1.0 / 125, 0.0, 100));

    [Fact]
    public void TheLargestFaceDecides_AndTheFrameAdviceIsTheFloor()
    {
        // Small background face very dark, main face only slightly backlit: the main face decides. The frame asks for +2.
        var advice = ExposureAdvisor.AdviseForFace([Face(-3.0, size: 0.05), Face(-1.2, size: 0.3)], frameShiftEv: 2.0, 3.0,
            ExposureMode.Program, 1.0 / 125, 0.0, 100)!;

        Assert.Equal("+2.0", advice.Value);
        Assert.Contains("1.2 EV darker", advice.Text);
    }
}

/// <summary>Capture-process redesign, stage E (MANUAL p.62, p.247): built-in flash hints - never a state.</summary>
public sealed class FlashHintsTests
{
    [Theory]
    [InlineData(ModeDial.Manual, "raise the built-in flash by hand")]
    [InlineData(ModeDial.AperturePriority, "raise the built-in flash by hand")]
    [InlineData(ModeDial.AutoPicture, "pops the built-in flash up by itself")]
    [InlineData(ModeDial.Portrait, "pops the built-in flash up by itself")]
    [InlineData(ModeDial.FlashOff, "never fires")]
    [InlineData(ModeDial.Unknown, "Picture modes pop it up")]
    public void TheRaiseHintFollowsTheDial(ModeDial dial, string expected) =>
        Assert.Contains(expected, FlashHints.RaiseHint(dial));

    [Theory]
    [InlineData("1/250", null, true)]
    [InlineData("1/180", null, false)]
    [InlineData("1/125", null, false)]
    [InlineData("1/125", FlashMode.TrailingCurtain, true)]
    [InlineData("1/90", FlashMode.TrailingCurtain, false)]
    [InlineData("2", null, false)]
    [InlineData("not a speed", null, false)]
    [InlineData(null, null, false)]
    public void OnlySpeedsFasterThanSyncAreFlagged(string? shutter, FlashMode? flash, bool flagged) =>
        Assert.Equal(flagged, FlashHints.SyncWarning(shutter, flash) is not null);

    [Fact]
    public void TheSyncWarningNamesTheLimit()
    {
        Assert.Contains("1/180 s at most", FlashHints.SyncWarning("1/500"));
        Assert.Contains("1/90 s at most (trailing-curtain sync)", FlashHints.SyncWarning("1/125", FlashMode.TrailingCurtain));
    }
}
