using PentaxK200D.Core.Models.Sessions;

namespace PentaxK200D.Camera.Sessions;

/// <summary>What is already in a folder the user picked for a new session (photo-sessions stage 2 / §5.1).</summary>
public enum SessionFolderState
{
    /// <summary>The folder does not exist yet; creating the session creates it.</summary>
    Missing,

    /// <summary>The folder exists and is empty.</summary>
    Empty,

    /// <summary>The folder already has <c>session.json</c> - open it instead of creating a new session.</summary>
    ExistingSession,

    /// <summary>The folder has other files but no <c>session.json</c>: ask "Create a session in this folder?
    /// Existing files stay." first (§5.1).</summary>
    NonEmptyWithoutSession,

    /// <summary>The folder exists but could not be listed (permissions, disconnected drive).</summary>
    Unreadable
}

/// <summary>Size of a session folder for the "Delete folder to Recycle Bin" confirmation (§5.3).</summary>
public sealed record SessionFolderSize(int FileCount, long TotalBytes, bool IsComplete);

/// <summary>
/// Read-only folder checks for the start window (photo-sessions stage 2 / §5.1, §5.3). Directory metadata only;
/// never opens a file. Never throws for ordinary I/O failures.
/// </summary>
public static class SessionFolderInspector
{
    /// <summary>Classifies <paramref name="folderPath"/> for the "New session" flow.</summary>
    public static SessionFolderState Inspect(string folderPath)
    {
        try
        {
            if (!Directory.Exists(folderPath))
            {
                return SessionFolderState.Missing;
            }

            if (File.Exists(Path.Combine(folderPath, SessionFolderLayout.SessionFileName)))
            {
                return SessionFolderState.ExistingSession;
            }

            return Directory.EnumerateFileSystemEntries(folderPath).Any()
                ? SessionFolderState.NonEmptyWithoutSession
                : SessionFolderState.Empty;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return SessionFolderState.Unreadable;
        }
    }

    /// <summary>Counts every file under <paramref name="folderPath"/> (all subfolders, hidden ones included -
    /// they go to the Recycle Bin too). <see cref="SessionFolderSize.IsComplete"/> is false when some part could
    /// not be listed, so the confirmation can say "at least".</summary>
    public static SessionFolderSize Measure(string folderPath)
    {
        var count = 0;
        long bytes = 0;
        var complete = true;
        var pending = new Stack<string>();
        pending.Push(folderPath);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            try
            {
                foreach (var file in new DirectoryInfo(current).EnumerateFiles())
                {
                    count++;
                    bytes += file.Length;
                }

                foreach (var directory in Directory.EnumerateDirectories(current))
                {
                    // Do not follow junctions/symlinks out of the session folder.
                    if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) == 0)
                    {
                        pending.Push(directory);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                complete = false;
            }
        }

        return new SessionFolderSize(count, bytes, complete);
    }
}
