namespace PentaxK200D.Core.Models;

/// <summary>
/// 18 Nov 2026 UX audit 4.1 / roadmap A4: download the frames still sitting in the camera's buffer (a shot taken
/// from the body's own shutter button, or one stranded by an interrupted capture) into <see cref="OutputDirectory"/>.
/// ⚠ Hardware-unverified (I-05): that the buffer mask lists exactly those frames, and which buffer type a frame
/// of unknown origin downloads as - see <c>PentaxPslrCameraService.ImportPendingFramesAsync</c>.
/// </summary>
public sealed class ImportRequest
{
    public required string OutputDirectory { get; init; }

    public string OutputFilePrefix { get; init; } = "import";

    /// <summary>The format tried first (the app's current file format); the others are tried only when that one's
    /// download fails its signature check.</summary>
    public CaptureFileFormat PreferredFormat { get; init; } = CaptureFileFormat.Jpeg;
}

/// <param name="CompanionFilePath">The camera's JPEG of a RAW frame, saved under the same name; null when there was
/// none.</param>
public sealed record ImportedFrame(int BufferNumber, string FilePath, CaptureFileFormat Format, string? CompanionFilePath = null);

public sealed class ImportResult
{
    public required bool Success { get; init; }

    public IReadOnlyList<ImportedFrame> Frames { get; init; } = [];

    /// <summary>Frames still in the camera afterwards (failed, skipped or not attempted) - never deleted unsaved.</summary>
    public int LeftInCamera { get; init; }

    public string? ErrorMessage { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = [];

    public CameraStatus? Status { get; init; }
}
