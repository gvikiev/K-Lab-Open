using System.Runtime.InteropServices;

namespace PentaxK200D.Camera.Sessions;

/// <summary>One file moved out of the way by <see cref="ShotTrash.TryStage"/>: where it was and where it is now.</summary>
public sealed record StagedFile(string OriginalPath, string StagedPath);

/// <summary>
/// "Move to Recycle Bin" for kept shots, with a short undo window. Restoring an item from the Windows Recycle
/// Bin has no simple, reliable API, so a trashed shot is first <em>staged</em>: moved (same volume, so a cheap
/// rename), under its own name, into a per-shot folder inside a hidden <c>.k200d-trash</c> folder next to it.
/// Undo moves it back. When the undo window closes - or the next trash, or app exit - each file is moved back to
/// its original path and sent to the real Recycle Bin from there, so Explorer's "Restore" later puts it back
/// where it was, under its own name. Nothing here deletes a file outright: the shell is asked to warn
/// (<c>FOF_WANTNUKEWARNING</c>) instead of deleting permanently, and drives that normally have no Recycle Bin
/// (removable, network) are refused up front by <see cref="SupportsRecycleBin"/>.
/// <para>
/// A crash between staging and recycling leaves the files in the hidden folder, never lost; the next commit in
/// that folder recycles the leftovers too.
/// </para>
/// <para>
/// Final review I3: Session and Review may stage batches into the same holding folder at once. Every staged shot folder is
/// registered as live until it is restored or recycled, and the leftover sweep skips live folders, so one page's commit never
/// recycles (and so never breaks the Restore of) a batch the other page still holds.
/// </para>
/// </summary>
public static class ShotTrash
{
    public const string HoldingFolderName = PentaxK200D.Core.Models.Sessions.SessionFolderLayout.TrashFolderName;

