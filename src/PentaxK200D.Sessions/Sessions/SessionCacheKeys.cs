using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Sessions;

/// <summary>
/// Pure key and path logic for the session's disposable cache folder (photo-sessions stage 3b / §4.4):
/// <c>.k200d\thumbs\</c> (small strip JPEGs) and <c>.k200d\analysis\</c> (stored analysis results).
/// <para>
/// A key is the file's path <b>relative to the session folder</b> (so moving or renaming the whole session folder
/// keeps the cache valid), plus its size and last-write time - a re-written or replaced file can never be served
/// a stale entry. The key text is hashed into the file name, so names stay short and contain no path characters.
/// Nothing here writes to disk, and nothing is ever written into a photo file: the WIC/JPEG encoding and the JSON
/// store live in the application, outside this library.
/// </para>
/// </summary>
public static class SessionCacheKeys
{
    /// <summary><c>.k200d\thumbs</c> - strip thumbnails.</summary>
    public const string ThumbnailsFolderName = "thumbs";

    /// <summary><c>.k200d\analysis</c> - stored analysis results.</summary>
    public const string AnalysisFolderName = "analysis";

    /// <summary>Width of a cached strip thumbnail, in pixels (the tile is 96 px wide; 320 covers high-DPI screens).</summary>
    public const int ThumbnailPixelWidth = 320;

    public static string CacheFolder(string sessionFolder) =>
        Path.Combine(sessionFolder, SessionFolderLayout.CacheFolderName);

    public static string ThumbnailsFolder(string sessionFolder) =>
        Path.Combine(CacheFolder(sessionFolder), ThumbnailsFolderName);

    public static string AnalysisFolder(string sessionFolder) =>
        Path.Combine(CacheFolder(sessionFolder), AnalysisFolderName);

    /// <summary>
    /// <c>relative-path|size|last-write-ticks</c>. The relative path is upper-cased invariantly (Windows paths are
    /// case-insensitive) and uses backslashes; a file outside the session folder - on another drive, or on the same
    /// drive but above or beside the folder (a "..\" relative path) - keeps its full path.
    /// </summary>
    public static string Fingerprint(string sessionFolder, string filePath, long length, DateTime lastWriteUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionFolder);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);

        var relative = Path.GetRelativePath(sessionFolder, filePath);
        if (Path.IsPathRooted(relative) || IsOutsideFolder(relative))
        {
            relative = Path.GetFullPath(filePath);
        }

        var normalized = relative.Replace('/', '\\').ToUpperInvariant();
        var ticks = DateTime.SpecifyKind(lastWriteUtc, DateTimeKind.Utc).Ticks;
        return string.Create(CultureInfo.InvariantCulture, $"{normalized}|{length}|{ticks}");
    }

    private static bool IsOutsideFolder(string relative) =>
        relative == ".." || relative.StartsWith(@"..\", StringComparison.Ordinal) || relative.StartsWith("../", StringComparison.Ordinal);

    /// <summary>Reads the size and last-write time of <paramref name="filePath"/> and builds its
    /// <see cref="Fingerprint(string, string, long, DateTime)"/>; null when the file is missing or unreadable - an
    /// uncacheable file is safer than a wrong hit.</summary>
    public static string? TryFingerprint(string sessionFolder, string? filePath)
    {
        if (string.IsNullOrWhiteSpace(sessionFolder) || string.IsNullOrWhiteSpace(filePath))
        {
            return null;
        }

        try
        {
            var info = new FileInfo(filePath);
            return info.Exists ? Fingerprint(sessionFolder, info.FullName, info.Length, info.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>File name of a cached thumbnail for a preview source with this fingerprint, e.g.
    /// <c>3f2a…c1.jpg</c>. The width is part of the hash, so a changed thumbnail size never reuses an old file.
    /// "thumb2": since the upright preview (20 Nov 2026) thumbnails are stored turned by EXIF Orientation; the version in
    /// the hash keeps the older, unturned files from ever being shown (they are simply re-made).</summary>
    public static string ThumbnailFileName(string sourceFingerprint, int pixelWidth = ThumbnailPixelWidth)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFingerprint);
        return Hash(string.Create(CultureInfo.InvariantCulture, $"thumb2|{pixelWidth}|{sourceFingerprint}")) + ".jpg";
    }

    /// <summary>The name the same thumbnail had before the upright preview ("thumb", unturned). Final review (plan 3) minor: the
    /// strip loader deletes it when it writes the new file, so old caches do not keep orphaned files forever.</summary>
    public static string LegacyThumbnailFileName(string sourceFingerprint, int pixelWidth = ThumbnailPixelWidth)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceFingerprint);
        return Hash(string.Create(CultureInfo.InvariantCulture, $"thumb|{pixelWidth}|{sourceFingerprint}")) + ".jpg";
    }

    /// <summary>The key of a stored analysis result: primary file + companion file (or <c>-</c>) fingerprints. The
    /// metrics version is deliberately <b>not</b> part of it - it is stored inside the entry and compared on load, so
    /// a result from an older metric definition is replaced in place rather than left behind as an orphan.</summary>
    public static string AnalysisKey(string primaryFingerprint, string? companionFingerprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(primaryFingerprint);
        return $"analysis|{primaryFingerprint}|{(string.IsNullOrWhiteSpace(companionFingerprint) ? "-" : companionFingerprint)}";
    }

    /// <summary>File name of a stored analysis result for <paramref name="analysisKey"/>, e.g. <c>3f2a…c1.json</c>.</summary>
    public static string AnalysisFileName(string analysisKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(analysisKey);
        return Hash(analysisKey) + ".json";
    }

    /// <summary>ONNX plan v7 F-3: file name of the stored scene report (second analysis phase) for the same frame, e.g.
    /// <c>9b1e…07.scene.json</c> - its own hash ("scene1"), so it never collides with <see cref="AnalysisFileName"/>; a model
    /// change makes only this file stale.</summary>
    public static string SceneFileName(string analysisKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(analysisKey);
        return Hash("scene1|" + analysisKey) + ".scene.json";
    }

    /// <summary>First 128 bits of SHA-256, lower-case hex: collision-safe for a cache and short enough for any path.</summary>
    private static string Hash(string text)
    {
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexStringLower(digest.AsSpan(0, 16));
    }
}
