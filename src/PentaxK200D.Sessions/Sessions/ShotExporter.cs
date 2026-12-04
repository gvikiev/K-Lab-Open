namespace PentaxK200D.Camera.Sessions;

/// <summary>One shot to export: its master file and, for RAW+JPEG, the JPEG companion that travels with it.</summary>
public sealed record ExportShot(string MasterPath, string? CompanionPath);

/// <summary>What an export did. <see cref="ShotsCopied"/> counts shots whose master arrived; <see cref="Failures"/>
/// holds one "file: reason" line per file that did not.</summary>
public sealed record ExportResult(int ShotsCopied, IReadOnlyList<string> Failures, bool Cancelled);

/// <summary>
/// photo-sessions stage 5 (design §2 D8, "export"; 21 Nov 2026): copies shots out of a session into another folder.
/// The originals are only read - never moved, renamed or touched. Nothing in the target is overwritten: a name that is
/// taken gets " (2)", " (3)", … and a RAW+JPEG pair always gets the same suffix, so the two still belong together. Each
/// file is copied to "name.partial" and renamed when complete, so a half-copied file never carries a photo's name.
/// </summary>
public static class ShotExporter
{
    internal const string PartialSuffix = ".partial";

    /// <summary>Why <paramref name="destination"/> cannot take an export, or null when it can. Refused when it does not
    /// exist, or is the session folder or inside it - the copies would then appear in the session as new shots.</summary>
    public static string? DestinationRefusal(string destination, string? sessionFolder)
    {
        if (string.IsNullOrWhiteSpace(destination) || !Path.IsPathFullyQualified(destination) || !Directory.Exists(destination))
        {
            return $"the folder '{destination}' does not exist.";
        }

        if (!string.IsNullOrWhiteSpace(sessionFolder) && SessionFolderDeletionGuard.IsSameOrParent(sessionFolder, destination))
        {
            return "that is the session folder or a folder inside it - the copies would show up there as new shots. Pick a folder outside the session.";
        }

        return null;
    }

    /// <summary>Copies <paramref name="shots"/> into <paramref name="destination"/>, one shot at a time. Cancellation is
    /// checked before each shot (a file being copied is finished). A shot whose master cannot be copied is reported and its
    /// companion skipped; the export goes on with the next shot. <paramref name="progress"/> gets the number of shots done.</summary>
    public static ExportResult Export(
        IReadOnlyList<ExportShot> shots, string destination, CancellationToken ct, IProgress<int>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(shots);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var failures = new List<string>();
        var copied = 0;
        for (var i = 0; i < shots.Count; i++)
        {
            if (ct.IsCancellationRequested)
            {
                return new ExportResult(copied, failures, Cancelled: true);
            }

            var shot = shots[i];
            var suffix = FreeSuffix(shot, destination, taken);
            var masterTarget = Target(shot.MasterPath, suffix, destination);
            taken.Add(masterTarget);
            if (TryCopy(shot.MasterPath, masterTarget, out var error))
            {
                copied++;
                if (shot.CompanionPath is { } companion)
                {
                    var companionTarget = Target(companion, suffix, destination);
                    taken.Add(companionTarget);
                    if (!TryCopy(companion, companionTarget, out error))
                    {
                        failures.Add(error);
                    }
                }
            }
            else
            {
                failures.Add(error);
            }

            progress?.Report(i + 1);
        }

        return new ExportResult(copied, failures, Cancelled: false);
    }

    /// <summary>"" when the shot's own names are free, else " (2)", " (3)", … - the first suffix free for every file of
    /// the shot, on disk and among the names this export already used.</summary>
    private static string FreeSuffix(ExportShot shot, string destination, HashSet<string> taken)
    {
        for (var n = 1; ; n++)
        {
            var suffix = n == 1 ? string.Empty : $" ({n})";
            if (IsFree(Target(shot.MasterPath, suffix, destination), taken)
                && (shot.CompanionPath is null || IsFree(Target(shot.CompanionPath, suffix, destination), taken)))
            {
                return suffix;
            }
        }
    }

    // The ".partial" name counts too: copying onto it would overwrite a file that is already there.
    private static bool IsFree(string target, HashSet<string> taken) =>
        !taken.Contains(target) && !File.Exists(target) && !Directory.Exists(target) && !File.Exists(target + PartialSuffix);

    private static string Target(string source, string suffix, string destination) =>
        Path.Combine(destination, Path.GetFileNameWithoutExtension(source) + suffix + Path.GetExtension(source));

    private static bool TryCopy(string source, string target, out string error)
    {
        var partial = target + PartialSuffix;
        try
        {
            File.Copy(source, partial, overwrite: true);
            File.Move(partial, target, overwrite: false);
            error = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            TryDelete(partial);
            error = $"{Path.GetFileName(source)}: {ex.Message}";
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            // File.Copy keeps a read-only source's attribute; clear it, or the leftover would block the next export.
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover ".partial" is harmless and never carries a photo's name.
        }
    }
}
