// These tests check that an exposure mode in CameraSettingsUpdate (obsolete) is never sent or is reported as skipped.
#pragma warning disable CS0618
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;
using Xunit;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>Capture-process redesign, stage C: what a shot and Apply send, decided by the camera's dial, not the UI pick.</summary>
public sealed class CaptureRequestPlanningTests
{
    private static ParameterRules Rules(ModeDial dial, bool? lens = true) => ParameterAvailability.For(new BodyState(dial, lens));

    // ---- one shot ------------------------------------------------------------------------------------------------------

    [Fact]
    public void InManualEverythingTypedTravelsWithTheShot()
    {
        var shot = CaptureOverridesBuilder.Build(new ExposureInputs("1/125", "8", "400"), null, Rules(ModeDial.Manual), ModeDial.Manual);

        Assert.Null(shot.Error);
        Assert.Equal(("1/125", "8", "400"), (shot.ShutterSpeed, shot.Aperture, shot.Iso));
        Assert.Empty(shot.Skipped);
    }

    [Fact]
    public void InAutoPictureTypedValuesAreNotSentAndAreListed()
    {
        // TRACE 21 Nov 2026: Tv written in Auto Picture was taken with S1 = OK and not used.
        var shot = CaptureOverridesBuilder.Build(new ExposureInputs("1/125", "8", "400"), null, Rules(ModeDial.AutoPicture), ModeDial.AutoPicture);

        Assert.Null(shot.Error);
        Assert.Null(shot.ShutterSpeed);
        Assert.Null(shot.Aperture);
        Assert.Null(shot.Iso);
        Assert.Equal(["Shutter", "Aperture", "ISO"], shot.Skipped.Select(s => s.Field));
        Assert.All(shot.Skipped, s => Assert.False(string.IsNullOrWhiteSpace(s.Rule.Reason)));
    }

    [Fact]
    public void InAvOnlyTheApertureAndIsoGo()
    {
        var shot = CaptureOverridesBuilder.Build(new ExposureInputs("1/125", "8", "200"), null, Rules(ModeDial.AperturePriority), ModeDial.AperturePriority);

        Assert.Equal((null, "8", "200"), (shot.ShutterSpeed, shot.Aperture, shot.Iso));
        Assert.Equal("Shutter", Assert.Single(shot.Skipped).Field);
    }

    [Fact]
    public void AShutterBracketStepWithTheDialOnAvIsAnErrorNotASilentlyIdenticalFrame()
    {
        var shot = CaptureOverridesBuilder.Build(new ExposureInputs(), new ShotStep(ShutterSpeed: "1/250"), Rules(ModeDial.AperturePriority), ModeDial.AperturePriority);

        Assert.Contains("Tv or M", shot.Error);
        Assert.Contains("Av", shot.Error);
    }

    [Fact]
    public void ABracketStepWinsOverTheTypedShutter()
    {
        var shot = CaptureOverridesBuilder.Build(new ExposureInputs("1/125"), new ShotStep(ShutterSpeed: "1/250"), Rules(ModeDial.ShutterPriority), ModeDial.ShutterPriority);

        Assert.Equal("1/250", shot.ShutterSpeed);
    }

    [Fact]
    public void AnIsoBracketStepInAutoPictureIsAnError() =>
        Assert.NotNull(CaptureOverridesBuilder.Build(new ExposureInputs(), new ShotStep(Iso: "800"), Rules(ModeDial.AutoPicture), ModeDial.AutoPicture).Error);

    [Fact]
    public void BulbNeedsADurationAndSendsNoShutter()
    {
        var rules = Rules(ModeDial.Bulb);

        Assert.NotNull(CaptureOverridesBuilder.Build(new ExposureInputs("1/125"), null, rules, ModeDial.Bulb).Error);

        var shot = CaptureOverridesBuilder.Build(new ExposureInputs("1/125", "8", BulbDuration: TimeSpan.FromSeconds(30)), null, rules, ModeDial.Bulb);
        Assert.Null(shot.Error);
        Assert.Equal(TimeSpan.FromSeconds(30), shot.BulbDuration);
        Assert.Null(shot.ShutterSpeed);
        Assert.Equal("8", shot.Aperture);
    }

    [Fact]
    public void ABulbLadderStepWithTheDialOffBIsAnError() =>
        Assert.Contains("on B", CaptureOverridesBuilder.Build(new ExposureInputs(), new ShotStep(BulbDuration: TimeSpan.FromSeconds(60)), Rules(ModeDial.Manual), ModeDial.Manual).Error);

