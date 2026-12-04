using PentaxK200D.Camera.Sessions;
using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Library;

/// <summary>
/// Review RV-O3: what Review mode opens - a session (cache in its <c>.k200d</c>) or a plain folder (cache in the
/// library, never inside the folder).
/// </summary>
public abstract record PhotoSource(string FolderPath, string DisplayName)
{
    public abstract string CacheFolder { get; }

    public abstract bool IsSession { get; }

    public string AnalysisFolder => Path.Combine(CacheFolder, SessionCacheKeys.AnalysisFolderName);

    public string ThumbnailsFolder => Path.Combine(CacheFolder, SessionCacheKeys.ThumbnailsFolderName);

    public string MarksFilePath => Path.Combine(CacheFolder, SessionMarksStore.FileName);

    /// <summary>The source for a folder: a session when it holds <c>session.json</c> (its marks and analyses are the ones Session
    /// uses, RV-O4), otherwise a plain folder with its cache under <paramref name="libraryRoot"/> (RV-O3). Review and Rules both
    /// use this, so they read and write one cache per folder (final review I2). The path is normalised; no file is touched.</summary>
    public static PhotoSource ForFolder(string folderPath, string libraryRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
        var name = Path.GetFileName(full) is { Length: > 0 } leaf ? leaf : full;
        return File.Exists(Path.Combine(full, SessionFolderLayout.SessionFileName))
            ? new SessionPhotoSource(full, name)
            : new FolderPhotoSource(full, name, libraryRoot);
    }
}

public sealed record SessionPhotoSource(string FolderPath, string DisplayName) : PhotoSource(FolderPath, DisplayName)
{
    public override string CacheFolder => Path.Combine(FolderPath, SessionFolderLayout.CacheFolderName);

    public override bool IsSession => true;
}

public sealed record FolderPhotoSource(string FolderPath, string DisplayName, string LibraryRoot) : PhotoSource(FolderPath, DisplayName)
{
    public override string CacheFolder => LibraryFolderLayout.CacheFolderFor(FolderPath, LibraryRoot);

    public override bool IsSession => false;
}
