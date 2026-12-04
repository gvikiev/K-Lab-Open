using PentaxK200D.Camera.Workflow;
using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Tests.Workflow;

/// <summary>FR v1.0 FR-TRF-07 / FR-INT-08 (21 Nov 2026): warn when the session's drive runs low, refuse a shot that may not
/// fit, and tell before a long series whether its frames fit.</summary>
public sealed class DiskSpaceGuardTests
{
    private const long Mb = 1024L * 1024;
    private const long Gb = 1024 * Mb;

    [Theory]
    [InlineData(5 * Gb, DiskSpaceLevel.Enough)]
    [InlineData(800 * Mb, DiskSpaceLevel.Low)]
    [InlineData(150 * Mb, DiskSpaceLevel.Critical)]
    public void Free_space_is_judged_against_the_warning_threshold_and_a_hard_floor(long free, DiskSpaceLevel expected) =>
        Assert.Equal(expected, DiskSpaceGuard.Classify(free, lowThresholdBytes: Gb, expectedShotBytes: 20 * Mb));

    [Fact]
    public void The_floor_is_at_least_two_frames_of_the_size_this_session_writes() =>
        Assert.Equal(DiskSpaceLevel.Critical, DiskSpaceGuard.Classify(250 * Mb, lowThresholdBytes: 0, expectedShotBytes: 150 * Mb));

    [Fact]
    public void Unknown_free_space_is_never_a_reason_to_refuse() =>
        Assert.Equal(DiskSpaceLevel.Unknown, DiskSpaceGuard.Classify(null, Gb, 20 * Mb));

    [Theory]
    [InlineData(CaptureFileFormat.Jpeg, false, 8)]
    [InlineData(CaptureFileFormat.Pef, false, 20)]
    [InlineData(CaptureFileFormat.Pef, true, 28)]
    public void Without_shots_to_average_a_frame_is_assumed_at_its_formats_worst_case(CaptureFileFormat format, bool companion, long megabytes) =>
        Assert.Equal(megabytes * Mb, DiskSpaceGuard.ExpectedShotBytes(averageSoFar: null, format, companion));

    [Fact]
    public void A_series_that_does_not_fit_reports_how_many_frames_will() =>
        Assert.Equal(40, DiskSpaceGuard.FramesThatFit(freeBytes: 1000 * Mb, expectedShotBytes: 20 * Mb));

    [Fact]
    public void The_frames_that_fit_leave_the_floor_free() =>
        Assert.Equal(0, DiskSpaceGuard.FramesThatFit(freeBytes: 150 * Mb, expectedShotBytes: 20 * Mb));
}