    [Fact]
    public void ABulbDurationTypedOutsideBIsNeverSent() =>
        Assert.Null(CaptureOverridesBuilder.Build(new ExposureInputs(BulbDuration: TimeSpan.FromSeconds(30)), null, Rules(ModeDial.Manual), ModeDial.Manual).BulbDuration);

    // ---- Apply ---------------------------------------------------------------------------------------------------------

    private static ApplySelections Picks(ExposureInputs? exposure = null, WhiteBalanceMode? wb = null) =>
        new(JpegImageTone.Natural, AutoFocusMode.AfS, DriveMode.Single, exposure ?? new ExposureInputs(), wb);

    private static readonly ApplyBaseline Camera = new(JpegImageTone.Natural, AutoFocusMode.AfS, DriveMode.Single, 0);

    [Fact]
    public void NothingChangedMeansNothingToSend()
    {
        var plan = ApplyPlanBuilder.Build(Picks(), Camera, Rules(ModeDial.Program));

        Assert.False(plan.HasChanges);
        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public void TheExposureModeIsNeverSent()
    {
        foreach (var dial in Enum.GetValues<ModeDial>())
        {
            Assert.Null(ApplyPlanBuilder.Build(Picks(new ExposureInputs("1/125", "8", "200", "+1")), new ApplyBaseline(), Rules(dial)).Update.ExposureMode);
        }
    }

    [Fact]
    public void InAutoPictureNothingIsPendingFromTheUiDefaults()
    {
        // The "Apply bar always lit in Auto Picture" bug: nothing the camera decides is sent or counted.
        var plan = ApplyPlanBuilder.Build(Picks(), new ApplyBaseline(), Rules(ModeDial.AutoPicture));

        Assert.Null(plan.Update.JpegImageTone);
        Assert.Null(plan.Update.AutoFocusMode);
        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public void AChangedToneInAutoPictureIsListedNotSent()
    {
        var plan = ApplyPlanBuilder.Build(Picks() with { JpegImageTone = JpegImageTone.Vibrant }, Camera, Rules(ModeDial.AutoPicture));

        Assert.Null(plan.Update.JpegImageTone);
        Assert.Equal("Picture tone", Assert.Single(plan.Skipped).Field);
    }

    [Fact]
    public void ChangedAfAndDriveGoInAnExposureModeButTheToneNever()
    {
        var plan = ApplyPlanBuilder.Build(
            Picks() with { JpegImageTone = JpegImageTone.Vibrant, AutoFocusMode = AutoFocusMode.AfC, DriveMode = DriveMode.ContinuousHi },
            Camera, Rules(ModeDial.Program));

        // 2 Dec 2026 (Diagnostics menus 21 and 22): the tone is stored by the camera and ignored by the picture, so it is not sent.
        Assert.Null(plan.Update.JpegImageTone);
        Assert.Equal(AutoFocusMode.AfC, plan.Update.AutoFocusMode);
        Assert.Equal(DriveMode.ContinuousHi, plan.Update.DriveMode);
    }

    [Theory]
    [InlineData("+0.5", 0.5, false)]   // the camera already holds it (after its own rounding)
    [InlineData("0.5", 0.48, false)]
    [InlineData("+1", 0.5, true)]
    public void EvIsComparedWithWhatTheCameraReports(string typed, double camera, bool sent)
    {
        var plan = ApplyPlanBuilder.Build(Picks(new ExposureInputs(ExposureCompensation: typed)), Camera with { ExposureCompensationEv = camera }, Rules(ModeDial.Program));

        Assert.Equal(sent, plan.Update.ExposureCompensation is not null);
    }

    [Fact]
    public void EvInManualIsListedNotSent()
    {
        var plan = ApplyPlanBuilder.Build(Picks(new ExposureInputs(ExposureCompensation: "+1")), Camera, Rules(ModeDial.Manual));

        Assert.Null(plan.Update.ExposureCompensation);
        Assert.Equal(Availability.NotInThisMode, Assert.Single(plan.Skipped).Rule.Availability);
    }

    [Fact]
    public void AWhiteBalancePickGoesInPAndIsListedInAutoPicture()
    {
        Assert.Equal(WhiteBalanceMode.Daylight, ApplyPlanBuilder.Build(Picks(wb: WhiteBalanceMode.Daylight), Camera, Rules(ModeDial.Program)).Update.WhiteBalance);

        var auto = ApplyPlanBuilder.Build(Picks(wb: WhiteBalanceMode.Daylight), Camera, Rules(ModeDial.AutoPicture));
        Assert.Null(auto.Update.WhiteBalance);
        Assert.Equal(Availability.Unverified, Assert.Single(auto.Skipped).Rule.Availability);
    }

    [Fact]
    public void ApertureWithTheRingOffAIsListed()
    {
        var plan = ApplyPlanBuilder.Build(Picks(new ExposureInputs(Aperture: "8")), Camera, Rules(ModeDial.AperturePriority, lens: false));

        Assert.Equal(Availability.NotWithThisLens, Assert.Single(plan.Skipped).Rule.Availability);
    }

    [Fact]
    public void ATvLeftOverFromMIsNotReportedInAvButAPickedWhiteBalanceInAutoIs()
    {
        // Field run 30 Nov 2026: "1/8" typed in M, then the dial on Av - the Tv field cannot be edited there.
        var av = ApplyPlanBuilder.Build(Picks(new ExposureInputs("1/8", "8", ExposureCompensation: "0")), Camera, Rules(ModeDial.AperturePriority));

        Assert.Null(av.Update.ShutterSpeed);
        Assert.Equal("Shutter", Assert.Single(av.Skipped).Field);
        Assert.Empty(av.SkippedToReport);

        var auto = ApplyPlanBuilder.Build(Picks(wb: WhiteBalanceMode.Daylight), Camera, Rules(ModeDial.AutoPicture));

        Assert.Equal("White balance", Assert.Single(auto.SkippedToReport).Field);
    }

    [Fact]
    public void BaselineFromAStatus()
    {
        var baseline = ApplyBaseline.From(new CameraStatus
        {
            IsConnected = true, JpegImageToneValue = JpegImageTone.Bright, AutoFocusModeValue = AutoFocusMode.AfC,
            DriveModeValue = DriveMode.Remote, ExposureCompensationEv = -0.5
        });

        Assert.Equal(new ApplyBaseline(JpegImageTone.Bright, AutoFocusMode.AfC, DriveMode.Remote, -0.5), baseline);
        Assert.Equal(new ApplyBaseline(), ApplyBaseline.From(CameraStatus.Disconnected()));
    }

    // ---- sequences and presets -----------------------------------------------------------------------------------------

    [Theory]
    [InlineData(ModeDial.ShutterPriority, true, false, false, false)]
    [InlineData(ModeDial.AperturePriority, true, false, false, true)]
    [InlineData(ModeDial.AutoPicture, false, true, false, true)]
    [InlineData(ModeDial.Manual, false, true, false, false)]
    [InlineData(ModeDial.Bulb, false, false, true, false)]
    [InlineData(ModeDial.Manual, false, false, true, true)]
    public void ASequenceIsCheckedAgainstTheDial(ModeDial dial, bool shutterBracket, bool isoBracket, bool ladder, bool refused) =>
        Assert.Equal(refused, SequencePlanRules.Check(shutterBracket, isoBracket, ladder, Rules(dial), dial) is not null);

    [Fact]
    public void APresetForAnotherDialPositionSaysSoAndFillsOnlyWhatCanBeSet()
    {
        var preset = new ShootingPreset
        {
            Name = "Night", ExposureMode = ExposureMode.Manual, ShutterSpeed = "30", Aperture = "8", Iso = "800",
            ExposureCompensation = "+1", WhiteBalance = WhiteBalanceMode.Tungsten, DriveMode = DriveMode.SelfTimer2
        };

        var fit = PresetFitter.Fit(preset, Rules(ModeDial.AperturePriority), ModeDial.AperturePriority);

        Assert.Contains("M (Manual)", fit.DialNote);
        Assert.Contains("Av (Aperture Priority)", fit.DialNote);
        Assert.Null(fit.Exposure.ShutterSpeed);
        Assert.Equal("8", fit.Exposure.Aperture);
        Assert.Equal("800", fit.Exposure.Iso);
        Assert.Equal("+1", fit.Exposure.ExposureCompensation);
        Assert.Equal(WhiteBalanceMode.Tungsten, fit.WhiteBalance);
        Assert.Equal(DriveMode.SelfTimer2, fit.DriveMode);
        Assert.Equal("Shutter", Assert.Single(fit.Skipped).Field);
    }

    [Fact]
    public void APresetForTheDialItIsOnHasNoNote()
    {
        var fit = PresetFitter.Fit(new ShootingPreset { Name = "M", ExposureMode = ExposureMode.Manual, ShutterSpeed = "1/60" }, Rules(ModeDial.Manual), ModeDial.Manual);

        Assert.Null(fit.DialNote);
        Assert.Equal("1/60", fit.Exposure.ShutterSpeed);
        Assert.Empty(fit.Skipped);
    }
}
