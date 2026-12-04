using Pentax.Pslr.Models;
using PentaxK200D.Camera.Services;
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;
using Xunit;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>Capture-process redesign, stages A and B (docs/capture-process-redesign-plan.md): the mode-dial position read
/// from the status, and the availability table built from it.</summary>
public sealed class ParameterAvailabilityTests
{
    // ---- stage A: status -> ModeDial and the new fields ----------------------------------------------------------------

    [Theory]
    [InlineData(0u, ModeDial.Program)]
    [InlineData(1u, ModeDial.AutoPicture)]   // TRACE 21 Nov 2026: the dial on Green reads 1
    [InlineData(4u, ModeDial.ShutterPriority)]
    [InlineData(5u, ModeDial.AperturePriority)]
    [InlineData(10u, ModeDial.AperturePriority)]
    [InlineData(8u, ModeDial.Manual)]
    [InlineData(11u, ModeDial.Manual)]
    [InlineData(9u, ModeDial.Bulb)]
    [InlineData(12u, ModeDial.Bulb)]
    [InlineData(15u, ModeDial.SensitivityPriority)]
    [InlineData(13u, ModeDial.Unknown)]      // TAv - another body
    [InlineData(16u, ModeDial.Unknown)]      // X-sync - another body
    [InlineData(2u, ModeDial.Unknown)]       // not mapped yet (field check F-1), never guessed
    public void TheWireValueMapsToADialPosition(uint wire, ModeDial expected) =>
        Assert.Equal(expected, PentaxPslrCameraService.ToModeDial(wire));

    [Theory]
    [InlineData(0u, (byte)0x00, ModeDial.Program)]
    [InlineData(0u, (byte)0x05, ModeDial.Portrait)]      // TRACE 30 Nov and 1 Dec 2026: the dial on Portrait
    [InlineData(0u, (byte)0x0B, ModeDial.Scene)]         // TRACE 30 Nov 2026: the dial on SCN
    [InlineData(0u, (byte)0x06, ModeDial.Landscape)]     // TRACE 1 Dec 2026: each read with the dial on it
    [InlineData(0u, (byte)0x07, ModeDial.Macro)]
    [InlineData(0u, (byte)0x08, ModeDial.MovingObject)]
    [InlineData(0u, (byte)0x09, ModeDial.NightScenePortrait)]
    [InlineData(0u, (byte)0x0A, ModeDial.FlashOff)]
    [InlineData(0u, (byte)0x0C, ModeDial.Unknown)]       // not seen: the camera decides
    [InlineData(1u, (byte)0x05, ModeDial.AutoPicture)]   // Auto Picture shows 05 too when the camera picked Portrait
    [InlineData(8u, (byte)0x00, ModeDial.Manual)]
    public void ThePicturePositionByteSeparatesPortraitAndSceneFromProgram(uint wire, byte picture, ModeDial expected) =>
        Assert.Equal(expected, PentaxPslrCameraService.ToModeDial(wire, picture));

    [Fact]
    public void APortraitStatusIsNotAnExposureMode()
    {
        var profile = new K200DProfile();
        var dump = new byte[profile.StatusBufferSize];
        PutUInt32(dump, 0xAC, 0);
        dump[0xB3] = 0x05;

        var status = PentaxPslrCameraService.ToCore(profile.ParseStatus(dump), raw: dump);

        Assert.Equal(ModeDial.Portrait, status.ModeDial);
        Assert.Null(status.ExposureModeValue);
        Assert.False(ParameterAvailability.For(status).AutoFocusMode.IsSettable);
    }

    [Fact]
    public void ToCoreFillsTheDialEvIsoAndLensFields()
    {
        var profile = new K200DProfile();
        var dump = new byte[profile.StatusBufferSize];
        PutUInt32(dump, 0xAC, 1);                 // Auto Picture
        PutInt32(dump, 0x3C, 5);                  // EV +5/10, as the body stored a written +0.3 (TRACE)
        PutUInt32(dump, 0x40, 10);
        PutUInt32(dump, 0x60, 400);
        PutUInt32(dump, 0x64, 100);
        PutUInt32(dump, 0x68, 1600);
        PutUInt32(dump, 0x13C, 14);               // lens f/1.4 .. f/22 (the field run's lens)
        PutUInt32(dump, 0x140, 10);
        PutUInt32(dump, 0x144, 220);
        PutUInt32(dump, 0x148, 10);

        var status = PentaxPslrCameraService.ToCore(profile.ParseStatus(dump));

        Assert.Equal(ModeDial.AutoPicture, status.ModeDial);
        Assert.Equal(1, status.ModeDialWire);
        Assert.Null(status.ExposureModeValue);    // still not an exposure mode
        Assert.Equal(0.5, status.ExposureCompensationEv);
        Assert.Equal(400, status.FixedIso);
        Assert.Equal(100, status.AutoIsoMin);
        Assert.Equal(1600, status.AutoIsoMax);
        Assert.True(status.LensReportsApertureRange);
    }

