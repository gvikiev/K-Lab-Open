namespace PentaxK200D.Camera.Broker;

/// <summary>
/// 18 Nov 2026 UX audit, section 7 (broker): the elevated camera helper writes captured files to a folder the app names.
/// Without a check, a compromised app process could use the helper to create folders and files in protected places
/// (the Windows or Program Files folders). This policy is the static half of the check; the broker adds the dynamic
/// half - a probe write made <em>as the connected user</em> (<c>NamedPipeServerStream.RunAsClient</c>) - so the helper
/// only writes where the user could write anyway.
/// <para>
/// Rules: a fully qualified local or UNC path; never inside the Windows, Program Files or ProgramData folders or a
/// drive root; no reparse point (junction, symbolic link) on the existing part of the path, because a link swapped in
/// after the probe could redirect the elevated write.
/// </para>
/// </summary>
public static class BrokerOutputPolicy
{
    /// <summary>Returns why <paramref name="directory"/> may not be used by the elevated helper, or null when the static
    /// rules allow it. <paramref name="protectedRoots"/> defaults to the machine's own system folders.</summary>
    public static string? Check(string? directory, IEnumerable<string>? protectedRoots = null)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return "No output folder was given.";
        }

        string full;
        try
        {
            if (!Path.IsPathFullyQualified(directory))
            {
                return $"The output folder '{directory}' is not a full path.";
            }

            full = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return $"The output folder '{directory}' is not a valid path: {ex.Message}";
        }

        if (full.StartsWith(@"\\?\", StringComparison.Ordinal) || full.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return "Device paths are not allowed as the output folder.";
        }

        var root = Path.GetPathRoot(full)?.TrimEnd('\\', '/') ?? string.Empty;
        if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase))
        {
            return "A drive root is not allowed as the output folder - choose a folder on it.";
        }

        foreach (var protectedRoot in (protectedRoots ?? SystemRoots()).Where(r => !string.IsNullOrWhiteSpace(r)))
        {
            var normalized = protectedRoot.TrimEnd('\\', '/');
            if (string.Equals(full, normalized, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(normalized + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return $"The output folder may not be inside the system folder '{normalized}'.";
            }
        }

        if (FindReparsePoint(full) is { } link)
        {
            return $"The output folder path goes through a link or junction ('{link}'), which the camera helper does not follow.";
        }

        return null;
    }

    /// <summary>The existing part of the path, walked from the folder up to (not including) the root; the first
    /// component that is a reparse point, or null.</summary>
    internal static string? FindReparsePoint(string fullPath)
    {
        var root = Path.GetPathRoot(fullPath);
        for (var current = fullPath; !string.IsNullOrEmpty(current) && !string.Equals(current, root, StringComparison.OrdinalIgnoreCase);
             current = Path.GetDirectoryName(current))
        {
            try
            {
                var info = new DirectoryInfo(current);
                if (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    return current;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>Review 20 Nov 2026: called by the elevated helper itself after the probe write made as the user has created
    /// the folder. A folder the user can reach but the helper cannot see is almost always a mapped network drive: under UAC
    /// the administrator token does not get the user's drive mappings, so every capture would fail after its exposure.
    /// Returns the reason, or null when the helper sees the folder.</summary>
    public static string? CheckVisibleToHelper(string folder)
    {
        try
        {
            if (Directory.Exists(folder))
            {
                return null;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return $"the camera helper cannot open '{folder}' ({ex.Message}).";
        }

        return NotVisibleReason(folder);
    }

    /// <summary>Why the helper cannot see <paramref name="folder"/>. Review 21 Nov 2026: a <c>\\server\share</c> path is not
    /// a drive mapping - the usual cause there is a share sign-in made only in the user's normal session (the
    /// administrator token gets its own network logon), so the advice differs. ⚠ Hardware-unverified on a real NAS.</summary>
    internal static string NotVisibleReason(string folder)
    {
        var root = Path.GetPathRoot(folder) ?? folder;
        if (root.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return $"the camera helper (running as administrator) cannot reach the network folder '{folder}'. The share "
                   + "probably needs a sign-in that was made only for your normal session - save the share's user name and "
                   + "password in Windows Credential Manager (Windows credentials, server name as the address), or choose a local folder.";
        }

        return $"the camera helper (running as administrator) cannot see '{folder}'. A mapped network drive such as '{root}' "
               + "is not visible to programs running as administrator - use the network path (\\\\server\\share\\...) or a local folder.";
    }

    private static IEnumerable<string> SystemRoots()
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    }
}