    private static readonly object LiveGate = new();
    private static readonly HashSet<string> LiveShotFolders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True when the file's drive is a fixed local disk - the only kind Windows gives a Recycle Bin by
    /// default. On a USB stick, SD card or network share "delete" would be permanent, so trashing is refused.</summary>
    public static bool SupportsRecycleBin(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return !string.IsNullOrEmpty(root) && !root.StartsWith(@"\\", StringComparison.Ordinal)
                && new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Stages the shot's master file and, if there is one, its JPEG companion. All-or-nothing: if the
    /// second move fails the first is moved back. <paramref name="staged"/> is empty when neither file exists any
    /// more (removed outside the app) - the caller reports that rather than claiming a move.</summary>
    public static bool TryStage(string filePath, string? companionFilePath, out IReadOnlyList<StagedFile> staged, out string? error)
    {
        var moved = new List<StagedFile>();
        error = null;
        string? shotFolder = null;
        try
        {
            foreach (var path in new[] { filePath, companionFilePath })
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    continue;
                }

                if (shotFolder is null)
                {
                    shotFolder = Directory.CreateDirectory(
                        Path.Combine(EnsureHoldingFolder(Path.GetDirectoryName(path)!), Guid.NewGuid().ToString("N"))).FullName;
                    SetLive(shotFolder, live: true);
                }

                var target = Path.Combine(shotFolder, Path.GetFileName(path));
                File.Move(path, target);
                moved.Add(new StagedFile(path, target));
            }

            staged = moved;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            foreach (var file in moved)
            {
                TryMove(file.StagedPath, file.OriginalPath);
            }

            if (shotFolder is not null)
            {
                SetLive(shotFolder, live: false);
            }

            staged = [];
            error = $"{Path.GetFileName(filePath)}: {ex.Message}";
            return false;
        }
    }

    /// <summary>Moves staged files back. Refuses (and moves nothing) when a file of the same name has appeared at
    /// the original location since - e.g. session naming reused the number - so restoring never overwrites.</summary>
    public static bool TryRestore(IReadOnlyList<StagedFile> files, out string? error)
    {
        error = null;
        var clash = files.FirstOrDefault(f => File.Exists(f.OriginalPath));
        if (clash is not null)
        {
            error = $"{Path.GetFileName(clash.OriginalPath)}: a file with that name exists again";
            return false;
        }

        var restored = new List<StagedFile>();
        try
        {
            foreach (var file in files)
            {
                File.Move(file.StagedPath, file.OriginalPath);
                restored.Add(file);
            }

            SetLive(files.Select(f => Path.GetDirectoryName(f.StagedPath)), live: false);
            DeleteEmptyFolders(files);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // All-or-nothing, like staging: put back what already moved so the shot stays in one piece.
            foreach (var file in restored)
            {
                TryMove(file.OriginalPath, file.StagedPath);
            }

            error = $"{Path.GetFileName(files[0].OriginalPath)}: {ex.Message}";
            return false;
        }
    }

    /// <summary>Sends the staged files to the Recycle Bin - each from its original path when that is free again,
    /// so a later Explorer "Restore" returns it there - plus any leftovers in the same holding folders, then
    /// removes the emptied folders. Returns an error text, or null.</summary>
    public static string? Recycle(IEnumerable<StagedFile> files) => Recycle(files, paths => RecycleBin.Send(paths));

    /// <param name="send">Sends the paths to the Recycle Bin (the shell; tests pass a fake).</param>
    internal static string? Recycle(IEnumerable<StagedFile> files, Func<IReadOnlyCollection<string>, bool> send)
    {
        var list = files.ToList();
        SetLive(list.Select(f => Path.GetDirectoryName(f.StagedPath)), live: false);
        var holdingFolders = list
            .Select(f => Path.GetDirectoryName(Path.GetDirectoryName(f.StagedPath)))
            .Where(d => !string.IsNullOrEmpty(d) && string.Equals(Path.GetFileName(d), HoldingFolderName, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var toRecycle = new List<string>();
        foreach (var file in list)
        {
            if (!File.Exists(file.StagedPath))
            {
                continue;
            }

            if (!File.Exists(file.OriginalPath) && TryMove(file.StagedPath, file.OriginalPath))
            {
                toRecycle.Add(file.OriginalPath);
            }
            else
            {
                toRecycle.Add(file.StagedPath);
            }
        }

        // Leftovers of an earlier, interrupted session in the same holding folders - never a batch another page still holds.
        foreach (var folder in holdingFolders)
        {
            try
            {
                if (Directory.Exists(folder))
                {
                    toRecycle.AddRange(Directory.GetFiles(folder!, "*", SearchOption.AllDirectories)
                        .Where(p => !toRecycle.Contains(p, StringComparer.OrdinalIgnoreCase) && !IsUnderLiveFolder(p)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }

        string? error = null;
        if (toRecycle.Count > 0 && !send(toRecycle))
        {
            var left = toRecycle.Count(File.Exists);
            if (left > 0)
            {
                error = $"{left} file(s) were not moved to the Recycle Bin; they are still on disk.";
            }
        }

        DeleteEmptyFolders(list);
        return error;
    }

    /// <summary>
    /// "Delete session folder to the Recycle Bin" (photo-sessions stage 2 / §5.3 action 2, D9): sends the whole
    /// folder, with everything in it, to the Recycle Bin in one shell call - same <c>SHFileOperation</c> flags as
    /// the shots (<c>FOF_ALLOWUNDO</c>, never <c>FOF_NOCONFIRMATION</c>, so on a drive without a bin Windows still
    /// asks before deleting permanently). Refuses a drive root. Returns an error text, or null when the folder is
    /// gone. The caller confirms first (name, path, file count, size) and checks <see cref="SupportsRecycleBin"/>.
    /// <para>
    /// photo-sessions stage 2 review 7.3 (defence in depth - the start window checks the same first): also refuses the
    /// default folder for new sessions, any folder that is or contains another registered session's folder, and any
    /// Windows shell folder or a parent of one (<see cref="SessionFolderDeletionGuard"/>). Review 7.2:
    /// <paramref name="ownerWindow"/> parents the shell's own prompt, so it is not hidden behind a modal window; the call
    /// may run on a worker (STA) thread.
    /// </para>
    /// </summary>
    public static string? RecycleFolder(string folderPath, string? defaultRoot, IEnumerable<string> otherSessionFolders, IntPtr ownerWindow)
    {
        string fullPath;
        try
        {
            fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folderPath));
            if (SessionFolderDeletionGuard.GetRefusalReason(fullPath, defaultRoot, otherSessionFolders, SessionFolderDeletionGuard.KnownShellFolders())
                is { } refusal)
            {
                return $"'{fullPath}' is not deleted: {refusal}";
            }

            if (!Directory.Exists(fullPath))
            {
                return $"'{fullPath}' was not found.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return $"'{folderPath}' is not a usable folder path: {ex.Message}";
        }

        if (RecycleBin.Send([fullPath], ownerWindow) && !Directory.Exists(fullPath))
        {
            return null;
        }

        return Directory.Exists(fullPath)
            ? "The folder was not moved to the Recycle Bin (cancelled or refused); it is still on disk."
            : null;
    }

    private static void SetLive(string shotFolder, bool live) => SetLive([shotFolder], live);

    private static void SetLive(IEnumerable<string?> shotFolders, bool live)
    {
        lock (LiveGate)
        {
            foreach (var folder in shotFolders)
            {
                if (string.IsNullOrEmpty(folder))
                {
                    continue;
                }

                var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
                if (live)
                {
                    LiveShotFolders.Add(full);
                }
                else
                {
                    LiveShotFolders.Remove(full);
                }
            }
        }
    }

    private static bool IsUnderLiveFolder(string path)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        lock (LiveGate)
        {
            for (; !string.IsNullOrEmpty(folder); folder = Path.GetDirectoryName(folder))
            {
                if (LiveShotFolders.Contains(Path.TrimEndingDirectorySeparator(folder)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static void DeleteEmptyFolders(IEnumerable<StagedFile> files)
    {
        foreach (var shotFolder in files.Select(f => Path.GetDirectoryName(f.StagedPath)).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            TryDeleteIfEmpty(shotFolder);
            TryDeleteIfEmpty(Path.GetDirectoryName(shotFolder));
        }
    }

    private static void TryDeleteIfEmpty(string? folder)
    {
        try
        {
            if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any())
            {
                Directory.Delete(folder);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string EnsureHoldingFolder(string directory)
    {
        var info = Directory.CreateDirectory(Path.Combine(directory, HoldingFolderName));
        info.Attributes |= FileAttributes.Hidden;
        return info.FullName;
    }

    private static bool TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best effort; the file stays where it is and is never deleted.
            return false;
        }
    }
}

/// <summary>Shell "delete with undo" - the supported way to put files in the Windows Recycle Bin.</summary>
internal static class RecycleBin
{
    private const uint FoDelete = 0x0003;
    private const ushort FofSilent = 0x0004;
    private const ushort FofAllowUndo = 0x0040;
    private const ushort FofNoErrorUi = 0x0400;

    // Review S1: never FOF_NOCONFIRMATION. If a file cannot go to the Recycle Bin (no bin on that drive, file
    // too large for it), the shell must ask before deleting it permanently - the user can then say No.
    private const ushort FofWantNukeWarning = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileOpStruct
    {
        public IntPtr Hwnd;
        public uint Func;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool AnyOperationsAborted;
        public IntPtr NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    private static extern int SHFileOperation(ref ShFileOpStruct operation);

    /// <param name="ownerWindow">Parent for any prompt the shell shows (photo-sessions stage 2 review 7.2); zero = none.</param>
    public static bool Send(IReadOnlyCollection<string> paths, IntPtr ownerWindow = default)
    {
        if (paths.Count == 0)
        {
            return true;
        }

        var operation = new ShFileOpStruct
        {
            Hwnd = ownerWindow,
            Func = FoDelete,
            // Double-null-terminated list of full paths, as the API requires.
            From = string.Join('\0', paths.Select(Path.GetFullPath)) + "\0\0",
            Flags = FofAllowUndo | FofWantNukeWarning | FofSilent | FofNoErrorUi
        };

        return SHFileOperation(ref operation) == 0 && !operation.AnyOperationsAborted;
    }
}