    [Fact]
    public void ALensWithoutApertureLimitsIsReportedAsSuch()
    {
        var profile = new K200DProfile();
        var status = PentaxPslrCameraService.ToCore(profile.ParseStatus(new byte[profile.StatusBufferSize]));

        Assert.False(status.LensReportsApertureRange);
    }

    [Fact]
    public void AutoAfPointSelectIsSentAsWhatTheBodyStores() =>
        // TRACE 21 Nov 2026: 3 (Auto11) written came back as 0; 0 written came back as 0.
        Assert.Equal(0u, PentaxPslrCameraService.ToProtocolAfPointSelect(AutoFocusPointSelect.Auto));

    // ---- stage B: the table --------------------------------------------------------------------------------------------

    public static TheoryData<ExposureMode, ModeDial> ExposureModes => new()
    {
        { ExposureMode.Program, ModeDial.Program },
        { ExposureMode.SensitivityPriority, ModeDial.SensitivityPriority },
        { ExposureMode.ShutterPriority, ModeDial.ShutterPriority },
        { ExposureMode.AperturePriority, ModeDial.AperturePriority },
        { ExposureMode.Manual, ModeDial.Manual },
        { ExposureMode.Bulb, ModeDial.Bulb },
    };

    [Theory]
    [MemberData(nameof(ExposureModes))]
    public void TheExposureModeRowsAgreeWithTheExistingManualTable(ExposureMode mode, ModeDial dial)
    {
        var old = ExposureModeRules.For(mode);
        var rules = ParameterAvailability.For(new BodyState(dial, LensReportsApertureRange: true));

        Assert.Equal(old.CanSetShutterSpeed, rules.ShutterSpeed.IsSettable);
        Assert.Equal(old.CanSetAperture, rules.Aperture.IsSettable);
        Assert.Equal(old.CanSetExposureCompensation, rules.ExposureCompensation.IsSettable);
        Assert.Equal(old.CanUseAeLock, rules.AeLock.IsSettable);
        Assert.Equal(old.CanSetBulbDuration, rules.BulbDuration.IsSettable);
        Assert.Equal(old.CanPressDustRemoval, rules.DustRemoval.IsSettable);
    }

    [Theory]
    [InlineData(ModeDial.AutoPicture)]
    [InlineData(ModeDial.Portrait)]
    [InlineData(ModeDial.Landscape)]
    [InlineData(ModeDial.Macro)]
    [InlineData(ModeDial.MovingObject)]
    [InlineData(ModeDial.NightScenePortrait)]
    [InlineData(ModeDial.FlashOff)]
    [InlineData(ModeDial.Scene)]
    [InlineData(ModeDial.Unknown)]
    public void InAPictureSceneOrUnknownPositionTheCameraRunsTheExposure(ModeDial dial)
    {
        var rules = ParameterAvailability.For(new BodyState(dial, LensReportsApertureRange: true));

        // TRACE: Tv written in Auto Picture was taken and not used. Manual p.105/p.144: AF mode, AF point and Custom Image
        // cannot be changed in Picture and Scene modes.
        Assert.Equal(Availability.CameraDecides, rules.ShutterSpeed.Availability);
        Assert.Equal(Availability.CameraDecides, rules.Aperture.Availability);
        Assert.Equal(Availability.CameraDecides, rules.AutoFocusMode.Availability);
        Assert.Equal(Availability.CameraDecides, rules.AfPoint.Availability);
        Assert.Equal(Availability.CameraDecides, rules.ImageTone.Availability);
        Assert.Equal(Availability.NotInThisMode, rules.BulbDuration.Availability);

        // Taken by the body in Auto Picture, effect on the shot not checked (F-5): never settable.
        Assert.Equal(Availability.Unverified, rules.Iso.Availability);
        Assert.Equal(Availability.Unverified, rules.ExposureCompensation.Availability);
        Assert.Equal(Availability.Unverified, rules.WhiteBalance.Availability);
        // Metering and colour space were seen in the shot in Auto Picture (EXIF, 30 Nov 2026), in no other position.
        var seenInTheShot = dial == ModeDial.AutoPicture ? Availability.Settable : Availability.Unverified;
        Assert.Equal(seenInTheShot, rules.AeMetering.Availability);
        Assert.Equal(seenInTheShot, rules.ColorSpace.Availability);

        Assert.True(rules.DriveMode.IsSettable);
        Assert.True(rules.FileFormat.IsSettable);
        Assert.All(new[] { rules.ShutterSpeed, rules.Aperture, rules.Iso }, r => Assert.False(string.IsNullOrWhiteSpace(r.Reason)));
    }

