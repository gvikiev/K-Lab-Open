namespace PentaxK200D.Camera.Sessions;

/// <summary>
/// Decides whether a session folder may be sent to the Recycle Bin as a whole (photo-sessions stage 2 / §5.3, D9;
/// photo-sessions stage 2 review 7.3). A registry entry can point at any folder - the old flat output folder, a drive
/// root, the Pictures folder - so "delete the session folder" must never take the default root, another session or a
/// Windows shell folder with it. Pure path logic (no disk access) apart from <see cref="KnownShellFolders"/>.
/// </summary>
public static class SessionFolderDeletionGuard
{
    /// <summary>
    /// Returns why deleting <paramref name="targetFolder"/> is refused, or null when it may be deleted. Refused when the
    /// target is a drive root or not a full path; equal to or a parent of <paramref name="defaultRoot"/> (the default
    /// folder for new sessions); equal to or a parent of any of <paramref name="otherSessionFolders"/> (the open session
    /// and every other registered session - pass them without the target's own entry); or equal to or a parent of any of
    /// <paramref name="shellFolders"/>. Paths are compared normalised, case-insensitively, with a trailing separator, so
    /// <c>D:\Photo</c> is never treated as a parent of <c>D:\Photos</c>.
    /// </summary>
    public static string? GetRefusalReason(
        string targetFolder,
        string? defaultRoot,
        IEnumerable<string> otherSessionFolders,
        IEnumerable<string> shellFolders)
    {
        if (Normalize(targetFolder) is not { } target)
        {
            return $"'{targetFolder}' is not a full folder path.";
        }

        var root = Path.GetPathRoot(target);
        if (string.IsNullOrEmpty(root) || string.Equals(WithSeparator(root), target, StringComparison.OrdinalIgnoreCase))
        {
            return "It is a whole drive.";
        }

        if (Normalize(defaultRoot) is { } defaultFolder && IsSameOrParent(target, defaultFolder))
        {
            return string.Equals(target, defaultFolder, StringComparison.OrdinalIgnoreCase)
                ? "It is the default folder for new sessions (Settings)."
                : "It contains the default folder for new sessions (Settings).";
        }

        foreach (var other in otherSessionFolders)
        {
            if (Normalize(other) is { } otherFolder && IsSameOrParent(target, otherFolder))
            {
                return string.Equals(target, otherFolder, StringComparison.OrdinalIgnoreCase)
                    ? "Another session uses the same folder."
                    : $"It contains another session's folder ({TrimSeparator(otherFolder)}).";
            }
        }

        foreach (var shell in shellFolders)
        {
            if (Normalize(shell) is { } shellFolder && IsSameOrParent(target, shellFolder))
            {
                return string.Equals(target, shellFolder, StringComparison.OrdinalIgnoreCase)
                    ? "It is a Windows system or user folder."
                    : $"It contains a Windows system or user folder ({TrimSeparator(shellFolder)}).";
            }
        }

        return null;
    }

    /// <summary>True when <paramref name="parent"/> is <paramref name="path"/> itself or one of its ancestors.
    /// Both must be full paths; the comparison adds a trailing separator so a name prefix is not a parent.</summary>
    public static bool IsSameOrParent(string parent, string path)
    {
        var a = Normalize(parent);
        var b = Normalize(path);
        return a is not null && b is not null && b.StartsWith(a, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Windows shell folders a session folder must never be, or contain (Desktop, Documents, Pictures, the user
    /// profile, Windows, Program Files, …). Empty entries (not defined on this machine) are skipped.</summary>
    public static IReadOnlyList<string> KnownShellFolders()
    {
        Environment.SpecialFolder[] folders =
        [
            Environment.SpecialFolder.Desktop,
            Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.MyDocuments,
            Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.MyMusic,
            Environment.SpecialFolder.UserProfile,
            Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolder.CommonApplicationData,
            Environment.SpecialFolder.CommonPictures,
            Environment.SpecialFolder.CommonDocuments,
            Environment.SpecialFolder.CommonDesktopDirectory,
            Environment.SpecialFolder.Windows,
            Environment.SpecialFolder.System,
            Environment.SpecialFolder.SystemX86,
            Environment.SpecialFolder.ProgramFiles,
            Environment.SpecialFolder.ProgramFilesX86,
            Environment.SpecialFolder.CommonProgramFiles,
            Environment.SpecialFolder.CommonProgramFilesX86
        ];

        var result = new List<string>();
        foreach (var folder in folders)
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(path))
            {
                result.Add(path);
            }
        }

        // The user's Downloads folder has no SpecialFolder value; its usual location is covered by UserProfile anyway.
        return result;
    }

    /// <summary>Full path with exactly one trailing separator, or null when it is not a usable full path.</summary>
    private static string? Normalize(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var trimmed = path.Trim();
            if (!Path.IsPathFullyQualified(trimmed))
            {
                return null;
            }

            return WithSeparator(Path.GetFullPath(trimmed));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    // TrimEndingDirectorySeparator keeps the separator of a root ("D:\"), so only append one when it is missing.
    private static string WithSeparator(string path)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        return Path.EndsInDirectorySeparator(trimmed) ? trimmed : trimmed + Path.DirectorySeparatorChar;
    }

    private static string TrimSeparator(string path) => Path.TrimEndingDirectorySeparator(path);
}
