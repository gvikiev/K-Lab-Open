using PentaxK200D.Camera.Diagnostics;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests.Diagnostics;

/// <summary>FR v1.0 FR-CON-08 (21 Nov 2026): a compatibility check - Windows, rights and helper, folders, the camera - with an
/// action for each problem, written as a report for support.</summary>
public sealed class CompatibilityCheckTests
{
    [Theory]
    [InlineData(10, 0, 19045, true, CheckOutcome.Pass)]
    [InlineData(10, 0, 22631, true, CheckOutcome.Pass)]
    [InlineData(6, 1, 7601, true, CheckOutcome.Fail)]
    [InlineData(10, 0, 19045, false, CheckOutcome.Fail)]
    public void Windows_10_or_11_on_64_bit_is_required(int major, int minor, int build, bool is64, CheckOutcome expected) =>
        Assert.Equal(expected, CompatibilityCheck.Windows(new Version(major, minor, build), is64).Outcome);

    [Fact]
    public void A_camera_that_answers_passes_with_its_model_and_firmware()
    {
        var item = CompatibilityCheck.Camera(new CameraStatus { IsConnected = true, CameraModel = "K200D", FirmwareVersion = "1.00", ExposureMode = "Manual" }, null);

        Assert.Equal(CheckOutcome.Pass, item.Outcome);
        Assert.Contains("K200D", item.Detail, StringComparison.Ordinal);
        Assert.Contains("1.00", item.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_camera_not_found_points_at_the_PC_usb_mode_and_the_cable()
    {
        var item = CompatibilityCheck.Camera(CameraStatus.Disconnected("No Pentax camera found. Check that it's connected..."), null);

        Assert.Equal(CheckOutcome.Fail, item.Outcome);
        Assert.Contains("[PC]", item.Advice, StringComparison.Ordinal);
        Assert.Contains("cable", item.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public void A_refused_helper_prompt_points_at_the_prompt()
    {
        var item = CompatibilityCheck.Camera(null, "Access denied to the camera (Windows error 5). Run K-Lab as Administrator.");

        Assert.Equal(CheckOutcome.Fail, item.Outcome);
        Assert.Contains("camera helper", item.Advice, StringComparison.Ordinal);
    }

    [Fact]
    public void A_folder_that_cannot_be_written_fails_and_low_space_warns()
    {
        Assert.Equal(CheckOutcome.Fail, CompatibilityCheck.Folder("Session folder", @"D:\x", exists: true, writable: false, freeBytes: 10L << 30).Outcome);
        Assert.Equal(CheckOutcome.Warn, CompatibilityCheck.Folder("Session folder", @"D:\x", exists: true, writable: true, freeBytes: 300L << 20).Outcome);
        Assert.Equal(CheckOutcome.Pass, CompatibilityCheck.Folder("Session folder", @"D:\x", exists: true, writable: true, freeBytes: 10L << 30).Outcome);
    }

    [Fact]
    public void The_report_lists_every_check_with_its_outcome_and_advice()
    {
        CheckItem[] items =
        [
            new("Windows", CheckOutcome.Pass, "Windows 10.0.19045, 64-bit"),
            new("Camera", CheckOutcome.Fail, "not found", "Set USB Connection to [PC].")
        ];

        var report = CompatibilityCheck.Report(items, new DateTimeOffset(2026, 11, 21, 18, 0, 0, TimeSpan.Zero), "0.9.0");

        Assert.Contains("[PASS] Windows", report, StringComparison.Ordinal);
        Assert.Contains("[FAIL] Camera", report, StringComparison.Ordinal);
        Assert.Contains("Set USB Connection to [PC].", report, StringComparison.Ordinal);
        Assert.Contains("1 problem", report, StringComparison.Ordinal);
    }
}