    [Fact]
    public void FlashOffHasNoFlashAndOtherPictureModesKeepIt()
    {
        Assert.Equal(Availability.NotInThisMode, ParameterAvailability.For(new BodyState(ModeDial.FlashOff)).FlashMode.Availability);
        Assert.True(ParameterAvailability.For(new BodyState(ModeDial.AutoPicture)).FlashMode.IsSettable);
    }

    [Fact]
    public void SvIsoIsSettable() =>   // F-6, 1 Dec 2026: the body takes the USB write in Sv
        Assert.Equal(Availability.Settable, ParameterAvailability.For(new BodyState(ModeDial.SensitivityPriority)).Iso.Availability);

    [Theory]
    [InlineData(ModeDial.Manual, Availability.NotInThisMode)]
    [InlineData(ModeDial.Bulb, Availability.NotInThisMode)]
    [InlineData(ModeDial.Program, Availability.Settable)]
    public void EvFollowsTheManual(ModeDial dial, Availability expected) =>
        Assert.Equal(expected, ParameterAvailability.For(new BodyState(dial)).ExposureCompensation.Availability);

    [Theory]
    [InlineData(ModeDial.AperturePriority, Availability.CameraDecides)]
    [InlineData(ModeDial.ShutterPriority, Availability.CameraDecides)]   // the body runs as Av with the ring off A
    [InlineData(ModeDial.Manual, Availability.Settable)]
    [InlineData(ModeDial.Bulb, Availability.NotInThisMode)]
    public void ALensWithItsRingOffATakesTheApertureAway(ModeDial dial, Availability shutter)
    {
        var rules = ParameterAvailability.For(new BodyState(dial, LensReportsApertureRange: false));

        Assert.Equal(Availability.NotWithThisLens, rules.Aperture.Availability);
        Assert.Equal(shutter, rules.ShutterSpeed.Availability);
    }

    [Fact]
    public void AnUnknownLensDoesNotRestrictAnything() =>
        Assert.True(ParameterAvailability.For(new BodyState(ModeDial.AperturePriority, LensReportsApertureRange: null)).Aperture.IsSettable);

    [Fact]
    public void ADisconnectedStatusGivesTheUnknownRow()
    {
        var state = BodyState.From(CameraStatus.Disconnected());

        Assert.Equal(ModeDial.Unknown, state.Dial);
        Assert.False(ParameterAvailability.For(state).ShutterSpeed.IsSettable);
    }

    [Fact]
    public void TheStateComesFromTheCameraNotFromAUiPick()
    {
        var status = new CameraStatus { IsConnected = true, ModeDial = ModeDial.AperturePriority, LensReportsApertureRange = true };

        var rules = ParameterAvailability.For(status);

        Assert.False(rules.ShutterSpeed.IsSettable);   // a bracket picked "for M" cannot run while the dial is on Av
        Assert.True(rules.Aperture.IsSettable);
    }

    // ---- battery stage 3a ------------------------------------------------------------------------------------------

    [Fact]
    public void ToCoreCarriesTheRawBatteryBytesOnlyFromARawDump()
    {
        var profile = new K200DProfile();
        var dump = new byte[profile.StatusBufferSize];
        dump[0x168] = 0x9D;   // fresh NiMH at rest (TRACE 21 Nov 2026)
        dump[0x169] = 0x84;

        var status = PentaxPslrCameraService.ToCore(profile.ParseStatus(dump), raw: dump);

        Assert.Equal(157, status.BatteryRestRaw);
        Assert.Equal(132, status.BatteryLoadRaw);
        Assert.Null(status.Battery);                                     // still not a level
        Assert.Null(PentaxPslrCameraService.ToCore(profile.ParseStatus(dump)).BatteryRestRaw);
    }

