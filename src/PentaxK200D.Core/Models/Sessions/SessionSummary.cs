namespace PentaxK200D.Core.Models.Sessions;

/// <summary>
/// What the start window's "Recent sessions" list shows for one session folder (photo-sessions design §5.1 /
/// stage 1). Computed from directory metadata only.
/// </summary>
public sealed record SessionSummary
{
    public required string FolderPath { get; init; }

    /// <summary>False when the folder does not exist or cannot be listed; every count is then zero.</summary>
    public required bool IsFolderAvailable { get; init; }

    /// <summary>Kept frames in the folder root (a RAW+JPEG pair counts once).</summary>
    public int FrameCount { get; init; }

    /// <summary>Kept test shots in <c>_test</c>.</summary>
    public int TestShotCount { get; init; }

    /// <summary>Newest frame, or null when there are none. Use <see cref="SessionFrame.PreviewSourcePath"/>
    /// for the thumbnail.</summary>
    public SessionFrame? NewestFrame { get; init; }

    public string? NewestFramePath => NewestFrame?.FilePath;

    /// <summary>Bytes of all frames and kept test shots (masters plus companions). Other files in the folder
    /// are not counted.</summary>
    public long TotalBytes { get; init; }

    /// <summary>Why the folder could not be read, when <see cref="IsFolderAvailable"/> is false.</summary>
    public string? Message { get; init; }
}
