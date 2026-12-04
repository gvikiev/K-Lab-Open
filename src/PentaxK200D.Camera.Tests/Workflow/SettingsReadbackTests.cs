// These tests check that an exposure mode in CameraSettingsUpdate (obsolete) is never sent or is reported as skipped.
#pragma warning disable CS0618
using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>FR v1.0 FR-CAM-03 (21 Nov 2026): after Apply, what the camera reports in the same session is compared with what
/// was sent, so "the camera did not take it" is said instead of assumed away.</summary>
public sealed class SettingsReadbackTests
{
    [Fact]
    public void Values_the_camera_took_produce_no_warning()
    {
        var sent = new CameraSettingsUpdate { ShutterSpeed = "1/125", Aperture = "5.6", DriveMode = DriveMode.ContinuousHi };
        var after = new CameraStatus { IsConnected = true, SetShutterSpeed = "1/125", SetAperture = "5.6", DriveModeValue = DriveMode.ContinuousHi };

        Assert.Empty(SettingsReadback.Mismatches(sent, after));
    }

    [Fact]
    public void A_shutter_speed_written_differently_but_equal_is_the_same()
    {
        var sent = new CameraSettingsUpdate { ShutterSpeed = "2", Aperture = "f/8" };
        var after = new CameraStatus { IsConnected = true, SetShutterSpeed = "2/1", SetAperture = "8" };

        Assert.Empty(SettingsReadback.Mismatches(sent, after));
    }

    [Fact]
    public void A_value_the_camera_did_not_take_is_named_with_both_values()
    {
        var sent = new CameraSettingsUpdate { ShutterSpeed = "1/500", ExposureMode = ExposureMode.Manual };
        var after = new CameraStatus
        {
            IsConnected = true, SetShutterSpeed = "1/250", ExposureModeValue = ExposureMode.AperturePriority, ExposureMode = "Av"
        };

        var mismatches = SettingsReadback.Mismatches(sent, after);

        Assert.Equal(2, mismatches.Count);
        Assert.Contains(mismatches, m => m.Contains("Shutter", StringComparison.Ordinal) && m.Contains("1/500", StringComparison.Ordinal) && m.Contains("1/250", StringComparison.Ordinal));
        Assert.Contains(mismatches, m => m.Contains("mode dial", StringComparison.Ordinal));
    }

    [Fact]
    public void Nothing_reported_back_is_not_a_mismatch()
    {
        var sent = new CameraSettingsUpdate { ShutterSpeed = "1/125", Aperture = "5.6", AutoFocusMode = AutoFocusMode.AfC, Iso = "400" };
        var after = new CameraStatus { IsConnected = true };

        Assert.Empty(SettingsReadback.Mismatches(sent, after));
    }
}
