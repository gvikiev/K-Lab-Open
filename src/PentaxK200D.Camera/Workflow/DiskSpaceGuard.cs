using PentaxK200D.Core.Models;

namespace PentaxK200D.Camera.Workflow;

/// <summary>How the free space on the session's drive compares with what the next frames need.</summary>
public enum DiskSpaceLevel
{
    /// <summary>The free space could not be read (a network path, a drive that went away) - never a reason to refuse.</summary>
    Unknown,
    Enough,

    /// <summary>Below the photographer's warning threshold (Settings), still room for frames.</summary>
    Low,

    /// <summary>Below the hard floor: a frame might not fit, or would leave Windows with almost nothing.</summary>
    Critical
}

/// <summary>
/// FR v1.0 FR-TRF-07 / FR-INT-08 (21 Nov 2026): the free-space rules of a shot and of a series. The floor is 200 MB or two
/// frames, whichever is more: a frame that fails to save stays in the camera (P0-3), but a full system drive hurts more than
/// the shot. Before the session has a kept frame to average, a frame is assumed at its format's worst case on the K200D
/// (10 MP: JPEG ★★★ up to about 8 MB, PEF/DNG up to about 20 MB) - an estimate, not a measurement.
/// </summary>
public static class DiskSpaceGuard
{
    private const long Mb = 1024L * 1024;
    public const long FloorBytes = 200 * Mb;

    public static long Floor(long expectedShotBytes) => Math.Max(FloorBytes, 2 * Math.Max(0, expectedShotBytes));

    public static DiskSpaceLevel Classify(long? freeBytes, long lowThresholdBytes, long expectedShotBytes)
    {
        if (freeBytes is not { } free)
        {
            return DiskSpaceLevel.Unknown;
        }

        if (free < Floor(expectedShotBytes))
        {
            return DiskSpaceLevel.Critical;
        }

        return free < lowThresholdBytes ? DiskSpaceLevel.Low : DiskSpaceLevel.Enough;
    }

    /// <summary>The bytes one more frame is expected to take: the session's own average once there is one.</summary>
    public static long ExpectedShotBytes(long? averageSoFar, CaptureFileFormat format, bool companion)
    {
        if (averageSoFar is > 0)
        {
            return averageSoFar.Value;
        }

        var master = format is CaptureFileFormat.Pef or CaptureFileFormat.Dng ? 20 * Mb : 8 * Mb;
        return companion && format is CaptureFileFormat.Pef or CaptureFileFormat.Dng ? master + (8 * Mb) : master;
    }

    /// <summary>How many more frames fit while the floor stays free.</summary>
    public static long FramesThatFit(long freeBytes, long expectedShotBytes) =>
        expectedShotBytes <= 0 ? long.MaxValue : Math.Max(0, (freeBytes - Floor(expectedShotBytes)) / expectedShotBytes);
}