    [Fact]
    public void AllZeroBatteryBytesAreNoReadingNotAFlatBattery()
    {
        var dump = new byte[K200DProfile_StatusBufferSize];

        Assert.Null(Pentax.Pslr.Diagnostics.K200dBatteryDecoder.ReadRaw(dump));
        Assert.Null(Pentax.Pslr.Diagnostics.K200dBatteryDecoder.ReadRaw(new byte[10]));
    }

    [Theory]
    [InlineData(157, false)]
    [InlineData(132, false)]
    [InlineData(127, false)]
    [InlineData(126, true)]
    [InlineData(121, true)]
    public void TheLinkLostHintNamesFlatCellsOnlyNearSwitchOff(int rest, bool named)
    {
        Assert.Equal(named, BatteryHints.LinkLostHint(rest) is not null);
        Assert.Equal(named, BatteryHints.ToolTip(rest, rest - 25).Contains("close to where the camera switches off", StringComparison.Ordinal));
    }

    [Fact]
    public void TheTooltipGivesTheRawReadingOrSaysNothingIsReported()
    {
        Assert.Contains("157 at rest / 132 under load", BatteryHints.ToolTip(157, 132));
        Assert.Contains("uncalibrated", BatteryHints.ToolTip(157, 132));
        Assert.Contains("No battery reading from the camera yet", BatteryHints.ToolTip(null, null));
        Assert.DoesNotContain("does not send", BatteryHints.ToolTip(null, null)); // stage 3a: it does send the raw bytes
        Assert.Contains("right after a shot", BatteryHints.ToolTip(150, 120, afterShot: true));
        Assert.DoesNotContain("right after a shot", BatteryHints.ToolTip(150, 120));
        Assert.Null(BatteryHints.LinkLostHint(null));
    }

    [Fact]
    public void TheStatusRowShowsAnApproximateLevelWithTheRawReading()
    {
        Assert.Equal("Full (approximate) - last reading 157 at rest / 132 under load (uncalibrated, about 157 fresh, 121 at switch-off).",
            BatteryHints.RowText(157, 132));
        Assert.StartsWith("Nearly flat (approximate) - last reading 121", BatteryHints.RowText(121, 101));
        Assert.Contains("right after a shot", BatteryHints.RowText(150, 120, afterShot: true));
        Assert.StartsWith("No reading yet", BatteryHints.RowText(null, null));
        Assert.DoesNotContain("%", BatteryHints.RowText(157, 132));
    }

    // ---- battery stage 3b: provisional four-step level (one set of NiMH cells, TRACE 21 Nov 2026) -------------------

    [Theory]
    [InlineData(157, BatteryGauge.Full)]        // fresh NiMH at rest
    [InlineData(155, BatteryGauge.Full)]        // fresh, after 20 frames
    [InlineData(146, BatteryGauge.Full)]
    [InlineData(145, BatteryGauge.PartlyUsed)]
    [InlineData(135, BatteryGauge.PartlyUsed)]  // LCD "almost empty" after long use, "half" after a restart
    [InlineData(134, BatteryGauge.PartlyUsed)]
    [InlineData(133, BatteryGauge.Low)]
    [InlineData(129, BatteryGauge.Low)]         // the long series' plateau
    [InlineData(124, BatteryGauge.Low)]
    [InlineData(123, BatteryGauge.Critical)]
    [InlineData(121, BatteryGauge.Critical)]    // last reading before switch-off
    public void TheRestReadingMapsToAnApproximateLevel(int rest, BatteryGauge expected) =>
        Assert.Equal(expected, BatteryHints.Gauge(rest));

    [Fact]
    public void NoReadingIsNoLevel_AndTheTooltipCallsTheLevelApproximate()
    {
        Assert.Null(BatteryHints.Gauge(null));
        Assert.StartsWith("Battery (approximate): Full.", BatteryHints.ToolTip(157, 132));
        Assert.StartsWith("Battery (approximate): Low.", BatteryHints.ToolTip(129, 108));
        Assert.Contains("157 at rest / 132 under load", BatteryHints.ToolTip(157, 132));
        Assert.DoesNotContain("approximate", BatteryHints.ToolTip(null, null));
    }

    private const int K200DProfile_StatusBufferSize = 408;

    private static void PutUInt32(byte[] buffer, int offset, uint value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset, 4), value);

    private static void PutInt32(byte[] buffer, int offset, int value) =>
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(buffer.AsSpan(offset, 4), value);
}
