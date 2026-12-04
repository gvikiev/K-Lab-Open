namespace PentaxK200D.Core.Models.Sessions;

/// <summary>
/// One frame found in a session folder (photo-sessions design §4.1, §7 / stage 1): a RAW master
/// (<c>.PEF</c>/<c>.DNG</c>) with its same-base-name JPEG companion, or a lone JPEG. Built from directory
/// metadata only - no pixel data is ever read to produce it.
/// </summary>
public sealed record SessionFrame
{
    /// <summary>The master file: the RAW when there is one, otherwise the JPEG.</summary>
    public required string FilePath { get; init; }

    /// <summary>Same-base-name JPEG beside a RAW master, or null.</summary>
    public string? CompanionFilePath { get; init; }

    /// <summary>Last-write time of the master file (UTC). Frames are sorted newest first by this.</summary>
    public required DateTimeOffset FileTimeUtc { get; init; }

    /// <summary>Size of the master plus the companion, in bytes.</summary>
    public required long TotalBytes { get; init; }

    /// <summary>True for a kept test shot from the session's <c>_test</c> subfolder.</summary>
    public bool IsTestShot { get; init; }

    /// <summary>The file to decode for a preview - the app's existing "preview source is
    /// <c>CompanionFilePath ?? FilePath</c>" rule. Thumbnails/registry still keep <see cref="FilePath"/>.</summary>
    public string PreviewSourcePath => CompanionFilePath ?? FilePath;

    public string FileName => System.IO.Path.GetFileName(FilePath);
}
